using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace TaskbarKit;

/// <summary>
/// A display-only panel drawn over the taskbar, just left of the tray.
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
    private const uint WM_PANEL_REFRESH = Native.WM_APP + 20;
    private const float GapDips = 8f;

    private sealed class PanelWindow : NativeWindow
    {
    }

    private Thread? _thread;
    private uint _threadId;
    private volatile bool _enabled;
    private volatile bool _lightTaskbar;
    private volatile int _widthDips = 260;

    // The fields below are only touched on the panel thread.
    private PanelWindow? _window;
    private nint _taskbar;
    private Native.RECT _bounds;
    private bool _visible;
    private bool _stale = true;
    private int _lastSecond = -1;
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

    /// <summary>Panel width in device-independent pixels (96 per inch).</summary>
    public int WidthDips
    {
        get => _widthDips;
        set
        {
            _widthDips = value;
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
        nuint timer = Native.SetTimer(0, 0, TickMs, 0);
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
            }
            else
            {
                Native.TranslateMessage(in msg);
                Native.DispatchMessageW(in msg);
            }
        }

        Native.KillTimer(0, timer);
        DestroyWindow();
    }

    private void Tick()
    {
        nint taskbar = _enabled ? Native.FindWindowExW(0, 0, "Shell_TrayWnd", null) : 0;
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
        bool show = TryGetBounds(taskbar, out var bounds, out float scale) && IsTaskbarShowingAt(taskbar, bounds);

        if (!show)
        {
            if (_visible)
            {
                Native.ShowWindow(handle, Native.SW_HIDE);
                _visible = false;
            }

            return;
        }

        int second = DateTime.Now.Second;
        if (_stale || !_visible || second != _lastSecond || !SameRect(bounds, _bounds))
        {
            Render(handle, bounds, scale);
            _bounds = bounds;
            _lastSecond = second;
            _stale = false;
        }

        if (!_visible)
        {
            Native.ShowWindow(handle, Native.SW_SHOWNOACTIVATE);
            _visible = true;
        }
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
    private bool TryGetBounds(nint taskbar, out Native.RECT bounds, out float scale)
    {
        bounds = default;
        scale = 1f;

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

        scale = Native.GetDpiForWindow(taskbar) / 96f;
        int width = (int)MathF.Round(_widthDips * scale);
        int right = trayRect.Left - (int)MathF.Round(GapDips * scale);
        bounds = new Native.RECT { Left = right - width, Top = bar.Top, Right = right, Bottom = bar.Bottom };
        return bounds.Left > bar.Left;
    }

    /// <summary>
    /// The panel never takes mouse input, so a hit test at its centre reports
    /// whatever is underneath it. If that is not the taskbar, something else is
    /// covering the taskbar there, such as a full-screen game, and the panel
    /// has no business being visible.
    /// </summary>
    private static bool IsTaskbarShowingAt(nint taskbar, Native.RECT bounds)
    {
        var probe = new Native.POINT { X = (bounds.Left + bounds.Right) / 2, Y = (bounds.Top + bounds.Bottom) / 2 };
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

    private void Render(nint handle, Native.RECT bounds, float scale)
    {
        int width = bounds.Right - bounds.Left;
        int height = bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0)
            return;

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            DrawPlaceholder(g, width, height, scale, _lightTaskbar);
        }

        Push(handle, bitmap, bounds.Left, bounds.Top);
    }

    // Prototype content: an outline that shows the panel's exact extent and a
    // clock with seconds that proves it is alive and repainting.
    internal static void DrawPlaceholder(Graphics g, int width, int height, float scale, bool lightTaskbar)
    {
        Color ink = lightTaskbar ? Color.Black : Color.White;

        float inset = 5f * scale;
        var box = new RectangleF(0.5f, inset, width - 1f, height - 2f * inset);
        using (var outline = RoundedRect(box, 6f * scale))
        using (var fill = new SolidBrush(Color.FromArgb(26, ink)))
        using (var edge = new Pen(Color.FromArgb(110, ink), 1f))
        {
            g.FillPath(fill, outline);
            g.DrawPath(edge, outline);
        }

        using var font = new Font(Glyphs.TextFontName, 12f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(ink);
        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        g.DrawString($"TaskbarKit panel   {DateTime.Now:h:mm:ss tt}", font, brush, new RectangleF(0, 0, width, height), format);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180f, 90f);
        path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
        path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    /// <summary>Hands the bitmap, with its per-pixel transparency, to the window and positions it.</summary>
    private void Push(nint handle, Bitmap bitmap, int left, int top)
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

            bool ok = Native.UpdateLayeredWindow(handle, screenDc, ref destination, ref size, memoryDc, ref source, 0, ref blend, Native.ULW_ALPHA);
            if (!ok && !_loggedPushFailure)
            {
                _loggedPushFailure = true;
                Log.Write($"UpdateLayeredWindow failed for the taskbar panel (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
            }
        }
        finally
        {
            Native.SelectObject(memoryDc, previous);
            Native.DeleteObject(hBitmap);
            Native.DeleteDC(memoryDc);
            Native.ReleaseDC(0, screenDc);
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
