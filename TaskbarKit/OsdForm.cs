namespace TaskbarKit;

/// <summary>A small click-through popup next to the taskbar that never takes focus.</summary>
internal sealed class OsdForm : Form
{
    private const TextFormatFlags TextFlags =
        TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private const float IconDips = 18f;

    private readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 1500 };
    private string _glyph = "";
    private string _text = "";
    private float? _level;

    public OsdForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(36, 36, 36);
        ForeColor = Color.White;
        Opacity = 0.97;
        DoubleBuffered = true;

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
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
        if (!Visible)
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
            int barHeight = Px(3, scale);
            int barTop = Height - Px(14, scale);
            int barWidth = Width - 2 * pad;
            using var track = new SolidBrush(Color.FromArgb(84, 84, 84));
            using var fill = new SolidBrush(ForeColor);
            e.Graphics.FillRectangle(track, pad, barTop, barWidth, barHeight);
            e.Graphics.FillRectangle(fill, pad, barTop, (int)(barWidth * Math.Clamp(level, 0f, 1f)), barHeight);
        }
    }

    private static Font CreateTextFont(float scale) => new(Glyphs.TextFontName, 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel);

    private static int Px(float dips, float scale) => (int)MathF.Round(dips * scale);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _hideTimer.Dispose();
        base.Dispose(disposing);
    }
}
