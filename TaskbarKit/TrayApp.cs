using System.Diagnostics;
using Microsoft.Win32;

namespace TaskbarKit;

/// <summary>Hidden top-level window that receives the hotkeys and the cross-thread notifications.</summary>
internal sealed class MessageWindow : NativeWindow
{
    public const int WM_TASKBAR_WHEEL = Native.WM_APP + 1;
    public const int WM_AUDIO_CHANGED = Native.WM_APP + 2;
    public const int WM_CONFIG_CHANGED = Native.WM_APP + 3;
    public const int WM_QUIT_REQUEST = Native.WM_APP + 4;
    public const int WM_TASKBAR_MIDDLE = Native.WM_APP + 5;
    public const int WM_TASKBAR_MIXER = Native.WM_APP + 6;
    public const int WM_CHEAT_SHEET = Native.WM_APP + 7;
    public const int WM_MEDIA = Native.WM_APP + 8;
    public const int WM_CARD = Native.WM_APP + 9;
    public const int WM_TASK_CLOSE = Native.WM_APP + 10;
    public const int WM_CARD_WHEEL = Native.WM_APP + 11;
    public const int WM_MEMORY_REPORT = Native.WM_APP + 12;
    public const int WM_BAR_HOVER = Native.WM_APP + 13;
    public const int WM_BARS_REFRESH = Native.WM_APP + 14;
    public const int WM_FULL_SCREEN = Native.WM_APP + 15;
    public const int WM_PANEL_CLICK = Native.WM_APP + 16;

    public event Action? TaskCloseRequested;

    public event Action<bool>? CheatSheetRequested;
    public event Action<int>? MediaCommand;
    public event Action<int, int>? CardRequested;
    public event Action<int, int>? PanelClicked;
    public event Action<int>? BarHover;
    public event Action? BarsRefresh;
    public event Action? FullScreenChanged;
    public event Action<int>? CardWheel;
    public event Action<int>? TaskbarWheel;
    public event Action? TaskbarMiddleClick;
    public event Action? TaskbarMixerClick;
    public event Action<int>? HotkeyPressed;
    public event Action? AudioChanged;
    public event Action? ConfigChanged;
    public event Action? QuitRequested;

    public MessageWindow()
    {
        CreateHandle(new CreateParams
        {
            Caption = "TaskbarKit",
            Style = Native.WS_POPUP,
            ExStyle = Native.WS_EX_TOOLWINDOW,
        });
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_TASKBAR_WHEEL:
                TaskbarWheel?.Invoke((int)m.LParam);
                return;
            case WM_TASKBAR_MIDDLE:
                TaskbarMiddleClick?.Invoke();
                return;
            case WM_TASKBAR_MIXER:
                TaskbarMixerClick?.Invoke();
                return;
            case WM_CHEAT_SHEET:
                CheatSheetRequested?.Invoke(m.WParam != 0);
                return;
            case WM_MEDIA:
                MediaCommand?.Invoke((int)m.WParam);
                return;
            case WM_CARD:
                CardRequested?.Invoke((int)m.WParam, (int)m.LParam);
                return;
            case WM_PANEL_CLICK:
                PanelClicked?.Invoke((int)m.WParam, (int)m.LParam);
                return;
            case WM_BAR_HOVER:
                BarHover?.Invoke((int)m.WParam);
                return;
            case WM_BARS_REFRESH:
                BarsRefresh?.Invoke();
                return;
            case WM_FULL_SCREEN:
                FullScreenChanged?.Invoke();
                return;
            case WM_CARD_WHEEL:
                CardWheel?.Invoke((int)m.LParam);
                return;
            case WM_TASK_CLOSE:
                TaskCloseRequested?.Invoke();
                return;
            case Native.WM_HOTKEY:
                HotkeyPressed?.Invoke((int)m.WParam);
                return;
            case WM_AUDIO_CHANGED:
                AudioChanged?.Invoke();
                return;
            case WM_CONFIG_CHANGED:
                ConfigChanged?.Invoke();
                return;
            case WM_QUIT_REQUEST:
                QuitRequested?.Invoke();
                return;
            case WM_MEMORY_REPORT:
                MemoryReport.Write();
                return;
        }

        // Everything else, including WM_APPCOMMAND, goes to the default handler.
        base.WndProc(ref m);
    }
}

/// <summary>
/// What the running copy's memory is made of, written to the log when
/// <c>--memory</c> asks. Task Manager gives one figure; this says how much of
/// it is the .NET heap, how full that heap is, and how often it is tidied.
/// </summary>
internal static class MemoryReport
{
    public const string Prefix = "Memory: ";

    public static void Write()
    {
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var info = GC.GetGCMemoryInfo();
            const double MB = 1024 * 1024;
            Log.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{Prefix}private {process.PrivateMemorySize64 / MB:0.0} MB, working set {process.WorkingSet64 / MB:0.0} MB; " +
                $".NET heap {GC.GetTotalMemory(false) / MB:0.0} MB in use of {info.TotalCommittedBytes / MB:0.0} MB kept; " +
                $"tidied {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} times (young/middle/old), " +
                $"{MemoryTidy.Count} of them asked for, longest {MemoryTidy.LongestMs:0.00} ms, last {MemoryTidy.LastMs:0.00} ms; " +
                $"{GC.GetTotalAllocatedBytes() / MB:0.0} MB handed out since the start; " +
                $"{process.HandleCount} handles, {process.Threads.Count} threads"));
        }
        catch (Exception ex)
        {
            Log.Error("Memory report", ex);
        }
    }
}

/// <summary>
/// Tidies the app's memory in small, regular steps.
///
/// Left alone, the runtime tidies when its young generation is full, and it
/// sizes that from the processor's cache: about 48 MB on a PC with a large
/// one. This app makes so little garbage that filling it takes hours, and
/// until then the garbage stays, along with every handle it holds on other
/// processes. So the app asks for a small tidy each time a few megabytes
/// have been handed out. That takes a fraction of a millisecond on a heap
/// this size, where one tidy of 48 MB would not.
/// </summary>
internal static class MemoryTidy
{
    private const long EveryBytes = 4 * 1024 * 1024;

    // Every so often the old generation too, alongside the app rather than
    // by stopping it, so what lived a while and then died doesn't build up.
    private const int FullEvery = 16;

    private static long _tidiedAt;

    public static int Count { get; private set; }
    public static double LongestMs { get; private set; }
    public static double LastMs { get; private set; }

    /// <summary>Called once a second on the UI thread. Nearly always only reads a counter.</summary>
    public static void Tick()
    {
        long handedOut = GC.GetTotalAllocatedBytes(false);
        if (handedOut - _tidiedAt < EveryBytes)
            return;

        _tidiedAt = handedOut;
        try
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            GC.Collect(1, GCCollectionMode.Forced, blocking: true);
            LastMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            LongestMs = Math.Max(LongestMs, LastMs);

            if (++Count % FullEvery == 0)
                GC.Collect(2, GCCollectionMode.Forced, blocking: false);
        }
        catch (Exception ex)
        {
            Log.Error("Tidying memory", ex);
        }
    }
}

internal sealed class TrayApp : ApplicationContext
{
    private const int WheelNotch = 120;
    private const long MixerWaitLimitMs = 1500;
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "TaskbarKit";

    private sealed record RegisteredHotkey(int Id, Action Action, uint[] SideKeys);

