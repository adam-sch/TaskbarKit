using System.Globalization;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace TaskbarKit;

/// <summary>
/// What the panel's meter shows: processor and memory use in percent, and the
/// network speed each way as short text ("1.2M"). <paramref name="ShowNetwork"/>
/// says whether the panel shows the speeds; the System card always does.
/// </summary>
internal sealed record MeterView(int Cpu, int Memory, string Down, string Up, bool ShowNetwork = true)
{
    /// <summary>Both speeds on one line.</summary>
    public string Network => $"↓ {Down}  ↑ {Up}";

    /// <summary>
    /// The reading as a panel shows it. Speeds a panel leaves out are blank,
    /// so that a change in them doesn't make two readings that look the same
    /// compare as different, and the panel be drawn again for nothing.
    /// </summary>
    public MeterView AsShown => ShowNetwork || (Down.Length == 0 && Up.Length == 0) ? this : this with { Down = "", Up = "" };
}

/// <summary>
/// CPU use, memory use and network speed, sampled about once a second. Each
/// figure is the change since the previous sample, so the first sample only
/// sets the starting point.
/// </summary>
internal sealed class SystemMeters : IDisposable
{
    // Listing the adapters is the expensive part of a sample, a few
    // milliseconds, while reading the byte counts of adapters already listed
    // takes a few hundredths of one. So the list is kept and only made again
    // when Windows reports a network change, or after this long in case a
    // change was missed.
    private const long AdapterListMaxAgeMs = 5 * 60 * 1000;

    private long _idle;
    private long _busy;
    private long _received;
    private long _sent;
    private long _sampledAt;
    private NetworkInterface[] _adapters = [];
    private string _adapterIds = "";
    private long _adaptersListedAt;
    private volatile bool _adaptersStale = true;

    public SystemMeters()
    {
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => _adaptersStale = true;

    public MeterView? Sample()
    {
        long now = Environment.TickCount64;
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
            return null;

        // Kernel time includes the idle time.
        long busy = kernel + user - idle;
        var (received, sent) = NetworkTotals(now, out bool adaptersChanged);

        // Totals from a different set of adapters can't be compared with the
        // last ones, so this sample shows no traffic rather than a false burst.
        if (adaptersChanged)
        {
            _received = received;
            _sent = sent;
        }

        bool first = _sampledAt == 0;
        long idleDelta = idle - _idle;
        long busyDelta = busy - _busy;
        double seconds = Math.Max(0.001, (now - _sampledAt) / 1000.0);
        long receivedDelta = Math.Max(0, received - _received);
        long sentDelta = Math.Max(0, sent - _sent);

        _idle = idle;
        _busy = busy;
        _received = received;
        _sent = sent;
        _sampledAt = now;

        if (first)
            return null;

        int cpu = idleDelta + busyDelta > 0 ? (int)Math.Round(100.0 * busyDelta / (idleDelta + busyDelta)) : 0;
        var memory = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        int ram = GlobalMemoryStatusEx(ref memory) ? (int)memory.dwMemoryLoad : 0;

        return new MeterView(Math.Clamp(cpu, 0, 100), Math.Clamp(ram, 0, 100), Rate(receivedDelta / seconds), Rate(sentDelta / seconds));
    }

    // Bytes per second as a short figure: "0K", "640K", "1.2M", "48M".
    private static string Rate(double bytesPerSecond)
    {
        double kilo = bytesPerSecond / 1024.0;
        if (kilo < 1000)
            return $"{Math.Round(kilo):0}K";

        double mega = kilo / 1024.0;
        return mega < 10
            ? mega.ToString("0.0", CultureInfo.InvariantCulture) + "M"
            : $"{Math.Min(999, Math.Round(mega)):0}M";
    }

    // Only adapters with a default gateway count, so traffic through a virtual
    // switch or VPN adapter isn't counted twice.
    private (long Received, long Sent) NetworkTotals(long now, out bool adaptersChanged)
    {
        adaptersChanged = false;
        long received = 0;
        long sent = 0;
        try
        {
            if (_adaptersStale || now - _adaptersListedAt > AdapterListMaxAgeMs)
            {
                _adaptersStale = false;
                _adaptersListedAt = now;

                var adapters = new List<NetworkInterface>();
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus == OperationalStatus.Up
                        && adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                        && adapter.GetIPProperties().GatewayAddresses.Count > 0)
                    {
                        adapters.Add(adapter);
                    }
                }

                string ids = string.Join('|', adapters.Select(adapter => adapter.Id));
                adaptersChanged = ids != _adapterIds;
                _adapterIds = ids;
                _adapters = adapters.ToArray();
            }

            // A listed adapter still reports its counts as they are now.
            foreach (var adapter in _adapters)
            {
                var stats = adapter.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
        }
        catch
        {
            // A network change mid-count. List the adapters again next time.
            _adaptersStale = true;
        }

        return (received, sent);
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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
