using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace TaskbarKit;

/// <summary>What the sound card shows. Levels run from 0 to 1. <paramref name="HasDevice"/> is false with nothing to play sound on.</summary>
/// <param name="MicMuted">Null with no microphone.</param>
/// <param name="MicsOpen">The list of microphones to choose from is unfolded.</param>
/// <param name="MoreApps">How many apps have sound and no row of their own.</param>
internal sealed record VolumeModel(
    string DeviceName,
    string Glyph,
    float Level,
    bool Muted,
    IReadOnlyList<VolumeModel.Output> Outputs,
    IReadOnlyList<VolumeModel.App> Apps,
    bool? MicMuted,
    string? MicHotkey,
    IReadOnlyList<VolumeModel.Mic> Mics,
    bool MicsOpen = false,
    int MoreApps = 0,
    bool HasDevice = true)
{
    internal sealed record Output(string Name, string Detail, bool Current, bool Headphones);

    internal sealed record Mic(string Name, string Detail, bool Current);

    /// <param name="Active">Making sound now, rather than only holding a session open.</param>
    internal sealed record App(string Name, Bitmap? Icon, float Level, bool Muted, bool Active);
}

/// <summary>What the places on the sound card do. Outputs, apps and microphones are named by their row.</summary>
internal sealed record VolumeActions(
    Action<int> StepMaster,
    Action<double> SetMaster,
    Action ToggleMute,
    Action<int> SwitchTo,
    Action<int, int> StepApp,
    Action<int, double> SetApp,
    Action<int> ToggleApp,
    Action ToggleMic,
    Action FoldMics,
    Action<int> SwitchMic,
    Action OpenMixer,
    Action OpenSettings);

/// <summary>What the sound card needs from the rest of the app.</summary>
internal sealed record VolumeCardHost(
    AudioService Audio,
    Func<AppConfig> Config,
    Action<AudioDevice> SwitchTo,
    Action<AudioDevice> SwitchMic,
    Action ToggleMic,
    Func<string?> MicHotkey,
    Action OpenMixer,
    Action Refresh);

/// <summary>
/// The microphones as the open sound card knows them, and whether the list of
/// them is unfolded. While a slider is dragged the row and the list stay as
/// they are: one coming or going would change the card's height, and end the drag.
/// </summary>
internal sealed class MicChoice
{
    /// <summary>Whether the current one is muted, or null with no microphone.</summary>
    public bool? Muted { get; private set; }

    public IReadOnlyList<AudioDevice> Devices { get; private set; } = [];

    public string? CurrentId { get; private set; }

    public bool Open { get; private set; }

    /// <param name="muted">The mute state now, or null with no microphone.</param>
    /// <param name="devices">Reads the connected ones. Not asked with no microphone, or while <paramref name="held"/>.</param>
    /// <param name="current">Reads the default one, on the same terms.</param>
    /// <param name="held">A slider is being dragged.</param>
    public void Read(bool? muted, Func<IReadOnlyList<AudioDevice>> devices, Func<AudioDevice?> current, bool held)
    {
        if (held)
        {
            // Muting changes no heights, so that much still follows.
            if (Muted != null && muted != null)
                Muted = muted;
            return;
        }

        Muted = muted;
        Devices = muted != null ? devices() : [];
        CurrentId = muted != null ? current()?.Id : null;

        // With nothing left to choose between there is no mark to fold it with.
        if (Devices.Count < 2)
            Open = false;
    }

    private long _openedAt;

    /// <summary>Unfolds the list, or folds it again.</summary>
    /// <param name="now">The time in milliseconds, on any clock <see cref="Pick"/> is given too.</param>
    public void Fold(long now)
    {
        Open = !Open && Devices.Count > 1;
        _openedAt = now;
    }

    /// <summary>
    /// The one on a row of the list, which folds: the choice is made. Null for
    /// no such row, and for the second half of a double-click on the mark:
    /// over a taskbar at the bottom the card grows upwards, which puts a row
    /// of the list where the mark was.
    /// </summary>
    public AudioDevice? Pick(int index, long now)
    {
        if (index < 0 || index >= Devices.Count || now - _openedAt < SystemInformation.DoubleClickTime)
            return null;

        Open = false;
        return Devices[index];
    }
}

