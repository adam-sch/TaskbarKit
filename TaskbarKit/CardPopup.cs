using System.Drawing.Drawing2D;

namespace TaskbarKit;

/// <summary>A card that is one picture and answers nothing, such as the cheat sheet.</summary>
internal sealed class PictureCard(Func<float, Bitmap> draw) : Card
{
    public override CardImage Render(float scale) => new(draw(scale), []);
}

/// <summary>
/// The window a card is shown in: next to the taskbar, topmost, and never
/// taking focus, so the app in front keeps the keyboard.
///
/// A passive one lets the mouse through, like the cheat sheet. An interactive
/// one answers the mouse: the place under the cursor is lit, a left click runs
/// that place's action, and the wheel runs its wheel action. The wheel is fed
/// in by the mouse watcher (<see cref="WheelAt"/>), because Windows sends wheel
/// turns to the window with the keyboard, which this never is.
///
/// Nothing here runs while no card is showing. The one timer only runs for a
/// card that asks to be kept current, and only while that card is open.
/// </summary>
internal sealed class CardPopup : Form
{
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private const int WheelNotch = 120;

    private readonly bool _interactive;
    private readonly System.Windows.Forms.Timer _refresh = new();
    private readonly Action _redrawNow;
    private readonly WindowFade _fade;
    private Card? _card;
    private CardImage? _image;

    // The card that has just closed, still drawn while the window fades out.
    private CardImage? _ghost;
    private Rectangle _anchor;
    private float _scale = 1f;
    private int _hot = -1;
    private int _wheelRemainder;
    private int _redrawPending;

    // The slider being dragged, as its place on the card, or empty.
    private Rectangle _sliding;
    private volatile bool _dragging;

    // Whether the last press changed the card's size, and so what is under the cursor.
    private bool _pressMoved;
    private volatile bool _held;

    // A boxed Rectangle, swapped whole, so the mouse watcher's thread can read it.
    private volatile object _screenBounds = Rectangle.Empty;

    public CardPopup(bool interactive)
    {
        _interactive = interactive;
        _redrawNow = RedrawNow;

        // Never shown, as the window has no title bar. It is what tools that
        // list windows, and screen readers, call it.
        Text = interactive ? "TaskbarKit card" : "TaskbarKit cheat sheet";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Ground;
        DoubleBuffered = true;
        _fade = new WindowFade(this);
        _refresh.Tick += (_, _) => OnRefreshTick();
    }

    /// <summary>Where the open card is on screen, or an empty rectangle. Read from any thread.</summary>
    public Rectangle ScreenBounds => (Rectangle)_screenBounds;

    /// <summary>The card being shown, or null.</summary>
    public Card? Current => _card;

    /// <summary>True while a slider on the card is being dragged. Read from any thread.</summary>
    public bool Dragging => _dragging || _held;

    /// <summary>
    /// Keeps the card open while something that belongs to it is: a menu
    /// opened from it, which the cursor has to leave the card to reach.
    /// </summary>
    public void Hold(bool on)
    {
        // Counted: a menu and the window its item opens overlap.
        _holds = Math.Max(0, _holds + (on ? 1 : -1));
        _held = _holds > 0;
    }

    private int _holds;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            if (!_interactive)
                cp.ExStyle |= Native.WS_EX_TRANSPARENT;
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

