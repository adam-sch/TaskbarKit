using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarKit;

/// <summary>What TaskbarKit knows about a process: its exe, its packaged app ID, and its names.</summary>
internal sealed record ProcessInfo(string? ExePath, string? PackagedAppId, string? Description, string? Product);

/// <summary>
/// Works out which windows and which audio sessions belong to a taskbar
/// button, from outside Explorer.
///
/// The taskbar groups a window by the first of: an app ID set on the window,
/// an app ID the process set for itself, the packaged app it belongs to, or
/// the path of its exe. Everything but the process's own app ID can be read
/// from here. For apps that use one (Discord, Steam and other Squirrel or
/// Electron apps), the button's name is compared with the name in the exe's
/// version information instead.
/// </summary>
internal static class AppMatch
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80;
    private const long WS_EX_APPWINDOW = 0x40000;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;

    private static readonly Dictionary<uint, (DateTime Started, ProcessInfo Info)> Processes = new();

    /// <summary>
    /// The visible top-level windows the button stands for. Only exact matches
    /// count, since these windows may be closed.
    /// </summary>
    public static List<nint> WindowsOf(TaskButton button)
    {
        string? exe = ExePathOf(button.AppId);
        var candidates = new List<nint>();
        EnumWindows((window, _) =>
        {
            if (IsTaskbarWindow(window))
                candidates.Add(window);
            return true;
        }, 0);

        // File Explorer's folder windows carry no app ID of their own.
        if (string.Equals(button.AppId, FileExplorerAppId, StringComparison.OrdinalIgnoreCase))
            return candidates.Where(IsFolderWindow).ToList();

        var found = candidates.Where(window => Belongs(window, button, exe)).ToList();

        // When nothing matches exactly, an exe whose name starts like the
        // button's will do, as long as the window has no app ID that says otherwise.
        if (found.Count == 0 && button.Running)
        {
            found = candidates.Where(window =>
            {
                if (WindowAppId(window) != null)
                    return false;
                GetWindowThreadProcessId(window, out uint pid);
                var info = Describe(pid);
                return NamesStartAlike(info.Description, button.DisplayName) || NamesStartAlike(info.Product, button.DisplayName);
            }).ToList();
        }

        return found;
    }

    /// <summary>Every window the taskbar would show a button for, with the process it belongs to.</summary>
    public static List<(nint Window, uint Pid)> AppWindows()
    {
        var found = new List<(nint, uint)>();
        EnumWindows((window, _) =>
        {
            if (IsTaskbarWindow(window))
            {
                GetWindowThreadProcessId(window, out uint pid);
                found.Add((window, pid));
            }

            return true;
        }, 0);
        return found;
    }

    internal const string FileExplorerAppId = "Microsoft.Windows.Explorer";

    /// <summary>True for one of File Explorer's folder windows.</summary>
    internal static bool IsFolderWindow(nint window) => ClassOf(window) == "CabinetWClass";

    private static string ClassOf(nint window)
    {
        var buffer = new StringBuilder(64);
        return GetClassNameW(window, buffer, buffer.Capacity) > 0 ? buffer.ToString() : "";
    }

    /// <summary>
    /// The audio sessions, on any active output, of the app the button stands
    /// for. Looser than <see cref="WindowsOf"/>: an app often plays sound from a
    /// helper process (Chrome, Steam), so names that start alike match too.
    /// </summary>
    public static List<ISimpleAudioVolume> AudioOf(TaskButton button)
    {
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ExePathOf(button.AppId) is { } path)
            exes.Add(path);
        foreach (var window in WindowsOf(button))
        {
            GetWindowThreadProcessId(window, out uint pid);
            if (Describe(pid).ExePath is { } exe)
                exes.Add(exe);
        }

        var volumes = new List<ISimpleAudioVolume>();
        foreach (var (pid, volume) in AudioSessions.All())
        {
            var info = Describe(pid);
            bool match = (info.ExePath != null && exes.Contains(info.ExePath))
                || string.Equals(info.PackagedAppId, button.AppId, StringComparison.OrdinalIgnoreCase)
                || NamesStartAlike(info.Description, button.DisplayName)
                || NamesStartAlike(info.Product, button.DisplayName);
            if (match)
                volumes.Add(volume);
            else
                AudioSessions.Release(volume);
        }

        return volumes;
    }

    private static bool Belongs(nint window, TaskButton button, string? exe)
    {
        string? windowAppId = WindowAppId(window);
        if (windowAppId != null)
            return string.Equals(windowAppId, button.AppId, StringComparison.OrdinalIgnoreCase);

        GetWindowThreadProcessId(window, out uint pid);
        var info = Describe(pid);
        return string.Equals(info.PackagedAppId, button.AppId, StringComparison.OrdinalIgnoreCase)
            || (exe != null && string.Equals(info.ExePath, exe, StringComparison.OrdinalIgnoreCase))
            || (button.DisplayName.Length > 0
                && (string.Equals(info.Description, button.DisplayName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(info.Product, button.DisplayName, StringComparison.OrdinalIgnoreCase)));
    }

    private static bool NamesStartAlike(string? a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || b.Length < 4 || a.Length < 4)
            return false;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// For an app ID that is an exe path, the full path: "{6D809377-…}\Mozilla
    /// Firefox\firefox.exe" names a known folder (Program Files) and a path in it.
    /// </summary>
    public static string? ExePathOf(string appId)
    {
        if (!appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return null;

        if (appId.StartsWith('{') && appId.IndexOf('}') is int close and > 0
            && Guid.TryParse(appId[1..close], out var folderId)
            && SHGetKnownFolderPath(folderId, 0, 0, out nint pathPointer) == 0)
        {
            try
            {
                return Path.Join(Marshal.PtrToStringUni(pathPointer), appId[(close + 1)..].TrimStart('\\'));
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathPointer);
            }
        }

        return Path.IsPathFullyQualified(appId) ? appId : null;
    }

    // What the taskbar shows a button for: visible, uncloaked (not on another
    // virtual desktop, not a suspended app), unowned or marked as an app
    // window, and not a tool window.
    private static bool IsTaskbarWindow(nint window)
    {
        if (!IsWindowVisible(window))
            return false;

        long exStyle = GetWindowLongPtrW(window, GWL_EXSTYLE);
        bool appWindow = (exStyle & WS_EX_APPWINDOW) != 0;
        if (!appWindow && ((exStyle & WS_EX_TOOLWINDOW) != 0 || GetWindow(window, GW_OWNER) != 0))
            return false;

        return DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int cloaked, sizeof(int)) != 0 || cloaked == 0;
    }

    internal static string? WindowAppId(nint window)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref iid, out var store) != 0 || store == null)
            return null;

        try
        {
            var key = new PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
            if (store.GetValue(ref key, out var value) != 0)
                return null;

            try
            {
                return value.vt == 31 && value.pointerValue != 0 ? Marshal.PtrToStringUni(value.pointerValue) : null;
            }
            finally
            {
                Native.PropVariantClear(ref value);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    public static ProcessInfo Describe(uint pid)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == 0)
            return new ProcessInfo(null, null, null, null);

        try
        {
            // A process ID can be reused, so the cache also checks the start time.
            GetProcessTimes(process, out long created, out _, out _, out _);
            var started = DateTime.FromFileTimeUtc(created);
            lock (Processes)
            {
                if (Processes.TryGetValue(pid, out var cached) && cached.Started == started)
                    return cached.Info;
            }

            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            string? exe = QueryFullProcessImageNameW(process, 0, buffer, ref size) ? buffer.ToString() : null;

            buffer.Clear();
            int length = buffer.Capacity;
            string? packaged = GetApplicationUserModelId(process, ref length, buffer) == 0 ? buffer.ToString() : null;

            string? description = null, product = null;
            if (exe != null)
            {
                try
                {
                    var version = FileVersionInfo.GetVersionInfo(exe);
                    description = version.FileDescription?.Trim();
                    product = version.ProductName?.Trim();
                }
                catch
                {
                    // No version information.
                }
            }

            var info = new ProcessInfo(exe, packaged, description, product);
            lock (Processes)
            {
                if (Processes.Count > 512)
                    Processes.Clear();
                Processes[pid] = (started, info);
            }

            return info;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int size);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern long GetWindowLongPtrW(nint window, int index);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid folderId, uint flags, nint token, out nint path);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(nint process, ref int length, StringBuilder appId);
}

