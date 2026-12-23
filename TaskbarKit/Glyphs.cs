using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TaskbarKit;

/// <summary>
/// Icons for the tray and the popup. The two device icons are solid shapes
/// drawn by hand, because the outline glyphs in the Windows icon font are hard
/// to read at tray size. Everything else comes from that font.
/// </summary>
internal static class Glyphs
{
    public const string Headphones = "";
    public const string Speakers = "";
    public const string Volume = "";
    public const string Mute = "";
    public const string Warning = "";
    public const string Check = "";

    public const string Microphone = "";
    public const string MicrophoneOff = "";
    public const string MusicNote = "";
    public const string Pause = "";
    public const string Play = "";
    public const string Next = "";
    public const string Previous = "";

    // Drawn by hand, like the device icons: nothing in the icon font reads at this size.
    public const string Launcher = "\uF8E0";
    public const string Processor = "\uF8E1";
    public const string Memory = "\uF8E2";

    public const string ChevronLeft = "";
    public const string ChevronRight = "";
    public const string ChevronDown = "\uE70D";
    public const string ChevronUp = "\uE70E";
    public const string Settings = "";

    public static readonly string IconFontName = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    public static readonly string TextFontName = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";


    /// <summary>The same face, heavier. Windows cuts a family's name off at 31 letters.</summary>
    public static readonly string StrongFontName = FontExists("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold";

    /// <summary>For figures too large to need any weight.</summary>
    public static readonly string LightFontName = FontExists("Segoe UI Variable Display Light") ? "Segoe UI Variable Display Light" : "Segoe UI Light";

    /// <summary>Renders one glyph as a square tray icon. The caller owns the returned icon.</summary>
    public static Icon RenderIcon(string glyph, int size, Color color)
    {
        using var bitmap = RenderBitmap(glyph, size, color);
        nint handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            Native.DestroyIcon(handle);
        }
    }

