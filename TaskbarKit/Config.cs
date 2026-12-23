using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace TaskbarKit;

internal sealed class DeviceRef
{
    /// <summary>Endpoint ID, filled in when the device is picked from the tray menu.</summary>
    public string? Id { get; set; }

    /// <summary>Device name, or the start of it. Used when the ID is missing or no longer matches.</summary>
    public string Name { get; set; } = "";

    /// <summary>"headphones", "speakers", or "auto" to guess from the name.</summary>
    public string Icon { get; set; } = "auto";
}

internal sealed class WheelConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>Volume change per wheel notch. Native mode moves in steps of 2.</summary>
    public int StepPercent { get; set; } = 2;

    /// <summary>"native" uses the Windows volume flyout; "api" sets the level directly and shows TaskbarKit's own popup.</summary>
    public string Mode { get; set; } = "native";
}

internal sealed class PanelConfig
{
    /// <summary>Show the clock and weather on the taskbar, just left of the tray.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Size of everything in the panel. 1 is the designed size, 1.2 is a fifth larger.</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>Show the output device and its volume.</summary>
    public bool ShowVolume { get; set; } = true;

    /// <summary>Show processor and memory use.</summary>
    public bool ShowMeters { get; set; } = true;

    /// <summary>
    /// Show the network speed beside the processor and memory figures, on
    /// every panel that has them. Off, the speeds are still on the System card.
    /// </summary>
    public bool ShowNetwork { get; set; }

    /// <summary>Show the launcher's button, which opens the groups of things to start.</summary>
    public bool ShowLauncher { get; set; } = true;

    /// <summary>
    /// The parts that sit at the left end of the main taskbar when that end
    /// is empty, as it is with the icons in the middle: any of "launcher",
    /// "meters", "media", "volume", "clock" and "weather". Where the left
    /// end is taken, or too small, they stay with the rest beside the tray.
    /// Empty keeps everything beside the tray.
    /// </summary>
    public List<string> LeftParts { get; set; } = new() { "launcher", "meters", "media", "volume", "clock", "weather" };

    /// <summary>Show what's playing. Scrolling over it skips tracks; a middle click plays or pauses.</summary>
    public bool ShowMedia { get; set; } = true;

    /// <summary>Resting the cursor on a part of the panel opens a card with more about it.</summary>
    public bool ShowCards { get; set; } = true;

    /// <summary>
    /// Show a panel on the taskbars Windows puts on other monitors too, in
    /// the empty space beside their buttons. What each one shows is set per
    /// monitor, under <see cref="SideBarsConfig.Monitors"/>.
    /// </summary>
    public bool OtherTaskbars { get; set; } = true;
}

/// <summary>
/// What one of the other monitors shows: on its Windows taskbar if it has
/// one, and otherwise on a bar of TaskbarKit's own. A monitor with no entry
/// takes these defaults.
/// </summary>
internal sealed class MonitorBarConfig
{
    /// <summary>
    /// Which monitor, by where it is from the main one: "left", "right",
    /// "above" or "below". A second one on the same side is "left 2".
    /// <c>TaskbarKit.exe --monitors</c> lists the names on this PC.
    /// </summary>
    public string Monitor { get; set; } = "";

    /// <summary>Show anything on this monitor.</summary>
    public bool Enabled { get; set; } = true;

    public bool ShowClock { get; set; } = true;
    public bool ShowWeather { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowMedia { get; set; }
    public bool ShowMeters { get; set; }
    public bool ShowLauncher { get; set; } = true;

    /// <summary>
    /// Where the parts sit: "left", "center", "right", or "auto". On a bar,
    /// auto is the right. On a Windows taskbar, where only the empty space
    /// can be used, auto and "left" are the left end when that is free (the
    /// icons are in the middle) and otherwise beside the clock; "right" is
    /// beside the clock; "center" is the middle of the widest gap.
    /// </summary>
    public string Align { get; set; } = "auto";
}

/// <summary>
/// TaskbarKit's own bars: a strip like the taskbar on each monitor that has no
/// Windows taskbar, holding the panel. Each monitor chooses its own parts, and
/// the same choices apply to the panel on a Windows taskbar there
/// (<see cref="PanelConfig.OtherTaskbars"/>), whether or not bars are on.
/// </summary>
internal sealed class SideBarsConfig
{
    /// <summary>Put a bar on each monitor that has no Windows taskbar.</summary>
    public bool Enabled { get; set; }
    public List<MonitorBarConfig> Monitors { get; set; } = new();

