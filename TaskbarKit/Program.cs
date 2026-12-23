using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TaskbarKit;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // A copy taking over from an older build starts as the normal tray app
        // once that build has exited. Anything else on the command line is a
        // one-shot command.
        UseGregorianDates();
        bool handover = SelfUpdate.IsHandover(args);
        if (!handover && args.Length > 0)
            return Cli.Run(args);

        using var instance = new Mutex(initiallyOwned: true, @"Local\TaskbarKit.Instance", out bool isFirst);
        if (!isFirst && !(handover && TakeOver(instance)))
            return 0;

        SelfUpdate.RemoveMovedAsideCopies();

        // The app's own memory is small, and a pause while it is tidied would
        // hold up the mouse while the hook is in. This asks for the tidying to
        // be done alongside the app rather than by stopping it.
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("UI thread", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled", e.ExceptionObject as Exception);

        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);

        using var app = new TrayApp();
        Application.Run(app);
        return 0;
    }

    // The older copy is on its way out but not gone, on a PC that is busy.
    // Leaving now could leave no copy running at all.
    private static bool TakeOver(Mutex instance)
    {
        try
        {
            if (instance.WaitOne(TimeSpan.FromMinutes(1)))
                return true;
        }
        catch (AbandonedMutexException)
        {
            // It ended without letting go, which hands it over all the same.
            return true;
        }

        Log.Write("The older copy is still running, so this one is leaving");
        return false;
    }

    // Some countries' settings count years and months another way. The
    // calendar on the clock's card and the forecast are Gregorian, so the
    // dates beside them have to be too.
    private static void UseGregorianDates()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        if (culture.DateTimeFormat.Calendar is System.Globalization.GregorianCalendar
            || culture.OptionalCalendars.OfType<System.Globalization.GregorianCalendar>().FirstOrDefault() is not { } gregorian)
        {
            return;
        }

        culture = (System.Globalization.CultureInfo)culture.Clone();
        culture.DateTimeFormat.Calendar = gregorian;
        System.Globalization.CultureInfo.CurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
    }
}

