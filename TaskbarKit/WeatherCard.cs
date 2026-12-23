using System.Drawing.Drawing2D;
using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// The few colours the weather brings to its card. Everything else on a card
/// is grey, so these only go where they say something: an icon's weather, rain
/// and the chance of it, and how warm an hour or a day is.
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
/// The card under the panel's weather. Its top is the sky as it is now
/// (<see cref="SkyScene"/>), with the temperature large on it and the one
/// thing worth knowing: what is on its way, or else what it is like. When
/// rain or snow is due within two hours, a strip shows how much in each
/// quarter hour. Under that, on tiles: the next 12 hours as a curve with the
/// chance of rain standing behind it; the wind, the sun's way across the day
/// and the humidity; and the week as a row of columns, each day's range
/// floating between the week's warmest and coldest.
/// It shows the reading the app already holds; opening it fetches nothing.
/// </summary>
internal sealed class WeatherCard(Func<WeatherSnapshot?> weather) : Card
{
    public override bool HasContent => weather() is { } reading && (reading.Hours.Count > 0 || reading.Days.Count > 0);

    public override CardImage Render(float scale) => Draw(weather() ?? throw new InvalidOperationException("No weather reading"), scale);

    /// <param name="scale">Device pixels per DIP: 1.25 at 120 DPI.</param>
    /// <param name="at">The time to draw it for, when that isn't now.</param>
    public static CardImage Draw(WeatherSnapshot weather, float scale, DateTime? at = null)
    {
        using var fonts = new CardFonts(scale);
        return new Drawing(weather, fonts, at ?? DateTime.Now).Draw();
    }

    /// <summary>One drawing of the card: what its parts share.</summary>
    private sealed class Drawing
    {
        private const int Hours = 12;
        private const int Days = 7;

        private readonly WeatherSnapshot _weather;
        private readonly CardFonts _fonts;
        private readonly DateTime _now;
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
        private readonly int _edge;
        private readonly int _inner;
        private readonly int _column;
        private readonly int _width;
        private readonly int _small;
        private readonly int _strong;
        private readonly int _hair;
        private CardCanvas _c = null!;
        private int _y;

        public Drawing(WeatherSnapshot weather, CardFonts fonts, DateTime now)
        {
            _weather = weather;
            _fonts = fonts;
            _now = now;
            _edge = Px(8);
            _inner = Px(12);
            _column = Px(46);
            _width = 2 * (_edge + _inner) + _column * Hours;
            _small = fonts.LineHeight(fonts.Small);
            _strong = fonts.LineHeight(fonts.Strong);
            _hair = Math.Max(1, Px(1));
        }

        private int Px(float dips) => _fonts.Px(dips);

        private int Left => _edge + _inner;

        private int Room => _width - 2 * Left;

        public CardImage Draw()
        {
            using var canvas = new CardCanvas(_width, Px(860), _fonts);
            _c = canvas;
            Top();
            Soon();
            NextHours();
            Facts();
            Week();
            return canvas.Finish(_y);
        }

        // ---- The sky, and the words on it ------------------------------------

