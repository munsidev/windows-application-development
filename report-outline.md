# Operating Systems Course Project Report Outline
**Project Title:** Windows System Monitor and Process Manager  
**Platform & Stack:** C# / .NET 8 (`net8.0-windows`), Windows Forms, Win32 API (`kernel32.dll`, `psapi.dll`), Windows Service Control Manager (`ServiceController`)

---

## 1. Introduction & Project Objectives
- **Goal:** Design and implement a safe, responsive Windows desktop application demonstrating core Operating Systems concepts—CPU scheduling telemetry, physical/virtual memory accounting, process lifecycle management, OS security boundaries, and Windows service inspection.
- **Design Principles:**
  - Separation of concerns across Native Interop (`Native/`), immutable snapshots (`Models/`), OS telemetry/policy services (`Services/`), and presentation (`UI/`).
  - Asynchronous background polling (`Task.Run`) to keep the WinForms message loop responsive.
  - Strict safety-first constraints: no Registry writes, no arbitrary shell execution, no automatic privilege elevation, no network telemetry, and explicit safeguards around critical OS processes.

---

## 2. Windows Processes & Resource Accounting
- **Executive Process Objects (`EPROCESS`) & Identifiers:**
  - Role of Process IDs (PIDs), Session IDs (Session 0 isolation for system services vs. interactive user sessions), and pseudo-processes (`PID 0` System Idle Process, `PID 4` Windows Kernel System).
- **Threads & Handles:**
  - Threads as the schedulable unit of CPU execution; kernel object handles (files, registry keys, synchronization primitives, events) tracked per process.
- **Process Memory Metrics:**
  - **Working Set (`WorkingSet64`):** Physical RAM pages currently resident and mapped to the process (includes shared DLL pages).
  - **Private Bytes (`PrivateMemorySize64`):** Committed private virtual memory exclusively owned by the process.
  - **Paged vs. Virtual Memory (`PagedMemorySize64`, `VirtualMemorySize64`):** Distinction between committed address space and total reserved virtual address space.
- **Per-Process CPU Utilization:**
  - Computing per-process CPU percentage from `Process.TotalProcessorTime` deltas normalized by wall-clock elapsed time and `Environment.ProcessorCount`, with PID-reuse protection via `(Pid, Name)` keying and negative-delta clamping.
- **Process Responsiveness (`Status`):**
  - Detecting GUI message-pump hangs via `MainWindowHandle` + `Responding` vs. non-GUI background processes and protected processes.

---

## 3. CPU & Memory Monitoring Architecture
- **Dual CPU Telemetry Pipeline (`SystemResourceMonitor.cs`):**
  - **Windows Performance Counters (`System.Diagnostics.PerformanceCounter`):** Querying `"Processor" \ "% Processor Time" \ "_Total"` through the Performance Data Helper (PDH) / registry counter subsystem, including why the first sample returns `0` and must prime the delta.
  - **Win32 `GetSystemTimes` (`kernel32.dll`):** Cumulative 100-nanosecond counters (`lpIdleTime`, `lpKernelTime`, `lpUserTime`), highlighting the Windows kernel convention that `lpKernelTime` includes `lpIdleTime` (`activeKernel = kernelDelta - idleDelta`). Used both for Kernel/User split and as a resilient automatic fallback when performance counters are disabled or corrupted.
- **Physical & Kernel Memory Telemetry:**
  - **Win32 `GlobalMemoryStatusEx` (`kernel32.dll`):** Capturing total physical RAM, available physical RAM, memory load percentage, and pagefile/commit limits via `MEMORYSTATUSEX`.
  - **Win32 `GetPerformanceInfo` (`psapi.dll`):** Retrieving OS page size (`PageSize`), `CommitTotal`, `CommitLimit`, `SystemCache`, `KernelPaged`, `KernelNonpaged`, and system-wide process/thread/handle totals via `PERFORMANCE_INFORMATION`.
- **Rolling Time-Series Visualization:**
  - Bounded 60-sample ring/queue buffer visualized via double-buffered GDI+ rendering (`MetricsHistoryChart.cs`) to avoid third-party UI dependencies.

---

## 4. Windows Services Inspection (Read-Only)
- **Service Control Manager (SCM) Architecture:**
  - Distinction between user interactive applications and long-running background Windows services managed by `services.exe` in Session 0.
- **Read-Only Enumeration (`WindowsServiceMonitor.cs`):**
  - Using `System.ServiceProcess.ServiceController.GetServices()` to gather `ServiceName`, `DisplayName`, `Status` (`Running`, `Stopped`, `Paused`, etc.), `StartType` (`Automatic`, `Manual`, `Disabled`, `Boot`, `System`), `ServiceType` (Own Process, Shared Process, Kernel/File System Driver), and dependency relationships (`ServicesDependedOn`, `DependentServices`).
