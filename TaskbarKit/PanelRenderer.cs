using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// The weather half of the panel, already turned into the text it shows.
/// <paramref name="Line"/> is what is on its way ("Rain in 25 min") or, with
/// nothing coming, the weather in words; <paramref name="Coming"/> says which.
/// </summary>
internal sealed record WeatherView(WeatherKind Kind, bool IsDay, string Temperature, string Low, string High, string Line, bool Coming);

/// <summary>
/// State from the rest of the app that the panel shows next to the clock: a
/// muted microphone, the output device and its volume ("38%" or "Muted"), the
/// system meter, what's playing, and the launcher's icon. Null parts are left
/// out. With <paramref name="CanSwap"/> the device's icon is a button that
/// swaps the output.
/// </summary>
internal sealed record PanelStatus(bool MicMuted, string? AudioGlyph = null, string? Volume = null, MeterView? Meters = null, MediaView? Media = null,
    bool CanSwap = false, bool Launcher = false)
{
    public static readonly PanelStatus None = new(false);
}

/// <summary>The parts a panel can show, for saying which of them one panel has.</summary>
[Flags]
internal enum PanelParts
{
    None = 0,
    Mic = 1,
    Launcher = 2,
    Meters = 4,
    Media = 8,
    Volume = 16,
    Clock = 32,
    Weather = 64,
    All = 127,
}

internal static class PanelPartNames
{
    /// <summary>The names the settings use for the parts that can be moved, in the panel's order.</summary>
    public static readonly (string Name, string Text, PanelParts Part)[] Movable =
    [
        ("launcher", "Launcher", PanelParts.Launcher),
        ("meters", "Meters", PanelParts.Meters),
        ("media", "Playing", PanelParts.Media),
        ("volume", "Volume", PanelParts.Volume),
        ("clock", "Clock", PanelParts.Clock),
        ("weather", "Weather", PanelParts.Weather),
    ];

    /// <summary>The parts a list of names stands for. Names that aren't known are passed over.</summary>
    public static PanelParts Parse(IEnumerable<string>? names)
    {
        var parts = PanelParts.None;
        if (names == null)
            return parts;

        foreach (string name in names)
        {
            foreach (var known in Movable)
            {
                if (string.Equals(known.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))
                    parts |= known.Part;
            }
        }

        return parts;
    }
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
            now.ToString("ddd", culture),
            now.ToString("MMM d", culture),
            View(weather, now),
            status ?? PanelStatus.None,
            hover,
            clock);
    }

    /// <summary>The same content with only the given parts left in.</summary>
    public PanelContent Keep(PanelParts parts)
    {
        if (parts == PanelParts.All)
            return this;

        bool volume = (parts & PanelParts.Volume) != 0;
        return this with
        {
            Weather = (parts & PanelParts.Weather) != 0 ? Weather : null,
            Clock = Clock && (parts & PanelParts.Clock) != 0,
            Status = Status with
            {
                MicMuted = Status.MicMuted && (parts & PanelParts.Mic) != 0,
                Launcher = Status.Launcher && (parts & PanelParts.Launcher) != 0,
                Meters = (parts & PanelParts.Meters) != 0 ? Status.Meters : null,
                Media = (parts & PanelParts.Media) != 0 ? Status.Media : null,
                AudioGlyph = volume ? Status.AudioGlyph : null,
                Volume = volume ? Status.Volume : null,
            },
        };
    }

    /// <summary>True when there is nothing to draw.</summary>
    public bool IsEmpty => !Clock && Weather == null && !Status.MicMuted && !Status.Launcher
        && Status.Meters == null && Status.Media == null && (Status.AudioGlyph == null || Status.Volume == null);

    private sealed record Viewed(WeatherSnapshot Reading, long Minute, WeatherView? View);

    private static volatile Viewed? _viewed;

    // The panel asks many times a second, and the line about rain counts down
    // by the minute, so the words are worked out once a minute for a reading.
    // Two threads ask; at worst both work it out.
    private static WeatherView? View(WeatherSnapshot? weather, DateTime at)
    {
        if (weather == null)
            return null;

        long minute = at.Ticks / TimeSpan.TicksPerMinute;
        if (_viewed is { } viewed && ReferenceEquals(viewed.Reading, weather) && viewed.Minute == minute)
            return viewed.View;

        var view = Describe(weather);
        _viewed = new Viewed(weather, minute, view);
        return view;
    }

    private static WeatherView? Describe(WeatherSnapshot weather)
    {
        if (DateTime.UtcNow - weather.FetchedUtc > WeatherGoesStaleAfter)
            return null;

        // The forecast's low and high are stretched to take in the reading, so
        // the number shown is never outside the range given next to it.
        int now = Round(weather.Temperature);
        int low = Math.Min(Round(weather.Low), now);
        int high = Math.Max(Round(weather.High), now);

        string? coming = weather.RainNoteBrief;
        return new WeatherView(weather.Kind, weather.IsDay, Degrees(now), Degrees(low), Degrees(high),
            coming ?? WeatherSnapshot.Describe(weather.Code), coming != null);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    // A real minus sign is as wide as a digit; a hyphen looks like a stray mark.
    private static string Degrees(int value) => value.ToString(CultureInfo.InvariantCulture).Replace('-', '−') + "°";
}

