using System.Diagnostics;

namespace TaskbarKit;

/// <summary>
/// Checks of the parts that can be checked without a screen or a click: where
/// a panel may go on a taskbar, which apps count as running, how the settings
/// are tidied, and the launcher card's places to click. Run with --self-test.
/// Nothing is started, changed or saved.
/// </summary>
internal static class SelfTest
{
    private static int _failed;
    private static int _passed;

    public static int Run()
    {
        _failed = 0;
        _passed = 0;

        LeftEnd();
        Targets();
        Running();
        Settings();
        Merging();
        Card();
        CardStays();
        Players();
        Skies();
        PanelDrawing();
        Levels();
        Microphones();
        SoundCardPlaces();
        GraphicsCard();
        Wording();
        Window();
        SettingsFile();
        Forecast();
        SmallScreens();

        Console.WriteLine(_failed == 0 ? $"all {_passed} checks passed" : $"{_failed} of {_passed + _failed} checks FAILED");
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string? got = null)
    {
        if (ok)
        {
            _passed++;
            return;
        }

        _failed++;
        Console.WriteLine($"FAILED  {what}{(got != null ? $"  (got {got})" : "")}");
    }

    // ---- Saving the settings window over changes made meanwhile ------------

    private static void Merging()
    {
        var opened = ConfigStore.Clone(new AppConfig());
        var edited = ConfigStore.Clone(opened);
        var current = ConfigStore.Clone(opened);
        edited.CheatSheet = !opened.CheatSheet;
        edited.Panel.ShowMedia = !opened.Panel.ShowMedia;
        edited.SwapHotkeys = ["Ctrl+F9"];
        current.KeepAwake = !opened.KeepAwake;
        current.Panel.ShowMeters = !opened.Panel.ShowMeters;
        current.Launcher.Groups.Add(new LauncherGroupConfig { Name = "Made meanwhile" });
        current.SwapHotkeys = ["Ctrl+F8"];

        var merged = ConfigStore.Merge(opened, edited, current);
        Check("saving keeps what the window changed", merged.CheatSheet == edited.CheatSheet && merged.Panel.ShowMedia == edited.Panel.ShowMedia);
        Check("saving keeps what was changed elsewhere", merged.KeepAwake == current.KeepAwake && merged.Panel.ShowMeters == current.Panel.ShowMeters && merged.Launcher.Groups.Count == 1);
        Check("changed in both places, the window's stands", merged.SwapHotkeys is ["Ctrl+F9"]);
        Check("nothing changed anywhere, nothing changes", ConfigStore.Text(ConfigStore.Merge(opened, ConfigStore.Clone(opened), ConfigStore.Clone(opened))) == ConfigStore.Text(opened));
    }

    // ---- When an open card stays -------------------------------------------

    private static void Skies()
    {
        // Full on 2026-12-24 at 01:28 UTC and new on 2026-12-09 at 00:52 UTC, by the almanac.
        double full = SkyScene.Phase(new DateTime(2026, 12, 24, 1, 28, 0, DateTimeKind.Utc));
        double fresh = SkyScene.Phase(new DateTime(2026, 12, 9, 0, 52, 0, DateTimeKind.Utc));
        Check("the moon is full when it is", Math.Abs(full - 0.5) < 0.03, full.ToString("0.000"));
        Check("the moon is new when it is", Math.Min(fresh, 1 - fresh) < 0.03, fresh.ToString("0.000"));

        var day = new DateTime(2026, 4, 18);
        SkyScene.Sky At(double hour) => new(WeatherKind.Clear, 0, day.AddHours(hour), day.AddHours(6), day.AddHours(20));
        Check("the sun is halfway at the middle of the day", At(13).IsDay && Math.Abs(At(13).Along - 0.5) < 0.001);
        Check("the moon is halfway at the middle of the night", !At(1).IsDay && Math.Abs(At(1).Along - 0.5) < 0.001, At(1).Along.ToString("0.000"));
        Check("the evening's moon has just risen", !At(20.5).IsDay && At(20.5).Along < 0.1);
        Check("the light is lowest at sunset and plain at noon", At(20).Dusk > 0.99 && At(13).Dusk == 0);

        // What Open-Meteo sends near the poles: midnight twice, or midnight to midnight.
        SkyScene.Sky Polar(double hour, int days) => new(WeatherKind.Clear, 0, day.AddHours(hour), day, day.AddDays(days));
        Check("a sun that doesn't rise isn't in the sky", !Polar(9.75, 0).IsDay && !Polar(0, 0).IsDay && Polar(9.75, 0).Dusk == 0);
        Check("a sun that doesn't set stays in it", Polar(23.9, 1).IsDay && Polar(24.5, 1).IsDay && Polar(12, 1).Dusk == 0 && Math.Abs(Polar(12, 1).Along - 0.5) < 0.001);
    }

    private static void CardStays()
    {
        Check("card stays with the cursor on it", MouseHook.StaysOpen(nearCard: true, held: false, covered: false, buttonDown: false, onOwnWindow: false));
        Check("card stays while its menu is open", MouseHook.StaysOpen(false, held: true, covered: false, buttonDown: false, onOwnWindow: false));
        Check("card closes once the cursor has left it", !MouseHook.StaysOpen(false, false, false, false, false));
        Check("over a game, card stays with the cursor on it", MouseHook.StaysOpen(true, false, covered: true, buttonDown: false, onOwnWindow: true));
        Check("over a game, card goes when the game covers it or hides the cursor", !MouseHook.StaysOpen(true, false, covered: true, buttonDown: false, onOwnWindow: false));
        Check("over a game, card goes when the cursor leaves it", !MouseHook.StaysOpen(false, false, covered: true, buttonDown: true, onOwnWindow: true));
        Check("over a game, a slider being dragged keeps its card", MouseHook.StaysOpen(false, true, covered: true, buttonDown: true, onOwnWindow: false));
        Check("over a game, a menu keeps its card only while the cursor is on it", MouseHook.StaysOpen(false, true, true, false, onOwnWindow: true)
            && !MouseHook.StaysOpen(false, true, true, false, onOwnWindow: false));
    }

    // ---- Choosing a player on the media card --------------------------------