    /// <summary>The settings for a monitor by name, or the defaults when it has none.</summary>
    public MonitorBarConfig For(string monitor) =>
        Monitors.FirstOrDefault(m => string.Equals(m.Monitor?.Trim(), monitor, StringComparison.OrdinalIgnoreCase))
        ?? new MonitorBarConfig { Monitor = monitor };
}

internal sealed class WeatherConfig
{
    /// <summary>
    /// Where the weather is for: a city ("Chicago" or "Chicago, IL"), a postal
    /// code, or coordinates ("41.88, -87.63"). Leave empty for no weather.
    /// </summary>
    public string Location { get; set; } = "";

    /// <summary>"fahrenheit" or "celsius".</summary>
    public string Units { get; set; } = "fahrenheit";
}

/// <summary>
/// The settings. Each PC keeps its own config.json next to the exe; a missing
/// file is written out with the defaults below, and a setting missing from the
/// file takes its default.
/// </summary>
internal sealed class AppConfig
{
    public PanelConfig Panel { get; set; } = new();
    public SideBarsConfig SideBars { get; set; } = new();
    public WeatherConfig Weather { get; set; } = new();
    public LauncherConfig Launcher { get; set; } = new();

    /// <summary>
    /// The devices the swap goes through, in order, two or more. Picked from
    /// the tray menu on each PC.
    /// </summary>
    public List<DeviceRef> SwapDevices { get; set; } = new();
    public bool SwitchCommunicationsDevice { get; set; } = true;

    // The hotkey defaults work on any keyboard: Ctrl+Alt+F10, F11 and F12 for
    // the mic, the swap and the mixer. F13 and Pause are extras for keyboards
    // that have them. Ctrl+Alt with a letter is avoided because on many
    // layouts that is AltGr, which types characters; Ctrl+Backspace is avoided
    // because a global hotkey would take "delete the previous word" from every app.

    /// <summary>Global hotkeys that swap the audio device, such as "Ctrl+F13".</summary>
    public List<string> SwapHotkeys { get; set; } = new() { "Ctrl+Alt+F11", "Ctrl+F13", "Shift+F13", "Ctrl+Shift+F13" };

    /// <summary>Global hotkeys that open the volume mixer.</summary>
    public List<string> MixerHotkeys { get; set; } = new() { "Ctrl+Alt+F12" };

    /// <summary>Global hotkeys that mute and unmute the microphone.</summary>
    public List<string> MicMuteHotkeys { get; set; } = new() { "Ctrl+Alt+F10", "Pause" };

    /// <summary>
    /// Modifiers that turn a middle click on the taskbar into "open the mixer".
    /// "Ctrl|Shift" means either one, "Ctrl+Shift" both, "none" turns it off.
    /// </summary>
    public string MixerClickModifiers { get; set; } = "Ctrl|Shift";

    /// <summary>
    /// "classic" (the per-app mixer window; the same trigger closes it again),
    /// "flyout" (the Win+Ctrl+V sound output panel) or "settings".
    /// </summary>
    public string Mixer { get; set; } = "classic";

    /// <summary>
    /// A key that, while held, makes the wheel change volume and the middle
    /// button mute anywhere on screen: one key, or two joined with a plus that
    /// must both be held. "none" turns it off. It was Left Ctrl until
    /// 2026-12-19, which took Ctrl with the wheel, zoom in most apps, from
    /// everything; a file that still says so is read as Ctrl+Alt.
    /// </summary>
    public string AnywhereKey { get; set; } = "Ctrl+Alt";

    public bool ShowSwapPopup { get; set; } = true;
    public WheelConfig Wheel { get; set; } = new();