// ---- Audio sessions ---------------------------------------------------------

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(nint groupingParam, uint flags, out nint control);
    [PreserveSig] int GetSimpleAudioVolume(nint groupingParam, uint flags, out nint volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // IAudioSessionControl
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out nint name);
    [PreserveSig] int SetDisplayName(nint name, nint context);
    [PreserveSig] int GetIconPath(out nint path);
    [PreserveSig] int SetIconPath(nint path, nint context);
    [PreserveSig] int GetGroupingParam(out Guid param);
    [PreserveSig] int SetGroupingParam(nint param, nint context);
    [PreserveSig] int RegisterAudioSessionNotification(nint client);
    [PreserveSig] int UnregisterAudioSessionNotification(nint client);

    // IAudioSessionControl2
    [PreserveSig] int GetSessionIdentifier(out nint id);
    [PreserveSig] int GetSessionInstanceIdentifier(out nint id);
    [PreserveSig] int GetProcessId(out uint processId);
    [PreserveSig] int IsSystemSoundsSession();
    [PreserveSig] int SetDuckingPreference(bool optOut);
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, ref Guid context);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

/// <summary>One app's audio session on one output. <paramref name="Active"/> means it is making sound now.</summary>
internal sealed record AudioSession(uint ProcessId, bool Active, ISimpleAudioVolume Volume);

