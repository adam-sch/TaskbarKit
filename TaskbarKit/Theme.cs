using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TaskbarKit;

/// <summary>
/// Afterglow, the look every surface shares. The greys are neutral, so they
/// sit under a dark taskbar without a tint of their own, and a thing is grey
/// until it has something to say. Then it gives off light, in a colour that
/// means the same wherever it is: a load is green, amber or red, sound is
/// blue, music is pink, the weather has colours of its own.
/// </summary>
internal static class Theme
{
    /// <summary>
    /// True where the user's clock runs to 12 with AM and PM. Nearly every
    /// language has words for AM and PM, so only the time format they chose says.
    /// </summary>
    public static bool TwelveHour(System.Globalization.CultureInfo culture) =>
        !culture.DateTimeFormat.ShortTimePattern.Contains('H');

    /// <summary>An hour on its own, the way the user's clock shows hours: "3 PM", or "15" (short) and "15:00".</summary>
    public static string Hour(DateTime time, System.Globalization.CultureInfo culture, bool brief = false) =>
        time.ToString(TwelveHour(culture) ? "h tt" : brief ? "HH" : "H:00", culture);

    public static readonly Color Surface = Color.FromArgb(0x1c, 0x1c, 0x1c);
    public static readonly Color Raised = Color.FromArgb(0x29, 0x29, 0x29);
    public static readonly Color Hover = Color.FromArgb(0x30, 0x30, 0x30);
    public static readonly Color Edge = Color.FromArgb(0x3d, 0x3d, 0x3d);
    public static readonly Color Line = Color.FromArgb(0x2e, 0x2e, 0x2e);
    public static readonly Color Track = Color.FromArgb(0x40, 0x40, 0x40);

    /// <summary>
    /// The ground of a card whose sections sit on tiles: darker than
    /// <see cref="Surface"/>, so a tile lifts off it.
    /// </summary>
    public static readonly Color Ground = Color.FromArgb(0x14, 0x14, 0x14);

    /// <summary>A tile, its edge, the lighter line along its top, and the shade under it.</summary>
    public static readonly Color Tile = Color.FromArgb(0x21, 0x21, 0x21);
    public static readonly Color TileEdge = Color.FromArgb(0x31, 0x31, 0x31);
    public static readonly Color TileLight = Color.FromArgb(0x3a, 0x3a, 0x3a);
    public static readonly Color TileShade = Color.FromArgb(0x0a, 0x0a, 0x0a);

    /// <summary>A button or a blank cover on a tile, where <see cref="Raised"/> would hardly show.</summary>
    public static readonly Color Lifted = Color.FromArgb(0x33, 0x33, 0x33);

    /// <summary>One colour moved part of the way to another: 0 is all <paramref name="from"/>, 1 all <paramref name="to"/>.</summary>
    public static Color Blend(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            (int)Math.Round(from.R + (to.R - from.R) * amount),
            (int)Math.Round(from.G + (to.G - from.G) * amount),
            (int)Math.Round(from.B + (to.B - from.B) * amount));
    }

    public static readonly Color Ink = Color.FromArgb(0xf2, 0xf2, 0xf2);
    public static readonly Color Ink2 = Color.FromArgb(0xc4, 0xc4, 0xc4);
    public static readonly Color Ink3 = Color.FromArgb(0x9a, 0x9a, 0x9a);

    /// <summary>Text that is there for completeness, such as next month's days in a calendar.</summary>
    public static readonly Color Dim = Color.FromArgb(0x74, 0x74, 0x74);

    /// <summary>The filled part of a bar.</summary>
    public static readonly Color Fill = Color.FromArgb(0xd6, 0xd6, 0xd6);

    /// <summary>A bar or figure that is high enough to be worth a look.</summary>
    public static readonly Color Warm = Color.FromArgb(0xe6, 0xb4, 0x50);

    /// <summary>Something is off: a muted microphone, a missing device.</summary>
    public static readonly Color Alert = Color.FromArgb(0xff, 0x66, 0x66);

    /// <summary>A load with plenty to spare.</summary>
    public static readonly Color Calm = Color.FromArgb(0x5d, 0xca, 0xa5);

    /// <summary>How loud something is.</summary>
    public static readonly Color Sound = Color.FromArgb(0x7f, 0xb4, 0xde);

    /// <summary>What's playing.</summary>
    public static readonly Color Tune = Color.FromArgb(0xed, 0x93, 0xb1);

    // From here a load is busy, and from here it is nearly full.
    private const int BusyPercent = 70;
    private const int FullPercent = 90;

    /// <summary>The colour of a load, from 0 to 100: green, amber when busy, red when nearly full.</summary>
    public static Color Load(double percent) => percent >= FullPercent ? Alert : percent >= BusyPercent ? Warm : Calm;

    /// <summary>A round patch of light that fades to nothing at its rim.</summary>
    public static void Glow(Graphics g, PointF centre, float radius, Color colour)
    {
        if (radius < 1f)
            return;

        using var round = new GraphicsPath();
        round.AddEllipse(centre.X - radius, centre.Y - radius, radius * 2f, radius * 2f);
        using var light = new PathGradientBrush(round)
        {
            CenterPoint = centre,
            CenterColor = colour,
            SurroundColors = [Color.FromArgb(0, colour)],
        };
        g.FillPath(light, round);
    }
}

