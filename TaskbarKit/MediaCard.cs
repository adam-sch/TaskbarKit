using System.Drawing.Drawing2D;
using System.Globalization;

namespace TaskbarKit;

/// <summary>
/// What the media card shows. <paramref name="Loading"/> is true until the
/// first full reading is in; the card keeps room for the progress bar until
/// then, so it doesn't change size when the reading arrives.
/// </summary>
internal sealed record MediaModel(
    string Title,
    string Artist,
    string Album,
    string Source,
    bool Playing,
    TimeSpan Position,
    TimeSpan Duration,
    Bitmap? Art,
    bool CanPrevious,
    bool CanNext,
    bool CanPlayPause,
    bool CanSeek,
    bool Loading = false);

/// <summary>What the media card's controls do. <see cref="Seek"/> takes a share of the track, 0 to 1.</summary>
internal sealed record MediaActions(Action Previous, Action PlayPause, Action Next, Action<double> Seek);

/// <summary>
/// The card under what's playing: the cover, the title in full, the artist
/// and album, where playback has got to, and buttons for the previous track,
/// play or pause, and the next track. Where the app allows it, clicking or
/// dragging along the progress bar moves playback there.
///
/// Nothing is read until the card opens. It then reads the details once, and
/// again only when Windows reports a change. While something plays, the
/// position is worked out from the clock twice a second and the card drawn
/// again when the second shown changes; while paused nothing runs at all.
/// </summary>
internal sealed class MediaCard(MediaService media) : Card
{
    private const float ArtDips = 84f;

    // How long the cursor must rest on the bar, button still down, before a
    // drag counts as having stopped. A released button counts at once.
    private const long SeekSettleMs = 400;

    // How long the place asked for is shown before the app's own position is
    // trusted again, if the app never reports having moved.
    private const long SeekShownMs = 3000;

    // How long to wait before asking again after a read that came back empty
    // while something is playing.
    private const int RetryMs = 350;

    // Solid, so the button that matters most reads at a glance.
    private const string PlaySolid = "\uF5B0";
    private const string PauseSolid = "\uF8AE";

    private readonly object _sync = new();

    // Guarded by _sync. The picture in it belongs to the card.
    private MediaDetails? _details;
    private bool _loaded;

    private volatile bool _open;
    private volatile int _artPixels;
    private int _reading;
    private int _again;
    private int _wantArt;

    // The fields below are only touched on the UI thread.
    private double? _seekTo;
    private long _seekMovedAt;
    private long _seekSentAt;
    private DateTime _seekSentUtc;
    private string _drawnClock = "";
    private bool _ticking;

    public override bool HasContent => media.Current != null;

    public override int RefreshMs => _seekTo != null ? 100 : _ticking ? 500 : 0;

    public override void Opened()
    {
        _open = true;
        media.Changed += OnChanged;
    }

    public override void Closed()
    {
        _open = false;
        media.Changed -= OnChanged;
        lock (_sync)
        {
            _details?.Art?.Dispose();
            _details = null;
        }
    }

    public override bool Tick()
    {
        long now = Environment.TickCount64;
        if (_seekTo is double share)
        {
            if (_seekSentAt == 0)
            {
                // Sent once the drag has come to rest, not at every step of
                // it: an app may have to fetch the new place each time.
                if ((Control.MouseButtons & MouseButtons.Left) == 0 || now - _seekMovedAt >= SeekSettleMs)
                {
                    TimeSpan length;
                    lock (_sync)
                        length = _details?.Duration ?? TimeSpan.Zero;

                    if (length > TimeSpan.Zero)
                        media.Seek(length * share);
                    _seekSentAt = Math.Max(1, now);
                    _seekSentUtc = DateTime.UtcNow;
                }

                return false;
            }

            if (now - _seekSentAt < SeekShownMs)
                return false;

            _seekTo = null;
            return true;
        }

        lock (_sync)
            return _details is { } details && Clock(details.PositionAt(DateTime.UtcNow), details.Duration) != _drawnClock;
    }

