namespace TaskbarKit;

/// <summary>
/// Where the panel and each of its parts are on screen, in pixels. A part's
/// rectangle reaches halfway to its neighbours, so there is no dead space
/// between two parts. A button on a part's tile is a part of its own, listed
/// before the tile so that it is found first. Made afresh whenever the panel
/// moves or changes.
/// <see cref="Surface"/> says which panel it is: 0 for the one on the main
/// taskbar, and otherwise the number of the monitor it is on, whether that
/// is on a Windows taskbar there or on a bar of TaskbarKit's own.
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
    /// Turns the drawn parts into screen rectangles. The renderer has already
    /// widened each one to the middle of the gap on either side.
    /// </summary>
    public static PanelHotspots Make(Native.RECT bounds, PanelSpan[] spans, int surface = 0)
    {
        var parts = new (PanelPart, Rectangle)[spans.Length];
        int width = bounds.Right - bounds.Left;
        for (int i = 0; i < spans.Length; i++)
        {
            int from = Math.Clamp((int)MathF.Round(spans[i].Left), 0, width);
            int to = Math.Clamp((int)MathF.Round(spans[i].Right), from, width);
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
    public static bool Push(nint handle, Bitmap bitmap, int left, int top, byte alpha = 255)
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
            var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = Native.AC_SRC_ALPHA };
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

    /// <summary>Changes how see-through the whole window is, keeping the picture it has.</summary>
    public static void SetAlpha(nint handle, byte alpha)
    {
        var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = Native.AC_SRC_ALPHA };
        Native.UpdateLayeredWindow(handle, 0, 0, 0, 0, 0, 0, ref blend, Native.ULW_ALPHA);
    }
}

/// <summary>
/// Does what <see cref="Layered.Push"/> does for a window that gets a new
/// picture every second, keeping what Windows needs for it from one to the
/// next. Making that anew each time cost more than half as much as drawing.
/// </summary>
internal sealed unsafe class LayeredPixels : IDisposable
{
    private nint _dc;
    private nint _section;
    private nint _previous;
    private nint _bits;
    private Size _size;

    /// <summary>Hands the bitmap to the window and positions it. False when Windows refused.</summary>
    public bool Push(nint handle, Bitmap bitmap, int left, int top, byte alpha)
    {
        if (_size != bitmap.Size && !Make(bitmap.Size))
            return Layered.Push(handle, bitmap, left, top, alpha);

        // Windows wants the colours multiplied by their opacity, which GDI+
        // does on the way into memory it is given.
        Native.GdiFlush();
        var into = new System.Drawing.Imaging.BitmapData
        {
            Width = _size.Width,
            Height = _size.Height,
            Stride = _size.Width * 4,
            PixelFormat = System.Drawing.Imaging.PixelFormat.Format32bppPArgb,
            Scan0 = _bits,
        };
        bitmap.LockBits(new Rectangle(Point.Empty, _size),
            System.Drawing.Imaging.ImageLockMode.ReadOnly | System.Drawing.Imaging.ImageLockMode.UserInputBuffer,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb, into);
        bitmap.UnlockBits(into);

        var size = new Native.SIZE { cx = _size.Width, cy = _size.Height };
        var source = new Native.POINT();
        var destination = new Native.POINT { X = left, Y = top };
        var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = alpha, AlphaFormat = Native.AC_SRC_ALPHA };
        return Native.UpdateLayeredWindow(handle, 0, ref destination, ref size, _dc, ref source, 0, ref blend, Native.ULW_ALPHA);
    }

    /// <summary>The colour at a point of what was last handed over, for --self-test.</summary>
    internal int At(int x, int y) => ((int*)_bits)[y * _size.Width + x];

    internal bool Make(Size size)
    {
        Dispose();
        var header = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(Native.BITMAPINFOHEADER),
            biWidth = size.Width,
            biHeight = -size.Height, // from the top down
            biPlanes = 1,
            biBitCount = 32,
        };
        _dc = Native.CreateCompatibleDC(0);
        if (_dc != 0)
            _section = Native.CreateDIBSection(_dc, ref header, 0, out _bits, 0, 0);
        if (_section == 0)
        {
            Dispose();
            return false;
        }

        _previous = Native.SelectObject(_dc, _section);
        _size = size;
        return true;
    }

    public void Dispose()
    {
        if (_previous != 0)
            Native.SelectObject(_dc, _previous);
        if (_section != 0)
            Native.DeleteObject(_section);
        if (_dc != 0)
            Native.DeleteDC(_dc);
        _dc = _section = _previous = _bits = 0;
        _size = Size.Empty;
    }
}

/// <summary>Which end of its free space a panel sits against.</summary>
internal enum PanelFlush
{
    Right,
    Left,
    Centre,
}

/// <summary>Draws a panel that fits the room it has, leaving parts out when it must.</summary>
internal static class PanelFit
{
    /// <summary>
    /// First the quieter words of each part go. Then whole parts are left
    /// out, the least needed first, until what is left fits: what's playing, the meters, the volume, the weather, then the launcher.
    /// <paramref name="fits"/> is false when even the last of them is too wide.
    /// </summary>
    /// <param name="memory">What fitted last time, for a panel drawn again and again. Without it every size is tried.</param>
    public static Bitmap Render(PanelContent content, int height, float scale, bool light, int room, out PanelSpan[] spans, out bool fits, Memory? memory = null)
    {
        // The meters' figures change every second, and what they are given
        // room for doesn't. With nothing else changed the same parts fit.
        var shape = memory == null ? null : ShapeOf(content);
        int known = memory != null && memory.Room == room && memory.Height == height && memory.Scale == scale && shape!.Equals(memory.Shape) ? memory.Step : 0;

        int step = 0;
        while (step < known)
            content = Without(content, step++);

        while (true)
        {
            var panel = PanelRenderer.Render(content, height, scale, light, out spans);
            fits = panel.Width <= room;

            // Leaving out a part that isn't shown changes nothing, so those steps are skipped.
            PanelContent? smaller = null;
            int next = step;
            while (!fits && next < Steps && smaller == null)
            {
                var candidate = Without(content, next++);
                if (!candidate.Equals(content))
                    smaller = candidate;
            }

            if (smaller == null)
            {
                if (memory != null)
                    (memory.Shape, memory.Room, memory.Height, memory.Scale, memory.Step) = (shape, room, height, scale, step);
                return panel;
            }

            panel.Dispose();
            content = smaller;
            step = next;
        }
    }

    private const int Steps = 6;

    private static PanelContent Without(PanelContent content, int step) => step switch
    {
        0 => content with { Brief = true },
        1 => content with { Status = content.Status with { Media = null } },
        2 => content with { Status = content.Status with { Meters = null } },
        3 => content with { Status = content.Status with { AudioGlyph = null, Volume = null } },
        4 => content with { Weather = null },
        _ => content with { Status = content.Status with { Launcher = false } },
    };

    private static PanelContent ShapeOf(PanelContent content) => content with
    {
        Hover = PanelPart.None,
        Status = content.Status.Meters is { } meters ? content.Status with { Meters = meters with { Cpu = 0, Memory = 0 } } : content.Status,
    };

    /// <summary>What one panel last came down to, and what for.</summary>
    internal sealed class Memory
    {
        public PanelContent? Shape;
        public int Room;
        public int Height;
        public float Scale;
        public int Step;
    }
}

