using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// The card under the panel's weather: the conditions now, a line about rain
/// on its way if there is any, the next 12 hours as columns, and the week as
/// rows, each day's range drawn against the week's coldest and warmest.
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
        int pad = fonts.Px(14);
        int column = fonts.Px(44);
        int width = pad * 2 + column * 12;

        using var c = new CardCanvas(width, fonts.Px(620), fonts);
        int y = pad;

        // ---- Now ----------------------------------------------------------

        int icon = fonts.Px(40);
        using (var picture = WeatherIcons.Render(weather.Kind, weather.IsDay, icon, Theme.Ink))
            c.G.DrawImageUnscaled(picture, pad, y + fonts.Px(2));

        int x = pad + icon + fonts.Px(10);
        string temperature = Degrees(weather.Temperature);
        c.Text(temperature, fonts.Large, x, y + fonts.Px(3), Theme.Ink);
        x += CardFonts.Width(temperature, fonts.Large) + fonts.Px(14);

        var details = new List<string>();
        if (weather.FeelsLike is double feels)
            details.Add($"Feels like {Degrees(feels)}");
        if (weather.Wind is double wind)
        {
            string from = weather.WindFrom is double degrees && wind >= 1 ? " " + WeatherSnapshot.Compass(degrees) : "";
            details.Add($"Wind {Math.Round(wind):0} {weather.WindUnit}{from}");
        }
        if (weather.Humidity is int humidity)
            details.Add($"Humidity {humidity}%");

        var sun = new List<string>();
        if (weather.Sunrise is DateTime rise)
            sun.Add($"Sunrise {rise.ToString("t", culture)}");
        if (weather.Sunset is DateTime set)
            sun.Add($"Sunset {set.ToString("t", culture)}");

        // The place and the reading's age sit at the right; the lines about
        // now take what is left.
        string updated = $"Updated {weather.FetchedUtc.ToLocalTime().ToString("t", culture)}";
        int rightWidth = Math.Min(width / 3, Math.Max(CardFonts.Width(weather.Place, fonts.Small), CardFonts.Width(updated, fonts.Small)));
        int room = width - pad - rightWidth - fonts.Px(14) - x;

        int line = y + fonts.Px(1);
        c.Text(CardFonts.Fit(WeatherSnapshot.Describe(weather.Code), fonts.Strong, room), fonts.Strong, x, line, Theme.Ink);
        line += fonts.LineHeight(fonts.Strong) + fonts.Px(1);
        if (details.Count > 0)
        {
            c.Text(CardFonts.Fit(string.Join("  ·  ", details), fonts.Small, room), fonts.Small, x, line, Theme.Ink2);
            line += fonts.LineHeight(fonts.Small) + fonts.Px(1);
        }

        if (sun.Count > 0)
            c.Text(CardFonts.Fit(string.Join("  ·  ", sun), fonts.Small, room), fonts.Small, x, line, Theme.Ink3);

        c.TextRight(CardFonts.Fit(weather.Place, fonts.Small, rightWidth), fonts.Small, width - pad, y + fonts.Px(2), Theme.Ink2);
        c.TextRight(updated, fonts.Small, width - pad, y + fonts.Px(3) + fonts.LineHeight(fonts.Small), Theme.Ink3);

        y += icon + fonts.Px(8);

        if (weather.RainNote is { } rain)
        {
            y += fonts.Px(6);
            c.Text(rain, fonts.Strong, pad, y, Theme.Ink);
            y += fonts.LineHeight(fonts.Strong) + fonts.Px(6);
        }

        // ---- The next hours -----------------------------------------------

        if (hours.Count > 0)
        {
            y += fonts.Px(4);
            c.Rule(pad, y, width - 2 * pad);
            y += fonts.Px(10);

            int small = fonts.LineHeight(fonts.Small);
            int hourIcon = fonts.Px(22);
            for (int i = 0; i < hours.Count && i < 12; i++)
            {
                var hour = hours[i];
                int left = pad + i * column;
                int top = y;

                bool now = i == 0 && Math.Abs((hour.Time - DateTime.Now).TotalMinutes) < 30;
                string label = now ? "Now" : Theme.Hour(hour.Time, culture, brief: true);
                c.TextCentred(label, fonts.Small, left, column, top, now ? Theme.Ink : Theme.Ink3);
                top += small + fonts.Px(5);

                using (var picture = WeatherIcons.Render(hour.Kind, hour.IsDay, hourIcon, Theme.Ink))
                    c.G.DrawImageUnscaled(picture, left + (column - hourIcon) / 2, top);
                top += hourIcon + fonts.Px(5);

                c.TextCentred(Degrees(hour.Temperature), fonts.Strong, left, column, top, Theme.Ink);
                top += fonts.LineHeight(fonts.Strong) + fonts.Px(2);

                // A chance of rain worth knowing about, and none of the rest.
                if (hour.RainChance >= 20)
                    c.TextCentred($"{hour.RainChance}%", fonts.Small, left, column, top, hour.RainChance >= 50 ? Theme.Ink : Theme.Ink2);
            }

            // The line of chances only takes room when some hour has one to show.
            bool anyChance = hours.Take(12).Any(hour => hour.RainChance >= 20);
            y += small + fonts.Px(5) + hourIcon + fonts.Px(5) + fonts.LineHeight(fonts.Strong) + (anyChance ? fonts.Px(2) + small : 0) + fonts.Px(8);
        }

        // ---- The week -----------------------------------------------------

        if (days.Count > 1)
        {
            c.Rule(pad, y, width - 2 * pad);
            y += fonts.Px(6);

            double coldest = days.Min(d => d.Low);
            double warmest = days.Max(d => d.High);
            double spread = Math.Max(1, warmest - coldest);

            int row = fonts.Px(25);
            int dayIcon = fonts.Px(18);
            int nameWidth = fonts.Px(86);
            int chanceWidth = fonts.Px(40);
            int figure = fonts.Px(34);
            int barLeft = pad + nameWidth + dayIcon + fonts.Px(10) + chanceWidth + figure + fonts.Px(10);
            int barRight = width - pad - figure - fonts.Px(10);
            int barWidth = Math.Max(fonts.Px(40), barRight - barLeft);
            int thick = Math.Max(3, fonts.Px(4));

            for (int i = 0; i < days.Count && i < 7; i++)
            {
                var day = days[i];
                int left = pad;

                string name = i == 0 ? "Today" : day.Date.ToString("dddd", culture);
                c.TextRow(CardFonts.Fit(name, fonts.Body, nameWidth), fonts.Body, left, y, row, i == 0 ? Theme.Ink : Theme.Ink2);
                left += nameWidth;

                using (var picture = WeatherIcons.Render(day.Kind, true, dayIcon, Theme.Ink))
                    c.G.DrawImageUnscaled(picture, left, y + (row - dayIcon) / 2);
                left += dayIcon + fonts.Px(10);

                if (day.RainChance >= 20)
                    c.TextRow($"{day.RainChance}%", fonts.Small, left, y, row, day.RainChance >= 50 ? Theme.Ink : Theme.Ink3);
                left += chanceWidth;

                c.TextRowRight(Degrees(day.Low), fonts.Body, left + figure, y, row, Theme.Ink2);

                // The day's range, placed within the week's.
                float from = barLeft + (float)((day.Low - coldest) / spread) * barWidth;
                float to = barLeft + (float)((day.High - coldest) / spread) * barWidth;
                float barTop = y + (row - thick) / 2f;
                c.Fill(new RectangleF(barLeft, barTop, barWidth, thick), Theme.Track, thick / 2f);
                c.Fill(new RectangleF(from, barTop, Math.Max(thick, to - from), thick), Theme.Fill, thick / 2f);

                // Today's bar carries a dot where the temperature is now.
                if (i == 0)
                {
                    float dot = fonts.Px(10);
                    double within = Math.Clamp((weather.Temperature - coldest) / spread, 0, 1);
                    float centre = barLeft + (float)within * barWidth;
                    c.Fill(new RectangleF(centre - dot / 2f - 2, y + (row - dot) / 2f - 2, dot + 4, dot + 4), Theme.Surface, dot);
                    c.Fill(new RectangleF(centre - dot / 2f, y + (row - dot) / 2f, dot, dot), Theme.Ink, dot / 2f);
                }

                c.TextRowRight(Degrees(day.High), fonts.Body, width - pad, y, row, Theme.Ink);
                y += row;
            }

            y -= fonts.Px(4);
        }

        return c.Finish(y + pad);
    }

    // A real minus sign is as wide as a digit; a hyphen looks like a stray mark.
    private static string Degrees(double value)
    {
        int rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded.ToString(CultureInfo.InvariantCulture).Replace('-', '−') + "°";
    }
}
