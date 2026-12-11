using System.Drawing.Imaging;

namespace TaskbarKit;

/// <summary>
/// A monitor as the bars see it. <see cref="Name"/> is where it is from the
/// main one, the monitor with the Windows taskbar: "main", "left", "right",
/// "above", "below", and "left 2" for a second one on the same side. That is
/// what config.json calls it, because the names Windows gives displays are
/// numbers that change with drivers and cables.
/// </summary>
internal sealed record MonitorInfo(string Name, Rectangle Bounds, bool Main, bool HasTaskbar, float DpiScale);

internal static class Monitors
{
    public const string MainName = "main";

    /// <summary>Every monitor, the main one first, then the others by name.</summary>
    public static MonitorInfo[] List()
    {
        var screens = Screen.AllScreens;
        if (screens.Length == 0)
            return [];

        var handles = screens.Select(HandleOf).ToArray();
        var withTaskbar = new HashSet<nint>();
        foreach (nint taskbar in TaskbarLayout.FindTaskbars())
            withTaskbar.Add(Native.MonitorFromWindow(taskbar, Native.MONITOR_DEFAULTTONEAREST));

        // The main monitor is the one Windows' own taskbar is on.
        nint mainTaskbar = Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        nint mainHandle = mainTaskbar != 0 ? Native.MonitorFromWindow(mainTaskbar, Native.MONITOR_DEFAULTTONEAREST) : 0;
        int main = Array.IndexOf(handles, mainHandle);
        if (main < 0)
            main = Math.Max(0, Array.FindIndex(screens, s => s.Primary));

        var centre = Centre(screens[main].Bounds);
        var found = new List<MonitorInfo> { Describe(MainName, main) };

        // The others are named by direction, the nearest one on a side first.
        var sides = new List<(string Side, long Distance, int Index)>();
        for (int i = 0; i < screens.Length; i++)
        {
            if (i == main)
                continue;

            var at = Centre(screens[i].Bounds);
            long dx = at.X - centre.X;
            long dy = at.Y - centre.Y;
            string side = Math.Abs(dx) >= Math.Abs(dy) ? (dx < 0 ? "left" : "right") : (dy < 0 ? "above" : "below");
            sides.Add((side, dx * dx + dy * dy, i));
        }

        foreach (var group in sides.GroupBy(s => s.Side).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            int place = 0;
            foreach (var (side, _, index) in group.OrderBy(s => s.Distance).ThenBy(s => s.Index))
                found.Add(Describe(place++ == 0 ? side : $"{side} {place}", index));
        }

        return found.ToArray();

        MonitorInfo Describe(string name, int index)
        {
            float dpi = Native.GetDpiForMonitor(handles[index], Native.MDT_EFFECTIVE_DPI, out uint x, out _) == 0 ? x / 96f : 1f;
            return new MonitorInfo(name, screens[index].Bounds, index == main, withTaskbar.Contains(handles[index]), dpi);
        }
    }

    private static nint HandleOf(Screen screen)
    {
        var centre = Centre(screen.Bounds);
        return Native.MonitorFromPoint(new Native.POINT { X = centre.X, Y = centre.Y }, Native.MONITOR_DEFAULTTONEAREST);
    }

    private static Point Centre(Rectangle box) => new(box.Left + box.Width / 2, box.Top + box.Height / 2);
}

/// <summary>A bar that is on screen, for the mouse watcher: its window, where it is, and where its parts are.</summary>
internal sealed record BarSpot(nint Window, Rectangle Bounds, PanelHotspots? Hotspots);

