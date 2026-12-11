using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace TaskbarKit;

/// <summary>The weather half of the panel, already turned into the text it shows.</summary>
internal sealed record WeatherView(WeatherKind Kind, bool IsDay, string Temperature, string Low, string High, float Position);

/// <summary>
/// State from the rest of the app that the panel shows next to the clock: a
/// muted microphone, the output device and its volume ("38%" or "Muted"), and
/// the system meter. Null parts are left out.
/// </summary>
internal sealed record PanelStatus(bool MicMuted, string? AudioGlyph = null, string? Volume = null, MeterView? Meters = null, MediaView? Media = null)
{
    public static readonly PanelStatus None = new(false);
}

/// <summary>
/// Where one part of a rendered panel lies, as distances from the panel's left
/// edge in pixels. Only parts that are shown get one.
/// </summary>
internal readonly record struct PanelSpan(PanelPart Part, float Left, float Right);

/// <summary>
/// Everything the panel shows, as text. Two contents that compare equal draw
/// the same picture, which is how the panel knows when it has nothing to redraw.
/// <paramref name="Hover"/> is the part under the cursor, which is drawn lit.
/// A bar on another monitor can leave the clock out with <paramref name="Clock"/>.
/// </summary>
internal sealed record PanelContent(string Time, string Meridiem, string Day, string Date, WeatherView? Weather, PanelStatus Status, PanelPart Hover = PanelPart.None, bool Clock = true)
{
    // An old reading is worse than none: after this long the weather half is
    // left out until a fresh one arrives.
    private static readonly TimeSpan WeatherGoesStaleAfter = TimeSpan.FromHours(2);

    public static PanelContent Create(DateTime now, WeatherSnapshot? weather, PanelStatus? status = null, PanelPart hover = PanelPart.None, bool clock = true)
    {
        var culture = CultureInfo.CurrentCulture;
        return new PanelContent(
            now.ToString("h:mm", culture),
            now.ToString("tt", culture),
            now.ToString("dddd", culture),
            now.ToString("MMM d", culture),
            View(weather),
            status ?? PanelStatus.None,
            hover,
            clock);
    }

    private static WeatherView? View(WeatherSnapshot? weather)
    {
        if (weather == null || DateTime.UtcNow - weather.FetchedUtc > WeatherGoesStaleAfter)
            return null;

        // The forecast's low and high are stretched to take in the reading, so
        // the number shown is never outside the range drawn next to it.
        int now = Round(weather.Temperature);
        int low = Math.Min(Round(weather.Low), now);
        int high = Math.Max(Round(weather.High), now);

        float position = high > low ? Math.Clamp((float)((weather.Temperature - low) / (high - low)), 0f, 1f) : 0.5f;
        position = MathF.Round(position * 50f) / 50f;

        return new WeatherView(weather.Kind, weather.IsDay, Degrees(now), Degrees(low), Degrees(high), position);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    // A real minus sign is as wide as a digit; a hyphen looks like a stray mark.
    private static string Degrees(int value) => value.ToString(CultureInfo.InvariantCulture).Replace('-', '−') + "°";
}

/// <summary>
/// Draws the panel: the time with a small AM or PM, the day over the date, a
/// divider, then the weather icon, the temperature, and a bar running from
/// today's low to today's high with a dot where the temperature is now.
/// </summary>
internal static class PanelRenderer
{
    // How much of the font size a capital letter or a digit takes up in Segoe UI.
    private const float CapHeight = 0.70f;

    // How far, in DIPs, the highlight of the part under the cursor reaches past
    // that part on each side. It fits inside the gap that separates two parts.
    private const float HighlightPad = 7f;

    // Reads as "off" on both a dark and a light taskbar.
    private static readonly Color MicMutedRed = Color.FromArgb(0xff, 0x4d, 0x4d);

    private readonly record struct Item(float Width, Action<Graphics, float>? Draw);

    /// <summary>
    /// Renders the panel at its natural width and the given height in pixels.
    /// Sizes are designed for a 32 pixel taskbar and multiplied by <paramref name="scale"/>.
    /// The caller owns the bitmap.
    /// </summary>
    public static Bitmap Render(PanelContent content, int height, float scale, bool lightTaskbar) =>
        Render(content, height, scale, lightTaskbar, out _);

