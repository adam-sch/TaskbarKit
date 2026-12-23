namespace TaskbarKit;

/// <summary>
/// A small click-through popup next to the taskbar that never takes focus,
/// drawn as a card is. It is drawn once, when it is shown.
/// </summary>
internal sealed class OsdForm : Form
{
    private readonly System.Windows.Forms.Timer _hideTimer = new() { Interval = 1500 };
    private readonly WindowFade _fade;
    private CardImage? _image;

    public OsdForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Ground;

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

    /// <summary>Shows a message for a moment.</summary>
    public void ShowMessage(string glyph, string text) => ShowDrawn((scale, most) => DrawMessage(glyph, text, scale, most));

    /// <summary>Shows how loud something is, from 0 to 1, for a moment.</summary>
    /// <param name="name">What it is the volume of.</param>
    public void ShowLevel(string name, float level, bool muted) => ShowDrawn((scale, most) => DrawLevel(name, level, muted, scale, most));

    private void ShowDrawn(Func<float, int, CardImage> draw)
    {
        var screen = Screen.PrimaryScreen;
        if (screen == null)
            return;

        float scale = DeviceDpi / 96f;
        Rectangle bounds = screen.Bounds;
        Rectangle work = screen.WorkingArea;
        int margin = (int)MathF.Round(12 * scale);

        var image = draw(scale, work.Width - 2 * margin);
        _image?.Dispose();
        _image = image;

        // Sit just inside the work area, on whichever edge the taskbar is docked.
        Size size = image.Bitmap.Size;
        int y = work.Top > bounds.Top ? work.Top + margin : work.Bottom - size.Height - margin;
        Bounds = new Rectangle(work.Left + (work.Width - size.Width) / 2, y, size.Width, size.Height);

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
        if (_image != null)
            e.Graphics.DrawImageUnscaled(_image.Bitmap, 0, 0);
    }

    // ---- Drawing ----------------------------------------------------------

    /// <param name="most">The widest it may be; a longer message is cut.</param>
    public static CardImage DrawMessage(string glyph, string text, float scale, int most)
    {
        using var fonts = new CardFonts(scale);
        int pad = fonts.Px(18);
        int icon = fonts.Px(18);
        int left = pad + (glyph.Length > 0 ? icon + fonts.Px(12) : 0);
        int height = fonts.Px(46);
        text = CardFonts.Fit(text, fonts.Strong, Math.Max(fonts.Px(60), most - left - pad));

        using var c = new CardCanvas(left + CardFonts.Width(text, fonts.Strong) + pad, height, fonts);
        if (glyph.Length > 0)
        {
            // Amber when something didn't work, red for a microphone that is off.
            Color colour = glyph == Glyphs.Warning ? Theme.Warm : glyph == Glyphs.MicrophoneOff ? Theme.Alert : Theme.Ink;
            if (colour != Theme.Ink)
                Theme.Glow(c.G, new PointF(pad + icon / 2f, height / 2f), fonts.Px(22), Color.FromArgb(60, colour));
            c.Glyph(glyph, new RectangleF(pad, (height - icon) / 2f, icon, icon), colour);
        }

        c.TextRow(text, fonts.Strong, left, 0, height, Theme.Ink);
        return c.Finish();
    }

    /// <param name="most">The widest it may be; a longer name is cut.</param>
    public static CardImage DrawLevel(string name, float level, bool muted, float scale, int most)
    {
        using var fonts = new CardFonts(scale);
        int pad = fonts.Px(18);
        int icon = fonts.Px(18);
        int left = pad + icon + fonts.Px(12);
        int width = Math.Min(most, fonts.Px(260));
        int right = width - pad;

        // A muted level is still said: it is what unmuting goes back to.
        string percent = $"{MathF.Round(Math.Clamp(level, 0f, 1f) * 100f):0}%";
        string figure = muted ? $"Muted at {percent}" : percent;
        int figureWidth = CardFonts.Width(figure, fonts.Strong);

        using var c = new CardCanvas(width, fonts.Px(60), fonts);
        Color ink = muted ? Theme.Ink3 : Theme.Ink;
        c.Glyph(muted || level <= 0f ? Glyphs.Mute : Glyphs.Volume, new RectangleF(pad, (c.Height - icon) / 2f, icon, icon), ink);

        int row = fonts.Px(20);
        int top = fonts.Px(12);
        c.TextRow(CardFonts.Fit(name, fonts.Body, right - left - figureWidth - fonts.Px(12)), fonts.Body, left, top, row, Theme.Ink2);
        c.TextRowRight(figure, fonts.Strong, right, top, row, ink);
        c.Bar(left, top + row + fonts.Px(8), right - left, fonts.Px(6), level, muted ? Theme.Dim : Theme.Sound);
        return c.Finish();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fade.Dispose();
            _hideTimer.Dispose();
            _image?.Dispose();
            _image = null;
        }

        base.Dispose(disposing);
    }
}