    private readonly MessageWindow _window;
    private readonly nint _hwnd;
    private readonly AudioService _audio;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly TaskbarLayout _layout;
    private readonly MouseHook _hook;
    private readonly TaskbarPanel _panel;
    private readonly SideBars _bars;
    private readonly WeatherService _weather;
    private readonly OsdForm _osd;
    private readonly CardPopup _cheatSheet;
    private ControlsForm? _controls;
    private readonly CardPopup _cards;
    private readonly FileSystemWatcher _watcher;
    private readonly SelfUpdate _selfUpdate;
    private readonly Updater _updater;
    private readonly System.Windows.Forms.Timer _audioDebounce;
    private readonly System.Windows.Forms.Timer _configDebounce;
    private readonly System.Windows.Forms.Timer _mixerWait;
    private readonly System.Windows.Forms.Timer _mixerPlace;
    private readonly System.Windows.Forms.Timer _statusWatch;
    private readonly SystemMeters _meters = new();
    private readonly MediaService _media = new();
    private (string? AppId, List<ISimpleAudioVolume> Volumes, long At) _appAudio;
    private readonly List<RegisteredHotkey> _hotkeys = new();

    private Process? _mixerProcess;
    private Native.POINT _mixerAnchor;
    private Size _mixerLastSize;
    private long _mixerPlaceStartedAt;

    private AppConfig _config;
    private bool _configUnreadable;
    private int _configTries;
    private Icon? _icon;
    private (string Glyph, int Size, bool Light) _iconKey;
    private Font? _boldFont;
    private string? _swapHotkeyLabel;
    private string? _micHotkeyLabel;
    private bool? _micMuted;

    // Everything any panel shows. Each panel takes from it the parts it is set to show.
    private PanelStatus _status = PanelStatus.None;
    private int _wheelAccumulated;
    private long _lastWheelAt;
    private long _mixerWaitStartedAt;
    private long _ignoreConfigEventsUntil;

