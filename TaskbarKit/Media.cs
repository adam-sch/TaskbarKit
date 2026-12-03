using Windows.Media.Control;

// The media session API arrived in Windows 10 1809. TaskbarKit is for Windows
// 11; on anything older the first call fails inside Start's try and the panel
// simply shows nothing playing.
#pragma warning disable CA1416

namespace TaskbarKit;

/// <summary>What is playing, as the panel shows it.</summary>
internal sealed record MediaView(string Title, string Artist, bool Playing);

/// <summary>
/// The media session Windows shows in its own media flyout: the app playing
/// now, or the one last played. Gives what is playing and the play, pause and
/// skip controls, the same ones media keys use. No app needs to know about
/// TaskbarKit.
/// </summary>
internal sealed class MediaService : IDisposable
{
    private readonly object _gate = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private volatile MediaView? _current;
    private bool _disposed;

    /// <summary>What is playing or paused now, or null when no app has a media session. Read from any thread.</summary>
    public MediaView? Current => _current;

    public void Start()
    {
        _ = Task.Run(async () =>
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
        }

        _ = ReadAsync(session);
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => _ = ReadAsync(sender);

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => _ = ReadAsync(sender);

    private async Task ReadAsync(GlobalSystemMediaTransportControlsSession? session)
    {
        if (session == null)
        {
            _current = null;
            return;
        }

        try
        {
            var properties = await session.TryGetMediaPropertiesAsync();
            bool playing = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            string title = properties?.Title?.Trim() ?? "";
            string artist = (properties?.Artist ?? properties?.AlbumArtist ?? "").Trim();

            // An app can hold a session with nothing in it, such as a browser tab that played once.
            // A late answer from a session that is no longer current is dropped.
            if (_session?.SourceAppUserModelId == session.SourceAppUserModelId)
                _current = title.Length > 0 ? new MediaView(title, artist, playing) : null;
        }
        catch (Exception ex)
        {
            Log.Error("Reading what is playing", ex);
        }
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

            _manager = null;
        }
    }
}
