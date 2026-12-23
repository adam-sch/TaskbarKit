namespace TaskbarKit;

/// <summary>
/// Turns mouse-wheel movement and middle clicks into messages for the UI
/// thread: over the taskbar, or anywhere while the "anywhere" key is held.
/// Also notices Alt held on its own over empty taskbar space, which shows the
/// cheat sheet.
///
/// Low-level hooks see every mouse or keyboard event system-wide, so they are
/// only installed while they can matter: a cheap timer watches the cursor
/// position and the anywhere key, and arms or disarms them. The rest of the
/// time nothing is hooked. The keyboard hook only watches; it never blocks a
/// key.
/// </summary>
/// <summary>A middle click on a running app's button: the button as the hook saw it, and the point clicked.</summary>
internal sealed record CloseRequest(TaskButton Button, Native.POINT At);

/// <summary>A wheel turn on the taskbar: where it was, and the app button the hook's map had there, if any.</summary>
internal sealed record WheelTarget(TaskButton? Button, Native.POINT At);

internal sealed unsafe class MouseHook : IDisposable
{
    private const uint PollIntervalMs = 30;

    // While a full-screen app is in front there is nothing to be quick about:
    // the anywhere key is off, and the taskbar on that screen is covered. The
    // watcher then only has to notice the app leaving, or the cursor reaching
    // a taskbar on another screen.
    private const uint QuietPollIntervalMs = 250;
    private const long FullScreenCheckMs = 200;
    private const long DisarmDelayMs = 250;
    private const long TaskbarRefreshMs = 2000;

    // Reading the taskbar's buttons takes Explorer and this app about 5 ms
    // between them. While the cursor is moving on the taskbar, or a button or
    // the wheel has just been used there, the map is kept half a second
    // fresh. Once the cursor rests it is read every few seconds instead, which
    // still keeps it inside the age TaskbarLayout will answer from.
    private const long LayoutRefreshMs = 500;
    private const long LayoutRestRefreshMs = 4000;
    private const long LayoutActiveMs = 1500;
    private const long MiddleButtonTimeoutMs = 5000;
    private const long CheatSheetDelayMs = 300;

    // Resting on a panel part opens its card after the first delay. With a
    // card already open, moving to another part swaps cards after the second,
    // and the card stays up for the third after the cursor leaves it, which
    // is long enough to cross the gap between the taskbar and the card.
    private const long CardOpenDelayMs = 400;
    private const long CardSwitchDelayMs = 120;
    private const long CardCloseDelayMs = 300;

    // How far past the card's edge still counts as on it, in pixels.
    private const int CardReachPx = 12;

    // One skip per scroll gesture: notches closer together than this belong to the same one.
    private const long SkipGestureMs = 600;
    private const int VK_MENU = 0x12;
    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;
    private const int VK_MBUTTON = 0x04;

    public const int MediaNext = 1;
    public const int MediaPrevious = 2;
    public const int MediaPlayPause = 3;

    // A virtual key with no meaning. See ShowCheatSheet.
    private const ushort MenuMaskKey = 0xE8;

    private readonly nint _targetWindow;
    private readonly uint _wheelMessage;
    private readonly uint _middleClickMessage;
    private readonly uint _mixerClickMessage;
    private readonly uint _cheatSheetMessage;
    private readonly TaskbarLayout _layout;

    private Thread? _thread;
    private uint _threadId;
    private nint _hook;
    private nint _keyboardHook;
    private Native.LowLevelHookProc? _proc;
    private Native.LowLevelHookProc? _keyboardProc;
    private volatile bool _wheelEnabled = true;
    private volatile bool _middleClickEnabled = true;
    private volatile bool _cheatSheetEnabled = true;
    private volatile uint[] _mixerModifiers = [];
    private volatile int _anywhereKey;
    private volatile bool _appVolumeEnabled = true;
    private volatile bool _closeEnabled = true;
    private volatile WheelTarget? _wheelTarget;
    private volatile CloseRequest? _closeRequest;

    // The fields below are only touched on the hook thread.
    private nuint _timer;
    private uint _timerMs;
    private uint _pollMs = PollIntervalMs;
    private readonly ManualResetEvent _stop = new(false);

    // The window in front at the last look.
    private nint _front;
    private bool _fullScreenInFront;
    private long _fullScreenCheckedAt = -FullScreenCheckMs;
    private nint[] _taskbars = [];
    private long _taskbarsRefreshedAt = -TaskbarRefreshMs;
    private long _layoutRequestedAt = -LayoutRestRefreshMs;