/// <summary>
/// The parts of the panel the mouse can be on. All but <see cref="Swap"/> open
/// a card; that one is the output device's icon, a button that swaps the output.
/// </summary>
internal enum PanelPart
{
    None = 0,
    Mic = 1,
    Meters = 2,
    Media = 3,
    Volume = 4,
    Clock = 5,
    Weather = 6,
    Swap = 7,
    Launcher = 8,
}

/// <summary>
/// A place on a card that answers the mouse. <paramref name="Wheel"/> gets +1
/// for a notch away from the user and -1 for a notch towards.
/// <paramref name="Slide"/> makes the place a slider: it gets how far along
/// its width the cursor is, from 0 to 1, on a press and while dragging.
/// <paramref name="Menu"/> answers a right-click, and gets where on screen it was.
/// </summary>
internal sealed record CardHit(Rectangle Bounds, Action? Click = null, Action<int>? Wheel = null, Action<double>? Slide = null, bool Round = false, Action<Point>? Menu = null);

/// <summary>A drawn card: its picture and the places on it that answer the mouse.</summary>
internal sealed class CardImage(Bitmap bitmap, IReadOnlyList<CardHit> hits) : IDisposable
{
    public Bitmap Bitmap { get; } = bitmap;

    public IReadOnlyList<CardHit> Hits { get; } = hits;

    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// Something a card window can show. A card draws itself when asked and does
/// nothing at all while it is closed: whatever it needs to stay current is
/// started in <see cref="Opened"/> and stopped in <see cref="Closed"/>.
/// All of it runs on the UI thread.
/// </summary>
internal abstract class Card
{
    /// <summary>
    /// Set by the window showing the card. Calling it draws the card again; it
    /// may be called from any thread.
    /// </summary>
    public Action? Redraw { get; set; }

    /// <summary>Set by the window showing the card. Calling it closes the card.</summary>
    public Action? Dismiss { get; set; }

    /// <summary>How often <see cref="Tick"/> is wanted while the card is open, in milliseconds. 0 for never.</summary>
    public virtual int RefreshMs => 0;

    /// <summary>False when there is nothing to show, so no card opens.</summary>
    public virtual bool HasContent => true;

    /// <summary>
    /// Called every <see cref="RefreshMs"/> while the card is open. Returns
    /// true when what the card shows has changed, so it is drawn again.
    /// </summary>
    public virtual bool Tick() => true;

    public virtual void Opened()
    {
    }

    public virtual void Closed()
    {
    }

    /// <param name="scale">Device pixels per DIP: 1.25 at 120 DPI.</param>
    public abstract CardImage Render(float scale);
}

/// <summary>The fonts cards are set in, at one scale.</summary>
internal sealed class CardFonts : IDisposable
{
    public const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    /// <summary>What the windows with ordinary controls are set in, in points, so that Windows scales it. The caller owns the font.</summary>
    public static Font ForWindow() => new(Glyphs.TextFontName, 9.5f);