    /// <summary>Middle-clicking empty taskbar space toggles mute.</summary>
    public bool MiddleClickMute { get; set; } = true;

    /// <summary>Scrolling over the button of an app that is playing sound changes that app's volume.</summary>
    public bool AppVolume { get; set; } = true;

    /// <summary>Middle-clicking a running app's taskbar button closes its windows.</summary>
    public bool MiddleClickClose { get; set; } = true;

    /// <summary>Holding Alt on its own over empty taskbar space shows a cheat sheet of these controls.</summary>
    public bool CheatSheet { get; set; } = true;

    /// <summary>Keep the PC from sleeping and the screen from turning off while the app runs.</summary>
    public bool KeepAwake { get; set; }

    /// <summary>Install new releases from GitHub by themselves. See Updater.cs.</summary>
    public bool AutoUpdate { get; set; } = true;
}

internal static class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // The file is edited by hand, so "Ctrl+F13" stays as typed instead of
        // having its plus sign written as a \u escape.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string FilePath { get; } = Path.Combine(AppContext.BaseDirectory, "config.json");

    /// <summary>True once a load found no settings file and wrote one with the defaults: a first run.</summary>
    public static bool CreatedFresh { get; private set; }

    /// <summary>A part of the settings as the file would hold it, to tell whether two are the same.</summary>
    public static string Text<T>(T part) => JsonSerializer.Serialize(part, Options);

