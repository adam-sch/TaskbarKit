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

    /// <summary>The devices the swap goes through, in order, leaving out empty entries.</summary>
    public static List<DeviceRef> Configured(AppConfig config)
    {
        return config.SwapDevices.Where(r => r.Name.Trim().Length > 0 || !string.IsNullOrEmpty(r.Id)).ToList();
    }

    /// <summary>The configured device a given active device corresponds to, if any.</summary>
    public static DeviceRef? FindRef(AppConfig config, AudioDevice device, IReadOnlyList<AudioDevice> active)
    {
        return Configured(config).FirstOrDefault(r => Resolve(r, active)?.Id == device.Id);
    }

    public static string DisplayName(DeviceRef reference, AudioDevice? resolved)
    {
        return ShortName(resolved?.Name ?? (reference.Name.Length > 0 ? reference.Name : "device"));
    }

    /// <summary>
    /// Where a swap goes from the current device: the next connected device in
    /// the list, wrapping round to the start. From a device that is not in the
    /// list it goes to the first connected one.
    /// </summary>
    public static (DeviceRef Ref, AudioDevice Device)? Next(AppConfig config, AudioDevice? current, IReadOnlyList<AudioDevice> active)
    {
        var list = Configured(config).Select(r => (Ref: r, Device: Resolve(r, active))).ToList();
        int at = current == null ? -1 : list.FindIndex(x => x.Device?.Id == current.Id);

        for (int step = 1; step <= list.Count; step++)
        {
            var (reference, device) = list[(at + step) % list.Count];
            if (device != null && device.Id != current?.Id)
                return (reference, device);
        }

        return null;
    }

    public static SwapResult Swap(AudioService audio, AppConfig config)
    {
        var list = Configured(config);
        if (list.Count < 2)
            return new SwapResult(false, "Pick at least two devices from the tray menu first", null, null);

        var active = audio.GetActiveOutputs();
        var next = Next(config, audio.GetDefaultOutput(), active);
        if (next is not var (reference, device))
        {
            var missing = list.FirstOrDefault(r => Resolve(r, active) == null);
            return missing != null
                ? new SwapResult(false, $"{DisplayName(missing, null)} isn't connected", null, missing)
                : new SwapResult(false, "No other device to switch to", null, null);
        }

        return audio.SetDefaultOutput(device.Id, config.SwitchCommunicationsDevice)
            ? new SwapResult(true, ShortName(device.Name), device, reference)
            : new SwapResult(false, $"Couldn't switch to {ShortName(device.Name)}", device, reference);
    }
}
