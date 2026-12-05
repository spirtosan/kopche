using System.Runtime.InteropServices;
using Kopche.Core.Platform;
using Microsoft.Extensions.Logging;

namespace Kopche.Platform.Windows;

/// <summary>
/// CPU load (GetSystemTimes), RAM in use (GlobalMemoryStatusEx) and, on NVIDIA cards, GPU load + temperature through
/// the driver's own nvml.dll. Nothing here needs admin rights. CPU temperature comes from the elevated helper (CpuSensor).
/// </summary>
public sealed partial class SystemStats : ISystemStats, IDisposable
{
    private readonly ILogger<SystemStats> _log;
    private readonly Lock _gate = new();
    private ulong _lastIdle, _lastTotal;
    private IntPtr _gpu;
    private bool _nvmlTried, _nvmlOk;

    private readonly CpuSensor? _cpuSensor;

    public SystemStats(ILogger<SystemStats> log, CpuSensor? cpuSensor = null)
    {
        _log = log;
        _cpuSensor = cpuSensor;
        Read(); // primes the CPU counters, so the first real read has a span to average over
    }

    public PcStats Read()
    {
        lock (_gate) return new PcStats(Cpu(), Ram(), Gpu(out var temp), temp, _cpuSensor?.Read());
    }

    private double? Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        ulong total = kernel + user; // kernel time includes idle time
        var (dIdle, dTotal) = (idle - _lastIdle, total - _lastTotal);
        (_lastIdle, _lastTotal) = (idle, total);
        return dTotal == 0 ? null : Math.Clamp(100.0 * (1 - (double)dIdle / dTotal), 0, 100);
    }

    private static double? Ram()
    {
        var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) ? m.MemoryLoad : null;
    }

    private double? Gpu(out double? temp)
    {
        temp = null;
        if (!_nvmlTried)
        {
            _nvmlTried = true;
            try
            {
                _nvmlOk = nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out _gpu) == 0;
                _log.LogInformation("NVIDIA GPU stats: {State}", _nvmlOk ? "on" : "no GPU found");
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _log.LogInformation("NVIDIA GPU stats: off ({Reason})", e.GetType().Name);
            }
        }
        if (!_nvmlOk) return null;
        if (nvmlDeviceGetTemperature(_gpu, 0, out var t) == 0) temp = t;
        return nvmlDeviceGetUtilizationRates(_gpu, out var u) == 0 ? u.Gpu : null;
    }

    public void Dispose()
    {
        lock (_gate)
            if (_nvmlOk) { nvmlShutdown(); _nvmlOk = false; }
    }

    // ---------- Win32 ----------

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx m);

    // ---------- NVML (ships with the NVIDIA driver, in System32) ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization { public uint Gpu, Memory; }

    [LibraryImport("nvml.dll")] private static partial int nvmlInit_v2();
    [LibraryImport("nvml.dll")] private static partial int nvmlShutdown();
    [LibraryImport("nvml.dll")] private static partial int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [LibraryImport("nvml.dll")] private static partial int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
    [LibraryImport("nvml.dll")] private static partial int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization u);
}