/// <summary>
/// The display-only panels drawn over the Windows taskbars. The one on the
/// main taskbar sits just left of the tray, and some of its parts can sit in
/// a second window at the taskbar's left end while that end is empty. Each
/// taskbar Windows shows on another monitor gets a panel too, in the empty
/// space beside its buttons, with the parts picked for that monitor. What
/// they look like is PanelRenderer's business; this class owns the windows.
///
/// A panel is a separate window owned by its taskbar. Windows keeps an owned
/// window above its owner, so the panel follows the taskbar in front of and
/// behind other windows. It nearly always does: KeepAbove puts right the
/// times it doesn't. The window ignores the mouse entirely, so clicks and
/// scrolling reach the taskbar underneath as if the panel were not there.
///
/// Being owned by an Explorer window has two consequences, both handled in
/// Tick. A panel is destroyed whenever its taskbar is (an Explorer restart),
/// so it is rebuilt when the taskbar comes back. And Windows ties together the
/// input handling of an owner and the windows it owns, so the panels live on a
/// thread of their own that does nothing but paint and can never keep a
/// taskbar waiting.
///
/// The main taskbar's tray is a window whose edge can be read for nothing. A
/// taskbar on another monitor has no such thing: where its buttons end is
/// only known by reading them through UI Automation, which is slow. So that
/// is done on a pool thread, and only when Windows says a window opened,
/// closed or changed monitor, which is when the buttons move.
/// </summary>
internal sealed class TaskbarPanel : IDisposable
{
    // Most of the time nothing about the taskbar changes, and the thread only
    // wakes this often. The mouse watcher says at once when something may
    // have covered or uncovered it (LookSoon).
    private const uint TickMs = 250;

    // For a second after that, and after the panel has moved or hidden, it
    // wakes more often: a game that has come to the front can take a moment
    // to fill the screen, and a taskbar that hides itself slides. A tick that
    // changes nothing costs a few window lookups and no drawing.
    private const uint LivelyTickMs = 50;
    private const long LivelyMs = 1000;

    // The panels on other monitors are looked at this often meanwhile.
    private const long LivelySideMs = 100;

    private const uint WM_PANEL_REFRESH = Native.WM_APP + 20;
    private const uint WM_PANEL_LOOK = Native.WM_APP + 21;
    private const nuint RefreshMain = 1;
    private const nuint RefreshSides = 2;
    private const float GapDips = 8f;

    // The panels on other monitors are looked at once a second, not at every
    // tick. Asking what is at a point on screen, which is how a panel finds
    // out it is covered, is most of what a look costs (about 30 millionths
    // of a second each), and nothing here has to be quick: a changed status,
    // a lit part, the minute turning and a reading of the buttons falling
    // due each bring a look of their own.
    private const long SideTickMs = 1000;

    // How often the other monitors' taskbars are looked for. Finding windows
    // by class walks every window on the desktop.
    private const long FindSidesMs = 2000;

    // A button takes a moment to appear and the rest to make room, so the
    // buttons are read a little after Windows reports a change, and once more
    // after that. Once a minute they are read anyway, in case a change came
    // with no report; not while a full-screen app is in front.
    private const long ScanSettleMs = 400;
    private const long ScanAgainMs = 1500;
    private const long ScanSafetyMs = 60000;

    // How often a panel checks that its taskbar still owns it, and how long
    // it waits before trying again for a window the taskbar wouldn't own.
    private const long OwnerCheckMs = 1000;
    private const long OwnerRetryMs = 2000;

    // A panel fades in as it appears, over this long, with the thread
    // waking this often meanwhile. It goes at once: what hides it is
    // usually a game coming to the front.
    private const long FadeMs = 140;
    private const uint FadeTickMs = 15;

    // How often the panels on screen are checked for having gone under their
    // taskbar, at a tick that happens anyway. A little less than the tick of
    // a hidden panel, so that every one of those counts.
    private const long StackCheckMs = 200;

    // How often a panel whose taskbar is raised looks for it to come down.
    private const long RaisedCheckMs = 100;
    private const long HurryMs = 250;

    /// <summary>
    /// The number of the panel at the main taskbar's left end, where a panel
    /// on another monitor has its monitor's place in the list.
    /// </summary>
    public const int LeadSurface = 99;

    // How long before a taskbar whose buttons couldn't be read is read again.
    private const long LeadRescanMs = 5000;

    private const int WantsVolume = 1;
    private const int WantsMeters = 2;
    private const int WantsMedia = 4;
    private const int WantsAny = 8;

    private sealed class PanelWindow : NativeWindow
    {
    }

    /// <summary>
    /// Where a panel hangs: the free space it may use, which end of that it
    /// sits against, the taskbar's height, and a point to test for cover.
    /// With <see cref="Fit"/> the panel must stay inside the space, leaving
    /// parts out if need be; without, it is drawn whole and hidden if it
    /// would reach the left end.
    /// </summary>
    private readonly record struct Anchor(int Left, int Right, PanelFlush Flush, int Top, int Height, float DpiScale, Native.POINT Probe, bool Fit);

    /// <summary>One panel: the main taskbar's, or one on another monitor's taskbar.</summary>
    private sealed class Slot
    {
        /// <summary>0 for the main taskbar; otherwise the monitor's place in <see cref="Monitors.List"/>.</summary>
        public int Surface;

        /// <summary>The taskbar this panel belongs on. Only set for other monitors.</summary>
        public nint Home;

        /// <summary>What this monitor shows. Null for the main taskbar, which has its own settings.</summary>
        public MonitorBarConfig? Config;

        /// <summary>True for the panel at the main taskbar's left end.</summary>
        public bool Lead;

        /// <summary>The taskbar that owns the window now.</summary>
        public nint Taskbar;
        public PanelWindow? Window;
        public long OwnerCheckedAt;
        public long CreateAfter;
        public bool Unowned;

        /// <summary>
        /// True while the taskbar is raised above ordinary windows, for Start
        /// or search, and has let go of the panel or can't be given one.
        /// </summary>
        public bool Adrift;

        /// <summary>True when the last look found the panel under its taskbar.</summary>
        public bool Under;

        /// <summary>When the panel began to fade in, or 0, and how solid it is now.</summary>
        public long FadeFrom;
        public byte Alpha = 255;
        public Bitmap? Frame;
        public readonly LayeredPixels Pixels = new();
        public readonly PanelFit.Memory Fitted = new();
        public bool Fits = true;
        public PanelContent? Shown;
        public PanelSpan[] Spans = [];
        public (int Height, float Scale, bool Light, int Room) FrameKey;
        public long Minute = -1;
        public Native.RECT Bounds;
        public Native.RECT Bar;
        public bool Visible;
        public bool Stale = true;
        public PanelHotspots? Hotspots;

        // The free space worked out last time, and what it was worked out from.
        public Native.RECT[]? SpanFrom;
        public Native.RECT SpanBar;
        public string? SpanAlign;
        public (int Left, int Right, PanelFlush Flush) Span;
    }

    /// <summary>Hears from Windows when a window opens, closes or moves to another monitor.</summary>
    private sealed class ShellWatch : NativeWindow
    {
        private const int HSHELL_WINDOWCREATED = 1;
        private const int HSHELL_WINDOWDESTROYED = 2;
        private const int HSHELL_WINDOWREPLACED = 13;
        private const int HSHELL_MONITORCHANGED = 16;

        private static readonly uint ShellHook = Native.RegisterWindowMessageW("SHELLHOOK");
        private readonly Action _changed;

        public ShellWatch(Action changed) => _changed = changed;

        public bool Start()
        {
            CreateHandle(new CreateParams
            {
                Caption = "TaskbarKit shell watch",
                Style = Native.WS_POPUP,
                ExStyle = Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
            });
            return ShellHook != 0 && Native.RegisterShellHookWindow(Handle);
        }

        public void Stop()
        {
            if (Handle == 0)
                return;

            Native.DeregisterShellHookWindow(Handle);
            DestroyHandle();
        }

        protected override void WndProc(ref Message m)
        {
            if (ShellHook != 0 && m.Msg == (int)ShellHook)
            {
                // Most of what arrives is windows being activated and retitled,
                // which moves no button.
                switch ((int)m.WParam & 0x7fff)
                {
                    case HSHELL_WINDOWCREATED:
                    case HSHELL_WINDOWDESTROYED:
                    case HSHELL_WINDOWREPLACED:
                    case HSHELL_MONITORCHANGED:
                        _changed();
                        break;
                }

                return;
            }

            base.WndProc(ref m);
        }
    }

