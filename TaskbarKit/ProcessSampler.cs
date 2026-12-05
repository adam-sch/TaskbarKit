using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarKit;

/// <summary>
/// One app in a snapshot: every process with the same image name, added up.
/// <see cref="CpuPercent"/> is a share of the whole machine, 0 to 100, and
/// <see cref="Count"/> is how many processes went into it.
/// </summary>
internal sealed record ProcessLoad(string Name, double CpuPercent, long MemoryBytes, int Count);

/// <summary>What the PC was busy with between two samples.</summary>
/// <param name="CpuPercent">The whole machine, 0 to 100.</param>
/// <param name="CoreLoads">One per logical processor, 0 to 1.</param>
/// <param name="TopCpu">
/// Highest CPU first. Apps that used none still fill the list, biggest in
/// memory first, so it always has as many rows as were asked for.
/// </param>
/// <param name="TopMemory">Highest memory first.</param>
/// <param name="MemoryUsedBytes">Physical memory in use: the total less what Windows calls available.</param>
/// <param name="MemoryTotalBytes">Physical memory installed and usable.</param>
/// <param name="ProcessCount">Every process on the PC, with the Idle process, as Windows' own count has it.</param>
/// <param name="ThreadCount">Every thread on the PC.</param>
/// <param name="HandleCount">Every open handle on the PC.</param>
internal sealed record SystemSnapshot(
    double CpuPercent,
    double[] CoreLoads,
    ProcessLoad[] TopCpu,
    ProcessLoad[] TopMemory,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    int ProcessCount,
    int ThreadCount,
    int HandleCount);

/// <summary>
/// The load on each core and the heaviest apps by CPU and by memory, read the
/// cheapest way Windows has: one call that hands back every process at once,
/// into a buffer that is kept between samples. No process is opened, so
/// system processes and other accounts' processes are counted like any other.
///
/// CPU figures are the change since the previous sample, so the first sample
/// only sets the starting point. An app's CPU is its share of the whole
/// machine's time, as in Task Manager, and its memory is the private working
/// set, which is Task Manager's "Memory" column.
///
/// Nearly all of a sample's cost is that one call, and it grows with the
/// number of threads on the PC: one to three milliseconds with 6,000 of them.
/// So sample only while the figures are on screen, and <see cref="Reset"/>
/// afterwards.
///
/// Not thread-safe: use it from one thread, or at least never from two at once.
/// </summary>
internal sealed unsafe class ProcessSampler
{
    private const int SystemProcessInformation = 5;
    private const int SystemProcessorPerformanceInformation = 8;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    // Where the fields of one process sit in the list, on 64-bit Windows. The
    // layout (SYSTEM_PROCESS_INFORMATION) is not in the Windows SDK; these
    // offsets come from the phnt headers and have not moved since Vista.
    // Because nothing promises that, every read is checked against the buffer,
    // and anything that doesn't add up ends the sample with no data rather
    // than a guess.
    private const int EntrySize = 0x100;            // the part before the thread list, which is skipped
    private const int NextEntryAt = 0x00;           // bytes from this entry to the next; 0 on the last
    private const int ThreadCountAt = 0x04;
    private const int PrivateWorkingSetAt = 0x08;
    private const int CreateTimeAt = 0x20;
    private const int UserTimeAt = 0x28;
    private const int KernelTimeAt = 0x30;
    private const int NameBytesAt = 0x38;           // the image name's length in bytes
    private const int NamePointerAt = 0x40;         // and its address, which is inside the same buffer
    private const int ProcessIdAt = 0x50;
    private const int HandleCountAt = 0x60;

    // One core's times (SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION): idle,
    // kernel and user time in units of 100 ns, then three fields not used here.
    private const int CoreSize = 48;
    private const int CoreKernelAt = 8;
    private const int CoreUserAt = 16;

    // Windows answers for the processor group this thread runs in, which holds
    // at most 64 logical processors. A PC with more gets one group's cores
    // here, and the machine's figure is that group's. Each app's share is
    // still worked out against every processor.
    private const int MaxCores = 64;
    private const ushort AllProcessorGroups = 0xFFFF;

    private const int IdleProcessId = 0;
    private const int SystemProcessId = 4;
    private const int MaxBufferBytes = 64 << 20;
    private const double TicksPerSecond = 10_000_000;

    // The layout above is the 64-bit one, and x64 is all the app ships as.
    private static readonly bool Supported = RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>What is remembered about a process from one sample to the next.</summary>
    private struct Tracked
    {
        public long CreateTime;     // with the ID, tells a process from a later one that got the same ID
        public long CpuTime;
        public int Group;           // index into _groups, so the name is only read once
        public int GroupsVersion;   // the _groupsVersion that Group belongs to
        public int SeenIn;          // the last sample it was in, to find the ones that have exited
    }