    // The Windows taskbar the cursor was last found on, and the one the map
    // of buttons was last asked for. Only that one is read: with a taskbar
    // on every monitor, reading them all costs twice as much.
    private nint _taskbarUnder;
    private nint[] _layoutTaskbar = [0];
    private Native.POINT _lastCursor;
    private long _activeAt;
    private bool _wasOverTaskbar;
    private long _lastWantedAt;
    private long _keyboardWantedAt;
    private bool _middleDownSwallowed;
    private bool _leftDownSwallowed;
    private long _leftDownAt;
    private long _middleDownAt;
    private long _altDownAt;
    private bool _cheatSheetShown;
    private long _lastMediaWheelAt;
    private PanelSpot _hoverPart;
    private long _hoverSince;
    private PanelSpot _cardPart;
    private long _cardLeftAt;
    private PanelSpot _litPart;
    private volatile bool _cardsEnabled = true;

    /// <param name="cheatSheetMessage">Posted with wParam 1 to show the cheat sheet and 0 to hide it.</param>
    public MouseHook(nint targetWindow, uint wheelMessage, uint middleClickMessage, uint mixerClickMessage, uint cheatSheetMessage, TaskbarLayout layout)
    {
        _targetWindow = targetWindow;
        _wheelMessage = wheelMessage;
        _middleClickMessage = middleClickMessage;
        _mixerClickMessage = mixerClickMessage;
        _cheatSheetMessage = cheatSheetMessage;
        _layout = layout;
    }

    /// <summary>Where the parts of the panel on the Windows taskbar are. Set before Start.</summary>
    public Func<PanelHotspots?>? Hotspots { get; init; }

    /// <summary>
    /// TaskbarKit's own bars on other monitors. The wheel, the middle button,
    /// cards and the cheat sheet work on them as on the taskbar; the whole of
    /// a bar counts as empty space. Set before Start.
    /// </summary>
    public Func<BarSpot[]>? Bars { get; init; }

    /// <summary>
    /// Where the parts of the panels on other monitors' Windows taskbars
    /// are. Those taskbars are taskbars like the main one, buttons and all;
    /// this only adds the panels' parts. Set before Start.
    /// </summary>
    public Func<PanelHotspots[]>? SidePanels { get; init; }

    /// <summary>Posted with MediaNext, MediaPrevious or MediaPlayPause in wParam. Set before Start.</summary>
    public uint MediaMessage { get; init; }

    /// <summary>
    /// Posted with the <see cref="PanelPart"/> whose card to show in wParam, or
    /// 0 to take the card down, and the panel it is on in lParam
    /// (<see cref="PanelHotspots.Surface"/>). Set before Start.
    /// </summary>
    public uint CardMessage { get; init; }

    /// <summary>
    /// Posted when a part of a panel that is a button is clicked: wParam is
    /// the part, lParam the panel's number.
    /// </summary>
    public uint PanelClickMessage { get; init; }

    /// <summary>Posted when a full-screen app comes to the front or leaves it. Set before Start.</summary>
    public uint FullScreenMessage { get; init; }

    /// <summary>
    /// Called when what covers a taskbar may just have changed: another window
    /// came to the front, one went full screen, or the cursor reached or left
    /// a taskbar. On this class's thread, which must not be held up.
    /// </summary>
    public Action? ScreenChanged { get; init; }

    /// <summary>Posted for a wheel turn over the open card, with the turn in lParam. Set before Start.</summary>
    public uint CardWheelMessage { get; init; }

    /// <summary>Where the open card is on screen, or an empty rectangle. Called on the hook thread. Set before Start.</summary>
    public Func<Rectangle>? CardBounds { get; init; }

    /// <summary>True while a slider on the open card is being dragged. Called on the hook thread. Set before Start.</summary>
    public Func<bool>? CardDragging { get; init; }

    /// <summary>Called on the hook thread when the panel part under the cursor changes. Set before Start.</summary>
    public Action<PanelSpot>? HoverChanged { get; init; }

    /// <summary>Resting on a panel part opens its card.</summary>
    public bool CardsEnabled
    {
        get => _cardsEnabled;
        set => _cardsEnabled = value;
    }

    /// <summary>Posted for a plain middle click on a running app's button. See <see cref="CloseRequest"/>. Set before Start.</summary>
    public uint CloseMessage { get; init; }

    /// <summary>
    /// Where the last wheel turn on the taskbar was, and the app button the
    /// hook's map had there. Null when app volume is off or the turn came
    /// through the anywhere key.
    /// </summary>
    public WheelTarget? WheelTarget => _wheelTarget;

    /// <summary>The button the last close message was for, and where the click was.</summary>
    public CloseRequest? CloseRequest => _closeRequest;

