using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace TaskbarKit;

internal enum UpdateOutcome
{
    UpToDate,
    Available,
    Installed,
    NoRelease,
    Skipped,
    Failed,
}

internal sealed record UpdateResult(UpdateOutcome Outcome, string Message);

/// <summary>
/// Installs new releases from GitHub. A running copy checks the repository's
/// latest release a minute after it starts and then every few hours. When that
/// release is newer than this build, its exe is downloaded next to this one,
/// checked against the SHA-256 the release lists, and swapped in the way
/// publish.ps1 does it: the running file is moved aside and the new one takes
/// its place. SelfUpdate then sees the new file and hands over to it, in this
/// account and in any other account running the same file.
/// </summary>
internal sealed class Updater : IDisposable
{
    public const string Repository = "adam-sch/TaskbarKit";

    private const string AssetName = "TaskbarKit.exe";
    private const string ChecksumAssetName = "TaskbarKit.exe.sha256";
    private const string DownloadName = "TaskbarKit.download.tmp";
    private const string LockName = "update.lock";
    private const int FirstCheckMs = 60 * 1000;
    private const int CheckIntervalMs = 6 * 60 * 60 * 1000;

    // With a game in front, a check that is due waits and looks again after this.
    private const int GameWaitMs = 10 * 60 * 1000;

    // Declared before Http, which uses it: static fields start in this order.
    public static Version CurrentVersion { get; } = Normalize(Assembly.GetExecutingAssembly().GetName().Version);

    private static readonly HttpClient Http = CreateClient();

    private readonly System.Windows.Forms.Timer _timer;
    private bool _busy;

    /// <summary>Raised on the UI thread when a check finishes. The flag says whether it was asked for from the menu.</summary>
    public event Action<UpdateResult, bool>? Finished;

    public Updater()
    {
        _timer = new System.Windows.Forms.Timer { Interval = FirstCheckMs };
        _timer.Tick += (_, _) =>
        {
            bool game = MouseHook.IsFullScreenAppInFront();
            _timer.Interval = game ? GameWaitMs : CheckIntervalMs;
            if (!game)
                Check(manual: false);
        };
    }

    /// <summary>Whether checks run on their own. A check from the menu runs either way.</summary>
    public bool Enabled
    {
        get => _timer.Enabled;
        set => _timer.Enabled = value;
    }

    public static string CurrentVersionText => $"v{CurrentVersion}";

    public void Dispose() => _timer.Dispose();

    public async void Check(bool manual)
    {
        if (_busy)
            return;

        _busy = true;
        UpdateResult result;
        try
        {
            // A connection that goes silent mid-download would otherwise be
            // waited on for good, and with it every later check.
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            result = await Task.Run(() => CheckAsync(install: true, limit.Token));
        }
        catch (OperationCanceledException)
        {
            result = new UpdateResult(UpdateOutcome.Failed, "GitHub took too long to answer");
        }
        catch (Exception ex)
        {
            result = new UpdateResult(UpdateOutcome.Failed, ex.Message);
        }
        finally
        {
            _busy = false;
        }

        if (result.Outcome is UpdateOutcome.Installed or UpdateOutcome.Failed)
            Log.Write($"Update: {result.Message}");

        Finished?.Invoke(result, manual);
    }

    /// <summary>
    /// Looks up the latest release and, when <paramref name="install"/> is set
    /// and it is newer, puts it in place of this copy's exe.
    /// </summary>
    public static async Task<UpdateResult> CheckAsync(bool install, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return new UpdateResult(UpdateOutcome.NoRelease, "No release has been published yet");
        response.EnsureSuccessStatusCode();

        using var release = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
        var root = release.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed))
            return new UpdateResult(UpdateOutcome.Failed, $"The latest release has an unreadable version, \"{tag}\"");

        var latest = Normalize(parsed);
        if (latest <= CurrentVersion)
            return new UpdateResult(UpdateOutcome.UpToDate, $"Up to date ({CurrentVersionText})");
        if (!install)
            return new UpdateResult(UpdateOutcome.Available, $"v{latest} is available (this is {CurrentVersionText})");

        string? exe = Environment.ProcessPath;
        string? dir = Path.GetDirectoryName(exe);
        if (exe == null || dir == null)
            return new UpdateResult(UpdateOutcome.Failed, "This copy's own path is unknown");

        string? url = null;
        string? expectedHash = null;
        string? checksumUrl = null;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            if (name == AssetName)
            {
                url = asset.GetProperty("browser_download_url").GetString();
                if (asset.TryGetProperty("digest", out var digest) && digest.GetString() is string d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    expectedHash = d["sha256:".Length..];
            }
            else if (name == ChecksumAssetName)
            {
                checksumUrl = asset.GetProperty("browser_download_url").GetString();
            }
        }

        if (url == null)
            return new UpdateResult(UpdateOutcome.Failed, $"v{latest} has no {AssetName}");

        if (expectedHash == null && checksumUrl != null)
        {
            string text = await Http.GetStringAsync(checksumUrl, ct).ConfigureAwait(false);
            expectedHash = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        }

        if (expectedHash == null)
            return new UpdateResult(UpdateOutcome.Failed, $"v{latest} lists no checksum, so it was not installed");

        // Two accounts can run the same file. Only one of them installs.
        FileStream gate;
        try
        {
            gate = new FileStream(Path.Combine(dir, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            return new UpdateResult(UpdateOutcome.Skipped, "Another copy is installing the update");
        }
        catch (UnauthorizedAccessException)
        {
            return new UpdateResult(UpdateOutcome.Failed, $"Can't write to {dir}");
        }

        using (gate)
        {
            if (FileVersion(exe) is Version installed && installed >= latest)
                return new UpdateResult(UpdateOutcome.Skipped, $"v{latest} is already in place");

            string download = Path.Combine(dir, DownloadName);
            try
            {
                string actualHash;
                using (var body = await Http.GetStreamAsync(url, ct).ConfigureAwait(false))
                using (var file = new FileStream(download, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        sha.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    }

                    actualHash = Convert.ToHexString(sha.GetHashAndReset());
                }

                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    return new UpdateResult(UpdateOutcome.Failed, $"The download of v{latest} did not match its checksum");

                if (FileVersion(download) != latest)
                    return new UpdateResult(UpdateOutcome.Failed, $"The download of v{latest} carries a different version");

                // A running exe can't be overwritten, but it can be renamed.
                string aside = Path.Combine(dir, $"TaskbarKit.old-{DateTime.Now:yyyyMMdd-HHmmss}.exe");
                File.Move(exe, aside);
                try
                {
                    File.Move(download, exe);
                }
                catch
                {
                    File.Move(aside, exe);
                    throw;
                }

                return new UpdateResult(UpdateOutcome.Installed, $"Installed v{latest}, replacing {CurrentVersionText}");
            }
            finally
            {
                try
                {
                    File.Delete(download);
                }
                catch
                {
                    // Gone already, or a later check overwrites it.
                }
            }
        }
    }

    private static Version? FileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return Version.TryParse(info.FileVersion, out var version) ? Normalize(version) : null;
        }
        catch
        {
            return null;
        }
    }

    private static Version Normalize(Version? version) =>
        version == null ? new Version(0, 0, 0) : new Version(version.Major, version.Minor, Math.Max(0, version.Build));

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"TaskbarKit/{CurrentVersion}");
        return client;
    }
}