    public static Bitmap Render(PanelContent content, int height, float scale, bool lightTaskbar, out PanelSpan[] spans)
    {
        Color ink = lightTaskbar ? Color.Black : Color.White;
        Color soft = Color.FromArgb(190, ink);
        Color softer = Color.FromArgb(140, ink);
        Color faint = Color.FromArgb(64, ink);
        float centre = height / 2f;

        using var big = NewFont(18f * scale);
        using var small = NewFont(11f * scale);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        using var scratch = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        using var measure = Graphics.FromImage(scratch);
        Prepare(measure);

        // The panel is laid out left to right as a row of items, each of which
        // knows its width now and draws itself later, once the total is known.
        var items = new List<Item>();

        float Measure(string text, Font font) => measure.MeasureString(text, font, PointF.Empty, format).Width;

        void Gap(float dips) => items.Add(new Item(dips * scale, null));

        void Text(string text, Font font, Color color)
        {
            float baseline = centre + CapHeight * font.Size / 2f;
            items.Add(new Item(Measure(text, font), (g, x) => DrawText(g, text, font, color, x, baseline, format)));
        }

        // Text that changes often takes the width of its widest form, so the
        // panel doesn't shift about as the figures change.
        void FixedText(string text, string widest, Font font, Color color)
        {
            float baseline = centre + CapHeight * font.Size / 2f;
            items.Add(new Item(Math.Max(Measure(text, font), Measure(widest, font)), (g, x) => DrawText(g, text, font, color, x, baseline, format)));
        }

        void Glyph(string glyph, float dips, Color color)
        {
            int size = Math.Max(8, (int)MathF.Round(dips * scale));
            items.Add(new Item(size, (g, x) =>
                Glyphs.Draw(g, glyph, new RectangleF(MathF.Round(x), MathF.Round(centre - size / 2f), size, size), color)));
        }

        void Stack(string top, string bottom, string? widestTop = null, string? widestBottom = null)
        {
            // One line on its own sits in the middle, not above an empty one.
            if (bottom.Length == 0 && widestBottom == null)
            {
                Text(top, small, soft);
                return;
            }

            float lineGap = 13f * scale;
            float first = centre - (lineGap - CapHeight * small.Size) / 2f;
            float width = Math.Max(Measure(top, small), Measure(bottom, small));
            if (widestTop != null)
                width = Math.Max(width, Measure(widestTop, small));
            if (widestBottom != null)
                width = Math.Max(width, Measure(widestBottom, small));
            items.Add(new Item(width, (g, x) =>
            {
                DrawText(g, top, small, soft, x, first, format);
                DrawText(g, bottom, small, softer, x, first + lineGap, format);
            }));
        }

        void Divider()
        {
            float width = MathF.Max(1f, MathF.Round(scale));
            float tall = MathF.Round(20f * scale);
            items.Add(new Item(width, (g, x) =>
            {
                using var brush = new SolidBrush(faint);
                g.FillRectangle(brush, MathF.Round(x), MathF.Round(centre - tall / 2f), width, tall);
            }));
        }

        void Icon(WeatherView weather)
        {
            int size = Math.Max(8, (int)MathF.Round(20f * scale));
            items.Add(new Item(size, (g, x) =>
            {
                using var icon = WeatherIcons.Render(weather.Kind, weather.IsDay, size, ink);
                var state = g.Save();
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(icon, new Rectangle((int)MathF.Round(x), (int)MathF.Round(centre - size / 2f), size, size));
                g.Restore(state);
            }));
        }

        void RangeBar(float position)
        {
            float width = MathF.Round(60f * scale);
            float thick = MathF.Max(2f, MathF.Round(3f * scale));
            float dot = 9f * scale;
            items.Add(new Item(width, (g, x) =>
            {
                float left = MathF.Round(x);
                using (var track = Pill(left, MathF.Round(centre - thick / 2f), width, thick))
                using (var brush = new SolidBrush(faint))
                    g.FillPath(brush, track);

                // The dot stays inside the ends of the bar.
                float dotCentre = left + dot / 2f + position * (width - dot);
                using var dotBrush = new SolidBrush(ink);
                g.FillEllipse(dotBrush, dotCentre - dot / 2f, centre - dot / 2f, dot, dot);
            }));
        }

        var status = content.Status;

        // Each part remembers which items are its own, so the mouse can be
        // matched to it and the part under the cursor can be lit.
        var parts = new List<(PanelPart Part, int From, int To)>();
        void Part(PanelPart part, Action build)
        {
            // A thin line between each part and the one before it.
            if (parts.Count > 0)
            {
                Gap(12);
                Divider();
                Gap(12);
            }

            int from = items.Count;
            build();
            parts.Add((part, from, items.Count));
        }

        // The panel starts with room for the first part's highlight.
        Gap(HighlightPad);

        // A muted microphone leads the panel, in red, so it is hard to miss.
        if (status.MicMuted)
            Part(PanelPart.Mic, () => Glyph(Glyphs.MicrophoneOff, 18f, MicMutedRed));

        if (status.Meters is { } meters)
            Part(PanelPart.Meters, () => Stack(meters.Load, meters.Network, SystemMeters.Widest.Load, SystemMeters.Widest.Network));

        if (status.Media is { } media)
        {
            Part(PanelPart.Media, () =>
            {
                Glyph(media.Playing ? Glyphs.MusicNote : Glyphs.Pause, 16f, soft);
                Gap(8);
                float most = 170f * scale;
                Stack(Fit(media.Title, small, most), Fit(media.Artist, small, most));
            });
        }

        // Cuts text to a width, ending it with an ellipsis.
        string Fit(string text, Font font, float width)
        {
            if (Measure(text, font) <= width)
                return text;
            for (int length = text.Length - 1; length > 0; length--)
            {
                string cut = text[..length].TrimEnd() + "…";
                if (Measure(cut, font) <= width)
                    return cut;
            }
            return "…";
        }

        if (status.AudioGlyph != null && status.Volume != null)
        {
            Part(PanelPart.Volume, () =>
            {
                Glyph(status.AudioGlyph, 16f, soft);
                Gap(6);
                FixedText(status.Volume, "Muted", small, soft);
            });
        }

        if (content.Clock)
        {
            Part(PanelPart.Clock, () =>
            {
                Text(content.Time, big, ink);
                if (content.Meridiem.Length > 0)
                {
                    Gap(4);
                    Text(content.Meridiem, small, soft);
                }

                Gap(10);
                Stack(content.Day, content.Date);
            });
        }

        if (content.Weather is { } weather)
        {
            Part(PanelPart.Weather, () =>
            {
                Icon(weather);
                Gap(8);
                Text(weather.Temperature, big, ink);
                Gap(14);
                Text(weather.Low, small, softer);
                Gap(7);
                RangeBar(weather.Position);
                Gap(7);
                Text(weather.High, small, softer);
            });
        }

        // Room for the last part's highlight.
        Gap(HighlightPad);

        var edges = new float[items.Count + 1];
        for (int i = 0; i < items.Count; i++)
            edges[i + 1] = edges[i] + items[i].Width;

        spans = parts.Select(p => new PanelSpan(p.Part, edges[p.From], edges[p.To])).ToArray();

        int total = Math.Max(1, (int)MathF.Ceiling(edges[^1]));
        var bitmap = new Bitmap(total, Math.Max(1, height), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            Prepare(g);

            // The part under the cursor is lit from behind, the way the
            // taskbar lights its own buttons.
            foreach (var span in spans)
            {
                if (span.Part != content.Hover || span.Part == PanelPart.None)
                    continue;

                float pad = HighlightPad * scale;
                float inset = MathF.Round(4f * scale);
                var box = new RectangleF(
                    MathF.Round(span.Left - pad), inset,
                    MathF.Round(span.Right - span.Left + 2 * pad), height - 2 * inset);
                using var lit = new SolidBrush(Color.FromArgb(lightTaskbar ? 22 : 30, ink));
                using var shape = CardCanvas.Rounded(box, 4f * scale);
                g.FillPath(lit, shape);
            }

            float x = 0f;
            foreach (var item in items)
            {
                item.Draw?.Invoke(g, x);
                x += item.Width;
            }
        }

        return bitmap;
    }

    private static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    private static Font NewFont(float pixels) => new(Glyphs.TextFontName, pixels, FontStyle.Regular, GraphicsUnit.Pixel);

    /// <summary>Draws text with its left edge at x and its baseline at the given height.</summary>
    private static void DrawText(Graphics g, string text, Font font, Color color, float x, float baseline, StringFormat format)
    {
        var family = font.FontFamily;
        float ascent = font.Size * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, MathF.Round(x), MathF.Round(baseline) - ascent, format);
    }

    private static GraphicsPath Pill(float x, float y, float width, float height)
    {
        var path = new GraphicsPath();
        path.AddArc(x, y, height, height, 90f, 180f);
        path.AddArc(x + width - height, y, height, height, 270f, 180f);
        path.CloseFigure();
        return path;
    }
}