/// <summary>Every app's audio session on every active output, with the process it belongs to.</summary>
internal static class AudioSessions
{
    private const uint DeviceStateActive = 0x1;
    private const uint ClsCtxAll = 23;
    private const int SessionActive = 1;
    private const int SessionExpired = 2;

    public static List<(uint ProcessId, ISimpleAudioVolume Volume)> All()
    {
        var found = new List<(uint, ISimpleAudioVolume)>();
        foreach (var session in Snapshot())
            found.Add((session.ProcessId, session.Volume));
        return found;
    }

    /// <summary>
    /// The sessions as they are now. Everything made on the way to them is
    /// let go of here; the caller lets go of each <see cref="AudioSession.Volume"/>
    /// with <see cref="Release(ISimpleAudioVolume)"/> once it is done with it.
    /// Left to the garbage collector, each of these objects is a handle that
    /// stays open until it gets round to them, which in this app can be hours.
    /// </summary>
    public static List<AudioSession> Snapshot()
    {
        var found = new List<AudioSession>();
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        try
        {
            if (enumerator.EnumAudioEndpoints(EDataFlow.eRender, DeviceStateActive, out var devices) != 0)
                return found;

            try
            {
                devices.GetCount(out uint deviceCount);
                for (uint d = 0; d < deviceCount; d++)
                {
                    if (devices.Item(d, out var device) != 0)
                        continue;

                    try
                    {
                        AddSessions(device, found);
                    }
                    finally
                    {
                        ReleaseObject(device);
                    }
                }
            }
            finally
            {
                ReleaseObject(devices);
            }
        }
        finally
        {
            ReleaseObject(enumerator);
        }

        return found;
    }

    private static void AddSessions(IMMDevice device, List<AudioSession> found)
    {
        Guid iid = typeof(IAudioSessionManager2).GUID;
        if (device.Activate(ref iid, ClsCtxAll, 0, out object instance) != 0)
            return;

        try
        {
            var manager = (IAudioSessionManager2)instance;
            if (manager.GetSessionEnumerator(out var sessions) != 0)
                return;

            try
            {
                sessions.GetCount(out int count);
                for (int i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) != 0)
                        continue;

                    bool kept = false;
                    try
                    {
                        // The system sounds session reports S_OK (0); everything else S_FALSE.
                        if (session.IsSystemSoundsSession() == 0
                            || session.GetState(out int state) != 0 || state == SessionExpired
                            || session.GetProcessId(out uint pid) != 0 || pid == 0)
                        {
                            continue;
                        }

                        // The volume is the session seen another way: one object.
                        if (session is ISimpleAudioVolume volume)
                        {
                            found.Add(new AudioSession(pid, state == SessionActive, volume));
                            kept = true;
                        }
                    }
                    finally
                    {
                        if (!kept)
                            ReleaseObject(session);
                    }
                }
            }
            finally
            {
                ReleaseObject(sessions);
            }
        }
        finally
        {
            ReleaseObject(instance);
        }
    }

    /// <summary>Lets go of a session's volume that <see cref="Snapshot"/> or <see cref="All"/> handed out.</summary>
    public static void Release(ISimpleAudioVolume? volume) => ReleaseObject(volume);

    /// <summary>Lets go of every volume in the list. A list that was never filled is fine.</summary>
    public static void Release(List<ISimpleAudioVolume>? volumes)
    {
        if (volumes == null)
            return;

        foreach (var volume in volumes)
            ReleaseObject(volume);
        volumes.Clear();
    }

    private static void ReleaseObject(object? instance)
    {
        try
        {
            if (instance != null && Marshal.IsComObject(instance))
                Marshal.ReleaseComObject(instance);
        }
        catch
        {
            // Letting go is tidying up; nothing depends on it having worked.
        }
    }
}