    /// <summary>A heading in such a window.</summary>
    public static Font ForWindowHeading() => new(Glyphs.StrongFontName, 11f);

    public readonly float Scale;

    // Made when first asked for. No card uses them all, and making one costs
    // more than setting a word in it.
    private readonly Font?[] _made = new Font?[9];

    public CardFonts(float scale) => Scale = scale;

    /// <summary>A card's name, at its top.</summary>
    public Font Title => Get(0, Glyphs.StrongFontName, 14.5f);

    public Font Body => Get(1, Glyphs.TextFontName, 13f);

    /// <summary>The name of a group, and a figure that matters.</summary>
    public Font Strong => Get(2, Glyphs.StrongFontName, 13f);

    public Font Small => Get(3, Glyphs.TextFontName, 12f);

    public Font Large => Get(4, Glyphs.TextFontName, 26f);

    /// <summary>The one line a card leads with.</summary>
    public Font Head => Get(5, Glyphs.StrongFontName, 18f);

    /// <summary>The one figure a card is about.</summary>
    public Font Hero => Get(6, Glyphs.LightFontName, 62f);

    /// <summary>The name of what a card is about, when it can run to two lines.</summary>
    public Font Lead => Get(7, Glyphs.StrongFontName, 16f);

    /// <summary>The time, large and light.</summary>
    public Font Clock => Get(8, Glyphs.LightFontName, 44f);

    private Font Get(int index, string face, float dips) =>
        _made[index] ??= new Font(face, dips * Scale, FontStyle.Regular, GraphicsUnit.Pixel);

    private readonly Dictionary<Font, int> _heights = new();
    private readonly Dictionary<Font, int> _ascents = new();

    public int Px(float dips) => (int)MathF.Round(dips * Scale);

    /// <summary>The height of a line in one of these fonts, measured once.</summary>
    public int LineHeight(Font font)
    {
        if (!_heights.TryGetValue(font, out int height))
            _heights[font] = height = Height(font);
        return height;
    }

    /// <summary>From the top of a line to the foot of its letters.</summary>
    public int Ascent(Font font)
    {
        if (!_ascents.TryGetValue(font, out int ascent))
        {
            var family = font.FontFamily;
            _ascents[font] = ascent = (int)MathF.Round(font.Size * family.GetCellAscent(font.Style) / family.GetEmHeight(font.Style));
        }

        return ascent;
    }

    public static int Width(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, Flags).Width;

    public static int Height(Font font) => TextRenderer.MeasureText("Ag", font, Size.Empty, Flags).Height;

    /// <summary>How wide <see cref="CardCanvas.Key"/> draws a key.</summary>
    public int KeyWidth(string text) => Width(text, Small) + Px(14);

    /// <summary>Cuts text to a width, ending it with an ellipsis.</summary>
    public static string Fit(string text, Font font, int width)
    {
        if (text.Length == 0 || Width(text, font) <= width)
            return text;

        // Halving finds the longest cut that fits without measuring every length.
        int low = 0, high = text.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (Width(text[..middle].TrimEnd() + "…", font) <= width)
                low = middle;
            else
                high = middle - 1;
        }

        return low == 0 ? "…" : text[..low].TrimEnd() + "…";
    }

    /// <summary>
    /// Breaks text between words into lines no wider than a width, at most
    /// <paramref name="most"/> of them. What is left over ends the last line,
    /// cut with an ellipsis.
    /// </summary>
    public static List<string> Wrap(string text, Font font, int width, int most)
    {
        var lines = new List<string>();
        string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string line = "";
        for (int i = 0; i < words.Length; i++)
        {
            string longer = line.Length == 0 ? words[i] : line + " " + words[i];
            if (line.Length == 0 || Width(longer, font) <= width)
            {
                line = longer;
                continue;
            }

            if (lines.Count >= most - 1)
            {
                line = line + " " + string.Join(' ', words[i..]);
                break;
            }

            lines.Add(Fit(line, font, width));
            line = words[i];
        }

        if (line.Length > 0)
            lines.Add(Fit(line, font, width));
        return lines;
    }

