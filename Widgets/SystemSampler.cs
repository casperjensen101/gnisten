using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Gnisten.Widgets;

/// <summary>CPU, memory and network throughput, read from Windows once per <see cref="Sample"/> call.</summary>
internal sealed class SystemSampler
{
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    private long _idle, _kernel, _user, _received, _sent, _sampledAt;

    public double CpuPercent { get; private set; }
    public double MemoryPercent { get; private set; }
    public double MemoryUsedGb { get; private set; }
    public double MemoryTotalGb { get; private set; }
    public double DownBytesPerSec { get; private set; }
    public double UpBytesPerSec { get; private set; }

    public void Sample()
    {
        // CPU: share of non-idle time since the last sample (kernel time includes idle time).
        if (GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long total = (kernel - _kernel) + (user - _user);
            if (_kernel != 0 && total > 0) CpuPercent = 100.0 * (total - (idle - _idle)) / total;
            (_idle, _kernel, _user) = (idle, kernel, user);
        }

        var mem = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            MemoryTotalGb = mem.TotalPhys / 1073741824.0;
            MemoryUsedGb = (mem.TotalPhys - mem.AvailPhys) / 1073741824.0;
            MemoryPercent = 100.0 * (mem.TotalPhys - mem.AvailPhys) / mem.TotalPhys;
        }

        // Network: bytes moved on all active adapters since the last sample.
        long received = 0, sent = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                received += stats.BytesReceived;
                sent += stats.BytesSent;
            }
        }
        catch
        {
            // Adapter list changed mid-read; try again next sample.
        }

        long now = Environment.TickCount64;
        double seconds = (now - _sampledAt) / 1000.0;
        if (_sampledAt != 0 && seconds > 0)
        {
            DownBytesPerSec = Math.Max(0, (received - _received) / seconds);
            UpBytesPerSec = Math.Max(0, (sent - _sent) / seconds);
        }
        (_received, _sent, _sampledAt) = (received, sent, now);
    }
}