/// <summary>
/// Draws the panel as a row of parts on the bare taskbar, each with a block
/// behind it only while the cursor is on it. Levels are rings: processor,
/// memory, and the volume round the output device's icon. Colour says
/// something: a ring goes from green through amber to red as it fills, the
/// weather has the Weather card's colours, a muted microphone is a red ring.
/// The user picked this from mock-ups on 2026-12-13, over the row of tiles
/// of earlier that day. Left to right: a muted microphone, the launcher,
/// the system meter, what's playing, the output device and volume, the
/// clock, and the weather.
/// </summary>
internal static class PanelRenderer
{
    // How much of the font size a capital letter or a digit takes up in Segoe UI.
    private const float CapHeight = 0.70f;

    // A tile, in DIPs on a 32 DIP taskbar: how far it stays from the taskbar's
    // top and bottom, from its own edge to what is on it, and from the next tile.
    private const float TileInset = 3f;
    private const float TilePad = 8f;
    private const float TileGap = 2f;
    private const float TileRadius = 6f;

    // A ring: across, and how thick its line is.
    private const float RingSize = 22f;
    private const float RingLine = 2.5f;

    // A level this high is busy.
    private const int BusyPercent = 70;

    // From a tile's edge to a button that sits on it, and the button's size.
    private const float ChipInset = 3f;
    private const float ChipWidth = 26f;

    // A figure this high is worth a look.
    private const int HotPercent = 90;

    // Reads as "off" on both a dark and a light taskbar.
    private static readonly Color MicMutedRed = Color.FromArgb(0xff, 0x5d, 0x5d);

    private readonly record struct Item(float Width, Action<Graphics, float>? Draw);

    /// <summary>One part's tile while the panel is being laid out.</summary>
    private sealed class Tile(PanelPart part)
    {
        public readonly PanelPart Part = part;
        public readonly List<Item> Items = new();
        public float PadLeft = TilePad;
        public float PadRight = TilePad;

        /// <summary>The item that is a button of its own on this tile, and the part it counts as.</summary>
        public int ChipItem = -1;
        public PanelPart ChipPart;

        public float Left;
        public float Right;
        public float ChipLeft;
        public float ChipRight;
    }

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
        Color warm = lightTaskbar ? Color.FromArgb(0xa8, 0x62, 0x00) : Theme.Warm;
        float centre = height / 2f;

        // What a level's ring is drawn in, by how full it is; the volume's ring; what's playing.
        Color calm = lightTaskbar ? Color.FromArgb(0x0f, 0x6e, 0x56) : Color.FromArgb(0x5d, 0xca, 0xa5);
        Color full = lightTaskbar ? Color.FromArgb(0xa3, 0x2d, 0x2d) : MicMutedRed;
        Color level = lightTaskbar ? Color.FromArgb(0x18, 0x5f, 0xa5) : Color.FromArgb(0x7f, 0xb4, 0xde);
        Color tune = lightTaskbar ? Color.FromArgb(0x99, 0x35, 0x56) : Color.FromArgb(0xed, 0x93, 0xb1);
        Color track = Color.FromArgb(lightTaskbar ? 40 : 38, ink);