    public TrayApp()
    {
        var loaded = ConfigStore.TryLoad(out string? configError, out bool configLocked);
        _configUnreadable = loaded == null;
        _config = loaded ?? new AppConfig();
        ApplyKeepAwake();

        _osd = new OsdForm();
        _cheatSheet = new CardPopup(interactive: false);
        _cards = new CardPopup(interactive: true);
        _window = new MessageWindow();
        _hwnd = _window.Handle;
        _bars = new SideBars(_hwnd, MessageWindow.WM_BAR_HOVER);
        _bars.MenuRequested += ShowMenuAtCursor;

        _audioDebounce = new System.Windows.Forms.Timer { Interval = 150 };
        _audioDebounce.Tick += (_, _) =>
        {
            _audioDebounce.Stop();
            RefreshTray();
        };

        _configDebounce = new System.Windows.Forms.Timer { Interval = ConfigDebounceMs };
        _configDebounce.Tick += (_, _) =>
        {
            _configDebounce.Stop();
            ReloadConfig();
        };

        _mixerWait = new System.Windows.Forms.Timer { Interval = 15 };
        _mixerWait.Tick += (_, _) => OnMixerWaitTick();

        _mixerPlace = new System.Windows.Forms.Timer { Interval = 30 };
        _mixerPlace.Tick += (_, _) => OnMixerPlaceTick();

        // The microphone and volume also change from Windows, headset buttons and
        // other apps, so the panel's status is read once a second, along with
        // the system meter, rather than only after TaskbarKit changes something.
        // The meter is left alone while the panel is hidden, under a full-screen
        // app for one; the microphone state is still wanted for the tray menu.
        _statusWatch = new System.Windows.Forms.Timer { Interval = 1000 };
        _statusWatch.Tick += (_, _) =>
        {
            RefreshStatus(sampleMeters: _panel is { Showing: true } or { SideShowsMeters: true } || _bars.ShowsMeters);
            _bars.Tick();
            MemoryTidy.Tick();
        };

        _window.TaskbarWheel += OnTaskbarWheel;
        _window.TaskbarMiddleClick += ToggleMute;
        _window.TaskbarMixerClick += OpenMixer;
        _window.CheatSheetRequested += OnCheatSheetRequested;
        _window.MediaCommand += OnMediaCommand;
        _window.CardRequested += OnCardRequested;
        _window.PanelClicked += OnPanelClicked;
        _window.BarHover += key => _bars.SetHover(key);
        _window.BarsRefresh += () => _bars.Weather = _weather?.Current;
        _window.FullScreenChanged += () => _bars.CheckCovers();
        _window.CardWheel += OnCardWheel;
        _window.TaskCloseRequested += OnTaskCloseRequested;
        _window.HotkeyPressed += OnHotkey;
        _window.AudioChanged += () => Restart(_audioDebounce);
        _window.ConfigChanged += () =>
        {
            _configTries = 0;
            _configDebounce.Interval = ConfigDebounceMs;
            Restart(_configDebounce);
        };
        if (configLocked)
            TryConfigAgain();
        _window.QuitRequested += ExitThread;

        _audio = new AudioService(listen: true);
        _audio.Changed += () => Native.PostMessageW(_hwnd, MessageWindow.WM_AUDIO_CHANGED, 0, 0);

        _menu = new ContextMenuStrip();
        _menu.Opening += (_, e) =>
        {
            BuildMenu();
            e.Cancel = false;
        };

        _tray = new NotifyIcon { ContextMenuStrip = _menu };
        _tray.MouseClick += OnTrayClick;

        // The first scan loads UI Automation, which is slow once; doing it now
        // means the first click on the taskbar is not the one that waits.
        _layout = new TaskbarLayout();
        _layout.RequestScan(TaskbarLayout.FindTaskbars());

        _hook = new MouseHook(_hwnd, MessageWindow.WM_TASKBAR_WHEEL, MessageWindow.WM_TASKBAR_MIDDLE, MessageWindow.WM_TASKBAR_MIXER, MessageWindow.WM_CHEAT_SHEET, _layout)
        {
            Hotspots = () => _panel?.Hotspots,
            SidePanels = () => _panel?.SideHotspots ?? [],
            Bars = () => _bars.Spots,
            MediaMessage = MessageWindow.WM_MEDIA,
            CardMessage = MessageWindow.WM_CARD,
            PanelClickMessage = MessageWindow.WM_PANEL_CLICK,
            CardWheelMessage = MessageWindow.WM_CARD_WHEEL,
            FullScreenMessage = MessageWindow.WM_FULL_SCREEN,
            ScreenChanged = () => _panel?.LookSoon(),
            CardBounds = () => _cards.ScreenBounds,
            CardDragging = () => _cards.Dragging,
            HoverChanged = spot =>
            {
                // Each lights the part if the panel is one of its own.
                _panel?.SetHover(spot);
                _bars.PostHover(spot);
            },
            CloseMessage = MessageWindow.WM_TASK_CLOSE,
        };
        _media.Start();
        ApplyHookSettings();
        _hook.Start();

        _panel = new TaskbarPanel();
        _weather = new WeatherService();
        _weather.Changed += () =>
        {
            // The bars belong to the UI thread; this may be any thread.
            _panel.Weather = _weather.Current;
            Native.PostMessageW(_hwnd, MessageWindow.WM_BARS_REFRESH, 0, 0);
        };
        ApplyPanelSettings();
        _panel.Start();
        RefreshStatus(sampleMeters: true);
        _statusWatch.Start();

        _watcher = new FileSystemWatcher(Path.GetDirectoryName(ConfigStore.FilePath)!, Path.GetFileName(ConfigStore.FilePath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        _watcher.Changed += (_, _) => OnConfigFileEvent();
        _watcher.Created += (_, _) => OnConfigFileEvent();
        _watcher.Renamed += (_, _) => OnConfigFileEvent();
        _watcher.EnableRaisingEvents = true;

        _selfUpdate = new SelfUpdate(ExitThread, () => _settings != null || LauncherDialogs.Open);
        _updater = new Updater();
        _updater.Finished += OnUpdateFinished;
        _updater.Enabled = _config.AutoUpdate;

        SystemEvents.UserPreferenceChanged += OnSystemAppearanceChanged;
        SystemEvents.DisplaySettingsChanged += OnSystemAppearanceChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;

        string? hotkeyProblem = ApplyHotkeys();
        RefreshTray();
        _tray.Visible = true;

        if (configError != null)
        {
            Log.Write($"Config error at startup: {configError}");
            _osd.ShowMessage(Glyphs.Warning, "config.json couldn't be read, using defaults for now");
        }
        else if (hotkeyProblem != null)
        {
            _osd.ShowMessage(Glyphs.Warning, hotkeyProblem);
        }

        // A new install starts with the settings window, to pick devices and a place.
        if (ConfigStore.CreatedFresh)
            OpenSettings(firstRun: true);
    }

    // ---- Settings window --------------------------------------------------

    private SettingsForm? _settings;

    private void OpenSettings(bool firstRun = false, string? page = null)
    {
        if (_settings is { IsDisposed: false })
        {
            _settings.ShowPage(page);
            ToFront(_settings);
            return;
        }

        // As this window opened with them, to tell later what it changed.
        var opened = ConfigStore.Clone(_config);
        var host = new SettingsHost
        {
            ActiveOutputs = () => _audio.GetActiveOutputs(),
            Save = edited =>
            {
                // Settings can change elsewhere while this window is open:
                // from the tray menu, on the launcher's card, in the file, or
                // on the other account. Where the window left something
                // alone, what was done elsewhere stands.
                var config = ConfigStore.Merge(opened, edited, _config);
                if (_configUnreadable)
                    ConfigStore.SetAside();

                Volatile.Write(ref _ignoreConfigEventsUntil, Environment.TickCount64 + 1500);
                bool saved = ConfigStore.Save(config);
                ApplyConfig(config, "Settings saved");
                if (!saved)
                    _osd.ShowMessage(Glyphs.Warning, NotSaved);
            },
            GetAutostart = IsAutostartEnabled,
            SetAutostart = SetAutostart,
            SuspendHotkeys = () =>
            {
                foreach (var hotkey in _hotkeys)
                    Native.UnregisterHotKey(_hwnd, hotkey.Id);
                _hotkeys.Clear();
            },
            ResumeHotkeys = () => ApplyHotkeys(),
        };

        _settings = new SettingsForm(_config, host, firstRun);
        _settings.ShowPage(page);
        _settings.FormClosed += (_, _) => _settings = null;
        _settings.Show();
        ToFront(_settings);
    }

    // Asked for from a card, the app is not the one in front, and Windows
    // may not let it take the keyboard: the window would open behind
    // whatever is. Being topmost for a moment puts it above the rest all
    // the same.
    private static void ToFront(Form window)
    {
        if (window.WindowState == FormWindowState.Minimized)
            window.WindowState = FormWindowState.Normal;
        window.TopMost = true;
        window.TopMost = false;
        window.Activate();
    }

    // ---- Audio swap -------------------------------------------------------

    private void Swap()
    {
        var result = Switcher.Swap(_audio, _config);
        if (!result.Ok)
        {
            _osd.ShowMessage(Glyphs.Warning, result.Message);
        }
        else if (_config.ShowSwapPopup && result.Target != null)
        {
            bool headphones = Switcher.IsHeadphones(result.TargetRef, result.Target.Name);
            _osd.ShowMessage(headphones ? Glyphs.Headphones : Glyphs.Speakers, result.Message);
        }

        RefreshTray();
    }

    private AudioDevice? OtherDevice(AudioDevice current, IReadOnlyList<AudioDevice> active)
    {
        return Switcher.Configured(_config).Count < 2 ? null : Switcher.Next(_config, current, active)?.Device;
    }

    // ---- Hotkeys ----------------------------------------------------------

    /// <summary>Registers every configured hotkey. Returns a message if any could not be registered.</summary>
    private string? ApplyHotkeys()
    {
        foreach (var hotkey in _hotkeys)
            Native.UnregisterHotKey(_hwnd, hotkey.Id);
        _hotkeys.Clear();
        _swapHotkeyLabel = null;

        var problems = new List<string>();
        Register(_config.SwapHotkeys, Swap, isSwap: true);
        Register(_config.MixerHotkeys, OpenMixer, isSwap: false);
        _micHotkeyLabel = null;
        int before = _hotkeys.Count;
        Register(_config.MicMuteHotkeys, ToggleMicMute, isSwap: false);
        if (_hotkeys.Count > before)
            _micHotkeyLabel = _config.MicMuteHotkeys.FirstOrDefault(s => Hotkey.TryParse(s?.Trim() ?? "", out _, out _, out _))?.Trim();

        // A launcher group can have a hotkey that starts all of it.
        if (_config.Launcher.Enabled)
        {
            foreach (var group in _config.Launcher.Groups)
            {
                if (!string.IsNullOrWhiteSpace(group.Hotkey))
                    Register([group.Hotkey], () => StartGroup(group), isSwap: false);
            }
        }

        return problems.Count == 0 ? null : string.Join(", ", problems);

        void Register(List<string> specs, Action action, bool isSwap)
        {
            foreach (string raw in specs)
            {
                string spec = raw?.Trim() ?? "";
                if (spec.Length == 0 || spec.Equals("none", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!Hotkey.TryParse(spec, out uint modifiers, out uint key, out uint[] sideKeys))
                {
                    problems.Add($"\"{spec}\" isn't a recognised hotkey");
                    continue;
                }

                int id = _hotkeys.Count + problems.Count + 1;
                if (!Native.RegisterHotKey(_hwnd, id, modifiers | Native.MOD_NOREPEAT, key))
                {
                    problems.Add($"{spec} is already taken by another app");
                    continue;
                }

                _hotkeys.Add(new RegisteredHotkey(id, action, sideKeys));
                if (isSwap)
                    _swapHotkeyLabel ??= spec;
            }
        }
    }

    private void OnHotkey(int id)
    {
        var hotkey = _hotkeys.Find(h => h.Id == id);
        if (hotkey == null)
            return;

        // Windows hotkeys cannot tell left from right modifiers, so "RCtrl+F13"
        // is registered as Ctrl+F13 and the side is checked when it fires.
        foreach (uint sideKey in hotkey.SideKeys)
        {
            if (Native.GetAsyncKeyState((int)sideKey) >= 0)
                return;
        }

        hotkey.Action();
    }

    // ---- Media and forecast -----------------------------------------------

    private void OnMediaCommand(int command)
    {
        switch (command)
        {
            case MouseHook.MediaNext:
                _media.Next();
                break;
            case MouseHook.MediaPrevious:
                _media.Previous();
                break;
            case MouseHook.MediaPlayPause:
                _media.PlayPause();
                break;
        }
    }

    // ---- Cards ------------------------------------------------------------

    /// <summary>
    /// Shows the card of the panel part the cursor is resting on, or takes the
    /// card down for part 0. The mouse watcher decides when; this decides what.
    /// </summary>
    private void OnCardRequested(int part, int surface)
    {
        try
        {
            // Not over the cheat sheet: one of the two at a time, and the sheet
            // is the one being held open. The card hangs from the panel the
            // cursor is on: the main taskbar's, or another monitor's, which
            // is on that monitor's taskbar or on a bar.
            var spots = surface == 0 ? _panel.Hotspots : _panel.HotspotsOf(surface) ?? _bars.HotspotsOf(surface);
            var anchor = spots?.Of((PanelPart)part) ?? Rectangle.Empty;
            bool wanted = part != 0 && !anchor.IsEmpty && _config.Panel.ShowCards && _cheatSheet.Current == null;
            var card = wanted ? CardFor((PanelPart)part) : null;
            if (card == null || !card.HasContent)
            {
                _cards.HideCard();
                return;
            }

            _cards.ShowCard(card, anchor);
        }
        catch (Exception ex)
        {
            Log.Error("Showing a card", ex);
            _cards.HideCard();
        }
    }

    // A click on a part of a panel that is a button. The output device's
    // icon is the only one: it swaps the output, as the hotkey does.
    private void OnPanelClicked(int part, int surface)
    {
        if ((PanelPart)part != PanelPart.Swap)
            return;

        Swap();
        RefreshStatus();
    }

    private void OnCardWheel(int delta)
    {
        if (Native.GetCursorPos(out var cursor))
            _cards.WheelAt(new Point(cursor.X, cursor.Y), delta);
    }

    // A card is made when it opens and dropped when it closes, so a closed
    // card holds on to nothing.
    private Card? CardFor(PanelPart part) => part switch
    {
        PanelPart.Mic => new MicCard(() => _micHotkeyLabel, UnmuteMic),
        PanelPart.Meters => new SystemCard(() => _status.Meters?.Network),
        PanelPart.Media => new MediaCard(_media),
        PanelPart.Volume => new VolumeCard(new VolumeCardHost(_audio, () => _config, SwitchOutput, SwitchMic, ToggleMicMute, () => _micHotkeyLabel, OpenMixer, () => RefreshStatus())),
        PanelPart.Clock => new ClockCard(),
        PanelPart.Weather => new WeatherCard(() => _weather.Current),
        PanelPart.Launcher => new LauncherCard(new LauncherHost
        {
            Config = () => _config.Launcher,
            Edit = EditLauncher,
            ShowMenu = ShowCardMenu,
            Hold = on => _cards.Hold(on),
            OpenSettings = () => OpenSettings(page: SettingsForm.LauncherPageTitle),
            Problem = message => _osd.ShowMessage(Glyphs.Warning, message),
            TaskbarApps = TaskbarApps,
        }),
        _ => null,
    };

    // ---- Launcher ---------------------------------------------------------

    // A change made on the launcher itself: saved at once, like one made from the tray menu.
    private void EditLauncher(Action<LauncherConfig> change)
    {
        change(_config.Launcher);
        _config.Launcher.Tidy();
        SaveConfig();
        if (ApplyHotkeys() is { } problem)
            _osd.ShowMessage(Glyphs.Warning, problem);
        RefreshStatus();
    }

    // A menu opened from a card. The card stays while the menu is up, though
    // the cursor has left it.
    private void ShowCardMenu(ContextMenuStrip menu, Point at)
    {
        var context = SynchronizationContext.Current;
        _cards.Hold(true);
        menu.Closed += (_, _) =>
        {
            _cards.Hold(false);

            // Not yet: the item that was clicked still has to do its work.
            if (context != null)
                context.Post(_ => menu.Dispose(), null);
        };

        try
        {
            // A menu only closes on a click elsewhere when its app is in front.
            Native.SetForegroundWindow(_hwnd);
            menu.Show(at);
        }
        catch (Exception ex)
        {
            _cards.Hold(false);
            Log.Error("Opening a card's menu", ex);
        }
    }

    // The apps on the taskbars now, pinned and running, read afresh: this is
    // only asked when something is being added to the launcher.
    private static IReadOnlyList<TaskButton> TaskbarApps()
    {
        try
        {
            return TaskbarLayout.Scan(TaskbarLayout.FindTaskbars())?.Buttons ?? [];
        }
        catch (Exception ex)
        {
            Log.Error("Reading the taskbar's apps", ex);
            return [];
        }
    }

    private void StartGroup(LauncherGroupConfig group)
    {
        string name = group.Name.Length > 0 ? group.Name : "the group";
        int starting = Launcher.StartGroup(group, problem => _osd.ShowMessage(Glyphs.Warning, problem));
        _osd.ShowMessage(Glyphs.Launcher, starting > 0 ? $"Starting {name}: {starting} {(starting == 1 ? "app" : "apps")}" : $"All of {name} is running");
    }

    private void StartItem(LauncherItemConfig item)
    {
        Launcher.OpenLater(item, problem => _osd.ShowMessage(Glyphs.Warning, problem));
    }

    private void SwitchOutput(AudioDevice device)
    {
        if (!_audio.SetDefaultOutput(device.Id, _config.SwitchCommunicationsDevice))
            _osd.ShowMessage(Glyphs.Warning, $"Couldn't switch to {Switcher.ShortName(device.Name)}");
        RefreshTray();
    }

    // The red microphone follows at once rather than at its next reading, and
    // so does the mute hotkey, which asks for the default when it is pressed.
    private void SwitchMic(AudioDevice device)
    {
        // Windows keeps mute with each microphone. Someone who is muted and
        // picks another one expects to stay that way.
        bool muted = _audio.GetMicMute() == true;
        if (!_audio.SetDefaultInput(device.Id))
            _osd.ShowMessage(Glyphs.Warning, $"Couldn't switch to {device.Name}");

        // Also when Windows took only some of it: the new one may be in use.
        if (muted && !_audio.SetMicMute(true))
            _osd.ShowMessage(Glyphs.Warning, $"{device.Name} is on: it couldn't be muted");
        RefreshStatus();
    }

    // ---- Cheat sheet ------------------------------------------------------

    private void OnCheatSheetRequested(bool show)
    {
        if (!show || !_config.CheatSheet)
        {
            _cheatSheet.HideCard();
            return;
        }

        try
        {
            // One card at a time: the sheet is the larger of the two.
            _cards.HideCard();

            Native.GetCursorPos(out var cursor);
            var content = CheatSheet.Build(_config);
            var card = new PictureCard(scale => CheatSheetRenderer.Render(content, scale));

            // Tall enough that the sheet clears the cursor where the taskbar
            // keeps no space of its own.
            _cheatSheet.ShowCard(card, new Rectangle(cursor.X, cursor.Y - 24, 1, 48));
        }
        catch (Exception ex)
        {
            Log.Error("Showing the cheat sheet", ex);
        }
    }

    // The same sheet from the tray menu, for whoever hasn't found Alt yet. It
    // stays until it is clicked, a key is pressed or something else is.
    private void ShowControls()
    {
        try
        {
            _controls?.Close();
            _controls = new ControlsForm(CheatSheet.Build(_config), Cursor.Position);
            _controls.FormClosed += (closed, _) =>
            {
                if (ReferenceEquals(_controls, closed))
                    _controls = null;
            };
            _controls.Show();
            _controls.Activate();
        }
        catch (Exception ex)
        {
            Log.Error("Showing the controls", ex);
        }
    }

    // ---- Volume mixer -----------------------------------------------------

    private void OpenMixer()
    {
        switch ((_config.Mixer ?? "").Trim().ToLowerInvariant())
        {
            case "flyout":
                // The quick settings panel has no launch command; Windows opens
                // it on Win+Ctrl+V. The Ctrl or Shift that triggered this is
                // still held and would turn that into a different shortcut, so
                // wait for the keys to come up before sending it.
                _mixerWaitStartedAt = Environment.TickCount64;
                _mixerWait.Start();
                break;
            case "settings":
                Launch("ms-settings:apps-volume");
                break;
            default:
                ToggleClassicMixer();
                break;
        }
    }

    private static readonly int OwnSession = OwnSessionId();

    private static int OwnSessionId()
    {
        using var own = Process.GetCurrentProcess();
        return own.SessionId;
    }

    private void ToggleClassicMixer()
    {
        // Already open: the same trigger closes it again.
        // One open on the other Windows account is not this one's to close,
        // and doesn't count as open here.
        bool open = false;
        foreach (var process in Process.GetProcessesByName("SndVol"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId != OwnSession)
                        continue;

                    open = true;
                    process.CloseMainWindow();
                }
                catch (Exception ex)
                {
                    Log.Error("Closing the mixer", ex);
                }
            }
        }

        if (open)
            return;

        try
        {
            Native.GetCursorPos(out _mixerAnchor);
            _mixerProcess?.Dispose();
            _mixerProcess = Process.Start(new ProcessStartInfo("sndvol.exe") { UseShellExecute = true });
            _mixerLastSize = Size.Empty;
            _mixerPlaceStartedAt = Environment.TickCount64;
            _mixerPlace.Start();
        }
        catch (Exception ex)
        {
            Log.Error("Opening the mixer", ex);
        }
    }

    /// <summary>
    /// Windows opens the mixer in the top-left corner of the screen. Once its
    /// window exists and has settled on a size, move it under the cursor.
    /// </summary>
    private void OnMixerPlaceTick()
    {
        nint window = 0;
        try
        {
            var process = _mixerProcess;
            if (process != null && !process.HasExited && Environment.TickCount64 - _mixerPlaceStartedAt <= 3000)
            {
                process.Refresh();
                window = process.MainWindowHandle;
                if (window == 0)
                    return;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Placing the mixer", ex);
        }

        if (window == 0 || !Native.GetWindowRect(window, out var rect))
        {
            _mixerPlace.Stop();
            return;
        }

        var size = new Size(rect.Right - rect.Left, rect.Bottom - rect.Top);
        if (size != _mixerLastSize)
        {
            _mixerLastSize = size;
            return;
        }

        _mixerPlace.Stop();
        PlaceUnderAnchor(window, size);

        // Moving onto a monitor with different scaling resizes the window,
        // which changes where "centred" is. A second pass with the new size
        // corrects that.
        if (Native.GetWindowRect(window, out var moved))
        {
            var movedSize = new Size(moved.Right - moved.Left, moved.Bottom - moved.Top);
            if (movedSize != size)
                PlaceUnderAnchor(window, movedSize);
        }
    }

    private void PlaceUnderAnchor(nint window, Size size)
    {
        const int margin = 10;
        Rectangle work = Screen.FromPoint(new Point(_mixerAnchor.X, _mixerAnchor.Y)).WorkingArea;
        int x = Math.Clamp(_mixerAnchor.X - size.Width / 2, work.Left + margin, Math.Max(work.Left + margin, work.Right - size.Width - margin));
        int y = Math.Clamp(_mixerAnchor.Y + 14, work.Top + margin, Math.Max(work.Top + margin, work.Bottom - size.Height - margin));
        Native.SetWindowPos(window, 0, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    private void OnMixerWaitTick()
    {
        if (Keyboard.HeldModifiers() != 0)
        {
            if (Environment.TickCount64 - _mixerWaitStartedAt > MixerWaitLimitMs)
                _mixerWait.Stop();
            return;
        }

        _mixerWait.Stop();
        if (!Keyboard.SendChord(Keyboard.VK_LWIN, Keyboard.VK_LCONTROL, Keyboard.VK_V))
            Log.Write("Sending Win+Ctrl+V for the mixer was blocked");
    }

    private static void Launch(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Launching {target}", ex);
        }
    }

    // ---- Tray icon and menu -----------------------------------------------

    private void OnTrayClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
            Swap();
        else if (e.Button == MouseButtons.Middle)
            ToggleMute();
    }

    private void RefreshTray()
    {
        var active = _audio.GetActiveOutputs();
        var current = _audio.GetDefaultOutput();

        string glyph = Glyphs.Speakers;
        string text = "No playback device";
        if (current != null)
        {
            var reference = Switcher.FindRef(_config, current, active);
            glyph = Switcher.IsHeadphones(reference, current.Name) ? Glyphs.Headphones : Glyphs.Speakers;
            text = Switcher.ShortName(current.Name);

            var other = OtherDevice(current, active);
            if (other != null)
                text += $" - click for {Switcher.ShortName(other.Name)}";
        }

        if (_config.KeepAwake)
            text += " (keeping the PC awake)";

        SetTrayIcon(glyph);
        _tray.Text = text.Length > 120 ? text[..120] : text;
        RefreshStatus();
    }

    // A right-click on one of the bars opens the tray icon's menu there.
    private void ShowMenuAtCursor()
    {
        try
        {
            // A menu only closes on a click elsewhere when its app is in front.
            Native.SetForegroundWindow(_hwnd);
            _menu.Show(Cursor.Position);
        }
        catch (Exception ex)
        {
            Log.Error("Opening the menu from a bar", ex);
        }
    }

    private void SetTrayIcon(string glyph)
    {
        int size = Math.Max(16, (int)Math.Round(16 * Native.GetDpiForSystem() / 96.0));
        var key = (glyph, size, IsLightTaskbar());
        if (_icon != null && key == _iconKey)
            return;

        var icon = Glyphs.RenderIcon(glyph, size, key.Item3 ? Color.Black : Color.White);
        _tray.Icon = icon;
        _icon?.Dispose();
        _icon = icon;
        _iconKey = key;
    }

    private static bool IsLightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
        }
        catch
        {
            return false;
        }
    }

