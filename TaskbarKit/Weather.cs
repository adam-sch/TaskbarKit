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

/// <summary>One reading: the temperature now and today's low and high, in the configured units.</summary>
internal sealed record WeatherSnapshot(double Temperature, double Low, double High, int Code, bool IsDay, DateTime FetchedUtc, string Place)
{
    /// <summary>The forecast's WMO weather code, reduced to the handful of icons the panel has.</summary>
    public WeatherKind Kind => Code switch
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
            + "&current=temperature_2m,weather_code,is_day"
            + "&daily=temperature_2m_max,temperature_2m_min"
            + "&timezone=auto&forecast_days=1"
            + (celsius ? "" : "&temperature_unit=fahrenheit");

        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        var current = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");

        return new WeatherSnapshot(
            Temperature: current.GetProperty("temperature_2m").GetDouble(),
            Low: daily.GetProperty("temperature_2m_min")[0].GetDouble(),
            High: daily.GetProperty("temperature_2m_max")[0].GetDouble(),
            Code: current.GetProperty("weather_code").GetInt32(),
            IsDay: current.GetProperty("is_day").GetInt32() != 0,
            FetchedUtc: DateTime.UtcNow,
            Place: place.Name);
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
