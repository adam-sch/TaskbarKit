namespace TaskbarKit;

/// <summary>
/// Where the panel and each of its parts are on screen, in pixels. A part's
/// rectangle reaches halfway to its neighbours, so there is no dead space
/// between two parts. Made afresh whenever the panel moves or changes.
/// <see cref="Surface"/> says which panel it is: 0 for the one on the Windows
/// taskbar, and a bar's own number for one on another monitor.
/// </summary>
internal sealed class PanelHotspots
{
    private readonly (PanelPart Part, Rectangle Bounds)[] _parts;

    public PanelHotspots(Rectangle panel, (PanelPart Part, Rectangle Bounds)[] parts, int surface = 0)
    {
        Panel = panel;
        _parts = parts;
        Surface = surface;
    }

    public Rectangle Panel { get; }

    public int Surface { get; }

    public Rectangle Media => Of(PanelPart.Media);

    /// <summary>The part's rectangle, or an empty one when the part isn't shown.</summary>
    public Rectangle Of(PanelPart part)
    {
        foreach (var (candidate, bounds) in _parts)
        {
            if (candidate == part)
                return bounds;
        }

        return Rectangle.Empty;
    }

    public PanelPart At(int x, int y)
    {
        foreach (var (part, bounds) in _parts)
        {
            if (bounds.Contains(x, y))
                return part;
        }

        return PanelPart.None;
    }

    /// <summary>
    /// Turns the drawn parts into screen rectangles. Each one is widened to the
    /// middle of the gap on either side, and the outer two to the panel's ends.
    /// </summary>
    public static PanelHotspots Make(Native.RECT bounds, PanelSpan[] spans, int surface = 0)
    {
        var parts = new (PanelPart, Rectangle)[spans.Length];
        int width = bounds.Right - bounds.Left;
        for (int i = 0; i < spans.Length; i++)
        {
            float left = i == 0 ? 0 : (spans[i - 1].Right + spans[i].Left) / 2f;
            float right = i == spans.Length - 1 ? width : (spans[i].Right + spans[i + 1].Left) / 2f;
            int from = Math.Clamp((int)MathF.Round(left), 0, width);
            int to = Math.Clamp((int)MathF.Round(right), from, width);
            parts[i] = (spans[i].Part, Rectangle.FromLTRB(bounds.Left + from, bounds.Top, bounds.Left + to, bounds.Bottom));
        }

        return new PanelHotspots(Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom), parts, surface);
    }
}

/// <summary>A part of one particular panel: which panel, and which part of it.</summary>
internal readonly record struct PanelSpot(int Surface, PanelPart Part)
{
    public static readonly PanelSpot None = default;

    public bool IsNone => Part == PanelPart.None;
}

/// <summary>Puts a picture with per-pixel transparency into a layered window.</summary>
internal static class Layered
{
    /// <summary>Hands the bitmap to the window and positions it. False when Windows refused.</summary>
    public static bool Push(nint handle, Bitmap bitmap, int left, int top)
    {
        nint screenDc = Native.GetDC(0);
        nint memoryDc = Native.CreateCompatibleDC(screenDc);
        nint hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
        nint previous = Native.SelectObject(memoryDc, hBitmap);
        try
        {
            var size = new Native.SIZE { cx = bitmap.Width, cy = bitmap.Height };
            var source = new Native.POINT();
            var destination = new Native.POINT { X = left, Y = top };
            var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = Native.AC_SRC_ALPHA };
            return Native.UpdateLayeredWindow(handle, screenDc, ref destination, ref size, memoryDc, ref source, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.SelectObject(memoryDc, previous);
            Native.DeleteObject(hBitmap);
            Native.DeleteDC(memoryDc);
            Native.ReleaseDC(0, screenDc);
        }
    }
}

