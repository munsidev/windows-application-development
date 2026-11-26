using System.ComponentModel;
using System.Diagnostics;
using WindowsSystemMonitor.Models;
using WindowsSystemMonitor.Native;

namespace WindowsSystemMonitor.Services;

/// <summary>
/// Enumerates running Windows processes, computes per-process CPU percentages safely across
/// refreshes, inspects detailed metadata on demand, and performs guarded process termination.
/// </summary>
public sealed class ProcessMonitorService
{
    private sealed record CpuSample(TimeSpan CpuTime, DateTime TimestampUtc);

    private readonly object _sampleLock = new();
    private readonly Dictionary<(int Pid, string Name), CpuSample> _previousCpuSamples = new();

    /// <summary>
    /// Collects a snapshot of all currently running processes on a worker thread.
    /// Protected/elevated processes whose metrics are denied by Windows remain visible with
    /// graceful fallback values instead of throwing.
    /// </summary>
    public Task<IReadOnlyList<ProcessEntry>> GetProcessesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<ProcessEntry>>(() =>
        {
            DateTime nowUtc = DateTime.UtcNow;
            Process[] rawProcesses;

            try
            {
                rawProcesses = Process.GetProcesses();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
            {
                return Array.Empty<ProcessEntry>();
            }

            var results = new List<ProcessEntry>(rawProcesses.Length);
            var activeKeys = new HashSet<(int Pid, string Name)>();
            int processorCount = Math.Max(1, Environment.ProcessorCount);

            foreach (Process proc in rawProcesses)
            {
                try
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    int pid = proc.Id;
                    string name = TryGet(() => proc.ProcessName) ?? $"Process_{pid}";

                    long? workingSet = TryGetNullable(() => proc.WorkingSet64);
                    long? privateMem = TryGetNullable(() => proc.PrivateMemorySize64);
                    int? threads = TryGetNullable(() => proc.Threads.Count);
                    int? handles = TryGetNullable(() => proc.HandleCount);
                    int? basePriority = TryGetNullable(() => proc.BasePriority);
                    int? sessionId = TryGetNullable(() => proc.SessionId);

                    TimeSpan? totalCpu = TryGetNullable(() => proc.TotalProcessorTime, out bool cpuDenied);
                    double? cpuPercent = null;

                    var sampleKey = (pid, name);
                    if (totalCpu.HasValue)
                    {
                        activeKeys.Add(sampleKey);
                        cpuPercent = ComputeCpuPercent(sampleKey, totalCpu.Value, nowUtc, processorCount);
                    }

                    string status = DetermineProcessStatus(proc, pid, cpuDenied);
                    ProcessProtectionAssessment protection = ProcessSafetyPolicy.Evaluate(pid, name);

                    results.Add(new ProcessEntry
                    {
                        Pid = pid,
                        Name = name,
                        Status = status,
                        CpuPercent = cpuPercent,
                        WorkingSetBytes = workingSet,
                        PrivateMemoryBytes = privateMem,
                        ThreadCount = threads,
                        HandleCount = handles,
                        BasePriority = basePriority,
                        SessionId = sessionId,
                        IsProtectedOrCritical = protection.IsProtectedOrCritical,
                        ProtectionReason = protection.Reason,
                        MetricsRestricted = cpuDenied
                    });
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Process exited during enumeration; skip cleanly.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            lock (_sampleLock)
            {
                var staleKeys = _previousCpuSamples.Keys.Where(k => !activeKeys.Contains(k)).ToList();
                foreach (var key in staleKeys)
                {
                    _previousCpuSamples.Remove(key);
                }
            }

            return results;
        }, cancellationToken);
    }

    /// <summary>
    /// Collects detailed information for a single selected process on demand, including executable
    /// path via Win32 QueryFullProcessImageName and IsProcessCritical protection check.
    /// </summary>
    public Task<ProcessDetailInfo?> GetProcessDetailsAsync(
        int pid,
        double? latestCpuPercent,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<ProcessDetailInfo?>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            Process? proc = null;
            try
            {
                proc = Process.GetProcessById(pid);
                string name = TryGet(() => proc.ProcessName) ?? $"Process_{pid}";

                (string? imagePath, bool? isOsCritical, int win32Err) = Win32Native.QueryProcessMetadata(pid);
                var accessNotes = new List<string>();

                if (string.IsNullOrWhiteSpace(imagePath))
                {
                    imagePath = TryGet(() => proc.MainModule?.FileName, out bool moduleDenied);
                    if (string.IsNullOrWhiteSpace(imagePath))
                    {
                        if (win32Err == Win32Native.ErrorAccessDenied || moduleDenied)
                        {
                            imagePath = "Access denied (protected or elevated process)";
                            accessNotes.Add("Executable path and kernel metrics require higher privileges.");
                        }
                        else if (pid <= 4)
                        {
                            imagePath = "Windows Kernel / System Entity (no user-mode executable)";
                        }
                        else
                        {
                            imagePath = "Unavailable";
                        }
                    }
                }

                DateTime? startTime = TryGetNullable(() => proc.StartTime, out bool startDenied);
                TimeSpan? totalCpu = TryGetNullable(() => proc.TotalProcessorTime, out bool cpuDenied);
                TimeSpan? userCpu = TryGetNullable(() => proc.UserProcessorTime);
                TimeSpan? kernelCpu = TryGetNullable(() => proc.PrivilegedProcessorTime);

                if (startDenied || cpuDenied)
                {
                    accessNotes.Add("CPU time or start time blocked by Windows process security boundaries.");
                }

                string priorityClass = TryGet(() => proc.PriorityClass.ToString()) ?? "Unavailable";
                string windowTitle = TryGet(() => proc.MainWindowTitle) ?? string.Empty;
                string status = DetermineProcessStatus(proc, pid, cpuDenied);

                ProcessProtectionAssessment protection = ProcessSafetyPolicy.Evaluate(pid, name, isOsCritical);

                return new ProcessDetailInfo
                {
                    Pid = pid,
                    Name = name,
                    Status = status,
                    ExecutablePath = imagePath,
                    StartTimeLocal = startTime,
                    TotalProcessorTime = totalCpu,
                    UserProcessorTime = userCpu,
                    PrivilegedProcessorTime = kernelCpu,
                    CpuPercent = latestCpuPercent,
                    WorkingSetBytes = TryGetNullable(() => proc.WorkingSet64),
                    PeakWorkingSetBytes = TryGetNullable(() => proc.PeakWorkingSet64),
                    PrivateMemoryBytes = TryGetNullable(() => proc.PrivateMemorySize64),
                    PagedMemoryBytes = TryGetNullable(() => proc.PagedMemorySize64),
                    VirtualMemoryBytes = TryGetNullable(() => proc.VirtualMemorySize64),
                    ThreadCount = TryGetNullable(() => proc.Threads.Count),
                    HandleCount = TryGetNullable(() => proc.HandleCount),
                    SessionId = TryGetNullable(() => proc.SessionId),
                    BasePriority = TryGetNullable(() => proc.BasePriority),
                    PriorityClass = priorityClass,
                    WindowTitle = windowTitle,
                    IsProtectedOrCritical = protection.IsProtectedOrCritical,
                    ProtectionReason = protection.Reason,
                    AccessNotes = accessNotes.Count > 0 ? string.Join(" ", accessNotes) : "Standard inspection succeeded."
                };
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // Process has already exited.
                return null;
            }
            finally
            {
                proc?.Dispose();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Attempts to terminate a non-protected process after explicit user confirmation.
    /// Never attempts to terminate protected or critical Windows processes and never elevates privileges.
    /// </summary>
    public Task<ProcessTerminationResult> TerminateProcessAsync(int pid, string expectedProcessName)
    {
        return Task.Run(() =>
        {
            (_, bool? isOsCritical, _) = Win32Native.QueryProcessMetadata(pid);
            ProcessProtectionAssessment initialAssessment =
                ProcessSafetyPolicy.Evaluate(pid, expectedProcessName, isOsCritical);

            if (initialAssessment.IsProtectedOrCritical)
            {
                return new ProcessTerminationResult(
                    TerminationOutcome.BlockedProtected,
                    "Protected Process Blocked",
                    initialAssessment.Reason);
            }

            Process? proc = null;
            try
            {
                proc = Process.GetProcessById(pid);
                string actualName = TryGet(() => proc.ProcessName) ?? expectedProcessName;

                if (!string.Equals(actualName, expectedProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    return new ProcessTerminationResult(
                        TerminationOutcome.ProcessExited,
                        "Process Changed or Exited",
                        $"The original process '{expectedProcessName}' (PID {pid}) has exited and its PID is now held by '{actualName}'. Termination was aborted for safety.");
                }

                ProcessProtectionAssessment liveAssessment =
                    ProcessSafetyPolicy.Evaluate(pid, actualName, isOsCritical);
                if (liveAssessment.IsProtectedOrCritical)
                {
                    return new ProcessTerminationResult(
                        TerminationOutcome.BlockedProtected,
                        "Protected Process Blocked",
                        liveAssessment.Reason);
                }

                if (proc.HasExited)
                {
                    return new ProcessTerminationResult(
                        TerminationOutcome.ProcessExited,
                        "Process Already Exited",
                        $"'{actualName}' (PID {pid}) exited before termination could be executed.");
                }

                proc.Kill();
                proc.WaitForExit(1500);

                return new ProcessTerminationResult(
                    TerminationOutcome.Succeeded,
                    "Process Terminated",
                    $"Successfully terminated '{actualName}' (PID {pid}).");
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == Win32Native.ErrorAccessDenied)
            {
                return new ProcessTerminationResult(
                    TerminationOutcome.AccessDenied,
                    "Access Denied by Windows",
                    $"Windows denied permission to terminate '{expectedProcessName}' (PID {pid}). " +
                    "This typically occurs when the target process runs as Administrator, SYSTEM, or as a Protected Process (PPL). " +
                    "This monitor intentionally does not auto-elevate privileges.");
            }
            catch (UnauthorizedAccessException)
            {
                return new ProcessTerminationResult(
                    TerminationOutcome.AccessDenied,
                    "Access Denied by Windows",
                    $"Windows denied permission to terminate '{expectedProcessName}' (PID {pid}).");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return new ProcessTerminationResult(
                    TerminationOutcome.ProcessExited,
                    "Process Already Exited",
                    $"'{expectedProcessName}' (PID {pid}) already exited before termination completed.");
            }
            catch (Win32Exception ex)
            {
                return new ProcessTerminationResult(
                    TerminationOutcome.Failed,
                    "Termination Failed",
                    $"Windows returned error {ex.NativeErrorCode}: {ex.Message}");
            }
            finally
            {
                proc?.Dispose();
            }
        });
    }

    private double? ComputeCpuPercent(
        (int Pid, string Name) key,
        TimeSpan currentCpuTime,
        DateTime nowUtc,
        int processorCount)
    {
        lock (_sampleLock)
        {
            if (!_previousCpuSamples.TryGetValue(key, out CpuSample? previous))
            {
                _previousCpuSamples[key] = new CpuSample(currentCpuTime, nowUtc);
                return null;
            }

            double elapsedSeconds = (nowUtc - previous.TimestampUtc).TotalSeconds;
            if (elapsedSeconds < 0.05)
            {
                return null;
            }

            TimeSpan cpuDelta = currentCpuTime - previous.CpuTime;
            _previousCpuSamples[key] = new CpuSample(currentCpuTime, nowUtc);

            if (cpuDelta < TimeSpan.Zero)
            {
                // Guard against PID reuse if a new process starts with a smaller total CPU time.
                return 0.0;
            }

            double pct = cpuDelta.TotalSeconds / (elapsedSeconds * processorCount) * 100.0;
            return Math.Clamp(pct, 0.0, 100.0);
        }
    }

    private static string DetermineProcessStatus(Process proc, int pid, bool cpuDenied)
    {
        if (pid == 0)
        {
            return "System Idle";
        }

        try
        {
            if (proc.MainWindowHandle != IntPtr.Zero && !proc.Responding)
            {
                return "Not Responding";
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // Ignore inability to probe window responsiveness.
        }

        return cpuDenied ? "Running (Protected)" : "Running";
    }

    private static T? TryGet<T>(Func<T?> getter) where T : class
    {
        return TryGet(getter, out _);
    }

    private static T? TryGet<T>(Func<T?> getter, out bool accessDenied) where T : class
    {
        accessDenied = false;
        try
        {
            return getter();
        }
        catch (Win32Exception ex)
        {
            accessDenied = ex.NativeErrorCode == Win32Native.ErrorAccessDenied;
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            accessDenied = ex is UnauthorizedAccessException;
            return null;
        }
    }

    private static T? TryGetNullable<T>(Func<T> getter) where T : struct
    {
        return TryGetNullable(getter, out _);
    }

    private static T? TryGetNullable<T>(Func<T> getter, out bool accessDenied) where T : struct
    {
        accessDenied = false;
        try
        {
            return getter();
        }
        catch (Win32Exception ex)
        {
            accessDenied = ex.NativeErrorCode == Win32Native.ErrorAccessDenied;
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            accessDenied = ex is UnauthorizedAccessException;
            return null;
        }
    }
}