    private Thread? _thread;
    private uint _threadId;
    private volatile bool _enabled;
    private volatile bool _otherTaskbars = true;
    private volatile bool _lightTaskbar;
    private volatile float _scale = 1f;
    private volatile WeatherSnapshot? _weather;
    private volatile PanelStatus _status = PanelStatus.None;
    private volatile PanelStatus _sideStatus = PanelStatus.None;
    private volatile SideBarsConfig _sideConfig = new();
    private volatile PanelHotspots? _hotspots;
    private volatile PanelHotspots[] _sideHotspots = [];
    private volatile bool _showing;
    private volatile bool _sideShowsMeters;
    private volatile int _sideWants;
    private volatile int _hover;
    private volatile PanelParts _leadParts;

    // Set from any thread: the settings for the other monitors changed.
    private volatile bool _sidesChanged = true;

    // Where the buttons are on each of the other taskbars, as last read.
    // Swapped whole by the pool thread that reads them.
    private volatile Dictionary<nint, Native.RECT[]> _rooms = new();
    private int _scanning;

    // The fields below are only touched on the panel thread.
    private readonly Slot _main = new();
    private readonly Slot _lead = new() { Surface = LeadSurface, Lead = true };
    private bool _leadDue = true;
    private long _leadRescanAt;
    private long _leadRescanMs = LeadRescanMs;

    // Whether the main taskbar's buttons are worth reading: there is something
    // to put at its left end, and the taskbar is showing.
    private bool _leadScan;
    private bool _leadHasContent;
    private bool _watchTried;
    private List<Slot> _sides = new();
    private ShellWatch? _shellWatch;
    private nuint _timer;
    private uint _timerMs;
    private long _sidesTickedAt;
    private long _stackCheckedAt;

    // The main taskbar's tray, and the taskbar it was found on.
    private nint _tray;
    private nint _trayTaskbar;
    private bool _hurry;
    private bool _fading;
    private long _livelyUntil;
    private long _sidesMinute;
    private bool _sidesStale;
    private bool _sidesResolved;
    private long _sidesFoundAt;

