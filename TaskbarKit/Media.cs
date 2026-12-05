using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Media.Control;
using Windows.Storage.Streams;
using WinRT;

// The media session API arrived in Windows 10 1809. TaskbarKit is for Windows
// 11; on anything older the first call fails inside Start's try and the panel
// simply shows nothing playing.
#pragma warning disable CA1416

namespace TaskbarKit;

/// <summary>What is playing, as the panel shows it.</summary>
internal sealed record MediaView(string Title, string Artist, bool Playing);

/// <summary>
/// Everything known about what is playing, read once for the card.
/// <para>
/// <see cref="Art"/> belongs to whoever asked for the details: they dispose
/// it. It is null when the app gives no picture.
/// </para>
/// <para>
/// Apps report the position only now and then. <see cref="Position"/> is where
/// playback was at <see cref="PositionAsOfUtc"/>; <see cref="PositionAt"/>
/// works out where it is now. An app that reports no position leaves both at
/// their zero values, and <see cref="Duration"/> is zero when it gives no
/// length, as for a live stream.
/// </para>
/// <para>
/// <see cref="Source"/> is the playing app's name, as the Start menu has it
/// where it can be found: "Google Chrome", "Spotify".
/// </para>
/// </summary>
internal sealed record MediaDetails(
    string Title,
    string Artist,
    string Album,
    string Source,
    bool Playing,
    TimeSpan Position,
    TimeSpan Duration,
    DateTime PositionAsOfUtc,
    double PlaybackRate,
    Bitmap? Art,
    bool CanPrevious,
    bool CanNext,
    bool CanPlayPause,
    bool CanSeek = false)
{
    /// <summary>
    /// Where playback has got to at the given moment: the last reported
    /// position, moved on by the clock while playing, and kept inside the
    /// length when there is one.
    /// </summary>
    public TimeSpan PositionAt(DateTime utcNow)
    {
        var position = Position;
        if (Playing && PositionAsOfUtc != default)
            position += (utcNow - PositionAsOfUtc) * PlaybackRate;

        if (Duration > TimeSpan.Zero && position > Duration)
            position = Duration;
        return position < TimeSpan.Zero ? TimeSpan.Zero : position;
    }
}

/// <summary>
/// The media session Windows shows in its own media flyout: the app playing
/// now, or the one last played. Gives what is playing and the play, pause and
/// skip controls, the same ones media keys use. No app needs to know about
/// TaskbarKit.
/// </summary>
internal sealed class MediaService : IDisposable
{
    // How long each half of ReadDetailsAsync, the text and the picture, may
    // take. Both are answered by Windows' media service, which is another
    // process; if it ever stops answering, a card must not wait for ever.
    // A read normally takes about a millisecond.
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    // Far more than any cover picture. Anything larger is left alone.
    private const ulong MaxArtBytes = 16 * 1024 * 1024;
    private const long MaxArtPixels = 16_000_000;

    private readonly object _gate = new();
    private readonly HashSet<string> _logged = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private GlobalSystemMediaTransportControlsSession? _timelineSession;
    private volatile MediaView? _current;
    private volatile Task _started = Task.CompletedTask;
    private bool _disposed;

    /// <summary>What is playing or paused now, or null when no app has a media session. Read from any thread.</summary>
    public MediaView? Current => _current;

    private event Action<bool>? Listeners;

    /// <summary>
    /// Raised when anything <see cref="ReadDetailsAsync"/> reports may have
    /// changed: another session became the current one, or the current one
    /// changed its title or picture, its playing state or controls, or its
    /// position. The argument is true when only the position moved, which
    /// leaves the title and the picture as they were. It comes on whatever
    /// thread Windows reports on, never the UI thread.
    /// <para>
    /// Listen only while something on screen needs it. Position reports are
    /// the one kind that can keep coming for as long as something plays, so
    /// they are asked for only while there is a listener; with none, the app
    /// does no more than it did before this event existed.
    /// </para>
    /// </summary>
    public event Action<bool>? Changed
    {
        add
        {
            Listeners += value;
            _ = Task.Run(WatchTimeline);
        }
        remove
        {
            Listeners -= value;
            _ = Task.Run(WatchTimeline);
        }
    }