/// <summary>
/// A display-only panel drawn over the taskbar, just left of the tray. It
/// shows the clock and the weather; what they look like is PanelRenderer's
/// business, this class owns the window.
///
/// It is a separate window owned by the taskbar. Windows keeps an owned window
/// above its owner, so the panel follows the taskbar in front of and behind
/// other windows with no z-order bookkeeping here. The window ignores the
/// mouse entirely, so clicks and scrolling reach the taskbar underneath as if
/// the panel were not there.
///
/// Being owned by an Explorer window has two consequences, both handled in
/// Tick. The panel is destroyed whenever the taskbar is (an Explorer restart),
/// so it is rebuilt when the taskbar comes back. And Windows ties together the
/// input handling of an owner and the windows it owns, so the panel lives on a
/// thread of its own that does nothing but paint and can never keep the
/// taskbar waiting.
/// </summary>
internal sealed class TaskbarPanel : IDisposable
{
    // Short enough that the panel is gone within a frame or two of a
    // full-screen window covering the taskbar. A tick that changes nothing
    // costs a few window lookups and no drawing.
    private const uint TickMs = 50;

    // While the panel is hidden there is nothing to take away quickly, only a
    // taskbar to notice coming back, so the thread wakes a fifth as often.
    private const uint HiddenTickMs = 250;
    private const uint WM_PANEL_REFRESH = Native.WM_APP + 20;
    private const float GapDips = 8f;

    private sealed class PanelWindow : NativeWindow
    {
    }

    /// <summary>Where the panel hangs: its right edge, the taskbar's height, and a point to test for cover.</summary>
    private readonly record struct Anchor(int Right, int Top, int Height, int BarLeft, float DpiScale, Native.POINT Probe);

    private Thread? _thread;
    private uint _threadId;
    private volatile bool _enabled;
    private volatile bool _lightTaskbar;
    private volatile float _scale = 1f;
    private volatile WeatherSnapshot? _weather;
    private volatile PanelStatus _status = PanelStatus.None;
    private volatile PanelHotspots? _hotspots;
    private volatile bool _showing;
    private volatile int _hover;

