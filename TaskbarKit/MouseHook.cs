namespace TaskbarKit;

/// <summary>
/// Turns mouse-wheel movement and middle clicks into messages for the UI
/// thread: over the taskbar, or anywhere while the "anywhere" key is held.
///
/// A low-level mouse hook sees every mouse event system-wide, so it is only
/// installed while it can matter: a cheap timer watches the cursor position
/// and the anywhere key, and arms or disarms the hook. The rest of the time
/// nothing is hooked.
/// </summary>
internal sealed unsafe class MouseHook : IDisposable
{
    private const uint PollIntervalMs = 30;
    private const long DisarmDelayMs = 250;
    private const long TaskbarRefreshMs = 2000;
    private const long LayoutRefreshMs = 500;
    private const long MiddleButtonTimeoutMs = 5000;

    private readonly nint _targetWindow;
    private readonly uint _wheelMessage;
    private readonly uint _middleClickMessage;
    private readonly uint _mixerClickMessage;
    private readonly TaskbarLayout _layout;

    private Thread? _thread;
    private uint _threadId;
    private nint _hook;
    private Native.LowLevelMouseProc? _proc;
    private volatile bool _wheelEnabled = true;
    private volatile bool _middleClickEnabled = true;
    private volatile uint[] _mixerModifiers = [];
    private volatile int _anywhereKey;

    // The fields below are only touched on the hook thread.
    private nint[] _taskbars = [];
    private long _taskbarsRefreshedAt = -TaskbarRefreshMs;
    private long _layoutRequestedAt = -LayoutRefreshMs;
    private long _lastWantedAt;
    private bool _middleDownSwallowed;
    private long _middleDownAt;

    public MouseHook(nint targetWindow, uint wheelMessage, uint middleClickMessage, uint mixerClickMessage, TaskbarLayout layout)
    {
        _targetWindow = targetWindow;
        _wheelMessage = wheelMessage;
        _middleClickMessage = middleClickMessage;
        _mixerClickMessage = mixerClickMessage;
        _layout = layout;
    }

    /// <summary>Wheel over the taskbar is reported.</summary>
    public bool WheelEnabled
    {
        get => _wheelEnabled;
        set => _wheelEnabled = value;
    }

    /// <summary>A plain middle click on empty taskbar space is reported.</summary>
    public bool MiddleClickEnabled
    {
        get => _middleClickEnabled;
        set => _middleClickEnabled = value;
    }

    /// <summary>
    /// Modifier combinations (MOD_ flags) that turn a middle click anywhere on
    /// the taskbar into the mixer click. Empty turns that off.
    /// </summary>
    public uint[] MixerModifiers
    {
        get => _mixerModifiers;
        set => _mixerModifiers = value;
    }

    /// <summary>
    /// Virtual key that, while held, makes the wheel and the middle button
    /// work anywhere on screen. 0 turns that off.
    /// </summary>
    public int AnywhereKey
    {
        get => _anywhereKey;
        set => _anywhereKey = value;
    }

    public void Start()
    {
        if (_thread != null)
            return;

        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Name = "TaskbarKit.MouseHook",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
        ready.Wait();
    }

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = Native.GetCurrentThreadId();
        _proc = HookProc;

        // Touching the queue first guarantees it exists before Dispose() can post to it.
        Native.PeekMessageW(out _, 0, 0, 0, 0);
        nuint timer = Native.SetTimer(0, 0, PollIntervalMs, 0);
        ready.Set();