- **Handle Management & Restricted Services:**
  - Deterministic disposal of all `ServiceController` handles (including dependency arrays) and graceful degradation when SCM denies `QueryServiceConfig` (`StartType`) on protected security services.
- **Safety Enforcement:**
  - Zero control calls (`Start`, `Stop`, `Pause`, `Continue`, `ExecuteCommand`) exist in the codebase.

---

## 5. APIs, Libraries, and Frameworks Used
| Layer | API / Library | Purpose |
| :--- | :--- | :--- |
| UI Framework | `System.Windows.Forms` (.NET 8) | Desktop dashboard, double-buffered grids, GDI+ charts, confirmation dialog |
| Process Management | `System.Diagnostics.Process` | Process snapshot enumeration, memory/CPU times, `Kill()` |
| Performance Counters | `System.Diagnostics.PerformanceCounter` (`8.0.0`) | PDH CPU counter (`Processor\% Processor Time\_Total`) |
| Services | `System.ServiceProcess.ServiceController` (`8.0.0`) | Read-only SCM service enumeration & dependency inspection |
| Win32 Kernel APIs | `kernel32.dll` (P/Invoke) | `GetSystemTimes`, `GlobalMemoryStatusEx`, `OpenProcess`, `QueryFullProcessImageName`, `IsProcessCritical`, `CloseHandle` |
| Win32 PSAPI | `psapi.dll` (P/Invoke) | `GetPerformanceInfo` (commit charge, kernel pools, system counts) |
| Identity Check | `System.Security.Principal.WindowsPrincipal` | Read-only display of Standard User vs. Administrator token |

---

## 6. Security Model, Safety Policy & Process Termination
- **Privilege Boundaries (UAC & PPL):**
  - How Windows Mandatory Integrity Control (MIC), `NT AUTHORITY\SYSTEM`, and Protected Process Light (PPL) block standard-user tokens from reading executable paths (`MainModule`), CPU times, or terminating elevated/protected processes.
  - Use of `PROCESS_QUERY_LIMITED_INFORMATION` (`0x1000`) to safely query executable paths and critical flags without requesting full memory-read rights (`PROCESS_VM_READ`).
- **Two-Layer Termination Guard (`ProcessSafetyPolicy` + `ConfirmTerminateDialog`):**
  1. Policy blocklist for self PID, PID `<= 4`, critical OS components (`csrss`, `lsass`, `services`, `smss`, `wininit`, `winlogon`, `dwm`, `svchost`, `explorer`, Defender), and Win32 `IsProcessCritical() == true`.
  2. Explicit confirmation modal detailing target metadata, unsaved data loss consequences, and the possibility of OS `Access Denied` errors.
  3. Safe error handling for `Win32Exception` (`ERROR_ACCESS_DENIED`), `UnauthorizedAccessException`, and `InvalidOperationException` (process exited or PID reused).

---

## 7. Test Plan & Verification Results
- **Build & Static Verification:**
  - Solution structure, target framework (`net8.0-windows`), NuGet package compatibility, P/Invoke struct layout verification.
  - Note exact build checks run on development host vs. target Windows machine (`dotnet build` / `dotnet run` on Windows 10/11).
- **Functional & Error-Handling Test Cases (Safe Non-Critical Targets):**
  1. Live CPU/memory polling and chart history updates without UI thread blocking.
  2. Process list search, multi-column sorting, Pause/Resume, and selection preservation across refreshes.
  3. On-demand process detail inspection (user app vs. restricted system process).
  4. Policy blocking verification on `System` (PID 4), `svchost`, and `explorer` (`End Process...` disabled).
  5. Safe termination of disposable `notepad.exe` after confirmation dialog.
  6. Graceful `Process Exited` handling when closing `notepad.exe` before confirming termination.
  7. Graceful `Access Denied` handling when attempting to terminate an elevated `notepad.exe` from a standard-user session.
  8. Read-only service filtering and dependency inspection in the Services tab.

---

## 8. Limitations & Future Work
- **First-Sample Baseline Delay:** Delta-based CPU metrics (`GetSystemTimes`, `PerformanceCounter`, and per-process `TotalProcessorTime`) require two samples; the first sample displays `"Sampling..."` or `"—"` until the follow-up tick (~450 ms after launch).
- **Standard-User Visibility Limits:** Without elevation, protected/elevated processes show `"Access denied"` for executable paths, start times, or CPU counters—an expected security feature of Windows rather than an application defect.
- **Instantaneous Process Spikes:** Very short-lived child processes that spawn and exit between polling intervals are not captured without Event Tracing for Windows (ETW) kernel process creation hooks.
- **Future Enhancements:** Optional ETW process-start/exit event stream, per-core CPU breakdown via `NtQuerySystemInformation`, and CSV/JSON snapshot export (local file only).