    public override CardImage Render(float scale)
    {
        // The first drawing is the first time the size is known, so the
        // first reading starts here. Twice the size shown, so a wide picture
        // still fills the square once its sides are cut off.
        if (_artPixels == 0)
        {
            _artPixels = Math.Max(32, (int)MathF.Round(ArtDips * scale * 2f));
            Read(withArt: true);
        }

        lock (_sync)
        {
            var details = _details;

            // The app has answered the move, so its own position is right again.
            if (_seekTo != null && _seekSentAt != 0 && details != null && details.PositionAsOfUtc > _seekSentUtc)
                _seekTo = null;

            MediaModel model;
            if (details != null)
            {
                var position = _seekTo is double share ? details.Duration * share : details.PositionAt(DateTime.UtcNow);
                model = new MediaModel(details.Title, details.Artist, details.Album, details.Source, details.Playing,
                    position, details.Duration, details.Art, details.CanPrevious, details.CanNext, details.CanPlayPause, details.CanSeek);
                _drawnClock = Clock(position, details.Duration);
                _ticking = details.Playing && details.Duration > TimeSpan.Zero;
            }
            else
            {
                // Before the reading is in, what the panel already holds.
                var now = _loaded ? null : media.Current;
                model = new MediaModel(now?.Title ?? "", now?.Artist ?? "", "", "", now?.Playing ?? false,
                    TimeSpan.Zero, TimeSpan.Zero, null, false, false, false, false, Loading: now != null);
                _ticking = false;
            }

            return Draw(model, scale, new MediaActions(media.Previous, media.PlayPause, media.Next, SeekTo));
        }
    }

    private void SeekTo(double share)
    {
        _seekTo = Math.Clamp(share, 0, 1);
        _seekMovedAt = Environment.TickCount64;
        _seekSentAt = 0;
    }

    // ---- Reading ----------------------------------------------------------

    // Comes on a thread Windows is waiting on, and several at once when a
    // track changes.
    private void OnChanged(bool positionOnly)
    {
        if (_open)
            Read(withArt: !positionOnly);
    }

    // One reading at a time. A change that arrives during one is folded into
    // a single reading after it.
    private void Read(bool withArt)
    {
        if (withArt)
            Volatile.Write(ref _wantArt, 1);

        if (Interlocked.Exchange(ref _reading, 1) != 0)
        {
            Volatile.Write(ref _again, 1);
            return;
        }

        _ = Task.Run(ReadLoop);
    }

    private async Task ReadLoop()
    {
        try
        {
            do
            {
                Volatile.Write(ref _again, 0);
                bool withArt = Interlocked.Exchange(ref _wantArt, 0) != 0;
                var details = await media.ReadDetailsAsync(withArt ? _artPixels : 0).ConfigureAwait(false);

                // A session that is changing track can refuse a read for a
                // moment. The panel still has something playing, so that is
                // not "nothing playing": ask once more before believing it.
                if (details == null && _open && media.Current != null)
                {
                    await Task.Delay(RetryMs).ConfigureAwait(false);
                    if (_open)
                        details = await media.ReadDetailsAsync(withArt ? _artPixels : 0).ConfigureAwait(false);
                }

                Accept(details, withArt);
            }
            while (_open && Volatile.Read(ref _again) != 0);
        }
        catch (Exception ex)
        {
            Log.Error("Media card", ex);
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }

        // A change can land between the last check and the flag going down.
        if (_open && Volatile.Read(ref _again) != 0)
            Read(withArt: false);
    }

    private void Accept(MediaDetails? details, bool withArt)
    {
        bool needArt = false;
        lock (_sync)
        {
            if (!_open)
            {
                details?.Art?.Dispose();
                return;
            }

            var old = _details;
            if (details != null && details.Art == null && old?.Art != null && SameTrack(old, details))
            {
                // Read without the picture, or the picture didn't come this
                // time: the one already held is still the track's.
                details = details with { Art = old.Art };
            }
            else if (details != null && !withArt && (old == null || !SameTrack(old, details)))
            {
                // Told that only the position moved, but the track is another one.
                needArt = true;
            }

            if (old?.Art != null && !ReferenceEquals(old.Art, details?.Art))
                old.Art.Dispose();

            _details = details;
            _loaded = true;
        }

        if (needArt)
            Read(withArt: true);

        Redraw?.Invoke();
    }

