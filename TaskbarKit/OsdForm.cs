using System.Drawing.Drawing2D;

namespace TaskbarKit;

/// <summary>
/// A small click-through popup next to the taskbar that never takes focus,
/// in the same greys as the cards.
/// </summary>
internal sealed class OsdForm : Form
{
    private const TextFormatFlags TextFlags =
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private const float IconDips = 18f;

    private readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 1500 };
    private readonly WindowFade _fade;
    private string _glyph = "";
    private string _text = "";
    private float? _level;

    public OsdForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Surface;
        ForeColor = Theme.Ink;

        // Being see-through at all is what lets clicks pass to the window below.
        Opacity = 0.98;
        DoubleBuffered = true;
        Text = "TaskbarKit popup";
        _fade = new WindowFade(this, 0.98);

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            _fade.Out(Hide);
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = Native.DWMWCP_ROUND;
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        // The thin line Windows draws round the window, in the theme's grey. 0x00BBGGRR.
        int edge = Theme.Edge.R | (Theme.Edge.G << 8) | (Theme.Edge.B << 16);
        Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref edge, sizeof(int));
    }

    /// <summary>Shows a message for a moment. <paramref name="level"/> (0..1) adds a level bar.</summary>
    public void ShowMessage(string glyph, string text, float? level = null)
    {
        var screen = Screen.PrimaryScreen;
        if (screen == null)
            return;

        _glyph = glyph;
        _text = text;
        _level = level;

        float scale = DeviceDpi / 96f;
        using var textFont = CreateTextFont(scale);

        int pad = Px(18, scale);
        int glyphWidth = glyph.Length > 0 ? Px(IconDips, scale) : 0;
        int textWidth = TextRenderer.MeasureText(text, textFont, Size.Empty, TextFlags).Width;
        int width = pad + glyphWidth + (glyphWidth > 0 ? Px(10, scale) : 0) + textWidth + pad;
        if (level != null)
            width = Math.Max(width, Px(200, scale));
        int height = Px(level != null ? 54 : 44, scale);

        // Sit just inside the work area, on whichever edge the taskbar is docked.
        Rectangle bounds = screen.Bounds;
        Rectangle work = screen.WorkingArea;
        int margin = Px(12, scale);
        int y = work.Top > bounds.Top ? work.Top + margin : work.Bottom - height - margin;
        Bounds = new Rectangle(work.Left + (work.Width - width) / 2, y, width, height);

        Invalidate();
        bool wasVisible = Visible;
        _fade.In();
        if (!wasVisible)
            Show();

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        float scale = DeviceDpi / 96f;
        using var textFont = CreateTextFont(scale);

        int pad = Px(18, scale);
        int textAreaHeight = _level != null ? Height - Px(12, scale) : Height;
        int x = pad;

        if (_glyph.Length > 0)
        {
            int iconSize = Px(IconDips, scale);
            Glyphs.Draw(e.Graphics, _glyph, new RectangleF(x, (textAreaHeight - iconSize) / 2f, iconSize, iconSize), ForeColor);
            x += iconSize + Px(10, scale);
        }

        TextRenderer.DrawText(e.Graphics, _text, textFont, new Rectangle(x, 0, Width - x - pad, textAreaHeight), ForeColor, TextFlags);

        if (_level is float level)
        {
            int barHeight = Math.Max(3, Px(4, scale));
            int barTop = Height - Px(15, scale);
            int barWidth = Width - 2 * pad;
            float filled = barWidth * Math.Clamp(level, 0f, 1f);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var track = new SolidBrush(Theme.Track);
            using var fill = new SolidBrush(Theme.Fill);
            using (var whole = CardCanvas.Rounded(new RectangleF(pad, barTop, barWidth, barHeight), barHeight / 2f))
                e.Graphics.FillPath(track, whole);
            if (filled >= 1f)
            {
                using var part = CardCanvas.Rounded(new RectangleF(pad, barTop, Math.Max(barHeight, filled), barHeight), barHeight / 2f);
                e.Graphics.FillPath(fill, part);
            }
        }
    }

    private static Font CreateTextFont(float scale) => new(Glyphs.TextFontName, 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel);

    private static int Px(float dips, float scale) => (int)MathF.Round(dips * scale);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fade.Dispose();
            _hideTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
