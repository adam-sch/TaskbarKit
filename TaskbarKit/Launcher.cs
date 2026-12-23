using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TaskbarKit;

/// <summary>One thing the launcher can start.</summary>
internal sealed class LauncherItemConfig
{
    /// <summary>What the launcher calls it.</summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// What to open: the full path of a program, shortcut, file or folder
    /// (%NAMES% of environment variables are filled in); an app from the
    /// Start menu as "shell:AppsFolder\" and its ID; or a link such as
    /// "https://…", "steam://…" or "claude://…".
    /// </summary>
    public string Target { get; set; } = "";

    /// <summary>Anything to pass to a program on its command line.</summary>
    public string? Args { get; set; }
}

/// <summary>Things that are started together, or one at a time.</summary>
internal sealed class LauncherGroupConfig
{
    public string Name { get; set; } = "";

    public List<LauncherItemConfig> Items { get; set; } = new();

    /// <summary>A hotkey that starts the whole group, such as "Ctrl+Alt+F9". Empty for none.</summary>
    public string? Hotkey { get; set; }
}

/// <summary>The launcher: groups of apps, files and links, opened from a button on the panel.</summary>
internal sealed class LauncherConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Show shortcuts into the Claude app on the launcher, where that app is
    /// installed: a new chat, the chats and projects, and a new Code session
    /// in each folder Claude Code was lately used in.
    /// </summary>
    public bool ShowClaude { get; set; } = true;

    public List<LauncherGroupConfig> Groups { get; set; } = new();

    /// <summary>Fills in what a hand-edited file left out, so nothing below has to check.</summary>
    public void Tidy()
    {
        Groups ??= new();
        Groups.RemoveAll(group => group == null);
        foreach (var group in Groups)
        {
            group.Name ??= "";
            group.Items ??= new();
            group.Items.RemoveAll(item => item == null || string.IsNullOrWhiteSpace(item.Target));
            foreach (var item in group.Items)
                item.Name ??= "";
        }
    }
}

/// <summary>What a running copy of a launcher item can be recognised by.</summary>
internal sealed record LaunchIdentity(string? ExePath, string? AppId, string? Name);

/// <summary>Starts the launcher's items and groups, and closes a group's apps again.</summary>
internal static class Launcher
{
    // Between two apps of a group. Started all at once, they fight over the
    // disk and over which window ends up in front.
    private const int GroupGapMs = 350;

    private const uint WM_SYSCOMMAND = 0x0112;
    private const nuint SC_CLOSE = 0xF060;

    /// <summary>The target with environment variables filled in and stray quotes removed.</summary>
    public static string Resolve(string target) =>
        Environment.ExpandEnvironmentVariables((target ?? "").Trim().Trim('"'));