/// <summary>
/// The card under the panel's volume: the main volume as a slider, the
/// outputs to switch between, each app that has sound with a slider of its
/// own, and the microphone, with a list of the others when there are any. The wheel works on whatever row it is over.
///
/// While it is open it checks twice a second whether anything it shows has
/// changed elsewhere, and looks for apps that have started or stopped playing
/// every two seconds. Closed, it does nothing.
/// </summary>
internal sealed class VolumeCard(VolumeCardHost host) : Card
{
    private const int MostApps = 6;
    private const long AppsMaxAgeMs = 2000;

    private sealed class AppSound
    {
        public required string Name { get; init; }
        public Bitmap? Icon { get; init; }
        public bool Active { get; set; }
        public List<ISimpleAudioVolume> Volumes { get; } = new();
    }

    private List<AppSound> _apps = new();
    private List<AudioDevice> _outputs = new();
    private int _moreApps;
    private MicChoice _mics = new();
    private long _appsReadAt;

    // Set as a slider is moved, and true until the button is let go. The
    // button alone doesn't say: a click acts while it is still down.
    private bool _sliding;
    private string _drawn = "";

    public override int RefreshMs => 500;

    public override void Opened() => ReadApps();

    public override void Closed()
    {
        Replace(new List<AppSound>());
        _outputs = new List<AudioDevice>();
        _moreApps = 0;

        // Folded again when the card next opens.
        _mics = new MicChoice();
        _sliding = false;
    }

    // The sessions a row holds are let go of as the row goes, rather than left
    // for the garbage collector: each is a handle that stays open until then.
    private void Replace(List<AppSound> apps)
    {
        var old = _apps;
        _apps = apps;
        Release(old);
    }

    private static void Release(IEnumerable<AppSound> apps)
    {
        foreach (var app in apps)
            AudioSessions.Release(app.Volumes);
    }

    public override bool Tick()
    {
        if (Control.MouseButtons == MouseButtons.None && Environment.TickCount64 - _appsReadAt >= AppsMaxAgeMs)
            ReadApps();

        return Signature(Build()) != _drawn;
    }

    public override CardImage Render(float scale)
    {
        var model = Build();
        _drawn = Signature(model);

        var actions = new VolumeActions(
            StepMaster: StepMaster,
            SetMaster: level =>
            {
                _sliding = true;
                SetMaster((float)level);
            },
            ToggleMute: () =>
            {
                if (host.Audio.GetMute() is bool muted)
                    host.Audio.SetMute(!muted);
                host.Refresh();
            },
            SwitchTo: index =>
            {
                if (index >= 0 && index < _outputs.Count)
                    host.SwitchTo(_outputs[index]);
            },
            StepApp: (index, notches) =>
            {
                if (App(index) is { } app && Level(app) is float level)
                    SetLevel(app.Volumes, Stepped(level, notches), unmute: notches > 0);
            },
            SetApp: (index, level) =>
            {
                _sliding = true;
                if (App(index) is { } app)
                    SetLevel(app.Volumes, (float)level, unmute: level > 0);
            },
            ToggleApp: index =>
            {
                if (App(index) is not { } app)
                    return;

                bool muted = Muted(app);
                var context = Guid.Empty;
                foreach (var volume in app.Volumes)
                    volume.SetMute(!muted, ref context);
            },
            ToggleMic: host.ToggleMic,
            FoldMics: () => _mics.Fold(Environment.TickCount64),
            SwitchMic: index =>
            {
                if (_mics.Pick(index, Environment.TickCount64) is { } mic)
                    host.SwitchMic(mic);
            },
            OpenMixer: () =>
            {
                Dismiss?.Invoke();
                host.OpenMixer();
            },
            OpenSettings: () =>
            {
                Dismiss?.Invoke();
                Launch("ms-settings:sound");
            });

        return Draw(model, scale, actions);
    }

    // ---- Reading ----------------------------------------------------------