    private static void Players()
    {
        string Ids(PlayerList<object> list) => string.Join(' ', list.Entries.Select(entry => $"{entry.Id}{entry.AppId}"));
        object music = new(), tab = new(), other = new(), later = new();
        var players = new PlayerList<object>();
        players.Update([("m", music), ("b", tab)]);
        Check("players are numbered as they come", Ids(players) == "1m 2b", Ids(players));
        players.Update([("b", other), ("b", tab), ("m", music)]);
        Check("a new player goes last and the others stay put", Ids(players) == "1m 2b 3b" && ReferenceEquals(players.Find(2)!.Session, tab) && ReferenceEquals(players.Find(3)!.Session, other), Ids(players));

        players.Find(2)!.Title = "One";
        players.Find(3)!.Title = "Two";
        Check("the current player is found by its object", players.IdOf(other, "b", "One") == 3);
        Check("or else by its app and title", players.IdOf(new object(), "b", "Two") == 3 && players.IdOf(new object(), "b", "Three") == 2);
        Check("or not at all", players.IdOf(new object(), "x", "Two") == 0);

        players.Update([("m", music), ("b", other)]);
        Check("a player that ended is gone, not the other one of its app", Ids(players) == "1m 3b" && players.Find(2) == null, Ids(players));
        players.Update([("m", music), ("b", later)]);
        Check("an app that starts its session again keeps its place", Ids(players) == "1m 3b" && ReferenceEquals(players.Find(3)!.Session, later), Ids(players));
        players.Clear();
        players.Update([("m", music)]);
        Check("a number is not used again", Ids(players) == "4m", Ids(players));

        var named = MediaService.Numbered([(1, "Browser", true), (2, "Music", false), (3, "Browser", false)]);
        Check("two of a name get a number each", named[0].Number == 1 && named[1].Number == 0 && named[2].Number == 2);

        Check("room left over is shared out", MediaCard.Share([40, 60], 127, 6) is [51, 70]);
        Check("too little room comes off the widest", MediaCard.Share([30, 200, 100], 212, 6) is [30, 85, 85]);
        Check("and all of it is used", MediaCard.Share([90, 90, 90], 200, 0).Sum() == 200);
        Check("four that fit go in one row", MediaCard.InRow([50, 50, 50, 50], 218, 6, 4) == 4);
        Check("four that don't go in two", MediaCard.InRow([50, 50, 50, 51], 218, 6, 4) == 2);
        Check("two stay side by side whatever their names", MediaCard.InRow([500, 500], 218, 6, 4) == 2);
        Check("five go three and two", MediaCard.InRow([50, 50, 50, 50, 50], 218, 6, 4) == 3);

        int asked = 0;
        var actions = new MediaActions(() => { }, () => { }, () => { }, _ => { }, id => asked = id);
        var model = new MediaModel("Title", "Artist", "", "Browser", true, TimeSpan.Zero, TimeSpan.FromMinutes(3), null, true, true, true, true);
        using var plain = MediaCard.Draw(model, 1.25f, actions);
        using var one = MediaCard.Draw(model with { Players = [named[0]], Shown = 1 }, 1.25f, actions);
        Check("one player draws the card as it was", one.Bitmap.Size == plain.Bitmap.Size && FirstDifference(one.Bitmap, plain.Bitmap) == plain.Bitmap.Width && one.Hits.Count == plain.Hits.Count);

        var three = model with { Players = named, Shown = 1 };
        using var timed = MediaCard.Draw(three, 1.25f, actions);
        using var live = MediaCard.Draw(three with { Duration = TimeSpan.Zero, CanSeek = false, Shown = 3 }, 1.25f, actions);
        Check("a player without a length keeps the card's size", timed.Bitmap.Size == live.Bitmap.Size, $"{timed.Bitmap.Height}, {live.Bitmap.Height}");

        var places = timed.Hits.Where(hit => hit.Bounds.Top >= plain.Bitmap.Height - 10).ToList();
        places.ForEach(hit => hit.Click!());
        Check("each player but the one shown can be pressed", places.Count == 2 && asked == 3, $"{places.Count}, {asked}");

        var many = Enumerable.Range(1, 9).Select(i => new MediaPlayer(i, $"A player with a long name {i}", 0, i % 2 == 0)).ToList();
        using var full = MediaCard.Draw(model with { Players = many, Shown = 1 }, 1.25f, actions);
        var below = full.Hits.Where(hit => hit.Bounds.Top >= plain.Bitmap.Height - 10).Select(hit => hit.Bounds).ToList();
        Check("many players go in rows, apart and inside the card", below.Count == 8 && below.Select(box => box.Top).Distinct().Count() == 5
            && below.All(box => new Rectangle(Point.Empty, full.Bitmap.Size).Contains(box))
            && !below.Any(box => below.Any(next => next != box && next.IntersectsWith(box))));
    }

    // ---- When a panel is drawn again ----------------------------------------

    private static void PanelDrawing()
    {
        var quiet = new MeterView(7, 41, "0K", "0K", ShowNetwork: false);
        var busy = quiet with { Down = "1.2M", Up = "64K" };
        Check("speeds that aren't shown make no difference to a panel", quiet.AsShown.Equals(busy.AsShown));
        Check("speeds that are shown do", !(quiet with { ShowNetwork = true }).AsShown.Equals((busy with { ShowNetwork = true }).AsShown));
        Check("a change in processor load still counts", !quiet.AsShown.Equals((busy with { Cpu = 8 }).AsShown));
        Check("and the reading keeps its speeds for the System card", busy.Network.Contains("1.2M"));

        var gone = new List<int>();
        int made = 0;
        var kept = new LastMade<int, Made>(key =>
        {
            made++;
            return new Made(key, gone);
        });
        var one = kept.Get(1);
        kept.Get(2);
        Check("two things in turn are each made once", ReferenceEquals(kept.Get(1), one) && kept.Get(2).Key == 2 && made == 2 && gone.Count == 0);
        kept.Get(3);
        Check("the one used longest ago makes way, and is disposed", gone is [1] && kept.Get(2).Key == 2 && made == 3);
    }

    private sealed class Made(int key, List<int> gone) : IDisposable
    {
        public int Key => key;

        public void Dispose() => gone.Add(key);
    }

    // ---- Turning a muted app up and down ------------------------------------

