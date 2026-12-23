using System.Runtime.InteropServices;

namespace TaskbarKit;

internal enum EDataFlow
{
    eRender = 0,
    eCapture = 1,
    eAll = 2,
}

internal enum ERole
{
    eConsole = 0,
    eMultimedia = 1,
    eCommunications = 2,
}

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTYKEY
{
    public Guid fmtid;
    public uint pid;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PROPVARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public nint pointerValue;
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom
{
}

[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
internal class PolicyConfigClientCom
{
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, uint clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore properties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out uint state);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
}

// Only the leading part of the vtable is declared; nothing past GetMute is used.
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(nint notify);
    [PreserveSig] int UnregisterControlChangeNotify(nint notify);
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetMasterVolumeLevel(float levelDb, nint eventContext);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, nint eventContext);
    [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, nint eventContext);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, nint eventContext);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, nint eventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

// Undocumented but stable since Windows 7; the same interface SoundSwitch and
// EarTrumpet use. The ten slots before SetDefaultEndpoint are never called and
// exist only to keep the vtable order right.
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat();
    [PreserveSig] int GetDeviceFormat();
    [PreserveSig] int ResetDeviceFormat();
    [PreserveSig] int SetDeviceFormat();
    [PreserveSig] int GetProcessingPeriod();
    [PreserveSig] int SetProcessingPeriod();
    [PreserveSig] int GetShareMode();
    [PreserveSig] int SetShareMode();
    [PreserveSig] int GetPropertyValue();
    [PreserveSig] int SetPropertyValue();
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PROPERTYKEY key);
}

internal sealed record AudioDevice(string Id, string Name);

/// <summary>Reads and changes the default playback device, its volume, and the default microphone.</summary>
internal sealed class AudioService : IMMNotificationClient, IDisposable
{
    private const uint DeviceStateActive = 0x1;
    private const uint ClsCtxAll = 23;
    private const ushort VtLpwstr = 31;

    private static readonly Guid IID_IAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    private readonly IMMDeviceEnumerator _enumerator;
    private bool _listening;

    // The panel asks for the volume, the mute states and the device list once
    // a second. Fetching them afresh creates several COM objects each time,
    // and those pile up as open handles until the garbage collector reaches
    // them. So while Windows is reporting device changes to this object, the
    // answers are kept and only dropped when it reports one. Without those
    // reports (the one-shot commands) nothing is kept. Only answers that were
    // found are kept, so a missing device is looked for again each time.
    private readonly object _cacheGate = new();
    private volatile bool _cacheStale = true;
    private IAudioEndpointVolume? _outputVolume;
    private List<IAudioEndpointVolume>? _micVolumes;
    private List<AudioDevice>? _activeOutputs;
    private AudioDevice? _defaultOutput;

    // Asked for only by the Sound card, and so only read while it is open.
    private List<AudioDevice>? _activeInputs;
    private AudioDevice? _defaultInput;

    /// <summary>Raised on a COM worker thread when devices or the default device change.</summary>
    public event Action? Changed;