    private static bool SameTrack(MediaDetails a, MediaDetails b) =>
        a.Title == b.Title && a.Artist == b.Artist && a.Album == b.Album && a.Source == b.Source;

    // ---- Drawing ----------------------------------------------------------

    /// <param name="actions">Null for a picture that answers nothing.</param>
    public static CardImage Draw(MediaModel model, float scale, MediaActions? actions)
    {
        using var fonts = new CardFonts(scale);
        int pad = fonts.Px(20);
        int width = fonts.Px(362);
        int right = width - pad;

        using var c = new CardCanvas(width, fonts.Px(330), fonts);

        if (model.Title.Length == 0)
        {
            int top = c.Heading("Nothing playing", null);
            c.BeginTile(top);
            c.Text("Play something and it shows here.", fonts.Body, pad, top + fonts.Px(10), Theme.Ink2);
            return c.Finish(c.EndTile(top + fonts.Px(10) + fonts.LineHeight(fonts.Body) + fonts.Px(11)));
        }

        int y = c.Heading(model.Playing ? "Now playing" : "Paused", model.Source);
        c.BeginTile(y);
        y += fonts.Px(12);

        // ---- The cover and what it is -------------------------------------

        int art = fonts.Px(ArtDips);
        var artBox = new Rectangle(pad, y, art, art);
        DrawArt(c, model.Art, artBox, fonts.Px(CardCanvas.ButtonRadius));

        int textLeft = artBox.Right + fonts.Px(14);
        int room = right - textLeft;
        string title = model.Title.Length > 300 ? model.Title[..300] : model.Title;
        var titleLines = CardFonts.Wrap(title, fonts.Lead, room, model.Artist.Length > 0 && model.Album.Length > 0 ? 2 : 3);
        int lead = fonts.LineHeight(fonts.Lead);
        int body = fonts.LineHeight(fonts.Body);
        int small = fonts.LineHeight(fonts.Small);
        int block = titleLines.Count * lead
            + (model.Artist.Length > 0 ? fonts.Px(3) + body : 0)
            + (model.Album.Length > 0 ? fonts.Px(2) + small : 0);

        int line = y + Math.Max(0, (art - block) / 2);
        foreach (string text in titleLines)
        {
            c.Text(text, fonts.Lead, textLeft, line, Theme.Ink);
            line += lead;
        }

        if (model.Artist.Length > 0)
        {
            line += fonts.Px(3);
            c.Text(CardFonts.Fit(model.Artist, fonts.Body, room), fonts.Body, textLeft, line, Theme.Ink2);
            line += body;
        }

        if (model.Album.Length > 0)
        {
            line += fonts.Px(2);
            c.Text(CardFonts.Fit(model.Album, fonts.Small, room), fonts.Small, textLeft, line, Theme.Ink3);
        }

        y = c.EndTile(y + art + fonts.Px(12));

        // ---- Where playback has got to ------------------------------------

        c.BeginTile(y);
        y += fonts.Px(9);

        bool timed = model.Duration > TimeSpan.Zero;
        if (timed || model.Loading)
        {
            int rowTall = fonts.Px(20);
            bool hours = model.Duration.TotalHours >= 1;
            string at = timed ? Time(model.Position, hours) : "";
            string length = timed ? Time(model.Duration, hours) : "";
            int figure = CardFonts.Width(hours ? "0:00:00" : "00:00", fonts.Small) + fonts.Px(2);
            int barLeft = pad + figure + fonts.Px(8);
            int barRight = right - figure - fonts.Px(8);
            int thick = Math.Max(3, fonts.Px(4));
            double share = timed ? Math.Clamp(model.Position / model.Duration, 0, 1) : 0;

            c.TextRow(at, fonts.Small, pad, y, rowTall, Theme.Ink2);
            c.TextRowRight(length, fonts.Small, right, y, rowTall, Theme.Ink3);
            c.Bar(barLeft, y + (rowTall - thick) / 2, barRight - barLeft, thick, share, model.Playing ? Theme.Tune : Theme.Ink3);
            if (timed && model.CanSeek)
            {
                c.Knob(barLeft, barRight, y + rowTall / 2, (float)share, fonts.Px(10), model.Playing ? Theme.Ink : Theme.Ink2);
                if (actions != null)
                    c.Hit(new Rectangle(barLeft, y, barRight - barLeft, rowTall), slide: actions.Seek);
            }

            y += rowTall + fonts.Px(8);
        }

        // ---- Previous, play or pause, next --------------------------------

        int big = fonts.Px(36);
        int side = fonts.Px(32);
        int gap = fonts.Px(14);
        int centre = width / 2;
        var play = new Rectangle(centre - big / 2, y, big, big);
        var previous = new Rectangle(play.Left - gap - side, y + (big - side) / 2, side, side);
        var next = new Rectangle(play.Right + gap, previous.Top, side, side);

        SideButton(c, Glyphs.Previous, previous, model.CanPrevious, actions?.Previous);
        SideButton(c, Glyphs.Next, next, model.CanNext, actions?.Next);

        // The one that matters most is the one filled in.
        c.Fill(play, model.CanPlayPause ? Theme.Fill : Theme.Lifted, big / 2f);
        int playGlyph = fonts.Px(14);
        c.Glyph(model.Playing ? PauseSolid : PlaySolid, Centred(play, playGlyph), model.CanPlayPause ? Theme.Ground : Theme.Dim);
        if (model.CanPlayPause && actions != null)
            c.Hit(play, actions.PlayPause, round: true);

        return c.Finish(c.EndTile(y + big + fonts.Px(11)));
    }