        while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.message == Native.WM_TIMER && msg.hwnd == 0)
            {
                Poll();
            }
            else
            {
                Native.TranslateMessage(in msg);
                Native.DispatchMessageW(in msg);
            }
        }

        Native.KillTimer(0, timer);
        Disarm();
    }

    private void Poll()
    {
        long now = Environment.TickCount64;
        bool middleClick = _middleClickEnabled;
        bool taskbarWanted = _wheelEnabled || middleClick || _mixerModifiers.Length > 0;
        bool overTaskbar = taskbarWanted && Native.GetCursorPos(out var pt) && IsInsideTaskbarRect(pt, now);

        // A swallowed middle press must be matched by its release, so stay
        // armed until it arrives, but not forever if it never does.
        if (_middleDownSwallowed && now - _middleDownAt > MiddleButtonTimeoutMs)
            _middleDownSwallowed = false;

        if (overTaskbar || IsAnywhereKeyHeld())
        {
            _lastWantedAt = now;
            if (_hook == 0)
                _hook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _proc!, Native.GetModuleHandleW(null), 0);

            // Keep the map of taskbar buttons fresh while the cursor is there,
            // so a click can be judged without waiting on Explorer.
            if (overTaskbar && middleClick && now - _layoutRequestedAt >= LayoutRefreshMs)
            {
                _layoutRequestedAt = now;
                _layout.RequestScan(_taskbars);
            }
        }
        else if (_hook != 0 && !_middleDownSwallowed && now - _lastWantedAt > DisarmDelayMs)
        {
            Disarm();
        }
    }

    private void Disarm()
    {
        if (_hook != 0)
        {
            Native.UnhookWindowsHookEx(_hook);
            _hook = 0;
        }
    }

    private bool IsAnywhereKeyHeld()
    {
        int key = _anywhereKey;
        return key != 0 && Native.GetAsyncKeyState(key) < 0;
    }

    private bool IsInsideTaskbarRect(Native.POINT pt, long now)
    {
        if (now - _taskbarsRefreshedAt >= TaskbarRefreshMs || (_taskbars.Length > 0 && !Native.IsWindow(_taskbars[0])))
        {
            _taskbarsRefreshedAt = now;
            _taskbars = TaskbarLayout.FindTaskbars();
        }

        foreach (nint taskbar in _taskbars)
        {
            if (Native.GetWindowRect(taskbar, out var r)
                && pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < r.Bottom)
            {
                return true;
            }
        }

        return false;
    }

    private nint HookProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode == 0)
        {
            var data = (Native.MSLLHOOKSTRUCT*)lParam;
            switch ((int)wParam)
            {
                case Native.WM_MOUSEWHEEL:
                    if (IsAnywhereKeyHeld() || (_wheelEnabled && IsTaskbarAt(data->pt)))
                    {
                        int delta = (short)(data->mouseData >> 16);
                        Native.PostMessageW(_targetWindow, _wheelMessage, 0, delta);
                        return 1;
                    }
                    break;

                case Native.WM_MBUTTONDOWN:
                {
                    uint message = MiddleClickMessageFor(data->pt);
                    if (message != 0)
                    {
                        _middleDownSwallowed = true;
                        _middleDownAt = Environment.TickCount64;
                        Native.PostMessageW(_targetWindow, message, 0, 0);
                        return 1;
                    }
                    break;
                }

                case Native.WM_MBUTTONUP:
                    // Swallow the release only if its press was swallowed, so no
                    // window ever sees half a click.
                    if (_middleDownSwallowed)
                    {
                        _middleDownSwallowed = false;
                        return 1;
                    }
                    break;
            }
        }

        return Native.CallNextHookEx(0, nCode, wParam, lParam);
    }

    /// <summary>Which message a middle press at this point should become, or 0 to leave it alone.</summary>
    private uint MiddleClickMessageFor(Native.POINT pt)
    {
        uint[] mixerModifiers = _mixerModifiers;
        bool middleClick = _middleClickEnabled;
        bool onTaskbar = (middleClick || mixerModifiers.Length > 0) && IsTaskbarAt(pt);
        uint held = Keyboard.HeldModifiers();

        // On the taskbar, a modifier click means "open the mixer". That is the
        // more specific rule, so it wins over the anywhere key below.
        if (onTaskbar && held != 0)
        {
            foreach (uint combination in mixerModifiers)
            {
                if ((held & combination) == combination)
                    return _mixerClickMessage;
            }
        }

        if (IsAnywhereKeyHeld())
            return _middleClickMessage;

        // A plain click only counts on empty space; on a button it keeps its
        // normal meaning, such as opening a new window of that app.
        return onTaskbar && held == 0 && middleClick && _layout.IsEmptyAt(pt) ? _middleClickMessage : 0;
    }

    // The rectangle test is not enough on its own: a flyout or a full-screen
    // window can be sitting on top of the taskbar at that point.
    private static bool IsTaskbarAt(Native.POINT pt)
    {
        nint window = Native.WindowFromPoint(pt);
        if (window == 0)
            return false;

        nint root = Native.GetAncestor(window, Native.GA_ROOT);
        char* buffer = stackalloc char[40];
        int length = Native.GetClassNameW(root == 0 ? window : root, buffer, 40);
        var className = new ReadOnlySpan<char>(buffer, length);
        return className.SequenceEqual("Shell_TrayWnd") || className.SequenceEqual("Shell_SecondaryTrayWnd");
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
