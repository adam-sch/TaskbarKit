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

    public const string ChevronLeft = "";
    public const string ChevronRight = "";
    public const string Settings = "";

    public static readonly string IconFontName = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    public static readonly string TextFontName = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";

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