    private void BuildMenu()
    {
        var old = _menu.Items.Cast<ToolStripItem>().ToArray();
        _menu.Items.Clear();
        foreach (var item in old)
            item.Dispose();

        var active = _audio.GetActiveOutputs();
        var current = _audio.GetDefaultOutput();
        var other = current != null ? OtherDevice(current, active) : null;

        _menu.Items.Add(new ToolStripMenuItem(current != null ? $"Output: {Switcher.ShortName(current.Name)}" : "No playback device")
        {
            Enabled = false,
        });

        _boldFont ??= new Font(_menu.Font, FontStyle.Bold);
        var swap = new ToolStripMenuItem(other != null ? $"Switch to {Switcher.ShortName(other.Name)}" : "Switch output")
        {
            Font = _boldFont,
            Enabled = other != null,
            ShortcutKeyDisplayString = _swapHotkeyLabel,
        };
        swap.Click += (_, _) => Swap();
        _menu.Items.Add(swap);

        var mixer = new ToolStripMenuItem("Volume mixer");
        mixer.Click += (_, _) => OpenMixer();
        _menu.Items.Add(mixer);

        var mic = new ToolStripMenuItem("Mute microphone")
        {
            Checked = _micMuted == true,
            Enabled = _micMuted != null,
            ShortcutKeyDisplayString = _micHotkeyLabel,
        };
        mic.Click += (_, _) => ToggleMicMute();
        _menu.Items.Add(mic);

        // The launcher's groups, for when the panel isn't to hand.
        if (_config.Launcher.Enabled && _config.Launcher.Groups.Count > 0)
        {
            var launch = new ToolStripMenuItem("Launch");
            foreach (var group in _config.Launcher.Groups)
            {
                var entry = new ToolStripMenuItem(group.Name.Length > 0 ? Launcher.MenuText(group.Name) : "Group") { ShortcutKeyDisplayString = group.Hotkey?.Trim() };
                var all = new ToolStripMenuItem("Start all") { Font = _boldFont, Enabled = group.Items.Count > 0 };
                all.Click += (_, _) => StartGroup(group);
                entry.DropDownItems.Add(all);
                if (group.Items.Count > 0)
                    entry.DropDownItems.Add(new ToolStripSeparator());
                foreach (var item in group.Items)
                {
                    var one = new ToolStripMenuItem(Launcher.MenuText(Launcher.NameOf(item)));
                    one.Click += (_, _) => StartItem(item);
                    entry.DropDownItems.Add(one);
                }

                launch.DropDownItems.Add(entry);
            }

            _menu.Items.Add(launch);
        }

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(BuildDevicePicker(active));
        _menu.Items.Add(new ToolStripSeparator());

        var wheel = new ToolStripMenuItem("Scroll on taskbar changes volume") { Checked = _config.Wheel.Enabled };
        wheel.Click += (_, _) =>
        {
            _config.Wheel.Enabled = !_config.Wheel.Enabled;
            ApplyHookSettings();
            SaveConfig();
        };
        _menu.Items.Add(wheel);

        var middle = new ToolStripMenuItem("Middle-click on empty taskbar mutes") { Checked = _config.MiddleClickMute };
        middle.Click += (_, _) =>
        {
            _config.MiddleClickMute = !_config.MiddleClickMute;
            ApplyHookSettings();
            SaveConfig();
        };
        _menu.Items.Add(middle);

        var panel = new ToolStripMenuItem("Show clock and weather on taskbar") { Checked = _config.Panel.Enabled };
        panel.Click += (_, _) =>
        {
            _config.Panel.Enabled = !_config.Panel.Enabled;
            ApplyPanelSettings();
            SaveConfig();
        };
        _menu.Items.Add(panel);

        if (_config.Panel.Enabled)
        {
            AddPanelOption("Volume and output device on the panel", () => _config.Panel.ShowVolume, on => _config.Panel.ShowVolume = on);
            AddPanelOption("CPU, memory and network on the panel", () => _config.Panel.ShowMeters, on => _config.Panel.ShowMeters = on);
            AddPanelOption("What's playing on the panel", () => _config.Panel.ShowMedia, on => _config.Panel.ShowMedia = on);
            AddPanelOption("Cards when the cursor rests on the panel", () => _config.Panel.ShowCards, on => _config.Panel.ShowCards = on);
        }

        void AddPanelOption(string text, Func<bool> get, Action<bool> set)
        {
            var option = new ToolStripMenuItem(text) { Checked = get(), Padding = new Padding(16, 0, 0, 0) };
            option.Click += (_, _) =>
            {
                set(!get());
                SaveConfig();
                ApplyHookSettings();
                RefreshStatus();
            };
            _menu.Items.Add(option);
        }

        var bars = new ToolStripMenuItem("Bars on monitors without a taskbar") { Checked = _config.SideBars.Enabled };
        bars.Click += (_, _) =>
        {
            _config.SideBars.Enabled = !_config.SideBars.Enabled;
            ApplyHookSettings();
            ApplyPanelSettings();
            SaveConfig();
            RefreshStatus(sampleMeters: true);
        };
        _menu.Items.Add(bars);

        if (_config.Panel.Enabled || _config.SideBars.Enabled)
            _menu.Items.Add(new ToolStripMenuItem(_weather.Status) { Enabled = false });

        var awake = new ToolStripMenuItem("Keep this PC awake") { Checked = _config.KeepAwake };
        awake.Click += (_, _) =>
        {
            _config.KeepAwake = !_config.KeepAwake;
            ApplyKeepAwake();
            SaveConfig();
            RefreshTray();
        };
        _menu.Items.Add(awake);

        var autostart = new ToolStripMenuItem("Start with Windows") { Checked = IsAutostartEnabled() };
        autostart.Click += (_, _) => SetAutostart(!IsAutostartEnabled());
        _menu.Items.Add(autostart);

        var settings = new ToolStripMenuItem("Settings…");
        settings.Click += (_, _) => OpenSettings();
        _menu.Items.Add(settings);

        var controls = new ToolStripMenuItem("Controls…");
        controls.Click += (_, _) => ShowControls();
        _menu.Items.Add(controls);

        var update = new ToolStripMenuItem("Check for updates") { ShortcutKeyDisplayString = Updater.CurrentVersionText };
        update.Click += (_, _) => _updater.Check(manual: true);
        _menu.Items.Add(update);

        _menu.Items.Add(new ToolStripSeparator());

        var exit = new ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitThread();
        _menu.Items.Add(exit);
    }

