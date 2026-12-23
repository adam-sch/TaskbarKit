using System.Drawing.Imaging;

namespace TaskbarKit;

/// <summary>
/// Draws every card with made-up contents, so their look can be checked
/// without the screen: each to a file of its own, and all together on one
/// sheet. Nothing here reads the PC's devices, apps or settings, so the
/// pictures are safe to show anyone.
/// </summary>
internal static class CardPreviews
{
    /// <param name="scaleText">Device pixels per DIP as text, such as "1.25". That is also the default.</param>
    public static int Dump(string directory, string? scaleText)
    {
        float scale = float.TryParse(scaleText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float given)
            ? Math.Clamp(given, 0.5f, 4f)
            : 1.25f;

        Directory.CreateDirectory(directory);
        var cards = new List<(string Name, CardImage Image)>();
        foreach (var (name, draw) in Samples())
        {
            var image = draw(scale);
            cards.Add((name, image));
            string file = Path.Combine(directory, $"card-{name}.png");
            image.Bitmap.Save(file, ImageFormat.Png);
            Console.WriteLine($"{file}  {image.Bitmap.Width}x{image.Bitmap.Height}  {image.Hits.Count} place(s) that answer the mouse");
        }

        // The sheet: cards side by side on a backdrop the colour of a dark desktop.
        int gap = (int)(24 * scale);
        int width = gap + cards.Sum(card => card.Image.Bitmap.Width + gap);
        int height = gap * 2 + cards.Max(card => card.Image.Bitmap.Height);
        using (var sheet = new Bitmap(width, height, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.FromArgb(0x0c, 0x0c, 0x0c));
                int x = gap;
                foreach (var (_, image) in cards)
                {
                    g.DrawImageUnscaled(image.Bitmap, x, gap);
                    using var edge = new Pen(Theme.Edge);
                    g.DrawRectangle(edge, x - 1, gap - 1, image.Bitmap.Width + 1, image.Bitmap.Height + 1);
                    x += image.Bitmap.Width + gap;
                }
            }

            string path = Path.Combine(directory, "cards-preview.png");
            sheet.Save(path, ImageFormat.Png);
            Console.WriteLine(path);
        }