    public void Start()
    {
        _started = Task.Run(async () =>
        {
            try
            {
                var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                lock (_gate)
                {
                    if (_disposed)
                        return;
                    _manager = manager;
                }

                manager.CurrentSessionChanged += (_, _) => Follow();
                manager.SessionsChanged += (_, _) => Follow();
                Follow();
            }
            catch (Exception ex)
            {
                Log.Error("Media sessions", ex);
            }
        });
    }

    public void PlayPause() => Send(session => session.TryTogglePlayPauseAsync());

    public void Next() => Send(session => session.TrySkipNextAsync());

    public void Previous() => Send(session => session.TrySkipPreviousAsync());

    /// <summary>
    /// Moves playback to a point counted from the start of the track. An app
    /// that doesn't allow it leaves playback where it was.
    /// </summary>
    public void Seek(TimeSpan position) => Send(session =>
    {
        var start = session.GetTimelineProperties()?.StartTime ?? TimeSpan.Zero;
        return session.TryChangePlaybackPositionAsync((start + position).Ticks);
    });

    private void Send(Func<GlobalSystemMediaTransportControlsSession, global::Windows.Foundation.IAsyncOperation<bool>> command)
    {
        var session = _session;
        if (session == null)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await command(session);
            }
            catch (Exception ex)
            {
                Log.Error("Media command", ex);
            }
        });
    }

    // Moves the change handlers to whichever session Windows now calls current.
    private void Follow()
    {
        GlobalSystemMediaTransportControlsSession? session;
        lock (_gate)
        {
            if (_disposed || _manager == null)
                return;

            session = _manager.GetCurrentSession();
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }

            _session = session;
            if (session != null)
            {
                session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            }

            MoveTimelineHandler();
        }

        _ = ReadAsync(session);
        RaiseChanged(positionOnly: false);
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        _ = ReadAsync(sender);
        RaiseChanged(positionOnly: false);
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        _ = ReadAsync(sender);
        RaiseChanged(positionOnly: false);
    }

    // Comes each time the app tells Windows its position, and how often that
    // is, is up to the app. Chrome playing a video sent none in a minute: it
    // gives a position and a time once and leaves the rest to the clock. A
    // test app that reported every second raised this every second.
    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => RaiseChanged(positionOnly: true);

    private void RaiseChanged(bool positionOnly)
    {
        try
        {
            Listeners?.Invoke(positionOnly);
        }
        catch (Exception ex)
        {
            Log.Error("Media change listener", ex);
        }
    }

    // Run on the thread pool whenever a listener comes or goes, so that adding
    // one from the UI thread never waits on Windows.
    private void WatchTimeline()
    {
        lock (_gate)
            MoveTimelineHandler();
    }

    // Puts the position handler on the current session while Changed has a
    // listener, and takes it off when the session changes, the last listener
    // goes or the service closes. The caller holds _gate.
    private void MoveTimelineHandler()
    {
        var wanted = _disposed || Listeners == null ? null : _session;
        if (ReferenceEquals(wanted, _timelineSession))
            return;

        try
        {
            if (_timelineSession != null)
                _timelineSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            _timelineSession = null;

            if (wanted != null)
            {
                wanted.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
                _timelineSession = wanted;
            }
        }
        catch (Exception ex)
        {
            // Position reports are an extra. Following the session goes on without them.
            _timelineSession = null;
            LogOnce("Media position reports", ex);
        }
    }

    // A session in the middle of changing track can refuse a read for a
    // moment ("the device is not ready", "the call failed"). Left at that, the
    // panel would keep the old title until the next change, so the read is
    // tried again twice before anything is written to the log.
    private const int ReadRetries = 2;
    private const int ReadRetryDelayMs = 350;

    private async Task ReadAsync(GlobalSystemMediaTransportControlsSession? session, int attempt = 0)
    {
        if (session == null)
        {
            _current = null;
            return;
        }

        bool retry = false;
        try
        {
            var properties = await session.TryGetMediaPropertiesAsync();
            bool playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            string title = properties?.Title?.Trim() ?? "";
            string artist = ArtistOf(properties);

            // An app can hold a session with nothing in it, such as a browser tab that played once.
            // A late answer from a session that is no longer current is dropped.
            if (_session?.SourceAppUserModelId == session.SourceAppUserModelId)
                _current = title.Length > 0 ? new MediaView(title, artist, playing) : null;
        }
        catch (COMException) when (attempt < ReadRetries)
        {
            retry = true;
        }
        catch (Exception ex)
        {
            LogOnce($"Reading what is playing (0x{ex.HResult:X8})", ex);
        }

        if (retry)
        {
            await Task.Delay(ReadRetryDelayMs).ConfigureAwait(false);

            // Only for the session that is still the current one; a new
            // session has had a read of its own.
            if (ReferenceEquals(Volatile.Read(ref _session), session))
                await ReadAsync(session, attempt + 1).ConfigureAwait(false);
        }
    }

    // The album's artist stands in when the track has none of its own. Windows
    // hands over an empty text, not null, for a name the app did not set.
    private static string ArtistOf(GlobalSystemMediaTransportControlsSessionMediaProperties? properties)
    {
        string artist = properties?.Artist?.Trim() ?? "";
        return artist.Length > 0 ? artist : properties?.AlbumArtist?.Trim() ?? "";
    }

    // ---- Details for the card -------------------------------------------------

    /// <summary>
    /// Reads everything about the current session, once. Null when nothing is
    /// playing, by the same rule as <see cref="Current"/>, or when it could
    /// not be read. For a card to call when it opens and again each time
    /// <see cref="Changed"/> is raised; nothing here repeats by itself.
    /// <para>
    /// The picture is scaled down so that its longer side is at most
    /// <paramref name="artMaxPixels"/>. Pass 0 to leave the picture out, which
    /// is the quick way to re-read when only the position moved. The caller
    /// disposes the picture.
    /// </para>
    /// <para>
    /// Safe to call from the UI thread: the reading is done on the thread
    /// pool and the caller only awaits it. It never throws. The text and the
    /// picture each get two seconds; a picture that is late or broken leaves
    /// <see cref="MediaDetails.Art"/> null.
    /// </para>
    /// </summary>
    public async Task<MediaDetails?> ReadDetailsAsync(int artMaxPixels)
    {
        try
        {
            bool wantArt = artMaxPixels > 0;
            var text = await Within(Task.Run(() => ReadTextAsync(wantArt)), "Reading the details of what is playing").ConfigureAwait(false);
            if (text == null)
                return null;

            if (text.Thumbnail is not { } thumbnail)
                return text.Details;

            var art = await Within(Task.Run(() => ReadArtAsync(thumbnail, artMaxPixels)), "Reading the picture of what is playing").ConfigureAwait(false);
            return text.Details with { Art = art };
        }
        catch (Exception ex)
        {
            LogOnce("Reading the details of what is playing", ex);
            return null;
        }
    }

    /// <summary>The details without the picture, and where the picture can be read from when it is wanted and there is one.</summary>
    private sealed record TextDetails(MediaDetails Details, IRandomAccessStreamReference? Thumbnail);

    private async Task<TextDetails?> ReadTextAsync(bool wantArt)
    {
        // A first call can come before Start has found the session.
        await _started.ConfigureAwait(false);

        GlobalSystemMediaTransportControlsSession? session;
        lock (_gate)
            session = _session;
        if (session == null)
            return null;

        // The slow part, the first look-up of an app's name, is done before
        // anything is awaited: the answer to an awaited call can arrive on a
        // thread Windows is waiting on, which is no place for slow work.
        string source = SourceName(session.SourceAppUserModelId);
        var playback = session.GetPlaybackInfo();
        var controls = playback?.Controls;
        var timeline = session.GetTimelineProperties();
        var properties = await session.TryGetMediaPropertiesAsync();

        // The same rule as Current: a session with no title has nothing in it.
        string title = properties?.Title?.Trim() ?? "";
        if (properties == null || title.Length == 0)
            return null;

        bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var duration = TimeSpan.Zero;
        var position = TimeSpan.Zero;
        DateTime asOf = default;
        if (timeline != null)
        {
            duration = timeline.EndTime - timeline.StartTime;
            if (duration < TimeSpan.Zero)
                duration = TimeSpan.Zero;

            position = timeline.Position - timeline.StartTime;
            if (position < TimeSpan.Zero)
                position = TimeSpan.Zero;
            if (duration > TimeSpan.Zero && position > duration)
                position = duration;

            // An app that reports no timeline leaves this at the year 1601.
            var updated = timeline.LastUpdatedTime;
            if (updated.Year > 1601)
                asOf = updated.UtcDateTime;
        }

        var details = new MediaDetails(
            title,
            ArtistOf(properties),
            properties.AlbumTitle?.Trim() ?? "",
            source,
            playing,
            position,
            duration,
            asOf,
            playback?.PlaybackRate ?? 1.0,
            Art: null,
            CanPrevious: controls?.IsPreviousEnabled ?? false,
            CanNext: controls?.IsNextEnabled ?? false,
            CanPlayPause: controls != null && (controls.IsPlayPauseToggleEnabled || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled)),
            CanSeek: duration > TimeSpan.Zero && (controls?.IsPlaybackPositionEnabled ?? false));
        return new TextDetails(details, wantArt ? properties.Thumbnail : null);
    }

    private static async Task<Bitmap?> ReadArtAsync(IRandomAccessStreamReference thumbnail, int maxPixels)
    {
        using var stream = await thumbnail.OpenReadAsync();
        if (stream == null)
            return null;

        // The stream can arrive on a thread Windows is waiting on. The
        // reading and decoding move to one of our own.
        await Task.Yield();

        byte[]? bytes = ReadAll(stream);
        return bytes == null ? null : Decode(bytes, maxPixels);
    }

    // Copies the whole stream into memory. Windows wraps its stream as the
    // older COM kind, which reads straight into a byte array; reading it the
    // WinRT way would need buffer types the project does not otherwise carry.
    private static unsafe byte[]? ReadAll(IRandomAccessStream stream)
    {
        ulong size = stream.Size;
        if (size == 0 || size > MaxArtBytes || stream is not IWinRTObject native)
            return null;

        var iid = typeof(IStream).GUID;
        if (CreateStreamOverRandomAccessStream(native.NativeObject.ThisPtr, ref iid, out var reader) != 0 || reader == null)
            return null;

        try
        {
            var bytes = new byte[(int)size];
            int total = 0;
            fixed (byte* start = bytes)
            {
                while (total < bytes.Length)
                {
                    uint read = 0;
                    if (reader.Read(start + total, (uint)(bytes.Length - total), &read) < 0 || read == 0)
                        break;
                    total += (int)read;
                }
            }

            return total == bytes.Length ? bytes : null;
        }
        finally
        {
            Marshal.ReleaseComObject(reader);
        }
    }

    // Decodes the picture and redraws it, no larger than asked, into a bitmap
    // of its own. A bitmap made straight from a stream needs that stream for
    // as long as it lives; the redrawn one needs nothing.
    private static Bitmap? Decode(byte[] bytes, int maxPixels)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var source = new Bitmap(stream);

        // Its size is known before any of it is decoded, and decoding takes
        // four bytes a pixel. A picture too big to be a cover is left alone.
        if ((long)source.Width * source.Height > MaxArtPixels)
            return null;

        float shrink = Math.Min(1f, (float)maxPixels / Math.Max(source.Width, source.Height));
        int width = Math.Max(1, (int)MathF.Round(source.Width * shrink));
        int height = Math.Max(1, (int)MathF.Round(source.Height * shrink));

        var art = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(art);
            using var attributes = new ImageAttributes();

            // Without this the outermost pixels blend with nothing and come out darker.
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            return art;
        }
        catch
        {
            art.Dispose();
            throw;
        }
    }

    // Waits for work on another thread, but only so long. Work that is given
    // up on carries on unwatched, so a picture it ends with is disposed here.
    // Null when it ran out of time or failed.
    private async Task<T?> Within<T>(Task<T?> work, string what) where T : class
    {
        try
        {
            return await work.WaitAsync(ReadTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _ = work.ContinueWith(
                late =>
                {
                    if (late.Status == TaskStatus.RanToCompletion)
                        (late.Result as IDisposable)?.Dispose();
                    else
                        _ = late.Exception;
                },
                TaskScheduler.Default);
            LogOnce(what, new TimeoutException($"No answer within {ReadTimeout.TotalSeconds:0} seconds."));
            return null;
        }
        catch (Exception ex)
        {
            LogOnce(what, ex);
            return null;
        }
    }

    // A card re-reads on every change, so a failure that repeats would fill
    // the log. Each kind is written the first time only.
    private void LogOnce(string context, Exception ex)
    {
        lock (_logged)
        {
            if (!_logged.Add(context))
                return;
        }

        Log.Error(context, ex);
    }

    // ---- The name of the app that is playing -----------------------------------

    private static readonly Dictionary<string, string> SourceNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A name to show for the app behind a session, from the app ID the
    /// session carries: "Google Chrome" for "Chrome", "Spotify" for
    /// "Spotify.exe". Each app is looked up once, since the first look can
    /// take a moment. Never throws; an ID nothing is known about is tidied
    /// and shown as it is.
    /// </summary>
    internal static string SourceName(string? appId)
    {
        appId = appId?.Trim() ?? "";
        if (appId.Length == 0)
            return "";

        lock (SourceNames)
        {
            if (SourceNames.TryGetValue(appId, out string? known))
                return known;
        }

        string? name = null;
        try
        {
            name = appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? ExeName(appId) : StartMenuName(appId);
        }
        catch
        {
            // Any trouble finding a better name leaves the plain one.
        }

        name = string.IsNullOrWhiteSpace(name) ? PlainName(appId) : name.Trim();
        lock (SourceNames)
            SourceNames[appId] = name;
        return name;
    }

    // An app that sets no app ID goes by its exe, "Spotify.exe" or a path to
    // it. The description inside the exe is the app's name.
    private static string? ExeName(string appId)
    {
        if (AppMatch.ExePathOf(appId) is { } path)
            return File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileDescription : null;

        string? description = null;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(appId)))
        {
            using (process)
                description ??= AppMatch.Describe((uint)process.Id).Description;
        }

        return description;
    }

    // Any other ID is one the Start menu lists an app under, packaged or not,
    // so the Start menu's name for it is the one to show.
    private static string? StartMenuName(string appId)
    {
        var appsFolder = new Guid("1E87508D-89C2-42F0-8A7E-645A0F50CA58");
        var iid = typeof(IShellItem).GUID;
        if (SHCreateItemInKnownFolder(ref appsFolder, 0, appId, ref iid, out var item) != 0 || item == null)
            return null;

        try
        {
            if (item.GetDisplayName(0, out nint text) != 0 || text == 0)
                return null;

            try
            {
                return Marshal.PtrToStringUni(text);
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    // The readable part of an ID: "Spotify" from "Spotify.exe", "SpotifyMusic"
    // from "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify".
    private static string PlainName(string appId)
    {
        if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileNameWithoutExtension(appId);

        int bang = appId.IndexOf('!');
        if (bang <= 0)
            return appId;

        string package = appId[..bang];
        int publisher = package.LastIndexOf('_');
        if (publisher > 0)
            package = package[..publisher];
        return package[(package.LastIndexOf('.') + 1)..];
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _session = null;
            }

            MoveTimelineHandler();
            _manager = null;
        }
    }

    [DllImport("shcore.dll")]
    private static extern int CreateStreamOverRandomAccessStream(nint randomAccessStream, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IStream? stream);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemInKnownFolder(ref Guid folderId, uint flags, string itemName, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);
}

/// <summary>The classic COM stream, as far as reading from it goes.</summary>
[ComImport, Guid("0000000C-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal unsafe interface IStream
{
    [PreserveSig] int Read(byte* buffer, uint count, uint* read);
}

/// <summary>An item in the shell's namespace, as far as asking its name goes.</summary>
[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(nint bindContext, ref Guid handler, ref Guid iid, out nint result);
    [PreserveSig] int GetParent(out nint parent);
    [PreserveSig] int GetDisplayName(uint form, out nint name);
}