    /// <summary>A separate copy, for the settings window to change until Save.</summary>
    public static AppConfig Clone(AppConfig config) =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(config, Options), Options) ?? new AppConfig();

    /// <summary>
    /// The settings as they are now, with what the settings window changed put
    /// on top. Settings are taken one by one; a list counts as one setting.
    /// </summary>
    public static AppConfig Merge(AppConfig opened, AppConfig edited, AppConfig current)
    {
        var merged = MergeObjects(Node(opened), Node(edited), Node(current));
        return merged.Deserialize<AppConfig>(Options) ?? edited;

        static JsonObject Node(AppConfig config) => JsonSerializer.SerializeToNode(config, Options)!.AsObject();
    }

    private static JsonObject MergeObjects(JsonObject opened, JsonObject edited, JsonObject current)
    {
        var merged = new JsonObject();
        foreach (string name in edited.Select(p => p.Key).Union(current.Select(p => p.Key)))
        {
            // A setting that is empty is left out of the file, and so of these.
            JsonNode? was = opened[name], now = edited[name], there = current[name];
            JsonNode? take = JsonNode.DeepEquals(was, now) ? there
                : was is JsonObject a && now is JsonObject b && there is JsonObject c ? MergeObjects(a, b, c)
                : now;
            if (take != null)
                merged[name] = take.DeepClone();
        }

        return merged;
    }

    /// <summary>Keeps a copy of a file that couldn't be read, before it is written over.</summary>
    public static void SetAside()
    {
        try
        {
            if (File.Exists(FilePath))
                File.Copy(FilePath, Path.Combine(AppContext.BaseDirectory, "config.bad.json"), overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Error("Keeping a copy of config.json", ex);
        }
    }

    /// <summary>Loads the config. On a parse error returns null and sets <paramref name="error"/>.</summary>
    public static AppConfig? TryLoad(out string? error) => TryLoad(out error, out _);

    /// <summary>
    /// The same, telling a file that is wrong from one another program has
    /// locked for now, such as a backup: that one is worth another try.
    /// </summary>
    public static AppConfig? TryLoad(out string? error, out bool locked)
    {
        error = null;
        locked = false;
        try
        {
            // An editor, or the other account's copy, may be putting a new
            // file in the old one's place at this very moment.
            if (!File.Exists(FilePath))
            {
                Thread.Sleep(100);
                FinishSave(FilePath);
            }

            if (!File.Exists(FilePath))
            {
                var fresh = new AppConfig();
                fresh.Weather.Units = System.Globalization.RegionInfo.CurrentRegion.IsMetric ? "celsius" : "fahrenheit";
                Save(fresh);
                CreatedFresh = true;
                return fresh;
            }

            return Parse(ReadAllTextShared(FilePath));
        }
        catch (Exception ex)
        {
            locked = ex is IOException or UnauthorizedAccessException;
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Settings from the file's text. It can be edited by hand, so anything
    /// in it may be null; what comes out of here never is.
    /// </summary>
    internal static AppConfig Parse(string text)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(text, Options) ?? new AppConfig();
        config.SwapDevices ??= new();
        config.SwapDevices.RemoveAll(d => d == null);
        foreach (var device in config.SwapDevices)
        {
            device.Name ??= "";
            device.Icon ??= "auto";
        }

        config.SwapHotkeys = Keys(config.SwapHotkeys);
        config.MixerHotkeys = Keys(config.MixerHotkeys);
        config.MicMuteHotkeys = Keys(config.MicMuteHotkeys);
        config.Wheel ??= new();
        config.Panel ??= new();
        config.Panel.LeftParts = Keys(config.Panel.LeftParts);
        if (Hotkey.HoldKeysFromName(config.AnywhereKey) is 0xA2 or 0xA3 or 0x11)
            config.AnywhereKey = "Ctrl+Alt";
        config.SideBars ??= new();
        config.SideBars.Monitors ??= new();
        config.SideBars.Monitors.RemoveAll(m => m == null);
        config.Weather ??= new();
        config.Launcher ??= new();
        config.Launcher.Tidy();
        return config;

        static List<string> Keys(List<string>? list) => (list ?? new()).Where(k => k != null).ToList();
    }

    /// <summary>Writes the settings file. False when Windows wouldn't have it.</summary>
    public static bool Save(AppConfig config)
    {
        try
        {
            WriteWhole(FilePath, JsonSerializer.Serialize(config, Options));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Saving config", ex);
            return false;
        }
    }

    /// <summary>
    /// Puts a new text in a file's place, so a power cut or a crash part-way
    /// never leaves half of one. Windows does it as two renames, and stopped
    /// between them leaves the new text under its other name, which
    /// <see cref="FinishSave"/> puts right. The text before is kept beside it,
    /// as name.previous.json.
    /// </summary>
    internal static void WriteWhole(string path, string text)
    {
        if (!File.Exists(path))
        {
            File.WriteAllText(path, text);
            return;
        }

        // Two accounts can be saving at once, so each has a file of its own.
        string fresh = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            using var stream = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        catch (UnauthorizedAccessException)
        {
            // No new files are allowed here, but the one there is may be written in.
            File.WriteAllText(path, text);
            return;
        }
        catch (IOException)
        {
            // A full disk, most likely. The settings there are stay as they are.
            Remove(fresh);
            throw;
        }

        try
        {
            File.Replace(fresh, path, Path.ChangeExtension(path, ".previous.json"), ignoreMetadataErrors: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Something holds the file in a way that only allows writing in it.
            File.WriteAllText(path, text);
            Remove(fresh);
        }
    }

    private static void Remove(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A small file is left behind; a later save writes over it.
        }
    }

    /// <summary>
    /// With no settings file but a whole new one waiting beside it, a save
    /// was cut short: the new one takes its place.
    /// </summary>
    internal static void FinishSave(string path)
    {
        if (File.Exists(path))
            return;

        var waiting = new DirectoryInfo(Path.GetDirectoryName(path)!).GetFiles(Path.GetFileName(path) + ".*.tmp");
        foreach (var file in waiting.OrderByDescending(f => f.LastWriteTimeUtc))
        {
            try
            {
                Parse(File.ReadAllText(file.FullName));
                file.MoveTo(path);
                return;
            }
            catch (Exception ex)
            {
                Log.Error("Finishing a save that was cut short", ex);
            }
        }
    }

    // Editors often still hold the file while the change notification arrives.
    private static string ReadAllTextShared(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (attempt < 4 && (ex is IOException || ex is UnauthorizedAccessException))
            {
                Thread.Sleep(60);
            }
        }
    }
}

internal static class Log
{
    private static readonly object Gate = new();
    public static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "taskbarkit.log");

    public static void Error(string context, Exception? ex) => Write($"{context}: {ex}");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 512 * 1024)
                    info.Delete();
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
