using System.Globalization;
using System.Runtime.InteropServices;

namespace TaskbarKit;

/// <summary>
/// How busy the graphics card is. A figure that is null could not be read,
/// and is left out of the card.
/// </summary>
/// <param name="LoadPercent">Its 3D engine, 0 to 100, over the time since the last sample.</param>
/// <param name="MemoryUsedBytes">Its own memory in use, by every app together.</param>
/// <param name="MemoryTotalBytes">Its own memory in all. 0 where it has none to speak of and works in the PC's.</param>
/// <param name="Temperature">In degrees Celsius.</param>
internal sealed record GraphicsSnapshot(double? LoadPercent, long? MemoryUsedBytes, long MemoryTotalBytes, double? Temperature)
{
    public bool HasMemory => MemoryUsedBytes != null && MemoryTotalBytes > 0;
}

/// <summary>
/// The graphics card's load, memory and temperature, from Windows and not
/// from the maker's own library, so any make will do. Load and memory are the
/// performance counters Task Manager shows. The size of the memory and the
/// temperature come from the graphics kernel, which answers any program
/// without administrator rights.
///
/// Opening the counters takes Windows a tenth or two of a second, and a
/// reading about a millisecond. So open them on a worker thread, sample only
/// while the figures are on screen, and <see cref="Reset"/> afterwards.
///
/// Load is worked out between two samples, so the first one only sets the
/// starting point, as in <see cref="ProcessSampler"/>.
///
/// Not thread-safe: use it from one thread, or at least never from two at once.
/// </summary>
internal sealed unsafe class GraphicsSampler
{
    // Counter names are translated along with Windows, so these are added by
    // the call that takes the English ones on any PC. The star stands for each
    // part of the card each program is using, hundreds of them.
    private const string LoadPath = @"\GPU Engine(*engtype_3D)\Utilization Percentage";
    private const string MemoryPath = @"\GPU Adapter Memory(*)\Dedicated Usage";

    private const uint FormatDouble = 0x00000200;
    private const uint FormatLarge = 0x00000400;
    private const uint FormatNoCap = 0x00008000;    // the sum is capped, not each program's part of it
    private const uint MoreData = 0x800007D2;
    private const uint MaxBufferBytes = 16 << 20;

    // What the graphics kernel is asked, from d3dkmthk.h.
    private const int SegmentSizes = 3;
    private const int AdapterType = 15;
    private const int PerformanceData = 62;
    private const uint CanRender = 1 << 0;
    private const uint IsSoftware = 1 << 2;
    private const uint IsIndirectDisplay = 1 << 6;
    private const uint MaxAdapters = 64;

    // Graphics built into the processor set aside 128 to 512 MB and do most of
    // their work in the PC's own memory. How full that corner is says nothing.
    private const long LeastMemory = 1L << 30;

    /// <summary>A graphics adapter as Windows lists it. The LUID is what its counters are named by.</summary>
    internal readonly record struct Adapter(uint Handle, long Luid, long Memory, uint Type);

    private bool _opened;
    private Adapter? _adapter;
    private nint _query;
    private nint _load;
    private nint _memory;

    // Outside the managed heap, so closing the card gives it straight back.
    private byte* _buffer;
    private uint _capacity;

    /// <summary>
    /// Returns null on the first call, which opens what is needed and sets the
    /// starting point, and whenever there is no graphics card or nothing can
    /// be read of it. What can't be opened is not tried again until after a
    /// <see cref="Reset"/>. Never throws.
    /// </summary>
    public GraphicsSnapshot? Sample()
    {
        try
        {
            if (!_opened)
            {
                _opened = true;
                Open();
                return null;
            }

            return _adapter is { } adapter ? Read(adapter) : null;
        }
        catch
        {
            // A Windows without one of these calls, or no memory for the
            // buffer. The card does without the figures until it is next opened.
            Close();
            return null;
        }
    }

    /// <summary>Closes everything, for when nothing will be shown for a while. The next sample is a first one again.</summary>
    public void Reset()
    {
        Close();
        _opened = false;
    }

    private void Open()
    {
        _adapter = FindAdapter();
        if (_adapter == null || PdhOpenQueryW(0, 0, out _query) != 0)
            return;

        if (PdhAddEnglishCounterW(_query, LoadPath, 0, out _load) != 0)
            _load = 0;
        if (_adapter.Value.Memory < LeastMemory || PdhAddEnglishCounterW(_query, MemoryPath, 0, out _memory) != 0)
            _memory = 0;
        PdhCollectQueryData(_query);
    }

