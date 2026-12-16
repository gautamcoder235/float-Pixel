using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace FloatPixel.Core.Services;

public sealed record SystemMetricsSnapshot(
    double CpuPercent,
    double GpuPercent,
    double RamPercent,
    double UsedRamGb,
    double TotalRamGb,
    double DownloadBytesPerSec,
    double UploadBytesPerSec,
    int? BatteryPercent,
    bool IsCharging,
    IReadOnlyList<double> CpuHistory,
    IReadOnlyList<double> GpuHistory,
    IReadOnlyList<double> RamHistory);

public sealed class SystemMetricsService
{
    private const int HistoryLength = 24;
    private readonly List<double> _cpuHistory = Enumerable.Repeat(0.0, HistoryLength).ToList();
    private readonly List<double> _gpuHistory = Enumerable.Repeat(0.0, HistoryLength).ToList();
    private readonly List<double> _ramHistory = Enumerable.Repeat(0.0, HistoryLength).ToList();

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private long _prevRxBytes;
    private long _prevTxBytes;
    private DateTimeOffset _prevSampleTime = DateTimeOffset.MinValue;
    private bool _hasBaseline;

    private IntPtr _pdhQuery;
    private IntPtr _pdhGpuCounter;
    private bool _pdhInitTried;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr szName;
        public uint CStatus;
        public double doubleValue;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArrayW(IntPtr hCounter, uint dwFormat, ref uint lpdwBufferSize, out uint lpdwItemCount, IntPtr itemBuffer);

    private double SampleGpu()
    {
        try
        {
            if (!_pdhInitTried)
            {
                _pdhInitTried = true;
                if (PdhOpenQueryW(null, IntPtr.Zero, out _pdhQuery) == 0 &&
                    PdhAddEnglishCounterW(_pdhQuery, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _pdhGpuCounter) == 0)
                {
                    PdhCollectQueryData(_pdhQuery);
                }
                else
                {
                    _pdhQuery = IntPtr.Zero;
                    _pdhGpuCounter = IntPtr.Zero;
                }
            }
            if (_pdhQuery == IntPtr.Zero || _pdhGpuCounter == IntPtr.Zero) return 0;
            if (PdhCollectQueryData(_pdhQuery) != 0) return 0;

            uint bufSize = 0;
            uint itemCount = 0;
            const uint PDH_FMT_DOUBLE = 0x00000200;
            _ = PdhGetFormattedCounterArrayW(_pdhGpuCounter, PDH_FMT_DOUBLE, ref bufSize, out itemCount, IntPtr.Zero);
            if (bufSize == 0) return 0;

            IntPtr buf = Marshal.AllocHGlobal((int)bufSize);
            try
            {
                if (PdhGetFormattedCounterArrayW(_pdhGpuCounter, PDH_FMT_DOUBLE, ref bufSize, out itemCount, buf) == 0)
                {
                    double sum = 0;
                    int stride = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                    for (int i = 0; i < itemCount; i++)
                    {
                        var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(IntPtr.Add(buf, i * stride));
                        if (item.CStatus == 0) sum += item.doubleValue;
                    }
                    return Math.Clamp(sum, 0, 100);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch { }
        return 0;
    }

    public SystemMetricsSnapshot Sample()
    {
        double cpu = SampleCpu();
        double gpu = SampleGpu();

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        double ramPct = 0, usedGb = 0, totalGb = 0;
        if (GlobalMemoryStatusEx(ref mem))
        {
            ramPct = mem.dwMemoryLoad;
            totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
        }

        PushHistory(_cpuHistory, cpu);
        PushHistory(_gpuHistory, gpu);
        PushHistory(_ramHistory, ramPct);

        var (rxPerSec, txPerSec) = SampleNetwork();

        int? batteryPct = null;
        bool charging = false;
        if (GetSystemPowerStatus(out var power) && power.BatteryFlag != 128 && power.BatteryLifePercent <= 100)
        {
            batteryPct = power.BatteryLifePercent;
            charging = power.ACLineStatus == 1;
        }

        return new SystemMetricsSnapshot(
            cpu, gpu, ramPct, usedGb, totalGb,
            rxPerSec, txPerSec, batteryPct, charging,
            _cpuHistory.ToArray(), _gpuHistory.ToArray(), _ramHistory.ToArray());
    }

    private static void PushHistory(List<double> list, double value)
    {
        list.Add(value);
        if (list.Count > HistoryLength) list.RemoveAt(0);
    }

    private double SampleCpu()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt)) return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasBaseline = true;
            return 0;
        }

        ulong idleDelta = idle - _prevIdle;
        ulong totalDelta = (kernel - _prevKernel) + (user - _prevUser);

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        if (totalDelta == 0) return 0;
        return Math.Clamp((1.0 - (double)idleDelta / totalDelta) * 100.0, 0, 100);
    }

    // (SampleGpu implemented via pdh.dll above)

    private (double rx, double tx) SampleNetwork()
    {
        long rx = 0, tx = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            var stats = nic.GetIPStatistics();
            rx += stats.BytesReceived;
            tx += stats.BytesSent;
        }

        var now = DateTimeOffset.UtcNow;
        if (_prevSampleTime == DateTimeOffset.MinValue)
        {
            _prevRxBytes = rx;
            _prevTxBytes = tx;
            _prevSampleTime = now;
            return (0, 0);
        }

        var elapsed = Math.Max(0.2, (now - _prevSampleTime).TotalSeconds);
        double rxRate = Math.Max(0, (rx - _prevRxBytes) / elapsed);
        double txRate = Math.Max(0, (tx - _prevTxBytes) / elapsed);

        _prevRxBytes = rx;
        _prevTxBytes = tx;
        _prevSampleTime = now;

        return (rxRate, txRate);
    }
}