    private VolumeModel Build()
    {
        var audio = host.Audio;
        var config = host.Config();
        var active = audio.GetActiveOutputs();
        var current = audio.GetDefaultOutput();
        bool muted = audio.GetMute() == true;

        // Devices in the swap list come first, in its order, then the rest.
        var listed = Switcher.Configured(config).Select(reference => Switcher.Resolve(reference, active)).OfType<AudioDevice>().ToList();
        _outputs = listed.Concat(active.Where(device => !listed.Any(l => l.Id == device.Id))).DistinctBy(device => device.Id).ToList();

        bool Headphones(AudioDevice device) => Switcher.IsHeadphones(Switcher.FindRef(config, device, active), device.Name);

        var outputs = _outputs.Select(device =>
        {
            var (name, detail) = Parts(device.Name);
            return new VolumeModel.Output(name, detail, device.Id == current?.Id, Headphones(device));
        }).ToList();

        var apps = _apps.Select(app => new VolumeModel.App(app.Name, app.Icon, Level(app) ?? 0f, Muted(app), app.Active)).ToList();

        _sliding &= Control.MouseButtons != MouseButtons.None;
        _mics.Read(audio.GetMicMute(), audio.GetActiveInputs, audio.GetDefaultInput, held: _sliding);
        var mics = _mics.Devices.Select(device =>
        {
            var (name, detail) = Parts(device.Name);
            return new VolumeModel.Mic(name, detail, device.Id == _mics.CurrentId);
        }).ToList();

        string glyph = muted ? Glyphs.Mute : current != null && Headphones(current) ? Glyphs.Headphones : Glyphs.Speakers;
        return new VolumeModel(
            current != null ? Switcher.ShortName(current.Name) : "No playback device",
            glyph,
            audio.GetVolume() ?? 0f,
            muted,
            outputs,
            apps,
            _mics.Muted,
            host.MicHotkey(),
            mics,
            _mics.Open,
            _moreApps,
            HasDevice: current != null);
    }

    /// <summary>"Headphones (USB Audio DAC)" is "Headphones", and more quietly "USB Audio DAC".</summary>
    internal static (string Name, string Detail) Parts(string deviceName)
    {
        string name = Switcher.ShortName(deviceName);
        return (name, deviceName.Length > name.Length ? deviceName[name.Length..].Trim().Trim('(', ')') : "");
    }

    /// <summary>
    /// What the microphone's row calls the current one. The row already says
    /// "Microphone", so one with no more name than that, or with the same name
    /// as another, goes by the device it is on. Null when it isn't known.
    /// </summary>
    internal static string? Which(IReadOnlyList<VolumeModel.Mic> mics)
    {
        if (mics.FirstOrDefault(mic => mic.Current) is not { } current)
            return null;

        bool plain = current.Name.Equals("Microphone", StringComparison.OrdinalIgnoreCase)
            || mics.Count(mic => mic.Name.Equals(current.Name, StringComparison.OrdinalIgnoreCase)) > 1;
        return plain && current.Detail.Length > 0 ? current.Detail : current.Name;
    }

    // Everything the card draws, as text, so a tick with nothing new draws nothing.
    private static string Signature(VolumeModel model)
    {
        var text = new System.Text.StringBuilder();
        text.Append(model.DeviceName).Append('|').Append(Percent(model.Level)).Append(model.Muted ? 'm' : '-').Append(model.MicMuted).Append('|');
        foreach (var output in model.Outputs)
            text.Append(output.Name).Append(output.Current ? '*' : ' ').Append(';');
        text.Append('|');
        foreach (var app in model.Apps)
            text.Append(app.Name).Append(Percent(app.Level)).Append(app.Muted ? 'm' : '-').Append(app.Active ? 'a' : '-').Append(';');
        text.Append(model.MoreApps).Append('|').Append(model.MicsOpen ? 'o' : '-');
        foreach (var mic in model.Mics)
            text.Append(mic.Name).Append(mic.Detail).Append(mic.Current ? '*' : ' ').Append(';');
        return text.ToString();
    }