        foreach (var (_, image) in cards)
            image.Dispose();
        return 0;
    }

    /// <summary>
    /// Times the drawing of each card: how long one takes once the code is
    /// warm, and how much memory it asks for. A card that ticks is drawn
    /// again that often while it is open, so this is what an open card costs.
    /// </summary>
    public static int Bench(string? scaleText)
    {
        float scale = float.TryParse(scaleText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float given)
            ? Math.Clamp(given, 0.5f, 4f)
            : 1.25f;

        const int Runs = 200;
        Console.WriteLine($"each card drawn {Runs} times at scale {scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        foreach (var (name, draw) in Samples())
        {
            for (int i = 0; i < 30; i++)
                draw(scale).Dispose();

            long before = GC.GetAllocatedBytesForCurrentThread();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < Runs; i++)
                draw(scale).Dispose();
            timer.Stop();
            long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / Runs;
            Console.WriteLine($"  {name,-16} {timer.Elapsed.TotalMilliseconds / Runs,6:0.00} ms  {bytes / 1024.0,7:0.0} KB managed");
        }

        return 0;
    }

    private static IEnumerable<(string Name, Func<float, CardImage> Draw)> Samples()
    {
        var now = new DateTime(2026, 3, 14, 21, 42, 7);
        yield return ("system", scale => SystemCard.Draw(SampleSystem(), scale, null));
        yield return ("system-starting", scale => SystemCard.Draw(new SystemModel(null, SampleGraphics(), "↓ 0K  ↑ 0K", TimeSpan.FromMinutes(42)), scale, null));

        // A graphics card that is hot and full, and a PC without one.
        yield return ("system-hot", scale => SystemCard.Draw(SampleSystem() with { Graphics = new(100, (long)(15.7 * (1L << 30)), 16L << 30, 91.4) }, scale, null));
        yield return ("system-no-graphics", scale => SystemCard.Draw(SampleSystem() with { Graphics = null }, scale, null));
        yield return ("clock", scale => ClockCard.Draw(now, 0, scale, null));
        yield return ("clock-turned", scale => ClockCard.Draw(now, 2, scale, _ => { }));
        yield return ("weather", scale => WeatherCard.Draw(SampleWeather(), scale));

        // One for each sky, at an hour that suits it.
        yield return ("weather-clear", scale => WeatherCard.Draw(SampleSky(0, 13.2, 78, 0), scale, SkyTime(13.2)));
        yield return ("weather-sunset", scale => WeatherCard.Draw(SampleSky(1, 19.1, 66, 0), scale, SkyTime(19.1)));
        yield return ("weather-partly", scale => WeatherCard.Draw(SampleSky(2, 10.5, 61, 10), scale, SkyTime(10.5)));
        yield return ("weather-night", scale => WeatherCard.Draw(SampleSky(0, 23.4, 48, 0), scale, SkyTime(23.4)));
        yield return ("weather-rain", scale => WeatherCard.Draw(SampleSky(63, 15.5, 54, 90), scale, SkyTime(15.5)));
        yield return ("weather-thunder", scale => WeatherCard.Draw(SampleSky(95, 20.6, 71, 80), scale, SkyTime(20.6)));

        // Near a pole in winter, from a place with a long name, read two hours ago.
        yield return ("weather-polar", scale => WeatherCard.Draw(
            SampleSky(1, 9.7, -17, 0) with { Sunrise = SkyTime(0), Sunset = SkyTime(0), IsDay = false, Place = "A Settlement With A Remarkably Long Name, Far North" },
            scale, SkyTime(11.7)));
        yield return ("weather-snow", scale => WeatherCard.Draw(SampleSky(73, 9.5, -4, 85), scale, SkyTime(9.5)));
        yield return ("weather-fog", scale => WeatherCard.Draw(SampleSky(45, 7.6, 43, 15), scale, SkyTime(7.6)));
        yield return ("media", scale => MediaCard.Draw(SampleMedia(SampleCover()), scale, null));
        yield return ("media-paused", scale => MediaCard.Draw(SampleMedia(null) with { Playing = false, Title = "A Talk With a Long Title That Runs On to a Second Line and Then Further Still", Album = "", Duration = TimeSpan.FromMinutes(83), Position = TimeSpan.FromMinutes(21.4), CanPrevious = false }, scale, null));

        // With actions that do nothing, so the places that answer are counted.
        yield return ("media-two", scale => MediaCard.Draw(SampleMedia(SampleCover()) with { Players = [new(1, "Music Player", 0, true), new(2, "Web Browser", 0, false)], Shown = 1 }, scale, NoMedia));
        yield return ("media-two-live", scale => MediaCard.Draw(SampleMedia(null) with
        {
            Title = "A Live Stream", Artist = "", Album = "", Source = "Web Browser", Duration = TimeSpan.Zero, CanPrevious = false, CanNext = false, CanSeek = false,
            Players = [new(1, "Music Player", 0, false), new(2, "Web Browser", 0, true)], Shown = 2,
        }, scale, NoMedia));
        yield return ("media-four", scale => MediaCard.Draw(SampleMedia(SampleCover()) with
        {
            Source = "The Example Radio Player",
            Players = [new(1, "The Example Radio Player", 0, true), new(2, "Another Browser Entirely", 0, true), new(3, "Podcasts And Audiobooks", 0, false), new(4, "Video Library Player", 0, false)], Shown = 1,
        }, scale, NoMedia));
        yield return ("media-same", scale => MediaCard.Draw(SampleMedia(null) with
        {
            Title = "A Talk About Bridges", Artist = "example.com", Album = "", Source = "Web Browser", Playing = false,
            Players = [new(1, "Web Browser", 1, true), new(2, "Web Browser", 2, false)], Shown = 2,
        }, scale, NoMedia));
        yield return ("volume", scale => VolumeCard.Draw(SampleVolume(), scale, null));
        yield return ("volume-none", scale => VolumeCard.Draw(SampleVolume() with { DeviceName = "No playback device", Outputs = [], Apps = [], HasDevice = false }, scale, null));
        yield return ("volume-mics", scale => VolumeCard.Draw(SampleVolume() with { MicsOpen = true, MicMuted = true }, scale, null));
        yield return ("volume-one-mic", scale => VolumeCard.Draw(SampleVolume() with { Mics = [new("Headset Microphone", "Wireless Headset", true)] }, scale, null));
        yield return ("volume-no-mic", scale => VolumeCard.Draw(SampleVolume() with { Mics = [], MicMuted = null }, scale, null));

        // The hotkey a new install has, which leaves no room beside it.
        yield return ("volume-long-key", scale => VolumeCard.Draw(SampleVolume() with { MicHotkey = "Ctrl+Alt+F10" }, scale, null));
        yield return ("volume-long-mic", scale => VolumeCard.Draw(SampleVolume() with { Mics = LongMics(), MicsOpen = true }, scale, null));
        yield return ("volume-long-both", scale => VolumeCard.Draw(SampleVolume() with { Mics = LongMics(), MicMuted = true, MicHotkey = "Ctrl+Alt+F10" }, scale, null));
        yield return ("volume-many", scale => VolumeCard.Draw(SampleVolume() with { Apps = [.. SampleVolume().Apps, new("Video Player", null, 0.7f, false, false), new("Web Radio", null, 0.5f, false, false)], MoreApps = 3 }, scale, null));
        yield return ("mic", scale => MicCard.Draw("Pause", scale, null));
        yield return ("launcher", scale => LauncherCard.Draw(SampleLauncher(), SampleClaude(), scale));
        yield return ("launcher-empty", scale => LauncherCard.Draw([], null, scale));
        yield return ("popup-level", scale => OsdForm.DrawLevel("Volume", 0.38f, false, scale, 4000));
        yield return ("popup-muted", scale => OsdForm.DrawLevel("Music Player", 0.62f, true, scale, 4000));
        yield return ("popup-problem", scale => OsdForm.DrawMessage(Glyphs.Warning, "Couldn't switch to Headphones", scale, 4000));
        yield return ("popup-mic", scale => OsdForm.DrawMessage(Glyphs.MicrophoneOff, "Microphone muted", scale, 4000));
    }

    private static List<LauncherSection> SampleLauncher()
    {
        static LauncherCell Cell(string name, bool running = false) => new(name, "", running, null);
        return
        [
            new("Games", null, [Cell("Game Store", true), Cell("Launcher"), Cell("Mod Manager")]),
            new("Sim racing", "Ctrl+Alt+F9", [Cell("Racing Sim"), Cell("Dashboard", true), Cell("Wheel Tuner", true), Cell("Window Sizer"), Cell("Track Maps")]),
            new("Social", null, [Cell("Chat", true), Cell("Messages")]),
        ];
    }

    private static LauncherSection SampleClaude() => new("Claude", null,
    [
        new("New chat", "", false, null), new("Chats", "", false, null), new("Projects", "", false, null), new("New Code", "", false, null),
    ],
    [
        new("Photo library clean-up", "12 min ago", ""), new("Website redesign", "Yesterday", ""), new("Trip planning notes", "Nov 30", ""),
    ]);

    private static SystemModel SampleSystem()
    {
        double[] cores = [0.34, 0.12, 0.05, 0.02, 0.61, 0.18, 0.08, 0.03, 0.97, 0.22, 0.04, 0.01, 0.15, 0.06, 0.02, 0.0];
        ProcessLoad[] byCpu =
        [
            new("A Game", 9.4, 6_200L << 20, 1),
            new("browser", 2.3, 2_900L << 20, 31),
            new("Music Player", 0.6, 410L << 20, 4),
            new("dwm", 0.4, 118L << 20, 1),
            new("A Very Long Process Name Indeed", 0.2, 96L << 20, 1),
        ];
        ProcessLoad[] byMemory =
        [
            new("A Game", 9.4, 6_200L << 20, 1),
            new("browser", 2.3, 2_900L << 20, 31),
            new("Memory Compression", 0, 960L << 20, 1),
            new("Voice Chat", 0, 480L << 20, 6),
            new("Music Player", 0.6, 410L << 20, 4),
            new("svchost", 0.1, 300L << 20, 90),
        ];
        var snapshot = new SystemSnapshot(18.6, cores, byCpu, byMemory, (long)(17.4 * (1L << 30)), (long)(61.7 * (1L << 30)), 314, 6104, 173_873);
        return new SystemModel(snapshot, SampleGraphics(), "↓ 1.2M  ↑ 64K", new TimeSpan(3, 4, 12, 0));
    }

    private static readonly MediaActions NoMedia = new(() => { }, () => { }, () => { }, _ => { }, _ => { });

    private static GraphicsSnapshot SampleGraphics() => new(43.4, (long)(9.1 * (1L << 30)), 16L << 30, 64);

    private static MediaModel SampleMedia(Bitmap? cover) => new(
        "Night Drive",
        "The Example Band",
        "Roads at Dusk",
        "Music Player",
        Playing: true,
        Position: TimeSpan.FromSeconds(83),
        Duration: TimeSpan.FromSeconds(214),
        cover,
        CanPrevious: true,
        CanNext: true,
        CanPlayPause: true,
        CanSeek: true);

    // A made-up cover: a dusk sky over a road. Made once, so timing the card
    // doesn't time this; the preview run ends before it would need disposing.
    private static Bitmap? _cover;

    private static Bitmap SampleCover() => _cover ??= MakeCover();

    private static Bitmap MakeCover()
    {
        var cover = new Bitmap(200, 200);
        using var g = Graphics.FromImage(cover);
        using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 200, 200), Color.FromArgb(0x2b, 0x2f, 0x4a), Color.FromArgb(0xd9, 0x7b, 0x4f), 90f))
            g.FillRectangle(sky, 0, 0, 200, 200);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var sun = new SolidBrush(Color.FromArgb(0xf4, 0xd5, 0x8a)))
            g.FillEllipse(sun, 70, 96, 60, 60);
        using (var ground = new SolidBrush(Color.FromArgb(0x1b, 0x1b, 0x22)))
            g.FillRectangle(ground, 0, 132, 200, 68);
        using (var road = new SolidBrush(Color.FromArgb(0x3a, 0x3a, 0x44)))
            g.FillPolygon(road, [new Point(92, 132), new Point(108, 132), new Point(170, 200), new Point(30, 200)]);
        return cover;
    }

    private static VolumeModel.Mic[] LongMics() =>
    [
        new("Microphone", "Example Studio Condenser With A Remarkably Long Name", true),
        new("A Microphone Array With A Name Longer Than The Card Is Wide", "Example Audio", false),
    ];

    private static VolumeModel SampleVolume() => new(
        "Headphones",
        Glyphs.Headphones,
        0.38f,
        false,
        [
            new VolumeModel.Output("Headphones", "USB Audio DAC", true, true),
            new VolumeModel.Output("Speakers", "High Definition Audio Device", false, false),
            new VolumeModel.Output("Monitor", "Display Audio", false, false),
        ],
        [
            new VolumeModel.App("Web Browser", null, 0.8f, false, true),
            new VolumeModel.App("Music Player", null, 0.45f, false, true),
            new VolumeModel.App("A Game With A Long Name", null, 1f, true, false),
            new VolumeModel.App("Voice Chat", null, 0.6f, false, false),
        ],
        false,
        "Pause",
        [
            new VolumeModel.Mic("Microphone", "USB Desk Mic", true),
            new VolumeModel.Mic("Headset Microphone", "Wireless Headset", false),
            new VolumeModel.Mic("Microphone", "Webcam", false),
        ]);

    private static DateTime SkyTime(double hour) => new DateTime(2026, 4, 18).AddHours(hour);

    /// <summary>A made-up day with one kind of weather all through it.</summary>
    private static WeatherSnapshot SampleSky(int code, double hour, double temperature, int chance)
    {
        var now = SkyTime(hour);
        var start = now.Date.AddHours(Math.Floor(hour));
        var rise = now.Date.AddHours(6.3);
        var set = now.Date.AddHours(19.6);
        var hours = Enumerable.Range(0, 12).Select(i => start.AddHours(i)).Select((time, i) =>
            new HourForecast(time, temperature + 7 * Math.Sin((time.Hour - 9) / 24.0 * 2 * Math.PI) - 7 * Math.Sin((start.Hour - 9) / 24.0 * 2 * Math.PI),
                code, time.Hour is >= 7 and < 20, Math.Max(0, chance - i * 6))).ToList();
        int[] codes = [code, 2, 0, 3, 61, 80, 1];
        var days = codes.Select((each, i) => new DayForecast(now.Date.AddDays(i), temperature - 12 + i % 3 * 4, temperature + 5 - i % 4 * 3, each, i == 0 ? chance : each >= 51 ? 60 : 0)).ToList();
        return new WeatherSnapshot(temperature, temperature - 12, temperature + 5, code, now >= rise && now < set, DateTime.UtcNow.AddMinutes(-8), "Springfield, Illinois")
        {
            Hours = hours,
            Days = days,
            FeelsLike = temperature - 2,
            Wind = 12,
            WindFrom = 230,
            Humidity = 48,
            Sunrise = rise,
            Sunset = set,
        };
    }

    private static WeatherSnapshot SampleWeather()
    {
        var start = DateTime.Now;
        start = new DateTime(start.Year, start.Month, start.Day, start.Hour, 0, 0);
        int[] codes = [2, 2, 3, 61, 63, 63, 80, 3, 2, 1, 0, 0];
        double[] temperatures = [52, 51, 49, 48, 47, 46, 46, 45, 44, 43, 42, 41];
        int[] chances = [10, 20, 45, 70, 85, 80, 55, 30, 15, 5, 0, 0];
        var hours = new List<HourForecast>();
        for (int i = 0; i < 12; i++)
            hours.Add(new HourForecast(start.AddHours(i), temperatures[i], codes[i], start.AddHours(i).Hour is >= 7 and < 18, chances[i]));

        int[] dayCodes = [63, 3, 2, 0, 71, 95, 45];
        double[] lows = [41, 38, 36, 33, 28, 35, 39];
        double[] highs = [58, 55, 57, 61, 34, 49, 52];
        int[] dayChances = [85, 30, 10, 0, 60, 75, 20];
        var days = new List<DayForecast>();
        for (int i = 0; i < 7; i++)
            days.Add(new DayForecast(start.Date.AddDays(i), lows[i], highs[i], dayCodes[i], dayChances[i]));

        return new WeatherSnapshot(52, 41, 58, 2, false, DateTime.UtcNow.AddMinutes(-8), "Springfield, Illinois")
        {
            Hours = hours,
            Days = days,
            Soon =
            [
                (DateTime.Now.AddMinutes(-5), 0), (DateTime.Now.AddMinutes(10), 0), (DateTime.Now.AddMinutes(25), 0.4),
                (DateTime.Now.AddMinutes(40), 1.2), (DateTime.Now.AddMinutes(55), 1.7), (DateTime.Now.AddMinutes(70), 1.3),
                (DateTime.Now.AddMinutes(85), 0.8), (DateTime.Now.AddMinutes(100), 0.3), (DateTime.Now.AddMinutes(115), 0.1),
            ],
            FeelsLike = 49,
            Wind = 8,
            WindFrom = 315,
            WindUnit = "mph",
            Humidity = 62,
            Sunrise = start.Date.AddHours(7).AddMinutes(12),
            Sunset = start.Date.AddHours(16).AddMinutes(31),
        };
    }
}