/// <summary>
/// TaskbarKit's own bars: on each monitor that has no Windows taskbar, a strip
/// the height of the taskbar on the same edge, holding the panel's parts. Each
/// monitor chooses which parts it shows.
///
/// A bar is registered with Windows as an app bar, the documented way for a
/// program to keep a strip of the screen. Windows then treats it as it treats
/// its own taskbar: maximised and snapped windows stop at it, and nothing in
/// Explorer is touched.
///
/// The bars cost nothing while nothing changes. They have no timer of their
/// own beyond one that fires as the minute turns; everything else rides on
/// the status read the app already does once a second (<see cref="Tick"/>),
/// and a bar is only drawn again when what it shows is different.
///
/// Everything here runs on the UI thread, except <see cref="Spots"/> and
/// <see cref="PostHover"/>, which the mouse watcher's thread uses.
/// </summary>
internal sealed class SideBars : IDisposable
{
    private const int WM_APPBAR = Native.WM_APP + 30;

    // The taskbar's height where there is no taskbar to measure, in DIPs.
    private const float DefaultHeightDips = 48f;

    private static readonly Color DarkBar = Color.FromArgb(0x1c, 0x1c, 0x1c);
    private static readonly Color DarkLine = Color.FromArgb(0x30, 0x30, 0x30);
    private static readonly Color LightBar = Color.FromArgb(0xee, 0xee, 0xee);
    private static readonly Color LightLine = Color.FromArgb(0xd6, 0xd6, 0xd6);
    private static readonly uint TaskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");

    private readonly nint _target;
    private readonly uint _hoverMessage;
    private readonly List<Bar> _bars = new();
    private readonly System.Windows.Forms.Timer _minuteTimer = new();
    private SideBarsConfig _config = new();
    private float _scale = 1f;
    private bool _light;
    private WeatherSnapshot? _weather;
    private PanelStatus _status = PanelStatus.None;
    private int _signature;
    private long _minute;
    private bool _rebuildWanted;
    private int _hoverKey;
    private nint _taskbar;
    private int _otherTaskbars;
    private int _ticks;

    // Places where a bar couldn't be made. They are not tried again until the
    // screens or the settings change, so a failure can't repeat every second.
    private readonly HashSet<BarPlace> _failed = new();
    private volatile BarSpot[] _spots = [];

    // Only touched on the mouse watcher's thread.
    private int _postedHover;

    /// <param name="target">The window that gets <paramref name="hoverMessage"/>, on the UI thread.</param>
    /// <param name="hoverMessage">Posted by <see cref="PostHover"/>; its wParam goes to <see cref="SetHover"/>.</param>
    public SideBars(nint target, uint hoverMessage)
    {
        _target = target;
        _hoverMessage = hoverMessage;
        _minuteTimer.Tick += (_, _) =>
        {
            RedrawAll();
            ArmMinuteTimer();
        };
    }

    /// <summary>Raised when a bar is right-clicked.</summary>
    public event Action? MenuRequested;

    /// <summary>The bars on screen now. Swapped whole, so any thread can read it.</summary>
    public BarSpot[] Spots => _spots;

    /// <summary>True when a bar that is on screen shows the system meter.</summary>
    public bool ShowsMeters => Shows(c => c.ShowMeters, onScreen: true);

    public bool WantsMeters => Shows(c => c.ShowMeters, onScreen: false);
    public bool WantsVolume => Shows(c => c.ShowVolume, onScreen: false);
    public bool WantsMedia => Shows(c => c.ShowMedia, onScreen: false);

    private bool Shows(Func<MonitorBarConfig, bool> part, bool onScreen)
    {
        foreach (var bar in _bars)
        {
            if (part(bar.Config) && !(onScreen && bar.Covered))
                return true;
        }

        return false;
    }

    public PanelStatus Status
    {
        set
        {
            if (Equals(_status, value))
                return;

            _status = value;
            RedrawAll();
        }
    }

    public WeatherSnapshot? Weather
    {
        set
        {
            _weather = value;
            RedrawAll();
        }
    }

    /// <summary>Takes new settings: which monitors get a bar, what each shows, the size and the colours.</summary>
    public void Configure(SideBarsConfig config, float scale, bool light)
    {
        _config = config;
        _scale = scale;
        _light = light;
        _failed.Clear();
        Rebuild();
    }