        private void Top()
        {
            int tall = Px(188);
            SkyScene.Paint(_c.G, new RectangleF(0, 0, _width, tall), SkyScene.Sky.Of(_weather, _now), _fonts.Scale, Theme.Ground);

            int side = Px(22);
            int room = _width / 2 + Px(40);
            string? note = _weather.RainNote;
            string sky = WeatherSnapshot.Describe(_weather.Code);
            string under = note != null ? sky : "";
            if (_weather.FeelsLike is double feels)
                under += under.Length > 0 ? $", feels like {Degrees(feels)}" : $"Feels like {Degrees(feels)}";

            // Large type carries a lot of empty space above it.
            int hero = _fonts.LineHeight(_fonts.Hero);
            int y = -Px(3);
            _c.TextOver(Degrees(_weather.Temperature), _fonts.Hero, side - Px(3), y, Color.White);
            y += hero - Px(5);
            _c.TextOver(CardFonts.Fit(note ?? sky, _fonts.Head, room), _fonts.Head, side, y, Color.White);
            y += _fonts.LineHeight(_fonts.Head) + _hair;
            _c.TextOver(CardFonts.Fit(under, _fonts.Body, room), _fonts.Body, side, y, Color.FromArgb(0xd8, 0xd8, 0xd8));

            // The place and the reading's age, on the dark of the ground.
            // A long name gives way to the age, which says whether to trust the rest.
            string age = $"  ·  {_weather.FetchedUtc.ToLocalTime().ToString("t", _culture)}";
            string about = CardFonts.Fit(_weather.Place, _fonts.Small, _width / 2 - side - CardFonts.Width(age, _fonts.Small)) + age;
            _c.TextOver(about, _fonts.Small, _width - Px(18) - CardFonts.Width(about, _fonts.Small), tall - _small - Px(1), Theme.Ink2);
            _y = tall + Px(5);
        }

        // Each section below the sky sits on a tile of its own.
        private Rectangle Tile(int tall)
        {
            var tile = new Rectangle(_edge, _y, _width - 2 * _edge, tall);
            _c.Tile(tile);
            _c.Back = Theme.Tile;
            _y += tall + _edge;
            return tile;
        }

        // ---- How much is about to fall, quarter hour by quarter hour ----------

        private void Soon()
        {
            // The quarter hour that has started and the seven after it.
            var soon = _weather.Soon.Where(s => s.Time > _now.AddMinutes(-15)).Take(8).ToList();
            var firstWet = soon.FirstOrDefault(s => s.Amount >= WeatherService.Wet);
            if (firstWet.Time == default)
                return;

            bool snow = WeatherService.Falling(firstWet.Time, _weather.Hours) == "Snow";
            Color falling = snow ? WeatherColours.Accent(WeatherKind.Snow, true) : WeatherColours.Rain;
            int barsTall = Px(34);
            var tile = Tile(Px(10) + _small + Px(7) + barsTall + Px(4) + _small + Px(8));

            int row = tile.Y + Px(10);
            _c.Text($"{(snow ? "Snow" : "Rain")} over the next 2 hours", _fonts.Small, Left, row, Theme.Ink3);
            var most = soon.MaxBy(s => s.Amount);
            _c.TextRight($"Heaviest around {most.Time.ToString("t", _culture)}", _fonts.Small, Left + Room, row, falling);

            // A light shower is drawn as one: the tallest bar only fills the
            // strip when it is real rain.
            const double RealRain = 1.0; // mm in a quarter hour
            double peak = Math.Max(RealRain, most.Amount);
            int barsTop = row + _small + Px(7);
            int gap = Px(4);
            float each = (Room - gap * (soon.Count - 1)) / (float)soon.Count;
            for (int i = 0; i < soon.Count; i++)
            {
                bool wet = soon[i].Amount >= WeatherService.Wet;
                float tall = wet ? Math.Max(Px(4), (float)(soon[i].Amount / peak) * barsTall) : Px(2);
                var bar = new RectangleF(Left + i * (each + gap), barsTop + barsTall - tall, each, tall);
                if (wet)
                    Column(bar, falling, Theme.Blend(Theme.Tile, falling, 0.45), Px(3));
                else
                    _c.Fill(bar, Theme.Track, Px(1));
            }

            int axis = barsTop + barsTall + Px(4);
            _c.Text("Now", _fonts.Small, Left, axis, Theme.Ink3);
            if (soon.Count >= 4)
            {
                int middle = soon.Count / 2;
                string at = soon[middle].Time.ToString("t", _culture);
                _c.Text(at, _fonts.Small, (int)(Left + middle * (each + gap) - gap / 2f - CardFonts.Width(at, _fonts.Small) / 2f), axis, Theme.Ink3);
            }

            _c.TextRight(soon[^1].Time.AddMinutes(15).ToString("t", _culture), _fonts.Small, Left + Room, axis, Theme.Ink3);
        }

        // ---- The next hours ---------------------------------------------------