    /// <summary>The wheel over an app's button reports that button, for per-app volume.</summary>
    public bool AppVolumeEnabled
    {
        get => _appVolumeEnabled;
        set => _appVolumeEnabled = value;
    }

    /// <summary>A plain middle click on a running app's button closes its windows.</summary>
    public bool CloseEnabled
    {
        get => _closeEnabled;
        set => _closeEnabled = value;
    }

    /// <summary>Holding Alt alone over empty taskbar space shows the cheat sheet.</summary>
    public bool CheatSheetEnabled
    {
        get => _cheatSheetEnabled;
        set => _cheatSheetEnabled = value;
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
        _keyboardProc = KeyboardProc;

        // Touching the queue first guarantees it exists before Dispose() can post to it.
        Native.PeekMessageW(out _, 0, 0, 0, 0);
        ready.Set();

        // Windows calls a hook through this thread's messages, so while one is
        // in the thread has to wait for messages. The rest of the time, which
        // is nearly always, it sleeps on the event that ends it: waking from
        // that costs a quarter of waking for a timer's message (2026-12-23).
        nint stop = _stop.SafeWaitHandle.DangerousGetHandle();
        while (true)
        {
            if (_hook == 0 && _keyboardHook == 0)
            {
                StopTimer();
                if (Native.WaitForSingleObject(stop, _pollMs) != Native.WAIT_TIMEOUT)
                    break;
                Poll();
                continue;
            }

            StartTimer();
            if (Native.GetMessageW(out var msg, 0, 0, 0) <= 0)
                break;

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

        StopTimer();
        Disarm();
        DisarmKeyboard();
    }

    // Setting a thread timer again with its own id changes its interval.
    private void StartTimer()
    {
        if (_pollMs == _timerMs)
            return;

        _timer = Native.SetTimer(0, _timer, _pollMs, 0);
        _timerMs = _pollMs;
    }

    private void StopTimer()
    {
        if (_timerMs == 0)
            return;

        Native.KillTimer(0, _timer);
        _timer = 0;
        _timerMs = 0;
    }

    private void Poll()
    {
        long now = Environment.TickCount64;
        bool middleClick = _middleClickEnabled;
        bool cheatSheet = _cheatSheetEnabled;
        bool taskbarWanted = _wheelEnabled || middleClick || cheatSheet || _closeEnabled || _mixerModifiers.Length > 0;
        // A click on a panel is only taken where the taskbar under it is known to be empty.
        bool needsLayout = middleClick || cheatSheet || _closeEnabled || (_wheelEnabled && _appVolumeEnabled)
            || _cardsEnabled || PanelClickMessage != 0;

        // The rectangle test is the cheap one and fails nearly always. The
        // window test after it keeps the hooks out while a full-screen app
        // covers the taskbar, where the cursor can sit in that strip for hours.
        bool cursorKnown = Native.GetCursorPos(out var pt);
        bool overTaskbar = taskbarWanted && cursorKnown && IsInsideTaskbarRect(pt, now) && IsTaskbarAt(pt);

        // Movement, and arriving on the taskbar, count as the cursor being in use.
        if (cursorKnown && (pt.X != _lastCursor.X || pt.Y != _lastCursor.Y || overTaskbar != _wasOverTaskbar))
        {
            _lastCursor = pt;
            _activeAt = now;
        }

        // What covers or uncovers a taskbar is nearly always another window
        // coming to the front, or the cursor bringing up one that hides.
        nint front = Native.GetForegroundWindow();
        bool changed = front != _front || overTaskbar != _wasOverTaskbar;
        _front = front;
        _wasOverTaskbar = overTaskbar;

        // A swallowed middle press must be matched by its release, so stay
        // armed until it arrives, but not forever if it never does.
        if (_middleDownSwallowed && now - _middleDownAt > MiddleButtonTimeoutMs)
            _middleDownSwallowed = false;
        if (_leftDownSwallowed && now - _leftDownAt > MiddleButtonTimeoutMs)
            _leftDownSwallowed = false;

        if (now - _fullScreenCheckedAt >= FullScreenCheckMs)
        {
            _fullScreenCheckedAt = now;
            bool fullScreen = IsFullScreenAppInFront();
            if (fullScreen != _fullScreenInFront)
            {
                _fullScreenInFront = fullScreen;
                changed = true;

                // The bars look at once for a window covering them, rather
                // than at their next tick, which can be a second away.
                if (FullScreenMessage != 0)
                    Native.PostMessageW(_targetWindow, FullScreenMessage, 0, 0);
            }
        }

        if (changed)
            ScreenChanged?.Invoke();

        // The wheel over an open card is the card's, so the hook stays in there too.
        bool overCard = PollCards(now, cursorKnown, pt, overTaskbar);

        if (overTaskbar || overCard || IsAnywhereKeyActive())
        {
            _lastWantedAt = now;
            if (_hook == 0)
                _hook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _proc!, Native.GetModuleHandleW(null), 0);

            // Keep the map of taskbar buttons fresh while the cursor is there,
            // so a click or an Alt press can be judged without waiting on Explorer.
            // A bar of our own has no buttons to read.
            // Arriving on another taskbar asks at once: the map in hand is
            // of the one the cursor left.
            long every = now - _activeAt <= LayoutActiveMs ? LayoutRefreshMs : LayoutRestRefreshMs;
            if (overTaskbar && needsLayout && _taskbarUnder != 0 && !IsOnBar(pt)
                && (_taskbarUnder != _layoutTaskbar[0] || now - _layoutRequestedAt >= every))
            {
                _layoutRequestedAt = now;
                if (_taskbarUnder != _layoutTaskbar[0])
                    _layoutTaskbar = [_taskbarUnder];
                _layout.RequestScan(_layoutTaskbar);
            }
        }
        else if (_hook != 0 && !_middleDownSwallowed && !_leftDownSwallowed && now - _lastWantedAt > DisarmDelayMs)
        {
            Disarm();
        }

        PollCheatSheet(now, overTaskbar, cheatSheet);

        bool quiet = _fullScreenInFront && !overTaskbar && _hook == 0 && _keyboardHook == 0 && _cardPart.IsNone;
        _pollMs = quiet ? QuietPollIntervalMs : PollIntervalMs;
    }

