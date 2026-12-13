using System.Drawing.Drawing2D;
using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// The few colours the weather brings to its card. Everything else on a card
/// is grey, so these only go where they say something: an icon's weather, rain
/// and the chance of it, how warm a day is, and the tint of the card's top.
/// </summary>
internal static class WeatherColours
{
    public static readonly Color Rain = Color.FromArgb(0x7f, 0xb4, 0xde);

    /// <summary>A chance of rain that is worth showing but not worth a strong colour.</summary>
    public static readonly Color RainFaint = Color.FromArgb(0x5f, 0x7f, 0x99);

    public static readonly Color Sunrise = Color.FromArgb(0xe6, 0xb4, 0x50);
    public static readonly Color Sunset = Color.FromArgb(0xe0, 0x8a, 0x5a);

    /// <summary>The colour of an icon, and of what goes with it.</summary>
    public static Color Accent(WeatherKind kind, bool isDay) => kind switch
    {
        WeatherKind.Clear => isDay ? Color.FromArgb(0xe6, 0xb4, 0x50) : Color.FromArgb(0xb3, 0xb6, 0xe6),
        WeatherKind.PartlyCloudy => isDay ? Color.FromArgb(0xd6, 0xc8, 0xa4) : Color.FromArgb(0xb9, 0xbb, 0xd6),
        WeatherKind.Fog => Color.FromArgb(0x9a, 0x9a, 0x9a),
        WeatherKind.Drizzle or WeatherKind.Rain => Rain,
        WeatherKind.Snow => Color.FromArgb(0xcf, 0xe0, 0xee),
        WeatherKind.Thunder => Color.FromArgb(0xb8, 0x9a, 0xe0),
        _ => Theme.Ink2,
    };

    /// <summary>The same weather as a dark ground to put text on.</summary>
    public static Color Tint(WeatherKind kind, bool isDay) => kind switch
    {
        WeatherKind.Clear => isDay ? Color.FromArgb(0x2e, 0x27, 0x18) : Color.FromArgb(0x20, 0x21, 0x2e),
        WeatherKind.PartlyCloudy => isDay ? Color.FromArgb(0x29, 0x26, 0x20) : Color.FromArgb(0x21, 0x22, 0x29),
        WeatherKind.Drizzle or WeatherKind.Rain => Color.FromArgb(0x1d, 0x28, 0x31),
        WeatherKind.Snow => Color.FromArgb(0x26, 0x2b, 0x30),
        WeatherKind.Thunder => Color.FromArgb(0x28, 0x22, 0x31),
        _ => Color.FromArgb(0x25, 0x25, 0x25),
    };

    // Fahrenheit, from freezing cold to hot.
    private static readonly (double At, Color Colour)[] Warmth =
    [
        (25, Color.FromArgb(0x7f, 0xb0, 0xd9)),
        (45, Color.FromArgb(0x9f, 0xc5, 0xb8)),
        (60, Color.FromArgb(0xd9, 0xc2, 0x7a)),
        (75, Color.FromArgb(0xe6, 0xb4, 0x50)),
        (90, Color.FromArgb(0xe0, 0x8a, 0x5a)),
    ];

    /// <summary>A temperature as a colour, from a cold blue through straw to a hot orange.</summary>
    public static Color Temperature(double value, bool celsius)
    {
        if (celsius)
            value = value * 9 / 5 + 32;

        if (value <= Warmth[0].At)
            return Warmth[0].Colour;

        for (int i = 1; i < Warmth.Length; i++)
        {
            if (value <= Warmth[i].At)
                return Theme.Blend(Warmth[i - 1].Colour, Warmth[i].Colour, (value - Warmth[i - 1].At) / (Warmth[i].At - Warmth[i - 1].At));
        }

        return Warmth[^1].Colour;
    }
}