        private void NextHours()
        {
            var hours = _weather.Hours.Take(Hours).ToList();
            if (hours.Count < 2)
                return;

            // The line of chances only takes room when some hour has one to show.
            bool anyChance = hours.Any(hour => hour.RainChance >= 20);
            int icon = Px(22);
            int curveTall = Px(40);
            int plotTall = _strong + Px(6) + curveTall + Px(12);
            var tile = Tile(Px(12) + plotTall + icon + Px(3) + (anyChance ? _small : 0) + Px(3) + _small + Px(9));

            int plotTop = tile.Y + Px(12);
            int plotBottom = plotTop + plotTall;
            int curveTop = plotTop + _strong + Px(6);

            // A day that hardly changes is drawn nearly flat.
            double low = hours.Min(hour => hour.Temperature), high = hours.Max(hour => hour.Temperature);
            double least = _weather.Celsius ? 5 : 9;
            double slack = Math.Max(0, least - (high - low)) / 2;
            low -= slack;
            high += slack;
            var points = new PointF[hours.Count];
            for (int i = 0; i < points.Length; i++)
                points[i] = new PointF(Left + (i + 0.5f) * _column, curveTop + (float)((high - hours[i].Temperature) / (high - low)) * curveTall);

            // The chance of rain stands behind the curve.
            for (int i = 0; i < hours.Count; i++)
            {
                if (hours[i].RainChance < 20)
                    continue;

                float tall = hours[i].RainChance / 100f * (plotTall - _strong);
                Column(new RectangleF(Left + i * _column + Px(5), plotBottom - tall, _column - Px(10), tall),
                    Theme.Blend(Theme.Tile, WeatherColours.Rain, 0.30), Theme.Blend(Theme.Tile, WeatherColours.Rain, 0.10), Px(4));
            }

            Curve(points, hours.Select(hour => WeatherColours.Temperature(hour.Temperature, _weather.Celsius)).ToArray(), plotBottom);

            int iconTop = plotBottom + Px(2);
            int chanceTop = iconTop + icon + Px(1);
            int labelTop = chanceTop + (anyChance ? _small : 0) + Px(3);
            for (int i = 0; i < hours.Count; i++)
            {
                var hour = hours[i];
                int at = Left + i * _column;
                bool current = i == 0 && Math.Abs((hour.Time - _now).TotalMinutes) < 60;

                // The figure is set over whatever is behind it: tile, rain or curve.
                string degrees = Degrees(hour.Temperature);
                _c.TextOver(degrees, _fonts.Strong, at + (_column - CardFonts.Width(degrees, _fonts.Strong)) / 2 + Px(1), (int)points[i].Y - _strong - Px(5), Theme.Ink);

                using (var picture = WeatherIcons.Render(hour.Kind, hour.IsDay, icon, WeatherColours.Accent(hour.Kind, hour.IsDay)))
                    _c.G.DrawImageUnscaled(picture, at + (_column - icon) / 2, iconTop);

                // A chance of rain worth knowing about, and none of the rest.
                if (hour.RainChance >= 20)
                    _c.TextCentred($"{hour.RainChance}%", _fonts.Small, at, _column, chanceTop, WeatherColours.Rain);

                string label = current ? "Now" : Theme.Hour(hour.Time, _culture, brief: true);
                _c.TextCentred(label, _fonts.Small, at, _column, labelTop, current ? Theme.Ink : Theme.Ink3);
            }

            // Where it is now, ringed so it shows against the line. An old
            // reading starts at an hour that has gone, and has no such place.
            if (Math.Abs((hours[0].Time - _now).TotalMinutes) >= 60)
                return;

            float dot = Px(10);
            _c.Fill(new RectangleF(points[0].X - dot / 2 - Px(2), points[0].Y - dot / 2 - Px(2), dot + 2 * Px(2), dot + 2 * Px(2)), Theme.Tile, dot);
            _c.Fill(new RectangleF(points[0].X - dot / 2, points[0].Y - dot / 2, dot, dot), Theme.Ink, dot / 2);
        }

