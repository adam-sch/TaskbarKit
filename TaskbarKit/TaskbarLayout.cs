using System.Windows.Automation;

namespace TaskbarKit;

/// <summary>
/// Knows which parts of the taskbar are covered by buttons and icons, so a
/// click can be told apart from a click on empty space.
///
/// The Windows 11 taskbar is a single window, so the only way to find its
/// buttons from outside Explorer is UI Automation. Those calls cross into
/// Explorer and take tens of milliseconds, which is far too slow for a mouse
/// hook, so a worker thread keeps a recent snapshot that the hook reads.
/// </summary>
/// <summary>
/// An app's button on the taskbar. <see cref="AppId"/> is how the taskbar groups
/// windows: an app ID that the app sets, a packaged app's ID, or the path of its
/// exe. <see cref="DisplayName"/> is the name the taskbar shows, such as
/// "Google Chrome".
/// </summary>
internal sealed record TaskButton(Native.RECT Bounds, string AppId, string DisplayName, bool Running);

/// <summary>Everything a scan of the taskbars found.</summary>
internal sealed record TaskbarScan(Native.RECT[] Occupied, TaskButton[] Buttons);

internal sealed class TaskbarLayout : IDisposable
{
    /// <summary><see cref="Bars"/> is where the taskbars that were read are; a point on any other taskbar is unknown.</summary>
    private sealed record Snapshot(Native.RECT[] Occupied, TaskButton[] Buttons, Native.RECT[] Bars, long TakenAt);

    private const string AppIdPrefix = "Appid: ";
    private const string TaskButtonClass = "Taskbar.TaskListButtonAutomationPeer";

    // "Google Chrome - 4 running windows pinned", "Zoom Workplace - 1 running window", "Firefox pinned".
    private static readonly System.Text.RegularExpressions.Regex ButtonName =
        new(@"^(?<name>.*?)(?<running> - \d+ running windows?)?(?: pinned)?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private const long MaxSnapshotAgeMs = 15000;

    private readonly AutoResetEvent _scanRequested = new(false);
    private readonly ManualResetEventSlim _scanFinished = new(false);
    private readonly Thread _thread;
    private volatile bool _stopping;
    private nint[] _taskbars = [];
    private Snapshot? _snapshot;

    public TaskbarLayout()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "TaskbarKit.Layout" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>
    /// Asks for a fresh snapshot of these taskbars. Returns immediately. The
    /// snapshot replaces the last one whole, so it knows nothing of a
    /// taskbar that is not among them.
    /// </summary>
    public void RequestScan(nint[] taskbars)
    {
        Volatile.Write(ref _taskbars, taskbars);
        _scanRequested.Set();
    }

    /// <summary>
    /// True when the snapshot is no older than <paramref name="maxAgeMs"/>.
    /// If it is older, a new one is taken first and waited for, for up to
    /// <paramref name="waitMs"/>. The mouse hook's map can be a few seconds
    /// old while the cursor rests, so anything that can't be undone checks
    /// here before acting. It blocks, so never call it on the hook thread.
    /// </summary>
    public bool EnsureFresh(long maxAgeMs, int waitMs)
    {
        if (IsFresh(maxAgeMs))
            return true;

        // A scan already under way finishes first and counts: what it read
        // is only milliseconds older than this request.
        _scanFinished.Reset();
        _scanRequested.Set();
        _scanFinished.Wait(waitMs);
        return IsFresh(maxAgeMs);
    }

    private bool IsFresh(long maxAgeMs) =>
        Volatile.Read(ref _snapshot) is { } snapshot && Environment.TickCount64 - snapshot.TakenAt <= maxAgeMs;

    /// <summary>
    /// True only when a recent snapshot shows nothing at that point. With no
    /// usable snapshot, or one of another taskbar, the answer is false, so
    /// the click is left alone.
    /// </summary>
    public bool IsEmptyAt(Native.POINT pt)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        return snapshot != null
            && Environment.TickCount64 - snapshot.TakenAt <= MaxSnapshotAgeMs
            && !IsEmpty(snapshot.Bars, pt)
            && IsEmpty(snapshot.Occupied, pt);
    }

