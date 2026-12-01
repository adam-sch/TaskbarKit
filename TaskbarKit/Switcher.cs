namespace TaskbarKit;

internal readonly record struct SwapResult(bool Ok, string Message, AudioDevice? Target, DeviceRef? TargetRef);

/// <summary>Device matching and the swap itself, shared by the tray app and the command line.</summary>
internal static class Switcher
{
    /// <summary>"HEADPHONES (2- ODAC-revB USB DAC)" becomes "HEADPHONES".</summary>
    public static string ShortName(string name)
    {
        int cut = name.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? name[..cut] : name;
    }

    public static bool IsHeadphones(DeviceRef? reference, string deviceName)
    {
        string icon = reference?.Icon?.Trim().ToLowerInvariant() ?? "auto";
        if (icon is "headphones" or "headphone" or "headset")
            return true;
        if (icon is "speakers" or "speaker")
            return false;

        string name = deviceName.ToLowerInvariant();
        return name.Contains("headphone") || name.Contains("headset") || name.Contains("earphone")
            || name.Contains("earbud") || name.Contains("airpods") || name.Contains("buds");
    }

    public static AudioDevice? Resolve(DeviceRef reference, IReadOnlyList<AudioDevice> active)
    {
        if (!string.IsNullOrEmpty(reference.Id))
        {
            var byId = active.FirstOrDefault(d => d.Id == reference.Id);
            if (byId != null)
                return byId;
        }

        string name = reference.Name.Trim();
        if (name.Length == 0)
            return null;

        return active.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? active.FirstOrDefault(d => d.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            ?? active.FirstOrDefault(d => d.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The configured device a given active device corresponds to, if any.</summary>
    public static DeviceRef? FindRef(AppConfig config, AudioDevice device, IReadOnlyList<AudioDevice> active)
    {
        return config.SwapDevices.Take(2).FirstOrDefault(r => Resolve(r, active)?.Id == device.Id);
    }

    public static string DisplayName(DeviceRef reference, AudioDevice? resolved)
    {
        return ShortName(resolved?.Name ?? (reference.Name.Length > 0 ? reference.Name : "device"));
    }

    public static SwapResult Swap(AudioService audio, AppConfig config)
    {
        var pair = config.SwapDevices.Take(2).Where(r => r.Name.Length > 0 || !string.IsNullOrEmpty(r.Id)).ToList();
        if (pair.Count < 2)
            return new SwapResult(false, "Pick two devices from the tray menu first", null, null);

        var active = audio.GetActiveOutputs();
        var first = Resolve(pair[0], active);
        var second = Resolve(pair[1], active);
        var current = audio.GetDefaultOutput();

        // From the first device go to the second; from anything else go to the first.
        bool onFirst = current != null && first != null && current.Id == first.Id;
        bool onSecond = current != null && second != null && current.Id == second.Id;

        (DeviceRef Ref, AudioDevice? Device)[] candidates = onFirst
            ? [(pair[1], second)]
            : onSecond
                ? [(pair[0], first)]
                : [(pair[0], first), (pair[1], second)];

        foreach (var (reference, device) in candidates)
        {
            if (device == null)
                continue;

            return audio.SetDefaultOutput(device.Id, config.SwitchCommunicationsDevice)
                ? new SwapResult(true, ShortName(device.Name), device, reference)
                : new SwapResult(false, $"Couldn't switch to {ShortName(device.Name)}", device, reference);
        }

        return new SwapResult(false, $"{DisplayName(candidates[0].Ref, null)} isn't connected", null, candidates[0].Ref);
    }
}