    private sealed class PretendVolume : ISimpleAudioVolume
    {
        public float Level = 0.4f;
        public bool Muted = true;

        public int SetMasterVolume(float level, ref Guid context)
        {
            Level = level;
            return 0;
        }

        public int GetMasterVolume(out float level)
        {
            level = Level;
            return 0;
        }

        public int SetMute(bool mute, ref Guid context)
        {
            Muted = mute;
            return 0;
        }

        public int GetMute(out bool mute)
        {
            mute = Muted;
            return 0;
        }
    }

    private static void Levels()
    {
        var app = new PretendVolume();
        VolumeCard.SetLevel([app], 0.38f, unmute: false);
        Check("turning a muted app down leaves it muted", app.Muted && Math.Abs(app.Level - 0.38f) < 0.001f);
        VolumeCard.SetLevel([app], 0f, unmute: true);
        Check("nor does nothing at all unmute it", app.Muted);
        VolumeCard.SetLevel([app], 0.4f, unmute: true);
        Check("turning it up unmutes it", !app.Muted);

        Check("a load's colour", Theme.Load(69) == Theme.Calm && Theme.Load(70) == Theme.Warm && Theme.Load(90) == Theme.Alert);
        Check("speeds with their units", SystemCard.Speeds("↓ 1.2M  ↑ 64K") == "↓ 1.2 MB/s  ↑ 64 KB/s", SystemCard.Speeds("↓ 1.2M  ↑ 64K"));
    }

    // ---- The Sound card's microphones ---------------------------------------

    private static void Microphones()
    {
        Check("a device's name in two parts", VolumeCard.Parts("Speakers (2- Example Audio)") == ("Speakers", "2- Example Audio") && VolumeCard.Parts("Plain") == ("Plain", ""));

        VolumeModel.Mic desk = new("Microphone", "Desk Mic", true);
        VolumeModel.Mic headset = new("Headset Microphone", "Wireless Headset", false);
        Check("a microphone called only that goes by its device", VolumeCard.Which([desk, headset]) == "Desk Mic");
        Check("one with a name of its own goes by it", VolumeCard.Which([desk with { Current = false }, headset with { Current = true }]) == "Headset Microphone");
        Check("two with one name go by their devices", VolumeCard.Which([new("Mikrofon", "A", false), new("Mikrofon", "B", true)]) == "B");
        Check("one with nothing but a name", VolumeCard.Which([new("Microphone", "", true)]) == "Microphone");
        Check("no current microphone, no name", VolumeCard.Which([headset]) == null && VolumeCard.Which([]) == null);

        AudioDevice a = new("a", "A"), b = new("b", "B");
        var choice = new MicChoice();
        choice.Read(false, () => [a, b], () => a, held: false);
        Check("the list starts folded", choice is { Open: false, CurrentId: "a", Muted: false });
        choice.Fold();
        Check("the mark unfolds it", choice.Open);
        Check("nor does a row that isn't there", choice.Pick(2) == null && choice.Pick(-1) == null && choice.Open);
        Check("a row picks its microphone and folds", choice.Pick(1) == b && !choice.Open);
        choice.Fold();
        choice.Fold();
        Check("the mark folds it again", !choice.Open);

        // While a slider is dragged nothing may change the card's height.
        choice.Fold();
        choice.Read(null, () => throw new InvalidOperationException(), () => null, held: true);
        Check("a drag keeps the list as it was", choice is { Open: true, Devices.Count: 2, Muted: false });
        choice.Read(true, () => [], () => null, held: true);
        Check("but muting still shows", choice is { Open: true, Devices.Count: 2, Muted: true });
        choice.Read(false, () => [a], () => a, held: false);
        Check("with one left there is no list", choice is { Open: false, Devices.Count: 1 });
        choice.Fold();
        Check("and nothing to unfold", !choice.Open);
        choice.Read(null, () => throw new InvalidOperationException(), () => throw new InvalidOperationException(), held: false);
        Check("no microphone, nothing read", choice is { Muted: null, Devices.Count: 0, CurrentId: null });
    }

    // What a click does at each place on the card, by where the places are.
    private static void SoundCardPlaces()
    {
        string did = "";
        var actions = new VolumeActions(_ => { }, _ => { }, () => { }, _ => { }, (_, _) => { }, (_, _) => { }, _ => { },
            ToggleMic: () => did = "mute", FoldMics: () => did = "fold", SwitchMic: i => did = $"mic {i}", OpenMixer: () => did = "mixer", OpenSettings: () => did = "settings");
        string Act(Action? click)
        {
            did = "";
            click?.Invoke();
            return did;
        }

        VolumeModel.Mic[] mics = [new("Microphone", "Desk Mic", true), new("Headset Microphone", "Wireless Headset", false)];
        foreach (float scale in (float[])[1f, 1.25f, 1.5f, 2f])
        {
            foreach (string? key in (string?[])[null, "Pause", "Ctrl+Alt+F10"])
            {
                string at = $"at {scale}, hotkey {key ?? "none"}";
                var model = new VolumeModel("", Glyphs.Speakers, 0.5f, false, [], [new("App", null, 1f, false, true)], false, key, mics, MicsOpen: true, MoreApps: 2);
                using var open = VolumeCard.Draw(model, scale, actions);
                using var folded = VolumeCard.Draw(model with { MicsOpen = false }, scale, actions);
                using var single = VolumeCard.Draw(model with { MicsOpen = false, Mics = mics[..1], MoreApps = 0 }, scale, actions);

                string At(CardImage image, int x, int y) => Act(image.Hits.LastOrDefault(hit => hit.Click != null && hit.Bounds.Contains(x, y))?.Click);
                Rectangle Where(CardImage image, string what) => image.Hits.FirstOrDefault(hit => Act(hit.Click) == what)?.Bounds ?? Rectangle.Empty;

                Rectangle row = Where(folded, "mute"), mark = Where(folded, "fold");
                Check($"the name's place is inside the microphone's row, {at}", !mark.IsEmpty && row.Contains(mark), $"{mark} in {row}");
                Check($"the row's ends mute, the name unfolds, {at}",
                    At(folded, row.Right - 2, mark.Y + mark.Height / 2) == "mute" && At(folded, row.Left + 2, mark.Y + mark.Height / 2) == "mute"
                    && At(folded, mark.X + mark.Width / 2, mark.Y + mark.Height / 2) == "fold");
                Check($"unfolding moves neither, {at}", Where(open, "mute") == row && Where(open, "fold") == mark);

                Rectangle first = Where(open, "mic 0"), second = Where(open, "mic 1");
                Check($"each microphone has a row under it, {at}", first.Top == row.Bottom && second.Top == first.Bottom && open.Bitmap.Height - folded.Bitmap.Height == 2 * first.Height);
                Check($"one microphone has no mark, {at}", Where(single, "fold").IsEmpty && !Where(single, "mute").IsEmpty);

                // The line and the button both open the mixer; only the line goes with the apps that have no row.
                int Mixers(CardImage image) => image.Hits.Count(hit => Act(hit.Click) == "mixer");
                Check($"the line for more apps opens the mixer, {at}", Mixers(folded) == 2 && Mixers(single) == 1);
                var whole = new Rectangle(Point.Empty, open.Bitmap.Size);
                Check($"every place is on the card, {at}", open.Hits.All(hit => whole.Contains(hit.Bounds)));
            }
        }
    }