    // ---- Cards ------------------------------------------------------------

    /// <summary>
    /// Follows the cursor over the panel's parts: lights the one under it,
    /// opens its card after a rest, and takes the card down once the cursor
    /// has left both. Returns true while the cursor is on the open card.
    /// </summary>
    private bool PollCards(long now, bool cursorKnown, Native.POINT pt, bool overTaskbar)
    {
        if (CardMessage == 0)
            return false;

        bool anyPanel = false;
        var spots = _cardsEnabled ? PanelAt(pt, cursorKnown, out anyPanel) : null;
        if (!_cardsEnabled || (!anyPanel && _cardPart.IsNone))
        {
            if (!_cardPart.IsNone)
                CloseCard();
            _hoverPart = PanelSpot.None;
            Light(PanelSpot.None);
            return false;
        }

        // The panel can go while its card is open: a taskbar that hides itself
        // slides away once the cursor has moved down onto the card, and one
        // brought up over a full-screen game goes back under it. The card then
        // stays for as long as the cursor is on it, and closes the usual way.
        // Over a full-screen app being on it is judged more strictly, so that
        // a card is never left hanging there (StaysOpen).
        bool covered = _fullScreenInFront && !_cardPart.IsNone && !IsPanelUp(_cardPart.Surface);
        var over = PanelSpot.None;
        bool onCard = false;
        bool nearCard = false;
        if (cursorKnown)
        {
            if (spots != null && (overTaskbar || IsTaskbarAt(pt)) && spots.At(pt.X, pt.Y) is var part && part != PanelPart.None)
                over = new PanelSpot(spots.Surface, part);

            if (over.IsNone && !_cardPart.IsNone && CardBounds?.Invoke() is { IsEmpty: false } card)
            {
                onCard = card.Contains(pt.X, pt.Y);
                card.Inflate(CardReachPx, CardReachPx);
                nearCard = card.Contains(pt.X, pt.Y);
            }
        }

        if (over != _hoverPart)
        {
            _hoverPart = over;
            _hoverSince = now;
        }

        // A button on a part's tile has no card of its own, and counts as
        // part of the tile it is on while that tile's card is open.
        bool hasCard = !over.IsNone && over.Part != PanelPart.Swap;
        bool onOwnButton = over.Part == PanelPart.Swap && _cardPart == new PanelSpot(over.Surface, PanelPart.Volume);

        if (_cardPart.IsNone)
        {
            // Not while a button is down: that is something being dragged past.
            if (hasCard && now - _hoverSince >= CardOpenDelayMs && !IsMouseButtonDown())
                OpenCard(over);
        }
        else if (over == _cardPart || onOwnButton
            || StaysOpen(nearCard, CardDragging?.Invoke() == true, covered, covered && IsMouseButtonDown(), covered && IsOwnWindowAt(pt)))
        {
            // A slider being dragged keeps its card, wherever the drag wanders.
            _cardLeftAt = 0;
        }
        else if (hasCard)
        {
            if (now - _hoverSince >= CardSwitchDelayMs)
                OpenCard(over);
        }
        else if (_cardLeftAt == 0)
        {
            _cardLeftAt = Math.Max(1, now);
        }
        else if (now - _cardLeftAt >= CardCloseDelayMs)
        {
            CloseCard();
        }

        // The part stays lit while the cursor is on its card.
        Light(!over.IsNone ? over : _cardPart);
        return onCard;
    }