    private static void SideButton(CardCanvas c, string glyph, Rectangle box, bool enabled, Action? click)
    {
        c.Fill(box, Theme.Lifted, box.Width / 2f);
        c.Glyph(glyph, Centred(box, c.Px(12)), enabled ? Theme.Ink : Theme.Dim);
        if (enabled && click != null)
            c.Hit(box, click, round: true);
    }

    // The cover fills a rounded square, cut at the sides or top and bottom
    // when it isn't square itself. With no cover, a note on a raised square.
    private static void DrawArt(CardCanvas c, Bitmap? art, Rectangle box, int radius)
    {
        if (art == null || art.Width < 1 || art.Height < 1)
        {
            c.Fill(box, Theme.Lifted, radius);
            c.Glyph(Glyphs.MusicNote, Centred(box, box.Width * 2 / 5), Theme.Ink3);
            return;
        }

        int side = Math.Min(art.Width, art.Height);
        var from = new Rectangle((art.Width - side) / 2, (art.Height - side) / 2, side, side);

        var g = c.G;
        var state = g.Save();
        try
        {
            using var shape = CardCanvas.Rounded(box, radius);
            g.SetClip(shape, CombineMode.Intersect);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            // A cover with see-through parts, an app's icon for one, sits on the raised grey.
            using (var back = new SolidBrush(Theme.Lifted))
                g.FillRectangle(back, box);
            g.DrawImage(art, box, from, GraphicsUnit.Pixel);
        }
        finally
        {
            g.Restore(state);
        }

        c.Outline(box, Color.FromArgb(40, 255, 255, 255), radius);
    }

    private static RectangleF Centred(Rectangle box, int size) =>
        new(box.Left + (box.Width - size) / 2f, box.Top + (box.Height - size) / 2f, size, size);

    // What the progress row says, which is what decides whether a tick has
    // anything new to draw.
    private static string Clock(TimeSpan position, TimeSpan duration) =>
        duration > TimeSpan.Zero ? Time(position, duration.TotalHours >= 1) : "";

    private static string Time(TimeSpan time, bool hours)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;

        return hours
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes}:{time.Seconds:00}");
    }
}
