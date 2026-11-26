# Windows System Monitor & Process Manager

An Operating Systems course project built with **C#**, **.NET 8 (`net8.0-windows`)**, and **Windows Forms**. The application demonstrates Windows system-level programming by monitoring CPU, physical/virtual commit memory, running processes, and Windows services safely and responsively.

---

## Prerequisites

- **Operating System:** Windows 10 (version 1809 / build 17763 or later) or Windows 11 (64-bit recommended)
- **SDK:** [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (includes the Windows Desktop SDK / WinForms)
- **IDE (Optional):** Visual Studio 2022 with the **.NET desktop development** workload
- **Network on first build:** NuGet restore requires downloading two official Microsoft packages:
  - `System.Diagnostics.PerformanceCounter` (`8.0.0`)
  - `System.ServiceProcess.ServiceController` (`8.0.0`)

---

## Build & Run Instructions (Windows)

From PowerShell or Command Prompt in the repository root:

```powershell
# 1. Restore NuGet dependencies
dotnet restore WindowsSystemMonitor.sln

# 2. Build the application
dotnet build WindowsSystemMonitor.sln -c Release

# 3. Run the Windows desktop application
dotnet run --project src/WindowsSystemMonitor/WindowsSystemMonitor.csproj
```

Alternatively, open `WindowsSystemMonitor.sln` in **Visual Studio 2022** and press **F5** (or **Ctrl+F5**) to build and run.

> **Note:** Always run the application as a **standard user** by default. It intentionally does not request Administrator elevation automatically.

---

## Implemented Features

1. **Periodic CPU & Memory Dashboard**
   - Top summary cards display overall **CPU Utilization %** (with Kernel vs. User breakdown), **Physical Memory** usage (Used / Total / Available), **Commit Charge & Kernel Pools** (Paged / Nonpaged Pool), and **System Totals & Uptime** (Processes, Threads, Handles, Logical Processors).
   - **Performance Tab** renders live double-buffered GDI+ history charts (last 60 samples) for CPU (Total + Kernel overlay) and Physical Memory utilization, alongside detailed memory/kernel metrics.
   - Configurable refresh interval (`1 sec`, `2 sec`, `5 sec`), **Pause / Resume**, and **Refresh Now**.

2. **Responsive, Searchable & Sortable Process Manager**
   - Enumerates running processes on background threads (`Task.Run`) so the WinForms UI thread never freezes.
   - Columns: **Process Name**, **PID**, **Status** (`Running`, `Running (Protected)`, `Not Responding`, `System Idle`), **CPU %**, **Memory (Working Set)**, **Private Bytes**, **Threads**, and **Session ID**.
   - Real-time search box filters by process name, PID, or status; clicking any column header sorts ascending/descending and preserves sort order across refreshes.

3. **On-Demand Process Details Panel**
   - Selecting any process inspects detailed information off the UI thread: Executable Path (via Win32 `OpenProcess` with `PROCESS_QUERY_LIMITED_INFORMATION` + `QueryFullProcessImageName`), Start Time & Duration, User/Kernel CPU times, Peak Working Set, Paged/Virtual Memory, Thread & Handle counts, Priority Class, Window Title, and security access notes.

4. **Guarded Process Termination**
   - **Protected & Critical Process Blocklist (`ProcessSafetyPolicy`):** Blocks termination of the monitor itself, kernel PIDs (`0`, `4`), critical Windows processes (`smss`, `csrss`, `wininit`, `services`, `lsass`, `winlogon`, `dwm`, `svchost`, `explorer`, Defender services, etc.), and processes flagged by Win32 `IsProcessCritical()`.
   - **Explicit Confirmation Dialog (`ConfirmTerminateDialog`):** Displays process metadata and warns clearly that termination **can cause unsaved data loss** and that **Windows may deny access** due to privilege or protection boundaries.
   - Gracefully catches and reports `Access Denied` (`Win32Exception` error 5) and `Process Exited` (`InvalidOperationException` / PID-reuse checks).

5. **Read-Only Windows Services Viewer**
   - Inspects Windows services via `System.ServiceProcess.ServiceController` (`Display Name`, `Service Name`, `Status`, `Startup Type`, `Service Type`, `Can Stop`, and service dependencies).
   - Strictly read-only: starting, stopping, pausing, or modifying service configurations is intentionally omitted.

6. **Help & About Tab**
   - Built-in educational documentation explaining Windows process/thread architecture, performance counters vs. `GetSystemTimes`, memory metrics, UAC privilege boundaries, and known limitations.

---

## Project Structure

```text
WindowsSystemMonitor.sln
README.md
report-outline.md
src/WindowsSystemMonitor/
├── WindowsSystemMonitor.csproj          # .NET 8 WinForms project & NuGet references
├── Program.cs                           # Entry point, High-DPI config, UI exception handler
├── Native/
│   └── Win32Native.cs                   # P/Invoke wrappers (kernel32.dll & psapi.dll)
├── Models/
│   ├── SystemSnapshot.cs                # CPU, memory, kernel pool & history models + formatters
│   ├── ProcessEntry.cs                  # Process row & detailed inspection models
│   ├── ServiceEntry.cs                  # Read-only Windows service snapshot model
│   └── ProcessTerminationResult.cs      # Structured outcome enum & feedback record
├── Services/
│   ├── SystemResourceMonitor.cs         # PerformanceCounter + GetSystemTimes/GlobalMemoryStatusEx
│   ├── ProcessSafetyPolicy.cs           # Critical/protected Windows process guardrails
│   ├── ProcessMonitorService.cs         # Async process enumeration, details & safe termination
│   └── WindowsServiceMonitor.cs         # Read-only ServiceController wrapper
└── UI/
    ├── Controls/
    │   ├── BufferedDataGridView.cs      # Double-buffered DataGridView to prevent flicker
    │   └── MetricsHistoryChart.cs       # Custom GDI+ real-time CPU & memory line/area chart
    ├── Dialogs/
    │   └── ConfirmTerminateDialog.cs    # Confirmation dialog with data-loss & access warnings
    └── MainForm.cs                      # Main WinForms dashboard & async refresh coordinator
```

---

## Safety & Privacy Guarantees

- **No Registry Modifications:** Does not write to or alter the Windows Registry.
- **No Shell or PowerShell Commands:** Does not spawn `cmd.exe`, `powershell.exe`, or arbitrary external commands.
- **No Automatic Elevation:** Runs under the current user's security token and never triggers UAC elevation prompts.
- **No Network Activity:** Makes zero network requests; all monitoring remains local.
- **Confirmation Required:** Process termination requires an explicit click inside `ConfirmTerminateDialog` (with `Cancel` focused by default).
- **Read-Only Services:** Service inspection never calls `Start`, `Stop`, `Pause`, `Continue`, or `ExecuteCommand`.

---

## Safe Verification & Test Plan (Run on Windows)

Use only harmless, disposable user applications (such as `notepad.exe`) to test process management:

1. **System Telemetry & Responsiveness**
   - Launch the application as a standard user.
   - Verify CPU% transitions from `"Sampling..."` to a live percentage within ~1 second and that Memory %, Commit Charge, and Uptime populate cleanly.
   - Switch to the **Performance** tab and confirm both history charts update smoothly without UI lag when dragging the window or changing refresh intervals (`1 sec`, `2 sec`, `5 sec`).

2. **Search, Sort & Pause**
   - Type `svchost` in the search box and confirm filtering works; clear search and sort by **CPU %**, **Memory (WS)**, and **PID**.
   - Click **Pause** and verify rows freeze while selection and detail inspection continue to work; click **Resume**.

3. **Protected Process Safeguards**
   - Select `System` (PID 4), `svchost`, or `explorer` in the Processes tab.
   - Verify the protection banner explains why termination is blocked and the **End Process...** button remains disabled.

4. **Safe Process Termination (Happy Path)**
   - Open a fresh instance of **Notepad** (`notepad.exe`) with no important document open.
   - Locate `notepad` in the process list, inspect its details (Executable Path, Working Set, Thread count), and click **End Process...**.
   - Verify the confirmation dialog clearly explains **data loss risk** and **Windows permission denial**, click **Terminate Process**, and confirm Notepad closes and disappears on refresh.

5. **Error Handling — Process Already Exited**
   - Open a new **Notepad** instance, select it in the monitor, click **End Process...** to open the confirmation modal.
   - Before confirming, manually close Notepad (`X` button).
   - Click **Terminate Process** in the dialog and verify the app handles the exited process gracefully (`"Process Already Exited"`) without crashing.

6. **Error Handling — Access Denied (Permission Boundary)**
   - Ensure the monitor is running as a **Standard User** (check the top-right badge: `Privilege: Standard User`).
   - Open an elevated **Notepad** instance as Administrator (right-click Notepad -> *Run as administrator*), select that elevated `notepad` in the monitor, click **End Process...**, and confirm.
   - Verify Windows denies termination and the monitor displays the graceful `"Access Denied by Windows"` message without crashing or attempting elevation.

7. **Read-Only Windows Services**
   - Open the **Services (Read-Only)** tab, filter by `Running` or search `Spooler` / `WinDefend`.
   - Select a service to inspect its startup mode and dependencies, confirming no Start/Stop/Modify buttons exist and restricted services do not crash the UI.

---

## Troubleshooting

- **CPU shows `"Win32 GetSystemTimes (PerformanceCounter unavailable)"`:**
  - Windows Performance Counter libraries may be disabled or out of sync on the host (`lodctr`). The application automatically falls back to native `GetSystemTimes` so CPU monitoring continues accurately.
- **Process Details show `"Access denied"` or `"Unavailable"`:**
  - Normal behavior when running without Administrator privileges; Windows UAC integrity levels and Protected Process Light (PPL) prevent non-elevated callers from opening handles to elevated, `SYSTEM`, or anti-malware processes.
- **Build error: `.NET SDK not found` or missing `net8.0-windows`:**
  - Install the **.NET 8.0 SDK (x64)** on Windows and ensure NuGet can reach `api.nuget.org` on the first `dotnet restore`.