    /// <summary>The apps that have a sound session, the ones playing now first, one row per app.</summary>
    private void ReadApps()
    {
        _appsReadAt = Environment.TickCount64;
        try
        {
            var apps = new List<AppSound>();
            uint self = (uint)Environment.ProcessId;
            foreach (var session in AudioSessions.Snapshot())
            {
                if (session.ProcessId == self)
                    continue;

                var info = AppMatch.Describe(session.ProcessId);
                string name = NameOf(session.ProcessId, info);
                var app = apps.Find(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
                if (app == null)
                {
                    app = new AppSound { Name = name, Icon = AppIcons.For(info.ExePath) };
                    apps.Add(app);
                }

                app.Active |= session.Active;
                app.Volumes.Add(session.Volume);
            }

            var sorted = apps
                .OrderByDescending(app => app.Active)
                .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            // Once the card is showing, a row stays where it is and a new app
            // goes after the rest, so nothing moves from under the cursor.
            if (_apps.Count > 0)
            {
                var shown = _apps;
                int Place(AppSound app)
                {
                    int at = shown.FindIndex(old => string.Equals(old.Name, app.Name, StringComparison.OrdinalIgnoreCase));
                    return at >= 0 ? at : int.MaxValue;
                }

                sorted = sorted.OrderBy(Place).ToList();
            }

            Release(sorted.Skip(MostApps));
            Replace(sorted.Take(MostApps).ToList());
            _moreApps = Math.Max(0, sorted.Count - MostApps);
        }
        catch (Exception ex)
        {
            Log.Error("Listing apps with sound", ex);
            Replace(new List<AppSound>());
            _moreApps = 0;
        }
    }

    private static string NameOf(uint processId, ProcessInfo info)
    {
        if (!string.IsNullOrWhiteSpace(info.Description))
            return info.Description;
        if (!string.IsNullOrWhiteSpace(info.Product))
            return info.Product;
        if (info.ExePath != null)
            return Path.GetFileNameWithoutExtension(info.ExePath);

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName;
        }
        catch
        {
            return "Another app";
        }
    }

    private AppSound? App(int index) => index >= 0 && index < _apps.Count ? _apps[index] : null;

    private static float? Level(AppSound app) =>
        app.Volumes.Count > 0 && app.Volumes[0].GetMasterVolume(out float level) == 0 ? level : null;

    private static bool Muted(AppSound app) =>
        app.Volumes.Count > 0 && app.Volumes[0].GetMute(out bool muted) == 0 && muted;

    // ---- Changing ---------------------------------------------------------

    private int Step => Math.Clamp(host.Config().Wheel.StepPercent, 1, 25);

    private float Stepped(float level, int notches) =>
        Math.Clamp(MathF.Round(level * 100f) + notches * Step, 0f, 100f) / 100f;

    private void StepMaster(int notches)
    {
        if (host.Audio.GetVolume() is not float level)
            return;

        host.Audio.SetVolume(Stepped(level, notches));

        // Turning it up says you want to hear it.
        if (notches > 0 && host.Audio.GetMute() == true)
            host.Audio.SetMute(false);

        // The figure on the taskbar follows at once rather than at its next reading.
        host.Refresh();
    }

    private void SetMaster(float level)
    {
        host.Audio.SetVolume(MathF.Round(level * 100f) / 100f);
        if (level > 0 && host.Audio.GetMute() == true)
            host.Audio.SetMute(false);
        host.Refresh();
    }

    /// <summary>
    /// Sets an app's level, on every session it has. Only turning it up, or
    /// putting it somewhere by hand, says you want to hear it: turning a muted
    /// app down must not make it sound.
    /// </summary>
    internal static void SetLevel(IEnumerable<ISimpleAudioVolume> volumes, float level, bool unmute)
    {
        var context = Guid.Empty;
        level = MathF.Round(Math.Clamp(level, 0f, 1f) * 100f) / 100f;
        foreach (var volume in volumes)
        {
            volume.SetMasterVolume(level, ref context);
            if (unmute && level > 0)
                volume.SetMute(false, ref context);
        }
    }