/// <summary>One-shot commands, so the swap can also be driven from a script or a macro key.</summary>
internal static class Cli
{
    public static int Run(string[] args)
    {
        // A windowed program has no console. In a terminal, use that one;
        // where the output goes to a file or another program, it already does.
        if (Native.GetStdHandle(Native.STD_OUTPUT_HANDLE) == 0)
            Native.AttachConsole(Native.ATTACH_PARENT_PROCESS);

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "--quit":
                    return QuitRunningInstance();

                case "--memory":
                    return ReportMemory();

                case "--dump-icons":
                    return DumpIcons(args.Length > 1 ? args[1] : AppContext.BaseDirectory, args.Length > 2 ? int.Parse(args[2]) : 20);

                case "--taskbar-scan":
                    return ScanTaskbar(args);

                case "--monitors":
                    return ListMonitors();

                case "--launcher":
                    return ListLauncher(args.Length > 1 ? args[1] : null);

                case "--self-test":
                    return SelfTest.Run();

                case "--dump-launcher":
                    return DumpLauncher(args.Length > 1 ? args[1] : AppContext.BaseDirectory,
                        args.Length > 2 && float.TryParse(args[2], System.Globalization.CultureInfo.InvariantCulture, out float launcherScale) ? launcherScale : 1.25f,
                        args.Length > 3 && int.TryParse(args[3], out int launcherNotches) ? launcherNotches : 0);

                case "--start-apps":
                    return ListStartApps(args.Length > 1 ? args[1] : null);

                case "--dump-panel":
                    return DumpPanel(args.Length > 1 ? args[1] : AppContext.BaseDirectory);

                case "--dump-cheatsheet":
                    return DumpCheatSheet(args.Length > 1 ? args[1] : AppContext.BaseDirectory);

                case "--weather":
                    return ShowWeather(args.Length > 1 ? args[1] : null);

                case "--media":
                {
                    using var media = new MediaService();
                    media.Start();
                    for (int i = 0; i < 30 && media.Current == null; i++)
                        Thread.Sleep(100);
                    Console.WriteLine(media.Current is { } now ? $"{(now.Playing ? "playing" : "paused")}: {now.Title} | {now.Artist}" : "nothing playing");
                    return 0;
                }

                case "--top":
                    return ShowTop(args.Length > 1 ? int.Parse(args[1]) : 5);

                case "--dump-media":
                    return DumpMedia(
                        args.Length > 1 ? args[1] : AppContext.BaseDirectory,
                        args.Length > 2 ? int.Parse(args[2]) : 256,
                        args.Length > 3 ? int.Parse(args[3]) : 0);

                case "--dump-settings":
                    return DumpSettings(args.Length > 1 ? args[1] : AppContext.BaseDirectory);

                case "--bench-cards":
                    return CardPreviews.Bench(args.Length > 1 ? args[1] : null);

                case "--dump-cards":
                    return CardPreviews.Dump(args.Length > 1 ? args[1] : AppContext.BaseDirectory, args.Length > 2 ? args[2] : null);

                case "--dump-forecast":
                    return DumpForecast(args.Length > 1 ? args[1] : AppContext.BaseDirectory, args.Length > 2 ? args[2] : null);

                case "--version":
                    Console.WriteLine(Updater.CurrentVersionText);
                    return 0;

                case "--check-update":
                case "--update":
                {
                    bool install = args[0].Equals("--update", StringComparison.OrdinalIgnoreCase);
                    var result = Updater.CheckAsync(install, CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine(result.Message);
                    return result.Outcome == UpdateOutcome.Failed ? 1 : 0;
                }
            }

            using var audio = new AudioService(listen: false);
            var config = ConfigStore.TryLoad(out string? configError) ?? new AppConfig();

            switch (args[0].ToLowerInvariant())
            {
                case "--list":
                    foreach (var device in audio.GetActiveOutputs())
                        Console.WriteLine($"{device.Name}\t{device.Id}");
                    return 0;

                case "--status":
                {
                    var active = audio.GetActiveOutputs();
                    Console.WriteLine($"default: {audio.GetDefaultOutput()?.Name ?? "(none)"}");
                    Console.WriteLine($"communications: {audio.GetDefaultOutput(ERole.eCommunications)?.Name ?? "(none)"}");
                    Console.WriteLine($"volume: {FormatVolume(audio.GetVolume())} muted: {audio.GetMute()}");
                    var configured = Switcher.Configured(config);
                    for (int i = 0; i < configured.Count; i++)
                    {
                        var reference = configured[i];
                        var resolved = Switcher.Resolve(reference, active);
                        Console.WriteLine($"swap device {i + 1}: \"{reference.Name}\" -> {resolved?.Name ?? "NOT CONNECTED"}");
                    }
                    Console.WriteLine($"swap hotkeys: {string.Join(", ", config.SwapHotkeys)}");
                    Console.WriteLine($"mixer hotkeys: {string.Join(", ", config.MixerHotkeys)}");
                    Console.WriteLine($"mixer click modifiers: {config.MixerClickModifiers}");
                    Console.WriteLine($"mixer: {config.Mixer}");
                    Console.WriteLine($"anywhere key: {config.AnywhereKey} (vk 0x{Hotkey.HoldKeysFromName(config.AnywhereKey):X2})");
                    Console.WriteLine($"full-screen app in front: {(MouseHook.IsFullScreenAppInFront() ? "yes, so the anywhere key is off" : "no")}");
                    if (configError != null)
                        Console.WriteLine($"config error: {configError}");
                    return 0;
                }

                case "--volume":
                    Console.WriteLine(FormatVolume(audio.GetVolume()));
                    return 0;

                case "--swap":
                {
                    var result = Switcher.Swap(audio, config);
                    Console.WriteLine(result.Ok ? $"switched to {result.Target?.Name}" : $"failed: {result.Message}");
                    return result.Ok ? 0 : 1;
                }

                default:
                    Console.WriteLine("usage: TaskbarKit [--swap | --status | --list | --volume | --weather [place] | --version | --check-update | --update | --quit]");
                    return 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    /// <summary>Asks the running tray instance to exit cleanly, so its tray icon is removed.</summary>
    // Asks this account's running copy to write what its memory is made of to
    // the log, then prints the line it wrote.
    private static int ReportMemory()
    {
        int session = Process.GetCurrentProcess().SessionId;
        bool asked = false;
        foreach (var process in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
        {
            if (process.Id == Environment.ProcessId || process.SessionId != session)
                continue;

            nint window = 0;
            while ((window = Native.FindWindowExW(0, window, null, "TaskbarKit")) != 0)
            {
                Native.GetWindowThreadProcessId(window, out uint owner);
                if (owner == (uint)process.Id)
                    asked |= Native.PostMessageW(window, MessageWindow.WM_MEMORY_REPORT, 0, 0);
            }
        }

        if (!asked)
        {
            Console.WriteLine("TaskbarKit isn't running in this account.");
            return 1;
        }

        Thread.Sleep(400);
        string? line = null;
        try
        {
            using var stream = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } read)
            {
                int at = read.IndexOf(MemoryReport.Prefix, StringComparison.Ordinal);
                if (at >= 0)
                    line = read[(at + MemoryReport.Prefix.Length)..];
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"The log couldn't be read: {ex.Message}");
            return 1;
        }

        Console.WriteLine(line ?? "The running copy didn't answer. It may be an older build.");
        return line != null ? 0 : 1;
    }

    private static int QuitRunningInstance()
    {
        int session = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName("TaskbarKit"))
        {
            if (process.Id == Environment.ProcessId)
                continue;

            // A copy in another signed-in account has no window on this desktop and
            // cannot be opened from here, so it is left alone.
            if (process.SessionId != session)
                continue;

            nint window = 0;
            while ((window = Native.FindWindowExW(0, window, null, "TaskbarKit")) != 0)
            {
                Native.GetWindowThreadProcessId(window, out uint owner);
                if (owner == (uint)process.Id)
                    Native.PostMessageW(window, MessageWindow.WM_QUIT_REQUEST, 0, 0);
            }

            if (!process.WaitForExit(3000))
            {
                Console.WriteLine($"process {process.Id} did not exit");
                return 1;
            }
        }

        return 0;
    }

