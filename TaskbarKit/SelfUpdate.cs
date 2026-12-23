using System.Diagnostics;

namespace TaskbarKit;

/// <summary>
/// Lets a rebuild reach copies of the app that are already running, including
/// one in another signed-in Windows account. A running program's file cannot be
/// overwritten, but it can be renamed, so publish.ps1 moves the old file aside
/// and writes the new build in its place. Each running copy watches its own
/// path, and when a different file appears there it starts that file and exits.
/// </summary>
internal sealed class SelfUpdate : IDisposable
{
    private const string HandoverArgument = "--after";
    private const string MovedAsidePattern = "TaskbarKit.old-*.exe";
    private const int CheckIntervalMs = 3000;
    private const int HandoverWaitMs = 30000;

    private readonly record struct Stamp(DateTime WrittenUtc, long Length);

    private readonly System.Windows.Forms.Timer _timer;
    private readonly string? _path;
    private readonly Stamp? _running;
    private readonly Action _exit;
    private readonly Func<bool> _busy;
    private Stamp? _candidate;
    private Stamp? _failed;

    /// <param name="exit">Closes this copy cleanly. Called on the UI thread.</param>
    /// <param name="busy">True while the user has a window of this copy open that closing would lose.</param>
    public SelfUpdate(Action exit, Func<bool> busy)
    {
        _exit = exit;
        _busy = busy;
        _path = Environment.ProcessPath;
        _running = Read(_path);

        _timer = new System.Windows.Forms.Timer { Interval = CheckIntervalMs };
        _timer.Tick += (_, _) => Check();
        if (_running != null)
            _timer.Start();
    }

    public void Dispose() => _timer.Dispose();

    /// <summary>
    /// True when this copy was started by an older one that is handing over to
    /// it. Waits for the older copy to exit, since only one copy may run per
    /// account.
    /// </summary>
    public static bool IsHandover(string[] args)
    {
        if (args.Length != 2 || args[0] != HandoverArgument || !int.TryParse(args[1], out int previous))
            return false;

        try
        {
            using var process = Process.GetProcessById(previous);
            process.WaitForExit(HandoverWaitMs);
        }
        catch
        {
            // It has already exited.
        }

        return true;
    }

    /// <summary>Deletes builds that publish.ps1 moved aside, where no account is still running them.</summary>
    public static void RemoveMovedAsideCopies()
    {
        try
        {
            foreach (string old in Directory.EnumerateFiles(AppContext.BaseDirectory, MovedAsidePattern))
            {
                try
                {
                    File.Delete(old);
                }
                catch
                {
                    // Still running in another account. A later start removes it.
                }
            }
        }
        catch
        {
            // Tidying up is optional.
        }
    }

    private void Check()
    {
        if (_path == null)
            return;

        // Between the rename and the new file arriving, nothing is at the path.
        var found = Read(_path);
        if (found == null || found == _running || found == _failed)
        {
            _candidate = null;
            return;
        }

        // Act only once the same new file has been seen twice in a row and
        // whatever is writing it has finished.
        if (found != _candidate || !CanRead(_path))
        {
            _candidate = found;
            return;
        }

        // Restarting takes a moment of processor and disk, which a game would
        // feel, and would lose what is typed in an open window. The new file
        // can wait until the game has left the front or the window is closed.
        if (_busy() || MouseHook.IsFullScreenAppInFront())
            return;

        _timer.Stop();
        try
        {
            var start = new ProcessStartInfo(_path)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(_path) ?? "",
            };
            start.ArgumentList.Add(HandoverArgument);
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            using var next = Process.Start(start);
        }
        catch (Exception ex)
        {
            // Stay on this build, and do not keep retrying the same file.
            Log.Error("Starting the newer build", ex);
            _failed = found;
            _candidate = null;
            _timer.Start();
            return;
        }

        Log.Write("A newer build replaced this one. Handing over to it.");
        _exit();
    }

    private static Stamp? Read(string? path)
    {
        if (path == null)
            return null;

        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new Stamp(info.LastWriteTimeUtc, info.Length) : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool CanRead(string path)
    {
        try
        {
            // Sharing for reading only: this fails while another program still has the file open for writing.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