    /// <summary>The app button at that point in a recent snapshot, or null.</summary>
    public TaskButton? ButtonAt(Native.POINT pt)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot == null || Environment.TickCount64 - snapshot.TakenAt > MaxSnapshotAgeMs)
            return null;

        foreach (var button in snapshot.Buttons)
        {
            var r = button.Bounds;
            if (pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < r.Bottom)
                return button;
        }

        return null;
    }

    public static bool IsEmpty(Native.RECT[] occupied, Native.POINT pt)
    {
        foreach (ref readonly var r in occupied.AsSpan())
        {
            if (pt.X >= r.Left && pt.X < r.Right && pt.Y >= r.Top && pt.Y < r.Bottom)
                return false;
        }

        return true;
    }

    public static nint[] FindTaskbars()
    {
        var found = new List<nint>();
        foreach (string className in (string[])["Shell_TrayWnd", "Shell_SecondaryTrayWnd"])
        {
            nint window = 0;
            while ((window = Native.FindWindowExW(0, window, className, null)) != 0)
                found.Add(window);
        }

        return found.ToArray();
    }

    /// <summary>Reads everything on the given taskbars. Null if nothing could be read.</summary>
    public static TaskbarScan? Scan(nint[] taskbars)
    {
        var occupied = new List<Native.RECT>();
        var buttons = new List<TaskButton>();
        bool readAny = false;

        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.ClassNameProperty);
        request.Add(AutomationElement.AutomationIdProperty);
        request.Add(AutomationElement.NameProperty);
        // Buttons, icons and their labels, but not the panes that contain them:
        // the containers cover empty space too, and one of them reports its
        // size in different units from everything else.
        var isTaskbarContent = new AndCondition(
            new PropertyCondition(AutomationElement.FrameworkIdProperty, "XAML"),
            new NotCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Pane)));

        foreach (nint taskbar in taskbars)
        {
            if (!Native.GetWindowRect(taskbar, out var bar))
                continue;

            // The taskbar element itself must be fetched outside the cache
            // request: inside it, elements come back without a live reference
            // and cannot be searched from.
            AutomationElement root = AutomationElement.FromHandle(taskbar);
            AutomationElementCollection elements;
            using (request.Activate())
                elements = root.FindAll(TreeScope.Descendants, isTaskbarContent);

            int barWidth = bar.Right - bar.Left;
            int barHeight = bar.Bottom - bar.Top;

            foreach (AutomationElement element in elements)
            {
                System.Windows.Rect rect = element.Cached.BoundingRectangle;
                if (rect.IsEmpty || rect.Width < 1 || rect.Height < 1)
                    continue;

                readAny = true;

                // The frame that holds everything spans the whole bar; it is the
                // background, not a button.
                if (rect.Width >= barWidth * 0.9 && rect.Height >= barHeight * 0.9)
                    continue;

                var bounds = new Native.RECT
                {
                    Left = (int)Math.Floor(rect.Left),
                    Top = (int)Math.Floor(rect.Top),
                    Right = (int)Math.Ceiling(rect.Right),
                    Bottom = (int)Math.Ceiling(rect.Bottom),
                };
                occupied.Add(bounds);

                if (element.Cached.ClassName == TaskButtonClass
                    && element.Cached.AutomationId is { } id
                    && id.StartsWith(AppIdPrefix, StringComparison.Ordinal))
                {
                    var name = ButtonName.Match(element.Cached.Name ?? "");
                    buttons.Add(new TaskButton(
                        bounds,
                        id[AppIdPrefix.Length..],
                        name.Groups["name"].Value.Trim(),
                        name.Groups["running"].Success));
                }
            }
        }

        return readAny ? new TaskbarScan(occupied.ToArray(), buttons.ToArray()) : null;
    }

    private void Run()
    {
        while (true)
        {
            _scanRequested.WaitOne();
            if (_stopping)
                return;

            try
            {
                nint[] taskbars = Volatile.Read(ref _taskbars);
                var scan = Scan(taskbars);
                if (scan != null)
                {
                    var bars = new List<Native.RECT>(taskbars.Length);
                    foreach (nint taskbar in taskbars)
                    {
                        if (Native.GetWindowRect(taskbar, out var bar))
                            bars.Add(bar);
                    }

                    Volatile.Write(ref _snapshot, new Snapshot(scan.Occupied, scan.Buttons, bars.ToArray(), Environment.TickCount64));
                }
            }
            catch (Exception ex)
            {
                // Explorer restarting mid-scan lands here; the next scan recovers.
                Log.Error("Taskbar scan", ex);
            }
            finally
            {
                _scanFinished.Set();
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _scanRequested.Set();
        _thread.Join(1000);
    }
}