    /// <summary>The running totals of the processes that share an image name, for the sample in hand.</summary>
    private struct Group
    {
        public string Name;
        public long CpuTime;
        public long Memory;
        public int Count;
    }

    private readonly Dictionary<int, Tracked> _processes = new();
    private readonly Dictionary<string, int> _groupIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Group> _groups = new();
    private int[] _picked = [];
    private long[] _coreIdle = [];
    private long[] _coreTotal = [];

    // Outside the managed heap, so closing the card gives the memory straight
    // back instead of leaving it for a garbage collection that may be far off.
    private byte* _buffer;
    private int _capacity;
    private int _lastCapacity;

    private bool _hasStart;
    private long _sampledAt;
    private int _sample;
    private int _groupsVersion;

    ~ProcessSampler() => NativeMemory.Free(_buffer);

    /// <summary>
    /// Returns null on the first call, which only sets the starting point, and
    /// whenever Windows refuses the data or it doesn't look as expected. After
    /// a failure the next call is a first call again. Never throws.
    /// </summary>
    /// <param name="top">How many apps to return in each list.</param>
    public SystemSnapshot? Sample(int top)
    {
        try
        {
            if (TrySample(top, out var snapshot))
                return snapshot;
        }
        catch
        {
            // Out of memory for the buffer, most likely. Handled like any other failure.
        }

        Forget();
        return null;
    }

    /// <summary>Forgets the starting point and frees the buffer, for when nothing will be shown for a while.</summary>
    public void Reset()
    {
        Forget();
        NativeMemory.Free(_buffer);
        _buffer = null;
        _capacity = 0;
    }

    private void Forget()
    {
        _hasStart = false;
        _processes.Clear();
        _groups.Clear();
        _groupIndex.Clear();
    }