    /// <summary>
    /// "Swap between": every active output, ticked when the swap goes through
    /// it, with its place in the order. Clicking adds a device at the end or
    /// takes it out. Listed devices that aren't connected show too, so they can
    /// be taken out.
    /// </summary>
    private ToolStripMenuItem BuildDevicePicker(IReadOnlyList<AudioDevice> active)
    {
        var list = Switcher.Configured(_config);
        var resolved = list.Select(r => Switcher.Resolve(r, active)).ToList();
        string summary = list.Count == 0
            ? "not set"
            : string.Join(" / ", list.Select((r, i) => Switcher.DisplayName(r, resolved[i])));

        var picker = new ToolStripMenuItem($"Swap between: {summary}");
        foreach (var device in active)
        {
            var choice = device;
            int place = resolved.FindIndex(d => d?.Id == device.Id);
            var item = new ToolStripMenuItem(device.Name)
            {
                Checked = place >= 0,
                ShortcutKeyDisplayString = place >= 0 ? $"{place + 1}" : null,
            };
            item.Click += (_, _) =>
            {
                var updated = Switcher.Configured(_config);
                if (updated.RemoveAll(r => Switcher.Resolve(r, active)?.Id == choice.Id) == 0)
                    updated.Add(new DeviceRef { Id = choice.Id, Name = choice.Name });
                SetSwapDevices(updated);
            };
            picker.DropDownItems.Add(item);
        }

        for (int i = 0; i < list.Count; i++)
        {
            if (resolved[i] != null)
                continue;

            var missing = list[i];
            var item = new ToolStripMenuItem($"{Switcher.DisplayName(missing, null)} (not connected)")
            {
                Checked = true,
                ShortcutKeyDisplayString = $"{i + 1}",
            };
            item.Click += (_, _) => SetSwapDevices(Switcher.Configured(_config).Where(r => r != missing).ToList());
            picker.DropDownItems.Add(item);
        }

        return picker;
    }