    /// <summary>Starts one item. Returns what went wrong, or null.</summary>
    public static string? Start(LauncherItemConfig item)
    {
        string target = Resolve(item.Target);
        if (target.Length == 0)
            return "Nothing to start";

        try
        {
            var start = new ProcessStartInfo(target) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(item.Args))
                start.Arguments = Environment.ExpandEnvironmentVariables(item.Args);

            // A program expects to start in its own folder; many games won't run otherwise.
            if (Path.IsPathFullyQualified(target) && File.Exists(target) && Path.GetDirectoryName(target) is { Length: > 0 } folder)
                start.WorkingDirectory = folder;

            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Exception ex)
        {
            Log.Error($"Starting \"{NameOf(item)}\"", ex);
            return $"Couldn't start {NameOf(item)}";
        }
    }

    /// <summary>
    /// Starts one item on a thread of its own, so that a target that is slow
    /// to answer (a file on a PC that is off takes seconds) holds nothing up.
    /// <paramref name="failed"/> is called on the caller's thread if it wouldn't start.
    /// </summary>
    public static void StartLater(LauncherItemConfig item, Action<string>? failed = null) =>
        StartEach([item], failed);

    /// <summary>
    /// Goes to the item's window where it has one, and starts it where it
    /// hasn't, as a click on a taskbar button does. Like
    /// <see cref="StartLater"/> it holds nothing up.
    /// </summary>
    public static void OpenLater(LauncherItemConfig item, Action<string>? failed = null) =>
        StartEach([item], failed, switchTo: true);

    // Its frontmost window, brought up if it was minimised. False when it has
    // none, or when what was asked for may not be what is open: with
    // arguments, the same program can be something else.
    private static bool SwitchTo(LauncherItemConfig item)
    {
        if (!string.IsNullOrWhiteSpace(item.Args) || Identify(item) is not { } identity)
            return false;

        // A shortcut or Start entry can carry arguments of its own: a browser
        // profile, or a script for cmd.exe. Then a window of the same program
        // may well be something else, and only the app's own ID or name will do.
        if (ShellApps.HasArguments(Resolve(item.Target)))
            identity = identity with { ExePath = null };

        var windows = RunningApps.Snapshot().WindowsOf(identity);
        if (windows.Count == 0)
            return false;

        nint window = windows[0];
        if (Native.IsIconic(window))
            Native.ShowWindowAsync(window, Native.SW_RESTORE);
        return Native.SetForegroundWindow(window);
    }

    /// <summary>
    /// Starts every item of a group that isn't running already, one after the
    /// other with a short gap, on a thread of its own. Returns how many are
    /// being started. <paramref name="failed"/> is called on the caller's
    /// thread for each one that wouldn't start.
    /// </summary>
    public static int StartGroup(LauncherGroupConfig group, Action<string>? failed = null)
    {
        var running = RunningApps.Snapshot();
        var wanted = new List<LauncherItemConfig>();
        foreach (var item in group.Items)
        {
            if (!running.IsRunning(Identify(item)))
                wanted.Add(item);
        }

        StartEach(wanted, failed);
        return wanted.Count;
    }

    private static void StartEach(List<LauncherItemConfig> wanted, Action<string>? failed, bool switchTo = false)
    {
        if (wanted.Count == 0)
            return;

        var context = SynchronizationContext.Current;
        var thread = new Thread(() =>
        {
            for (int i = 0; i < wanted.Count; i++)
            {
                if (i > 0)
                    Thread.Sleep(GroupGapMs);

                if (switchTo && SwitchTo(wanted[i]))
                    continue;

                if (Start(wanted[i]) is { } problem && failed != null)
                {
                    if (context != null)
                        context.Post(_ => failed(problem), null);
                    else
                        failed(problem);
                }
            }
        })
        { IsBackground = true, Name = "TaskbarKit.Launch" };

        // The shell wants a single-threaded apartment for some of what it starts.
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// Asks every window of a group's apps to close, the way its own close
    /// button would, so an app with unsaved work can still ask about it. An
    /// app that sits in the tray with no window is left alone. Returns how
    /// many windows were asked.
    /// </summary>
    public static int CloseGroup(LauncherGroupConfig group)
    {
        var running = RunningApps.Snapshot();
        var windows = new HashSet<nint>();
        foreach (var item in group.Items)
        {
            foreach (nint window in running.WindowsOf(Identify(item)))
                windows.Add(window);
        }

        foreach (nint window in windows)
            Native.PostMessageW(window, WM_SYSCOMMAND, SC_CLOSE, 0);
        return windows.Count;
    }

    /// <summary>A name as a menu shows it: a menu takes "&amp;" for the mark of a shortcut letter and leaves it out.</summary>
    public static string MenuText(string name) => name.Replace("&", "&&");

    /// <summary>The name to show for an item: its own, or else the shell's, or else the end of its target.</summary>
    public static string NameOf(LauncherItemConfig item)
    {
        if (!string.IsNullOrWhiteSpace(item.Name))
            return item.Name.Trim();

        // Only an item typed into the file by hand has no name. The shell's
        // name for it is kept, since this is asked at every drawing of the card.
        string target = Resolve(item.Target);
        if (ShellNames.TryGetValue(target, out string? known))
            return known;

        // A file on another PC is not asked after: one that is off takes
        // seconds to say so.
        string? name = ShellApps.IsUrl(target) || OnNetwork(target) ? null : ShellApps.NameOf(target);
        if (string.IsNullOrEmpty(name))
        {
            string tail = target.TrimEnd('\\', '/');
            int cut = tail.LastIndexOfAny(['\\', '/']);
            name = cut >= 0 && cut < tail.Length - 1 ? tail[(cut + 1)..] : tail;
        }

        if (ShellNames.Count < 500)
            ShellNames[target] = name;
        return name;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> ShellNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a target is a file on another PC: a \\server path, or a drive letter mapped to one.</summary>
    public static bool OnNetwork(string target)
    {
        if (target.StartsWith(@"\\", StringComparison.Ordinal))
            return true;

        try
        {
            return target.Length > 2 && target[1] == ':' && char.IsAsciiLetter(target[0])
                && new DriveInfo(target[..2]).DriveType == DriveType.Network;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// What a running copy of the item looks like, or null for something that
    /// isn't an app: a link, a folder, a document.
    /// </summary>
    public static LaunchIdentity? Identify(LauncherItemConfig item)
    {
        string target = Resolve(item.Target);
        if (target.Length == 0 || ShellApps.IsUrl(target))
            return null;

        // A program named without its folder is found on the search path
        // when it starts; any program of that name is taken for it.
        if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && target.IndexOfAny(['\\', '/', ':']) < 0)
            return new LaunchIdentity(target, null, null);

        // A file on another PC is taken for what it is called, not asked
        // after: one that is off takes seconds to say so.
        // By its name alone, too: a mapped drive's letter is not in the path
        // Windows gives for the running program.
        if (OnNetwork(target))
            return target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new LaunchIdentity(Path.GetFileName(target), null, null) : null;

        var (exe, appId) = ShellApps.Identify(target);

        // Apps that update themselves are started through a small updater,
        // which is gone again a moment later. Their own name is all there is
        // to know them by.
        bool updater = exe != null && Path.GetFileName(exe).Equals("Update.exe", StringComparison.OrdinalIgnoreCase);
        if (updater)
            exe = null;

        if (exe == null && appId == null && !updater)
            return null;

        string? name = updater || target.StartsWith(ShellApps.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase) ? ShellApps.NameOf(target) : null;
        return exe == null && appId == null && name == null ? null : new LaunchIdentity(exe, appId, name);
    }

    /// <summary>
    /// What a taskbar button's app is started with: the Start menu's entry
    /// for it where there is one, and otherwise its program.
    /// </summary>
    public static string? TargetOf(TaskButton button)
    {
        string fromStart = ShellApps.AppsFolderPrefix + button.AppId;
        if (ShellApps.NameOf(fromStart) != null)
            return fromStart;

        return AppMatch.ExePathOf(button.AppId) is { } exe && File.Exists(exe) ? exe : null;
    }

    /// <summary>
    /// Turns what someone typed or pasted into a target. A claude.ai address
    /// becomes a link into the Claude app when that app is installed, so a
    /// chat or a project opens there and not in the browser.
    /// </summary>
    public static string TargetFromText(string text, bool claudeInstalled)
    {
        string target = (text ?? "").Trim().Trim('"');
        if (claudeInstalled)
        {
            var match = Regex.Match(target, @"^https?://claude\.ai/(?<rest>.+)$", RegexOptions.IgnoreCase);
            if (match.Success)
                return "claude://claude.ai/" + match.Groups["rest"].Value;
        }

        return target;
    }
}

/// <summary>
/// Which apps are running at one moment: every process by the name of its
/// program, and every window the taskbar would show a button for. Made when a
/// question is asked and thrown away after, so nothing is watched.
/// </summary>
internal sealed class RunningApps
{
    private readonly Dictionary<string, List<uint>> _byProgram = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(nint Window, uint Pid)> _windows;

    // The app each window says it belongs to, asked for once and only when
    // something is looked for by its app ID.
    private string?[]? _windowAppIds;

    private RunningApps(List<(nint Window, uint Pid)> windows) => _windows = windows;

    public static RunningApps Snapshot()
    {
        var running = new RunningApps(AppMatch.AppWindows());
        nint snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == -1)
            return running;

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
            {
                if (!running._byProgram.TryGetValue(entry.szExeFile, out var pids))
                    running._byProgram[entry.szExeFile] = pids = new List<uint>(1);
                pids.Add(entry.th32ProcessID);
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return running;
    }

    public bool IsRunning(LaunchIdentity? identity)
    {
        if (identity == null)
            return false;

        // A program counts as running with or without a window: plenty of
        // them sit in the tray.
        if (identity.ExePath != null && ProcessesOf(identity.ExePath).Any())
            return true;

        for (int i = 0; i < _windows.Count; i++)
        {
            if (Matches(i, identity))
                return true;
        }

        return false;
    }

    /// <summary>The windows of the app that the taskbar would show a button for.</summary>
    public List<nint> WindowsOf(LaunchIdentity? identity)
    {
        var found = new List<nint>();
        if (identity == null)
            return found;

        HashSet<uint>? pids = null;
        if (identity.ExePath != null)
        {
            pids = new HashSet<uint>();
            foreach (uint pid in ProcessesOf(identity.ExePath))
                pids.Add(pid);
        }

        for (int i = 0; i < _windows.Count; i++)
        {
            if (pids?.Contains(_windows[i].Pid) == true || Matches(i, identity))
                found.Add(_windows[i].Window);
        }

        return found;
    }

    // Processes are found by the program's file name first, which costs
    // nothing, and only those are opened to compare the whole path.
    private IEnumerable<uint> ProcessesOf(string exePath)
    {
        if (!_byProgram.TryGetValue(Path.GetFileName(exePath), out var pids))
            yield break;

        foreach (uint pid in pids)
        {
            // Another account signed in on this PC has apps running too.
            // Those are none of this account's business: an app running
            // there still has to be started here.
            if (!ProcessIdToSessionId(pid, out uint session) || session != OwnSession)
                continue;

            // A process that can't be opened (it runs as administrator) is
            // taken at its name.
            string? path = AppMatch.Describe(pid).ExePath;
            if (path == null || !Path.IsPathFullyQualified(exePath)
                || string.Equals(path, exePath, StringComparison.OrdinalIgnoreCase)
                || IsVersionOf(path, exePath))
                yield return pid;
        }
    }

    /// <summary>
    /// An app that updates itself keeps each version in a folder of its own,
    /// one below the folder its Start menu entry names and called after the
    /// version ("app-1.2.3"). The same program there is the app. Any deeper,
    /// or in a folder with no number to its name, it is something else that
    /// happens to share the name, and is not to be closed with the group.
    /// </summary>
    internal static bool IsVersionOf(string running, string named)
    {
        if (Path.GetDirectoryName(named) is not { Length: > 3 } folder
            || !running.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
            return false;

        string below = running[(folder.Length + 1)..];
        int cut = below.IndexOf('\\');
        return cut > 0 && below.IndexOf('\\', cut + 1) < 0
            && below[..cut].Any(char.IsAsciiDigit)
            && string.Equals(below[(cut + 1)..], Path.GetFileName(named), StringComparison.OrdinalIgnoreCase);
    }

    private bool Matches(int index, LaunchIdentity identity)
    {
        // File Explorer's folder windows carry no app ID, and its program calls itself something else.
        if (string.Equals(identity.AppId, AppMatch.FileExplorerAppId, StringComparison.OrdinalIgnoreCase))
            return AppMatch.IsFolderWindow(_windows[index].Window);

        var info = AppMatch.Describe(_windows[index].Pid);
        if (identity.AppId != null)
        {
            if (string.Equals(info.PackagedAppId, identity.AppId, StringComparison.OrdinalIgnoreCase))
                return true;

            // A Store app's window belongs to a host process that every such
            // app shares; the window itself says which app it is.
            _windowAppIds ??= _windows.Select(entry => AppMatch.WindowAppId(entry.Window)).ToArray();
            if (string.Equals(_windowAppIds[index], identity.AppId, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // With no program to go by, the name the app gives itself has to do.
        return identity.ExePath == null && identity.Name is { Length: >= 3 } name
            && (string.Equals(info.Description, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(info.Product, name, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly uint OwnSession = ProcessIdToSessionId((uint)Environment.ProcessId, out uint own) ? own : 0;

    private const uint TH32CS_SNAPPROCESS = 2;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(nint snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(nint snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}

/// <summary>A shortcut into the Claude app. <paramref name="When"/> is when the thing it opens was last used, if that is known.</summary>
internal sealed record ClaudeLink(string Name, string Target, DateTime? When = null);

/// <summary>
/// Shortcuts into the Claude desktop app, through the links it answers to:
/// a new chat or Code session, the lists of chats and projects, and the Code
/// sessions last worked in, by their titles. The sessions come from the
/// records the app keeps for this Windows account. Those have no published
/// format, so where they can't be read, the folders Claude Code was lately
/// used in each get "a new session here" instead.
/// </summary>
internal static class ClaudeLinks
{
    public const string NewChat = "claude://claude.ai/new";

    private const int TailBytes = 96 * 1024;

    public static readonly ClaudeLink[] Fixed =
    [
        new("New chat", NewChat),
        new("Chats", "claude://claude.ai/recents"),
        new("Projects", "claude://claude.ai/projects"),
        new("New Code", "claude://code/new"),
    ];

    /// <summary>
    /// The Code sessions last worked in on this account, newest first, each
    /// as the link the Claude app itself gives out for opening it. Archived
    /// ones are left out. Nothing is kept, and nothing but each session's
    /// title and time is read.
    /// </summary>
    public static List<ClaudeLink> RecentSessions(int most)
    {
        var found = new List<ClaudeLink>();
        try
        {
            // The Store version keeps its data in a folder of its own under
            // the local app data; the other one under the roaming app data.
            var roots = new List<string>();
            string packaged = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data");
            if (Directory.Exists(packaged))
                roots.AddRange(Directory.EnumerateDirectories(packaged));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude"));

            foreach (string root in roots)
            {
                string sessions = Path.Combine(root, "claude-code-sessions");
                if (!Directory.Exists(sessions))
                    continue;

                foreach (string file in Directory.EnumerateFiles(sessions, "local_*.json", SearchOption.AllDirectories))
                {
                    if (SessionIn(file) is { } session && !found.Exists(known => known.Target == session.Target))
                        found.Add(session);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading Claude's recent sessions", ex);
        }

        found.Sort((a, b) => Nullable.Compare(b.When, a.When));
        if (found.Count > most)
            found.RemoveRange(most, found.Count - most);
        return found;
    }

    private static ClaudeLink? SessionIn(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var record = JsonDocument.Parse(stream);
            var root = record.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("sessionId", out var id) || id.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            if (root.TryGetProperty("isArchived", out var archived) && archived.ValueKind == JsonValueKind.True)
                return null;

            // The ID goes into a link, so it has to look like one and nothing else.
            string session = id.GetString() ?? "";
            string name = (title.GetString() ?? "").Trim();
            if (name.Length == 0 || !Regex.IsMatch(session, "^local_[0-9a-fA-F-]{8,64}$"))
                return null;

            DateTime when = File.GetLastWriteTimeUtc(file);
            if (root.TryGetProperty("lastActivityAt", out var active) && active.ValueKind == JsonValueKind.Number && active.TryGetInt64(out long ms) && ms > 0)
                when = DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

            return new ClaudeLink(name, "claude://claude.ai/epitaxy/" + session, when);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // Being written at this moment, or not in a form this knows.
            return null;
        }
    }

    /// <summary>A link that starts a Code session in a folder. The Claude app asks before it opens a folder from a link.</summary>
    public static string CodeIn(string folder) => "claude://code/new?folder=" + Uri.EscapeDataString(folder);

    /// <summary>
    /// The folders Claude Code was last used in on this account, newest
    /// first, as links that start a session there. Read from the session
    /// files Claude keeps under the user's profile; nothing is kept.
    /// </summary>
    public static List<ClaudeLink> RecentFolders(int most)
    {
        var found = new List<(DateTime When, string Folder)>();
        try
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
            if (!Directory.Exists(root))
                return [];

            string temp = Path.GetTempPath().TrimEnd('\\');
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (string project in Directory.EnumerateDirectories(root))
            {
                FileInfo? newest = null;
                foreach (var file in new DirectoryInfo(project).EnumerateFiles("*.jsonl"))
                {
                    if (newest == null || file.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                        newest = file;
                }

                if (newest == null || FolderOf(newest) is not { } folder)
                    continue;

                // Claude's own scratch folders are nobody's project.
                if (folder.StartsWith(appData, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(temp, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (Directory.Exists(folder) && !found.Exists(f => string.Equals(f.Folder, folder, StringComparison.OrdinalIgnoreCase)))
                    found.Add((newest.LastWriteTimeUtc, folder));
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading Claude's recent folders", ex);
        }

        found.Sort((a, b) => b.When.CompareTo(a.When));
        var links = new List<ClaudeLink>();
        foreach (var (_, folder) in found)
        {
            if (links.Count >= most)
                break;

            string name = Path.GetFileName(folder.TrimEnd('\\'));
            links.Add(new ClaudeLink("New session in " + (name.Length > 0 ? name : folder), CodeIn(folder)));
        }

        return links;
    }

    // The folder a session was last working in is written on nearly every
    // line of its file, so the end of the file is enough.
    private static string? FolderOf(FileInfo session)
    {
        try
        {
            using var stream = new FileStream(session.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long from = Math.Max(0, stream.Length - TailBytes);
            stream.Seek(from, SeekOrigin.Begin);
            var buffer = new byte[(int)(stream.Length - from)];
            int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            string tail = System.Text.Encoding.UTF8.GetString(buffer, 0, read);

            string? folder = null;
            foreach (Match match in Regex.Matches(tail, "\"(?:relocatedCwd|cwd)\":\"(?<path>(?:[^\"\\\\]|\\\\.)*)\""))
                folder = match.Groups["path"].Value;

            return folder == null ? null : Regex.Unescape(folder);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
