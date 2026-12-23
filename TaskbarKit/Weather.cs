using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace TaskbarKit;

internal enum WeatherKind
{
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Drizzle,
    Rain,
    Snow,
    Thunder,
}

/// <summary>One hour of the forecast, its time in this PC's local time.</summary>
internal sealed record HourForecast(DateTime Time, double Temperature, int Code, bool IsDay, int RainChance)
{
    public WeatherKind Kind => WeatherSnapshot.KindOf(Code);
}

/// <summary>One day of the forecast. The date is the place's own calendar day.</summary>
internal sealed record DayForecast(DateTime Date, double Low, double High, int Code, int RainChance)
{
    public WeatherKind Kind => WeatherSnapshot.KindOf(Code);
}

/// <summary>
/// One reading: the temperature now and today's low and high, in the configured
/// units, the next hours and days, and a line about rain on its way or
/// stopping, if any. Everything beyond the first line is extra: the server
/// leaving some of it out costs that detail and nothing else.
/// </summary>
internal sealed record WeatherSnapshot(double Temperature, double Low, double High, int Code, bool IsDay, DateTime FetchedUtc, string Place)
{
    public IReadOnlyList<HourForecast> Hours { get; init; } = [];

    /// <summary>Today and the days after it.</summary>
    public IReadOnlyList<DayForecast> Days { get; init; } = [];

    public double? FeelsLike { get; init; }

    /// <summary>Wind speed, in <see cref="WindUnit"/>.</summary>
    public double? Wind { get; init; }

    /// <summary>Where the wind blows from, in degrees clockwise from north.</summary>
    public double? WindFrom { get; init; }

    public string WindUnit { get; init; } = "mph";

    /// <summary>Relative humidity, in percent.</summary>
    public int? Humidity { get; init; }

    /// <summary>Today's sunrise and sunset, in this PC's local time.</summary>
    public DateTime? Sunrise { get; init; }

    public DateTime? Sunset { get; init; }

    /// <summary>Rain in each of the next quarter hours, in mm.</summary>
    public IReadOnlyList<(DateTime Time, double Amount)> Soon { get; init; } = [];

    public bool WetNow { get; init; }

    /// <summary>True when the temperatures are in Celsius.</summary>
    public bool Celsius { get; init; }

    /// <summary>Worked out when asked, so "in about 20 min" counts down between readings.</summary>
    public string? RainNote => WeatherService.RainNote(WetNow, Soon, Hours);

    /// <summary>The same in fewer words, for the panel: "Rain in 20 min".</summary>
    public string? RainNoteBrief => WeatherService.RainNote(WetNow, Soon, Hours, brief: true);

    public WeatherKind Kind => KindOf(Code);

    /// <summary>A WMO weather code in words.</summary>
    public static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 => "Light rain",
        63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        71 => "Light snow",
        73 => "Snow",
        75 => "Heavy snow",
        77 => "Snow grains",
        80 or 81 => "Showers",
        82 => "Heavy showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Cloudy",
    };

    /// <summary>A direction in degrees as one of eight compass points.</summary>
    public static string Compass(double degrees)
    {
        string[] points = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        int index = (int)Math.Round(((degrees % 360) + 360) % 360 / 45.0) % 8;
        return points[index];
    }

    /// <summary>A WMO weather code, reduced to the handful of icons the panel has.</summary>
    public static WeatherKind KindOf(int code) => code switch
    {
        0 or 1 => WeatherKind.Clear,
        2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        >= 51 and <= 57 => WeatherKind.Drizzle,
        (>= 61 and <= 67) or (>= 80 and <= 82) => WeatherKind.Rain,
        (>= 71 and <= 77) or 85 or 86 => WeatherKind.Snow,
        >= 95 => WeatherKind.Thunder,
        _ => WeatherKind.Cloudy,
    };
}

internal sealed record WeatherPlace(double Latitude, double Longitude, string Name);

/// <summary>
/// Keeps a current weather reading from Open-Meteo, which needs no account or
/// key. The only thing sent is the configured location.
/// </summary>
internal sealed class WeatherService : IDisposable
{
    private const string NoLocation = "Weather: no location set";

    // Open-Meteo's current conditions move in 15 minute steps.
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly object _gate = new();
    private CancellationTokenSource? _cancel;
    private bool _configured;
    private string _location = "";
    private bool _celsius;
    private volatile WeatherSnapshot? _current;
    private volatile string _status = NoLocation;

    /// <summary>The latest reading, or null when there is none. Read from any thread.</summary>
    public WeatherSnapshot? Current => _current;