    // The fields below are only touched on the panel thread.
    private PanelWindow? _window;
    private nint _taskbar;
    private nuint _timer;
    private uint _timerMs;
    private Bitmap? _frame;
    private PanelContent? _shown;
    private PanelSpan[] _spans = [];
    private (int Height, float Scale, bool Light) _frameKey;
    private long _lastMinute = -1;
    private Native.RECT _bounds;
    private bool _visible;
    private bool _stale = true;
    private bool _loggedPushFailure;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            RequestRefresh();
        }
    }

    /// <summary>True when the taskbar is light, so the panel draws dark text.</summary>
    public bool LightTaskbar
    {
        get => _lightTaskbar;
        set
        {
            if (_lightTaskbar != value)
            {
                _lightTaskbar = value;
                RequestRefresh();
            }
        }
    }

    /// <summary>The user's size setting, on top of the display's own scaling.</summary>
    public float Scale
    {
        get => _scale;
        set
        {
            if (_scale != value)
            {
                _scale = value;
                RequestRefresh();
            }
        }
    }

    /// <summary>
    /// Where the panel's parts are on screen right now, or null while the
    /// panel is hidden. Read from any thread.
    /// </summary>
    public PanelHotspots? Hotspots => _hotspots;

    /// <summary>The part under the cursor, which is drawn lit. Set from any thread.</summary>
    public PanelPart Hover
    {
        get => (PanelPart)_hover;
        set
        {
            if (_hover != (int)value)
            {
                _hover = (int)value;
                RequestRefresh();
            }
        }
    }

    /// <summary>
    /// True while the panel is on screen. False when it is turned off, or
    /// hidden because something covers the taskbar. Read from any thread.
    /// </summary>
    public bool Showing => _showing;

    /// <summary>Indicators shown next to the clock, such as a muted microphone.</summary>
    public PanelStatus Status
    {
        get => _status;
        set
        {
            if (!Equals(_status, value))
            {
                _status = value;
                RequestRefresh();
            }
        }
    }

    /// <summary>The reading to show, or null for a panel with the clock only.</summary>
    public WeatherSnapshot? Weather
    {
        get => _weather;
        set
        {
            _weather = value;
            RequestRefresh();
        }
    }

    public void Start()
    {
        if (_thread != null)
            return;

        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "TaskbarKit.Panel" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    private void RequestRefresh()
    {
        if (_threadId != 0)
            Native.PostThreadMessageW(_threadId, WM_PANEL_REFRESH, 0, 0);
    }

    private void Run(ManualResetEventSlim ready)
    {
        // Touching the queue first guarantees it exists before anything posts to it.
        Native.PeekMessageW(out _, 0, 0, 0, 0);
        _threadId = Native.GetCurrentThreadId();
        SetTickInterval(TickMs);
        ready.Set();

        while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.hwnd == 0 && (msg.message == Native.WM_TIMER || msg.message == WM_PANEL_REFRESH))
            {
                if (msg.message == WM_PANEL_REFRESH)
                    _stale = true;

                try
                {
                    Tick();
                }
                catch (Exception ex)
                {
                    Log.Error("Taskbar panel", ex);
                }

                SetTickInterval(_visible ? TickMs : HiddenTickMs);
            }
            else
            {
                Native.TranslateMessage(in msg);
                Native.DispatchMessageW(in msg);
            }
        }

        Native.KillTimer(0, _timer);
        DestroyWindow();
        _frame?.Dispose();
        _frame = null;
    }

    // Setting a thread timer again with its own id changes its interval.
    private void SetTickInterval(uint milliseconds)
    {
        if (milliseconds == _timerMs)
            return;

        _timer = Native.SetTimer(0, _timer, milliseconds, 0);
        _timerMs = milliseconds;
    }

    private void Tick()
    {
        // The taskbar found last time is used for as long as it exists, which
        // saves searching the desktop's windows for it on every tick.
        nint taskbar = !_enabled ? 0
            : _taskbar != 0 && Native.IsWindow(_taskbar) ? _taskbar
            : Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        if (taskbar == 0)
        {
            // Turned off, or Explorer is restarting and there is no taskbar yet.
            DestroyWindow();
            return;
        }

        // The taskbar taking the panel down with it shows up as a lost handle.
        if (_window != null && (_window.Handle == 0 || taskbar != _taskbar))
            DestroyWindow();

        if (_window == null && !CreateWindow(taskbar))
            return;

        nint handle = _window!.Handle;

        // Nothing is drawn while the taskbar is covered, so hours under a
        // full-screen game cost a few window lookups per tick and no more.
        if (!TryGetAnchor(taskbar, out var anchor) || !IsTaskbarShowingAt(taskbar, anchor.Probe))
        {
            Hide(handle);
            return;
        }

        bool redrawn = UpdateFrame(anchor);

        // The panel is as wide as what it shows and ends at the anchor, so a
        // longer day name or a third temperature digit grows it leftwards.
        var bounds = new Native.RECT
        {
            Left = anchor.Right - _frame!.Width,
            Top = anchor.Top,
            Right = anchor.Right,
            Bottom = anchor.Top + anchor.Height,
        };

        if (bounds.Left <= anchor.BarLeft)
        {
            Hide(handle);
            return;
        }

        if (redrawn || !_visible || !SameRect(bounds, _bounds))
        {
            Push(handle, _frame, bounds.Left, bounds.Top);
            _bounds = bounds;

            _hotspots = PanelHotspots.Make(bounds, _spans);
        }

        if (!_visible)
        {
            Native.ShowWindow(handle, Native.SW_SHOWNOACTIVATE);
            _visible = true;
            _showing = true;
        }
    }

    private void Hide(nint handle)
    {
        _hotspots = null;
        _showing = false;
        if (_visible)
        {
            Native.ShowWindow(handle, Native.SW_HIDE);
            _visible = false;
        }
    }

    /// <summary>
    /// Makes sure the picture matches the present minute, weather and size.
    /// Returns true when it had to be drawn again.
    /// </summary>
    private bool UpdateFrame(Anchor anchor)
    {
        DateTime now = DateTime.Now;
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        (int Height, float Scale, bool Light) key = (anchor.Height, anchor.DpiScale * _scale, _lightTaskbar);

        // The common tick: same minute, nothing reported as changed.
        if (_frame != null && !_stale && minute == _lastMinute && key == _frameKey)
            return false;

        _stale = false;
        _lastMinute = minute;

        var content = PanelContent.Create(now, _weather, _status, (PanelPart)_hover);
        if (_frame != null && key == _frameKey && content.Equals(_shown))
            return false;

        var frame = PanelRenderer.Render(content, key.Height, key.Scale, key.Light, out _spans);
        _frame?.Dispose();
        _frame = frame;
        _frameKey = key;
        _shown = content;
        return true;
    }

    private bool CreateWindow(nint taskbar)
    {
        var window = new PanelWindow();
        try
        {
            window.CreateHandle(new CreateParams
            {
                Caption = "TaskbarKit panel",
                Parent = taskbar, // With WS_POPUP this makes the taskbar the owner, not the parent.
                Style = Native.WS_POPUP,
                ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW
                    | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST,
            });
        }
        catch (Exception ex)
        {
            Log.Error("Creating the taskbar panel", ex);
            return false;
        }

        _window = window;
        _taskbar = taskbar;
        _visible = false;
        _stale = true;
        return true;
    }

    private void DestroyWindow()
    {
        _hotspots = null;
        _showing = false;
        if (_window != null)
        {
            if (_window.Handle != 0)
                _window.DestroyHandle();
            _window = null;
        }

        _taskbar = 0;
        _visible = false;
    }

    /// <summary>Where the panel goes: full taskbar height, ending a small gap before the tray.</summary>
    private static bool TryGetAnchor(nint taskbar, out Anchor anchor)
    {
        anchor = default;

        if (!Native.GetWindowRect(taskbar, out var bar))
            return false;

        // Only a horizontal taskbar (top or bottom edge) is handled so far.
        if (bar.Right - bar.Left <= bar.Bottom - bar.Top)
            return false;

        // Explorer keeps this classic tray window sized to the real tray, which
        // makes it a cheap way to follow the tray as icons come and go.
        nint tray = Native.FindWindowExW(taskbar, 0, "TrayNotifyWnd", null);
        if (tray == 0 || !Native.GetWindowRect(tray, out var trayRect) || trayRect.Left <= bar.Left)
            return false;

        float dpiScale = Native.GetDpiForWindow(taskbar) / 96f;
        int right = trayRect.Left - (int)MathF.Round(GapDips * dpiScale);

        // A point that is inside the panel whatever its width turns out to be.
        var probe = new Native.POINT { X = right - (int)MathF.Round(12f * dpiScale), Y = (bar.Top + bar.Bottom) / 2 };
        anchor = new Anchor(right, bar.Top, bar.Bottom - bar.Top, bar.Left, dpiScale, probe);
        return probe.X > bar.Left;
    }

    /// <summary>
    /// The panel never takes mouse input, so a hit test at a point inside it
    /// reports whatever is underneath. If that is not the taskbar, something
    /// else is covering the taskbar there, such as a full-screen game, and the
    /// panel has no business being visible.
    /// </summary>
    private static bool IsTaskbarShowingAt(nint taskbar, Native.POINT probe)
    {
        nint window = Native.WindowFromPoint(probe);
        if (window == 0)
            return false;

        nint root = Native.GetAncestor(window, Native.GA_ROOT);
        return (root == 0 ? window : root) == taskbar;
    }

    private static bool SameRect(Native.RECT a, Native.RECT b)
    {
        return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    }

    private void Push(nint handle, Bitmap bitmap, int left, int top)
    {
        if (!Layered.Push(handle, bitmap, left, top) && !_loggedPushFailure)
        {
            _loggedPushFailure = true;
            Log.Write($"UpdateLayeredWindow failed for the taskbar panel (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        }
    }

    public void Dispose()
    {
        if (_thread == null)
            return;

        Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
        _thread.Join(1000);
        _thread = null;
    }
}