    private void SetSwapDevices(List<DeviceRef> devices)
    {
        _config.SwapDevices = devices;
        SaveConfig();
        RefreshTray();
    }

    // ---- Volume and mute --------------------------------------------------

    private bool UsesOwnVolumePopup => string.Equals(_config.Wheel.Mode, "api", StringComparison.OrdinalIgnoreCase);

    private void OnTaskbarWheel(int delta)
    {
        long now = Environment.TickCount64;
        if (now - _lastWheelAt > 400 || Math.Sign(delta) != Math.Sign(_wheelAccumulated))
            _wheelAccumulated = 0;
        _lastWheelAt = now;

        // Precision wheels and touchpads report fractions of a notch.
        _wheelAccumulated += delta;
        int notches = _wheelAccumulated / WheelNotch;
        _wheelAccumulated -= notches * WheelNotch;
        if (notches != 0)
            StepVolume(notches);
    }

    private void StepVolume(int notches)
    {
        if (_hook.WheelTarget is { } turn)
        {
            // The hook's map of the buttons can be a few seconds old when the
            // cursor had been resting, so the first notch looks again. A map
            // that can't be refreshed in time is used as it is: the worst an
            // old one does here is change the volume of the wrong one of two apps.
            var button = _layout.EnsureFresh(maxAgeMs: 700, waitMs: 150) ? _layout.ButtonAt(turn.At) : turn.Button;
            if (button != null && StepAppVolume(button, notches))
                return;
        }

        int step = Math.Clamp(_config.Wheel.StepPercent, 1, 25);

        if (UsesOwnVolumePopup)
        {
            if (_audio.GetVolume() is not float level)
                return;

            float target = Math.Clamp(MathF.Round(level * 100f) + notches * step, 0f, 100f) / 100f;
            _audio.SetVolume(target);
            if (notches > 0 && _audio.GetMute() == true)
                _audio.SetMute(false);
            _osd.ShowLevel("Volume", target, _audio.GetMute() == true);
            return;
        }

        // Native mode: the same command a keyboard volume key produces, so
        // Windows shows its own flyout. Each command moves the volume by 2.
        int command = notches > 0 ? Native.APPCOMMAND_VOLUME_UP : Native.APPCOMMAND_VOLUME_DOWN;
        int presses = Math.Abs(notches) * Math.Max(1, step / 2);
        for (int i = 0; i < presses; i++)
            SendAppCommand(command);
    }