        using var big = NewFont(19f * scale);
        using var small = NewFont(11f * scale);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        using var scratch = new Bitmap(1, 1, PixelFormat.Format32bppArgb);
        using var measure = Graphics.FromImage(scratch);
        Prepare(measure);

        // The panel is a row of tiles, and a tile a row of items, each of which
        // knows its width now and draws itself later, once the total is known.
        var tiles = new List<Tile>();
        Tile tile = null!;

        float Measure(string text, Font font) => measure.MeasureString(text, font, PointF.Empty, format).Width;

        void Gap(float dips) => tile.Items.Add(new Item(dips * scale, null));

        void Text(string text, Font font, Color color)
        {
            float baseline = centre + CapHeight * font.Size / 2f;
            tile.Items.Add(new Item(Measure(text, font), (g, x) => DrawText(g, text, font, color, x, baseline, format)));
        }

        // Text that changes often takes the width of its widest form, so the
        // panel doesn't shift about as the figures change.
        void FixedText(string text, string widest, Font font, Color color)
        {
            float baseline = centre + CapHeight * font.Size / 2f;
            tile.Items.Add(new Item(Math.Max(Measure(text, font), Measure(widest, font)), (g, x) => DrawText(g, text, font, color, x, baseline, format)));
        }

        void Glyph(string glyph, float dips, Color color)
        {
            int size = Math.Max(8, (int)MathF.Round(dips * scale));
            tile.Items.Add(new Item(size, (g, x) =>
                Glyphs.Draw(g, glyph, new RectangleF(MathF.Round(x), MathF.Round(centre - size / 2f), size, size), color)));
        }

        // Two small lines, one over the other. The baselines of the two.
        float lineGap = 13f * scale;
        float upper = centre - (lineGap - CapHeight * small.Size) / 2f;
        float lower = upper + lineGap;

        void Stack(string top, string bottom, string? widestTop = null, string? widestBottom = null, Color? topInk = null)
        {
            // One line on its own sits in the middle, not above an empty one.
            if (bottom.Length == 0 && widestBottom == null)
            {
                Text(top, small, soft);
                return;
            }

            float width = Math.Max(Measure(top, small), Measure(bottom, small));
            if (widestTop != null)
                width = Math.Max(width, Measure(widestTop, small));
            if (widestBottom != null)
                width = Math.Max(width, Measure(widestBottom, small));
            tile.Items.Add(new Item(width, (g, x) =>
            {
                DrawText(g, top, small, topInk ?? soft, x, upper, format);
                DrawText(g, bottom, small, softer, x, lower, format);
            }));
        }

        // A ring filled as far round as a level, from the top, with an icon
        // in it. With no level it is a plain circle; solid, a filled one.
        void DrawRing(Graphics g, float x, float size, double? fraction, Color colour, string glyph, float glyphDips, Color glyphInk, Color? disc = null)
        {
            float line = MathF.Max(1.5f, RingLine * scale);
            var box = new RectangleF(x + line / 2f, centre - size / 2f + line / 2f, size - line, size - line);
            if (disc is { } inside)
            {
                using var fill = new SolidBrush(inside);
                g.FillEllipse(fill, box);
            }

            using (var behind = new Pen(track, line))
                g.DrawEllipse(behind, box);

            double part = Math.Clamp(fraction ?? 0, 0, 1);
            if (part > 0.005)
            {
                using var pen = new Pen(colour, line) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                if (part >= 0.995)
                    g.DrawEllipse(pen, box);
                else
                    g.DrawArc(pen, box, -90f, (float)(360 * part));
            }

            int icon = Math.Max(8, (int)MathF.Round(glyphDips * scale));
            Glyphs.Draw(g, glyph, new RectangleF(MathF.Round(x + (size - icon) / 2f), MathF.Round(centre - icon / 2f), icon, icon), glyphInk);
        }

        Color LevelColour(int percent) => percent >= HotPercent ? full : percent >= BusyPercent ? warm : calm;