    /// <summary>The taskbar turned light or dark: the bars follow.</summary>
    public void SetLight(bool light)
    {
        if (light == _light)
            return;

        _light = light;
        RedrawAll();
    }

    /// <summary>Looks again, now, for full-screen windows over the bars. The mouse watcher asks when the app in front changes.</summary>
    public void CheckCovers()
    {
        bool changed = false;
        foreach (var bar in _bars)
            changed |= bar.CheckCover();
        if (changed)
            Publish();
    }

    /// <summary>Where the parts of one bar are, or null when that bar isn't on screen.</summary>
    public PanelHotspots? HotspotsOf(int surface)
    {
        foreach (var bar in _bars)
        {
            if (bar.Surface == surface)
                return bar.Covered ? null : bar.Hotspots;
        }

        return null;
    }

    /// <summary>
    /// Called once a second with the status read. Notices monitors and
    /// taskbars coming and going, a full-screen window covering a bar, and
    /// the minute turning if the timer for that was late.
    /// </summary>
    public void Tick()
    {
        if (!_config.Enabled && _bars.Count == 0)
            return;

        try
        {
            // A place that failed is only tried again once the screens or
            // the taskbars have changed, not for every nudge to look again.
            bool changed = Signature(searchAll: _ticks++ % 3 == 0) != _signature;
            if (changed)
                _failed.Clear();
            if (changed || _rebuildWanted)
                Rebuild();

            CheckCovers();

            if (DateTime.Now.Ticks / TimeSpan.TicksPerMinute != _minute)
                RedrawAll();
        }
        catch (Exception ex)
        {
            Log.Error("Side bars", ex);
        }
    }

    /// <summary>The monitors or the taskbars may have changed: look again on the next tick.</summary>
    public void RebuildSoon() => _rebuildWanted = true;

    // What decides where bars go, boiled down to a number that is cheap to
    // work out every second: the taskbars Windows has, which edge the main
    // one is on, and the screens. Finding a window by its class walks every
    // window on the desktop, so the main taskbar is remembered for as long
    // as it exists, and the other taskbars are only looked for with
    // <paramref name="searchAll"/>.
    private int Signature(bool searchAll = true)
    {
        if (_taskbar == 0 || !Native.IsWindow(_taskbar))
            _taskbar = Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);

        Native.RECT bar = default;
        bool top = false;
        if (_taskbar != 0 && Native.GetWindowRect(_taskbar, out bar))
            top = IsOnTopEdge(_taskbar, bar);

        if (searchAll)
        {
            int others = 0;
            nint next = 0;
            while ((next = Native.FindWindowExW(0, next, "Shell_SecondaryTrayWnd", null)) != 0)
                others = HashCode.Combine(others, next);
            _otherTaskbars = others;
        }