    // ---- The graphics card's figures ----------------------------------------

    private static unsafe void GraphicsCard()
    {
        const long card = 0xABCD;
        Check("a program's part names its adapter", GraphicsSampler.LuidIn("pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D") == card);
        Check("so does an adapter's memory", GraphicsSampler.LuidIn("luid_0x00000001_0xFFFFABCD_phys_0") == 0x1_FFFF_ABCD);
        Check("both halves of the number count", GraphicsSampler.LuidIn("luid_0x00000002_0x0000ABCD_phys_0") != card);
        Check("a name without one, or cut short, names none", GraphicsSampler.LuidIn("_Total") == null && GraphicsSampler.LuidIn("") == null
            && GraphicsSampler.LuidIn("luid_0x00000000_0x0000AB") == null && GraphicsSampler.LuidIn("luid_0x00000000-0x0000ABCD") == null && GraphicsSampler.LuidIn("luid_0x0000000G_0x0000ABCD") == null);

        fixed (char* one = "pid_1_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D", two = "pid_2_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D", other = "pid_1_luid_0x00000000_0x00001111_phys_0_eng_0_engtype_3D")
        {
            GraphicsSampler.Part[] loads =
            [
                new() { Name = one, Double = 30.5 }, new() { Name = two, Status = 1, Double = 12 }, new() { Name = other, Double = 50 },
                new() { Name = two, Status = 0xC0000BC6, Double = 99 }, new() { Name = null, Double = 99 },
            ];
            Check("a card's load is its programs' together, bad values left out", Math.Abs(GraphicsSampler.SumLoad(loads, card) - 42.5) < 0.001, $"{GraphicsSampler.SumLoad(loads, card)}");
            Check("a card nothing uses is idle", GraphicsSampler.SumLoad(loads, 0x2222) == 0);

            GraphicsSampler.Part[] memory = [new() { Name = one, Large = 5L << 30 }, new() { Name = other, Large = 1L << 30 }, new() { Name = two, Large = 1L << 30 }];
            Check("its memory likewise", GraphicsSampler.SumMemory(memory, card) == 6L << 30);
            Check("memory that isn't listed is not known", GraphicsSampler.SumMemory(memory, 0x2222) == null);
        }

        // Types: 1 can draw, 2 has a screen, 4 is software, 64 is a USB or remote screen.
        GraphicsSampler.Adapter builtIn = new(1, 1, 128L << 20, 3), big = new(2, 2, 16L << 30, 1), software = new(3, 3, 32L << 30, 5), usb = new(4, 4, 32L << 30, 65), dumb = new(5, 5, 32L << 30, 2);
        Check("the card with the most memory is shown", GraphicsSampler.Choose([builtIn, big]) == big && GraphicsSampler.Choose([big, builtIn]) == big);
        Check("software, pretend and undrawing adapters are not", GraphicsSampler.Choose([software, usb, builtIn, dumb]) == builtIn);
        Check("a card with no memory of its own will do", GraphicsSampler.Choose([builtIn with { Memory = 0 }]) != null);
        Check("no adapter, no card", GraphicsSampler.Choose([]) == null && GraphicsSampler.Choose([software]) == null);
        Check("a temperature nobody reports is left out", GraphicsSampler.Degrees(0) == null && GraphicsSampler.Degrees(uint.MaxValue) == null && GraphicsSampler.Degrees(645) == 64.5);

        // What can't be read makes the card shorter, and nothing else.
        int Tall(GraphicsSnapshot? graphics)
        {
            var snapshot = new SystemSnapshot(5, [0.1, 0.2], [], [], 1L << 30, 8L << 30, 1, 1, 1);
            using var image = SystemCard.Draw(new SystemModel(snapshot, graphics, null, TimeSpan.Zero), 1f, null);
            return image.Bitmap.Height;
        }

        var all = new GraphicsSnapshot(40, 2L << 30, 8L << 30, 60);
        int row = (int)CardCanvas.RowDips;
        int without = Tall(null);
        Check("a graphics card adds two rows", Tall(all) == without + 2 * row);
        Check("one without memory to speak of adds one", Tall(all with { MemoryTotalBytes = 0 }) == without + row && Tall(all with { MemoryUsedBytes = null }) == without + row);
        Check("a load or a temperature alone keeps its row", Tall(all with { LoadPercent = null }) == without + 2 * row && Tall(all with { Temperature = null }) == without + 2 * row);
    }

    // ---- The settings window -------------------------------------------------

    // Made but never shown, with settings of its own.
    private static void Window()
    {
        using var form = new SettingsForm(new AppConfig(), new SettingsHost
        {
            ActiveOutputs = () => [],
            Save = _ => { },
            GetAutostart = () => false,
            SetAutostart = _ => { },
            SuspendHotkeys = () => { },
            ResumeHotkeys = () => { },
        }, firstRun: false);

        var headings = new List<Label>();
        void Look(Control control)
        {
            if (control is Label label && label.Font.Name == Glyphs.StrongFontName)
                headings.Add(label);
            foreach (Control child in control.Controls)
                Look(child);
        }

        Look(form);
        Check("the settings window's headings are larger than its text", headings.Count > 5 && headings.All(label => label.Font.SizeInPoints > form.Font.SizeInPoints), $"{headings.Count} headings");
    }