        // Processor and memory, a ring and a figure each: green, amber when
        // busy, red when nearly full. A figure has the width of its widest
        // form, so nothing shifts as it changes.
        void Gauges(MeterView meters)
        {
            float size = MathF.Round(RingSize * scale);
            float toFigure = MathF.Round(5f * scale);
            float figure = Measure("100%", small);
            float between = MathF.Round(7f * scale);
            float one = size + toFigure + figure;
            float baseline = centre + CapHeight * small.Size / 2f;
            tile.Items.Add(new Item(2 * one + between, (g, x) =>
            {
                Gauge(g, x, Glyphs.Processor, meters.Cpu);
                Gauge(g, x + one + between, Glyphs.Memory, meters.Memory);
            }));

            void Gauge(Graphics g, float x, string glyph, int percent)
            {
                bool hot = percent >= HotPercent;
                DrawRing(g, x, size, percent / 100.0, LevelColour(percent), glyph, 11f, hot ? full : soft);
                DrawText(g, $"{percent}%", small, hot ? full : soft, x + size + toFigure, baseline, format);
            }
        }

        void Icon(WeatherView weather, Color colour)
        {
            int size = Math.Max(8, (int)MathF.Round(21f * scale));
            tile.Items.Add(new Item(size, (g, x) =>
            {
                using var icon = WeatherIcons.Render(weather.Kind, weather.IsDay, size, colour);
                var state = g.Save();
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(icon, new Rectangle((int)MathF.Round(x), (int)MathF.Round(centre - size / 2f), size, size));
                g.Restore(state);
            }));
        }

        // A ring that is a button of its own at the part's left end, or just
        // a ring: the level round an icon. As a button it is a part in
        // itself, lit, by filling in, and clicked apart from the rest.
        void Dial(PanelPart? button, string glyph, double? fraction, Color colour)
        {
            float size = MathF.Round(ChipWidth * scale);
            bool lit = button != null && content.Hover == button;
            if (button is { } part)
            {
                tile.PadLeft = ChipInset;
                tile.ChipItem = tile.Items.Count;
                tile.ChipPart = part;
            }

            tile.Items.Add(new Item(size, (g, x) =>
                DrawRing(g, MathF.Round(x), size, fraction, colour, glyph, 14f, lit || button == null ? ink : soft,
                    button == null ? null : Color.FromArgb(lit ? (lightTaskbar ? 44 : 66) : (lightTaskbar ? 14 : 20), ink))));
        }