    private void Close()
    {
        if (_query != 0)
            PdhCloseQuery(_query);      // and its counters with it
        _query = 0;
        _load = 0;
        _memory = 0;

        if (_adapter is { } adapter)
            CloseAdapter(adapter.Handle);
        _adapter = null;

        NativeMemory.Free(_buffer);
        _buffer = null;
        _capacity = 0;
    }

    private GraphicsSnapshot? Read(Adapter adapter)
    {
        double? load = null;
        long? used = null;
        if (_query != 0 && PdhCollectQueryData(_query) == 0)
        {
            // An adapter that no program is using has no part in the list, and is idle.
            if (_load != 0 && Values(_load, FormatDouble | FormatNoCap, out var parts))
                load = Math.Clamp(SumLoad(parts, adapter.Luid), 0, 100);
            if (_memory != 0 && Values(_memory, FormatLarge, out parts))
                used = SumMemory(parts, adapter.Luid);
        }

        double? temperature = Temperature(adapter.Handle);
        return load == null && used == null && temperature == null
            ? null
            : new GraphicsSnapshot(load, used, adapter.Memory >= LeastMemory ? adapter.Memory : 0, temperature);
    }

    // ---- The counters -----------------------------------------------------

    /// <summary>One value of a counter that has many: PDH_FMT_COUNTERVALUE_ITEM_W on 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct Part
    {
        [FieldOffset(0)] public char* Name;
        [FieldOffset(8)] public uint Status;        // 0 and 1 are good values
        [FieldOffset(16)] public double Double;
        [FieldOffset(16)] public long Large;
    }

    private bool Values(nint counter, uint format, out ReadOnlySpan<Part> parts)
    {
        parts = default;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint size = _capacity;
            uint status = PdhGetFormattedCounterArrayW(counter, format, ref size, out uint count, _buffer);
            if (status == 0)
            {
                if (count > _capacity / (uint)sizeof(Part))
                    return false;
                parts = new ReadOnlySpan<Part>(_buffer, (int)count);
                return true;
            }

            if (status != MoreData || size == 0 || size > MaxBufferBytes)
                return false;

            // Room to spare, so another program or two doesn't mean asking
            // twice again. Emptied first, so running out of memory can't leave
            // a freed buffer in use.
            NativeMemory.Free(_buffer);
            _buffer = null;
            _capacity = 0;
            size += size / 4;
            _buffer = (byte*)NativeMemory.Alloc(size);
            _capacity = size;
        }

