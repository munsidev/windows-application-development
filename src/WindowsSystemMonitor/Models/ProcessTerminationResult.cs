namespace WindowsSystemMonitor.Models;

public enum TerminationOutcome
{
    Succeeded,
    BlockedProtected,
    AccessDenied,
    ProcessExited,
    Cancelled,
    Failed
}

/// <summary>
/// Structured outcome returned when a user requests process termination.
/// </summary>
public sealed record ProcessTerminationResult(
    TerminationOutcome Outcome,
    string Title,
    string Message);