    private void ToggleMute()
    {
        if (UsesOwnVolumePopup)
        {
            if (_audio.GetMute() is not bool muted)
                return;

            _audio.SetMute(!muted);
            _osd.ShowMessage(muted ? Glyphs.Volume : Glyphs.Mute, muted ? "Unmuted" : "Muted");
            return;
        }

        SendAppCommand(Native.APPCOMMAND_VOLUME_MUTE);
    }

    /// <summary>
    /// Changes the volume of the app whose button is under the wheel. Returns
    /// false when that app has no sound, so the master volume changes instead.
    /// </summary>
    private bool StepAppVolume(TaskButton button, int notches)
    {
        try
        {
            // A scroll gesture sends many notches; the lookup is reused for it.
            long now = Environment.TickCount64;
            if (_appAudio.AppId != button.AppId || now - _appAudio.At > 1500)
            {
                AudioSessions.Release(_appAudio.Volumes);
                _appAudio = (button.AppId, AppMatch.AudioOf(button), now);
            }
            else
                _appAudio.At = now;

            var sessions = _appAudio.Volumes;
            if (sessions.Count == 0 || sessions[0].GetMasterVolume(out float level) != 0)
                return false;

            int step = Math.Clamp(_config.Wheel.StepPercent, 1, 25);
            float target = Math.Clamp(MathF.Round(level * 100f) + notches * step, 0f, 100f) / 100f;
            VolumeCard.SetLevel(sessions, target, unmute: notches > 0);

            string name = button.DisplayName.Length > 0 ? button.DisplayName : "App";
            _osd.ShowLevel(name, target, sessions[0].GetMute(out bool muted) == 0 && muted);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("App volume", ex);
            _appAudio = default;
            return false;
        }
    }

    private void OnTaskCloseRequested()
    {
        if (_hook.CloseRequest is not { } request)
            return;

        var button = request.Button;
        try
        {
            // The hook judged the click by a map of the taskbar that can be a
            // few seconds old when the cursor had been resting. Closing
            // windows is not to be done on an old map, so it is read again,
            // and the click is dropped unless the same app is still there.
            if (!_layout.EnsureFresh(maxAgeMs: 600, waitMs: 400)
                || _layout.ButtonAt(request.At) is not { Running: true } now
                || now.AppId != button.AppId)
            {
                Log.Write($"Middle click on {button.DisplayName} dropped: the taskbar had changed, or couldn't be read");
                return;
            }

            var windows = AppMatch.WindowsOf(button);
            if (windows.Count == 0)
            {
                _osd.ShowMessage(Glyphs.Warning, $"Couldn't tell which windows are {button.DisplayName}'s");
                return;
            }

            // The same request as the window's own close button, so apps can
            // still ask to save first.
            foreach (var window in windows)
                Native.PostMessageW(window, Native.WM_SYSCOMMAND, Native.SC_CLOSE, 0);
        }
        catch (Exception ex)
        {
            Log.Error("Closing from the taskbar", ex);
        }
    }

    // The Microphone card's button says Unmute, and the card can be a moment
    // behind, so it must never be the thing that mutes.
    private void UnmuteMic()
    {
        if (_audio.GetMicMute() == true)
            ToggleMicMute();
    }

    private void ToggleMicMute()
    {
        if (_audio.GetMicMute() is not bool muted)
        {
            _osd.ShowMessage(Glyphs.Warning, "No microphone found");
            return;
        }

        if (!_audio.SetMicMute(!muted))
        {
            _osd.ShowMessage(Glyphs.Warning, "Couldn't change the microphone");
            return;
        }

        _osd.ShowMessage(muted ? Glyphs.Microphone : Glyphs.MicrophoneOff, muted ? "Microphone on" : "Microphone muted");
        RefreshStatus();
    }

    /// <summary>
    /// Reads what the panel shows besides the clock and weather: the
    /// microphone, the output device and volume, and the system meter.
    /// </summary>
    private void RefreshStatus(bool sampleMeters = false)
    {
        try
        {
            _micMuted = _audio.GetMicMute();
            var panel = _config.Panel;

            // A part is read when some panel shows it, and each panel is then
            // handed only its own parts.
            string? glyph = null;
            string? volume = null;
            if ((panel.ShowVolume || _bars.WantsVolume || _panel.SideWantsVolume) && _audio.GetDefaultOutput() is { } output && _audio.GetVolume() is float level)
            {
                var active = _audio.GetActiveOutputs();
                bool muted = _audio.GetMute() == true;
                glyph = muted ? Glyphs.Mute
                    : Switcher.IsHeadphones(Switcher.FindRef(_config, output, active), output.Name) ? Glyphs.Headphones
                    : Glyphs.Speakers;
                volume = muted ? "Muted" : $"{MathF.Round(level * 100f):0}%";
            }

            // The meter is only read while something that shows it is on screen.
            var meters = _status.Meters;
            if (!panel.ShowMeters && !_bars.WantsMeters && !_panel.SideWantsMeters)
                meters = null;
            else if (sampleMeters)
                meters = _meters.Sample() ?? meters;
            if (meters != null && meters.ShowNetwork != panel.ShowNetwork)
                meters = meters with { ShowNetwork = panel.ShowNetwork };

            var media = panel.ShowMedia || _bars.WantsMedia || _panel.SideWantsMedia ? _media.Current : null;

            // With two devices to swap between, the device's icon is a button that swaps.
            bool canSwap = Switcher.Configured(_config).Count >= 2;
            _status = new PanelStatus(_micMuted == true, glyph, volume, meters, media, canSwap, _config.Launcher.Enabled);

            // The System card takes the network speeds from _status; the
            // panels are not told of speeds they don't show.
            var shown = _status with { Meters = meters?.AsShown };
            _panel.Status = shown with
            {
                Launcher = shown.Launcher && panel.ShowLauncher,
                AudioGlyph = panel.ShowVolume ? glyph : null,
                Volume = panel.ShowVolume ? volume : null,
                Meters = panel.ShowMeters ? shown.Meters : null,
                Media = panel.ShowMedia ? media : null,
            };
            _panel.SideStatus = shown;
            _bars.Status = shown;
        }
        catch (Exception ex)
        {
            Log.Error("Reading the panel status", ex);
        }
    }

    private void SendAppCommand(int command)
    {
        Native.SendMessageW(_hwnd, Native.WM_APPCOMMAND, _hwnd, (nint)command << 16);
    }

    // ---- Settings ---------------------------------------------------------