    public AudioService(bool listen)
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        if (listen)
            _listening = _enumerator.RegisterEndpointNotificationCallback(this) == 0;
    }

    /// <summary>Call with <see cref="_cacheGate"/> held, before using anything kept.</summary>
    private void DropCacheIfStale()
    {
        if (_listening && !_cacheStale)
            return;

        // Cleared first, so a change reported while the answers are being
        // fetched again is not lost.
        _cacheStale = false;
        _outputVolume = null;
        _micVolumes = null;
        _activeOutputs = null;
        _defaultOutput = null;
        _activeInputs = null;
        _defaultInput = null;
    }

    // A kept endpoint that stops answering has gone away, so fetch it again next time.
    private bool Succeeded(int hresult)
    {
        if (hresult == 0)
            return true;

        _cacheStale = true;
        return false;
    }

    public List<AudioDevice> GetActiveOutputs()
    {
        lock (_cacheGate)
        {
            DropCacheIfStale();
            if (_activeOutputs == null)
            {
                var read = ReadActive(EDataFlow.eRender);
                if (read.Count == 0)
                    return read;
                _activeOutputs = read;
            }

            // A copy, so callers are free to change theirs.
            return new List<AudioDevice>(_activeOutputs);
        }
    }

    /// <summary>The microphones that are connected and switched on, by name.</summary>
    public List<AudioDevice> GetActiveInputs()
    {
        lock (_cacheGate)
        {
            DropCacheIfStale();
            if (_activeInputs == null)
            {
                var read = ReadActive(EDataFlow.eCapture);
                if (read.Count == 0)
                    return read;
                _activeInputs = read;
            }

            return new List<AudioDevice>(_activeInputs);
        }
    }

    // What is made on the way to the names is let go of here, rather than left
    // for the garbage collector: each is a handle that stays open until then.
    private List<AudioDevice> ReadActive(EDataFlow flow)
    {
        var list = new List<AudioDevice>();
        if (_enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out var collection) != 0)
            return list;

        try
        {
            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) == 0 && DescribeAndRelease(device) is { } info)
                    list.Add(info);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(collection);
        }

        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    public AudioDevice? GetDefaultOutput(ERole role = ERole.eMultimedia)
    {
        if (role != ERole.eMultimedia)
            return ReadDefaultOutput(role);

        lock (_cacheGate)
        {
            DropCacheIfStale();
            return _defaultOutput ??= ReadDefaultOutput(role);
        }
    }

    private AudioDevice? ReadDefaultOutput(ERole role)
    {
        return _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, role, out var device) == 0
            ? DescribeAndRelease(device)
            : null;
    }

    /// <summary>
    /// The default microphone: the one <see cref="GetMicMute"/> answers for,
    /// which is the ordinary default, or the one for calls when there is no other.
    /// </summary>
    public AudioDevice? GetDefaultInput()
    {
        lock (_cacheGate)
        {
            DropCacheIfStale();
            return _defaultInput ??= ReadDefaultInput(ERole.eConsole) ?? ReadDefaultInput(ERole.eCommunications);
        }
    }

    private AudioDevice? ReadDefaultInput(ERole role)
    {
        return _enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, role, out var device) == 0
            ? DescribeAndRelease(device)
            : null;
    }

    /// <summary>
    /// Makes a microphone the default for everything, calls included. One that
    /// already is gets left alone, so nothing using it is told of a change.
    /// </summary>
    public bool SetDefaultInput(string deviceId)
    {
        if (ReadDefaultInput(ERole.eConsole)?.Id == deviceId
            && ReadDefaultInput(ERole.eMultimedia)?.Id == deviceId
            && ReadDefaultInput(ERole.eCommunications)?.Id == deviceId)
        {
            return true;
        }

        return SetDefault(deviceId, includeCommunications: true);
    }

    public bool SetDefaultOutput(string deviceId, bool includeCommunications) => SetDefault(deviceId, includeCommunications);

    // Windows tells a microphone from an output by its id, so one call does for both.
    private bool SetDefault(string deviceId, bool includeCommunications)
    {
        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigClientCom();
            int hr = policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
            hr |= policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            if (includeCommunications)
                hr |= policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            if (hr != 0)
                Log.Write($"SetDefaultEndpoint failed: 0x{hr:X8}");
            return hr == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Setting a default device", ex);
            return false;
        }
        finally
        {
            // Windows reports the change a moment later; a caller that reads
            // the default back straight away must not get the old one.
            _cacheStale = true;
            if (policy != null)
                Marshal.ReleaseComObject(policy);
        }
    }

    /// <summary>Master volume of the default playback device, 0..1, or null if there is none.</summary>
    public float? GetVolume()
    {
        var volume = DefaultEndpointVolume();
        return volume != null && Succeeded(volume.GetMasterVolumeLevelScalar(out float level)) ? level : null;
    }

    public bool SetVolume(float level)
    {
        var volume = DefaultEndpointVolume();
        return volume != null && Succeeded(volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), 0));
    }

    public bool? GetMute()
    {
        var volume = DefaultEndpointVolume();
        return volume != null && Succeeded(volume.GetMute(out bool mute)) ? mute : null;
    }

    public bool SetMute(bool mute)
    {
        var volume = DefaultEndpointVolume();
        return volume != null && Succeeded(volume.SetMute(mute, 0));
    }

    /// <summary>Whether the default microphone is muted, or null if there is no microphone.</summary>
    public bool? GetMicMute()
    {
        var volumes = DefaultMicVolumes();
        return volumes.Count > 0 && Succeeded(volumes[0].GetMute(out bool mute)) ? mute : null;
    }

    /// <summary>
    /// Mutes or unmutes the default microphone, and the default one for calls
    /// when that is a different device, so apps following either default go quiet.
    /// </summary>
    public bool SetMicMute(bool mute)
    {
        bool any = false;
        foreach (var volume in DefaultMicVolumes())
            any |= Succeeded(volume.SetMute(mute, 0));
        return any;
    }

    private List<IAudioEndpointVolume> DefaultMicVolumes()
    {
        lock (_cacheGate)
        {
            DropCacheIfStale();
            if (_micVolumes != null)
                return _micVolumes;

            var read = ReadDefaultMicVolumes();
            if (read.Count > 0)
                _micVolumes = read;
            return read;
        }
    }

    private List<IAudioEndpointVolume> ReadDefaultMicVolumes()
    {
        var volumes = new List<IAudioEndpointVolume>();
        var seen = new HashSet<string>();
        foreach (var role in (ERole[])[ERole.eConsole, ERole.eCommunications])
        {
            if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, role, out var device) == 0
                && device.GetId(out string id) == 0
                && seen.Add(id)
                && Activate(device) is { } volume)
            {
                volumes.Add(volume);
            }
        }

        return volumes;
    }

    private IAudioEndpointVolume? DefaultEndpointVolume()
    {
        lock (_cacheGate)
        {
            DropCacheIfStale();
            return _outputVolume ??= ReadDefaultEndpointVolume();
        }
    }

    private IAudioEndpointVolume? ReadDefaultEndpointVolume()
    {
        return _enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device) == 0
            ? Activate(device)
            : null;
    }

    private static IAudioEndpointVolume? Activate(IMMDevice device)
    {
        Guid iid = IID_IAudioEndpointVolume;
        return device.Activate(ref iid, ClsCtxAll, 0, out object instance) == 0
            ? (IAudioEndpointVolume)instance
            : null;
    }

    private static AudioDevice? DescribeAndRelease(IMMDevice device)
    {
        try
        {
            return Describe(device);
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    private static AudioDevice? Describe(IMMDevice device)
    {
        if (device.GetId(out string id) != 0)
            return null;

        string name = id;
        if (device.OpenPropertyStore(0, out var store) == 0)
        {
            try
            {
                var key = new PROPERTYKEY { fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), pid = 14 };
                if (store.GetValue(ref key, out var value) == 0)
                {
                    if (value.vt == VtLpwstr && value.pointerValue != 0)
                        name = Marshal.PtrToStringUni(value.pointerValue) ?? id;
                    Native.PropVariantClear(ref value);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }

        return new AudioDevice(id, name);
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Audio change handler", ex);
        }
    }

    // Every report from Windows drops what is kept, before anyone is told.
    int IMMNotificationClient.OnDeviceStateChanged(string deviceId, uint newState)
    {
        _cacheStale = true;
        RaiseChanged();
        return 0;
    }

    int IMMNotificationClient.OnDeviceAdded(string deviceId)
    {
        _cacheStale = true;
        RaiseChanged();
        return 0;
    }

    int IMMNotificationClient.OnDeviceRemoved(string deviceId)
    {
        _cacheStale = true;
        RaiseChanged();
        return 0;
    }

    int IMMNotificationClient.OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
    {
        // A new default microphone matters too, for the mute state.
        _cacheStale = true;
        if (flow == EDataFlow.eRender)
            RaiseChanged();
        return 0;
    }

    // A property change can be a device being renamed.
    int IMMNotificationClient.OnPropertyValueChanged(string deviceId, PROPERTYKEY key)
    {
        _cacheStale = true;
        return 0;
    }

    public void Dispose()
    {
        if (_listening)
        {
            _enumerator.UnregisterEndpointNotificationCallback(this);
            _listening = false;
        }
    }
}
