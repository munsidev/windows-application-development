namespace WindowsSystemMonitor.Services;

public sealed record ProcessProtectionAssessment(
    bool IsProtectedOrCritical,
    string Reason);

/// <summary>
/// Central safety policy preventing termination of this monitor itself, kernel PIDs,
/// critical Windows OS/session/security processes, or OS-flagged critical processes.
/// </summary>
public static class ProcessSafetyPolicy
{
    private static readonly HashSet<string> CriticalWindowsProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "idle",
        "system",
        "registry",
        "secure system",
        "memory compression",
        "ntoskrnl",
        "smss",          // Session Manager Subsystem
        "csrss",         // Client/Server Runtime Subsystem
        "wininit",       // Windows Start-Up Application
        "services",      // Service Control Manager (SCM)
        "lsass",         // Local Security Authority Subsystem Service
        "lsaiso",        // Credential Guard / LSA Isolated
        "lsm",           // Local Session Manager
        "winlogon",      // Windows Logon Application
        "dwm",           // Desktop Window Manager
        "fontdrvhost",   // Usermode Font Driver Host
        "svchost",       // Host Process for Windows Services
        "sihost",        // Shell Infrastructure Host
        "explorer",      // Windows Desktop Shell
        "msmpeng",       // Microsoft Defender Antivirus Service
        "nissrv",        // Microsoft Defender Network Inspection
        "securityhealthservice",
        "sgrmbroker",    // System Guard Runtime Monitor Broker
        "vmmem",         // WSL / Hyper-V VM Memory Process
        "vmmemwsl",
        "spoolsv",       // Print Spooler Service
        "audiodg",       // Windows Audio Device Graph Isolation
        "dashost",       // Device Association Framework Provider Host
        "wudfhost"       // Windows Driver Foundation Host
    };

    public static ProcessProtectionAssessment Evaluate(
        int pid,
        string? processName,
        bool? isOsMarkedCritical = null)
    {
        if (pid == Environment.ProcessId)
        {
            return new ProcessProtectionAssessment(
                true,
                "This is the Windows System Monitor application itself.");
        }

        if (pid <= 4)
        {
            string label = pid == 0 ? "System Idle Process (PID 0)" : "Windows Kernel System Process (PID 4)";
            return new ProcessProtectionAssessment(
                true,
                $"{label} is a core Windows kernel entity and must never be terminated.");
        }

        if (isOsMarkedCritical == true)
        {
            return new ProcessProtectionAssessment(
                true,
                "Windows marked this process as critical (IsProcessCritical = true). Terminating it can cause a system crash (BSOD).");
        }

        string normalized = NormalizeProcessName(processName);
        if (!string.IsNullOrEmpty(normalized) && CriticalWindowsProcessNames.Contains(normalized))
        {
            return new ProcessProtectionAssessment(
                true,
                $"'{normalized}' is a protected or critical Windows system process. Terminating it is blocked to preserve OS stability.");
        }

        return new ProcessProtectionAssessment(false, string.Empty);
    }

    private static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        string trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^4]
            : trimmed;
    }
}