    // Holds off sleep and the screen turning off for as long as the setting is on.
    // The request belongs to this (UI) thread and ends when the app exits.
    private void ApplyKeepAwake()
    {
        uint state = Native.ES_CONTINUOUS;
        if (_config.KeepAwake)
            state |= Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED;
        Native.SetThreadExecutionState(state);
    }

    private void ApplyHookSettings()
    {
        _hook.WheelEnabled = _config.Wheel.Enabled;
        _hook.MiddleClickEnabled = _config.MiddleClickMute;
        _hook.MixerModifiers = Hotkey.ParseModifierRule(_config.MixerClickModifiers);
        _hook.AnywhereKey = Hotkey.HoldKeysFromName(_config.AnywhereKey);
        _hook.CheatSheetEnabled = _config.CheatSheet;
        _hook.AppVolumeEnabled = _config.AppVolume;
        _hook.CloseEnabled = _config.MiddleClickClose;
        _hook.CardsEnabled = (_config.Panel.Enabled || _config.SideBars.Enabled) && _config.Panel.ShowCards;
    }

    // An update found on its own installs quietly; the restart that follows is
    // the only sign. One asked for from the menu always reports back.
    private void OnUpdateFinished(UpdateResult result, bool manual)
    {
        if (!manual)
            return;

        bool problem = result.Outcome is UpdateOutcome.Failed or UpdateOutcome.NoRelease;
        string message = result.Outcome == UpdateOutcome.Installed ? $"{result.Message}, restarting" : result.Message;
        _osd.ShowMessage(problem ? Glyphs.Warning : Glyphs.Check, message);
    }

    private void ApplyPanelSettings()
    {
        double scale = _config.Panel.Scale;
        _panel.Scale = double.IsFinite(scale) ? (float)Math.Clamp(scale, 0.5, 3.0) : 1f;
        _panel.LightTaskbar = IsLightTaskbar();
        _panel.SideConfig = _config.SideBars;
        _panel.LeftParts = PanelPartNames.Parse(_config.Panel.LeftParts);
        _panel.OtherTaskbars = _config.Panel.OtherTaskbars;
        _panel.Enabled = _config.Panel.Enabled;
        _bars.Configure(_config.SideBars, _panel.Scale, _panel.LightTaskbar);

        // No panel, no reason to ask for the weather.
        _weather.Configure(_config.Panel.Enabled || _config.SideBars.Enabled ? _config.Weather : null);
    }

    private const string NotSaved = "Not saved: Windows wouldn't let config.json be written";

    private void SaveConfig()
    {
        // Never overwrite a file the user is in the middle of fixing.
        if (_configUnreadable)
        {
            _osd.ShowMessage(Glyphs.Warning, "Not saved: config.json can't be read");
            return;
        }

        Volatile.Write(ref _ignoreConfigEventsUntil, Environment.TickCount64 + 1500);
        if (!ConfigStore.Save(_config))
            _osd.ShowMessage(Glyphs.Warning, NotSaved);
    }

    private void OnConfigFileEvent()
    {
        if (Environment.TickCount64 >= Volatile.Read(ref _ignoreConfigEventsUntil))
            Native.PostMessageW(_hwnd, MessageWindow.WM_CONFIG_CHANGED, 0, 0);
    }

    private const int ConfigDebounceMs = 300;
    private const int ConfigRetryMs = 3000;
    private const int MostConfigTries = 20;

    // Another program has the file for the moment. False once it has had a minute.
    private bool TryConfigAgain()
    {
        if (++_configTries > MostConfigTries)
            return false;
        _configDebounce.Interval = ConfigRetryMs;
        Restart(_configDebounce);
        return true;
    }

    private void ReloadConfig()
    {
        var loaded = ConfigStore.TryLoad(out string? error, out bool locked);
        if (loaded == null && locked && TryConfigAgain())
        {
            // What is in it isn't known yet, so nothing is saved over it.
            _configUnreadable = true;
            return;
        }

        _configTries = 0;
        _configDebounce.Interval = ConfigDebounceMs;
        if (loaded == null)
        {
            _configUnreadable = true;
            Log.Write($"Config error: {error}");
            _osd.ShowMessage(Glyphs.Warning, "config.json has an error, keeping the previous settings");
            return;
        }

        ApplyConfig(loaded, "Settings reloaded");
    }

    /// <summary>Makes new settings take effect, whether from the file or the settings window.</summary>
    private void ApplyConfig(AppConfig config, string done)
    {
        // A launcher that is the same stays the same object: its card, and a
        // menu or window opened from it, hold on to the groups in it. One
        // that is different is drawn again if its card is open.
        bool sameLauncher = ConfigStore.Text(config.Launcher) == ConfigStore.Text(_config.Launcher);
        if (sameLauncher)
            config.Launcher = _config.Launcher;
        _config = config;
        _configUnreadable = false;
        if (!sameLauncher && _cards.Current is LauncherCard open)
            open.Redraw?.Invoke();
        ApplyKeepAwake();
        _updater.Enabled = _config.AutoUpdate;
        ApplyHookSettings();
        ApplyPanelSettings();
        string? hotkeyProblem = ApplyHotkeys();
        RefreshTray();

        if (hotkeyProblem != null)
            _osd.ShowMessage(Glyphs.Warning, hotkeyProblem);
        else
            _osd.ShowMessage(Glyphs.Check, done);
    }

    private static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string;
        }
        catch
        {
            return false;
        }
    }

    private static void SetAutostart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
                key.SetValue(RunValueName, $"\"{Environment.ProcessPath}\"");
            else
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Error("Changing autostart", ex);
        }
    }

    private void OnSystemAppearanceChanged(object? sender, EventArgs e)
    {
        // This also arrives when a bar takes or frees its strip, so the bars
        // must not be made again here: only recoloured, and looked over at
        // their next tick in case the screens changed.
        _panel.LightTaskbar = IsLightTaskbar();
        _bars.SetLight(_panel.LightTaskbar);
        _bars.RebuildSoon();
        Restart(_audioDebounce);
    }

    // After a night asleep the reading is hours old, and the next scheduled
    // update could be most of a quarter of an hour away.
    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            _weather.RefreshNow();
    }

    // .NET remembers the time zone it first saw until told to look again. This
    // also comes each time Windows sets the clock right, so the forecast, whose
    // hours are in the old zone, is only fetched when the zone did change.
    private void OnTimeChanged(object? sender, EventArgs e)
    {
        string before = TimeZoneInfo.Local.Id;
        TimeZoneInfo.ClearCachedData();
        if (TimeZoneInfo.Local.Id != before)
            _weather.RefreshNow();
    }

    private static void Restart(System.Windows.Forms.Timer timer)
    {
        timer.Stop();
        timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemAppearanceChanged;
            SystemEvents.DisplaySettingsChanged -= OnSystemAppearanceChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;

            _selfUpdate.Dispose();
            _updater.Dispose();
            _media.Dispose();
            _cards.Dispose();
            _watcher.Dispose();
            _hook.Dispose();
            _weather.Dispose();
            _panel.Dispose();
            _bars.Dispose();
            _layout.Dispose();
            foreach (var hotkey in _hotkeys)
                Native.UnregisterHotKey(_hwnd, hotkey.Id);

            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _icon?.Dispose();
            _boldFont?.Dispose();
            _audioDebounce.Dispose();
            _configDebounce.Dispose();
            _mixerWait.Dispose();
            _mixerPlace.Dispose();
            _statusWatch.Dispose();
            _meters.Dispose();
            _mixerProcess?.Dispose();
            _audio.Dispose();
            _osd.Dispose();
            _cheatSheet.Dispose();
            _controls?.Dispose();
            _window.DestroyHandle();
        }

        base.Dispose(disposing);
    }
}
