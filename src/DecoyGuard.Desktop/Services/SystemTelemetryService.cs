using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace DecoyGuard.Desktop.Services;

public sealed record SystemTelemetrySnapshot(
    DateTimeOffset TimestampLocal,
    double CpuPercent,
    double TotalRamGb,
    double UsedRamGb,
    double FreeRamGb,
    int RamLoadPercent,
    double DiskTotalGb,
    double DiskFreeGb,
    int DiskUsedPercent,
    double AppMemoryMb,
    string UptimeText,
    string MachineName);

public sealed class SystemTelemetryService
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevCpu;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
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
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    public SystemTelemetrySnapshot Capture()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);

        const double gb = 1024.0 * 1024.0 * 1024.0;
        double totalRamGb = mem.ullTotalPhys / gb;
        double freeRamGb = mem.ullAvailPhys / gb;
        double usedRamGb = Math.Max(0, totalRamGb - freeRamGb);

        double cpuPercent = SampleCpuPercent();

        var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var drive = new DriveInfo(root);
        double diskTotalGb = drive.IsReady ? drive.TotalSize / gb : 0;
        double diskFreeGb = drive.IsReady ? drive.AvailableFreeSpace / gb : 0;
        int diskUsedPct = drive.IsReady && drive.TotalSize > 0
            ? (int)Math.Round(100.0 * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize)
            : 0;

        double appMemMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var uptimeText = $"{(int)uptime.TotalHours:D2}:{uptime.Minutes:D2}:{uptime.Seconds:D2}";

        return new SystemTelemetrySnapshot(
            DateTimeOffset.Now,
            Math.Round(cpuPercent, 1),
            Math.Round(totalRamGb, 2),
            Math.Round(usedRamGb, 2),
            Math.Round(freeRamGb, 2),
            (int)mem.dwMemoryLoad,
            Math.Round(diskTotalGb, 1),
            Math.Round(diskFreeGb, 1),
            diskUsedPct,
            Math.Round(appMemMb, 1),
            uptimeText,
            Environment.MachineName);
    }

    private double SampleCpuPercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return 0;
        }

        ulong idle = ToUInt64(idleFt);
        ulong kernel = ToUInt64(kernelFt);
        ulong user = ToUInt64(userFt);

        if (!_hasPrevCpu)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasPrevCpu = true;
            return 0;
        }

        ulong idleDelta = idle - _prevIdle;
        ulong kernelDelta = kernel - _prevKernel;
        ulong userDelta = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        double busy = total - idleDelta;
        return Math.Clamp((busy / total) * 100.0, 0.0, 100.0);
    }

    private static ulong ToUInt64(FILETIME ft)
        => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
}

