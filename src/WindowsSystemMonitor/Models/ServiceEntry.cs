namespace WindowsSystemMonitor.Models;

/// <summary>
/// Read-only representation of a Windows Service obtained from the Service Control Manager (SCM).
/// </summary>
public sealed record ServiceEntry
{
    public string ServiceName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Status { get; init; } = "Unknown";
    public string StartupType { get; init; } = "Unavailable";
    public string ServiceType { get; init; } = "Unavailable";
    public bool? CanStop { get; init; }
    public IReadOnlyList<string> DependsOn { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DependentServices { get; init; } = Array.Empty<string>();
    public string? AccessNote { get; init; }
}