    // ---- The settings file ------------------------------------------------

    private static void SettingsFile()
    {
        var odd = ConfigStore.Parse("""
            { "swapDevices": [null, { "name": null, "id": "x" }], "swapHotkeys": [null], "mixerHotkeys": null, "micMuteHotkeys": [null, "Pause"],
              "wheel": null, "panel": { "leftParts": [null] }, "sideBars": { "monitors": [null] }, "weather": null, "launcher": null }
            """);
        Check("nulls in the settings do no harm", Switcher.Configured(odd).Count == 1 && odd.SwapHotkeys.Count == 0
            && odd.MicMuteHotkeys.Count == 1 && CheatSheet.Build(odd) != null);

        string folder = Path.Combine(Path.GetTempPath(), $"TaskbarKit.test.{Environment.ProcessId}");
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "config.json");
            ConfigStore.WriteWhole(path, "one");
            ConfigStore.WriteWhole(path, "two");
            Check("saving puts a whole file in place and keeps the one before", File.ReadAllText(path) == "two"
                && File.ReadAllText(Path.Combine(folder, "config.previous.json")) == "one" && Directory.GetFiles(folder).Length == 2);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                ConfigStore.WriteWhole(path, "three");
            File.Move(path, path + ".1.tmp");
            ConfigStore.WriteWhole(Path.Combine(folder, "other.json"), "{}");
            File.WriteAllText(path + ".1.tmp", """{ "weather": { "units": "celsius" } }""");
            ConfigStore.FinishSave(path);
            Check("a save that was cut short is finished", File.Exists(path) && ConfigStore.Parse(File.ReadAllText(path)).Weather.Units == "celsius");
            File.Delete(Path.Combine(folder, "other.json"));
            File.WriteAllText(path, "three");

            Check("a file that can only be written in is still saved", File.ReadAllText(path) == "three" && Directory.GetFiles(folder).Length == 2,
                string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ---- The forecast's odd answers -----------------------------------------

    private static void Forecast()
    {
        string At(int hours) => DateTime.UtcNow.AddHours(hours).ToString("yyyy-MM-ddTHH:00", System.Globalization.CultureInfo.InvariantCulture);
        string text = $$"""
            { "utc_offset_seconds": 0,
              "current": { "temperature_2m": 50, "weather_code": 3, "is_day": 1 },
              "daily": { "temperature_2m_min": [40], "temperature_2m_max": [60] },
              "hourly": { "time": ["{{At(1)}}", "{{At(2)}}", "{{At(3)}}"], "temperature_2m": [51, null, 53], "weather_code": [3, 3, 61], "is_day": [1, 1, null], "precipitation_probability": [0, 0, 70.0] },
              "minutely_15": { "time": ["{{At(1)}}"] } }
            """;
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        var read = WeatherService.Read(doc.RootElement, new WeatherPlace(0, 0, "Here"), celsius: false);
        Check("a forecast with holes in it is still read", read.Hours.Count == 2 && read.Hours[1].Temperature == 53 && read.Temperature == 50, $"{read.Hours.Count} hours");
    }

    // ---- A left end with little room --------------------------------------

    private static void SmallScreens()
    {
        var status = PanelStatus.None with { Launcher = true, AudioGlyph = Glyphs.Speakers, Volume = "40%" };
        var content = PanelContent.Create(new DateTime(2026, 3, 14, 9, 0, 0), null, status);
        using var whole = PanelRenderer.Render(content, 40, 1.25f, false, out var all);
        using var less = PanelFit.Render(content, 40, 1.25f, false, whole.Width - 10, out var some, out bool fits);

        var busy = content with { Status = status with { Meters = new MeterView(7, 40, "", "", false) } };
        var memory = new PanelFit.Memory();
        bool same = true;
        foreach (int room in (int[])[2000, 500, 420, 300, 200, 120, 40])
        {
            foreach (int load in (int[])[7, 100, 0])
            {
                var now = busy with { Status = busy.Status with { Meters = new MeterView(load, load, "", "", false) } };
                using var fresh = PanelFit.Render(now, 40, 1.25f, false, room, out var plain, out bool plainFits);
                using var kept = PanelFit.Render(now, 40, 1.25f, false, room, out var again, out bool againFits, memory);
                same &= fresh.Size == kept.Size && plainFits == againFits && plain.Select(s => s.Part).SequenceEqual(again.Select(s => s.Part));
            }
        }

        Check("remembering what fitted gives the same panel", same);

        using var pixels = new LayeredPixels();
        pixels.Make(whole.Size);
        pixels.Push(0, whole, 0, 0, 255);
        bool alike = true;
        for (int y = 0; y < whole.Height; y++)
        {
            for (int x = 0; x < whole.Width; x++)
            {
                Color was = whole.GetPixel(x, y), now = Color.FromArgb(pixels.At(x, y));
                alike &= was.A == now.A && Math.Abs(was.R * was.A / 255 - now.R) <= 1 && Math.Abs(was.G * was.A / 255 - now.G) <= 1 && Math.Abs(was.B * was.A / 255 - now.B) <= 1;
            }
        }

        Check("a panel's pixels are handed over whole", alike);
        Check("a panel short of room gets smaller", fits && less.Width <= whole.Width - 10 && some.Any(s => s.Part == PanelPart.Clock), $"{whole.Width} to {less.Width}, {all.Length} parts to {some.Length}");
    }

    // ---- What things are called ---------------------------------------------

    private static void Wording()
    {
        var own = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            var evening = new DateTime(2026, 3, 14, 21, 5, 0);
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var german = PanelContent.Create(evening, null);
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var english = PanelContent.Create(evening, null);
            Check("the panel's clock follows the PC's", german is { Time: "21:05", Meridiem: "" } && english is { Time: "9:05", Meridiem: "PM" }, $"{german.Time} {german.Meridiem}, {english.Time} {english.Meridiem}");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = own;
        }

        var american = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var british = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        var now = new DateTime(2026, 3, 14, 21, 0, 0);
        string Ago(DateTime then) => LauncherCard.Ago(then, now, american);
        Check("a moment ago", Ago(now.AddSeconds(-30)) == "Now" && Ago(now.AddMinutes(-12)) == "12 min ago" && Ago(now.AddHours(-3)) == "3 h ago");
        Check("yesterday is the day before", Ago(new DateTime(2026, 3, 13, 1, 0, 0)) == "Yesterday" && Ago(new DateTime(2026, 3, 13, 23, 0, 0)) == "Yesterday");
        Check("and the day before that is not", Ago(new DateTime(2026, 3, 12, 23, 0, 0)) == "2 days ago");
        Check("a date in the user's order", Ago(new DateTime(2026, 2, 5)) == "Feb 5" && LauncherCard.Ago(new DateTime(2026, 2, 5), now, british) == "5 Feb", $"{Ago(new DateTime(2026, 2, 5))}, {LauncherCard.Ago(new DateTime(2026, 2, 5), now, british)}");

        // The cheat sheet's columns: broken for height, not by how many.
        SheetSection Rows(int count) => new("", Enumerable.Range(0, count).Select(_ => new SheetRow("", [])).ToArray());
        var columns = CheatSheetRenderer.Split([Rows(6), Rows(1), Rows(1), Rows(2)], section => section.Rows.Length);
        Check("the cheat sheet's columns are even", columns.Length == 2 && columns[0].Length == 1 && columns[1].Length == 3);
        Check("one section makes one column", CheatSheetRenderer.Split([Rows(3)], section => section.Rows.Length).Length == 1);

        // Asking to close a group must not move the button beside it.
        var group = new LauncherSection("G", null, Enumerable.Range(0, 4).Select(i => new LauncherCell($"{i}", $"C:\\{i}.exe", true, null)).ToList());
        using var before = LauncherCard.Draw([group], null, 1f, closing: -1);
        using var asking = LauncherCard.Draw([group], null, 1f, closing: 0);
        using var fonts = new CardFonts(1f);
        int button = fonts.Px(8 + 8) + CardFonts.Width("Start all", fonts.Small) + 18 + 6 + CardFonts.Width("Close all", fonts.Small) + 18;
        int first = FirstDifference(before.Bitmap, asking.Bitmap);
        Check("asking to close a group moves no other button", first >= before.Bitmap.Width - button && first < before.Bitmap.Width, $"{first} of {before.Bitmap.Width}");
    }

