using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// Draws the forecast card shown while the cursor rests on the panel's
/// weather: the next 12 hours as columns of time, icon, temperature and
/// chance of rain, under a line about rain on its way, if any.
/// </summary>
internal static class ForecastRenderer
{
    private static readonly Color Background = CheatSheetRenderer.Background;
    private static readonly Color Ink = Color.FromArgb(0xe9, 0xed, 0xf3);
    private static readonly Color Ink2 = Color.FromArgb(0xa9, 0xb3, 0xc2);
    private static readonly Color Ink3 = Color.FromArgb(0x7a, 0x85, 0x96);
    private static readonly Color Rain = Color.FromArgb(0x74, 0xa4, 0xff);
    private static readonly Color Line = Color.FromArgb(0x29, 0x30, 0x39);

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    /// <param name="scale">Device pixels per DIP: 1.25 at 120 DPI.</param>
    public static Bitmap Render(WeatherSnapshot weather, float scale)
    {
        float s = scale;
        string face = Glyphs.TextFontName;
        using var title = new Font(face, 16f * s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var note = new Font(face, 14f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var hour = new Font(face, 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var temperature = new Font(face, 15f * s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var chance = new Font(face, 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);

        var hours = weather.Hours;
        string heading = hours.Count > 0 ? $"Next {hours.Count} hours" : "Forecast";
        string place = weather.Place;
        string? rain = weather.RainNote;

        int pad = Px(20, s);
        int column = Px(54, s);
        int icon = Px(26, s);
        int gap = Px(6, s);
        int titleHeight = Height(title);
        int noteHeight = Height(note);
        int hourHeight = Height(hour);
        int temperatureHeight = Height(temperature);
        int chanceHeight = Height(chance);

        int headerWidth = Measure(heading, title) + Px(12, s) + Measure(place, hour);
        int width = Math.Max(headerWidth, Math.Max(rain != null ? Measure(rain, note) : 0, hours.Count * column)) + pad * 2;
        int top = pad + titleHeight + (rain != null ? Px(8, s) + noteHeight : 0) + Px(14, s);
        int height = top + Px(10, s) + hourHeight + gap + icon + gap + temperatureHeight + Px(4, s) + chanceHeight + pad;

        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int y = pad;
        Draw(g, heading, title, pad, y, Ink);
        Draw(g, place, hour, pad + Measure(heading, title) + Px(12, s), y + (titleHeight - hourHeight) - Px(1, s), Ink3);
        y += titleHeight;

        if (rain != null)
        {
            y += Px(8, s);
            Draw(g, rain, note, pad, y, Rain);
            y += noteHeight;
        }

        y += Px(14, s);
        using (var line = new SolidBrush(Line))
            g.FillRectangle(line, pad, y, width - pad * 2, Math.Max(1, Px(1, s)));
        y += Px(10, s);

        var culture = CultureInfo.CurrentCulture;
        for (int i = 0; i < hours.Count; i++)
        {
            var h = hours[i];
            int x = pad + i * column;
            int cy = y;

            string label = i == 0 && Math.Abs((h.Time - DateTime.Now).TotalMinutes) < 30 ? "Now" : h.Time.ToString("h tt", culture);
            Centred(g, label, hour, x, column, cy, Ink2);
            cy += hourHeight + gap;

            using (var picture = WeatherIcons.Render(h.Kind, h.IsDay, icon, Ink))
                g.DrawImage(picture, new Rectangle(x + (column - icon) / 2, cy, icon, icon));
            cy += icon + gap;

            Centred(g, Degrees(h.Temperature), temperature, x, column, cy, Ink);
            cy += temperatureHeight + Px(4, s);

            if (h.RainChance >= 20)
                Centred(g, $"{h.RainChance}%", chance, x, column, cy, Rain);
        }

        return bitmap;
    }

    private static string Degrees(double value)
    {
        int rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded.ToString(CultureInfo.InvariantCulture).Replace('-', '−') + "°";
    }

    private static void Draw(Graphics g, string text, Font font, int x, int y, Color color) =>
        TextRenderer.DrawText(g, text, font, new Point(x, y), color, Background, Flags);

    private static void Centred(Graphics g, string text, Font font, int x, int width, int y, Color color) =>
        Draw(g, text, font, x + (width - Measure(text, font)) / 2, y, color);

    private static int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, Flags).Width;

    private static int Height(Font font) => TextRenderer.MeasureText("Ag", font, Size.Empty, Flags).Height;

    private static int Px(float dips, float scale) => (int)MathF.Round(dips * scale);
}