    // False means the data could not be had or trusted. True with no snapshot
    // is the first sample.
    private bool TrySample(int top, out SystemSnapshot? snapshot)
    {
        snapshot = null;
        if (!Supported)
            return false;

        long now = Stopwatch.GetTimestamp();
        bool first = !_hasStart;

        // ---- Cores ----
        byte* coreBuffer = stackalloc byte[MaxCores * CoreSize];
        if (NtQuerySystemInformation(SystemProcessorPerformanceInformation, coreBuffer, MaxCores * CoreSize, out uint coreBytes) != 0
            || coreBytes == 0 || coreBytes > MaxCores * CoreSize || coreBytes % CoreSize != 0)
        {
            return false;
        }

        var coreData = new ReadOnlySpan<byte>(coreBuffer, (int)coreBytes);
        int cores = coreData.Length / CoreSize;
        if (_coreIdle.Length != cores)
        {
            _coreIdle = new long[cores];
            _coreTotal = new long[cores];
            first = true;
        }

        double[] coreLoads = first ? [] : new double[cores];
        long busyTime = 0;
        long totalTime = 0;
        for (int i = 0; i < cores; i++)
        {
            var core = coreData.Slice(i * CoreSize, CoreSize);
            long idle = BinaryPrimitives.ReadInt64LittleEndian(core);

            // Kernel time includes the idle time, so kernel + user is all the time there was.
            long total = BinaryPrimitives.ReadInt64LittleEndian(core[CoreKernelAt..]) + BinaryPrimitives.ReadInt64LittleEndian(core[CoreUserAt..]);
            long totalDelta = total - _coreTotal[i];
            long busyDelta = Math.Clamp(totalDelta - (idle - _coreIdle[i]), 0, Math.Max(0, totalDelta));
            _coreIdle[i] = idle;
            _coreTotal[i] = total;

            if (first || totalDelta <= 0)
                continue;

            coreLoads[i] = (double)busyDelta / totalDelta;
            busyTime += busyDelta;
            totalTime += totalDelta;
        }

        // ---- Processes ----
        var memoryStatus = new MEMORYSTATUSEX { dwLength = (uint)sizeof(MEMORYSTATUSEX) };
        if (!GlobalMemoryStatusEx(ref memoryStatus) || memoryStatus.ullTotalPhys > long.MaxValue)
            return false;

        long memoryTotal = (long)memoryStatus.ullTotalPhys;
        int length = ReadProcessList();
        if (length < EntrySize)
            return false;

        // The CPU time there was to share out since the last sample, over every
        // processor, in the same 100 ns units as the process times.
        uint processors = GetActiveProcessorCount(AllProcessorGroups);
        double seconds = Math.Max(0.001, Stopwatch.GetElapsedTime(_sampledAt, now).TotalSeconds);
        double available = seconds * TicksPerSecond * (processors > 0 ? processors : (uint)cores);

        var data = new ReadOnlySpan<byte>(_buffer, length);
        var groups = CollectionsMarshal.AsSpan(_groups);
        foreach (ref var group in groups)
        {
            group.CpuTime = 0;
            group.Memory = 0;
            group.Count = 0;
        }

        _sample++;
        int processCount = 0;
        long threadCount = 0;
        long handleCount = 0;
        int tracked = 0;
        int offset = 0;
        while (true)
        {
            // Every entry is at least EntrySize long and the next one must lie
            // further on and inside the buffer, so this walk can neither run
            // off the end nor go round in circles.
            if (offset > length - EntrySize)
                return false;

            var entry = data.Slice(offset, EntrySize);
            uint next = BinaryPrimitives.ReadUInt32LittleEndian(entry[NextEntryAt..]);
            long id = BinaryPrimitives.ReadInt64LittleEndian(entry[ProcessIdAt..]);
            long createTime = BinaryPrimitives.ReadInt64LittleEndian(entry[CreateTimeAt..]);
            long userTime = BinaryPrimitives.ReadInt64LittleEndian(entry[UserTimeAt..]);
            long kernelTime = BinaryPrimitives.ReadInt64LittleEndian(entry[KernelTimeAt..]);
            long memory = BinaryPrimitives.ReadInt64LittleEndian(entry[PrivateWorkingSetAt..]);

            // Figures no process can have mean the layout is not the one
            // expected. A working set is memory that is in the PC, so it can't
            // be more than the PC has.
            if (id is < 0 or > int.MaxValue || createTime < 0 || userTime < 0 || kernelTime < 0 || memory < 0 || memory > memoryTotal)
                return false;

            processCount++;
            threadCount += BinaryPrimitives.ReadUInt32LittleEndian(entry[ThreadCountAt..]);
            handleCount += BinaryPrimitives.ReadUInt32LittleEndian(entry[HandleCountAt..]);

            // The Idle process is counted, as Windows' own process count has
            // it, but it is not an app: its "CPU time" is the time nothing ran.
            if (id != IdleProcessId)
            {
                long cpuTime = userTime + kernelTime;
                ref Tracked process = ref CollectionsMarshal.GetValueRefOrAddDefault(_processes, (int)id, out bool known);
                long used;
                if (known && process.CreateTime == createTime)
                {
                    used = Math.Max(0, cpuTime - process.CpuTime);
                }
                else
                {
                    // Not in the last sample, so it started since then and all
                    // its CPU time belongs to this interval. That can't be more
                    // than there was; if it is, this is not a new process after
                    // all and it starts from here.
                    used = !first && cpuTime <= available ? cpuTime : 0;
                    process.CreateTime = createTime;
                    process.GroupsVersion = _groupsVersion - 1;
                }

                if (process.GroupsVersion != _groupsVersion)
                {
                    int index = GroupFor(data, entry, (int)id);
                    if (index < 0)
                        return false;

                    process.Group = index;
                    process.GroupsVersion = _groupsVersion;
                    groups = CollectionsMarshal.AsSpan(_groups);
                }

                process.CpuTime = cpuTime;
                process.SeenIn = _sample;
                tracked++;

                ref Group group = ref groups[process.Group];
                group.CpuTime += used;
                group.Memory += memory;
                group.Count++;
            }

            if (next == 0)
                break;
            if (next < EntrySize || next > length - offset)
                return false;

            offset += (int)next;
        }

        // Drop the processes that have exited, so a new one with an old ID starts clean.
        if (_processes.Count > tracked)
        {
            foreach (var pair in _processes)
            {
                if (pair.Value.SeenIn != _sample)
                    _processes.Remove(pair.Key);
            }
        }

        _sampledAt = now;
        _hasStart = true;
        if (first)
            return true;

        double percentPerTick = 100.0 / available;
        snapshot = new SystemSnapshot(
            totalTime > 0 ? 100.0 * busyTime / totalTime : 0,
            coreLoads,
            Top(top, byCpu: true, percentPerTick),
            Top(top, byCpu: false, percentPerTick),
            memoryTotal - (long)Math.Min(memoryStatus.ullAvailPhys, memoryStatus.ullTotalPhys),
            memoryTotal,
            processCount,
            (int)Math.Min(int.MaxValue, threadCount),
            (int)Math.Min(int.MaxValue, handleCount));

        // Names of apps that have closed stay in the list. Once they are most
        // of it, start the list again; each process finds its place in the new
        // one on the next sample.
        int running = 0;
        foreach (ref var group in groups)
        {
            if (group.Count > 0)
                running++;
        }

        if (groups.Length > running * 2 + 64)
        {
            _groups.Clear();
            _groupIndex.Clear();
            _groupsVersion++;
        }

        return true;
    }

