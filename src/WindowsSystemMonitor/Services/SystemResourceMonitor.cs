using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using WindowsSystemMonitor.Models;
using WindowsSystemMonitor.Native;

namespace WindowsSystemMonitor.Services;

/// <summary>
/// Collects Windows CPU, physical memory, commit charge, and kernel pool metrics.
/// Combines Windows PerformanceCounter ("Processor\% Processor Time\_Total") with direct
/// Win32 P/Invoke APIs (GetSystemTimes, GlobalMemoryStatusEx, GetPerformanceInfo) so that
/// unavailable or corrupted performance counters gracefully fall back without crashing.
/// </summary>
public sealed class SystemResourceMonitor : IDisposable
{
    private const int MaxHistorySamples = 60;

    private readonly object _syncLock = new();
    private readonly Queue<MetricHistoryPoint> _history = new(MaxHistorySamples);

    private PerformanceCounter? _cpuCounter;
    private bool _perfCounterInitialized;
    private bool _perfCounterUnavailable;
    private bool _perfCounterPrimed;

    private bool _hasSystemTimesBaseline;
    private ulong _prevIdleTime;
    private ulong _prevKernelTime;
    private ulong _prevUserTime;
    private bool _disposed;

    /// <summary>
    /// Captures a fresh system telemetry snapshot. Safe to call from a background thread.
    /// </summary>
    public SystemSnapshot CaptureSnapshot()
    {
        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var warnings = new List<string>();
            (double? cpuTotal, double? cpuKernel, double? cpuUser, string cpuSource) =
                ReadCpuMetrics(warnings);

            (ulong? totalPhys, ulong? availPhys, ulong? usedPhys, double? memPercent) =
                ReadMemoryStatus(warnings);

            (ulong? commitTotal, ulong? commitLimit, ulong? sysCache,
             ulong? kernelPaged, ulong? kernelNonpaged, ulong? pageSize,
             uint? handles, uint? processes, uint? threads) =
                ReadKernelPerformanceInfo(warnings);

            if (cpuTotal.HasValue || memPercent.HasValue)
            {
                if (_history.Count >= MaxHistorySamples)
                {
                    _history.Dequeue();
                }

                _history.Enqueue(new MetricHistoryPoint(
                    DateTime.UtcNow,
                    cpuTotal ?? 0.0,
                    cpuKernel,
                    memPercent ?? 0.0));
            }

            return new SystemSnapshot
            {
                CapturedAtLocal = DateTime.Now,
                CpuTotalPercent = cpuTotal,
                CpuKernelPercent = cpuKernel,
                CpuUserPercent = cpuUser,
                CpuTelemetrySource = cpuSource,
                TotalPhysicalBytes = totalPhys,
                AvailablePhysicalBytes = availPhys,
                UsedPhysicalBytes = usedPhys,
                MemoryUsagePercent = memPercent,
                CommitTotalBytes = commitTotal,
                CommitLimitBytes = commitLimit,
                SystemCacheBytes = sysCache,
                KernelPagedBytes = kernelPaged,
                KernelNonpagedBytes = kernelNonpaged,
                PageSizeBytes = pageSize,
                SystemHandleCount = handles,
                SystemProcessCount = processes,
                SystemThreadCount = threads,
                SystemUptime = TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64)),
                LogicalProcessorCount = Environment.ProcessorCount,
                WarningNote = warnings.Count > 0 ? string.Join(" | ", warnings) : null
            };
        }
    }

    public IReadOnlyList<MetricHistoryPoint> GetHistorySnapshot()
    {
        lock (_syncLock)
        {
            return _history.ToArray();
        }
    }

    private (double? Total, double? Kernel, double? User, string Source) ReadCpuMetrics(List<string> warnings)
    {
        double? perfCounterPercent = TryReadPerformanceCounterCpu(warnings);
        (double? win32Total, double? win32Kernel, double? win32User) = TryReadWin32SystemTimes(warnings);

        if (perfCounterPercent.HasValue && win32Total.HasValue)
        {
            return (perfCounterPercent.Value, win32Kernel, win32User,
                "PerformanceCounter + Win32 GetSystemTimes");
        }

        if (win32Total.HasValue)
        {
            string source = _perfCounterUnavailable
                ? "Win32 GetSystemTimes (PerformanceCounter unavailable)"
                : "Win32 GetSystemTimes (priming PerformanceCounter)";
            return (win32Total.Value, win32Kernel, win32User, source);
        }

        if (perfCounterPercent.HasValue)
        {
            return (perfCounterPercent.Value, null, null, "PerformanceCounter");
        }

        return (null, null, null, "Sampling baseline...");
    }

    /// <summary>
    /// Reads CPU utilization from the Windows PDH/Performance Counter subsystem.
    /// The first call to NextValue() always yields 0 as a baseline and is skipped.
    /// Disabled or corrupted counter registries are handled cleanly without failing the app.
    /// </summary>
    private double? TryReadPerformanceCounterCpu(List<string> warnings)
    {
        if (_perfCounterUnavailable)
        {
            return null;
        }

        try
        {
            if (!_perfCounterInitialized)
            {
                _perfCounterInitialized = true;
                _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", readOnly: true);
                _ = _cpuCounter.NextValue(); // First sample primes the counter delta.
                _perfCounterPrimed = true;
                return null;
            }

            if (_cpuCounter is null)
            {
                return null;
            }

            float rawValue = _cpuCounter.NextValue();
            if (!_perfCounterPrimed)
            {
                _perfCounterPrimed = true;
                return null;
            }

            if (float.IsNaN(rawValue) || float.IsInfinity(rawValue))
            {
                return null;
            }

            return Math.Clamp((double)rawValue, 0.0, 100.0);
        }
        catch (Exception ex) when (
            ex is InvalidOperationException
            or Win32Exception
            or UnauthorizedAccessException
            or PlatformNotSupportedException)
        {
            _perfCounterUnavailable = true;
            _cpuCounter?.Dispose();
            _cpuCounter = null;
            warnings.Add($"PerformanceCounter disabled/unavailable ({ex.GetType().Name}); using Win32 fallback.");
            return null;
        }
    }

    /// <summary>
    /// Computes CPU utilization using Win32 GetSystemTimes deltas.
    /// Because lpKernelTime includes lpIdleTime in Windows, active kernel time is (kernelDelta - idleDelta).
    /// </summary>
    private (double? Total, double? Kernel, double? User) TryReadWin32SystemTimes(List<string> warnings)
    {
        try
        {
            if (!Win32Native.GetSystemTimes(
                    out Win32Native.FileTime idleFt,
                    out Win32Native.FileTime kernelFt,
                    out Win32Native.FileTime userFt))
            {
                int err = Marshal.GetLastWin32Error();
                warnings.Add($"GetSystemTimes failed (Win32 error {err}).");
                return (null, null, null);
            }

            ulong idle = idleFt.ToUInt64();
            ulong kernel = kernelFt.ToUInt64();
            ulong user = userFt.ToUInt64();

            if (!_hasSystemTimesBaseline)
            {
                _prevIdleTime = idle;
                _prevKernelTime = kernel;
                _prevUserTime = user;
                _hasSystemTimesBaseline = true;
                return (null, null, null);
            }

            ulong idleDelta = idle >= _prevIdleTime ? idle - _prevIdleTime : 0;
            ulong kernelDelta = kernel >= _prevKernelTime ? kernel - _prevKernelTime : 0;
            ulong userDelta = user >= _prevUserTime ? user - _prevUserTime : 0;

            _prevIdleTime = idle;
            _prevKernelTime = kernel;
            _prevUserTime = user;

            ulong totalDelta = kernelDelta + userDelta;
            if (totalDelta == 0)
            {
                return (0.0, 0.0, 0.0);
            }

            ulong kernelBusyDelta = kernelDelta >= idleDelta ? kernelDelta - idleDelta : 0;
            ulong busyDelta = kernelBusyDelta + userDelta;

            double totalPct = Math.Clamp((double)busyDelta / totalDelta * 100.0, 0.0, 100.0);
            double kernelPct = Math.Clamp((double)kernelBusyDelta / totalDelta * 100.0, 0.0, 100.0);
            double userPct = Math.Clamp((double)userDelta / totalDelta * 100.0, 0.0, 100.0);

            return (totalPct, kernelPct, userPct);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            warnings.Add("Win32 GetSystemTimes API unavailable on this platform.");
            return (null, null, null);
        }
    }

    private static (ulong? Total, ulong? Available, ulong? Used, double? Percent) ReadMemoryStatus(List<string> warnings)
    {
        try
        {
            var memStatus = new Win32Native.MemoryStatusEx
            {
                DwLength = (uint)Marshal.SizeOf<Win32Native.MemoryStatusEx>()
            };

            if (!Win32Native.GlobalMemoryStatusEx(ref memStatus))
            {
                int err = Marshal.GetLastWin32Error();
                warnings.Add($"GlobalMemoryStatusEx failed (Win32 error {err}).");
                return (null, null, null, null);
            }

            ulong total = memStatus.UllTotalPhys;
            ulong avail = memStatus.UllAvailPhys;
            ulong used = total >= avail ? total - avail : 0;
            double pct = total > 0
                ? Math.Clamp((double)used / total * 100.0, 0.0, 100.0)
                : memStatus.DwMemoryLoad;

            return (total, avail, used, pct);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            warnings.Add("Win32 GlobalMemoryStatusEx API unavailable.");
            return (null, null, null, null);
        }
    }

    private static (
        ulong? CommitTotal,
        ulong? CommitLimit,
        ulong? SystemCache,
        ulong? KernelPaged,
        ulong? KernelNonpaged,
        ulong? PageSize,
        uint? Handles,
        uint? Processes,
        uint? Threads) ReadKernelPerformanceInfo(List<string> warnings)
    {
        try
        {
            uint size = (uint)Marshal.SizeOf<Win32Native.PerformanceInformation>();
            var info = new Win32Native.PerformanceInformation { Cb = size };

            if (!Win32Native.GetPerformanceInfo(ref info, size))
            {
                int err = Marshal.GetLastWin32Error();
                warnings.Add($"GetPerformanceInfo unavailable (Win32 error {err}).");
                return (null, null, null, null, null, null, null, null, null);
            }

            ulong pageSize = info.PageSize.ToUInt64();
            return (
                info.CommitTotal.ToUInt64() * pageSize,
                info.CommitLimit.ToUInt64() * pageSize,
                info.SystemCache.ToUInt64() * pageSize,
                info.KernelPaged.ToUInt64() * pageSize,
                info.KernelNonpaged.ToUInt64() * pageSize,
                pageSize,
                info.HandleCount,
                info.ProcessCount,
                info.ThreadCount);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            warnings.Add("psapi.dll GetPerformanceInfo unavailable.");
            return (null, null, null, null, null, null, null, null, null);
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cpuCounter?.Dispose();
            _cpuCounter = null;
        }
    }
}