    /// <summary>One line for the tray menu saying where the weather stands.</summary>
    public string Status => _status;

    /// <summary>Raised, on no particular thread, whenever Current or Status changes.</summary>
    public event Action? Changed;

    /// <summary>Starts, changes or (with null or an empty location) stops the updates.</summary>
    public void Configure(WeatherConfig? config)
    {
        string location = (config?.Location ?? "").Trim();
        bool celsius = IsCelsius(config?.Units);

        lock (_gate)
        {
            if (_configured && location == _location && celsius == _celsius)
                return;

            _configured = true;
            _location = location;
            _celsius = celsius;
            _current = null;
            Restart();
        }

        Changed?.Invoke();
    }

    /// <summary>Fetches again straight away, for when the PC wakes with an old reading.</summary>
    public void RefreshNow()
    {
        lock (_gate)
        {
            if (_cancel != null)
                Restart();
        }
    }

    // Called with the gate held.
    private void Restart()
    {
        _cancel?.Cancel();
        _cancel = null;

        if (_location.Length == 0)
        {
            _status = NoLocation;
            return;
        }

        if (_current == null)
            _status = "Weather: loading";

        var cancel = new CancellationTokenSource();
        _cancel = cancel;
        string location = _location;
        bool celsius = _celsius;
        _ = Task.Run(() => RunAsync(location, celsius, cancel.Token));
    }