/// <summary>
/// The card under the panel's weather. Its top takes a tint from the weather
/// and says the one thing worth knowing: what is on its way, or else what it
/// is like now. When rain or snow is due within two hours, a strip shows how
/// much in each quarter hour. Under that, each on a tile: wind, humidity and
/// the sun's times; the next 12 hours as columns; and the week as rows, each
/// day's range drawn against the week's coldest and warmest.
/// It shows the reading the app already holds; opening it fetches nothing.
/// </summary>
internal sealed class WeatherCard(Func<WeatherSnapshot?> weather) : Card
{
    public override bool HasContent => weather() is { } reading && (reading.Hours.Count > 0 || reading.Days.Count > 0);

    public override CardImage Render(float scale) => Draw(weather() ?? throw new InvalidOperationException("No weather reading"), scale);

    /// <param name="scale">Device pixels per DIP: 1.25 at 120 DPI.</param>
    public static CardImage Draw(WeatherSnapshot weather, float scale)
    {
        var culture = CultureInfo.CurrentCulture;
        using var fonts = new CardFonts(scale);

        var hours = weather.Hours;
        var days = weather.Days;
        DateTime now = DateTime.Now;

        int edge = fonts.Px(8);    // from the card's edge to a tile, and between tiles
        int inner = fonts.Px(12);  // from a tile's edge to what is on it
        int column = fonts.Px(43);
        int width = 2 * (edge + inner) + column * 12;
        int tileLeft = edge;
        int tileWidth = width - 2 * edge;
        int left = edge + inner;
        int room = width - 2 * left;

        using var c = new CardCanvas(width, fonts.Px(780), fonts, Theme.Ground);
        int small = fonts.LineHeight(fonts.Small);
        int body = fonts.LineHeight(fonts.Body);
        int strong = fonts.LineHeight(fonts.Strong);
        int hair = Math.Max(1, fonts.Px(1));

        // ---- What is falling, or about to ----------------------------------

        // The quarter hour that has started and the seven after it.
        var soon = weather.Soon.Where(s => s.Time > now.AddMinutes(-15)).Take(8).ToList();
        var firstWet = soon.FirstOrDefault(s => s.Amount >= WeatherService.Wet);
        bool wetSoon = firstWet.Time != default;
        bool snow = wetSoon && WeatherService.Falling(firstWet.Time, hours) == "Snow";

        // With something due, the top of the card looks like that, not like
        // the dry sky there is for another few minutes.
        WeatherKind look = !wetSoon ? weather.Kind
            : snow ? WeatherKind.Snow
            : weather.Kind is WeatherKind.Thunder or WeatherKind.Drizzle ? weather.Kind
            : WeatherKind.Rain;
        Color tint = WeatherColours.Tint(look, weather.IsDay);
        Color accent = WeatherColours.Accent(look, weather.IsDay);
        Color falling = snow ? WeatherColours.Accent(WeatherKind.Snow, true) : WeatherColours.Rain;

        // ---- The top ---------------------------------------------------------

        int top = fonts.Px(14);
        int icon = fonts.Px(28);
        int head = fonts.LineHeight(fonts.Head);
        int words = head + hair + body;
        int barsTall = fonts.Px(34);
        int stripTall = wetSoon ? fonts.Px(10) + small + fonts.Px(6) + barsTall + fonts.Px(4) + small + fonts.Px(9) : 0;
        int band = top + Math.Max(icon, words) + (wetSoon ? fonts.Px(10) + stripTall + edge : fonts.Px(13));

        c.Fill(new RectangleF(0, 0, width, band), tint);
        c.Fill(new RectangleF(0, band - hair, width, hair), Theme.Blend(tint, accent, 0.14));
        c.Back = tint;

        int side = fonts.Px(16);
        using (var picture = WeatherIcons.Render(look, weather.IsDay, icon, accent))
            c.G.DrawImageUnscaled(picture, side, top + fonts.Px(1));

        // The place and the reading's age sit at the right; the words take
        // what is left.
        string updated = $"Updated {weather.FetchedUtc.ToLocalTime().ToString("t", culture)}";
        int rightWidth = Math.Min(width / 3, Math.Max(CardFonts.Width(weather.Place, fonts.Small), CardFonts.Width(updated, fonts.Small)));
        c.TextRight(CardFonts.Fit(weather.Place, fonts.Small, rightWidth), fonts.Small, width - side, top + fonts.Px(1), Theme.Ink2);
        c.TextRight(updated, fonts.Small, width - side, top + fonts.Px(2) + small, Theme.Ink3);

        int x = side + icon + fonts.Px(12);
        int wordsRoom = width - side - rightWidth - fonts.Px(14) - x;
        string? note = weather.RainNote;
        string sky = WeatherSnapshot.Describe(weather.Code);
        string temperature = Degrees(weather.Temperature);
        string under = note != null ? $"{sky} and {temperature} now" : $"{temperature} now";
        if (weather.FeelsLike is double feels)
            under += $", feels like {Degrees(feels)}";

        c.Text(CardFonts.Fit(note ?? sky, fonts.Head, wordsRoom), fonts.Head, x, top - fonts.Px(3), Theme.Ink);
        c.Text(CardFonts.Fit(under, fonts.Body, wordsRoom), fonts.Body, x, top - fonts.Px(3) + head + hair, Theme.Ink2);

        // ---- How much, quarter hour by quarter hour -------------------------

        if (wetSoon)
        {
            int y0 = top + Math.Max(icon, words) + fonts.Px(10);
            var box = new Rectangle(tileLeft, y0, tileWidth, stripTall);
            Color well = Theme.Blend(tint, Color.Black, 0.25);
            c.Fill(box, well, fonts.Px(8));
            c.Outline(box, Theme.Blend(tint, falling, 0.2), fonts.Px(8), hair);
            c.Back = well;

            int row = y0 + fonts.Px(10);
            c.Text($"{(snow ? "Snow" : "Rain")} over the next 2 hours", fonts.Small, left, row, Theme.Ink2);
            var most = soon.MaxBy(s => s.Amount);
            c.TextRight($"Heaviest around {most.Time.ToString("t", culture)}", fonts.Small, left + room, row, falling);

            // A light shower is drawn as one: the tallest bar only fills the
            // strip when it is real rain.
            const double RealRain = 1.0; // mm in a quarter hour
            double peak = Math.Max(RealRain, most.Amount);
            int barsTop = row + small + fonts.Px(6);
            int gap = fonts.Px(4);
            float each = (room - gap * (soon.Count - 1)) / (float)soon.Count;
            Color dry = Theme.Blend(well, falling, 0.22);
            for (int i = 0; i < soon.Count; i++)
            {
                bool wet = soon[i].Amount >= WeatherService.Wet;
                float tall = wet ? Math.Max(fonts.Px(3), (float)(soon[i].Amount / peak) * barsTall) : fonts.Px(2);
                c.Fill(new RectangleF(left + i * (each + gap), barsTop + barsTall - tall, each, tall), wet ? falling : dry, fonts.Px(2));
            }

            int axis = barsTop + barsTall + fonts.Px(4);
            c.Text("Now", fonts.Small, left, axis, Theme.Ink3);
            if (soon.Count >= 4)
            {
                int middle = soon.Count / 2;
                string at = soon[middle].Time.ToString("t", culture);
                c.Text(at, fonts.Small, (int)(left + middle * (each + gap) - gap / 2f - CardFonts.Width(at, fonts.Small) / 2f), axis, Theme.Ink3);
            }

            c.TextRight(soon[^1].Time.AddMinutes(15).ToString("t", culture), fonts.Small, left + room, axis, Theme.Ink3);
        }

        int y = band + edge;

        // Each section below sits on a tile of its own.
        Rectangle Tile(int tall)
        {
            var tile = new Rectangle(tileLeft, y, tileWidth, tall);
            c.Back = Theme.Ground;
            c.Tile(tile);
            c.Back = Theme.Tile;
            y += tall + edge;
            return tile;
        }

        // ---- Wind, humidity and the sun -------------------------------------

        var facts = new List<(string Label, string Value, Color? Dot)>();
        if (weather.Wind is double wind)
        {
            string from = weather.WindFrom is double degrees && wind >= 1 ? " " + WeatherSnapshot.Compass(degrees) : "";
            facts.Add(("Wind", $"{Math.Round(wind):0} {weather.WindUnit}{from}", null));
        }

        if (weather.Humidity is int humidity)
            facts.Add(("Humidity", $"{humidity}%", null));
        if (weather.Sunrise is DateTime rise)
            facts.Add(("Sunrise", rise.ToString("t", culture), WeatherColours.Sunrise));
        if (weather.Sunset is DateTime set)
            facts.Add(("Sunset", set.ToString("t", culture), WeatherColours.Sunset));

        if (facts.Count > 0)
        {
            var tile = Tile(fonts.Px(9) + small + hair + body + fonts.Px(9));
            int cell = room / facts.Count;
            for (int i = 0; i < facts.Count; i++)
            {
                int at = left + i * cell;
                if (i > 0)
                {
                    c.Fill(new RectangleF(at, tile.Y + fonts.Px(9), hair, tile.Height - fonts.Px(18)), Theme.TileEdge);
                    at += inner;
                }

                int label = at;
                if (facts[i].Dot is { } dot)
                {
                    int size = fonts.Px(6);
                    c.Fill(new RectangleF(at, tile.Y + fonts.Px(9) + (small - size) / 2f + hair, size, size), dot, size / 2f);
                    label += size + fonts.Px(5);
                }

                c.Text(facts[i].Label, fonts.Small, label, tile.Y + fonts.Px(9), Theme.Ink3);
                c.Text(CardFonts.Fit(facts[i].Value, fonts.Body, cell - inner - fonts.Px(4)), fonts.Body, at, tile.Y + fonts.Px(9) + small + hair, Theme.Ink);
            }
        }

        // ---- The next hours ---------------------------------------------------

        if (hours.Count > 0)
        {
            // The line of chances only takes room when some hour has one to show.
            bool anyChance = hours.Take(12).Any(hour => hour.RainChance >= 20);
            int hourIcon = fonts.Px(22);
            int columns = small + fonts.Px(5) + hourIcon + fonts.Px(5) + strong + (anyChance ? fonts.Px(2) + small : 0);
            var tile = Tile(fonts.Px(9) + small + fonts.Px(8) + columns + fonts.Px(10));

            c.Text("Next 12 hours", fonts.Small, left, tile.Y + fonts.Px(9), Theme.Ink3);
            int rowTop = tile.Y + fonts.Px(9) + small + fonts.Px(8);
            for (int i = 0; i < hours.Count && i < 12; i++)
            {
                var hour = hours[i];
                int at = left + i * column;
                int line = rowTop;

                bool current = i == 0 && Math.Abs((hour.Time - now).TotalMinutes) < 30;
                string label = current ? "Now" : Theme.Hour(hour.Time, culture, brief: true);
                c.TextCentred(label, fonts.Small, at, column, line, current ? Theme.Ink : Theme.Ink3);
                line += small + fonts.Px(5);

                using (var picture = WeatherIcons.Render(hour.Kind, hour.IsDay, hourIcon, WeatherColours.Accent(hour.Kind, hour.IsDay)))
                    c.G.DrawImageUnscaled(picture, at + (column - hourIcon) / 2, line);
                line += hourIcon + fonts.Px(5);

                c.TextCentred(Degrees(hour.Temperature), fonts.Strong, at, column, line, Theme.Ink);
                line += strong + fonts.Px(2);

                // A chance of rain worth knowing about, and none of the rest.
                if (hour.RainChance >= 20)
                    c.TextCentred($"{hour.RainChance}%", fonts.Small, at, column, line, hour.RainChance >= 50 ? WeatherColours.Rain : WeatherColours.RainFaint);
            }
        }

        // ---- The week ---------------------------------------------------------

        if (days.Count > 1)
        {
            int count = Math.Min(7, days.Count);
            int row = fonts.Px(25);
            var tile = Tile(fonts.Px(9) + small + fonts.Px(4) + row * count + fonts.Px(5));

            c.Text("This week", fonts.Small, left, tile.Y + fonts.Px(9), Theme.Ink3);
            int rowTop = tile.Y + fonts.Px(9) + small + fonts.Px(4);

            double coldest = days.Min(d => d.Low);
            double warmest = days.Max(d => d.High);
            double spread = Math.Max(1, warmest - coldest);

            int dayIcon = fonts.Px(18);
            int nameWidth = fonts.Px(84);
            int chanceWidth = fonts.Px(38);
            int figure = fonts.Px(32);
            int barLeft = left + nameWidth + dayIcon + fonts.Px(10) + chanceWidth + figure + fonts.Px(10);
            int barRight = left + room - figure - fonts.Px(10);
            int barWidth = Math.Max(fonts.Px(40), barRight - barLeft);
            int thick = Math.Max(3, fonts.Px(5));

            for (int i = 0; i < count; i++)
            {
                var day = days[i];
                int at = left;
                int line = rowTop + i * row;

                string name = i == 0 ? "Today" : day.Date.ToString("dddd", culture);
                c.TextRow(CardFonts.Fit(name, fonts.Body, nameWidth), fonts.Body, at, line, row, i == 0 ? Theme.Ink : Theme.Ink2);
                at += nameWidth;

                using (var picture = WeatherIcons.Render(day.Kind, true, dayIcon, WeatherColours.Accent(day.Kind, true)))
                    c.G.DrawImageUnscaled(picture, at, line + (row - dayIcon) / 2);
                at += dayIcon + fonts.Px(10);

                if (day.RainChance >= 20)
                    c.TextRow($"{day.RainChance}%", fonts.Small, at, line, row, day.RainChance >= 50 ? WeatherColours.Rain : WeatherColours.RainFaint);
                at += chanceWidth;

                c.TextRowRight(Degrees(day.Low), fonts.Body, at + figure, line, row, Theme.Ink2);

                // The day's range, placed within the week's, and coloured by
                // how cold its low and how warm its high are.
                float from = barLeft + (float)((day.Low - coldest) / spread) * barWidth;
                float to = barLeft + (float)((day.High - coldest) / spread) * barWidth;
                float barTop = line + (row - thick) / 2f;
                c.Fill(new RectangleF(barLeft, barTop, barWidth, thick), Theme.Track, thick / 2f);

                var range = new RectangleF(from, barTop, Math.Max(thick, to - from), thick);
                using (var shade = new LinearGradientBrush(
                    new RectangleF(range.X - 1, range.Y, range.Width + 2, range.Height),
                    WeatherColours.Temperature(day.Low, weather.Celsius),
                    WeatherColours.Temperature(day.High, weather.Celsius),
                    LinearGradientMode.Horizontal))
                using (var shape = CardCanvas.Rounded(range, thick / 2f))
                    c.G.FillPath(shade, shape);

                // Today's bar carries a dot where the temperature is now.
                if (i == 0)
                {
                    float dot = fonts.Px(10);
                    double within = Math.Clamp((weather.Temperature - coldest) / spread, 0, 1);
                    float centre = barLeft + (float)within * barWidth;
                    c.Fill(new RectangleF(centre - dot / 2f - 2, line + (row - dot) / 2f - 2, dot + 4, dot + 4), Theme.Tile, dot);
                    c.Fill(new RectangleF(centre - dot / 2f, line + (row - dot) / 2f, dot, dot), Theme.Ink, dot / 2f);
                }

                c.TextRowRight(Degrees(day.High), fonts.Body, left + room, line, row, Theme.Ink);
            }
        }

        return c.Finish(y);
    }

    // A real minus sign is as wide as a digit; a hyphen looks like a stray mark.
    private static string Degrees(double value)
    {
        int rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded.ToString(CultureInfo.InvariantCulture).Replace('-', '−') + "°";
    }
}