        // A smooth line through the points, level at each of them so it never
        // rises above the hours it joins, over a wash of its own light.
        private void Curve(PointF[] points, Color[] colours, int bottom)
        {
            var bends = new List<PointF> { points[0] };
            for (int i = 1; i < points.Length; i++)
            {
                float middle = (points[i - 1].X + points[i].X) / 2;
                bends.Add(new PointF(middle, points[i - 1].Y));
                bends.Add(new PointF(middle, points[i].Y));
                bends.Add(points[i]);
            }

            float from = points[0].X, to = points[^1].X;
            using var line = new GraphicsPath();
            line.AddBeziers(bends.ToArray());
            using (var under = (GraphicsPath)line.Clone())
            {
                under.AddLine(to, bottom, from, bottom);
                under.CloseFigure();
                float top = points.Min(p => p.Y);
                Color wash = colours[colours.Length / 2];
                using var glow = new LinearGradientBrush(new RectangleF(from, top - 1, to - from, bottom - top + 2), Color.FromArgb(64, wash), Color.FromArgb(0, wash), LinearGradientMode.Vertical);
                _c.G.FillPath(glow, under);
            }

            using var ink = new LinearGradientBrush(new RectangleF(from - 2, 0, to - from + 4, 10), colours[0], colours[^1], LinearGradientMode.Horizontal)
            {
                InterpolationColors = new ColorBlend
                {
                    Colors = colours,
                    Positions = Enumerable.Range(0, colours.Length).Select(i => i / (float)(colours.Length - 1)).ToArray(),
                },
            };
            using var pen = new Pen(ink, 3f * _fonts.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            _c.G.DrawPath(pen, line);
        }

        // ---- The wind, the sun and the damp -----------------------------------

        private void Facts()
        {
            var facts = new List<Action<Rectangle>>();
            if (_weather.Wind is double wind)
                facts.Add(box => Wind(box, wind));
            if (_weather.Sunrise is DateTime rise && _weather.Sunset is DateTime set)
                facts.Add(box => SunsWay(box, rise, set));
            if (_weather.Humidity is int humidity)
                facts.Add(box => Humidity(box, humidity));
            if (facts.Count == 0)
                return;

            int tall = Px(84);
            float each = (_width - 2 * _edge - (facts.Count - 1) * _edge) / (float)facts.Count;
            for (int i = 0; i < facts.Count; i++)
            {
                int left = _edge + (int)MathF.Round(i * (each + _edge));
                var box = new Rectangle(left, _y, _edge + (int)MathF.Round(i * (each + _edge) + each) - left, tall);
                _c.Tile(box);
                _c.Back = Theme.Tile;
                facts[i](box);
            }

            _y += tall + _edge;
        }

        // A compass whose needle points the way the air is going.
        private void Wind(Rectangle box, double wind)
        {
            float r = Px(28), cx = box.X + Px(14) + r, cy = box.Y + box.Height / 2f;
            var g = _c.G;
            using (var rim = new Pen(Theme.Track, 1.5f * _fonts.Scale))
                g.DrawEllipse(rim, cx - r, cy - r, r * 2, r * 2);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * MathF.PI / 4, dx = MathF.Sin(angle), dy = -MathF.Cos(angle);
                using var tick = new Pen(i == 0 ? Theme.Ink : Theme.Ink3, (i % 2 == 0 ? 2f : 1.2f) * _fonts.Scale);
                float inside = r - Px(i % 2 == 0 ? 7 : 5), outside = r - Px(2);
                g.DrawLine(tick, cx + dx * inside, cy + dy * inside, cx + dx * outside, cy + dy * outside);
            }

            bool still = Math.Round(wind) < 1;
            if (_weather.WindFrom is double from && !still)
            {
                var state = g.Save();
                g.TranslateTransform(cx, cy);
                g.RotateTransform((float)from + 180);
                float u = _fonts.Scale;
                using var brush = new SolidBrush(Theme.Ink);
                g.FillPolygon(brush, (PointF[])[new(0, -16 * u), new(8 * u, 13 * u), new(0, 8 * u), new(-8 * u, 13 * u)]);
                g.Restore(state);
            }

            int x = (int)(cx + r) + Px(14);
            string way = _weather.WindFrom is double degrees && !still ? $"From {WeatherSnapshot.Compass(degrees)}" : "";
            Fact(x, box, "Wind", still ? "Calm" : $"{Math.Round(wind):0} {_weather.WindUnit}", way);
        }

