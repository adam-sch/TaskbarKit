using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TaskbarKit;

/// <summary>
/// Solid, single-colour weather icons, drawn by hand for the same reason as
/// the device icons: outline icons are hard to read at taskbar size.
///
/// Each icon is laid out on a 24 x 24 grid, drawn several times too large and
/// then shrunk. The shrinking is what smooths the edges, which leaves the
/// drawing free to cut one shape out of another (the bite out of the moon,
/// the gap between a cloud and the sun behind it).
/// </summary>
internal static class WeatherIcons
{
    private const float Grid = 24f;
    private const int Oversample = 4;
    private static readonly Color Nothing = Color.FromArgb(0, 0, 0, 0);

    /// <summary>Renders one icon as a square bitmap. The caller owns it.</summary>
    public static Bitmap Render(WeatherKind kind, bool isDay, int size, Color ink)
    {
        int large = size * Oversample;
        using var drawing = new Bitmap(large, large, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(drawing))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(large / Grid, large / Grid);
            Paint(g, kind, isDay, ink, Grid / size);
        }

        var icon = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(icon))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(drawing, new Rectangle(0, 0, size, size), 0, 0, large, large, GraphicsUnit.Pixel, attributes);
        }

        return icon;
    }

    /// <param name="unit">Grid units per pixel of the finished icon, for lining flat edges up with pixel rows.</param>
    private static void Paint(Graphics g, WeatherKind kind, bool isDay, Color ink, float unit)
    {
        switch (kind)
        {
            case WeatherKind.Clear:
                if (isDay)
                    Sun(g, ink, 12f, 12f, disc: 4.8f, rayFrom: 7.4f, rayTo: 10.4f, rayWidth: 2.2f);
                else
                    Moon(g, ink, 11.2f, 12.6f, 8.4f);
                break;

            case WeatherKind.PartlyCloudy:
                // The sun looks out from behind the cloud's right shoulder, the
                // moon from behind its left, where the crescent's body is.
                if (isDay)
                {
                    Sun(g, ink, 15.8f, 8.2f, disc: 3.6f, rayFrom: 5.5f, rayTo: 7.5f, rayWidth: 1.8f);
                    Cloud(g, ink, 1.5f, 9.6f, 17.5f, unit, clearMargin: 1.5f);
                }
                else
                {
                    Moon(g, ink, 9.0f, 8.8f, 6.6f);
                    Cloud(g, ink, 5.0f, 9.6f, 17.5f, unit, clearMargin: 1.5f);
                }

                break;

            case WeatherKind.Cloudy:
                Cloud(g, ink, 1.5f, 5.5f, 21f, unit);
                break;

            case WeatherKind.Fog:
                RaisedCloud(g, ink, unit);
                Bar(g, ink, 4.5f, 19.5f, 15.8f, unit);
                Bar(g, ink, 4.5f, 19.5f, 19.3f, unit);
                break;

            case WeatherKind.Drizzle:
                RaisedCloud(g, ink, unit);
                Line(g, ink, 9.6f, 16.4f, 8.4f, 19.6f);
                Line(g, ink, 15.4f, 16.4f, 14.2f, 19.6f);
                break;

            case WeatherKind.Rain:
                RaisedCloud(g, ink, unit);
                Line(g, ink, 7.8f, 16.2f, 6.0f, 21.6f);
                Line(g, ink, 12.8f, 16.2f, 11.0f, 21.6f);
                Line(g, ink, 17.8f, 16.2f, 16.0f, 21.6f);
                break;

            case WeatherKind.Snow:
                RaisedCloud(g, ink, unit);
                Dot(g, ink, 7f, 17.3f);
                Dot(g, ink, 12f, 17.3f);
                Dot(g, ink, 17f, 17.3f);
                Dot(g, ink, 9.5f, 21.2f);
                Dot(g, ink, 14.5f, 21.2f);
                break;

            case WeatherKind.Thunder:
                RaisedCloud(g, ink, unit);
                Bolt(g, ink);
                break;
        }
    }

    private static void Sun(Graphics g, Color ink, float cx, float cy, float disc, float rayFrom, float rayTo, float rayWidth)
    {
        using var brush = new SolidBrush(ink);
        g.FillEllipse(brush, cx - disc, cy - disc, disc * 2f, disc * 2f);

        using var pen = new Pen(ink, rayWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 8; i++)
        {
            float angle = i * MathF.PI / 4f;
            float dx = MathF.Cos(angle), dy = MathF.Sin(angle);
            g.DrawLine(pen, cx + dx * rayFrom, cy + dy * rayFrom, cx + dx * rayTo, cy + dy * rayTo);
        }
    }

    /// <summary>A crescent: a disc with a bite taken out of its upper right.</summary>
    private static void Moon(Graphics g, Color ink, float cx, float cy, float radius)
    {
        using var brush = new SolidBrush(ink);
        g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);

        float bite = radius * 0.83f;
        float bx = cx + radius * 0.50f, by = cy - radius * 0.48f;
        g.CompositingMode = CompositingMode.SourceCopy;
        using (var none = new SolidBrush(Nothing))
            g.FillEllipse(none, bx - bite, by - bite, bite * 2f, bite * 2f);
        g.CompositingMode = CompositingMode.SourceOver;
    }

    /// <summary>The cloud that sits at the top of every icon with something falling from it.</summary>
    private static void RaisedCloud(Graphics g, Color ink, float unit) => Cloud(g, ink, 2.5f, 1.5f, 19f, unit);

    /// <summary>
    /// A cloud whose box starts at (x, y) and is <paramref name="width"/> wide
    /// and 0.62 times that tall. A clear margin first wipes a band around the
    /// cloud, so that it reads as being in front of what is already drawn.
    /// </summary>
    private static void Cloud(Graphics g, Color ink, float x, float y, float width, float unit, float clearMargin = 0f)
    {
        // Nudged so the flat underside lands exactly on a pixel row and stays sharp.
        float underside = y + 0.62f * width;
        y += MathF.Round(underside / unit) * unit - underside;

        // Three overlapping solid shapes: a flat base and two bumps.
        using var basePart = Pill(x, y + 0.30f * width, width, 0.32f * width);
        using var leftBump = Disc(x + 0.31f * width, y + 0.34f * width, 0.21f * width);
        using var rightBump = Disc(x + 0.60f * width, y + 0.27f * width, 0.27f * width);
        GraphicsPath[] parts = [basePart, leftBump, rightBump];

        if (clearMargin > 0f)
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            using var none = new SolidBrush(Nothing);
            using var band = new Pen(Nothing, clearMargin * 2f) { LineJoin = LineJoin.Round };
            foreach (var part in parts)
            {
                g.FillPath(none, part);
                g.DrawPath(band, part);
            }

            g.CompositingMode = CompositingMode.SourceOver;
        }

        using var brush = new SolidBrush(ink);
        foreach (var part in parts)
            g.FillPath(brush, part);
    }

    private static void Line(Graphics g, Color ink, float x1, float y1, float x2, float y2)
    {
        using var pen = new Pen(ink, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, x1, y1, x2, y2);
    }

    /// <summary>A level bar, a whole number of pixels thick and sitting on whole pixel rows.</summary>
    private static void Bar(Graphics g, Color ink, float x1, float x2, float top, float unit)
    {
        float thick = MathF.Max(1f, MathF.Round(2f / unit)) * unit;
        using var path = Pill(x1, MathF.Round(top / unit) * unit, x2 - x1, thick);
        using var brush = new SolidBrush(ink);
        g.FillPath(brush, path);
    }

    private static void Dot(Graphics g, Color ink, float cx, float cy)
    {
        const float radius = 1.3f;
        using var brush = new SolidBrush(ink);
        g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
    }

    private static void Bolt(Graphics g, Color ink)
    {
        PointF[] points =
        [
            new(12.4f, 15.0f), new(15.8f, 15.0f), new(13.6f, 18.2f), new(16.0f, 18.2f),
            new(10.2f, 23.6f), new(11.8f, 19.8f), new(9.4f, 19.8f),
        ];
        using var brush = new SolidBrush(ink);
        g.FillPolygon(brush, points);
    }

    private static GraphicsPath Disc(float cx, float cy, float radius)
    {
        var path = new GraphicsPath();
        path.AddEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f);
        return path;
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