    /// <summary>
    /// Whether an open card stays with the cursor off its part of the panel.
    /// Usually the cursor being on the card or just beside it is enough, or
    /// the card being held: by a slider being dragged, or by a menu or window
    /// it opened. With the panel gone under a full-screen app
    /// (<paramref name="covered"/>), the cursor also has to be showing, on a
    /// window of this app: a game that hides the cursor or covers the card
    /// has taken the screen back. A drag keeps its card while the button is down.
    /// </summary>
    internal static bool StaysOpen(bool nearCard, bool held, bool covered, bool buttonDown, bool onOwnWindow) =>
        covered ? (nearCard && onOwnWindow) || (held && (buttonDown || onOwnWindow)) : nearCard || held;

    /// <summary>True when the cursor is showing and what is under it is a window of this app.</summary>
    private static bool IsOwnWindowAt(Native.POINT pt)
    {
        var cursor = new Native.CURSORINFO { cbSize = sizeof(Native.CURSORINFO) };
        if (Native.GetCursorInfo(ref cursor) && (cursor.flags & Native.CURSOR_SHOWING) == 0)
            return false;

        nint window = Native.WindowFromPoint(pt);
        return window != 0 && Native.GetWindowThreadProcessId(window, out uint process) != 0 && process == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// The panel the point is on: one on a Windows taskbar, or a bar's.
    /// <paramref name="any"/> says whether any panel is on screen at all.
    /// </summary>
    private PanelHotspots? PanelAt(Native.POINT pt, bool cursorKnown, out bool any)
    {
        any = false;
        PanelHotspots? found = null;
        if (Hotspots?.Invoke() is { } main)
        {
            any = true;
            if (cursorKnown && main.Panel.Contains(pt.X, pt.Y))
                found = main;
        }

        if (SidePanels?.Invoke() is { } sides)
        {
            foreach (var spots in sides)
            {
                any = true;
                if (cursorKnown && spots.Panel.Contains(pt.X, pt.Y))
                    found = spots;
            }
        }

        if (Bars?.Invoke() is { } bars)
        {
            foreach (var bar in bars)
            {
                if (bar.Hotspots is not { } spots)
                    continue;

                any = true;
                if (cursorKnown && spots.Panel.Contains(pt.X, pt.Y))
                    found = spots;
            }
        }

        return found;
    }

    /// <summary>True while that panel is on screen: 0 is the main taskbar's, any other number another monitor's.</summary>
    private bool IsPanelUp(int surface)
    {
        if (surface == 0)
            return Hotspots?.Invoke() != null;

        if (SidePanels?.Invoke() is { } sides)
        {
            foreach (var spots in sides)
            {
                if (spots.Surface == surface)
                    return true;
            }
        }

        if (Bars?.Invoke() is { } bars)
        {
            foreach (var bar in bars)
            {
                if (bar.Hotspots?.Surface == surface)
                    return true;
            }
        }

        return false;
    }

    /// <summary>True when the point is on one of TaskbarKit's own bars.</summary>
    private bool IsOnBar(Native.POINT pt)
    {
        if (Bars?.Invoke() is { } bars)
        {
            foreach (var bar in bars)
            {
                if (bar.Bounds.Contains(pt.X, pt.Y))
                    return true;
            }
        }

        return false;
    }

    // A bar has no buttons, so all of it is empty space and none of it an app's.
    private bool IsEmptyAt(Native.POINT pt) => IsOnBar(pt) || _layout.IsEmptyAt(pt);

    private TaskButton? ButtonAt(Native.POINT pt) => IsOnBar(pt) ? null : _layout.ButtonAt(pt);

    private void OpenCard(PanelSpot part)
    {
        _cardPart = part;
        _cardLeftAt = 0;
        Native.PostMessageW(_targetWindow, CardMessage, (nuint)(int)part.Part, part.Surface);
    }

    private void CloseCard()
    {
        _cardPart = PanelSpot.None;
        _cardLeftAt = 0;
        Native.PostMessageW(_targetWindow, CardMessage, 0, 0);
    }

    private void Light(PanelSpot part)
    {
        if (part == _litPart)
            return;

        _litPart = part;
        try
        {
            HoverChanged?.Invoke(part);
        }
        catch (Exception ex)
        {
            Log.Error("Lighting a panel part", ex);
        }
    }

    private static bool IsMouseButtonDown() =>
        Native.GetAsyncKeyState(VK_LBUTTON) < 0 || Native.GetAsyncKeyState(VK_RBUTTON) < 0 || Native.GetAsyncKeyState(VK_MBUTTON) < 0;

    private bool IsOverCard(Native.POINT pt) =>
        !_cardPart.IsNone && CardWheelMessage != 0 && CardBounds?.Invoke() is { IsEmpty: false } card && card.Contains(pt.X, pt.Y);

    private bool IsOverMedia(Native.POINT pt)
    {
        if (MediaMessage == 0)
            return false;

        var media = PanelAt(pt, cursorKnown: true, out _)?.Media ?? Rectangle.Empty;
        return !media.IsEmpty && media.Contains(pt.X, pt.Y) && IsTaskbarAt(pt);
    }

    // ---- Cheat sheet ------------------------------------------------------

    private void PollCheatSheet(long now, bool overTaskbar, bool enabled)
    {
        bool altDown = Native.GetAsyncKeyState(VK_MENU) < 0;
        if (!altDown || !enabled)
        {
            _altDownAt = 0;
            if (_cheatSheetShown)
                HideCheatSheet();
        }

        if (_altDownAt != 0 && !_cheatSheetShown && now - _altDownAt >= CheatSheetDelayMs)
        {
            _altDownAt = 0;

            // The cursor may have wandered off during the delay.
            if (Native.GetCursorPos(out var pt) && IsTaskbarAt(pt))
                ShowCheatSheet();
        }

        // Stay armed while a press is being timed or the sheet is up, even if
        // the cursor leaves the taskbar, so the keys that end it are seen.
        if ((enabled && overTaskbar) || _altDownAt != 0 || _cheatSheetShown)
        {
            _keyboardWantedAt = now;
            if (_keyboardHook == 0)
                _keyboardHook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _keyboardProc!, Native.GetModuleHandleW(null), 0);
        }
        else if (_keyboardHook != 0 && now - _keyboardWantedAt > DisarmDelayMs)
        {
            DisarmKeyboard();
        }
    }