    public void Dispose()
    {
        foreach (var font in _made)
            font?.Dispose();
    }
}

/// <summary>
/// What a card is drawn on. It knows the theme, so every card ends up with the
/// same bars, rules and text, and it collects the places that answer the mouse.
/// </summary>
internal sealed unsafe class CardCanvas : IDisposable
{
    /// <summary>How round things are, in DIPs: a tile, a button or a cover on it, and a key.</summary>
    public const float TileRadius = 8f;
    public const float ButtonRadius = 6f;
    public const float KeyRadius = 5f;

    /// <summary>A row of a list, a button under the tiles, and a button on one.</summary>
    public const float RowDips = 27f;
    public const float ButtonDips = 30f;
    public const float SmallButtonDips = 22f;

    // The edge of a button or a key: enough to lift it off a tile.
    private static readonly Color ButtonEdge = Theme.Blend(Theme.Lifted, Theme.Ink, 0.08);

    // How dark the shade under a tile is, one DIP further down at a time.
    private static readonly double[] Shade = [0.85, 0.5, 0.2];

    private readonly List<CardHit> _hits = new();
    private nint _dc;
    private nint _section;
    private nint _previous;
    private nint _pixels;
    private bool _finished;

    // The card is drawn into a block of pixels that Windows' own drawing can
    // reach directly. The text is set by Windows, and on an ordinary Bitmap
    // every piece of text has the whole picture copied out to Windows and
    // back, which made a card with fifty pieces of text take five times as
    // long to draw.
    private readonly Color _ground;
    private Rectangle _open;

    /// <param name="ground">The colour the card starts filled with; the cards' dark ground when left out.</param>
    public CardCanvas(int width, int height, CardFonts fonts, Color? ground = null)
    {
        _ground = ground ?? Theme.Ground;
        Back = _ground;
        Fonts = fonts;
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);

        nint screen = Native.GetDC(0);
        try
        {
            _dc = Native.CreateCompatibleDC(screen);
        }
        finally
        {
            Native.ReleaseDC(0, screen);
        }