    private static void Launch(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Launching {target}", ex);
        }
    }

    // ---- Drawing ----------------------------------------------------------

    private static int Percent(float level) => (int)MathF.Round(Math.Clamp(level, 0f, 1f) * 100f);

    /// <param name="actions">Null for a picture that answers nothing.</param>
    public static CardImage Draw(VolumeModel model, float scale, VolumeActions? actions)
    {
        using var fonts = new CardFonts(scale);
        int pad = fonts.Px(20);
        int width = fonts.Px(342);
        int row = fonts.Px(CardCanvas.RowDips);
        int right = width - pad;
        int figure = fonts.Px(42);

        // Tall enough for every row there is; Finish keeps what was used.
        int rows = model.Outputs.Count + model.Apps.Count + (model.MoreApps > 0 ? 1 : 0) + (model.MicsOpen ? model.Mics.Count : 0);
        using var c = new CardCanvas(width, fonts.Px(310) + row * rows, fonts);
        int y = c.Heading("Sound", model.HasDevice ? model.DeviceName : null);

        // ---- The main volume ----------------------------------------------

        c.BeginTile(y);
        y += fonts.Px(3);
        int big = fonts.Px(34);
        int icon = fonts.Px(18);
        int barLeft = pad + icon + fonts.Px(12);
        int barRight = right - figure;
        if (!model.HasDevice)
        {
            // Said where the slider would be: one that moves nothing looks as if it works.
            c.Glyph(Glyphs.Speakers, new RectangleF(pad, y + (big - icon) / 2f, icon, icon), Theme.Alert);
            c.TextRow(CardFonts.Fit(model.DeviceName, fonts.Strong, right - barLeft), fonts.Strong, barLeft, y, big, Theme.Alert);
        }
        else
        {
            c.Glyph(model.Glyph, new RectangleF(pad, y + (big - icon) / 2f, icon, icon), model.Muted ? Theme.Ink3 : Theme.Ink);

            int thick = fonts.Px(6);
            c.Bar(barLeft, y + (big - thick) / 2, barRight - barLeft, thick, model.Level, model.Muted ? Theme.Dim : Theme.Sound);
            c.Knob(barLeft, barRight, y + big / 2, model.Level, fonts.Px(12), model.Muted ? Theme.Ink3 : Theme.Ink);
            c.TextRowRight(model.Muted ? "Muted" : $"{Percent(model.Level)}%", fonts.Strong, right, y, big, model.Muted ? Theme.Ink3 : Theme.Ink);

            if (actions != null)
            {
                c.Hit(new Rectangle(0, y, width, big), wheel: actions.StepMaster);
                c.Hit(new Rectangle(pad - fonts.Px(4), y, icon + fonts.Px(10), big), actions.ToggleMute);
                c.Hit(new Rectangle(barLeft, y + fonts.Px(4), barRight - barLeft, big - fonts.Px(8)), slide: actions.SetMaster);
            }
        }

        y = c.EndTile(y + big + fonts.Px(3));

        // ---- Outputs ------------------------------------------------------

        if (model.Outputs.Count > 0)
        {
            c.BeginTile(y);
            y = c.Label("Output", pad, y + fonts.Px(8));
            for (int i = 0; i < model.Outputs.Count; i++)
            {
                var output = model.Outputs[i];
                int index = i;
                DeviceRow(c, output.Headphones ? Glyphs.Headphones : Glyphs.Speakers, output.Name, output.Detail, output.Current, y, row,
                    actions != null && !output.Current ? () => actions.SwitchTo(index) : null);
                y += row;
            }

            y = c.EndTile(y + fonts.Px(4));
        }

        // ---- Apps ---------------------------------------------------------

        if (model.Apps.Count > 0)
        {
            c.BeginTile(y);
            y = c.Label("Apps", pad, y + fonts.Px(8));
            int small = fonts.Px(16);
            int nameWidth = fonts.Px(112);
            int appBarLeft = pad + small + fonts.Px(10) + nameWidth + fonts.Px(10);
            int slim = fonts.Px(4);
            for (int i = 0; i < model.Apps.Count; i++)
            {
                var app = model.Apps[i];
                int index = i;

                // Blue while it plays, grey while it only could, and darker still when muted.
                Color level = app.Muted ? Theme.Dim : app.Active ? Theme.Sound : Theme.Ink3;
                Color ink = app.Muted ? Theme.Ink3 : app.Active ? Theme.Ink : Theme.Ink2;

                var iconBox = new Rectangle(pad, y + (row - small) / 2, small, small);
                if (app.Icon != null)
                {
                    var state = c.G.Save();
                    c.G.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    c.G.DrawImage(app.Icon, iconBox);
                    c.G.Restore(state);
                }
                else
                {
                    c.Glyph(Glyphs.MusicNote, iconBox, Theme.Ink3);
                }

                int x = pad + small + fonts.Px(10);
                c.TextRow(CardFonts.Fit(app.Name, fonts.Body, nameWidth), fonts.Body, x, y, row, ink);

                c.Bar(appBarLeft, y + (row - slim) / 2, barRight - appBarLeft, slim, app.Level, level);
                c.Knob(appBarLeft, barRight, y + row / 2, app.Level, fonts.Px(10), app.Muted ? Theme.Dim : app.Active ? Theme.Ink : Theme.Ink2);
                c.TextRowRight(app.Muted ? "Muted" : $"{Percent(app.Level)}%", fonts.Small, right, y, row, app.Muted ? Theme.Ink3 : Theme.Ink2);

                if (actions != null)
                {
                    c.Hit(new Rectangle(0, y, width, row), wheel: notches => actions.StepApp(index, notches));
                    c.Hit(new Rectangle(pad - fonts.Px(6), y, appBarLeft - pad - fonts.Px(2), row), () => actions.ToggleApp(index));
                    c.Hit(new Rectangle(appBarLeft, y + fonts.Px(2), barRight - appBarLeft, row - fonts.Px(4)), slide: along => actions.SetApp(index, along));
                }

                y += row;
            }

            // The rest are one click away, so a quiet line does for them.
            if (model.MoreApps > 0)
            {
                c.TextRow($"{model.MoreApps} more {(model.MoreApps == 1 ? "app" : "apps")} in the volume mixer", fonts.Small, pad + small + fonts.Px(10), y, row, Theme.Ink3);
                if (actions != null)
                    c.Hit(new Rectangle(pad - fonts.Px(6), y, width - 2 * pad + fonts.Px(12), row), actions.OpenMixer);
                y += row;
            }

            y = c.EndTile(y + fonts.Px(4));
        }

        // ---- Microphone and the ways out ----------------------------------

        if (model.MicMuted is bool micMuted)
        {
            c.BeginTile(y);
            y = MicRow(c, model, micMuted, y + fonts.Px(4), row, actions);
            if (model.MicsOpen)
            {
                for (int i = 0; i < model.Mics.Count; i++)
                {
                    // The one with the tick answers too: it may not be the one
                    // for calls yet, and clicking it is a way to fold the list.
                    var mic = model.Mics[i];
                    int index = i;
                    DeviceRow(c, Glyphs.Microphone, mic.Name, mic.Detail, mic.Current, y, row, actions != null ? () => actions.SwitchMic(index) : null);
                    y += row;
                }
            }

            y = c.EndTile(y + fonts.Px(4));
        }

        // The ways out sit on the ground, as wide as the tiles above them.
        int edge = c.Edge;
        int gap = fonts.Px(8);
        int half = (width - 2 * edge - gap) / 2;
        int tall = fonts.Px(CardCanvas.ButtonDips);
        c.Button("Volume mixer", new Rectangle(edge, y, half, tall), actions?.OpenMixer);
        c.Button("Sound settings", new Rectangle(edge + half + gap, y, width - 2 * edge - half - gap, tall), actions?.OpenSettings);
        y += tall;

        return c.Finish(y + edge);
    }

    /// <summary>A device to choose: its name, more quietly what it is on, and a tick when it is the one in use.</summary>
    private static void DeviceRow(CardCanvas c, string glyph, string name, string detail, bool current, int y, int row, Action? click)
    {
        var fonts = c.Fonts;
        int pad = fonts.Px(20);
        int right = c.Width - pad;
        int small = fonts.Px(16);
        var font = current ? fonts.Strong : fonts.Body;

        c.Glyph(glyph, new RectangleF(pad, y + (row - small) / 2f, small, small), current ? Theme.Ink : Theme.Ink3);
        int x = pad + small + fonts.Px(10);
        int room = right - fonts.Px(22) - x;
        string shown = CardFonts.Fit(name, font, room);
        c.TextRow(shown, font, x, y, row, current ? Theme.Ink : Theme.Ink2);

        int used = CardFonts.Width(shown, font) + fonts.Px(8);
        if (detail.Length > 0 && room - used > fonts.Px(50))
            c.TextBeside(CardFonts.Fit(detail, fonts.Small, room - used), fonts.Small, font, x + used, y, row, Theme.Ink3);

        if (current)
        {
            int tick = fonts.Px(12);
            c.Glyph(Glyphs.Check, new RectangleF(right - tick, y + (row - tick) / 2f, tick, tick), Theme.Ink);
        }

        if (click != null)
            c.Hit(new Rectangle(pad - fonts.Px(6), y, right - pad + fonts.Px(12), row), click);
    }

    /// <summary>
    /// The microphone's row: which one it is, the hotkey, and whether it is on.
    /// Clicking it mutes. With others to choose from, the name has a mark
    /// beside it and is a place of its own, which unfolds the list of them.
    /// Returns where the next row starts.
    /// </summary>
    private static int MicRow(CardCanvas c, VolumeModel model, bool muted, int y, int row, VolumeActions? actions)
    {
        var fonts = c.Fonts;
        int pad = fonts.Px(20);
        int right = c.Width - pad;
        int small = fonts.Px(16);
        c.Glyph(muted ? Glyphs.MicrophoneOff : Glyphs.Microphone, new RectangleF(pad, y + (row - small) / 2f, small, small), muted ? Theme.Alert : Theme.Ink2);
        int x = pad + small + fonts.Px(10);
        c.TextRow("Microphone", fonts.Body, x, y, row, Theme.Ink);
        c.TextRowRight(muted ? "Muted" : "On", fonts.Body, right, y, row, muted ? Theme.Alert : Theme.Ink2);

        // Room is kept for the longer word, so muting moves nothing.
        int end = right - Math.Max(CardFonts.Width("Muted", fonts.Body), CardFonts.Width("On", fonts.Body)) - fonts.Px(10);
        if (model.MicHotkey != null)
        {
            end -= fonts.KeyWidth(model.MicHotkey);
            c.Key(model.MicHotkey, end, y, row);
            end -= fonts.Px(10);
        }

        string? which = Which(model.Mics);
        bool choice = model.Mics.Count > 1;
        int foot = y + row;
        Rectangle place = Rectangle.Empty;
        if (which != null || choice)
        {
            which ??= "Choose";
            int mark = choice ? fonts.Px(9) : 0;
            int beside = choice ? mark + fonts.Px(6) : 0;
            int left = x + CardFonts.Width("Microphone", fonts.Body) + fonts.Px(10);
            int room = end - left - beside;
            int tall = fonts.LineHeight(fonts.Small);

            // A long hotkey leaves too little to tell one name from another,
            // so then the name has a line to itself.
            bool below = room < fonts.Px(80) && CardFonts.Width(which, fonts.Small) > room;
            if (below)
            {
                left = x;
                room = right - left - beside;
                foot += tall + fonts.Px(2);
            }

            string name = CardFonts.Fit(which, fonts.Small, room);
            int top = y + row - fonts.Px(3);
            if (below)
                c.Text(name, fonts.Small, left, top, Theme.Ink3);
            else
                c.TextBeside(name, fonts.Small, fonts.Body, left, y, row, Theme.Ink3);

            if (choice)
            {
                int after = left + CardFonts.Width(name, fonts.Small) + fonts.Px(6);
                float middle = below ? top + tall / 2f : y + row / 2f;
                c.Glyph(model.MicsOpen ? Glyphs.ChevronUp : Glyphs.ChevronDown, new RectangleF(after, middle - mark / 2f + fonts.Px(1), mark, mark), Theme.Ink2);
                place = Rectangle.FromLTRB(left - fonts.Px(6), below ? top - fonts.Px(2) : y + fonts.Px(2), after + mark + fonts.Px(6), below ? foot : y + row - fonts.Px(2));
            }
        }

        if (actions != null)
        {
            c.Hit(new Rectangle(pad - fonts.Px(6), y, right - pad + fonts.Px(12), foot - y), actions.ToggleMic);
            if (choice)
                c.Hit(place, actions.FoldMics);
        }

        return foot;
    }
}

/// <summary>
/// App icons for the sound card, read from the app's exe once and kept. An
/// icon is a few kilobytes, and the same handful of apps come up every time.
/// </summary>
internal static class AppIcons
{
    private const int Most = 64;
    private static readonly Dictionary<string, Bitmap?> Kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The exe's icon, or null when it has none. The picture belongs to the cache.</summary>
    public static Bitmap? For(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath))
            return null;

        lock (Kept)
        {
            if (Kept.TryGetValue(exePath, out var known))
                return known;
        }

        Bitmap? picture = null;
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(exePath);
            picture = icon?.ToBitmap();
        }
        catch
        {
            // No icon to be had: a protected process, or a file that has gone.
        }

        lock (Kept)
        {
            // Full means something odd is going on. Nothing more is kept, and
            // a picture that isn't kept isn't handed out either, since nobody
            // would be left to dispose of it.
            if (Kept.Count >= Most)
            {
                picture?.Dispose();
                return null;
            }

            Kept[exePath] = picture;
        }

        return picture;
    }
}