    public static Bitmap RenderBitmap(string glyph, int size, Color color)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        Draw(g, glyph, new RectangleF(0, 0, size, size), color);
        return bitmap;
    }

    /// <summary>Draws a glyph centred in a square box.</summary>
    public static void Draw(Graphics g, string glyph, RectangleF box, Color color)
    {
        GraphicsState state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            if (glyph == Headphones)
                DrawHeadphones(g, box, color);
            else if (glyph == Speakers)
                DrawSpeaker(g, box, color);
            else if (glyph == Launcher)
                DrawLauncher(g, box, color);
            else if (glyph == Processor)
                DrawProcessor(g, box, color);
            else if (glyph == Memory)
                DrawMemory(g, box, color);
            else
                DrawFontGlyph(g, glyph, box, color);
        }
        finally
        {
            g.Restore(state);
        }
    }

    // The two device icons are laid out on a 16 x 16 grid and scaled to the box.

    private static void DrawHeadphones(Graphics g, RectangleF box, Color color)
    {
        UseGrid(g, box);

        using var band = new Pen(color, 2.4f);
        g.DrawArc(band, 2.7f, 2.3f, 10.6f, 10.6f, 180f, 180f);

        using var cups = new GraphicsPath(FillMode.Winding);
        AddRoundedRect(cups, 1.3f, 7.4f, 4.2f, 7.2f, 1.6f);
        AddRoundedRect(cups, 10.5f, 7.4f, 4.2f, 7.2f, 1.6f);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, cups);
    }

    private static void DrawSpeaker(Graphics g, RectangleF box, Color color)
    {
        UseGrid(g, box);

        // Alternate fill turns the two driver circles into holes and the
        // small circle inside the woofer back into a solid dot.
        using var cabinet = new GraphicsPath(FillMode.Alternate);
        AddRoundedRect(cabinet, 3.4f, 1.2f, 9.2f, 13.6f, 2f);
        cabinet.AddEllipse(8f - 1.35f, 4.7f - 1.35f, 2.7f, 2.7f);
        cabinet.AddEllipse(8f - 2.9f, 10.1f - 2.9f, 5.8f, 5.8f);
        cabinet.AddEllipse(8f - 1.1f, 10.1f - 1.1f, 2.2f, 2.2f);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, cabinet);
    }

    // Lift-off: a dart leaving up and to the right, and the curved kick it left
    // behind. The notch in its tail keeps it from reading as a leaf.
    private static void DrawLauncher(Graphics g, RectangleF box, Color color)
    {
        UseGrid(g, box);

        using var kick = new Pen(color, 2.8f);
        g.DrawArc(kick, 2.1f, 3.7f, 10.2f, 10.2f, 87f, 96f);

        using var dart = new GraphicsPath();
        dart.AddBezier(3.6f, 5f, 6.4f, 2f, 10.4f, 0.6f, 15.5f, 0.5f);
        dart.AddBezier(15.5f, 0.5f, 15.4f, 5.6f, 14f, 9.6f, 11f, 12.4f);
        dart.AddLine(11f, 12.4f, 8.8f, 7.2f);
        dart.CloseFigure();
        using var brush = new SolidBrush(color);
        g.FillPath(brush, dart);
    }

    // A chip seen from above: a solid body with a window in it, and legs on every side.
    private static void DrawProcessor(Graphics g, RectangleF box, Color color)
    {
        UseGrid(g, box);

        using var brush = new SolidBrush(color);
        using var body = new GraphicsPath(FillMode.Alternate);
        AddRoundedRect(body, 2.6f, 2.6f, 10.8f, 10.8f, 2.2f);
        AddRoundedRect(body, 5.8f, 5.8f, 4.4f, 4.4f, 0.8f);
        g.FillPath(brush, body);

        using var leg = new Pen(color, 1.6f);
        foreach (float at in (float[])[5.6f, 10.4f])
        {
            g.DrawLine(leg, at, 0.4f, at, 2.8f);
            g.DrawLine(leg, at, 13.2f, at, 15.6f);
            g.DrawLine(leg, 0.4f, at, 2.8f, at);
            g.DrawLine(leg, 13.2f, at, 15.6f, at);
        }
    }

    // A memory module on its edge: a solid board with its chips cut out, and the contacts below.
    private static void DrawMemory(Graphics g, RectangleF box, Color color)
    {
        UseGrid(g, box);

        using var brush = new SolidBrush(color);
        using var board = new GraphicsPath(FillMode.Alternate);
        AddRoundedRect(board, 0.6f, 3f, 14.8f, 7.8f, 1.6f);
        board.AddRectangle(new RectangleF(3.4f, 5.4f, 3f, 3f));
        board.AddRectangle(new RectangleF(9.6f, 5.4f, 3f, 3f));
        g.FillPath(brush, board);
        foreach (float at in (float[])[2.2f, 6.1f, 9.9f, 13.8f])
            g.FillRectangle(brush, at - 0.9f, 11.6f, 1.8f, 2.4f);
    }

    private static void UseGrid(Graphics g, RectangleF box)
    {
        g.TranslateTransform(box.X, box.Y);
        g.ScaleTransform(box.Width / 16f, box.Height / 16f);
    }

    private static void AddRoundedRect(GraphicsPath path, float x, float y, float width, float height, float radius)
    {
        float d = radius * 2f;
        path.StartFigure();
        path.AddArc(x, y, d, d, 180f, 90f);
        path.AddArc(x + width - d, y, d, d, 270f, 90f);
        path.AddArc(x + width - d, y + height - d, d, d, 0f, 90f);
        path.AddArc(x, y + height - d, d, d, 90f, 90f);
        path.CloseFigure();
    }

    private static void DrawFontGlyph(Graphics g, string glyph, RectangleF box, Color color)
    {
        using var family = new FontFamily(IconFontName);
        using var path = new GraphicsPath();
        path.AddString(glyph, family, (int)FontStyle.Regular, box.Height, PointF.Empty, StringFormat.GenericTypographic);

        // Drawing the outline lets the glyph be centred and scaled exactly,
        // which text drawing does not guarantee at small sizes.
        RectangleF bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;

        float fit = Math.Min(box.Width, box.Height) * 0.94f;
        float scale = Math.Min(fit / bounds.Width, fit / bounds.Height);
        using var transform = new Matrix();
        transform.Translate(-(bounds.X + bounds.Width / 2f), -(bounds.Y + bounds.Height / 2f), MatrixOrder.Append);
        transform.Scale(scale, scale, MatrixOrder.Append);
        transform.Translate(box.X + box.Width / 2f, box.Y + box.Height / 2f, MatrixOrder.Append);
        path.Transform(transform);

        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static bool FontExists(string name)
    {
        try
        {
            using var font = new Font(name, 10f);
            return string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