    // How many taskbars the last look found on other monitors, with or without a panel.
    private long _sidesSeen;
    private bool _sidesUnplaced;
    private long _scanDueAt;
    private long _scanAgainAt;
    private bool _scanIsRoutine;
    private bool _loggedPushFailure;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            _sidesChanged = true;
            RequestRefresh();
        }
    }

    /// <summary>Whether the taskbars Windows shows on other monitors get a panel too.</summary>
    public bool OtherTaskbars
    {
        get => _otherTaskbars;
        set
        {
            if (_otherTaskbars != value)
            {
                _otherTaskbars = value;
                _sidesChanged = true;
                RequestRefresh(RefreshSides);
            }
        }
    }

    /// <summary>
    /// The parts that go to the main taskbar's left end while it is empty.
    /// They are shown beside the tray with the rest whenever it isn't.
    /// </summary>
    public PanelParts LeftParts
    {
        get => _leadParts;
        set
        {
            // The red microphone leads the panel, so it goes left when everything else has.
            const PanelParts movable = PanelParts.All & ~PanelParts.Mic;
            value = (value & movable) == movable ? PanelParts.All : value & movable;
            if (_leadParts != value)
            {
                _leadParts = value;
                RequestRefresh(RefreshMain);
            }
        }
    }

    /// <summary>What each of the other monitors shows.</summary>
    public SideBarsConfig SideConfig
    {
        set
        {
            _sideConfig = value;
            _sidesChanged = true;
            RequestRefresh(RefreshSides);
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
    /// Where the parts of the main taskbar's panel are on screen right now,
    /// or null while it is hidden. Read from any thread.
    /// </summary>
    public PanelHotspots? Hotspots => _hotspots;

    /// <summary>
    /// The same for the other panels that are on screen: those on the other
    /// monitors' taskbars, and the one at the main taskbar's left end. Read
    /// from any thread.
    /// </summary>
    public PanelHotspots[] SideHotspots => _sideHotspots;

    /// <summary>Where the parts of one of those panels are, or null when it isn't on screen.</summary>
    public PanelHotspots? HotspotsOf(int surface)
    {
        foreach (var spots in _sideHotspots)
        {
            if (spots.Surface == surface)
                return spots;
        }

        return null;
    }

    /// <summary>The part under the cursor, which is drawn lit. Set from any thread.</summary>
    public void SetHover(PanelSpot spot)
    {
        int key = spot.IsNone ? 0 : (spot.Surface << 8) | (int)spot.Part;
        if (_hover != key)
        {
            _hover = key;
            RequestRefresh();
        }
    }

    /// <summary>
    /// True while either of the main taskbar's panels is on screen. False when
    /// they are turned off, or hidden because something covers the taskbar.
    /// Read from any thread.
    /// </summary>
    public bool Showing => _showing;

    /// <summary>True while a panel on another monitor's taskbar is on screen and shows the system meter.</summary>
    public bool SideShowsMeters => _sideShowsMeters;

    public bool SideWantsVolume => (_sideWants & WantsVolume) != 0;
    public bool SideWantsMeters => (_sideWants & WantsMeters) != 0;
    public bool SideWantsMedia => (_sideWants & WantsMedia) != 0;

    /// <summary>Indicators shown next to the clock on the main taskbar, such as a muted microphone.</summary>
    public PanelStatus Status
    {
        get => _status;
        set
        {
            if (!Equals(_status, value))
            {
                _status = value;
                RequestRefresh(RefreshMain);
            }
        }
    }

    /// <summary>
    /// The same for the other monitors, with every part in it; each panel
    /// takes what its monitor shows. Nothing is done unless a part that one
    /// of them shows is different.
    /// </summary>
    public PanelStatus SideStatus
    {
        set
        {
            var before = _sideStatus;
            _sideStatus = value;
            int wants = _sideWants;
            if (wants == 0 || ReferenceEquals(before, value))
                return;

            if (before.MicMuted != value.MicMuted || before.Launcher != value.Launcher
                || ((wants & WantsVolume) != 0 && before.CanSwap != value.CanSwap)
                || ((wants & WantsVolume) != 0 && (before.AudioGlyph != value.AudioGlyph || before.Volume != value.Volume))
                || ((wants & WantsMeters) != 0 && !Equals(before.Meters, value.Meters))
                || ((wants & WantsMedia) != 0 && !Equals(before.Media, value.Media)))
            {
                RequestRefresh(RefreshSides);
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

    /// <summary>
    /// Has the panel look now, and closely for a moment, whether its taskbar
    /// is still showing. Nothing is drawn unless it has to be. From any thread.
    /// </summary>
    public void LookSoon()
    {
        if (_threadId != 0)
            Native.PostThreadMessageW(_threadId, WM_PANEL_LOOK, 0, 0);
    }

    private void RequestRefresh(nuint which = RefreshMain | RefreshSides)
    {
        if (_threadId != 0)
            Native.PostThreadMessageW(_threadId, WM_PANEL_REFRESH, which, 0);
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
            if (msg.hwnd == 0 && (msg.message == Native.WM_TIMER || msg.message == WM_PANEL_REFRESH || msg.message == WM_PANEL_LOOK))
            {
                if (msg.message == WM_PANEL_LOOK)
                    _livelyUntil = Environment.TickCount64 + LivelyMs;

                if (msg.message == WM_PANEL_REFRESH)
                {
                    if ((msg.wParam & RefreshMain) != 0)
                    {
                        _main.Stale = true;
                        _lead.Stale = true;
                        _leadDue = true;
                    }

                    if ((msg.wParam & RefreshSides) != 0)
                        _sidesStale = true;
                }

                try
                {
                    Tick();
                }
                catch (Exception ex)
                {
                    Log.Error("Taskbar panel", ex);
                }

                SetTickInterval(_fading ? FadeTickMs : Environment.TickCount64 < _livelyUntil ? LivelyTickMs : TickMs);
            }
            else
            {
                Native.TranslateMessage(in msg);
                Native.DispatchMessageW(in msg);
            }
        }

        Native.KillTimer(0, _timer);
        Discard(_main);
        Discard(_lead);
        ClearSides();
        StopShellWatch();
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
            : _main.Taskbar != 0 && Native.IsWindow(_main.Taskbar) ? _main.Taskbar
            : Native.FindWindowExW(0, 0, "Shell_TrayWnd", null);
        long now = Environment.TickCount64;
        if (_fading)
        {
            bool fading = FadeStep(_main, now) | FadeStep(_lead, now);
            foreach (var slot in _sides)
                fading |= FadeStep(slot, now);
            _fading = fading;
        }

        long minute = DateTime.Now.Ticks / TimeSpan.TicksPerMinute;
        bool sidesDue = _sidesStale || _sidesChanged || minute != _sidesMinute || now - _sidesTickedAt >= SideTickMs
            || (_scanDueAt != 0 && now >= _scanDueAt);

        // The panel at the left end is looked at with the other monitors',
        // once a second, and whenever the main one comes or goes: what
        // covers one end of the taskbar covers the other. It goes first,
        // because the main panel shows its parts whenever it can't.
        bool mainWas = _main.Visible;
        sidesDue |= _hurry && now - _sidesTickedAt >= HurryMs;
        sidesDue |= now < _livelyUntil && now - _sidesTickedAt >= LivelySideMs;
        bool leadDue = _leadDue || sidesDue;
        if (leadDue)
            TickLead(taskbar);
        TickSlot(_main, taskbar);
        if (!leadDue && _main.Visible != mainWas)
        {
            TickLead(taskbar);
            if (_main.Stale)
                TickSlot(_main, taskbar);
        }

        _showing = _main.Visible || _lead.Visible;
        if (!ReferenceEquals(_hotspots, _main.Hotspots))
            _hotspots = _main.Hotspots;

        // Under a full-screen app, or with nothing to show at the left end,
        // the main taskbar is not read at all. It is read as soon as that changes.
        // One exception: a main taskbar that has never been read is read
        // once even so. Otherwise an app started during a game knows nothing
        // of the left end when Start is opened over the game, where the
        // taskbar can't be read, and the parts turn up beside the tray.
        bool leadScan = _leadParts != PanelParts.None && taskbar != 0 && _leadHasContent
            && (_main.Visible || _lead.Visible || !_rooms.ContainsKey(taskbar));
        if (leadScan && !_leadScan)
            ButtonsMayHaveMoved();
        _leadScan = leadScan;

        if (sidesDue)
        {
            _sidesTickedAt = now;
            _sidesMinute = minute;
            TickSides(now);
        }

        // Once a second was the pace of this until 2026-12-23, and up to two
        // for a side panel, with the panel missing meanwhile.
        if (now - _stackCheckedAt >= StackCheckMs)
        {
            _stackCheckedAt = now;
            KeepAbove(_main);
            KeepAbove(_lead);
            foreach (var slot in _sides)
                KeepAbove(slot);
        }

        // A panel waiting for its taskbar to come down is looked at sooner
        // than once a second, so it is back as Start closes.
        bool hurry = _lead.Adrift;
        foreach (var slot in _sides)
            hurry |= slot.Adrift;
        _hurry = hurry;

        UpdateWatch(now);
    }

    private void TickLead(nint taskbar)
    {
        _leadDue = false;
        bool was = _lead.Visible;
        var before = _lead.Hotspots;
        _leadHasContent = _leadParts != PanelParts.None && taskbar != 0 && !ContentFor(_lead, DateTime.Now).IsEmpty;
        TickSlot(_lead, _leadParts != PanelParts.None ? taskbar : 0);

        // The main panel takes these parts back, or gives them up.
        if (_lead.Visible != was)
            _main.Stale = true;
        if (!ReferenceEquals(before, _lead.Hotspots))
            PublishSides();
    }

    /// <summary>
    /// The buttons are only watched and read for taskbars with a panel that
    /// has to keep clear of them: those on other monitors, and the main one
    /// while parts are wanted at its left end.
    /// </summary>
    private void UpdateWatch(long now)
    {
        bool wanted = _enabled && (_sides.Count > 0 || _leadScan);
        if (!wanted)
        {
            if (_shellWatch != null)
                StopShellWatch();
            _watchTried = false;
            _scanDueAt = 0;
            return;
        }

        if (_shellWatch == null && !_watchTried)
        {
            _watchTried = true;
            StartShellWatch();
        }

        if (_scanDueAt == 0)
        {
            // Now, and again shortly: a taskbar that has only just appeared,
            // after Explorer restarts, may still be filling in.
            _scanDueAt = now;
            _scanAgainAt = now + 2 * ScanAgainMs;
            _scanIsRoutine = false;
        }

        if (now >= _scanDueAt)
            StartScan(now);
    }

    private void TickSlot(Slot slot, nint taskbar)
    {
        if (taskbar == 0)
        {
            // Turned off, or Explorer is restarting and there is no taskbar yet.
            DestroyWindow(slot);
            return;
        }

        // The taskbar taking the panel down with it shows up as a lost handle.
        if (slot.Window != null && (slot.Window.Handle == 0 || taskbar != slot.Taskbar))
            DestroyWindow(slot);

        // The panel is above its taskbar only because the taskbar owns it.
        // Windows gives a panel no owner when it is made while the taskbar
        // is raised above ordinary windows, as it is while Start is open,
        // and such a panel sits under the taskbar for good. So a panel
        // without its owner is made again, and that is tried every couple
        // of seconds until the taskbar takes it.
        //
        // A panel the taskbar already owns goes up with it when Windows
        // raises the taskbar, and comes down with it (seen on 2026-12-13:
        // the panel was in band 6 beside its taskbar, and owned again
        // after). Up there its owner can't be read, which looks the same
        // as having none. So while the taskbar is raised the panel is left
        // as it is, and only if the taskbar comes down without it is it
        // made again. Before that day it was thrown away at the first
        // look and tried for every 2 seconds, so the panels went as Start
        // or search opened and were gone for up to 2 seconds after.
        long now = Environment.TickCount64;
        if (slot.Window != null && now - slot.OwnerCheckedAt >= (slot.Adrift ? RaisedCheckMs : OwnerCheckMs))
        {
            slot.OwnerCheckedAt = now;
            nint owner = Native.GetWindow(slot.Window.Handle, Native.GW_OWNER);
            if (owner == taskbar)
            {
                slot.Adrift = false;
            }
            else if (IsRaised(taskbar, out _))
            {
                // Every opening of Start comes through here, so it isn't logged.
                slot.Adrift = true;
            }
            else
            {
                if (slot.Adrift)
                    Log.Write("The taskbar is down again without its panel; making the panel again");
                slot.Adrift = false;
                DestroyWindow(slot);
            }
        }

        if (slot.Window == null)
        {
            if (IsRaised(taskbar, out uint raised))
            {
                // Looked at again at the next tick, which costs one call.
                if (!slot.Adrift)
                {
                    slot.Adrift = true;
                    Log.Write($"A taskbar is raised above ordinary windows (band {raised}), as while Start is open; its panel waits until it comes down");
                }

                return;
            }

            if (slot.Adrift)
            {
                slot.Adrift = false;
                slot.CreateAfter = 0;
                Log.Write("The taskbar is down again; making its panel");
            }

            if (now < slot.CreateAfter)
                return;

            if (!CreateWindow(slot, taskbar))
            {
                slot.CreateAfter = now + OwnerRetryMs;
                return;
            }

            slot.OwnerCheckedAt = now;
        }

        nint handle = slot.Window!.Handle;

        // Nothing is drawn while the taskbar is covered, so hours under a
        // full-screen game cost a few window lookups per tick and no more.
        if (!TryGetAnchor(slot, taskbar, out var anchor) || !IsTaskbarShowingAt(taskbar, anchor.Probe))
        {
            Hide(slot);
            return;
        }

        bool redrawn = UpdateFrame(slot, anchor);
        if (slot.Frame == null || !slot.Fits)
        {
            Hide(slot);
            return;
        }

        // The panel is as wide as what it shows. Against the right end of its
        // space, a longer day name or a third temperature digit grows it leftwards.
        int width = slot.Frame.Width;
        int left = anchor.Flush switch
        {
            PanelFlush.Left => anchor.Left,
            PanelFlush.Centre => (anchor.Left + anchor.Right - width) / 2,
            _ => anchor.Right - width,
        };
        var bounds = new Native.RECT
        {
            Left = left,
            Top = anchor.Top,
            Right = left + width,
            Bottom = anchor.Top + anchor.Height,
        };

        if (!anchor.Fit && bounds.Left <= anchor.Left)
        {
            Hide(slot);
            return;
        }

        if (!slot.Visible)
        {
            // It comes in from nothing; FadeStep takes it the rest of the way.
            slot.FadeFrom = Environment.TickCount64;
            slot.Alpha = 0;
            _fading = true;
        }

        if (redrawn || !slot.Visible || !SameRect(bounds, slot.Bounds))
        {
            Push(slot, handle, slot.Frame, bounds.Left, bounds.Top, slot.Alpha);
            if (bounds.Top != slot.Bounds.Top && slot.Visible)
                _livelyUntil = Environment.TickCount64 + LivelyMs;
            slot.Bounds = bounds;
            slot.Hotspots = PanelHotspots.Make(bounds, slot.Spans, slot.Surface);
        }

        if (!slot.Visible)
        {
            // While it was hidden Windows may have put the taskbar over it,
            // and it would come up where nobody can see it.
            KeepAbove(slot, showing: true);
            Native.ShowWindow(handle, Native.SW_SHOWNOACTIVATE);
            slot.Visible = true;
        }
    }

    /// <summary>
    /// Puts a panel that is on screen, or about to be, back above its taskbar
    /// if it has gone under it: owned and still under was seen on 2026-12-14,
    /// with the panel reported as showing but hidden behind the taskbar.
    /// A panel its taskbar doesn't own is TickSlot's business, and so is one
    /// whose taskbar is raised, whose owner can't be read. One that is hidden
    /// is left alone, wherever it is, and so is the main taskbar's while all
    /// its parts are at the left end and it is a single clear pixel wide.
    /// </summary>
    private static void KeepAbove(Slot slot, bool showing = false)
    {
        if (!(slot.Visible || showing) || slot.Window is not { Handle: not 0 } window || slot.Shown is not { IsEmpty: false }
            || Native.GetWindow(window.Handle, Native.GW_OWNER) != slot.Taskbar)
        {
            return;
        }

        if (IsAbove(window.Handle, slot.Taskbar))
        {
            slot.Under = false;
            return;
        }

        // Under its taskbar with something else over both, such as a game that
        // has just gone full screen: lifting it would put it over the game.
        var middle = new Native.POINT { X = (slot.Bounds.Left + slot.Bounds.Right) / 2, Y = (slot.Bounds.Top + slot.Bounds.Bottom) / 2 };
        if (!IsTaskbarShowingAt(slot.Taskbar, middle))
            return;

        // Moving it back to the top is enough.
        Native.SetWindowPos(window.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

        // Once each time it happens: a panel that won't come up is tried
        // again at every look, and the log is not told of each.
        if (slot.Under)
            return;

        slot.Under = true;
        string which = slot.Lead ? "The panel at the main taskbar's left end"
            : slot.Surface == 0 ? "The main taskbar's panel"
            : $"The panel on monitor {slot.Surface}";
        Log.Write($"{which} had gone under its taskbar{(showing ? " while hidden" : "")}; moved it back on top");
    }

    /// <summary>Makes a panel that is fading in a little more solid. True while it has further to go.</summary>
    private static bool FadeStep(Slot slot, long now)
    {
        if (slot.FadeFrom == 0)
            return false;

        if (!slot.Visible || slot.Window is not { Handle: not 0 } window)
        {
            slot.FadeFrom = 0;
            slot.Alpha = 255;
            return false;
        }

        double t = Math.Min(1.0, (now - slot.FadeFrom) / (double)FadeMs);
        slot.Alpha = (byte)Math.Round(255 * (1 - (1 - t) * (1 - t)));
        Layered.SetAlpha(window.Handle, slot.Alpha);
        if (t < 1.0)
            return true;

        slot.FadeFrom = 0;
        return false;
    }

    private static void Hide(Slot slot)
    {
        slot.FadeFrom = 0;
        slot.Alpha = 255;
        slot.Hotspots = null;
        if (slot.Visible && slot.Window is { Handle: not 0 } window)
            Native.ShowWindow(window.Handle, Native.SW_HIDE);
        slot.Visible = false;
    }

    /// <summary>
    /// Makes sure the picture matches the present minute, weather and size.
    /// Returns true when it had to be drawn again.
    /// </summary>
    private bool UpdateFrame(Slot slot, Anchor anchor)
    {
        DateTime now = DateTime.Now;
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        int room = anchor.Fit ? anchor.Right - anchor.Left : 0;
        (int Height, float Scale, bool Light, int Room) key = (anchor.Height, anchor.DpiScale * _scale, _lightTaskbar, room);

        // The common tick: same minute, nothing reported as changed.
        if (slot.Frame != null && !slot.Stale && minute == slot.Minute && key == slot.FrameKey)
            return false;

        slot.Stale = false;
        slot.Minute = minute;

        var content = ContentFor(slot, now);
        if (slot.Frame != null && key == slot.FrameKey && content.Equals(slot.Shown))
            return false;

        if (slot.Lead && content.IsEmpty)
        {
            // None of the parts wanted at the left end is turned on.
            slot.Frame?.Dispose();
            slot.Frame = null;
            slot.Shown = content;
            slot.FrameKey = key;
            return false;
        }

        // Parts the left end has no room for are left out there, and are not
        // put beside the tray instead, where they would cover the buttons.
        // Only when nothing at all fits does the whole panel go there.
        bool fits = true;
        var frame = anchor.Fit
            ? PanelFit.Render(content, key.Height, key.Scale, key.Light, room, out slot.Spans, out fits, slot.Fitted)
            : PanelRenderer.Render(content, key.Height, key.Scale, key.Light, out slot.Spans);
        if (slot.Lead && slot.Spans.Length == 0)
            fits = false;

        slot.Frame?.Dispose();
        slot.Frame = frame;
        slot.Fits = fits;
        slot.FrameKey = key;
        slot.Shown = content;
        return true;
    }

    private PanelContent ContentFor(Slot slot, DateTime now)
    {
        int hover = _hover;
        var lit = hover >> 8 == slot.Surface ? (PanelPart)(hover & 0xff) : PanelPart.None;
        if (slot.Config is not { } config)
        {
            var whole = PanelContent.Create(now, _weather, _status, lit);
            var lead = _leadParts;
            if (slot.Lead)
                return whole.Keep(lead);

            // What is at the left end is not shown twice.
            return _lead.Visible ? whole.Keep(PanelParts.All & ~lead) : whole;
        }

        var status = _sideStatus;
        status = status with
        {
            Launcher = config.ShowLauncher && status.Launcher,
            AudioGlyph = config.ShowVolume ? status.AudioGlyph : null,
            Volume = config.ShowVolume ? status.Volume : null,
            Meters = config.ShowMeters ? status.Meters : null,
            Media = config.ShowMedia ? status.Media : null,
        };
        return PanelContent.Create(now, config.ShowWeather ? _weather : null, status, lit, config.ShowClock);
    }

    private static bool CreateWindow(Slot slot, nint taskbar)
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

        bool owned = Native.GetWindow(window.Handle, Native.GW_OWNER) == taskbar;
        if (owned != !slot.Unowned)
        {
            slot.Unowned = !owned;
            Log.Write(owned
                ? "The taskbar took its panel back"
                : "A taskbar wouldn't take its panel (Windows has it above ordinary windows, as while Start is open); trying again until it does");
        }

        if (!owned)
        {
            window.DestroyHandle();
            return false;
        }

        slot.Window = window;
        slot.Taskbar = taskbar;
        slot.Visible = false;
        slot.Stale = true;
        return true;
    }

    /// <summary>
    /// True when the window is above the taskbar in the stacking order. Both
    /// are always-on-top windows, so walking up from the taskbar only passes
    /// the few other always-on-top windows above it.
    /// </summary>
    private static bool IsAbove(nint window, nint taskbar)
    {
        nint above = taskbar;
        for (int steps = 0; steps < 512; steps++)
        {
            above = Native.GetWindow(above, Native.GW_HWNDPREV);
            if (above == 0)
                return false;
            if (above == window)
                return true;
        }

        // Too far to tell; leave it be rather than move it every second.
        return true;
    }

    private static bool _noBands;

    /// <summary>
    /// True while Windows has the taskbar above ordinary windows, as it does
    /// while Start or search is open on its monitor. It then owns no window
    /// of ours, and reports nothing through UI Automation.
    /// </summary>
    private static bool IsRaised(nint taskbar, out uint band)
    {
        band = Native.ZBID_DESKTOP;
        if (_noBands)
            return false;

        try
        {
            return Native.GetWindowBand(taskbar, out band) && band != Native.ZBID_DESKTOP;
        }
        catch (EntryPointNotFoundException)
        {
            _noBands = true;
            return false;
        }
    }

    private static void DestroyWindow(Slot slot)
    {
        slot.Hotspots = null;
        if (slot.Window != null)
        {
            if (slot.Window.Handle != 0)
                slot.Window.DestroyHandle();
            slot.Window = null;
        }

        slot.Taskbar = 0;
        slot.Visible = false;
        slot.Under = false;
    }

    private static void Discard(Slot slot)
    {
        DestroyWindow(slot);
        slot.Frame?.Dispose();
        slot.Frame = null;
        slot.Pixels.Dispose();
    }

    private bool TryGetAnchor(Slot slot, nint taskbar, out Anchor anchor) =>
        slot.Lead ? TryGetLeadAnchor(slot, taskbar, out anchor)
        : slot.Config == null ? TryGetMainAnchor(taskbar, out anchor)
        : TryGetSideAnchor(slot, taskbar, out anchor);

    /// <summary>
    /// Where the panel at the main taskbar's left end goes: the empty stretch
    /// there, as the taskbar was last read. False when that end is taken.
    /// </summary>
    private bool TryGetLeadAnchor(Slot slot, nint taskbar, out Anchor anchor)
    {
        anchor = default;

        if (!Native.GetWindowRect(taskbar, out var bar))
            return false;

        if (!SameRect(bar, slot.Bar))
        {
            if (slot.Bar.Right != slot.Bar.Left)
                ButtonsMayHaveMoved();
            slot.Bar = bar;
        }

        if (bar.Right - bar.Left <= bar.Bottom - bar.Top)
            return false;

        if (!_rooms.TryGetValue(taskbar, out var occupied))
        {
            // Not read yet, or it couldn't be read: a taskbar gives nothing
            // away while Start is open on it. Asked for again, now and then,
            // and less and less often while it keeps failing.
            long now = Environment.TickCount64;
            if (_leadScan && now >= _leadRescanAt && (_scanDueAt == 0 || _scanIsRoutine))
            {
                _leadRescanAt = now + _leadRescanMs;
                _leadRescanMs = Math.Min(_leadRescanMs * 2, 60000);
                if (!MouseHook.IsFullScreenAppInFront())
                    ButtonsMayHaveMoved();
            }

            return false;
        }

        _leadRescanMs = LeadRescanMs;
        float dpiScale = Native.GetDpiForWindow(taskbar) / 96f;
        if (!ReferenceEquals(occupied, slot.SpanFrom) || !SameRect(bar, slot.SpanBar))
        {
            var (from, to) = LeadSpan(bar, occupied, dpiScale);
            slot.Span = (from, to, PanelFlush.Left);
            slot.SpanFrom = occupied;
            slot.SpanBar = bar;
        }

        var (left, right, _) = slot.Span;
        int inset = (int)MathF.Round(12f * dpiScale);
        if (right - left < 2 * inset)
            return false;

        var probe = new Native.POINT { X = left + inset, Y = (bar.Top + bar.Bottom) / 2 };
        anchor = new Anchor(left, right, PanelFlush.Left, bar.Top, bar.Bottom - bar.Top, dpiScale, probe, Fit: true);
        return true;
    }

    /// <summary>Where the main panel goes: full taskbar height, ending a small gap before the tray.</summary>
    private bool TryGetMainAnchor(nint taskbar, out Anchor anchor)
    {
        anchor = default;

        if (!Native.GetWindowRect(taskbar, out var bar))
            return false;

        // Only a horizontal taskbar (top or bottom edge) is handled so far.
        if (bar.Right - bar.Left <= bar.Bottom - bar.Top)
            return false;

        // Explorer keeps this classic tray window sized to the real tray, which
        // makes it a cheap way to follow the tray as icons come and go. It is
        // looked for again only when the one found last time is gone.
        Native.RECT trayRect = default;
        if (_tray == 0 || _trayTaskbar != taskbar || !Native.GetWindowRect(_tray, out trayRect))
        {
            _tray = Native.FindWindowExW(taskbar, 0, "TrayNotifyWnd", null);
            _trayTaskbar = taskbar;
            if (_tray == 0 || !Native.GetWindowRect(_tray, out trayRect))
                return false;
        }

        if (trayRect.Left <= bar.Left)
        {
            _tray = 0;
            return false;
        }

        float dpiScale = Native.GetDpiForWindow(taskbar) / 96f;
        int right = trayRect.Left - (int)MathF.Round(GapDips * dpiScale);

        // A point that is inside the panel whatever its width turns out to be.
        var probe = new Native.POINT { X = right - (int)MathF.Round(12f * dpiScale), Y = (bar.Top + bar.Bottom) / 2 };
        anchor = new Anchor(bar.Left, right, PanelFlush.Right, bar.Top, bar.Bottom - bar.Top, dpiScale, probe, Fit: false);
        return probe.X > bar.Left;
    }

    /// <summary>
    /// Where a panel goes on another monitor's taskbar: in the empty space
    /// beside the buttons, as that taskbar was last read.
    /// </summary>
    private bool TryGetSideAnchor(Slot slot, nint taskbar, out Anchor anchor)
    {
        anchor = default;

        if (!Native.GetWindowRect(taskbar, out var bar))
            return false;

        if (!SameRect(bar, slot.Bar))
        {
            // The taskbar moved or changed size: the monitors may have been
            // rearranged, and the buttons are certainly somewhere else.
            if (slot.Bar.Right != slot.Bar.Left)
            {
                _sidesChanged = true;
                ButtonsMayHaveMoved();
            }

            slot.Bar = bar;
        }

        if (bar.Right - bar.Left <= bar.Bottom - bar.Top)
            return false;

        if (!_rooms.TryGetValue(taskbar, out var occupied))
            return false;

        float dpiScale = Native.GetDpiForWindow(taskbar) / 96f;
        string? align = slot.Config?.Align;
        if (!ReferenceEquals(occupied, slot.SpanFrom) || !SameRect(bar, slot.SpanBar) || !ReferenceEquals(align, slot.SpanAlign))
        {
            slot.Span = FreeSpan(bar, occupied, dpiScale, align);
            slot.SpanFrom = occupied;
            slot.SpanBar = bar;
            slot.SpanAlign = align;
        }

        var (left, right, flush) = slot.Span;
        int inset = (int)MathF.Round(12f * dpiScale);
        if (right - left < 2 * inset)
            return false;

        // A point that is inside the panel whatever its width turns out to be.
        int x = flush switch
        {
            PanelFlush.Left => left + inset,
            PanelFlush.Centre => (left + right) / 2,
            _ => right - inset,
        };
        var probe = new Native.POINT { X = x, Y = (bar.Top + bar.Bottom) / 2 };
        anchor = new Anchor(left, right, flush, bar.Top, bar.Bottom - bar.Top, dpiScale, probe, Fit: true);
        return true;
    }

    /// <summary>
    /// The stretch of a taskbar a panel may use, and which end of it the
    /// panel sits against. <paramref name="occupied"/> is everything on the
    /// taskbar: Start, the buttons, the clock.
    ///
    /// "left" and anything unrecognised: the taskbar's left end when that is
    /// free, as it is with the icons in the middle, and otherwise beside the
    /// clock. "right": just left of the clock. "center": the middle of the
    /// widest gap.
    /// </summary>
    internal static (int Left, int Right, PanelFlush Flush) FreeSpan(Native.RECT bar, Native.RECT[] occupied, float dpiScale, string? align)
    {
        var gaps = Gaps(bar, occupied, dpiScale, out bool hasTray);
        var atLeft = gaps[0];
        var byClock = hasTray ? gaps[^2] : gaps[^1];

        // The left end counts as free when a good stretch of it is, not when
        // a button happens to stop a little short of the edge.
        bool leftFree = atLeft.Right - atLeft.Left >= (bar.Right - bar.Left) / 8;

        switch ((align ?? "").Trim().ToLowerInvariant())
        {
            case "right":
                return (byClock.Left, byClock.Right, PanelFlush.Right);

            case "center" or "centre" or "middle":
                var widest = gaps[0];
                foreach (var candidate in gaps)
                {
                    if (candidate.Right - candidate.Left > widest.Right - widest.Left)
                        widest = candidate;
                }

                return (widest.Left, widest.Right, PanelFlush.Centre);

            default:
                return leftFree
                    ? (atLeft.Left, atLeft.Right, PanelFlush.Left)
                    : (byClock.Left, byClock.Right, PanelFlush.Right);
        }
    }

    /// <summary>
    /// The empty stretch at a taskbar's left end, or an empty span when there
    /// is none worth having. With the icons in the middle it runs from the
    /// edge to Start, or from the Widgets button to Start where that button
    /// is shown: the first good gap that begins in the taskbar's left quarter.
    /// It has to end before the taskbar's middle, as it does where the icons
    /// are centred and so lie across the middle. With the icons at the left
    /// and few of them, the stretch after the last button begins in the left
    /// quarter too, but runs on to the clock or to the Widgets button beside
    /// it: a panel there would move with every window that opens.
    /// </summary>
    internal static (int Left, int Right) LeadSpan(Native.RECT bar, Native.RECT[] occupied, float dpiScale)
    {
        int width = bar.Right - bar.Left;
        int middle = bar.Left + width / 2;
        foreach (var gap in Gaps(bar, occupied, dpiScale, out _))
        {
            if (gap.Left > bar.Left + width / 4)
                break;
            if (gap.Right - gap.Left >= width / 8 && gap.Right <= middle)
                return gap;
        }

        return (0, 0);
    }

    /// <summary>
    /// The empty stretches of a taskbar, left to right: before the first
    /// thing on it, between each two, and after the last. A stretch can be
    /// empty or backwards where things are close together.
    /// <paramref name="hasTray"/> says the last thing reaches the right end,
    /// which makes it the clock.
    /// </summary>
    private static List<(int Left, int Right)> Gaps(Native.RECT bar, Native.RECT[] occupied, float dpiScale, out bool hasTray)
    {
        int gap = (int)MathF.Round(GapDips * dpiScale);

        // Things closer together than this are one group, such as a row of buttons.
        int join = (int)MathF.Round(16f * dpiScale);

        var sorted = new List<Native.RECT>(occupied.Length);
        foreach (var r in occupied)
        {
            if (r.Right > bar.Left && r.Left < bar.Right)
                sorted.Add(r);
        }

        sorted.Sort((a, b) => a.Left.CompareTo(b.Left));

        var groups = new List<(int Left, int Right)>();
        foreach (var r in sorted)
        {
            int from = Math.Max(r.Left, bar.Left);
            int to = Math.Min(r.Right, bar.Right);
            if (groups.Count > 0 && from <= groups[^1].Right + join)
                groups[^1] = (groups[^1].Left, Math.Max(groups[^1].Right, to));
            else
                groups.Add((from, to));
        }

        // The gaps: before the first group, between each two, after the last.
        var gaps = new List<(int Left, int Right)>(groups.Count + 1);
        int start = bar.Left + gap;
        foreach (var group in groups)
        {
            gaps.Add((start, group.Left - gap));
            start = group.Right + gap;
        }

        gaps.Add((start, bar.Right - gap));

        // The last group is the clock when it reaches the taskbar's right end.
        hasTray = groups.Count > 0 && groups[^1].Right >= bar.Right - (int)MathF.Round(24f * dpiScale);
        return gaps;
    }

    private void TickSides(long now)
    {
        if (!_enabled || !_otherTaskbars)
        {
            _sidesChanged = false;
            _sidesStale = false;
            _sidesResolved = false;
            if (_sides.Count > 0)
                ClearSides();
            return;
        }

        if (_sidesChanged || now - _sidesFoundAt >= FindSidesMs)
            FindSides(now);

        bool stale = _sidesStale;
        _sidesStale = false;
        bool meters = false;
        foreach (var slot in _sides)
        {
            if (stale)
                slot.Stale = true;

            bool there = Native.IsWindow(slot.Home);
            if (!there)
                _sidesChanged = true;

            TickSlot(slot, there ? slot.Home : 0);
            meters |= slot.Visible && slot.Config is { ShowMeters: true };
        }

        _sideShowsMeters = meters;
        PublishSides();
    }

    /// <summary>Finds the taskbars on the other monitors, and makes the list of panels match.</summary>
    private void FindSides(long now)
    {
        // A look that fails is made again at the usual pace, not on every tick.
        bool changed = _sidesChanged || !_sidesResolved;
        _sidesChanged = false;
        _sidesFoundAt = now;

        // What was seen is summed up in one number: which taskbars there are,
        // where each one is, and how the screens are laid out. A fresh look is
        // only needed when that is different. Counting the taskbars was not
        // enough: after the screens woke up, the taskbars were there before
        // they were on their monitors, no panel was given a place, and with
        // the count unchanged nothing was looked at again.
        var found = new List<nint>();
        var seen = new HashCode();
        nint next = 0;
        while ((next = Native.FindWindowExW(0, next, "Shell_SecondaryTrayWnd", null)) != 0)
        {
            found.Add(next);
            seen.Add(next);
            if (Native.GetWindowRect(next, out var at))
            {
                seen.Add(at.Left);
                seen.Add(at.Top);
                seen.Add(at.Right);
                seen.Add(at.Bottom);
            }
        }

        seen.Add(Native.GetSystemMetrics(Native.SM_CMONITORS));
        seen.Add(Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN));
        seen.Add(Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN));
        seen.Add(Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN));
        seen.Add(Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
        long sum = ((long)found.Count << 32) | (uint)seen.ToHashCode();

        if (!changed && sum == _sidesSeen)
            return;

        _sidesResolved = false;
        bool unplaced = false;
        var monitors = found.Count > 0 ? Monitors.List() : [];
        var config = _sideConfig;
        var slots = new List<Slot>(found.Count);
        int wants = 0;
        foreach (nint taskbar in found)
        {
            if (!Native.GetWindowRect(taskbar, out var bar))
            {
                unplaced = true;
                continue;
            }

            // Which monitor it is on decides its name, and so its settings.
            int x = (bar.Left + bar.Right) / 2;
            int y = (bar.Top + bar.Bottom) / 2;
            int index = Array.FindIndex(monitors, m => m.Bounds.Contains(x, y));
            if (index <= 0)
            {
                // On no monitor in the list, or on the main one: the screens
                // are still settling.
                unplaced = true;
                continue;
            }

            var entry = config.For(monitors[index].Name);
            if (!entry.Enabled)
                continue;

            var slot = _sides.Find(s => s.Home == taskbar && s.Surface == index) ?? new Slot { Home = taskbar, Surface = index };
            slot.Config = entry;
            slot.Stale = true;
            slots.Add(slot);

            wants |= WantsAny
                | (entry.ShowVolume ? WantsVolume : 0)
                | (entry.ShowMeters ? WantsMeters : 0)
                | (entry.ShowMedia ? WantsMedia : 0);
        }

        foreach (var slot in _sides)
        {
            if (!slots.Contains(slot))
                Discard(slot);
        }

        bool added = slots.Exists(s => !_sides.Contains(s));
        _sides = slots;
        _sidesSeen = sum;
        _sideWants = wants;

        // A taskbar that could not be matched to a monitor is looked for
        // again at the usual pace until it can be.
        _sidesResolved = !unplaced;
        if (unplaced != _sidesUnplaced)
        {
            _sidesUnplaced = unplaced;
            Log.Write(unplaced
                ? "A taskbar on another monitor isn't on a monitor the app can name yet; looking again until it is"
                : "The taskbars on other monitors are all placed now");
        }

        // A taskbar that has a panel for the first time is read now, and
        // again shortly: one that has only just appeared, after Explorer
        // restarts, may still be filling in.
        if (added)
        {
            _scanDueAt = now;
            _scanAgainAt = now + 2 * ScanAgainMs;
            _scanIsRoutine = false;
        }
    }

    private void StartShellWatch()
    {
        var watch = new ShellWatch(ButtonsMayHaveMoved);
        try
        {
            if (!watch.Start())
                Log.Write("Windows wouldn't report windows opening and closing; the panels on other monitors will follow their taskbars' buttons up to a minute late");
            _shellWatch = watch;
        }
        catch (Exception ex)
        {
            Log.Error("Watching for windows opening and closing", ex);
        }
    }

    private void StopShellWatch()
    {
        try
        {
            _shellWatch?.Stop();
        }
        catch (Exception ex)
        {
            Log.Error("Stopping the watch for windows opening and closing", ex);
        }

        _shellWatch = null;
    }

    // Called on the panel thread. A run of reports is answered by one reading
    // shortly after the last of them, and a second one later.
    private void ButtonsMayHaveMoved()
    {
        long now = Environment.TickCount64;
        _scanDueAt = now + ScanSettleMs;
        _scanAgainAt = now + ScanAgainMs;
        _scanIsRoutine = false;
    }

    private void StartScan(long now)
    {
        // The reading made by the clock, not by a report, can wait for a game to end.
        if (_scanIsRoutine && MouseHook.IsFullScreenAppInFront())
        {
            _scanDueAt = now + ScanSafetyMs;
            return;
        }

        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0)
            return; // The last reading is still going; this one starts when it is done.

        if (_scanAgainAt != 0)
        {
            _scanDueAt = Math.Max(_scanAgainAt, now + 1);
            _scanAgainAt = 0;
            _scanIsRoutine = false;
        }
        else
        {
            _scanDueAt = now + ScanSafetyMs;
            _scanIsRoutine = true;
        }

        bool lead = _leadScan && _main.Taskbar != 0;
        var taskbars = new nint[_sides.Count + (lead ? 1 : 0)];
        for (int i = 0; i < _sides.Count; i++)
            taskbars[i] = _sides[i].Home;
        if (lead)
            taskbars[^1] = _main.Taskbar;

        ThreadPool.UnsafeQueueUserWorkItem(ReadRooms, taskbars, preferLocal: false);
    }

    // On a pool thread. A taskbar that can't be read keeps what was known of it.
    private void ReadRooms(nint[] taskbars)
    {
        try
        {
            var before = _rooms;
            var rooms = new Dictionary<nint, Native.RECT[]>(taskbars.Length + 1);
            bool changed = false;
            foreach (nint taskbar in taskbars)
            {
                before.TryGetValue(taskbar, out var known);
                Native.RECT[]? read = null;
                try
                {
                    // A raised taskbar gives nothing away, and what it does
                    // give would pass for a taskbar with no buttons.
                    if (!IsRaised(taskbar, out _))
                        read = TaskbarLayout.Scan([taskbar])?.Occupied;
                }
                catch (Exception ex)
                {
                    // Explorer restarting mid-read lands here; the next reading recovers.
                    Log.Error("Reading a taskbar on another monitor", ex);
                }

                // The same array is kept when nothing moved, so the panel has nothing to work out.
                if (read != null && known != null && SameRects(read, known))
                    read = known;

                var use = read ?? known;
                if (use != null)
                    rooms[taskbar] = use;
                changed |= !ReferenceEquals(use, known);
            }

            // A taskbar that was left out this time keeps what was known of
            // it: the main one is not read while a full-screen app covers it,
            // and its left end is wanted the moment that app leaves.
            foreach (var (taskbar, known) in before)
            {
                if (!rooms.ContainsKey(taskbar) && Native.IsWindow(taskbar))
                    rooms[taskbar] = known;
            }

            changed |= rooms.Count != before.Count;
            if (changed)
            {
                _rooms = rooms;
                RequestRefresh();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the taskbars on other monitors", ex);
        }
        finally
        {
            Volatile.Write(ref _scanning, 0);
        }
    }

    private static bool SameRects(Native.RECT[] a, Native.RECT[] b)
    {
        if (a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
        {
            if (!SameRect(a[i], b[i]))
                return false;
        }

        return true;
    }

    // The list other threads read is only made again when a panel moved, came or went.
    private void PublishSides()
    {
        // The panel at the main taskbar's left end is listed first, then the other monitors'.
        var current = _sideHotspots;
        int count = 0;
        bool same = true;
        for (int i = -1; i < _sides.Count; i++)
        {
            if ((i < 0 ? _lead : _sides[i]).Hotspots is not { } spots)
                continue;

            if (count >= current.Length || !ReferenceEquals(current[count], spots))
                same = false;
            count++;
        }

        if (same && count == current.Length)
            return;

        var fresh = new PanelHotspots[count];
        int at = 0;
        for (int i = -1; i < _sides.Count; i++)
        {
            if ((i < 0 ? _lead : _sides[i]).Hotspots is { } spots)
                fresh[at++] = spots;
        }

        _sideHotspots = fresh;
    }

    private void ClearSides()
    {
        foreach (var slot in _sides)
            Discard(slot);
        _sides = new List<Slot>();
        _sidesSeen = 0;
        _sideShowsMeters = false;
        _sideWants = 0;
        PublishSides();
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

    private void Push(Slot slot, nint handle, Bitmap bitmap, int left, int top, byte alpha)
    {
        if (!slot.Pixels.Push(handle, bitmap, left, top, alpha) && !_loggedPushFailure)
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