    private async Task RunAsync(string location, bool celsius, CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            TimeSpan wait = RefreshEvery;
            try
            {
                var place = await ResolveAsync(location, ct).ConfigureAwait(false);
                if (place == null)
                {
                    Publish(ct, null, replace: true, $"Weather: couldn't find \"{location}\"");
                    wait = TimeSpan.FromHours(1);
                }
                else
                {
                    var snapshot = await FetchAsync(place, celsius, ct).ConfigureAwait(false);
                    Publish(ct, snapshot, replace: true, $"Weather: {place.Name}, updated {DateTime.Now:t}");
                    failures = 0;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Usually just no network yet. The last reading stays up and
                // the retries start close together, then space out.
                failures++;
                if (failures == 1)
                    Log.Write($"Weather update failed: {ex.Message}");

                Publish(ct, null, replace: false, "Weather: couldn't reach Open-Meteo, will retry");
                wait = TimeSpan.FromMinutes(Math.Min(15, 1 << Math.Min(failures - 1, 4)));
            }

            try
            {
                await Task.Delay(wait, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Publish(CancellationToken ct, WeatherSnapshot? snapshot, bool replace, string status)
    {
        lock (_gate)
        {
            // A run that has been replaced must not overwrite its successor's result.
            if (ct.IsCancellationRequested)
                return;

            if (replace)
                _current = snapshot;
            _status = status;
        }

        Changed?.Invoke();
    }

    /// <summary>Where a location setting points, without starting the service. Null when it is not found.</summary>
    public static Task<WeatherPlace?> FindPlaceAsync(string location, CancellationToken ct) => ResolveAsync(location.Trim(), ct);

    /// <summary>One reading for a place, without starting the service.</summary>
    public static Task<WeatherSnapshot> ReadOnceAsync(WeatherPlace place, string? units, CancellationToken ct) => FetchAsync(place, IsCelsius(units), ct);

    private static bool IsCelsius(string? units)
    {
        string text = (units ?? "").Trim();
        return text.StartsWith("c", StringComparison.OrdinalIgnoreCase) || text.Equals("metric", StringComparison.OrdinalIgnoreCase);
    }

    // ---- Finding the place --------------------------------------------------

    private static async Task<WeatherPlace?> ResolveAsync(string location, CancellationToken ct)
    {
        if (TryParseCoordinates(location, out var direct))
            return direct;

        if (PlaceCache.TryGet(location, out var known))
            return known;

        // "Chicago, IL" is searched as "Chicago"; what follows the comma picks
        // between the places of that name.
        string[] parts = location.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;

        string url = "https://geocoding-api.open-meteo.com/v1/search?count=10&language=en&format=json&name=" + Uri.EscapeDataString(parts[0]);
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array
            || results.GetArrayLength() == 0)
        {
            return null;
        }

        JsonElement best = results[0];
        if (parts.Length > 1)
        {
            foreach (var candidate in results.EnumerateArray())
            {
                if (parts.Skip(1).All(qualifier => IsIn(candidate, qualifier)))
                {
                    best = candidate;
                    break;
                }
            }
        }

        string name = Text(best, "name") ?? parts[0];
        string? region = Text(best, "admin1") ?? Text(best, "country");
        var place = new WeatherPlace(
            best.GetProperty("latitude").GetDouble(),
            best.GetProperty("longitude").GetDouble(),
            region != null && !region.Equals(name, StringComparison.OrdinalIgnoreCase) ? $"{name}, {region}" : name);

        PlaceCache.Add(location, place);
        return place;
    }

    /// <summary>
    /// Places already looked up, kept in a file next to the app. Looking a
    /// place up uses a different server from the forecast; with this file that
    /// server has to be reachable once per place, not on every start.
    /// </summary>
    private static class PlaceCache
    {
        private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "places.json");
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
        private static readonly object Gate = new();
        private static Dictionary<string, WeatherPlace>? _places;

        public static bool TryGet(string location, out WeatherPlace? place)
        {
            lock (Gate)
                return Load().TryGetValue(location, out place);
        }

        public static void Add(string location, WeatherPlace place)
        {
            lock (Gate)
            {
                var places = Load();
                places[location] = place;
                try
                {
                    File.WriteAllText(FilePath, JsonSerializer.Serialize(places, Options));
                }
                catch (Exception ex)
                {
                    Log.Error("Saving looked-up places", ex);
                }
            }
        }

        // Called with the gate held.
        private static Dictionary<string, WeatherPlace> Load()
        {
            if (_places != null)
                return _places;

            var places = new Dictionary<string, WeatherPlace>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                {
                    var saved = JsonSerializer.Deserialize<Dictionary<string, WeatherPlace>>(File.ReadAllText(FilePath));
                    foreach (var (location, place) in saved ?? [])
                    {
                        if (place != null)
                            places[location] = place;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Reading looked-up places", ex);
            }

            return _places = places;
        }
    }

    private static bool TryParseCoordinates(string location, out WeatherPlace? place)
    {
        place = null;
        string[] parts = location.Split([',', ';', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude)
            || Math.Abs(latitude) > 90
            || Math.Abs(longitude) > 180)
        {
            return false;
        }

        place = new WeatherPlace(latitude, longitude, string.Create(CultureInfo.InvariantCulture, $"{latitude:0.##}, {longitude:0.##}"));
        return true;
    }

    /// <summary>Whether a search result lies in the state, region or country the user named.</summary>
    private static bool IsIn(JsonElement candidate, string qualifier)
    {
        if (UsStates.TryGetValue(qualifier, out string? state))
        {
            return string.Equals(Text(candidate, "country_code"), "US", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Text(candidate, "admin1"), state, StringComparison.OrdinalIgnoreCase);
        }

        foreach (string field in new[] { "admin1", "admin2", "country", "country_code" })
        {
            string? value = Text(candidate, field);
            if (value == null)
                continue;

            if (value.Equals(qualifier, StringComparison.OrdinalIgnoreCase)
                || (qualifier.Length >= 3 && value.StartsWith(qualifier, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static string? Text(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    // ---- Fetching the reading -----------------------------------------------

    private static async Task<WeatherSnapshot> FetchAsync(WeatherPlace place, bool celsius, CancellationToken ct)
    {
        string latitude = place.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
        string longitude = place.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
        string url = $"https://api.open-meteo.com/v1/forecast?latitude={latitude}&longitude={longitude}"
            + "&current=temperature_2m,weather_code,is_day,precipitation,apparent_temperature,relative_humidity_2m,wind_speed_10m,wind_direction_10m"
            + "&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_probability_max,sunrise,sunset"
            + "&hourly=temperature_2m,weather_code,is_day,precipitation_probability&forecast_hours=13"
            + "&minutely_15=precipitation&forecast_minutely_15=9"
            + "&timezone=auto&forecast_days=7"
            + (celsius ? "" : "&temperature_unit=fahrenheit&wind_speed_unit=mph");

        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        return Read(doc.RootElement, place, celsius);
    }

    /// <summary>What a forecast from the service says.</summary>
    internal static WeatherSnapshot Read(JsonElement root, WeatherPlace place, bool celsius)
    {
        var current = root.GetProperty("current");
        var daily = root.GetProperty("daily");

        // Times come in the place's own time zone; the offset turns them into this PC's.
        var offset = TimeSpan.FromSeconds(root.TryGetProperty("utc_offset_seconds", out var o) ? o.GetInt32() : 0);
        DateTime Local(JsonElement time) =>
            DateTime.SpecifyKind(DateTime.Parse(time.GetString()!, CultureInfo.InvariantCulture) - offset, DateTimeKind.Utc).ToLocalTime();

        // The hours, for what is on its way. One without its numbers is skipped.
        var hours = new List<HourForecast>();
        if (root.TryGetProperty("hourly", out var hourly) && hourly.ValueKind == JsonValueKind.Object)
        {
            for (int i = 0; i < Count(hourly); i++)
            {
                if (hourly.GetProperty("time")[i].ValueKind != JsonValueKind.String)
                    continue;

                var time = Local(hourly.GetProperty("time")[i]);
                if (time < DateTime.Now.AddMinutes(-30)
                    || Number(hourly, "temperature_2m", i) is not double degrees
                    || Number(hourly, "weather_code", i) is not double code)
                {
                    continue;
                }

                hours.Add(new HourForecast(
                    time,
                    degrees,
                    (int)code,
                    (Number(hourly, "is_day", i) ?? 1) != 0,
                    (int)Math.Round(Number(hourly, "precipitation_probability", i) ?? 0)));
            }
        }

        var soon = new List<(DateTime Time, double Amount)>();
        if (root.TryGetProperty("minutely_15", out var minutely) && minutely.ValueKind == JsonValueKind.Object)
        {
            for (int i = 0; i < Count(minutely); i++)
            {
                if (minutely.GetProperty("time")[i].ValueKind == JsonValueKind.String && Number(minutely, "precipitation", i) is double amount)
                    soon.Add((Local(minutely.GetProperty("time")[i]), amount));
            }
        }

        static int Count(JsonElement block) =>
            block.TryGetProperty("time", out var times) && times.ValueKind == JsonValueKind.Array ? times.GetArrayLength() : 0;

        bool wetNow = current.TryGetProperty("precipitation", out var now) && now.ValueKind == JsonValueKind.Number && now.GetDouble() > 0;

        // The rest is detail for the weather card. Each piece is read on its
        // own terms, so one that is missing or odd is simply left out.
        static double? Number(JsonElement parent, string name, int index = -1)
        {
            if (!parent.TryGetProperty(name, out var value))
                return null;
            if (index >= 0)
            {
                if (value.ValueKind != JsonValueKind.Array || index >= value.GetArrayLength())
                    return null;
                value = value[index];
            }

            return value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
        }

        var days = new List<DayForecast>();
        DateTime? sunrise = null, sunset = null;
        try
        {
            if (daily.TryGetProperty("time", out var dates) && dates.ValueKind == JsonValueKind.Array)
            {
                for (int i = 0; i < dates.GetArrayLength(); i++)
                {
                    if (Number(daily, "temperature_2m_min", i) is not double low || Number(daily, "temperature_2m_max", i) is not double high
                        || !DateTime.TryParse(dates[i].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    {
                        continue;
                    }

                    days.Add(new DayForecast(
                        date.Date,
                        low,
                        high,
                        (int)(Number(daily, "weather_code", i) ?? 3),
                        (int)Math.Round(Number(daily, "precipitation_probability_max", i) ?? 0)));
                }
            }

            if (daily.TryGetProperty("sunrise", out var rises) && rises.ValueKind == JsonValueKind.Array && rises.GetArrayLength() > 0
                && rises[0].ValueKind == JsonValueKind.String)
            {
                sunrise = Local(rises[0]);
            }

            if (daily.TryGetProperty("sunset", out var sets) && sets.ValueKind == JsonValueKind.Array && sets.GetArrayLength() > 0
                && sets[0].ValueKind == JsonValueKind.String)
            {
                sunset = Local(sets[0]);
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
        {
            // The card shows what was read before the odd value.
        }

        return new WeatherSnapshot(
            Temperature: current.GetProperty("temperature_2m").GetDouble(),
            Low: daily.GetProperty("temperature_2m_min")[0].GetDouble(),
            High: daily.GetProperty("temperature_2m_max")[0].GetDouble(),
            Code: current.GetProperty("weather_code").GetInt32(),
            IsDay: current.GetProperty("is_day").GetInt32() != 0,
            FetchedUtc: DateTime.UtcNow,
            Place: place.Name)
        {
            Hours = hours.Take(12).ToList(),
            Soon = soon,
            WetNow = wetNow,
            Days = days,
            FeelsLike = Number(current, "apparent_temperature"),
            Wind = Number(current, "wind_speed_10m"),
            WindFrom = Number(current, "wind_direction_10m"),
            WindUnit = celsius ? "km/h" : "mph",
            Celsius = celsius,
            Humidity = Number(current, "relative_humidity_2m") is double humidity ? (int)Math.Round(humidity) : null,
            Sunrise = sunrise,
            Sunset = sunset,
        };
    }

    /// <summary>
    /// A short line about rain: starting or stopping within the next two hours,
    /// from the quarter-hour forecast, or else the first likely hour today.
    /// </summary>
    internal static string? RainNote(bool wetNow, IReadOnlyList<(DateTime Time, double Amount)> soon, IReadOnlyList<HourForecast> hours, bool brief = false)
    {
        DateTime now = DateTime.Now;
        var ahead = soon.Where(s => s.Time > now).ToList();

        // Readings are up to 15 minutes old, so "now" is the latest quarter
        // hour that has started, when there is one.
        var started = soon.LastOrDefault(s => s.Time <= now);
        if (started.Time != default)
            wetNow = started.Amount >= Wet;

        if (wetNow)
        {
            string falling = Falling(now, hours);
            var dry = ahead.FirstOrDefault(s => s.Amount < Wet);
            if (dry.Time == default)
                return falling == "Snow" ? "Snowing now" : "Raining now";
            return brief ? $"{falling} stops in {Minutes(dry.Time - now)}" : $"{falling} stopping in about {Minutes(dry.Time - now)}";
        }

        var wet = ahead.FirstOrDefault(s => s.Amount >= Wet);
        if (wet.Time != default)
            return $"{Falling(wet.Time, hours)} in {(brief ? "" : "about ")}{Minutes(wet.Time - now)}";

        var likely = hours.FirstOrDefault(h => h.Time > now && h.RainChance >= 50);
        if (likely == null)
            return null;

        string what = likely.Kind == WeatherKind.Snow ? "Snow" : "Rain";
        string around = Theme.Hour(likely.Time, CultureInfo.CurrentCulture);
        return brief ? $"{what} around {around}" : $"{what} likely around {around} ({likely.RainChance}%)";

        static string Minutes(TimeSpan span)
        {
            int minutes = Math.Max(5, (int)Math.Round(span.TotalMinutes / 5) * 5);
            return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60:00} min";
        }
    }

    /// <summary>A quarter hour with this much in it, in mm, counts as wet.</summary>
    internal const double Wet = 0.1;

    /// <summary>"Snow" when the hour a time falls in is forecast as snow, otherwise "Rain".</summary>
    internal static string Falling(DateTime time, IReadOnlyList<HourForecast> hours)
    {
        HourForecast? hour = null;
        foreach (var each in hours)
        {
            if (each.Time > time)
                break;
            hour = each;
        }

        hour ??= hours.Count > 0 ? hours[0] : null;
        return hour is { Kind: WeatherKind.Snow } ? "Snow" : "Rain";
    }

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _cancel?.Cancel();
            _cancel = null;
        }
    }

    // Lets "Portland, OR" and "Portland, ME" find the right Portland.
    private static readonly Dictionary<string, string> UsStates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AL"] = "Alabama", ["AK"] = "Alaska", ["AZ"] = "Arizona", ["AR"] = "Arkansas", ["CA"] = "California",
        ["CO"] = "Colorado", ["CT"] = "Connecticut", ["DE"] = "Delaware", ["DC"] = "District of Columbia", ["FL"] = "Florida",
        ["GA"] = "Georgia", ["HI"] = "Hawaii", ["ID"] = "Idaho", ["IL"] = "Illinois", ["IN"] = "Indiana",
        ["IA"] = "Iowa", ["KS"] = "Kansas", ["KY"] = "Kentucky", ["LA"] = "Louisiana", ["ME"] = "Maine",
        ["MD"] = "Maryland", ["MA"] = "Massachusetts", ["MI"] = "Michigan", ["MN"] = "Minnesota", ["MS"] = "Mississippi",
        ["MO"] = "Missouri", ["MT"] = "Montana", ["NE"] = "Nebraska", ["NV"] = "Nevada", ["NH"] = "New Hampshire",
        ["NJ"] = "New Jersey", ["NM"] = "New Mexico", ["NY"] = "New York", ["NC"] = "North Carolina", ["ND"] = "North Dakota",
        ["OH"] = "Ohio", ["OK"] = "Oklahoma", ["OR"] = "Oregon", ["PA"] = "Pennsylvania", ["RI"] = "Rhode Island",
        ["SC"] = "South Carolina", ["SD"] = "South Dakota", ["TN"] = "Tennessee", ["TX"] = "Texas", ["UT"] = "Utah",
        ["VT"] = "Vermont", ["VA"] = "Virginia", ["WA"] = "Washington", ["WV"] = "West Virginia", ["WI"] = "Wisconsin",
        ["WY"] = "Wyoming",
    };
}
