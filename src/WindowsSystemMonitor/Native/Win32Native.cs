using System.Runtime.InteropServices;
using System.Text;

namespace WindowsSystemMonitor.Native;

/// <summary>
/// P/Invoke declarations for read-only Windows kernel32.dll and psapi.dll system inspection APIs.
/// No privilege elevation, registry writes, or destructive native APIs are declared here.
/// </summary>
internal static class Win32Native
{
    /// <summary>
    /// Limited query right introduced in Windows Vista. Allows querying image name and exit/critical
    /// status for many processes where full PROCESS_QUERY_INFORMATION or VM_READ would fail.
    /// </summary>
    internal const uint ProcessQueryLimitedInformation = 0x1000;

    internal const int ErrorAccessDenied = 5;
    internal const int ErrorInvalidParameter = 87;
    internal const int ErrorInsufficientBuffer = 122;

    /// <summary>
    /// Unsigned representation of a Win32 FILETIME (100-nanosecond intervals since January 1, 1601).
    /// Using uint avoids signed bit-shifting issues when combining into a 64-bit counter.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct FileTime
    {
        public uint DwLowDateTime;
        public uint DwHighDateTime;

        public ulong ToUInt64() => ((ulong)DwHighDateTime << 32) | DwLowDateTime;
    }

    /// <summary>
    /// Managed mirror of Win32 MEMORYSTATUSEX used by GlobalMemoryStatusEx.
    /// Caller must initialize DwLength before invoking the API.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    internal struct MemoryStatusEx
    {
        public uint DwLength;
        public uint DwMemoryLoad;
        public ulong UllTotalPhys;
        public ulong UllAvailPhys;
        public ulong UllTotalPageFile;
        public ulong UllAvailPageFile;
        public ulong UllTotalVirtual;
        public ulong UllAvailVirtual;
        public ulong UllAvailExtendedVirtual;
    }

    /// <summary>
    /// Managed mirror of Win32 PERFORMANCE_INFORMATION from psapi.dll.
    /// Uses UIntPtr (native SIZE_T) so struct alignment matches both 64-bit and 32-bit Windows.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PerformanceInformation
    {
        public uint Cb;
        public UIntPtr CommitTotal;
        public UIntPtr CommitLimit;
        public UIntPtr CommitPeak;
        public UIntPtr PhysicalTotal;
        public UIntPtr PhysicalAvailable;
        public UIntPtr SystemCache;
        public UIntPtr KernelTotal;
        public UIntPtr KernelPaged;
        public UIntPtr KernelNonpaged;
        public UIntPtr PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    /// <summary>
    /// Retrieves cumulative system CPU time across all processors.
    /// Important Windows detail: lpKernelTime INCLUDES lpIdleTime, so active kernel time
    /// is (KernelTime - IdleTime).
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetSystemTimes(
        out FileTime lpIdleTime,
        out FileTime lpKernelTime,
        out FileTime lpUserTime);

    /// <summary>
    /// Retrieves current physical and virtual/commit memory statistics from the Windows kernel.
    /// </summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    /// <summary>
    /// Retrieves page-level memory, kernel pool, handle, process, and thread totals.
    /// </summary>
    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetPerformanceInfo(
        ref PerformanceInformation pPerformanceInformation,
        uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryFullProcessImageName(
        IntPtr hProcess,
        uint dwFlags,
        StringBuilder lpExeName,
        ref uint lpdwSize);

    /// <summary>
    /// Determines whether the OS treats terminating the process as a critical failure (bugcheck).
    /// Available on Windows 8.1 / Server 2012 R2 and later.
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsProcessCritical(
        IntPtr hProcess,
        [MarshalAs(UnmanagedType.Bool)] out bool critical);

    /// <summary>
    /// Queries a process executable path and OS critical-process flag using read-only
    /// PROCESS_QUERY_LIMITED_INFORMATION access without touching process virtual memory.
    /// </summary>
    internal static (string? ImagePath, bool? IsCritical, int Win32Error) QueryProcessMetadata(int processId)
    {
        if (processId <= 0)
        {
            return (null, processId == 0, 0);
        }

        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return (null, null, Marshal.GetLastWin32Error());
        }

        try
        {
            string? path = null;
            uint capacity = 1024;
            var buffer = new StringBuilder((int)capacity);

            if (QueryFullProcessImageName(handle, 0, buffer, ref capacity))
            {
                path = buffer.ToString();
            }
            else if (Marshal.GetLastWin32Error() == ErrorInsufficientBuffer)
            {
                capacity = 4096;
                buffer = new StringBuilder((int)capacity);
                if (QueryFullProcessImageName(handle, 0, buffer, ref capacity))
                {
                    path = buffer.ToString();
                }
            }

            bool? isCritical = null;
            try
            {
                if (IsProcessCritical(handle, out bool critical))
                {
                    isCritical = critical;
                }
            }
            catch (EntryPointNotFoundException)
            {
                // Older Windows builds prior to Windows 8.1 do not export IsProcessCritical.
                isCritical = null;
            }

            return (path, isCritical, 0);
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