    /// <summary>
    /// Fills the buffer with the process list and returns how many bytes of it
    /// are filled, or 0 when Windows won't give it. One call, unless the list
    /// has outgrown the buffer.
    /// </summary>
    private int ReadProcessList()
    {
        // After a Reset, start from the size that was enough last time.
        if (_capacity == 0 && _lastCapacity > 0)
            Allocate(_lastCapacity);

        for (int attempt = 0; attempt < 4; attempt++)
        {
            int status = NtQuerySystemInformation(SystemProcessInformation, _buffer, (uint)_capacity, out uint needed);
            if (status == 0)
                return needed <= (uint)_capacity ? (int)needed : 0;

            if (status != StatusInfoLengthMismatch || needed == 0 || needed > MaxBufferBytes)
                return 0;

            // Room to spare, so a few more processes or threads next second
            // don't mean asking twice again.
            Allocate((int)needed + (int)needed / 8 + 0x10000);
        }

        return 0;
    }

    private void Allocate(int size)
    {
        // Emptied first, so running out of memory can't leave a freed buffer in use.
        NativeMemory.Free(_buffer);
        _buffer = null;
        _capacity = 0;
        _buffer = (byte*)NativeMemory.Alloc((nuint)size);
        _capacity = size;
        _lastCapacity = size;
    }

    /// <summary>
    /// The index of the app a process belongs to, by its image name without
    /// ".exe", adding the app if it is new. -1 when the name can't be trusted.
    /// Only called the first time a process is seen, so the per-second work
    /// builds no strings.
    /// </summary>
    private int GroupFor(ReadOnlySpan<byte> data, ReadOnlySpan<byte> entry, int id)
    {
        ReadOnlySpan<char> name = default;
        int bytes = BinaryPrimitives.ReadUInt16LittleEndian(entry[NameBytesAt..]);
        if (bytes > 0)
        {
            ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(entry[NamePointerAt..]);
            ulong start = (ulong)_buffer;
            if (bytes % 2 != 0 || bytes > data.Length || pointer < start || pointer - start > (ulong)(data.Length - bytes))
                return -1;

            name = MemoryMarshal.Cast<byte, char>(data.Slice((int)(pointer - start), bytes));
            if (name.Length > 4 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name[..^4];
        }

        // Windows names its own process-like things ("System", "Registry",
        // "Memory Compression"). Should one come without a name, the ID is the
        // only thing left to call it by.
        if (name.IsEmpty)
            name = id == SystemProcessId ? "System" : $"Process {id}";

        var byName = _groupIndex.GetAlternateLookup<ReadOnlySpan<char>>();
        if (byName.TryGetValue(name, out int index))
            return index;

        string text = name.ToString();
        index = _groups.Count;
        _groups.Add(new Group { Name = text });
        _groupIndex.Add(text, index);
        return index;
    }

    /// <summary>
    /// The heaviest apps by CPU or by memory, heaviest first. Only a handful
    /// are wanted, so each app is slotted into a short sorted list rather than
    /// sorting them all.
    /// </summary>
    private ProcessLoad[] Top(int top, bool byCpu, double percentPerTick)
    {
        if (top <= 0)
            return [];

        var groups = CollectionsMarshal.AsSpan(_groups);
        top = Math.Min(top, groups.Length);
        if (_picked.Length < top)
            _picked = new int[top];

        int count = 0;
        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i].Count == 0)
                continue;

            int at = count;
            while (at > 0 && Heavier(groups[i], groups[_picked[at - 1]], byCpu))
                at--;

            if (at >= top)
                continue;

            if (count < top)
                count++;

            for (int j = count - 1; j > at; j--)
                _picked[j] = _picked[j - 1];

            _picked[at] = i;
        }

        var result = new ProcessLoad[count];
        for (int i = 0; i < count; i++)
        {
            ref Group group = ref groups[_picked[i]];
            result[i] = new ProcessLoad(group.Name, Math.Clamp(group.CpuTime * percentPerTick, 0, 100), group.Memory, group.Count);
        }

        return result;
    }

    // Equal on the one measure is settled by the other, so the order holds still from second to second.
    private static bool Heavier(in Group a, in Group b, bool byCpu)
    {
        var (first, firstOther, second, secondOther) = byCpu
            ? (a.CpuTime, a.Memory, b.CpuTime, b.Memory)
            : (a.Memory, a.CpuTime, b.Memory, b.CpuTime);
        return first > second || (first == second && firstOther > secondOther);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int informationClass, byte* information, uint length, out uint returnLength);

    [DllImport("kernel32.dll")]
    private static extern uint GetActiveProcessorCount(ushort groupNumber);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
