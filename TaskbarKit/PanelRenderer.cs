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
        ("meters", "Processor and memory", PanelParts.Meters),
        ("media", "What's playing", PanelParts.Media),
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
/// <paramref name="Brief"/> leaves out the quieter words of each part, for a
/// taskbar with little room.
/// </summary>
internal sealed record PanelContent(string Time, string Meridiem, string Day, string Date, WeatherView? Weather, PanelStatus Status, PanelPart Hover = PanelPart.None, bool Clock = true, bool Brief = false)
{
    // An old reading is worse than none: after this long the weather half is
    // left out until a fresh one arrives.
    private static readonly TimeSpan WeatherGoesStaleAfter = TimeSpan.FromHours(2);

    public static PanelContent Create(DateTime now, WeatherSnapshot? weather, PanelStatus? status = null, PanelPart hover = PanelPart.None, bool clock = true)
    {
        var culture = CultureInfo.CurrentCulture;
        bool twelveHour = Theme.TwelveHour(culture);
        return new PanelContent(
            now.ToString(twelveHour ? "h:mm" : "H:mm", culture),
            twelveHour ? now.ToString("tt", culture) : "",
            now.ToString("ddd", culture),
            now.ToString(culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), culture),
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
/// The last couple of things of one kind that were made, for what is dear to
/// make and wanted again at the next drawing. Two, because the panel's thread
/// draws for monitors of two sizes in turn. What falls out is disposed, so
/// what <see cref="Get"/> returns is only borrowed. For one thread: GDI+
/// objects can't be used from two at once.
/// </summary>
internal sealed class LastMade<TKey, T>(Func<TKey, T> make) where TKey : notnull, IEquatable<TKey> where T : class, IDisposable
{
    private (TKey Key, T Value)? _latest;
    private (TKey Key, T Value)? _before;

    public T Get(TKey key)
    {
        if (_latest is { } latest && latest.Key.Equals(key))
            return latest.Value;

        if (_before is { } before && before.Key.Equals(key))
        {
            (_latest, _before) = (_before, _latest);
            return before.Value;
        }

        var made = make(key);
        _before?.Value.Dispose();
        _before = _latest;
        _latest = (key, made);
        return made;
    }
}

/// <summary>
/// Draws the panel as a row of parts on the bare taskbar, one line of heavy
/// type with room above and below it. A part that has a level is a capsule
/// that fills from the left, brightest at the level itself, so the whole part
/// is the gauge. The launcher and what's playing are capsules too; the clock
/// and the weather stand on the bare taskbar and get a block only while the
/// cursor is on them. Colour says something: a load goes from green through
/// amber to red, the volume is blue, the weather has the Weather card's
/// colours, a muted microphone is red. Built for v2 on 2026-12-23, in place
/// of the rings of 2026-12-13. Left to right: a muted microphone, the
/// launcher, the system meter, what's playing, the output device and volume,
/// the clock, and the weather.
/// </summary>
internal static class PanelRenderer
{
    // How much of the font size a capital letter or a digit takes up in Segoe UI.
    private const float CapHeight = 0.70f;

    // In DIPs on a 32 DIP taskbar: how tall a capsule is, from its end to what
    // is on it, from one part to the next, and how round it is.
    private const float PlateTall = 21f;
    private const float PlatePad = 9f;
    private const float PlateGap = 5f;
    private const float PlateRadius = 7f;

    // What stands on the bare taskbar keeps a little further from its block's ends.
    private const float BarePad = 8f;

    // The sizes of type: the time and the temperature, the figures, the words beside them.
    private const float BigType = 16.5f;
    private const float FigureType = 13f;
    private const float WordType = 12.5f;

    /// <summary>The fonts at one size, and what measures text in them.</summary>
    private sealed class Lettering(float scale) : IDisposable
    {
        private readonly Bitmap _scratch = new(1, 1, PixelFormat.Format32bppArgb);
        private Graphics? _measure;

        public readonly Font Big = NewFont(BigType * scale, strong: true);
        public readonly Font Figures = NewFont(FigureType * scale, strong: true);
        public readonly Font StrongWords = NewFont(WordType * scale, strong: true);
        public readonly Font Words = NewFont(WordType * scale, strong: false);
        public readonly StringFormat Format = (StringFormat)StringFormat.GenericTypographic.Clone();

        public float Measure(string text, Font font)
        {
            if (_measure == null)
            {
                _measure = Graphics.FromImage(_scratch);
                Prepare(_measure);
            }

            return _measure.MeasureString(text, font, PointF.Empty, Format).Width;
        }

        private readonly Dictionary<Font, float> _seats = new();

        /// <summary>
        /// How far text in a font has to be moved for its letters to stand
        /// exactly on a row of pixels. GDI+ sets them down a quarter or half a
        /// row off, by a different amount for each size, which blurs their
        /// feet and puts two sizes side by side on different lines. So one
        /// letter is tried in each place, once per font.
        /// </summary>
        public float Seat(Font font)
        {
            if (_seats.TryGetValue(font, out float known))
                return known;

            int foot = (int)MathF.Ceiling(font.Size * 1.5f);
            float best = 0f;
            using var trial = new Bitmap((int)MathF.Ceiling(font.Size) + 4, foot + 4, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(trial);
            Prepare(g);
            foreach (float seat in (float[])[0f, 0.25f, -0.25f, 0.5f, -0.5f, 0.75f, -0.75f])
            {
                g.Clear(Color.Transparent);
                g.DrawString("H", font, Brushes.White, 2f, foot - Ascent(font) + seat, Format);
                if (Darkest(foot - 1) >= 250 && Darkest(foot) <= 8)
                {
                    best = seat;
                    break;
                }
            }

            return _seats[font] = best;

            int Darkest(int row)
            {
                int most = 0;
                for (int x = 0; x < trial.Width; x++)
                    most = Math.Max(most, trial.GetPixel(x, row).A);
                return most;
            }
        }

        public void Dispose()
        {
            _measure?.Dispose();
            _scratch.Dispose();
            Big.Dispose();
            Figures.Dispose();
            StrongWords.Dispose();
            Words.Dispose();
            Format.Dispose();
        }
    }

    // A panel with the meter on it is drawn once a second, nearly always at
    // the size and with the weather of the last time. Each thread that draws
    // keeps its own: the panels have one, the bars another.
    [ThreadStatic] private static LastMade<float, Lettering>? _lettering;
    [ThreadStatic] private static LastMade<(WeatherKind Kind, bool IsDay, int Size, Color Ink), Bitmap>? _icons;

    private readonly record struct Item(float Width, Action<Graphics, float>? Draw);

    /// <summary>One part's tile while the panel is being laid out. A part can have more than one, side by side.</summary>
    private sealed class Tile(PanelPart part, bool plate)
    {
        public readonly PanelPart Part = part;
        public readonly bool Plate = plate;
        public readonly List<Item> Items = new();
        public float Pad = plate ? PlatePad : BarePad;

        /// <summary>How full the capsule is, 0 to 1, and in what colour.</summary>
        public double Level;
        public Color Colour;

        /// <summary>The item that is a button of its own on this tile, and the part it counts as.</summary>
        public int ChipItem = -1;
        public PanelPart ChipPart;

        public float Left;
        public float Right;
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
        Color soft = Color.FromArgb(lightTaskbar ? 200 : 205, ink);
        Color softer = Color.FromArgb(lightTaskbar ? 165 : 150, ink);
        float centre = height / 2f;

        // The theme's colours are for a dark ground; a light taskbar gets them darkened.
        Color Shade(Color colour) => lightTaskbar ? Theme.Blend(colour, Color.Black, 0.45) : colour;

        var letters = (_lettering ??= new(size => new Lettering(size))).Get(scale);
        Font big = letters.Big, figures = letters.Figures, strongWords = letters.StrongWords, words = letters.Words;
        var format = letters.Format;

        // The panel is a row of tiles, and a tile a row of items, each of which
        // knows its width now and draws itself later, once the total is known.
        var tiles = new List<Tile>();
        Tile tile = null!;

        float Measure(string text, Font font) => letters.Measure(text, font);

        // Everything in a part stands on one line. Next to large type, small
        // type stands on the large type's line and not halfway up it.
        float LineFor(Font font) => MathF.Round(centre + CapHeight * font.Size / 2f);

        void Gap(float dips) => tile.Items.Add(new Item(dips * scale, null));

        // Text that changes often takes the width of its widest form, so the
        // panel doesn't shift about as the figures change.
        void Text(string text, Font font, Color color, Font? beside = null, string? widest = null)
        {
            float baseline = LineFor(beside ?? font);
            float width = Measure(text, font);
            if (widest != null)
                width = Math.Max(width, Measure(widest, font));
            tile.Items.Add(new Item(width, (g, x) => DrawText(g, text, font, color, x, baseline + letters.Seat(font), format)));
        }

        void Glyph(string glyph, float dips, Color color)
        {
            int size = Math.Max(8, (int)MathF.Round(dips * scale));
            tile.Items.Add(new Item(size, (g, x) =>
                Glyphs.Draw(g, glyph, new RectangleF(MathF.Round(x), MathF.Round(centre - size / 2f), size, size), color)));
        }

        // The weather's icon, with a little of its light around it.
        void Icon(WeatherView weather, Color colour)
        {
            int size = Math.Max(8, (int)MathF.Round(18f * scale));
            tile.Items.Add(new Item(size, (g, x) =>
            {
                int left = (int)MathF.Round(x), top = (int)MathF.Round(centre - size / 2f);
                if (!lightTaskbar)
                    Theme.Glow(g, new PointF(left + size / 2f, centre), Math.Min(centre, size * 0.85f), Color.FromArgb(52, colour));

                var icon = (_icons ??= new(key => WeatherIcons.Render(key.Kind, key.IsDay, key.Size, key.Ink))).Get((weather.Kind, weather.IsDay, size, colour));
                var state = g.Save();
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(icon, new Rectangle(left, top, size, size));
                g.Restore(state);
            }));
        }

        void Part(PanelPart part, bool plate, Action build)
        {
            tile = new Tile(part, plate);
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
            Part(PanelPart.Mic, true, () =>
            {
                tile.Level = 1;
                tile.Colour = Shade(Theme.Alert);
                Glyph(Glyphs.MicrophoneOff, 14f, ink);
            });
        }

        if (status.Launcher)
            Part(PanelPart.Launcher, true, () => Glyph(Glyphs.Launcher, 15f, ink));

        if (status.Meters is { } meters)
        {
            void Load(string glyph, int percent) => Part(PanelPart.Meters, true, () =>
            {
                tile.Level = percent / 100.0;
                tile.Colour = Shade(Theme.Load(percent));
                Glyph(glyph, 13f, ink);
                Gap(6);
                Text($"{percent}%", figures, ink, widest: "100%");
            });

            Load(Glyphs.Processor, meters.Cpu);
            Load(Glyphs.Memory, meters.Memory);
            if (meters.ShowNetwork && !content.Brief)
            {
                Part(PanelPart.Meters, true, () =>
                {
                    Text($"↓ {meters.Down}", words, soft, widest: "↓ 99.9M");
                    Gap(6);
                    Text($"↑ {meters.Up}", words, softer, widest: "↑ 99.9M");
                });
            }
        }

        if (status.Media is { } media)
        {
            Part(PanelPart.Media, true, () =>
            {
                Glyph(media.Playing ? Glyphs.MusicNote : Glyphs.Pause, 13f, media.Playing ? Shade(Theme.Tune) : softer);
                Gap(6);
                Text(Fit(media.Title, strongWords, 170f * scale), strongWords, media.Playing ? ink : soft);
                if (!content.Brief && media.Artist.Length > 0)
                {
                    Gap(6);
                    Text(Fit(media.Artist, words, 100f * scale), words, softer);
                }
            });
        }

        if (status.AudioGlyph != null && status.Volume != null)
        {
            Part(PanelPart.Volume, true, () =>
            {
                // With devices to swap between, the device's icon is a button
                // that swaps; the figure beside it is what opens the card.
                double? heard = int.TryParse(status.Volume.TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent)
                    ? percent / 100.0 : null;
                tile.Level = heard ?? 0;
                tile.Colour = Shade(Theme.Sound);
                if (status.CanSwap)
                {
                    tile.ChipItem = 0;
                    tile.ChipPart = PanelPart.Swap;
                }

                Glyph(status.AudioGlyph, 14f, heard == null ? softer : ink);
                Gap(7);
                Text(status.Volume, figures, heard == null ? softer : ink, widest: "100%");
            });
        }

        if (content.Clock)
        {
            Part(PanelPart.Clock, false, () =>
            {
                Text(content.Time, big, ink);
                if (content.Meridiem.Length > 0)
                {
                    Gap(4);
                    Text(content.Meridiem, words, softer, beside: big);
                }

                Gap(8);
                Text(content.Brief ? content.Date : $"{content.Day}, {content.Date}", words, soft, beside: big);
            });
        }

        if (content.Weather is { } weather)
        {
            Part(PanelPart.Weather, false, () =>
            {
                Color accent = Shade(WeatherColours.Accent(weather.Kind, weather.IsDay));
                Icon(weather, accent);
                Gap(7);
                Text(weather.Temperature, big, ink);
                Gap(8);

                // Something on its way is in the weather's colour, and heavier.
                if (weather.Coming)
                    Text(Fit(weather.Line, strongWords, 160f * scale), strongWords, Theme.Blend(accent, ink, 0.2), beside: big);
                else
                    Text(Fit(weather.Line, words, 160f * scale), words, soft, beside: big);

                if (!content.Brief)
                {
                    Gap(8);
                    Text($"↑{weather.High}  ↓{weather.Low}", words, softer, beside: big);
                }
            });
        }

        // Where each tile and each item on it falls. A tile's edges are on
        // whole pixels, so its outline is sharp.
        float gapBetween = MathF.Round(PlateGap * scale);
        float at = 0f;
        var starts = new List<float[]>(tiles.Count);
        foreach (var each in tiles)
        {
            each.Left = at;
            float x = at + each.Pad * scale;
            var itemStarts = new float[each.Items.Count];
            for (int i = 0; i < each.Items.Count; i++)
            {
                itemStarts[i] = x;
                x += each.Items[i].Width;
                if (i == each.ChipItem)
                    each.ChipRight = MathF.Round(x + 3.5f * scale);
            }

            starts.Add(itemStarts);
            each.Right = MathF.Ceiling(x + each.Pad * scale);
            at = each.Right + gapBetween;
        }

        float total = tiles.Count > 0 ? tiles[^1].Right : 1f;

        // What the mouse is matched against. A part reaches halfway across the
        // gap to its neighbours, and to the panel's ends, so there is no dead
        // space between two parts. A button on a tile comes before the tile it
        // is on, so it is found first. Tiles of one part make one span.
        var found = new List<PanelSpan>(tiles.Count + 1);
        for (int i = 0; i < tiles.Count; i++)
        {
            var each = tiles[i];
            float left = i == 0 ? 0f : each.Left - gapBetween / 2f;
            float right = i == tiles.Count - 1 ? total : each.Right + gapBetween / 2f;
            if (found.Count > 0 && found[^1].Part == each.Part)
            {
                found[^1] = found[^1] with { Right = right };
                continue;
            }

            if (each.ChipItem >= 0)
                found.Add(new PanelSpan(each.ChipPart, left, each.ChipRight));
            found.Add(new PanelSpan(each.Part, left, right));
        }

        spans = found.ToArray();

        var bitmap = new Bitmap(Math.Max(1, (int)MathF.Ceiling(total)), Math.Max(1, height), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            Prepare(g);

            // As far from the taskbar's top as from its bottom, on whole pixels.
            float inset = MathF.Max(1f, MathF.Round((height - PlateTall * scale) / 2f));
            for (int i = 0; i < tiles.Count; i++)
            {
                var each = tiles[i];
                bool lit = content.Hover == each.Part && each.Part != PanelPart.None;
                if (each.Plate || lit)
                    DrawPlate(g, each, new RectangleF(each.Left, inset, each.Right - each.Left, height - 2 * inset), scale, ink, lit, lightTaskbar,
                        chipLit: each.ChipItem >= 0 && content.Hover == each.ChipPart);

                var itemStarts = starts[i];
                for (int item = 0; item < each.Items.Count; item++)
                    each.Items[item].Draw?.Invoke(g, itemStarts[item]);
            }
        }

        return bitmap;
    }

    /// <summary>
    /// A capsule: a faint block, the level filling it from the left and
    /// brightest where it ends, and a thin edge. Under the cursor it is lit,
    /// the way the taskbar lights its own buttons.
    /// </summary>
    private static void DrawPlate(Graphics g, Tile tile, RectangleF box, float scale, Color ink, bool lit, bool light, bool chipLit)
    {
        float radius = PlateRadius * scale;
        float line = MathF.Max(1f, MathF.Round(scale));
        using var shape = CardCanvas.Rounded(box, radius);
        using (var fill = new SolidBrush(Color.FromArgb(lit ? 44 : light ? 18 : 24, ink)))
            g.FillPath(fill, shape);

        float filled = MathF.Round((float)Math.Clamp(tile.Level, 0, 1) * box.Width);
        if (filled >= 1f)
            FillTo(filled, Color.FromArgb(light ? 60 : 70, tile.Colour), Color.FromArgb(light ? 120 : 165, tile.Colour));
        if (chipLit)
            FillTo(tile.ChipRight - box.X, Color.FromArgb(60, ink), Color.FromArgb(60, ink));

        // Fills the capsule's left end as far as a width. The colours stop
        // dead at it inside one brush over the whole shape, because GDI+ does
        // not smooth the edge of a clip and the round corners would show steps.
        void FillTo(float width, Color from, Color to)
        {
            float stop = Math.Clamp((width + 1f) / (box.Width + 2f), 0.001f, 0.998f);
            using var brush = new LinearGradientBrush(new RectangleF(box.X - 1f, box.Y, box.Width + 2f, box.Height), from, to, LinearGradientMode.Horizontal);
            if (width < box.Width)
            {
                brush.InterpolationColors = new ColorBlend
                {
                    Colors = [from, to, Color.FromArgb(0, to), Color.FromArgb(0, to)],
                    Positions = [0f, stop, stop + 0.001f, 1f],
                };
            }

            g.FillPath(brush, shape);
        }

        using var outline = CardCanvas.Rounded(new RectangleF(box.X + line / 2f, box.Y + line / 2f, box.Width - line, box.Height - line), radius - line / 2f);
        using var edge = new Pen(Color.FromArgb(lit ? 60 : 26, ink), line);
        g.DrawPath(edge, outline);
    }

    private static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    private static Font NewFont(float pixels, bool strong) =>
        new(strong ? Glyphs.StrongFontName : Glyphs.TextFontName, pixels, FontStyle.Regular, GraphicsUnit.Pixel);

    // From the top of a line of text to the line its letters stand on.
    private static float Ascent(Font font)
    {
        var family = font.FontFamily;
        return font.Size * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style);
    }

    /// <summary>Draws text with its left edge at x and its baseline at the given height.</summary>
    private static void DrawText(Graphics g, string text, Font font, Color color, float x, float baseline, StringFormat format)
    {
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, MathF.Round(x), baseline - Ascent(font), format);
    }
}
