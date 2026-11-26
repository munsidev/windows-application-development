namespace WindowsSystemMonitor.Models;

/// <summary>
/// Single point in the rolling CPU/memory history chart.
/// </summary>
public sealed record MetricHistoryPoint(
    DateTime TimestampUtc,
    double CpuPercent,
    double? CpuKernelPercent,
    double MemoryPercent);

/// <summary>
/// Snapshot of Windows system CPU, memory, kernel pool, and system-wide resource metrics.
/// Nullable fields indicate metrics that were unavailable due to OS limits or permissions.
/// </summary>
public sealed record SystemSnapshot
{
    public DateTime CapturedAtLocal { get; init; }
    public double? CpuTotalPercent { get; init; }
    public double? CpuKernelPercent { get; init; }
    public double? CpuUserPercent { get; init; }
    public string CpuTelemetrySource { get; init; } = "Unavailable";

    public ulong? TotalPhysicalBytes { get; init; }
    public ulong? AvailablePhysicalBytes { get; init; }
    public ulong? UsedPhysicalBytes { get; init; }
    public double? MemoryUsagePercent { get; init; }

    public ulong? CommitTotalBytes { get; init; }
    public ulong? CommitLimitBytes { get; init; }
    public ulong? SystemCacheBytes { get; init; }
    public ulong? KernelPagedBytes { get; init; }
    public ulong? KernelNonpagedBytes { get; init; }
    public ulong? PageSizeBytes { get; init; }

    public uint? SystemHandleCount { get; init; }
    public uint? SystemProcessCount { get; init; }
    public uint? SystemThreadCount { get; init; }

    public TimeSpan SystemUptime { get; init; }
    public int LogicalProcessorCount { get; init; }
    public string? WarningNote { get; init; }
}

/// <summary>
/// Shared display formatting helpers for byte sizes, durations, and nullable values.
/// </summary>
public static class MetricFormatter
{
    public static string FormatBytes(ulong? bytes)
    {
        if (!bytes.HasValue)
        {
            return "Unavailable";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes.Value;
        int unitIndex = 0;

        while (value >= 1024.0 && unitIndex < units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        return unitIndex <= 1
            ? $"{value:N0} {units[unitIndex]}"
            : $"{value:N2} {units[unitIndex]}";
    }

    public static string FormatMegabytes(long? bytes)
    {
        if (!bytes.HasValue)
        {
            return "Unavailable";
        }

        double mb = bytes.Value / (1024.0 * 1024.0);
        return $"{mb:N1} MB";
    }

    public static string FormatTimeSpan(TimeSpan? duration)
    {
        if (!duration.HasValue)
        {
            return "Unavailable";
        }

        TimeSpan t = duration.Value;
        if (t.TotalDays >= 1)
        {
            return $"{(int)t.TotalDays}d {t.Hours:D2}h {t.Minutes:D2}m {t.Seconds:D2}s";
        }

        return $"{t.Hours:D2}h {t.Minutes:D2}m {t.Seconds:D2}s";
    }
}