    /// <summary>
    /// Shows a card next to the taskbar, centred on <paramref name="anchor"/>,
    /// which is the thing it belongs to in screen pixels. Showing the card that
    /// is already up only moves and redraws it.
    /// </summary>
    public void ShowCard(Card card, Rectangle anchor)
    {
        bool opening = !ReferenceEquals(card, _card);
        if (opening)
        {
            // One card taking another's place does so at once, in the same window.
            HideCard(swap: true);
            _card = card;
        }

        _anchor = anchor;
        _scale = ScaleAt(Centre(anchor));

        // A card may ask for a redraw from another thread, which needs the
        // window to exist to get back to this one.
        _ = Handle;

        try
        {
            if (opening)
            {
                card.Redraw = RequestRedraw;
                card.Dismiss = HideCard;
                card.Opened();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Opening a card", ex);
        }

        if (!Draw())
        {
            HideCard();
            return;
        }

        DropGhost();
        bool wasVisible = Visible;
        _fade.In();
        if (!wasVisible)
            Show();

        UpdateTimer();
    }

    private void DropGhost()
    {
        _ghost?.Dispose();
        _ghost = null;
    }

    /// <summary>Takes the card down and lets it stop whatever it was doing.</summary>
    public void HideCard() => HideCard(false);

    private void HideCard(bool swap)
    {
        _refresh.Stop();
        var card = _card;
        _card = null;
        _screenBounds = Rectangle.Empty;
        _hot = -1;
        Cursor = Cursors.Default;
        _wheelRemainder = 0;
        _sliding = Rectangle.Empty;
        _dragging = false;
        _held = false;
        _holds = 0;

        // The window fades out with the card's last picture still on it.
        // The card itself is closed now, and nothing on the picture answers.
        if (Visible && !swap && !IsDisposed && !Disposing)
        {
            if (_image != null)
            {
                DropGhost();
                _ghost = _image;
                _image = null;
            }

            if (!_fade.Leaving)
                _fade.Out(() =>
                {
                    Hide();
                    DropGhost();
                });
        }
        else if (!swap)
        {
            _fade.Cancel();
            if (Visible)
                Hide();
            DropGhost();
        }

        if (card != null)
        {
            card.Redraw = null;
            card.Dismiss = null;
            try
            {
                card.Closed();
            }
            catch (Exception ex)
            {
                Log.Error("Closing a card", ex);
            }
        }

        _image?.Dispose();
        _image = null;
    }

    /// <summary>A wheel turn at a point on screen, from the mouse watcher.</summary>
    public void WheelAt(Point screen, int delta)
    {
        if (!_interactive || _card == null || _image == null || !Visible)
            return;

        // Precision wheels and touchpads report fractions of a notch.
        if (Math.Sign(delta) != Math.Sign(_wheelRemainder))
            _wheelRemainder = 0;
        _wheelRemainder += delta;
        int notches = _wheelRemainder / WheelNotch;
        _wheelRemainder -= notches * WheelNotch;
        if (notches == 0)
            return;

        int index = HitAt(PointToClient(screen), hit => hit.Wheel != null);
        if (index < 0)
            return;

        var wheel = _image.Hits[index].Wheel!;
        Run(() => wheel(notches));
    }

    // ---- Drawing ----------------------------------------------------------

    /// <summary>Draws the card again and fits the window to it. False when the card could not be drawn.</summary>
    private bool Draw()
    {
        var card = _card;
        if (card == null)
            return false;

        CardImage image;
        try
        {
            image = card.Render(_scale);

            // On a small screen at a high scale the longest cards are taller
            // than the space beside the taskbar. A smaller one shows all of it.
            var work = Screen.FromPoint(Centre(_anchor)).WorkingArea;
            int room = work.Height - (int)MathF.Round(16 * _scale);
            if (image.Bitmap.Height > room && room > 0)
            {
                _scale = MathF.Max(0.75f, _scale * room / image.Bitmap.Height);
                image.Dispose();
                image = card.Render(_scale);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Drawing a card", ex);
            return false;
        }

        // A card of another size has rows that came or went, and the slider
        // being dragged may now be where another one was.
        if (_image != null && _image.Bitmap.Size != image.Bitmap.Size)
        {
            _sliding = Rectangle.Empty;
            _dragging = false;
        }

        _image?.Dispose();
        _image = image;
        Place(image.Bitmap.Size);
        _hot = _interactive && Visible ? HitAt(PointToClient(Cursor.Position), IsLive) : -1;
        Cursor = _hot >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
        return true;
    }

    // On whichever edge the taskbar is docked, just inside the work area, and
    // as near to centred on the anchor as the screen allows.
    private void Place(Size size)
    {
        Point centre = Centre(_anchor);
        var screen = Screen.FromPoint(centre);
        Rectangle bounds = screen.Bounds;
        Rectangle work = screen.WorkingArea;
        int margin = (int)MathF.Round(8 * _scale);

        int y;
        if (work.Top > bounds.Top)
            y = work.Top + margin;
        else if (work.Bottom < bounds.Bottom)
            y = work.Bottom - size.Height - margin;
        else
            y = centre.Y < bounds.Top + bounds.Height / 2 ? _anchor.Bottom + margin : _anchor.Top - size.Height - margin;

        int x = Math.Clamp(centre.X - size.Width / 2, work.Left + margin, Math.Max(work.Left + margin, work.Right - size.Width - margin));
        y = Math.Clamp(y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - size.Height));

        var target = new Rectangle(x, y, size.Width, size.Height);
        if (Bounds != target)
            Bounds = target;
        _screenBounds = target;
    }

    private static Point Centre(Rectangle box) => new(box.Left + box.Width / 2, box.Top + box.Height / 2);

    internal static float ScaleAt(Point point)
    {
        var at = new Native.POINT { X = point.X, Y = point.Y };
        nint monitor = Native.MonitorFromPoint(at, Native.MONITOR_DEFAULTTONEAREST);
        return Native.GetDpiForMonitor(monitor, Native.MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 ? dpi / 96f : 1f;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var image = _image ?? _ghost;
        if (image == null)
            return;

        e.Graphics.DrawImageUnscaled(image.Bitmap, 0, 0);
        if (_image == null)
            return;

        // The place under the cursor is lit, like a button on the taskbar. A
        // slider isn't: the block of light would hide the level it shows.
        if (_hot >= 0 && _hot < image.Hits.Count && image.Hits[_hot].Slide == null)
        {
            var hit = image.Hits[_hot];
            var box = hit.Bounds;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var lit = new SolidBrush(Color.FromArgb(26, Color.White));
            using var shape = CardCanvas.Rounded(box, hit.Round ? Math.Min(box.Width, box.Height) / 2f : CardCanvas.ButtonRadius * _scale);
            e.Graphics.FillPath(lit, shape);
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (_image == null && _ghost == null)
            base.OnPaintBackground(e);
    }

    // ---- Keeping a card current -------------------------------------------

    private void OnRefreshTick()
    {
        var card = _card;
        if (card == null)
        {
            _refresh.Stop();
            return;
        }

        bool changed;
        try
        {
            changed = card.Tick();
        }
        catch (Exception ex)
        {
            Log.Error("Refreshing a card", ex);
            changed = false;
        }

        if (changed && !Draw())
        {
            HideCard();
            return;
        }

        UpdateTimer();
    }

    private void UpdateTimer()
    {
        int wanted = _card?.RefreshMs ?? 0;
        if (wanted <= 0)
        {
            _refresh.Stop();
            return;
        }

        wanted = Math.Max(100, wanted);
        if (_refresh.Interval != wanted)
            _refresh.Interval = wanted;
        if (!_refresh.Enabled)
            _refresh.Start();
    }

    // Safe to call from any thread, and however often: requests that arrive
    // before the redraw has happened are folded into it.
    private void RequestRedraw()
    {
        if (Interlocked.Exchange(ref _redrawPending, 1) != 0)
            return;

        try
        {
            if (!IsDisposed && IsHandleCreated)
            {
                BeginInvoke(_redrawNow);
                return;
            }
        }
        catch (Exception)
        {
            // The window is on its way out.
        }

        Volatile.Write(ref _redrawPending, 0);
    }

    private void RedrawNow()
    {
        Volatile.Write(ref _redrawPending, 0);
        if (_card == null)
            return;

        if (!Draw())
            HideCard();
        else
            UpdateTimer();
    }

    // ---- Mouse ------------------------------------------------------------

    protected override void WndProc(ref Message m)
    {
        // The card is drawn for the monitor it opens on. Without this, moving
        // onto a monitor with different scaling would resize it.
        if (m.Msg == Native.WM_DPICHANGED)
            return;

        // A click works without bringing this window to the front.
        if (m.Msg == WM_MOUSEACTIVATE)
        {
            m.Result = MA_NOACTIVATE;
            return;
        }

        base.WndProc(ref m);
    }

    // Only what can be pressed is lit. A place that just takes the wheel is
    // often a whole area, like the calendar, and lighting that would be a glare.
    private static bool IsLive(CardHit hit) => hit.Click != null || hit.Slide != null;

    // Later places lie on top of earlier ones, so the search runs backwards.
    private int HitAt(Point client, Func<CardHit, bool> wanted)
    {
        var hits = _image?.Hits;
        if (hits == null)
            return -1;

        for (int i = hits.Count - 1; i >= 0; i--)
        {
            if (hits[i].Bounds.Contains(client) && wanted(hits[i]))
                return i;
        }

        return -1;
    }

    private void SetHot(int index)
    {
        if (index == _hot)
            return;

        _hot = index;
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_interactive)
            return;

        // A drag that began on a slider keeps moving it, wherever the cursor goes.
        if (!_sliding.IsEmpty && e.Button == MouseButtons.Left)
        {
            SlideTo(e.Location);
            return;
        }

        SetHot(HitAt(e.Location, IsLive));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _sliding = Rectangle.Empty;
        _dragging = false;
    }

    // The mouse can be taken from this window mid-drag, by Alt+Tab or a
    // window coming to the front, and the button's release then goes
    // elsewhere. The drag is over, and must not go on holding the card open.
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture)
            return;

        _sliding = Rectangle.Empty;
        _dragging = false;
    }