        return HashCode.Combine(
            _taskbar, bar.Bottom - bar.Top, bar.Right - bar.Left, top, _otherTaskbars,
            Native.GetSystemMetrics(Native.SM_CMONITORS),
            HashCode.Combine(
                Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
                Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN)));
    }

    // A horizontal taskbar in the upper half of its monitor is on the top edge.
    private static bool IsOnTopEdge(nint taskbar, Native.RECT bar)
    {
        if (bar.Right - bar.Left <= bar.Bottom - bar.Top)
            return false;

        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        return Native.GetMonitorInfoW(Native.MonitorFromWindow(taskbar, Native.MONITOR_DEFAULTTONEAREST), ref info)
            && (bar.Top + bar.Bottom) / 2 < (info.rcMonitor.Top + info.rcMonitor.Bottom) / 2;
    }

    /// <summary>Puts a bar on every monitor that should have one, and takes away the rest.</summary>
    public void Rebuild()
    {
        _rebuildWanted = false;
        try
        {
            var wanted = Wanted();
            if (wanted == null)
                return; // Explorer is restarting; what is there stays until its taskbar is back.

            _signature = Signature();

            // A bar that is where it should be stays as it is, so windows on
            // its monitor are not moved about for a change somewhere else.
            for (int i = _bars.Count - 1; i >= 0; i--)
            {
                var bar = _bars[i];
                if (bar.Handle == 0 || !wanted.Any(w => w.Place == bar.Place))
                {
                    bar.Remove();
                    _bars.RemoveAt(i);
                }
            }

            foreach (var (place, config) in wanted)
            {
                if (_bars.FirstOrDefault(b => b.Place == place) is { } kept)
                {
                    kept.Config = config;
                    continue;
                }

                if (_failed.Contains(place))
                    continue;

                var bar = new Bar(this, place, config) { Hover = HoverFor(place.Surface) };
                if (bar.Create())
                    _bars.Add(bar);
                else
                    _failed.Add(place);
            }

            _bars.Sort((a, b) => a.Surface.CompareTo(b.Surface));
            RedrawAll();
            Publish();
            ArmMinuteTimer();
        }
        catch (Exception ex)
        {
            Log.Error("Placing the side bars", ex);
        }
    }

    /// <summary>Where one bar goes: its monitor, its number, which edge, and how tall.</summary>
    private sealed record BarPlace(string Monitor, int Surface, Rectangle Screen, bool Top, int Height, float DpiScale);

    private List<(BarPlace Place, MonitorBarConfig Config)>? Wanted()
    {
        var wanted = new List<(BarPlace, MonitorBarConfig)>();
        if (!_config.Enabled)
            return wanted;

        // The bars copy the Windows taskbar: the same edge, the same height.
        nint taskbar = Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        if (taskbar == 0 || !Native.GetWindowRect(taskbar, out var bar))
            return null;

        var monitors = Monitors.List();
        bool horizontal = bar.Right - bar.Left > bar.Bottom - bar.Top;
        bool top = IsOnTopEdge(taskbar, bar);
        float heightDips = horizontal ? (bar.Bottom - bar.Top) / (Native.GetDpiForWindow(taskbar) / 96f) : DefaultHeightDips;

        for (int i = 0; i < monitors.Length; i++)
        {
            var monitor = monitors[i];
            var config = _config.For(monitor.Name);
            if (monitor.Main || monitor.HasTaskbar || !config.Enabled)
                continue;

            int height = Math.Max(16, (int)MathF.Round(heightDips * monitor.DpiScale));
            wanted.Add((new BarPlace(monitor.Name, i, monitor.Bounds, top, height, monitor.DpiScale), config));
        }

        return wanted;
    }

    private void RedrawAll()
    {
        _minute = DateTime.Now.Ticks / TimeSpan.TicksPerMinute;
        bool changed = false;
        foreach (var bar in _bars)
            changed |= bar.Redraw();
        if (changed)
            Publish();
    }

    private void Publish()
    {
        var spots = new List<BarSpot>(_bars.Count);
        foreach (var bar in _bars)
        {
            if (!bar.Covered && bar.Handle != 0)
                spots.Add(new BarSpot(bar.Handle, bar.Bounds, bar.Hotspots));
        }

        _spots = spots.ToArray();
    }

    // Fires just as the minute turns, so the bars' clocks change with the taskbar's.
    private void ArmMinuteTimer()
    {
        _minuteTimer.Stop();
        if (_bars.Count == 0)
            return;

        var now = DateTime.Now;
        _minuteTimer.Interval = Math.Max(50, 60000 - (now.Second * 1000 + now.Millisecond) + 20);
        _minuteTimer.Start();
    }

    /// <summary>
    /// Tells the bars which part the cursor is on. Called on the mouse
    /// watcher's thread, so it only posts, and only when the answer changes.
    /// </summary>
    public void PostHover(PanelSpot spot)
    {
        int key = spot.Surface == 0 || spot.IsNone ? 0 : (spot.Surface << 8) | (int)spot.Part;
        if (key == _postedHover)
            return;

        _postedHover = key;
        Native.PostMessageW(_target, _hoverMessage, (nuint)key, 0);
    }

    /// <summary>Lights the part the cursor is on. <paramref name="key"/> is what <see cref="PostHover"/> posted.</summary>
    public void SetHover(int key)
    {
        _hoverKey = key;
        bool changed = false;
        foreach (var bar in _bars)
        {
            var part = HoverFor(bar.Surface);
            if (part != bar.Hover)
            {
                bar.Hover = part;
                changed |= bar.Redraw();
            }
        }

        if (changed)
            Publish();
    }

    private PanelPart HoverFor(int surface) => surface == _hoverKey >> 8 ? (PanelPart)(_hoverKey & 0xff) : PanelPart.None;

    private void RemoveAll()
    {
        foreach (var bar in _bars)
            bar.Remove();
        _bars.Clear();
        _spots = [];
    }

    public void Dispose()
    {
        _minuteTimer.Dispose();
        RemoveAll();
    }

    /// <summary>One bar: the window, its place with Windows, and its picture.</summary>
    private sealed class Bar : NativeWindow
    {
        private readonly SideBars _owner;
        private bool _registered;
        private bool _drawn;
        private PanelContent? _shown;
        private (Rectangle Bounds, float Scale, bool Light, string Align) _shownKey;
        private bool _loggedPushFailure;

        // What the last look at the bar's contents was made from. While none
        // of it has changed there is nothing to work out, let alone draw.
        private PanelStatus? _seenStatus;
        private WeatherSnapshot? _seenWeather;
        private MonitorBarConfig? _seenConfig;
        private PanelPart _seenHover;
        private long _seenMinute;

        public Bar(SideBars owner, BarPlace place, MonitorBarConfig config)
        {
            _owner = owner;
            Place = place;
            Config = config;
            Surface = place.Surface;
        }

        public BarPlace Place { get; }
        public MonitorBarConfig Config { get; set; }
        public int Surface { get; }
        public Rectangle Bounds { get; private set; }
        public PanelPart Hover { get; set; }
        public PanelHotspots? Hotspots { get; private set; }

        /// <summary>True while a full-screen window is over this bar's monitor, and the bar is behind it.</summary>
        public bool Covered { get; private set; }

        public bool Create()
        {
            try
            {
                CreateHandle(new CreateParams
                {
                    Caption = "TaskbarKit bar",
                    Style = Native.WS_POPUP,
                    ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST,
                    X = Place.Screen.Left,
                    Y = Place.Top ? Place.Screen.Top : Place.Screen.Bottom - Place.Height,
                    Width = Place.Screen.Width,
                    Height = Place.Height,
                });

                Register();
                Reserve();

                // Behind a full-screen window from the start, if one is there.
                CheckCover();
                Redraw();
                Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"Making the bar for the {Place.Monitor} monitor", ex);
                Remove();
                return false;
            }
        }

        public void Remove()
        {
            if (Handle != 0)
            {
                // Always, registered or not as far as this app knows: giving
                // back a strip that was never taken does nothing.
                var data = Data();
                Native.SHAppBarMessage(Native.ABM_REMOVE, ref data);
                _registered = false;
                DestroyHandle();
            }

            _drawn = false;
            Hotspots = null;
        }

        private Native.APPBARDATA Data() => new()
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.APPBARDATA>(),
            hWnd = Handle,
            uCallbackMessage = WM_APPBAR,
        };

        private void Register()
        {
            // Windows refuses a window it already has as an app bar, which is
            // what happens when Explorer announces its taskbar again without
            // having restarted. That must not be taken for "not registered".
            var data = Data();
            bool accepted = Native.SHAppBarMessage(Native.ABM_NEW, ref data) != 0;
            if (!accepted && !_registered)
                Log.Write($"Windows wouldn't register the bar for the {Place.Monitor} monitor; it shows, but windows can overlap it");
            _registered |= accepted;
        }

        /// <summary>
        /// Asks Windows for the strip. Windows may shift it to clear another
        /// app bar on the same edge; the bar goes wherever it says. With
        /// <paramref name="onlyIfMoved"/>, nothing is claimed again unless the
        /// answer differs from where the bar already is.
        /// </summary>
        private void Reserve(bool onlyIfMoved = false)
        {
            var strip = new Rectangle(
                Place.Screen.Left, Place.Top ? Place.Screen.Top : Place.Screen.Bottom - Place.Height,
                Place.Screen.Width, Place.Height);

            if (_registered)
            {
                var data = Data();
                data.uEdge = Place.Top ? Native.ABE_TOP : Native.ABE_BOTTOM;
                data.rc = new Native.RECT { Left = strip.Left, Top = strip.Top, Right = strip.Right, Bottom = strip.Bottom };
                Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref data);

                // Windows moves the near edge; the bar keeps its own height from there.
                if (Place.Top)
                    data.rc.Bottom = data.rc.Top + Place.Height;
                else
                    data.rc.Top = data.rc.Bottom - Place.Height;

                strip = Rectangle.FromLTRB(data.rc.Left, data.rc.Top, data.rc.Right, data.rc.Bottom);
                if (onlyIfMoved && strip == Bounds)
                    return;

                Native.SHAppBarMessage(Native.ABM_SETPOS, ref data);
                strip = Rectangle.FromLTRB(data.rc.Left, data.rc.Top, data.rc.Right, data.rc.Bottom);
            }

            if (strip.Width < 1 || strip.Height < 1)
                return;

            Bounds = strip;
        }

        /// <summary>
        /// Looks for a full-screen window over this monitor, and puts the bar
        /// behind it or back on top. Returns true when that changed.
        /// </summary>
        public bool CheckCover()
        {
            bool covered = IsUnderFullScreen();
            if (covered == Covered)
                return false;

            Covered = covered;
            Native.SetWindowPos(Handle, covered ? Native.HWND_BOTTOM : Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            if (!covered)
                Redraw();
            return true;
        }

        // A frameless window that reaches every edge of the monitor is full
        // screen. It is looked for in two places: the window in front, and
        // the one showing just inside the bar, which finds a video left
        // playing full screen here while the work goes on elsewhere.
        private bool IsUnderFullScreen()
        {
            if (Bounds.IsEmpty)
                return false;

            if (FillsMonitor(Native.GetForegroundWindow()))
                return true;

            var probe = new Native.POINT
            {
                X = Bounds.Left + Bounds.Width / 2,
                Y = Place.Top ? Bounds.Bottom + 2 : Bounds.Top - 3,
            };
            nint window = Native.WindowFromPoint(probe);
            nint root = window == 0 ? 0 : Native.GetAncestor(window, Native.GA_ROOT);
            return FillsMonitor(root == 0 ? window : root);
        }

        private bool FillsMonitor(nint window)
        {
            if (window == 0 || window == Handle || !Native.GetWindowRect(window, out var r))
                return false;

            var screen = Place.Screen;
            if (r.Left > screen.Left || r.Top > screen.Top || r.Right < screen.Right || r.Bottom < screen.Bottom)
                return false;

            // A maximised window reaches every edge too, for a moment while
            // the bar is new and Windows hasn't moved it yet, or for good if
            // Windows refused the bar its strip. It keeps its frame.
            long style = Native.GetWindowLongPtrW(window, Native.GWL_STYLE);
            if ((style & Native.WS_CAPTION) == Native.WS_CAPTION || (style & Native.WS_THICKFRAME) != 0)
                return false;

            return !MouseHook.IsDesktop(window);
        }

        /// <summary>Draws the bar if what it shows has changed. Returns true when it did.</summary>
        public bool Redraw()
        {
            if (Handle == 0 || Covered || Bounds.IsEmpty)
                return false;

            try
            {
                var config = Config;
                var status = _owner._status;
                long minute = DateTime.Now.Ticks / TimeSpan.TicksPerMinute;
                var wantedKey = (Bounds, Place.DpiScale * _owner._scale, _owner._light, _shownKey.Align);

                // The usual call: the app's status was read again and nothing
                // this bar shows is any different.
                if (_drawn && ReferenceEquals(config, _seenConfig) && ReferenceEquals(_owner._weather, _seenWeather)
                    && Hover == _seenHover && minute == _seenMinute && wantedKey == _shownKey && SameParts(status, _seenStatus, config))
                {
                    return false;
                }

                _seenConfig = config;
                _seenWeather = _owner._weather;
                _seenHover = Hover;
                _seenMinute = minute;
                _seenStatus = status;

                status = status with
                {
                    AudioGlyph = config.ShowVolume ? status.AudioGlyph : null,
                    Volume = config.ShowVolume ? status.Volume : null,
                    Meters = config.ShowMeters ? status.Meters : null,
                    Media = config.ShowMedia ? status.Media : null,
                };

                var content = PanelContent.Create(DateTime.Now, config.ShowWeather ? _owner._weather : null, status, Hover, config.ShowClock);
                var key = (Bounds, Place.DpiScale * _owner._scale, _owner._light, (config.Align ?? "").Trim().ToLowerInvariant());
                if (_drawn && key == _shownKey && content.Equals(_shown))
                    return false;

                Draw(content, key.Item2, key.Item3, key.Item4);
                _shown = content;
                _shownKey = key;
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"Drawing the bar on the {Place.Monitor} monitor", ex);
                return false;
            }
        }

        // True when the parts this bar shows read the same in both.
        private static bool SameParts(PanelStatus now, PanelStatus? before, MonitorBarConfig config)
        {
            if (before == null || now.MicMuted != before.MicMuted)
                return false;
            if (ReferenceEquals(now, before))
                return true;

            return (!config.ShowVolume || (now.AudioGlyph == before.AudioGlyph && now.Volume == before.Volume))
                && (!config.ShowMeters || Equals(now.Meters, before.Meters))
                && (!config.ShowMedia || Equals(now.Media, before.Media));
        }

        private void Draw(PanelContent content, float scale, bool light, string align)
        {
            int edge = Math.Max(2, (int)MathF.Round(5f * Place.DpiScale));
            int room = Bounds.Width - 2 * edge;

            // A narrow monitor may not hold everything asked for. Parts are
            // then left out, the least needed first, until what is left fits.
            Bitmap panel;
            PanelSpan[] spans;
            for (int dropped = 0; ; dropped++)
            {
                panel = PanelRenderer.Render(content, Bounds.Height, scale, light, out spans);
                if (panel.Width <= room || dropped >= 4)
                    break;

                panel.Dispose();
                content = dropped switch
                {
                    0 => content with { Status = content.Status with { Media = null } },
                    1 => content with { Status = content.Status with { Meters = null } },
                    2 => content with { Status = content.Status with { AudioGlyph = null, Volume = null } },
                    _ => content with { Weather = null },
                };
            }

            using (panel)
            {
                int x = align switch
                {
                    "left" => edge,
                    "center" or "centre" or "middle" => (Bounds.Width - panel.Width) / 2,
                    _ => Bounds.Width - edge - panel.Width,
                };
                x = Math.Max(0, x);

                using var frame = new Bitmap(Bounds.Width, Bounds.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(light ? LightBar : DarkBar);

                    // A hairline on the edge that faces the screen, as the taskbar has.
                    using var line = new SolidBrush(light ? LightLine : DarkLine);
                    g.FillRectangle(line, 0, Place.Top ? Bounds.Height - 1 : 0, Bounds.Width, 1);
                    g.DrawImageUnscaled(panel, x, 0);
                }

                _drawn = true;
                if (!Layered.Push(Handle, frame, Bounds.Left, Bounds.Top) && !_loggedPushFailure)
                {
                    _loggedPushFailure = true;
                    Log.Write($"UpdateLayeredWindow failed for the bar on the {Place.Monitor} monitor (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
                }

                var panelBounds = new Native.RECT
                {
                    Left = Bounds.Left + x,
                    Top = Bounds.Top,
                    Right = Bounds.Left + x + Math.Min(panel.Width, Bounds.Width - x),
                    Bottom = Bounds.Bottom,
                };
                Hotspots = PanelHotspots.Make(panelBounds, spans, Surface);
            }
        }

        protected override void WndProc(ref Message m)
        {
            try
            {
                if (m.Msg == WM_APPBAR)
                {
                    switch ((int)m.WParam)
                    {
                        case Native.ABN_POSCHANGED:
                            // Another app bar, or the taskbar, came, went or moved.
                            // If the screens themselves changed, this bar's place
                            // may be gone; the rebuild decides, not this.
                            if (_owner._rebuildWanted || _owner.Signature() != _owner._signature)
                            {
                                _owner.RebuildSoon();
                                break;
                            }

                            var before = Bounds;
                            Reserve(onlyIfMoved: true);
                            if (Bounds != before)
                            {
                                Redraw();
                                _owner.Publish();
                            }
                            break;

                        case Native.ABN_FULLSCREENAPP:
                            // Windows says a full-screen app came or went on this
                            // monitor. What is really there decides; this only
                            // saves waiting for the next tick to look.
                            if (CheckCover())
                                _owner.Publish();
                            break;
                    }

                    return;
                }

                if (m.Msg == (int)TaskbarCreated && TaskbarCreated != 0)
                {
                    // Explorer restarted and has forgotten every app bar.
                    Register();
                    Reserve();
                    Redraw();
                    _owner.Publish();
                    _owner.RebuildSoon();
                    return;
                }

                switch (m.Msg)
                {
                    // Windows asks app bars to pass these two on.
                    case Native.WM_ACTIVATE when _registered:
                    {
                        var data = Data();
                        Native.SHAppBarMessage(Native.ABM_ACTIVATE, ref data);
                        break;
                    }

                    // Only for a real move or resize. Each redraw and each trip
                    // behind a full-screen window raises this message too, and
                    // the call waits on Explorer.
                    case Native.WM_WINDOWPOSCHANGED when _registered && HasMoved(m.LParam):
                    {
                        var data = Data();
                        Native.SHAppBarMessage(Native.ABM_WINDOWPOSCHANGED, ref data);
                        break;
                    }

                    // Nothing but this app takes a bar down.
                    case Native.WM_CLOSE:
                        return;

                    case Native.WM_DISPLAYCHANGE:
                    case Native.WM_DPICHANGED:
                        _owner.RebuildSoon();
                        break;

                    case Native.WM_RBUTTONUP:
                        _owner.MenuRequested?.Invoke();
                        return;
                }
            }
            catch (Exception ex)
            {
                Log.Error($"The bar on the {Place.Monitor} monitor", ex);
            }

            base.WndProc(ref m);
        }

        // WINDOWPOS: two handles, four ints, then the flags.
        private static bool HasMoved(nint windowPos)
        {
            const int FlagsOffset = 2 * 8 + 4 * 4;
            uint flags = (uint)System.Runtime.InteropServices.Marshal.ReadInt32(windowPos, FlagsOffset);
            return (flags & (Native.SWP_NOMOVE | Native.SWP_NOSIZE)) != (Native.SWP_NOMOVE | Native.SWP_NOSIZE);
        }
    }
}