        return false;
    }

    /// <summary>What every program together asks of an adapter.</summary>
    internal static double SumLoad(ReadOnlySpan<Part> parts, long luid)
    {
        double sum = 0;
        foreach (ref readonly var part in parts)
        {
            if (part.Status <= 1 && IsOf(part, luid) && double.IsFinite(part.Double))
                sum += part.Double;
        }

        return sum;
    }

    /// <summary>The memory in use on an adapter, or null when it isn't in the list.</summary>
    internal static long? SumMemory(ReadOnlySpan<Part> parts, long luid)
    {
        long? sum = null;
        foreach (ref readonly var part in parts)
        {
            if (part.Status <= 1 && part.Large >= 0 && IsOf(part, luid))
                sum = (sum ?? 0) + part.Large;
        }

        return sum;
    }

    private static bool IsOf(in Part part, long luid) =>
        part.Name != null && LuidIn(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(part.Name)) == luid;

    /// <summary>
    /// The adapter a counter's part belongs to, out of a name such as
    /// "pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D". Null
    /// when there is none in it.
    /// </summary>
    internal static long? LuidIn(ReadOnlySpan<char> name)
    {
        const string before = "luid_0x";
        const string between = "_0x";
        const int digits = 8;

        int at = name.IndexOf(before, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return null;

        var rest = name[(at + before.Length)..];
        if (rest.Length < 2 * digits + between.Length
            || !rest[digits..].StartsWith(between, StringComparison.OrdinalIgnoreCase)
            || !uint.TryParse(rest[..digits], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint high)
            || !uint.TryParse(rest.Slice(digits + between.Length, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint low))
        {
            return null;
        }

        return Luid(high, low);
    }

    private static long Luid(uint high, uint low) => (long)((ulong)high << 32 | low);

    // ---- The adapter ------------------------------------------------------

    /// <summary>
    /// The one to show: of those that draw, the one with the most memory of
    /// its own, which on a PC with two is the graphics card and not the
    /// processor's own graphics. Windows' software adapter and the pretend
    /// ones of USB and remote screens don't count.
    /// </summary>
    internal static Adapter? Choose(ReadOnlySpan<Adapter> adapters)
    {
        Adapter? best = null;
        foreach (var adapter in adapters)
        {
            if ((adapter.Type & CanRender) != 0 && (adapter.Type & (IsSoftware | IsIndirectDisplay)) == 0
                && (best == null || adapter.Memory > best.Value.Memory))
            {
                best = adapter;
            }
        }

        return best;
    }

    // Listing the adapters opens every one. All but the chosen one are closed again.
    private static Adapter? FindAdapter()
    {
        var list = new D3DKMT_ENUMADAPTERS2();
        if (D3DKMTEnumAdapters2(ref list) != 0 || list.NumAdapters is 0 or > MaxAdapters)
            return null;

        var infos = stackalloc D3DKMT_ADAPTERINFO[(int)list.NumAdapters];
        list.pAdapters = infos;
        if (D3DKMTEnumAdapters2(ref list) != 0)
            return null;

        var adapters = new Adapter[list.NumAdapters];
        for (int i = 0; i < adapters.Length; i++)
        {
            // One that won't say what it is counts as unable to draw.
            uint type = 0;
            var sizes = new D3DKMT_SEGMENTSIZEINFO();
            Ask(infos[i].hAdapter, AdapterType, &type, sizeof(uint));
            Ask(infos[i].hAdapter, SegmentSizes, &sizes, sizeof(D3DKMT_SEGMENTSIZEINFO));
            adapters[i] = new Adapter(infos[i].hAdapter, Luid(infos[i].LuidHigh, infos[i].LuidLow), (long)Math.Min(sizes.DedicatedVideoMemorySize, long.MaxValue), type);
        }

        var chosen = Choose(adapters);
        foreach (var adapter in adapters)
        {
            if (adapter.Handle != chosen?.Handle)
                CloseAdapter(adapter.Handle);
        }

        return chosen;
    }

    private static double? Temperature(uint adapter)
    {
        var data = new D3DKMT_ADAPTER_PERFDATA();
        return Ask(adapter, PerformanceData, &data, sizeof(D3DKMT_ADAPTER_PERFDATA)) ? Degrees(data.Temperature) : null;
    }

    /// <summary>From tenths of a degree. A driver that doesn't know says 0, and nothing that runs is at 150.</summary>
    internal static double? Degrees(uint tenths) => tenths is > 0 and < 1500 ? tenths / 10.0 : null;

    private static bool Ask(uint adapter, int what, void* answer, int size)
    {
        var query = new D3DKMT_QUERYADAPTERINFO { hAdapter = adapter, Type = what, pPrivateDriverData = answer, PrivateDriverDataSize = (uint)size };
        return D3DKMTQueryAdapterInfo(ref query) == 0;
    }

    private static void CloseAdapter(uint handle) => D3DKMTCloseAdapter(ref handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTERINFO
    {
        public uint hAdapter;
        public uint LuidLow;
        public uint LuidHigh;
        public uint NumOfSources;
        public int bPrecisePresentRegionsPreferred;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ENUMADAPTERS2
    {
        public uint NumAdapters;
        public D3DKMT_ADAPTERINFO* pAdapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_QUERYADAPTERINFO
    {
        public uint hAdapter;
        public int Type;
        public void* pPrivateDriverData;
        public uint PrivateDriverDataSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_SEGMENTSIZEINFO
    {
        public ulong DedicatedVideoMemorySize;
        public ulong DedicatedSystemMemorySize;
        public ulong SharedSystemMemorySize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTER_PERFDATA
    {
        public uint PhysicalAdapterIndex;
        public ulong MemoryFrequency;
        public ulong MaxMemoryFrequency;
        public ulong MaxMemoryFrequencyOC;
        public ulong MemoryBandwidth;
        public ulong PCIEBandwidth;
        public uint FanRPM;
        public uint Power;
        public uint Temperature;
        public byte PowerStateOverride;
    }

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 list);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO query);

    // Its argument is a structure that holds nothing but the handle.
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref uint handle);

    [DllImport("pdh.dll")]
    private static extern uint PdhOpenQueryW(nint dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, byte* items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