    // The card is drawn again after every move, so the slider is found again
    // by where it is rather than kept by reference.
    private void SlideTo(Point client)
    {
        var hits = _image?.Hits;
        if (hits == null)
            return;

        foreach (var hit in hits)
        {
            if (hit.Slide != null && hit.Bounds == _sliding)
            {
                double along = Math.Clamp((client.X - hit.Bounds.Left) / (double)Math.Max(1, hit.Bounds.Width), 0, 1);
                var slide = hit.Slide;
                Run(() => slide(along));
                return;
            }
        }

        _sliding = Rectangle.Empty;
        _dragging = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHot(-1);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!_interactive || _image == null)
            return;

        // A right-click opens the menu of whatever is under it, if it has one.
        if (e.Button == MouseButtons.Right)
        {
            int under = HitAt(e.Location, hit => hit.Menu != null);
            if (under >= 0)
            {
                var menu = _image.Hits[under].Menu!;
                var at = PointToScreen(e.Location);
                Run(() => menu(at));
            }

            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        // The second half of a double-click is meant for what the first half
        // pressed. Where that folded a list, something else is there now.
        if (e.Clicks > 1 && _pressMoved)
            return;
        _pressMoved = false;

        int index = HitAt(e.Location, hit => hit.Click != null || hit.Slide != null);
        if (index < 0)
            return;

        var pressed = _image.Hits[index];
        if (pressed.Slide != null)
        {
            _sliding = pressed.Bounds;
            _dragging = true;
            SlideTo(e.Location);
        }
        else
        {
            var size = _image.Bitmap.Size;
            Run(pressed.Click!);
            _pressMoved = _image != null && _image.Bitmap.Size != size;
        }
    }

    // Windows only sends these here if the mouse watcher did not take them first.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        WheelAt(PointToScreen(e.Location), e.Delta);
    }

    /// <summary>Runs a card's action, then shows what it changed.</summary>
    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error("A card action", ex);
        }

        // The action may have closed the card, or changed how often it wants to tick.
        if (_card == null)
            return;

        if (!Draw())
            HideCard();
        else
            UpdateTimer();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            HideCard();
            _fade.Dispose();
            DropGhost();
            _refresh.Dispose();
        }

        base.Dispose(disposing);
    }
}