    private void ShowCheatSheet()
    {
        // Pressing and releasing Alt on its own opens the menu bar or key tips
        // in many apps. Pressing a key with no meaning while Alt is down turns
        // it into a combination, so the release does nothing. Our own hook
        // ignores it because it is injected.
        Keyboard.SendChord(MenuMaskKey);

        _cheatSheetShown = true;
        Native.PostMessageW(_targetWindow, _cheatSheetMessage, 1, 0);
    }

    private void HideCheatSheet()
    {
        _cheatSheetShown = false;
        Native.PostMessageW(_targetWindow, _cheatSheetMessage, 0, 0);
    }

    private nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode == 0 && (int)wParam is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN)
        {
            var data = (Native.KBDLLHOOKSTRUCT*)lParam;
            if ((data->flags & Native.LLKHF_INJECTED) == 0)
                OnKeyDown(data->vkCode);
        }

        return Native.CallNextHookEx(0, nCode, wParam, lParam);
    }

    private void OnKeyDown(uint vk)
    {
        if (vk is VK_MENU or Native.VK_LMENU or Native.VK_RMENU)
        {
            // A low-level hook runs before the key state is updated, so Alt
            // already showing as down means this is auto-repeat, not a new press.
            if (Native.GetAsyncKeyState(VK_MENU) < 0)
                return;

            _activeAt = Environment.TickCount64;

            _altDownAt = 0;
            if (_cheatSheetEnabled
                && Keyboard.HeldModifiers() == 0
                && Native.GetCursorPos(out var pt)
                && IsTaskbarAt(pt)
                && IsEmptyAt(pt))
            {
                _altDownAt = Math.Max(1, Environment.TickCount64);
            }

            return;
        }

        // Any other key makes it a shortcut such as Alt+Tab, not a request
        // for the cheat sheet.
        _altDownAt = 0;
        if (_cheatSheetShown)
            HideCheatSheet();
    }

    private void DisarmKeyboard()
    {
        if (_keyboardHook != 0)
        {
            Native.UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = 0;
        }
    }

    // ---- Mouse ------------------------------------------------------------

    private void Disarm()
    {
        if (_hook != 0)
        {
            Native.UnhookWindowsHookEx(_hook);
            _hook = 0;
        }

        // With the hook out, a release that was waited for goes by unseen.
        _leftDownSwallowed = false;
    }

    // The anywhere key counts while it is held, except with a full-screen app
    // in front. A game uses the same key for its own controls, and acting on
    // it there would put the mouse hook in for as long as it is held, with
    // every mouse event then passing through this app.
    private bool IsAnywhereKeyActive()
    {
        // One key, or two that must both be down (Hotkey.HoldKeysFromName).
        int keys = _anywhereKey;
        if (keys == 0 || Native.GetAsyncKeyState(keys & 0xff) >= 0)
            return false;

        int second = (keys >> 8) & 0xff;
        return (second == 0 || Native.GetAsyncKeyState(second) < 0) && !IsFullScreenAppInFront();
    }

    /// <summary>
    /// True while the window in front fills its whole screen and has no frame:
    /// a game, a video played full screen, a browser after F11.
    /// </summary>
    internal static bool IsFullScreenAppInFront()
    {
        nint window = Native.GetForegroundWindow();
        if (window == 0 || !Native.GetWindowRect(window, out var bounds))
            return false;

        var info = new Native.MONITORINFO { cbSize = sizeof(Native.MONITORINFO) };
        if (!Native.GetMonitorInfoW(Native.MonitorFromWindow(window, Native.MONITOR_DEFAULTTONEAREST), ref info))
            return false;

        var screen = info.rcMonitor;
        if (bounds.Left > screen.Left || bounds.Top > screen.Top || bounds.Right < screen.Right || bounds.Bottom < screen.Bottom)
            return false;

        // An ordinary window reaches every edge too when it is maximised on a
        // screen with no taskbar, but it keeps its frame. A full-screen window
        // has none, whether or not it also counts as maximised, as some
        // games' windows do.
        long style = Native.GetWindowLongPtrW(window, Native.GWL_STYLE);
        if ((style & Native.WS_CAPTION) == Native.WS_CAPTION || (style & Native.WS_THICKFRAME) != 0)
            return false;

        return !IsDesktop(window);
    }

    /// <summary>The desktop is one frameless window as large as every screen together.</summary>
    internal static bool IsDesktop(nint window)
    {
        char* buffer = stackalloc char[40];
        int length = Native.GetClassNameW(window, buffer, 40);
        var className = new ReadOnlySpan<char>(buffer, length);
        return className.SequenceEqual("Progman") || className.SequenceEqual("WorkerW");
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
                _taskbarUnder = taskbar;
                return true;
            }
        }

        return IsOnBar(pt);
    }

    private nint HookProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode == 0)
        {
            var data = (Native.MSLLHOOKSTRUCT*)lParam;

            // The wheel and the buttons don't move the cursor, so they are
            // what tells a resting cursor from one that is being used.
            if ((int)wParam != Native.WM_MOUSEMOVE)
                _activeAt = Environment.TickCount64;

            switch ((int)wParam)
            {
                case Native.WM_MOUSEWHEEL:
                {
                    // Over an open card the wheel belongs to whatever is under
                    // it there: a volume bar, the calendar's month.
                    if (IsOverCard(data->pt))
                    {
                        int turn = (short)(data->mouseData >> 16);
                        Native.PostMessageW(_targetWindow, CardWheelMessage, 0, turn);
                        return 1;
                    }

                    bool anywhere = IsAnywhereKeyActive();

                    // Over what's playing, the wheel skips tracks: down for the
                    // next one, up for the previous, once per gesture.
                    if (!anywhere && IsOverMedia(data->pt))
                    {
                        long now = Environment.TickCount64;
                        if (now - _lastMediaWheelAt > SkipGestureMs)
                        {
                            int delta = (short)(data->mouseData >> 16);
                            Native.PostMessageW(_targetWindow, MediaMessage, (nuint)(delta < 0 ? MediaNext : MediaPrevious), 0);
                        }
                        _lastMediaWheelAt = now;
                        return 1;
                    }

                    if (anywhere || (_wheelEnabled && IsTaskbarAt(data->pt)))
                    {
                        // Over an app's button the UI thread may turn this into
                        // that app's volume, if it is playing anything.
                        _wheelTarget = !anywhere && _appVolumeEnabled && !IsOnBar(data->pt) ? new WheelTarget(_layout.ButtonAt(data->pt), data->pt) : null;
                        int delta = (short)(data->mouseData >> 16);
                        Native.PostMessageW(_targetWindow, _wheelMessage, 0, delta);
                        return 1;
                    }
                    break;
                }

                case Native.WM_LBUTTONDOWN:
                {
                    // A new press means the release of the last one came and
                    // went, seen or not.
                    _leftDownSwallowed = false;

                    // A click on a part of a panel. The panel's windows let
                    // the mouse through, so the click would otherwise land on
                    // the empty taskbar under them, which has no use for it.
                    // A button on the panel is pressed; any other part opens
                    // its card at once, without the wait. Only where the
                    // taskbar is known to be empty there: a panel can lie over
                    // an app's button, on a crowded taskbar or for a moment
                    // after a window opens, and that click is the button's.
                    if (Keyboard.HeldModifiers() == 0 && PanelPartAt(data->pt) is { IsNone: false } spot && IsEmptyAt(data->pt))
                    {
                        if (spot.Part == PanelPart.Swap)
                        {
                            if (PanelClickMessage == 0)
                                break;
                            Native.PostMessageW(_targetWindow, PanelClickMessage, (nuint)(int)spot.Part, spot.Surface);
                        }
                        else if (!_cardsEnabled || CardMessage == 0)
                        {
                            break;
                        }
                        else if (spot != _cardPart || CardBounds?.Invoke() is { IsEmpty: true })
                        {
                            // Also when the card meant to be open isn't
                            // there: the cheat sheet took its place.
                            OpenCard(spot);
                        }

                        _leftDownSwallowed = true;
                        _leftDownAt = Environment.TickCount64;
                        return 1;
                    }
                    break;
                }

                case Native.WM_LBUTTONUP:
                    if (_leftDownSwallowed)
                    {
                        _leftDownSwallowed = false;
                        return 1;
                    }
                    break;

                case Native.WM_MBUTTONDOWN:
                {
                    // As with the left button: the last press is over.
                    _middleDownSwallowed = false;

                    // A plain middle click on what's playing plays or pauses it.
                    if (Keyboard.HeldModifiers() == 0 && !IsAnywhereKeyActive() && IsOverMedia(data->pt))
                    {
                        _middleDownSwallowed = true;
                        _middleDownAt = Environment.TickCount64;
                        Native.PostMessageW(_targetWindow, MediaMessage, MediaPlayPause, 0);
                        return 1;
                    }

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

    /// <summary>The part of a panel at this point, where the taskbar or bar it is on is really showing.</summary>
    private PanelSpot PanelPartAt(Native.POINT pt)
    {
        if (PanelAt(pt, cursorKnown: true, out _) is not { } spots)
            return PanelSpot.None;

        var part = spots.At(pt.X, pt.Y);
        return part != PanelPart.None && IsTaskbarAt(pt) ? new PanelSpot(spots.Surface, part) : PanelSpot.None;
    }

    /// <summary>Which message a middle press at this point should become, or 0 to leave it alone.</summary>
    private uint MiddleClickMessageFor(Native.POINT pt)
    {
        uint[] mixerModifiers = _mixerModifiers;
        bool middleClick = _middleClickEnabled;
        bool close = _closeEnabled && CloseMessage != 0;
        bool onTaskbar = (middleClick || close || mixerModifiers.Length > 0) && IsTaskbarAt(pt);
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

        if (IsAnywhereKeyActive())
            return _middleClickMessage;

        if (!onTaskbar || held != 0)
            return 0;

        // On a running app's button a plain click closes it. On a pinned app
        // that isn't running it keeps its normal meaning: start the app.
        if (close && ButtonAt(pt) is { Running: true } button)
        {
            _closeRequest = new CloseRequest(button, pt);
            return CloseMessage;
        }

        // Mute only counts on empty space.
        return middleClick && IsEmptyAt(pt) ? _middleClickMessage : 0;
    }

    // The rectangle test is not enough on its own: a flyout or a full-screen
    // window can be sitting on top of the taskbar at that point.
    // One of TaskbarKit's own bars counts as a taskbar here.
    private bool IsTaskbarAt(Native.POINT pt)
    {
        nint window = Native.WindowFromPoint(pt);
        if (window == 0)
            return false;

        nint root = Native.GetAncestor(window, Native.GA_ROOT);
        if (root == 0)
            root = window;

        char* buffer = stackalloc char[40];
        int length = Native.GetClassNameW(root, buffer, 40);
        var className = new ReadOnlySpan<char>(buffer, length);
        if (className.SequenceEqual("Shell_TrayWnd") || className.SequenceEqual("Shell_SecondaryTrayWnd"))
            return true;

        if (Bars?.Invoke() is { } bars)
        {
            foreach (var bar in bars)
            {
                if (bar.Window == root)
                    return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_thread == null)
            return;

        // Whichever of the two it is waiting for.
        _stop.Set();
        Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0);
        if (_thread.Join(1000))
            _stop.Dispose();
        _thread = null;
    }
}