    // The leftmost column in which two pictures of a size differ, or their width.
    private static int FirstDifference(Bitmap a, Bitmap b)
    {
        for (int x = 0; x < a.Width; x++)
        {
            for (int y = 0; y < a.Height; y++)
            {
                if (a.GetPixel(x, y) != b.GetPixel(x, y))
                    return x;
            }
        }

        return a.Width;
    }

    private static Native.RECT Box(int left, int right) => new() { Left = left, Top = 0, Right = right, Bottom = 40 };

    // ---- The left end of the main taskbar -----------------------------------

    private static void LeftEnd()
    {
        var bar = Box(0, 3840);
        var tray = Box(3600, 3840);

        var span = TaskbarPanel.LeadSpan(bar, [Box(1356, 2484), tray], 1.25f);
        Check("left end, icons in the middle", span.Left is > 0 and < 40 && span.Right is > 1300 and < 1356, $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(0, 600), tray], 1.25f);
        Check("left end, icons at the left and few of them: none", span == (0, 0), $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(0, 600), Box(3380, 3560), tray], 1.25f);
        Check("left end, icons at the left with Widgets beside the clock: none", span == (0, 0), $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(0, 120), tray], 1.25f);
        Check("left end, icons at the left and only Start: none", span == (0, 0), $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(0, 3000), tray], 1.25f);
        Check("left end, icons at the left and many of them: none", span == (0, 0), $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(0, 150), Box(1356, 2484), tray], 1.25f);
        Check("left end, a Widgets button at the edge: after it", span.Left is > 150 and < 200 && span.Right is > 1300 and < 1356, $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(1356, 2484)], 1.25f);
        Check("left end, no clock seen", span.Left is > 0 and < 40 && span.Right is > 1300 and < 1356, $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [], 1.25f);
        Check("left end, nothing read: none", span == (0, 0), $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [Box(300, 3500), tray], 1.25f);
        Check("left end, too little room: none", span == (0, 0), $"{span}");

        span = TaskbarPanel.LeadSpan(bar, [tray], 1.25f);
        Check("left end, an empty taskbar with a clock: none", span == (0, 0), $"{span}");

        // A monitor to the left of the main one has negative coordinates.
        span = TaskbarPanel.LeadSpan(Box(-1440, 0), [Box(-851, -588), Box(-56, 0)], 1f);
        Check("left end, a taskbar left of the main monitor", span.Left is > -1440 and < -1400 && span.Right is > -900 and < -851, $"{span}");

        var free = TaskbarPanel.FreeSpan(bar, [Box(1356, 2484), tray], 1.25f, "auto");
        Check("a side panel, icons in the middle: the left end", free.Flush == PanelFlush.Left && free.Left < 40, $"{free}");

        free = TaskbarPanel.FreeSpan(bar, [Box(0, 600), tray], 1.25f, "auto");
        Check("a side panel, icons at the left: beside the clock", free.Flush == PanelFlush.Right && free.Left > 600 && free.Right < 3600, $"{free}");

        Check("parts by name", PanelPartNames.Parse(["launcher", " METERS ", null!, "nonsense", "mic"]) == (PanelParts.Launcher | PanelParts.Meters));
        Check("no parts", PanelPartNames.Parse(null) == PanelParts.None);
    }

    // ---- Launcher targets -------------------------------------------------

    private static void Targets()
    {
        Check("a claude.ai address becomes the app's", Launcher.TargetFromText(" https://claude.ai/chat/abc-123 ", true) == "claude://claude.ai/chat/abc-123");
        Check("and stays as it is without the app", Launcher.TargetFromText("https://claude.ai/chat/abc-123", false) == "https://claude.ai/chat/abc-123");
        Check("another address is left alone", Launcher.TargetFromText("https://example.com/claude.ai/x", true) == "https://example.com/claude.ai/x");
        Check("quotes come off a pasted path", Launcher.TargetFromText("\"C:\\Program Files\\App\\app.exe\"", true) == "C:\\Program Files\\App\\app.exe");

        Check("a server path is on the network", Launcher.OnNetwork(@"\\server\share\app.exe"));
        Check("the Windows folder is not", !Launcher.OnNetwork(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        Check("nor is nothing", !Launcher.OnNetwork(""));
        Check("nor a link", !Launcher.OnNetwork("https://example.com"));

        Check("environment names are filled in", Launcher.Resolve("%WINDIR%\\x.exe").EndsWith("\\x.exe") && !Launcher.Resolve("%WINDIR%\\x.exe").Contains('%'));

        var link = new LauncherItemConfig { Name = "", Target = "https://example.com/a" };
        Check("a link is not an app", Launcher.Identify(link) == null);
        Check("a link is named by its end", Launcher.NameOf(link) == "a", Launcher.NameOf(link));

        var bare = Launcher.Identify(new LauncherItemConfig { Target = "charmap.exe" });
        Check("a bare program name is known by that name", bare is { ExePath: "charmap.exe", AppId: null });

        var timer = Stopwatch.StartNew();
        var far = new LauncherItemConfig { Name = "", Target = @"\\no-such-host-zz\share\tool.exe" };
        var farIdentity = Launcher.Identify(far);
        string farName = Launcher.NameOf(far);
        Check("a file on a PC that is off is not asked after", timer.ElapsedMilliseconds < 500 && farName == "tool.exe" && farIdentity?.ExePath == "tool.exe", $"{timer.ElapsedMilliseconds} ms, {farName}");

        var named = new LauncherItemConfig { Name = "  Mine  ", Target = "C:\\x.exe" };
        Check("an item's own name comes first", Launcher.NameOf(named) == "Mine");

        var empty = new LauncherItemConfig { Target = "" };
        Check("nothing to start says so", Launcher.Identify(empty) == null);
    }

    // ---- Which apps are running --------------------------------------------

    private static void Running()
    {
        string? self = Environment.ProcessPath;
        if (self == null)
        {
            Check("this program's own path", false);
            return;
        }

        var timer = Stopwatch.StartNew();
        var running = RunningApps.Snapshot();
        Check("reading what is running is quick", timer.ElapsedMilliseconds < 250, $"{timer.ElapsedMilliseconds} ms");

        Check("this program is running", running.IsRunning(new LaunchIdentity(self, null, null)));
        Check("by its bare name too", running.IsRunning(new LaunchIdentity(Path.GetFileName(self), null, null)));
        Check("a program that isn't there is not", !running.IsRunning(new LaunchIdentity(Path.Combine(Path.GetDirectoryName(self)!, "no-such-program-zz.exe"), null, null)));
        Check("the same name in another folder is not", !running.IsRunning(new LaunchIdentity(Path.Combine(Path.GetTempPath(), "elsewhere-zz", Path.GetFileName(self)), null, null)));

        // An app that updates itself runs from a folder below the one its
        // Start menu entry names, called after its version. This program's
        // own folder stands in for that where its name has a number.
        string? above = Path.GetDirectoryName(Path.GetDirectoryName(self));
        if (above is { Length: > 3 })
        {
            bool numbered = Path.GetFileName(Path.GetDirectoryName(self))!.Any(char.IsAsciiDigit);
            Check("the same program one folder below counts only in a numbered folder",
                running.IsRunning(new LaunchIdentity(Path.Combine(above, Path.GetFileName(self)), null, null)) == numbered);
        }

        Check("a version's folder below counts", RunningApps.IsVersionOf(@"C:\Apps\Chat\app-1.0.9271\Chat.exe", @"C:\Apps\Chat\Chat.exe"));
        Check("a folder with no number does not", !RunningApps.IsVersionOf(@"C:\Apps\Chat\beta\Chat.exe", @"C:\Apps\Chat\Chat.exe"));
        Check("nor two folders down", !RunningApps.IsVersionOf(@"C:\Tools\envs\v3\tool.exe", @"C:\Tools\tool.exe"));
        Check("nor another program there", !RunningApps.IsVersionOf(@"C:\Apps\Chat\app-1.0\Other.exe", @"C:\Apps\Chat\Chat.exe"));
        Check("nor a folder beside it", !RunningApps.IsVersionOf(@"C:\Apps\Chat2\app-1.0\Chat.exe", @"C:\Apps\Chat\Chat.exe"));

        Check("nothing is not running", !running.IsRunning(null));
        Check("an app ID nobody has is not running", !running.IsRunning(new LaunchIdentity(null, "No.Such.App_zz!App", null)));
        Check("and has no windows", running.WindowsOf(new LaunchIdentity(null, "No.Such.App_zz!App", null)).Count == 0);
        Check("this program has no window to close", running.WindowsOf(new LaunchIdentity(self, null, null)).Count == 0);
    }

    // ---- Settings ----------------------------------------------------------

    private static void Settings()
    {
        var launcher = new LauncherConfig
        {
            Groups =
            [
                null!,
                new LauncherGroupConfig { Name = null!, Items = null! },
                new LauncherGroupConfig
                {
                    Name = "A",
                    Hotkey = "Ctrl+Alt+F9",
                    Items = [null!, new LauncherItemConfig { Name = null!, Target = null! }, new LauncherItemConfig { Name = null!, Target = "  " }, new LauncherItemConfig { Name = null!, Target = "C:\\x.exe" }],
                },
            ],
        };
        launcher.Tidy();
        Check("tidying drops what is empty", launcher.Groups.Count == 2 && launcher.Groups[0].Items.Count == 0 && launcher.Groups[1].Items.Count == 1 && launcher.Groups[1].Items[0].Name == "");

        var config = new AppConfig { Launcher = launcher };
        var copy = ConfigStore.Clone(config);
        Check("the launcher survives a round trip", ConfigStore.Text(copy.Launcher) == ConfigStore.Text(config.Launcher) && copy.Launcher.Groups[1].Hotkey == "Ctrl+Alt+F9");

        copy.Launcher.Groups[1].Items.Add(new LauncherItemConfig { Name = "B", Target = "C:\\y.exe" });
        Check("and a change shows", ConfigStore.Text(copy.Launcher) != ConfigStore.Text(config.Launcher));

        var sheet = CheatSheet.Build(config);
        var section = sheet.Sections.FirstOrDefault(s => s.Title == "Launcher");
        Check("a group's hotkey is on the cheat sheet", section != null && section.Rows.Any(row => row.Where == "Start A"));

        config.Launcher.Enabled = false;
        Check("and not with the launcher off", CheatSheet.Build(config).Sections.All(s => s.Title != "Launcher"));

        var defaults = new AppConfig();
        Check("defaults: launcher on, with no groups", defaults.Launcher.Enabled && defaults.Launcher.Groups.Count == 0);
        Check("defaults: every part at the left end", PanelPartNames.Parse(defaults.Panel.LeftParts) == (PanelParts.All & ~PanelParts.Mic));
        Check("defaults: no network speed on the panel", !defaults.Panel.ShowNetwork);
        Check("defaults: Ctrl and Alt together for the wheel anywhere", Hotkey.HoldKeysFromName(defaults.AnywhereKey) == (0x11 | (0x12 << 8)));
        Check("one held key reads as before", Hotkey.HoldKeysFromName("CapsLock") == (int)Hotkey.HoldKeyFromName("CapsLock") && Hotkey.HoldKeysFromName("none") == 0 && Hotkey.HoldKeysFromName("Ctrl+Nope") == 0);
    }

    // ---- The launcher's card -------------------------------------------------

    private static void Card()
    {
        // Enough groups that the card can't fit any screen.
        var launcher = new LauncherConfig { ShowClaude = false };
        for (int g = 0; g < 60; g++)
        {
            var group = new LauncherGroupConfig { Name = $"Group {g}" };
            for (int i = 0; i < g % 9; i++)
                group.Items.Add(new LauncherItemConfig { Name = $"Item {g}.{i}", Target = $"C:\\no-such-folder-zz\\{g}-{i}.exe" });
            launcher.Groups.Add(group);
        }

        var card = new LauncherCard(new LauncherHost
        {
            Config = () => launcher,
            Edit = _ => { },
            ShowMenu = (_, _) => { },
            OpenSettings = () => { },
            Problem = _ => { },
            TaskbarApps = () => [],
        });

        try
        {
            int room = Screen.FromPoint(Cursor.Position).WorkingArea.Height;
            using var top = card.Render(1f);
            card.Settle(10000);

            Check("a card too tall for the screen is cut to it", top.Bitmap.Height <= room && top.Bitmap.Height > room / 2, $"{top.Bitmap.Height} of {room}");
            Check("its first place is the wheel's, over all of it", top.Hits.Count > 0 && top.Hits[0].Wheel != null && top.Hits[0].Bounds.Height == top.Bitmap.Height);
            Check("only that place has a wheel", top.Hits.Count(hit => hit.Wheel != null) == 1);
            Check("every place is inside the picture", top.Hits.All(hit => hit.Bounds.Top >= 0 && hit.Bounds.Bottom <= top.Bitmap.Height && hit.Bounds.Height > 0));

            // Three turns of the wheel towards the user move it down.
            top.Hits[0].Wheel!(-3);
            using var moved = card.Render(1f);
            Check("the wheel moves it", moved.Bitmap.Height == top.Bitmap.Height && !SamePlaces(top, moved));
            Check("and every place is still inside", moved.Hits.All(hit => hit.Bounds.Top >= 0 && hit.Bounds.Bottom <= moved.Bitmap.Height && hit.Bounds.Height > 0));

            // Turned back by more than it was moved, it stops at the top.
            moved.Hits[0].Wheel!(50);
            using var back = card.Render(1f);
            Check("it stops at the top", SamePlaces(top, back));

            // And at the bottom, where the last thing is the pair of buttons.
            back.Hits[0].Wheel!(-100000);
            using var end = card.Render(1f);
            var last = end.Hits[^1].Bounds;
            Check("it stops at the bottom", last.Bottom <= end.Bitmap.Height && last.Bottom > end.Bitmap.Height - 40, $"{last}");
        }
        finally
        {
            card.Closed();
        }

        // A short card is left whole and has no wheel.
        var small = new LauncherConfig { ShowClaude = false };
        small.Groups.Add(new LauncherGroupConfig { Name = "One", Items = [new LauncherItemConfig { Name = "x", Target = "C:\\no-such-folder-zz\\x.exe" }] });
        var little = new LauncherCard(new LauncherHost
        {
            Config = () => small,
            Edit = _ => { },
            ShowMenu = (_, _) => { },
            OpenSettings = () => { },
            Problem = _ => { },
            TaskbarApps = () => [],
        });

        try
        {
            using var image = little.Render(1f);
            little.Settle(5000);
            Check("a short card has no wheel", image.Hits.All(hit => hit.Wheel == null));

            // Item, Start all, Add, the group's name (a menu), New group, Edit.
            Check("a short card's places", image.Hits.Count(hit => hit.Click != null) == 5 && image.Hits.Count(hit => hit.Menu != null) == 2, $"{image.Hits.Count(hit => hit.Click != null)} to click, {image.Hits.Count(hit => hit.Menu != null)} with a menu");
        }
        finally
        {
            little.Closed();
        }

        // Four in a group fill its one row, and adding moves up beside the name.
        var full = new LauncherSection("Full", null, Enumerable.Range(0, 4).Select(i => new LauncherCell($"Item {i}", $"C:\\{i}.exe", false, null)).ToList());
        var three = new LauncherSection("Three", null, Enumerable.Range(0, 3).Select(i => new LauncherCell($"Item {i}", $"C:\\{i}.exe", false, null)).ToList());
        using var fullCard = LauncherCard.Draw([full], null, 1f);
        using var threeCard = LauncherCard.Draw([three], null, 1f);
        Check("a full row doesn't make a row for adding", fullCard.Bitmap.Height == threeCard.Bitmap.Height, $"{fullCard.Bitmap.Height} against {threeCard.Bitmap.Height}");
    }

    private static bool SamePlaces(CardImage a, CardImage b)
    {
        if (a.Hits.Count != b.Hits.Count)
            return false;

        for (int i = 0; i < a.Hits.Count; i++)
        {
            if (a.Hits[i].Bounds != b.Hits[i].Bounds)
                return false;
        }

        return true;
    }
}