    /// <summary>The monitors by the names config.json uses, and what each would show.</summary>
    // What the launcher holds and what it makes of each item: how a running
    // copy would be known, and whether one is running now. With a folder,
    // every item's icon is written there too.
    /// <summary>
    /// Draws the launcher's card as it would open now, from the settings, with
    /// the real icons and running marks. The picture names this PC's apps.
    /// With a number of wheel notches, a card too tall for the screen is
    /// moved down by that much first.
    /// </summary>
    private static int DumpLauncher(string directory, float scale, int notches)
    {
        var config = ConfigStore.TryLoad(out string? error);
        if (config == null)
        {
            Console.WriteLine(error ?? "No config.json yet.");
            return 1;
        }

        var card = new LauncherCard(new LauncherHost
        {
            Config = () => config.Launcher,
            Edit = _ => { },
            ShowMenu = (_, _) => { },
            OpenSettings = () => { },
            Problem = _ => { },
            TaskbarApps = () => [],
        });

        // The first drawing starts the reading; the second has what it found.
        var timer = Stopwatch.StartNew();
        using (var first = card.Render(scale))
        {
            card.Settle(30000);
            if (notches != 0 && first.Hits.FirstOrDefault(hit => hit.Wheel != null) is { } wheel)
                wheel.Wheel!(-notches);
        }

        double readMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        using var image = card.Render(scale);
        double drawMs = timer.Elapsed.TotalMilliseconds;

        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "launcher-preview.png");
        image.Bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);

        // The places that answer the mouse, in the order they were drawn, for a test to aim at.
        File.WriteAllLines(Path.Combine(directory, "launcher-places.txt"), image.Hits.Select(hit =>
            $"{hit.Bounds.X},{hit.Bounds.Y},{hit.Bounds.Width},{hit.Bounds.Height}"
            + $"{(hit.Click != null ? " click" : "")}{(hit.Menu != null ? " menu" : "")}{(hit.Wheel != null ? " wheel" : "")}"));
        card.Closed();
        Console.WriteLine($"{path}  {image.Bitmap.Width} x {image.Bitmap.Height} px, {image.Hits.Count} places to click; read in {readMs:0} ms, drawn in {drawMs:0.0} ms");
        return 0;
    }

    private static int ListLauncher(string? iconFolder)
    {
        var config = ConfigStore.TryLoad(out string? error);
        if (config == null)
        {
            Console.WriteLine(error ?? "No config.json yet.");
            return 1;
        }

        var launcher = config.Launcher;
        var timer = Stopwatch.StartNew();
        var running = RunningApps.Snapshot();
        Console.WriteLine($"launcher {(launcher.Enabled ? "on" : "off")}, {launcher.Groups.Count} group(s); reading what is running took {timer.Elapsed.TotalMilliseconds:0.0} ms");
        if (iconFolder != null)
            Directory.CreateDirectory(iconFolder);

        int number = 0;
        foreach (var group in launcher.Groups)
        {
            Console.WriteLine($"{group.Name}{(string.IsNullOrWhiteSpace(group.Hotkey) ? "" : $"  [{group.Hotkey.Trim()}]")}");
            foreach (var item in group.Items)
            {
                timer.Restart();
                var identity = Launcher.Identify(item);
                bool isRunning = running.IsRunning(identity);
                double identifyMs = timer.Elapsed.TotalMilliseconds;
                string target = Launcher.Resolve(item.Target);
                timer.Restart();
                using var icon = ShellApps.IsUrl(target) ? ShellApps.IconForUrl(target, 35) : ShellApps.Icon(target, 35);
                double iconMs = timer.Elapsed.TotalMilliseconds;
                string known = identity == null ? "not an app"
                    : identity.ExePath != null ? $"program {Path.GetFileName(identity.ExePath)}"
                    : identity.AppId != null && identity.Name == null ? "packaged app" : $"by its name, \"{identity.Name}\"";
                Console.WriteLine($"  {Launcher.NameOf(item),-28} {(isRunning ? "running" : "-      ")}  {known}; icon {(icon != null ? "ok" : "none")} ({identifyMs:0.0} + {iconMs:0.0} ms)");
                if (iconFolder != null && icon != null)
                    icon.Save(Path.Combine(iconFolder, $"launcher-icon-{++number:00}.png"), ImageFormat.Png);
            }
        }

        if (launcher.ShowClaude)
        {
            using var claude = ShellApps.IconForUrl(ClaudeLinks.NewChat, 35);
            Console.WriteLine(claude != null ? "Claude app: found" : "Claude app: not installed, so no Claude shortcuts");
            Console.WriteLine($"  recent sessions the app's records give: {ClaudeLinks.RecentSessions(50).Count}; folders from Claude Code's files: {ClaudeLinks.RecentFolders(50).Count}");
        }

        return 0;
    }

    // The apps the Start menu lists, as launcher targets. With some text, only those whose name has it.
    private static int ListStartApps(string? filter)
    {
        var timer = Stopwatch.StartNew();
        var apps = ShellApps.StartApps();
        Console.WriteLine($"{apps.Count} apps, read in {timer.ElapsedMilliseconds} ms");
        foreach (var app in apps)
        {
            if (filter == null || app.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                Console.WriteLine($"  {app.Name}  =>  {app.Target}");
        }

        return 0;
    }

    private static int ListMonitors()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var all = ConfigStore.TryLoad(out _) ?? new AppConfig();
        var config = all.SideBars;

        foreach (var monitor in Monitors.List())
        {
            var bar = config.For(monitor.Name);
            var parts = new List<string>();
            if (bar.ShowMeters) parts.Add("meters");
            if (bar.ShowMedia) parts.Add("media");
            if (bar.ShowVolume) parts.Add("volume");
            if (bar.ShowClock) parts.Add("clock");
            if (bar.ShowWeather) parts.Add("weather");
            string shown = parts.Count > 0 ? string.Join(", ", parts) : "nothing";
            string where = (bar.Align ?? "").Trim().ToLowerInvariant();

            string what;
            if (monitor.Main)
            {
                what = all.Panel.Enabled ? "the Windows taskbar, with the panel" : "the Windows taskbar; the panel is off (panel.enabled)";
            }
            else if (monitor.HasTaskbar)
            {
                string place = where switch
                {
                    "right" => "beside its clock",
                    "center" or "centre" or "middle" => "in the middle of the widest gap",
                    _ => "at the left end if that is free, otherwise beside its clock",
                };
                what = !all.Panel.Enabled ? "a Windows taskbar; the panel is off (panel.enabled)"
                    : !all.Panel.OtherTaskbars ? "a Windows taskbar; panels on other taskbars are off (panel.otherTaskbars)"
                    : !bar.Enabled ? "a Windows taskbar; its panel is off"
                    : $"a Windows taskbar, with a panel of {shown}, {place}";
            }
            else
            {
                string place = where is "left" ? "left" : where is "center" or "centre" or "middle" ? "middle" : "right";
                what = !config.Enabled ? "no taskbar; bars are off (sideBars.enabled)"
                    : !bar.Enabled ? "no taskbar; its bar is off"
                    : $"a bar with {shown}, at the {place}";
            }

            var b = monitor.Bounds;
            Console.WriteLine($"{monitor.Name,-8} {b.Width} x {b.Height} at {b.Left},{b.Top}, {monitor.DpiScale * 100:0}%: {what}");
        }

        return 0;
    }

    /// <summary>
    /// Prints which stretches of the taskbar hold buttons, then classifies any
    /// "x y" pairs that follow. For checking the empty-space detection.
    /// </summary>
    private static int ScanTaskbar(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        nint[] taskbars = TaskbarLayout.FindTaskbars();
        var timer = Stopwatch.StartNew();
        var scan = TaskbarLayout.Scan(taskbars);
        long firstMs = timer.ElapsedMilliseconds;
        if (scan == null)
        {
            Console.WriteLine("scan failed: nothing could be read from the taskbar");
            return 1;
        }

        var occupied = scan.Occupied;
        timer.Restart();
        TaskbarLayout.Scan(taskbars);
        Console.WriteLine($"taskbars: {taskbars.Length}, buttons found: {occupied.Length}, first scan {firstMs} ms, repeat scan {timer.ElapsedMilliseconds} ms");

        // Each taskbar by itself: what reading one costs, and where a panel would go on it.
        foreach (nint taskbar in taskbars)
        {
            timer.Restart();
            var one = TaskbarLayout.Scan([taskbar]);
            long ms = timer.ElapsedMilliseconds;
            if (one == null || !Native.GetWindowRect(taskbar, out var bar))
                continue;

            var (left, right, flush) = TaskbarPanel.FreeSpan(bar, one.Occupied, Native.GetDpiForWindow(taskbar) / 96f, null);
            Console.WriteLine($"  taskbar at {bar.Left},{bar.Top}: {one.Occupied.Length} things, {ms} ms; free for a panel: x {left}-{right} ({right - left} px), against the {flush.ToString().ToLowerInvariant()}");

            // The main taskbar's own panel sits by the tray; this is where the parts moved to its left end would go.
            if (taskbar == taskbars[0])
            {
                var (from, to) = TaskbarPanel.LeadSpan(bar, one.Occupied, Native.GetDpiForWindow(taskbar) / 96f);
                Console.WriteLine(to > from ? $"    its left end is free: x {from}-{to} ({to - from} px)" : "    its left end is taken");
            }
        }

        // What a middle click would close and what the wheel would turn, per app button.
        foreach (var button in scan.Buttons)
        {
            timer.Restart();
            int windows = AppMatch.WindowsOf(button).Count;
            int sounds = AppMatch.AudioOf(button).Count;
            Console.WriteLine($"  app \"{button.DisplayName}\" {(button.Running ? "running" : "pinned")}: {windows} window(s), {sounds} audio session(s), {timer.ElapsedMilliseconds} ms");
        }

        // Merge touching buttons into runs so the output is readable.
        var runs = new List<(int Left, int Right)>();
        foreach (var r in occupied.OrderBy(r => r.Left))
        {
            if (runs.Count > 0 && r.Left <= runs[^1].Right + 2)
                runs[^1] = (runs[^1].Left, Math.Max(runs[^1].Right, r.Right));
            else
                runs.Add((r.Left, r.Right));
        }

        foreach (var (left, right) in runs)
            Console.WriteLine($"  occupied x {left}-{right}");

        for (int i = 1; i + 1 < args.Length; i += 2)
        {
            var pt = new Native.POINT { X = int.Parse(args[i]), Y = int.Parse(args[i + 1]) };
            Console.WriteLine($"  point ({pt.X},{pt.Y}): {(TaskbarLayout.IsEmpty(occupied, pt) ? "empty" : "on a button")}");
        }

        return 0;
    }

    /// <summary>
    /// Prints the CPU load, each core, and the heaviest apps by CPU and by
    /// memory once a second, then what a sample costs when taken back to back.
    /// For checking the figures against Task Manager.
    /// </summary>
    private static int ShowTop(int seconds)
    {
        const int rows = 8;
        const int runs = 300;
        var sampler = new ProcessSampler();
        var graphics = new GraphicsSampler();
        sampler.Sample(rows);
        long opening = Stopwatch.GetTimestamp();
        graphics.Sample();
        Console.WriteLine(FormattableString.Invariant($"opening the graphics card's figures took {Stopwatch.GetElapsedTime(opening).TotalMilliseconds:0.0} ms"));

        for (int second = 0; second < seconds; second++)
        {
            Thread.Sleep(1000);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            var now = sampler.Sample(rows);
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (now == null)
            {
                Console.WriteLine("Windows gave no process list");
                return 1;
            }

            Console.WriteLine(FormattableString.Invariant(
                $"CPU {now.CpuPercent:0.0}%   memory {Size(now.MemoryUsedBytes)} of {Size(now.MemoryTotalBytes)}   {now.ProcessCount} processes, {now.ThreadCount} threads, {now.HandleCount} handles   (sample: {ms:0.000} ms, {bytes} bytes)"));
            Console.WriteLine("cores " + string.Join(" ", now.CoreLoads.Select(load => $"{Math.Round(load * 100),3:0}")));
            started = Stopwatch.GetTimestamp();
            var card = graphics.Sample();
            ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Console.WriteLine(card == null ? "no graphics card to read" : FormattableString.Invariant(
                $"graphics {card.LoadPercent:0.0}%   memory {(card.HasMemory ? $"{Size(card.MemoryUsedBytes!.Value)} of {Size(card.MemoryTotalBytes)}" : "none of its own")}   {card.Temperature:0.0} C   (sample: {ms:0.000} ms)"));
            Console.WriteLine($"{"by CPU",-50}by memory");
            for (int i = 0; i < Math.Max(now.TopCpu.Length, now.TopMemory.Length); i++)
                Console.WriteLine($"{TopRow(now.TopCpu, i),-50}{TopRow(now.TopMemory, i)}");
            Console.WriteLine();
        }

        double slowest = 0;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long began = Stopwatch.GetTimestamp();
        for (int i = 0; i < runs; i++)
        {
            long started = Stopwatch.GetTimestamp();
            if (sampler.Sample(rows) == null)
            {
                Console.WriteLine("Windows gave no process list");
                return 1;
            }

            slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        double each = Stopwatch.GetElapsedTime(began).TotalMilliseconds / runs;
        allocated = (GC.GetAllocatedBytesForCurrentThread() - allocated) / runs;
        Console.WriteLine(FormattableString.Invariant(
            $"{runs} samples back to back: {each:0.000} ms and {allocated} bytes each, slowest {slowest:0.000} ms"));
        return 0;
    }

    // "chrome (31)                 2.4%    3.21 GB"
    private static string TopRow(ProcessLoad[] list, int row)
    {
        if (row >= list.Length)
            return "";

        var app = list[row];
        string name = app.Count > 1 ? $"{app.Name} ({app.Count})" : app.Name;
        if (name.Length > 26)
            name = name[..26];

        return FormattableString.Invariant($"{name,-26} {app.CpuPercent,5:0.0}%  {Size(app.MemoryBytes),10}");
    }

    private static string Size(long bytes) => bytes >= 1L << 30
        ? FormattableString.Invariant($"{bytes / (double)(1L << 30):0.00} GB")
        : FormattableString.Invariant($"{bytes / (double)(1L << 20):0.0} MB");

    /// <summary>
    /// Prints one weather reading, for the place given or else the configured
    /// one. For checking a location before it goes into the settings.
    /// </summary>
    private static int ShowWeather(string? place)
    {
        var config = ConfigStore.TryLoad(out _) ?? new AppConfig();
        string location = place ?? config.Weather.Location;
        if (string.IsNullOrWhiteSpace(location))
        {
            Console.WriteLine("no weather location set");
            return 1;
        }

        var found = WeatherService.FindPlaceAsync(location, CancellationToken.None).GetAwaiter().GetResult();
        if (found == null)
        {
            Console.WriteLine($"couldn't find \"{location}\"");
            return 1;
        }

        // Printed before the reading is asked for, so a place can be checked
        // even while the forecast server is not answering.
        Console.WriteLine($"place: {found.Name} ({found.Latitude:0.##}, {found.Longitude:0.##})");

        var reading = WeatherService.ReadOnceAsync(found, config.Weather.Units, CancellationToken.None).GetAwaiter().GetResult();
        Console.WriteLine($"now: {reading.Temperature:0.#}  low: {reading.Low:0.#}  high: {reading.High:0.#}");
        Console.WriteLine($"conditions: {reading.Kind} (code {reading.Code}, {(reading.IsDay ? "day" : "night")})");

        var content = PanelContent.Create(DateTime.Now, reading);
        Console.WriteLine($"panel: {content.Time} {content.Meridiem} | {content.Day} / {content.Date} | {content.Weather}");
        return 0;
    }

    /// <summary>
    /// Draws the taskbar panel with sample readings onto taskbar-coloured
    /// strips, and every weather icon, each at real size and enlarged, so the
    /// look can be checked without the screen.
    /// </summary>
    /// <summary>Writes the cheat sheet for the current settings, as drawn at 125% scaling.</summary>
    private static int DumpCheatSheet(string directory)
    {
        var config = ConfigStore.TryLoad(out string? error) ?? new AppConfig();
        if (error != null)
            Console.WriteLine($"config error, using defaults: {error}");

        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "cheatsheet-preview.png");
        using var image = CheatSheetRenderer.Render(CheatSheet.Build(config), 1.25f);
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        Console.WriteLine(path);
        return 0;
    }

    /// <summary>
    /// Prints everything the card would be told about what is playing, and
    /// writes its picture, when there is one, to media-art.png. Given a number
    /// of seconds, it then stays that long and prints each change as it is
    /// reported, to see how often an app reports.
    /// </summary>
    private static int DumpMedia(string directory, int artMaxPixels, int watchSeconds)
    {
        using var media = new MediaService();
        media.Start();

        var timer = Stopwatch.StartNew();
        var details = media.ReadDetailsAsync(artMaxPixels).GetAwaiter().GetResult();
        double firstMs = timer.Elapsed.TotalMilliseconds;
        if (details == null)
        {
            Console.WriteLine("nothing playing");
            return 0;
        }

        using var art = details.Art;
        Console.WriteLine($"title: {details.Title}");
        Console.WriteLine($"artist: {details.Artist}");
        Console.WriteLine($"album: {details.Album}");
        Console.WriteLine($"source: {details.Source}");
        Console.WriteLine($"state: {(details.Playing ? "playing" : "paused")}, rate {details.PlaybackRate:0.##}");
        Console.WriteLine($"position: {details.Position:h\\:mm\\:ss\\.fff} as of {(details.PositionAsOfUtc == default ? "(not reported)" : details.PositionAsOfUtc.ToString("yyyy-MM-dd HH:mm:ss.fff") + " UTC")}");
        Console.WriteLine($"position now: {details.PositionAt(DateTime.UtcNow):h\\:mm\\:ss\\.fff}");
        Console.WriteLine($"duration: {details.Duration:h\\:mm\\:ss\\.fff}");
        Console.WriteLine($"controls: previous {YesNo(details.CanPrevious)}, next {YesNo(details.CanNext)}, play/pause {YesNo(details.CanPlayPause)}, seek {YesNo(details.CanSeek)}");

        if (art == null)
        {
            Console.WriteLine("art: none");
        }
        else
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "media-art.png");
            art.Save(path, ImageFormat.Png);
            Console.WriteLine($"art: {art.Width} x {art.Height}, {art.PixelFormat}, {path}");
        }

        // The second read shows what a card pays each time it re-reads: the
        // first one also waits for Windows to hand over the session, and
        // looks up the app's name.
        timer.Restart();
        media.ReadDetailsAsync(artMaxPixels).GetAwaiter().GetResult()?.Art?.Dispose();
        double againMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        media.ReadDetailsAsync(0).GetAwaiter().GetResult();
        Console.WriteLine($"read: first {firstMs:0.0} ms, again {againMs:0.0} ms, again without art {timer.Elapsed.TotalMilliseconds:0.0} ms");

        if (watchSeconds > 0)
        {
            // The change comes on a thread Windows is waiting on, so the
            // handler only starts the read and the line is printed when the
            // read is done.
            int changes = 0;
            Action<bool> onChanged = _ =>
            {
                int count = Interlocked.Increment(ref changes);
                double at = timer.Elapsed.TotalSeconds;
                media.ReadDetailsAsync(0).ContinueWith(
                    read => Console.WriteLine(read.Result is { } now
                        ? $"  change {count} at {at:0.0} s: {(now.Playing ? "playing" : "paused")}, {now.Position:h\\:mm\\:ss\\.fff} of {now.Duration:h\\:mm\\:ss}, {now.Title}"
                        : $"  change {count} at {at:0.0} s: nothing playing"),
                    TaskScheduler.Default);
            };

            Console.WriteLine($"listening for {watchSeconds} s");
            timer.Restart();
            media.Changed += onChanged;
            Thread.Sleep(watchSeconds * 1000);
            media.Changed -= onChanged;
            Console.WriteLine($"changes: {changes}");
        }

        return 0;
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    /// <summary>
    /// Draws every page of the settings window, as a first run shows it, into
    /// settings-preview.png. The window is opened far off screen and never
    /// takes focus, and nothing is saved.
    /// </summary>
    private static int DumpSettings(string directory)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetColorMode(SystemColorMode.System);

        var config = ConfigStore.TryLoad(out _) ?? new AppConfig();
        using var audio = new AudioService(listen: false);
        var host = new SettingsHost
        {
            ActiveOutputs = audio.GetActiveOutputs,
            Save = _ => { },
            GetAutostart = () => true,
            SetAutostart = _ => { },
            SuspendHotkeys = () => { },
            ResumeHotkeys = () => { },
        };

        using var form = new SettingsForm(config, host, firstRun: true)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-30000, -30000),
            ShowInTaskbar = false,
        };
        Native.ShowWindow(form.Handle, Native.SW_SHOWNOACTIVATE);
        Application.DoEvents();

        var pages = new List<Bitmap>();
        for (int i = 0; i < form.Tabs.TabCount; i++)
        {
            form.Tabs.SelectedIndex = i;
            Application.DoEvents();
            var page = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(page, new Rectangle(0, 0, form.Width, form.Height));
            pages.Add(page);
        }
        Native.ShowWindow(form.Handle, Native.SW_HIDE);

        const int gap = 12;
        using var sheet = new Bitmap(pages.Max(p => p.Width) * 2 + gap, (pages.Max(p => p.Height) + gap) * ((pages.Count + 1) / 2));
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.Gray);
            for (int i = 0; i < pages.Count; i++)
                g.DrawImage(pages[i], (i % 2) * (pages[0].Width + gap), (i / 2) * (pages[0].Height + gap));
        }

        foreach (var page in pages)
            page.Dispose();

        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "settings-preview.png");
        sheet.Save(path, ImageFormat.Png);
        Console.WriteLine(path);
        return 0;
    }

    /// <summary>Renders the forecast card from a live reading for the configured place, or the one given.</summary>
    private static int DumpForecast(string directory, string? place)
    {
        var config = ConfigStore.TryLoad(out _) ?? new AppConfig();
        string location = place ?? config.Weather.Location;
        var found = WeatherService.FindPlaceAsync(location, CancellationToken.None).GetAwaiter().GetResult();
        if (found == null)
        {
            Console.WriteLine($"couldn't find \"{location}\"");
            return 1;
        }

        var reading = WeatherService.ReadOnceAsync(found, config.Weather.Units, CancellationToken.None).GetAwaiter().GetResult();
        Console.WriteLine($"hours: {reading.Hours.Count}  rain: {reading.RainNote ?? "(none)"}");
        foreach (var hour in reading.Hours)
            Console.WriteLine($"  {hour.Time:ddd h tt}  {hour.Temperature:0}  {hour.Kind}  {hour.RainChance}%");
        foreach (var day in reading.Days)
            Console.WriteLine($"  {day.Date:ddd MMM d}  {day.Low:0} to {day.High:0}  {day.Kind}  {day.RainChance}%");
        Console.WriteLine($"feels like: {reading.FeelsLike:0.#}  wind: {reading.Wind:0.#} {reading.WindUnit} from {reading.WindFrom:0}  humidity: {reading.Humidity}%  sun: {reading.Sunrise:t} to {reading.Sunset:t}");

        Directory.CreateDirectory(directory);
        using var image = WeatherCard.Draw(reading, 1.25f);
        string path = Path.Combine(directory, "forecast-preview.png");
        image.Bitmap.Save(path, ImageFormat.Png);
        Console.WriteLine(path);
        return 0;
    }

    private static int DumpPanel(string directory)
    {
        const float scale = 1.25f;
        const int zoom = 3;
        const int iconZoom = 5;
        const int gap = 10;
        int height = (int)MathF.Round(32 * scale);
        int iconSize = (int)MathF.Round(20 * scale);
        Color taskbar = Color.FromArgb(28, 28, 28);
        Color lightTaskbar = Color.FromArgb(238, 238, 238);
        var none = PanelStatus.None;
        var micMuted = none with { MicMuted = true };
        var everything = new PanelStatus(true, Glyphs.Headphones, "38%", new MeterView(7, 41, "1.2M", "64K"), CanSwap: true, Launcher: true);
        var speakers = new PanelStatus(false, Glyphs.Speakers, "100%", new MeterView(100, 93, "48M", "2.5M", ShowNetwork: false), CanSwap: true, Launcher: true);
        var muted = new PanelStatus(false, Glyphs.Mute, "Muted", null, new MediaView("A Very Long Song Title That Will Not Fit In The Panel", "Some Artist", false));
        speakers = speakers with { Media = new MediaView("Clair de Lune", "Claude Debussy", true) };

        PanelContent[] samples =
        [
            new("10:42", "PM", "Mon", "Nov 30", new WeatherView(WeatherKind.Clear, false, "52°", "41°", "58°", "Clear", false), everything),
            new("10:42", "PM", "Mon", "Nov 30", new WeatherView(WeatherKind.Rain, false, "48°", "41°", "58°", "Rain stops in 40 min", true), speakers),
            new("10:42", "PM", "Mon", "Nov 30", new WeatherView(WeatherKind.Cloudy, true, "50°", "41°", "58°", "Rain in 25 min", true), muted),
            new("9:05", "AM", "Wed", "Sep 23", new WeatherView(WeatherKind.PartlyCloudy, true, "71°", "58°", "84°", "Partly cloudy", false), micMuted),
            new("12:30", "PM", "Fri", "Jan 8", new WeatherView(WeatherKind.Snow, true, "−4°", "−11°", "3°", "Snowing now", true), none),
            new("3:17", "PM", "Tue", "Dec 1", new WeatherView(WeatherKind.Thunder, true, "104°", "88°", "104°", "Thunderstorm with hail", false), none),
            new("3:17", "PM", "Tue", "Dec 1", null, none),

            // With the cursor on a part, and shortened for a taskbar with little room.
            new("10:42", "PM", "Mon", "Nov 30", new WeatherView(WeatherKind.Clear, true, "78°", "61°", "83°", "Clear", false), speakers, PanelPart.Swap),
            new("10:42", "PM", "Mon", "Nov 30", new WeatherView(WeatherKind.Clear, true, "78°", "61°", "83°", "Clear", false), speakers with { Meters = new MeterView(74, 41, "", "", ShowNetwork: false) }, PanelPart.Weather),
            new("10:42", "PM", "Mon", "Nov 30", new WeatherView(WeatherKind.Clear, true, "78°", "61°", "83°", "Clear", false), speakers, PanelPart.Meters, Brief: true),
        ];

        // Each sample on a dark taskbar, then the same ones on a light taskbar.
        var panels = samples.Select(sample => PanelRenderer.Render(sample, height, scale, lightTaskbar: false))
            .Concat(samples.Select(sample => PanelRenderer.Render(sample, height, scale, lightTaskbar: true)))
            .ToArray();
        var kinds = Enum.GetValues<WeatherKind>();

        int panelsHeight = panels.Length * (height + gap);
        int zoomedHeight = panels[0].Height * zoom + gap;
        int iconsTop = gap + panelsHeight + zoomedHeight;
        int sheetWidth = Math.Max(panels.Max(panel => panel.Width) * zoom, kinds.Length * (iconSize * iconZoom + gap)) + gap * 2;
        int sheetHeight = iconsTop + 2 * (iconSize + gap) + 2 * (iconSize * iconZoom + gap);

        Directory.CreateDirectory(directory);
        using var sheet = new Bitmap(sheetWidth, sheetHeight);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(taskbar);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            int y = gap;
            for (int i = 0; i < panels.Length; i++)
            {
                var panel = panels[i];
                if (i >= samples.Length)
                {
                    using var light = new SolidBrush(lightTaskbar);
                    g.FillRectangle(light, 0, y - gap / 2, sheetWidth, height + gap);
                }

                g.DrawImage(panel, new Rectangle(gap, y, panel.Width, panel.Height));
                y += height + gap;
            }

            g.DrawImage(panels[0], new Rectangle(gap, y, panels[0].Width * zoom, panels[0].Height * zoom));

            // Day icons above night icons: real size first, then enlarged.
            for (int row = 0; row < 4; row++)
            {
                bool isDay = row % 2 == 0;
                int drawn = row < 2 ? iconSize : iconSize * iconZoom;
                int top = row < 2
                    ? iconsTop + row * (iconSize + gap)
                    : iconsTop + 2 * (iconSize + gap) + (row - 2) * (iconSize * iconZoom + gap);

                for (int i = 0; i < kinds.Length; i++)
                {
                    using var icon = WeatherIcons.Render(kinds[i], isDay, iconSize, Color.White);
                    g.DrawImage(icon, new Rectangle(gap + i * (iconSize * iconZoom + gap), top, drawn, drawn));
                }
            }
        }

        foreach (var panel in panels)
            panel.Dispose();

        string file = Path.Combine(directory, "panel-preview.png");
        sheet.Save(file, ImageFormat.Png);
        Console.WriteLine(file);
        return 0;
    }

    /// <summary>Writes the device icons to a PNG, at tray size and enlarged, for checking how they read.</summary>
    private static int DumpIcons(string directory, int size)
    {
        const int zoom = 8;
        const int gap = 16;
        string[] glyphs = [Glyphs.Headphones, Glyphs.Speakers];

        Directory.CreateDirectory(directory);
        using var sheet = new Bitmap(gap + glyphs.Length * (size * zoom + gap), gap + size * zoom + gap + size + gap);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(31, 31, 31));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            for (int i = 0; i < glyphs.Length; i++)
            {
                using var icon = Glyphs.RenderBitmap(glyphs[i], size, Color.White);
                int x = gap + i * (size * zoom + gap);
                g.DrawImage(icon, new Rectangle(x, gap, size * zoom, size * zoom));
                g.DrawImage(icon, new Rectangle(x, gap + size * zoom + gap, size, size));
            }
        }

        string file = Path.Combine(directory, "icons-preview.png");
        sheet.Save(file, ImageFormat.Png);
        Console.WriteLine(file);
        return 0;
    }

    private static string FormatVolume(float? level) => level is float value ? $"{MathF.Round(value * 100f):0}" : "n/a";
}
