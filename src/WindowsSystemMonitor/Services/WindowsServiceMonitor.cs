using System.ComponentModel;
using System.ServiceProcess;
using WindowsSystemMonitor.Models;

namespace WindowsSystemMonitor.Services;

/// <summary>
/// Provides strictly read-only inspection of Windows services via ServiceController.
/// Never calls Start(), Stop(), Pause(), Continue(), or ExecuteCommand(), and never edits
/// service configuration or the Windows Registry.
/// </summary>
public sealed class WindowsServiceMonitor
{
    public Task<(IReadOnlyList<ServiceEntry> Services, string? ErrorNote)> GetServicesAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.Run<(IReadOnlyList<ServiceEntry>, string?)>(() =>
        {
            ServiceController[] rawServices;
            try
            {
                rawServices = ServiceController.GetServices();
            }
            catch (Exception ex) when (
                ex is Win32Exception
                or InvalidOperationException
                or UnauthorizedAccessException
                or PlatformNotSupportedException)
            {
                return (Array.Empty<ServiceEntry>(),
                    $"Unable to enumerate Windows Services: {ex.Message}");
            }

            var list = new List<ServiceEntry>(rawServices.Length);
            foreach (ServiceController sc in rawServices)
            {
                try
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    string serviceName = sc.ServiceName;
                    string displayName = sc.DisplayName;
                    string status = sc.Status.ToString();

                    var notes = new List<string>();
                    string startupType = ReadSafe(() => sc.StartType.ToString(), "Unavailable", notes, "StartType");
                    string serviceType = ReadSafe(() => FormatServiceType(sc.ServiceType), "Unavailable", notes, "ServiceType");
                    bool? canStop = ReadSafeNullable(() => sc.CanStop, notes);

                    IReadOnlyList<string> dependsOn = ReadDependencyNames(() => sc.ServicesDependedOn);
                    IReadOnlyList<string> dependents = ReadDependencyNames(() => sc.DependentServices);

                    list.Add(new ServiceEntry
                    {
                        ServiceName = serviceName,
                        DisplayName = displayName,
                        Status = status,
                        StartupType = startupType,
                        ServiceType = serviceType,
                        CanStop = canStop,
                        DependsOn = dependsOn,
                        DependentServices = dependents,
                        AccessNote = notes.Count > 0 ? string.Join("; ", notes) : null
                    });
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    // Skip individual service if removed or restricted mid-enumeration.
                }
                finally
                {
                    sc.Dispose();
                }
            }

            list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return (list, null);
        }, cancellationToken);
    }

    private static string ReadSafe(Func<string> getter, string fallback, List<string> notes, string fieldName)
    {
        try
        {
            return getter();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            notes.Add($"{fieldName}: access restricted");
            return fallback;
        }
    }

    private static bool? ReadSafeNullable(Func<bool> getter, List<string> notes)
    {
        try
        {
            return getter();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            notes.Add("Control flags restricted");
            return null;
        }
    }

    private static IReadOnlyList<string> ReadDependencyNames(Func<ServiceController[]> getter)
    {
        try
        {
            ServiceController[] related = getter();
            var names = new List<string>(related.Length);
            foreach (ServiceController dep in related)
            {
                try
                {
                    names.Add($"{dep.DisplayName} ({dep.ServiceName})");
                }
                finally
                {
                    dep.Dispose();
                }
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static string FormatServiceType(ServiceType type)
    {
        var parts = new List<string>();
        if (type.HasFlag(ServiceType.Win32OwnProcess)) parts.Add("Own Process");
        if (type.HasFlag(ServiceType.Win32ShareProcess)) parts.Add("Shared Process");
        if (type.HasFlag(ServiceType.KernelDriver)) parts.Add("Kernel Driver");
        if (type.HasFlag(ServiceType.FileSystemDriver)) parts.Add("File System Driver");
        if (type.HasFlag(ServiceType.InteractiveProcess)) parts.Add("Interactive");
        return parts.Count > 0 ? string.Join(", ", parts) : type.ToString();
    }
}