        // Top-down rows of four bytes a pixel. The fourth is not used: text
        // set by Windows leaves it at zero, so the finished card ignores it.
        var header = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Native.BITMAPINFOHEADER),
            biWidth = Width,
            biHeight = -Height,
            biPlanes = 1,
            biBitCount = 32,
        };

        if (_dc != 0)
            _section = Native.CreateDIBSection(_dc, ref header, 0, out _pixels, 0, 0);

        if (_dc == 0 || _section == 0 || _pixels == 0)
        {
            Release();
            throw new InvalidOperationException($"No drawing surface of {Width} by {Height} could be made.");
        }

        _previous = Native.SelectObject(_dc, _section);
        try
        {
            G = Graphics.FromHdc(_dc);
            G.Clear(Back);
            G.SmoothingMode = SmoothingMode.AntiAlias;
            G.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // Smoothed in greys, like the panel: the coloured fringes of
            // ClearType show on a neutral ground.
            G.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        }
        catch
        {
            G?.Dispose();
            Release();
            throw;
        }
    }

    public CardFonts Fonts { get; }

    public Graphics G { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The colour under the text being drawn; GDI needs it to smooth the letters.</summary>
    public Color Back { get; set; }

    public int Px(float dips) => Fonts.Px(dips);

    public void Text(string text, Font font, int x, int y, Color color) =>
        TextRenderer.DrawText(G, text, font, new Point(x, y), color, Back, CardFonts.Flags);

    /// <summary>Text on a picture, where there is no one colour behind it.</summary>
    public void TextOver(string text, Font font, int x, int y, Color color) =>
        TextRenderer.DrawText(G, text, font, new Point(x, y), color, CardFonts.Flags);

    public void TextRight(string text, Font font, int right, int y, Color color) =>
        Text(text, font, right - CardFonts.Width(text, font), y, color);

    public void TextCentred(string text, Font font, int x, int width, int y, Color color) =>
        Text(text, font, x + (width - CardFonts.Width(text, font)) / 2, y, color);

    /// <summary>Text centred both ways in a box.</summary>
    public void TextIn(string text, Font font, Rectangle box, Color color) =>
        TextRenderer.DrawText(G, text, font, box, color, Back,
            CardFonts.Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

    /// <summary>Text centred top to bottom in a row.</summary>
    public void TextRow(string text, Font font, int x, int top, int height, Color color) =>
        Text(text, font, x, top + (height - Fonts.LineHeight(font)) / 2, color);

    /// <summary>Text centred top to bottom in a row, ending at <paramref name="right"/>.</summary>
    public void TextRowRight(string text, Font font, int right, int top, int height, Color color) =>
        TextRight(text, font, right, top + (height - Fonts.LineHeight(font)) / 2, color);

    /// <summary>Quieter text after other text in a row, standing on the same line as that text's font.</summary>
    public void TextBeside(string text, Font font, Font beside, int x, int top, int height, Color color) =>
        Text(text, font, x, Beside(font, beside, top + (height - Fonts.LineHeight(beside)) / 2), color);

    // Where text goes to stand on the same line as text in another font.
    private int Beside(Font font, Font beside, int besideTop) => besideTop + Fonts.Ascent(beside) - Fonts.Ascent(font);

    /// <summary>From the card's edge to a tile, and from one tile to the next.</summary>
    public int Edge => Px(8);

    /// <summary>
    /// The top of a card, on its ground: the title and, when there is room
    /// for one, a quieter note at the right. Returns where the first tile starts.
    /// </summary>
    public int Heading(string title, string? note)
    {
        int side = Px(16);
        int y = Px(11);
        Text(title, Fonts.Title, side, y, Theme.Ink);
        if (!string.IsNullOrEmpty(note))
        {
            int room = Width - 2 * side - CardFonts.Width(title, Fonts.Title) - Px(14);
            if (room > Px(40))
            {
                TextRight(CardFonts.Fit(note, Fonts.Small, room), Fonts.Small, Width - side, Beside(Fonts.Small, Fonts.Title, y), Theme.Ink3);
            }
        }

        return y + Fonts.LineHeight(Fonts.Title) + Px(10);
    }

    /// <summary>A small heading over a group of rows. Returns where the rows start.</summary>
    public int Label(string text, int x, int y)
    {
        Text(text, Fonts.Small, x, y, Theme.Ink3);
        return y + Fonts.LineHeight(Fonts.Small) + Px(4);
    }

    /// <summary>A raised button with its words in the middle. A small one goes on a tile, beside other things.</summary>
    public void Button(string text, Rectangle box, Action? click, Color? ink = null, bool small = false)
    {
        Fill(box, Theme.Lifted, Px(ButtonRadius));
        Outline(box, ButtonEdge, Px(ButtonRadius), Math.Max(1, Px(1)));
        var before = Back;
        Back = Theme.Lifted;
        TextIn(text, small ? Fonts.Small : Fonts.Body, box, ink ?? Theme.Ink);
        Back = before;
        if (click != null)
            Hit(box, click);
    }

    /// <summary>How wide a small button with these words is.</summary>
    public int SmallButtonWidth(string text) => CardFonts.Width(text, Fonts.Small) + Px(18);

    /// <summary>
    /// A key as it looks on a keyboard, for naming one to press: an edge that
    /// is thicker underneath. Centred in a row; returns how wide it is.
    /// </summary>
    public int Key(string text, int x, int top, int height)
    {
        int width = Fonts.KeyWidth(text);
        int tall = Fonts.LineHeight(Fonts.Small) + Px(6);
        int line = Math.Max(1, Px(1));
        var box = new Rectangle(x, top + (height - tall) / 2, width, tall);
        Fill(box, Theme.Blend(Theme.Lifted, Theme.Ink, 0.16), Px(KeyRadius));
        var cap = new Rectangle(box.X + line, box.Y + line, box.Width - 2 * line, box.Height - line - Px(2.5f));
        Fill(cap, Theme.Lifted, Px(KeyRadius) - line);
        var before = Back;
        Back = Theme.Lifted;
        TextIn(text, Fonts.Small, cap, Theme.Ink);
        Back = before;
        return width;
    }

    public void Rule(int x, int y, int width)
    {
        using var brush = new SolidBrush(Theme.Line);
        G.FillRectangle(brush, x, y, width, Math.Max(1, Px(1)));
    }

    public void Fill(RectangleF box, Color color, float radius = 0)
    {
        using var brush = new SolidBrush(color);
        if (radius <= 0)
        {
            G.FillRectangle(brush, box);
            return;
        }

        using var path = Rounded(box, radius);
        G.FillPath(brush, path);
    }

    public void Outline(RectangleF box, Color color, float radius, float width = 1f)
    {
        using var pen = new Pen(color, Math.Max(1f, width));
        using var path = Rounded(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1), radius);
        G.DrawPath(pen, path);
    }

    /// <summary>
    /// A tile for one section of a card: a lighter block with a thin edge, a
    /// faint line of light along its top and a soft shade under it. Text drawn
    /// on it needs <see cref="Back"/> set to the tile's colour.
    /// </summary>
    public void Tile(Rectangle box)
    {
        Fill(box, Theme.Tile, Px(TileRadius));
        Frame(box);
    }

    /// <summary>
    /// Starts a tile whose height isn't known yet, the width of the card less
    /// its edges. What is drawn from here to <see cref="EndTile"/> is on it.
    /// </summary>
    public void BeginTile(int top)
    {
        // The tile's colour is laid down to the bottom of the card, where
        // nothing has been drawn yet; EndTile gives back what the tile didn't use.
        _open = new Rectangle(Edge, top, Width - 2 * Edge, 0);
        using var brush = new SolidBrush(Theme.Tile);
        G.FillRectangle(brush, _open.X, top, _open.Width, Height - top);
        Back = Theme.Tile;
    }

    /// <summary>Ends the tile at <paramref name="bottom"/> and returns where the next thing goes.</summary>
    public int EndTile(int bottom)
    {
        var box = new Rectangle(_open.X, _open.Y, _open.Width, Math.Max(1, bottom - _open.Y));
        using (var ground = new SolidBrush(_ground))
        {
            G.FillRectangle(ground, box.X, bottom, box.Width, Height - bottom);

            // The corners are rounded by painting the ground back over them.
            using var around = new GraphicsPath(FillMode.Alternate);
            around.AddRectangle(new RectangleF(box.X - 1, box.Y - 1, box.Width + 2, box.Height + 2));
            using var shape = Rounded(box, Px(TileRadius));
            around.AddPath(shape, false);
            G.FillPath(ground, around);
        }

        Back = _ground;
        Frame(box);
        return bottom + Edge;
    }

    // A tile's edge, the line of light along its top and the shade under it.
    private void Frame(Rectangle box)
    {
        float radius = Px(TileRadius);
        int line = Math.Max(1, Px(1));

        // The shade: copies of the tile's foot, each a little lower and
        // fainter, drawn furthest first and only where they show from under it.
        var state = G.Save();
        using (var shape = Rounded(box, radius))
        {
            int foot = box.Bottom - (int)radius;
            G.SetClip(new Rectangle(box.X, foot, box.Width, (int)radius + (Shade.Length + 1) * line));
            G.SetClip(shape, CombineMode.Exclude);
            for (int i = Shade.Length; i > 0; i--)
                Fill(new RectangleF(box.X, foot - 2 * radius + i * line, box.Width, 3 * radius), Theme.Blend(_ground, Theme.TileShade, Shade[i - 1]), radius);
        }

        G.Restore(state);

        Outline(box, Theme.TileEdge, radius, line);

        // The light is strongest in the middle and gone where the corners begin.
        var top = new RectangleF(box.X + radius, box.Y + line, box.Width - 2 * radius, line);
        if (top.Width < 1f)
            return;

        using var light = new LinearGradientBrush(new RectangleF(top.X - 1f, top.Y, top.Width + 2f, top.Height), Theme.Tile, Theme.Tile, LinearGradientMode.Horizontal)
        {
            InterpolationColors = new ColorBlend { Colors = [Theme.Tile, Theme.TileLight, Theme.TileLight, Theme.Tile], Positions = [0f, 0.2f, 0.8f, 1f] },
        };
        G.FillRectangle(light, top);
    }

    /// <summary>
    /// A level from 0 to 1 as a rounded bar. Like the panel's capsules it is
    /// brightest where it ends, which is the place that says how much.
    /// </summary>
    public void Bar(int x, int y, int width, int height, double value, Color? fill = null)
    {
        Fill(new RectangleF(x, y, width, height), Theme.Track, height / 2f);
        float filled = (float)(width * Math.Clamp(value, 0, 1));
        if (filled < 1f)
            return;

        Color bright = fill ?? Theme.Fill;
        var box = new RectangleF(x, y, Math.Max(height, filled), height);
        using var brush = new LinearGradientBrush(new RectangleF(box.X - 1f, box.Y, box.Width + 2f, box.Height), Theme.Blend(Theme.Track, bright, 0.42), bright, LinearGradientMode.Horizontal);
        using var shape = Rounded(box, height / 2f);
        G.FillPath(brush, shape);
    }

    /// <summary>
    /// The round handle of a slider, ringed in the card's colour so it reads
    /// against the bar on either side of it.
    /// </summary>
    public void Knob(int left, int right, int centreY, float level, int size, Color color)
    {
        float x = left + Math.Clamp(level, 0f, 1f) * (right - left);
        x = Math.Clamp(x, left + size / 2f, right - size / 2f);
        int ring = Math.Max(1, Px(2));
        Fill(new RectangleF(x - size / 2f - ring, centreY - size / 2f - ring, size + 2 * ring, size + 2 * ring), Back, size);
        Fill(new RectangleF(x - size / 2f, centreY - size / 2f, size, size), color, size / 2f);
    }

    public void Glyph(string glyph, RectangleF box, Color color) => Glyphs.Draw(G, glyph, box, color);

    /// <summary>Marks a place that answers the mouse. <paramref name="round"/> lights it as a circle, for a round button.</summary>
    public void Hit(Rectangle bounds, Action? click = null, Action<int>? wheel = null, Action<double>? slide = null, bool round = false, Action<Point>? menu = null) =>
        _hits.Add(new CardHit(bounds, click, wheel, slide, round, menu));

    /// <summary>
    /// Hands over the finished card, cut off below <paramref name="height"/>
    /// when one is given: a card can be drawn on a canvas taller than it turns
    /// out to need. The canvas is done after this.
    /// </summary>
    public CardImage Finish(int height = 0)
    {
        if (_finished)
            throw new InvalidOperationException("The canvas has already been handed over.");

        _finished = true;
        G.Dispose();
        Native.GdiFlush();

        // The rows that are wanted are copied into a picture of their own,
        // which no longer needs the canvas.
        int tall = height > 0 ? Math.Min(height, Height) : Height;
        Bitmap? bitmap = null;
        try
        {
            bitmap = new Bitmap(Width, tall, PixelFormat.Format32bppRgb);
            var data = bitmap.LockBits(new Rectangle(0, 0, Width, tall), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
            try
            {
                long row = (long)Width * 4;
                for (int y = 0; y < tall; y++)
                    Buffer.MemoryCopy((byte*)_pixels + y * row, (byte*)data.Scan0 + (long)y * data.Stride, row, row);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
        catch
        {
            bitmap?.Dispose();
            throw;
        }
        finally
        {
            Release();
        }

        return new CardImage(bitmap, _hits.ToArray());
    }

    private void Release()
    {
        if (_dc != 0)
        {
            if (_previous != 0)
                Native.SelectObject(_dc, _previous);
            Native.DeleteDC(_dc);
            _dc = 0;
            _previous = 0;
        }

        if (_section != 0)
        {
            Native.DeleteObject(_section);
            _section = 0;
            _pixels = 0;
        }
    }

    public static GraphicsPath Rounded(RectangleF box, float radius)
    {
        float d = Math.Max(0.5f, Math.Min(radius * 2, Math.Min(box.Width, box.Height)));
        var path = new GraphicsPath();
        path.AddArc(box.X, box.Y, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Y, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.X, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (!_finished)
        {
            _finished = true;
            G.Dispose();
            Release();
        }
    }
}