        void Part(PanelPart part, Action build)
        {
            tile = new Tile(part);
            tiles.Add(tile);
            build();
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

        var status = content.Status;

        // A muted microphone leads the panel, in red, so it is hard to miss.
        if (status.MicMuted)
        {
            Part(PanelPart.Mic, () =>
            {
                tile.PadLeft = tile.PadRight = ChipInset;
                float size = MathF.Round(ChipWidth * scale);
                tile.Items.Add(new Item(size, (g, x) =>
                    DrawRing(g, MathF.Round(x), size, 1, full, Glyphs.MicrophoneOff, 14f, full, Color.FromArgb(56, full))));
            });
        }

        if (status.Launcher)
        {
            Part(PanelPart.Launcher, () =>
            {
                tile.PadLeft = tile.PadRight = 8f;
                Glyph(Glyphs.Launcher, 15f, soft);
            });
        }

        if (status.Meters is { } meters)
        {
            Part(PanelPart.Meters, () =>
            {
                Gauges(meters);
                if (meters.ShowNetwork)
                {
                    Gap(9);
                    Stack($"↓ {meters.Down}", $"↑ {meters.Up}", "↓ 99.9M", "↑ 99.9M");
                }
            });
        }

        if (status.Media is { } media)
        {
            Part(PanelPart.Media, () =>
            {
                Glyph(media.Playing ? Glyphs.MusicNote : Glyphs.Pause, 16f, media.Playing ? tune : softer);
                Gap(8);
                float most = 170f * scale;
                Stack(Fit(media.Title, small, most), Fit(media.Artist, small, most));
            });
        }

        if (status.AudioGlyph != null && status.Volume != null)
        {
            Part(PanelPart.Volume, () =>
            {
                // With devices to swap between, the device's icon is a button
                // that swaps; the figure beside it is what opens the card.
                // The level is a ring round the device's icon; muted, the ring is empty.
                double? heard = int.TryParse(status.Volume.TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent)
                    ? percent / 100.0 : null;
                Dial(status.CanSwap ? PanelPart.Swap : null, status.AudioGlyph, heard, level);
                Gap(7);
                FixedText(status.Volume, "Muted", small, heard == null ? softer : soft);
            });
        }

        if (content.Clock)
        {
            Part(PanelPart.Clock, () =>
            {
                Text(content.Time, big, ink);
                Gap(8);
                Stack(content.Meridiem.Length > 0 ? $"{content.Meridiem} · {content.Day}" : content.Day, content.Date);
            });
        }

        if (content.Weather is { } weather)
        {
            Part(PanelPart.Weather, () =>
            {
                // The weather's own colour, as on its card. They are pale,
                // for a dark ground, so a light taskbar gets them darkened.
                Color accent = WeatherColours.Accent(weather.Kind, weather.IsDay);
                if (lightTaskbar)
                    accent = Theme.Blend(accent, Color.Black, 0.55);

                Icon(weather, accent);
                Gap(8);
                Text(weather.Temperature, big, ink);
                Gap(9);

                // Something on its way is in the weather's colour.
                Stack(Fit(weather.Line, small, 150f * scale), $"↑ {weather.High}  ↓ {weather.Low}",
                    topInk: weather.Coming ? Theme.Blend(accent, ink, 0.25) : null);
            });
        }

        // Where each tile and each item on it falls. A tile's edges are on
        // whole pixels, so its outline is sharp.
        float gapBetween = MathF.Round(TileGap * scale);
        float at = 0f;
        var starts = new List<float[]>(tiles.Count);
        foreach (var each in tiles)
        {
            each.Left = at;
            float x = at + each.PadLeft * scale;
            var itemStarts = new float[each.Items.Count];
            for (int i = 0; i < each.Items.Count; i++)
            {
                itemStarts[i] = x;
                if (i == each.ChipItem)
                {
                    each.ChipLeft = x;
                    each.ChipRight = x + each.Items[i].Width;
                }

                x += each.Items[i].Width;
            }

            starts.Add(itemStarts);
            each.Right = MathF.Ceiling(x + each.PadRight * scale);
            at = each.Right + gapBetween;
        }

        float total = tiles.Count > 0 ? tiles[^1].Right : 1f;

        // What the mouse is matched against. A tile's part reaches halfway
        // across the gap to its neighbours, and to the panel's ends, so there
        // is no dead space between two parts. A button on a tile comes before
        // the tile it is on, so it is found first.
        var found = new List<PanelSpan>(tiles.Count + 1);
        for (int i = 0; i < tiles.Count; i++)
        {
            var each = tiles[i];
            float left = i == 0 ? 0f : each.Left - gapBetween / 2f;
            float right = i == tiles.Count - 1 ? total : each.Right + gapBetween / 2f;
            if (each.ChipItem >= 0)
                found.Add(new PanelSpan(each.ChipPart, left, each.ChipRight + ChipInset * scale));
            found.Add(new PanelSpan(each.Part, left, right));
        }

        spans = found.ToArray();

        var bitmap = new Bitmap(Math.Max(1, (int)MathF.Ceiling(total)), Math.Max(1, height), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            Prepare(g);

            float inset = MathF.Round(TileInset * scale);
            float radius = TileRadius * scale;
            float line = MathF.Max(1f, MathF.Round(scale));
            for (int i = 0; i < tiles.Count; i++)
            {
                var each = tiles[i];
                var box = new RectangleF(each.Left, inset, each.Right - each.Left, height - 2 * inset);

                // The part under the cursor is lit, the way the taskbar lights
                // its own buttons.
                // There is a block behind a part only while it is lit.
                bool lit = content.Hover == each.Part && each.Part != PanelPart.None;
                if (lit)
                {
                    using var shape = CardCanvas.Rounded(box, radius);
                    using (var fill = new SolidBrush(Color.FromArgb(lightTaskbar ? 30 : 36, ink)))
                        g.FillPath(fill, shape);

                    using var outline = CardCanvas.Rounded(new RectangleF(box.X + line / 2f, box.Y + line / 2f, box.Width - line, box.Height - line), radius);
                    using var edge = new Pen(Color.FromArgb(lightTaskbar ? 40 : 46, ink), line);
                    g.DrawPath(edge, outline);
                }

                var itemStarts = starts[i];
                for (int item = 0; item < each.Items.Count; item++)
                    each.Items[item].Draw?.Invoke(g, itemStarts[item]);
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
}
