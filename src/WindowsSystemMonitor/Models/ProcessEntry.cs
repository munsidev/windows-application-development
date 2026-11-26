namespace WindowsSystemMonitor.Models;

/// <summary>
/// Lightweight snapshot row for a running Windows process displayed in the process list.
/// Nullable numeric properties indicate metrics that Windows denied or could not supply.
/// </summary>
public sealed record ProcessEntry
{
    public int Pid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = "Unknown";
    public double? CpuPercent { get; init; }
    public long? WorkingSetBytes { get; init; }
    public long? PrivateMemoryBytes { get; init; }
    public int? ThreadCount { get; init; }
    public int? HandleCount { get; init; }
    public int? BasePriority { get; init; }
    public int? SessionId { get; init; }
    public bool IsProtectedOrCritical { get; init; }
    public string ProtectionReason { get; init; } = string.Empty;
    public bool MetricsRestricted { get; init; }
}

/// <summary>
/// Detailed inspection snapshot collected on demand for the currently selected process.
/// </summary>
public sealed record ProcessDetailInfo
{
    public int Pid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Status { get; init; } = "Unknown";
    public string ExecutablePath { get; init; } = "Unavailable";
    public DateTime? StartTimeLocal { get; init; }
    public TimeSpan? TotalProcessorTime { get; init; }
    public TimeSpan? UserProcessorTime { get; init; }
    public TimeSpan? PrivilegedProcessorTime { get; init; }
    public double? CpuPercent { get; init; }

    public long? WorkingSetBytes { get; init; }
    public long? PeakWorkingSetBytes { get; init; }
    public long? PrivateMemoryBytes { get; init; }
    public long? PagedMemoryBytes { get; init; }
    public long? VirtualMemoryBytes { get; init; }

    public int? ThreadCount { get; init; }
    public int? HandleCount { get; init; }
    public int? SessionId { get; init; }
    public int? BasePriority { get; init; }
    public string PriorityClass { get; init; } = "Unavailable";
    public string WindowTitle { get; init; } = string.Empty;

    public bool IsProtectedOrCritical { get; init; }
    public string ProtectionReason { get; init; } = string.Empty;
    public string AccessNotes { get; init; } = string.Empty;
}

public enum ProcessSortColumn
{
    Name,
    Pid,
    Status,
    CpuPercent,
    WorkingSet,
    PrivateMemory,
    Threads,
    Session
}