        private void Humidity(Rectangle box, int humidity)
        {
            int x = box.X + Px(16), wide = box.Width - Px(32);
            Fact(x, box, "Humidity", $"{humidity}%", null);
            int thick = Px(6);
            _c.Bar(x, box.Bottom - Px(16) - thick, wide, thick, humidity / 100.0, WeatherColours.Rain);
        }

        // A label, what it says, and a quieter line under it. With null for
        // that line, the two others make room for something drawn there.
        private void Fact(int x, Rectangle box, string label, string value, string? under)
        {
            int head = _fonts.LineHeight(_fonts.Head);
            int tall = _small + head + (under is { Length: > 0 } ? _small : 0);
            int y = under == null ? box.Y + Px(10) : box.Y + (box.Height - tall) / 2;
            int room = box.Right - x - Px(8);
            _c.Text(label, _fonts.Small, x, y, Theme.Ink3);
            _c.Text(CardFonts.Fit(value, _fonts.Head, room), _fonts.Head, x, y + _small, Theme.Ink);
            if (under is { Length: > 0 })
                _c.Text(CardFonts.Fit(under, _fonts.Small, room), _fonts.Small, x, y + _small + head, Theme.Ink3);
        }

        // The sun's way over the day, walked as far as it has come.
        private void SunsWay(Rectangle box, DateTime rise, DateTime set)
        {
            var sky = SkyScene.Sky.Of(_weather, _now);
            if (sky.AlwaysUp || sky.NeverUp)
            {
                Fact(box.X + Px(16), box, "Sun", sky.AlwaysUp ? "Up all day" : "Down all day", "");
                return;
            }

            float left = box.X + Px(22), right = box.Right - Px(22);
            float foot = box.Bottom - Px(12) - _small, rises = Px(38);
            PointF On(double t) => new((float)(left + (right - left) * t), (float)(foot - Math.Sin(Math.PI * t) * rises));

            var way = Enumerable.Range(0, 41).Select(i => On(i / 40.0)).ToArray();
            using (var ahead = new Pen(Theme.Track, 2.5f * _fonts.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                _c.G.DrawLines(ahead, way);

            double along = Math.Clamp((_now - rise) / (set - rise), 0, 1);
            bool up = _now >= rise && _now < set;
            if (up && along > 0.01)
            {
                var walked = Enumerable.Range(0, 41).Select(i => On(along * i / 40.0)).ToArray();
                using var ink = new LinearGradientBrush(new RectangleF(left - 2, foot - rises, right - left + 4, rises + 2), WeatherColours.Sunset, WeatherColours.Sunrise, LinearGradientMode.Horizontal);
                using var pen = new Pen(ink, 2.5f * _fonts.Scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                _c.G.DrawLines(pen, walked);

                var sun = On(along);
                float dot = Px(10);
                Theme.Glow(_c.G, sun, Px(14), Color.FromArgb(110, WeatherColours.Sunrise));
                _c.Fill(new RectangleF(sun.X - dot / 2, sun.Y - dot / 2, dot, dot), WeatherColours.Sunrise, dot / 2);
            }

            var next = up ? set : _now < rise ? rise : rise.AddDays(1);
            var wait = next - _now;
            string until = wait.TotalMinutes < 60 ? $"{Math.Max(1, (int)wait.TotalMinutes)} min" : $"{(int)wait.TotalHours} h {wait.Minutes} min";
            int y = (int)foot - _small - _small + Px(1);
            _c.TextCentred(up ? "Sets in" : "Rises in", _fonts.Small, box.X, box.Width, y, Theme.Ink3);
            _c.TextCentred(until, _fonts.Small, box.X, box.Width, y + _small, Theme.Ink);

            int row = (int)foot + Px(4);
            _c.Text(rise.ToString("t", _culture), _fonts.Small, box.X + Px(12), row, Theme.Ink2);
            _c.TextRight(set.ToString("t", _culture), _fonts.Small, box.Right - Px(12), row, Theme.Ink2);
        }

        // ---- The week ---------------------------------------------------------

        private void Week()
        {
            var days = _weather.Days.Take(Days).ToList();
            if (days.Count < 2)
                return;

            double coldest = days.Min(day => day.Low), warmest = days.Max(day => day.High);
            double spread = Math.Max(1, warmest - coldest);
            bool anyChance = days.Any(day => day.RainChance >= 20);
            int icon = Px(24), body = _fonts.LineHeight(_fonts.Body);
            int plot = Px(58), thick = Px(9);
            int above = Px(10) + body + Px(5) + icon + (anyChance ? _small : 0) + Px(4);
            var tile = Tile(above + _strong + Px(3) + plot + Px(3) + body + Px(9));

            float each = (tile.Width - Px(8)) / (float)days.Count;
            int top = tile.Y + above + _strong + Px(3);
            for (int i = 0; i < days.Count; i++)
            {
                var day = days[i];
                int left = tile.X + Px(4) + (int)MathF.Round(i * each), wide = (int)each;

                // Today stands on a lighter block.
                if (i == 0)
                {
                    _c.Fill(new RectangleF(left, tile.Y + Px(4), wide, tile.Height - Px(8)), Theme.TileEdge, Px(6));
                    _c.Back = Theme.TileEdge;
                }

                int y = tile.Y + Px(10);
                _c.TextCentred(i == 0 ? "Today" : day.Date.ToString("ddd", _culture), i == 0 ? _fonts.Strong : _fonts.Body, left, wide, y, i == 0 ? Theme.Ink : Theme.Ink2);
                y += body + Px(5);
                using (var picture = WeatherIcons.Render(day.Kind, true, icon, WeatherColours.Accent(day.Kind, true)))
                    _c.G.DrawImageUnscaled(picture, left + (wide - icon) / 2, y);
                if (day.RainChance >= 20)
                    _c.TextCentred($"{day.RainChance}%", _fonts.Small, left, wide, y + icon + _hair, WeatherColours.Rain);

                float from = top + (float)((warmest - day.High) / spread) * (plot - thick);
                float to = top + (float)((warmest - day.Low) / spread) * (plot - thick) + thick;
                Column(new RectangleF(left + (wide - thick) / 2f, from, thick, to - from),
                    WeatherColours.Temperature(day.High, _weather.Celsius), WeatherColours.Temperature(day.Low, _weather.Celsius), thick / 2f);
                _c.TextCentred(Degrees(day.High), _fonts.Strong, left + Px(1), wide, (int)from - _strong - Px(2), Theme.Ink);
                _c.TextCentred(Degrees(day.Low), _fonts.Body, left + Px(1), wide, (int)to + Px(2), Theme.Ink3);
                _c.Back = Theme.Tile;
            }
        }

        /// <summary>A bar standing up, one colour at its top and another at its foot.</summary>
        private void Column(RectangleF box, Color top, Color foot, float radius)
        {
            if (box.Height < 1)
                return;

            using var shade = new LinearGradientBrush(new RectangleF(box.X, box.Y - 1, box.Width, box.Height + 2), top, foot, LinearGradientMode.Vertical);
            using var shape = CardCanvas.Rounded(box, radius);
            _c.G.FillPath(shade, shape);
        }
    }

    // A real minus sign is as wide as a digit; a hyphen looks like a stray mark.
    private static string Degrees(double value)
    {
        int rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded.ToString(CultureInfo.InvariantCulture).Replace('-', '−') + "°";
    }
}
