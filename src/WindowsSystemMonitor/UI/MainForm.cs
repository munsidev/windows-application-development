using System.ComponentModel;
using System.Security.Principal;
using WindowsSystemMonitor.Models;
using WindowsSystemMonitor.Services;
using WindowsSystemMonitor.UI.Controls;
using WindowsSystemMonitor.UI.Dialogs;

namespace WindowsSystemMonitor.UI;

/// <summary>
/// Primary Windows Forms dashboard for monitoring CPU, memory, processes, and read-only Windows services.
/// All system queries run off the UI thread so the interface remains responsive during sampling.
/// </summary>
public sealed class MainForm : Form
{
    private readonly SystemResourceMonitor _resourceMonitor = new();
    private readonly ProcessMonitorService _processService = new();
    private readonly WindowsServiceMonitor _serviceMonitor = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new();
    private readonly CancellationTokenSource _lifecycleCts = new();

    private CancellationTokenSource? _detailCts;
    private IReadOnlyList<ProcessEntry> _allProcesses = Array.Empty<ProcessEntry>();
    private IReadOnlyList<ServiceEntry> _allServices = Array.Empty<ServiceEntry>();

    private ProcessSortColumn _sortColumn = ProcessSortColumn.CpuPercent;
    private SortOrder _sortDirection = SortOrder.Descending;

    private int? _selectedPid;
    private string? _selectedServiceName;
    private bool _isRefreshing;
    private bool _isPaused;
    private bool _isUpdatingProcessGrid;
    private bool _isUpdatingServiceGrid;
    private int _tickCounter;

    // Header & KPI labels
    private Label _privilegeBadgeLabel = null!;
    private Label _cpuKpiValueLabel = null!;
    private Label _cpuKpiSubLabel = null!;
    private ProgressBar _cpuProgressBar = null!;
    private Label _memKpiValueLabel = null!;
    private Label _memKpiSubLabel = null!;
    private ProgressBar _memProgressBar = null!;
    private Label _commitKpiValueLabel = null!;
    private Label _commitKpiSubLabel = null!;
    private Label _sysKpiValueLabel = null!;
    private Label _sysKpiSubLabel = null!;

    // Toolbar controls
    private TextBox _searchBox = null!;
    private ComboBox _intervalCombo = null!;
    private Button _pauseResumeButton = null!;
    private Button _refreshNowButton = null!;
    private Label _toolbarSummaryLabel = null!;

    // Tabs and SplitContainers
    private TabControl _tabControl = null!;
    private SplitContainer _processSplit = null!;
    private SplitContainer _serviceSplit = null!;

    // Processes tab
    private BufferedDataGridView _processGrid = null!;
    private Label _procHeaderLabel = null!;
    private Label _procProtectionBanner = null!;
    private TableLayoutPanel _procDetailsTable = null!;
    private readonly Dictionary<string, Label> _detailValueLabels = new();
    private Button _endProcessButton = null!;
    private Label _endProcessHintLabel = null!;

    // Performance tab
    private MetricsHistoryChart _cpuHistoryChart = null!;
    private MetricsHistoryChart _memHistoryChart = null!;
    private readonly Dictionary<string, Label> _perfValueLabels = new();
    private Label _perfSourceNoteLabel = null!;

    // Services tab
    private BufferedDataGridView _serviceGrid = null!;
    private ComboBox _serviceStatusFilter = null!;
    private Label _serviceDetailHeader = null!;
    private TextBox _serviceDetailsBox = null!;
    private Label _serviceErrorBanner = null!;

    // Status strip
    private ToolStripStatusLabel _statusMainLabel = null!;
    private ToolStripStatusLabel _statusRightLabel = null!;

    public MainForm()
    {
        Text = "Windows System Monitor & Process Manager";
        MinimumSize = new Size(1060, 680);
        Size = new Size(1320, 820);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(245, 247, 250);
        Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        AutoScaleMode = AutoScaleMode.Font;

        InitializeLayout();

        _refreshTimer.Interval = 2000;
        _refreshTimer.Tick += async (_, _) => await RefreshDataAsync(includeServices: false);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        // Configure SplitContainer distances after layout dimensions are finalized to avoid WinForms bounds errors.
        ApplySafeSplitterDistance(_processSplit, (int)(_processSplit.Width * 0.64), 480, 320);
        ApplySafeSplitterDistance(_serviceSplit, (int)(_serviceSplit.Width * 0.65), 480, 300);

        _refreshTimer.Start();
        _ = RunInitialStartupSamplingAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _refreshTimer.Stop();
        _lifecycleCts.Cancel();
        _detailCts?.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Dispose();
            _lifecycleCts.Dispose();
            _detailCts?.Dispose();
            _resourceMonitor.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task RunInitialStartupSamplingAsync()
    {
        await RefreshDataAsync(includeServices: true);

        // Perform a quick follow-up sample so CPU delta baselines populate within ~500 ms.
        try
        {
            await Task.Delay(450, _lifecycleCts.Token);
            if (!IsDisposed && !_lifecycleCts.IsCancellationRequested)
            {
                await RefreshDataAsync(includeServices: false);
            }
        }
        catch (OperationCanceledException)
        {
            // Application closing.
        }
    }

    private void InitializeLayout()
    {
        Panel headerPanel = BuildHeaderPanel();
        Panel kpiPanel = BuildKpiStrip();
        Panel toolbarPanel = BuildToolbarPanel();
        _tabControl = BuildMainTabs();
        StatusStrip statusStrip = BuildStatusStrip();

        // WinForms docks in reverse order of Controls.Add for Top-docked panels, or Fill last.
        Controls.Add(_tabControl);
        Controls.Add(toolbarPanel);
        Controls.Add(kpiPanel);
        Controls.Add(headerPanel);
        Controls.Add(statusStrip);
    }

    private Panel BuildHeaderPanel()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = Color.FromArgb(20, 30, 48),
            Padding = new Padding(16, 8, 16, 8)
        };

        var titleLabel = new Label
        {
            Text = "Windows System Monitor & Process Manager",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 13F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(16, 7)
        };

        var subLabel = new Label
        {
            Text = $"OS: {Environment.OSVersion.VersionString}  |  Machine: {Environment.MachineName}  |  Local Read-Only Telemetry",
            ForeColor = Color.FromArgb(180, 196, 220),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            AutoSize = true,
            Location = new Point(18, 30)
        };

        bool isAdmin = IsRunningAsAdministrator();
        _privilegeBadgeLabel = new Label
        {
            Text = isAdmin ? "Privilege: Administrator" : "Privilege: Standard User",
            BackColor = isAdmin ? Color.FromArgb(146, 64, 14) : Color.FromArgb(30, 64, 175),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4),
            Location = new Point(panel.Width - 200, 14)
        };
        panel.Resize += (_, _) =>
        {
            _privilegeBadgeLabel.Left = panel.ClientSize.Width - _privilegeBadgeLabel.Width - 16;
        };

        panel.Controls.AddRange([titleLabel, subLabel, _privilegeBadgeLabel]);
        return panel;
    }

    private Panel BuildKpiStrip()
    {
        var wrapper = new Panel
        {
            Dock = DockStyle.Top,
            Height = 96,
            Padding = new Padding(12, 10, 12, 6),
            BackColor = Color.FromArgb(245, 247, 250)
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0)
        };
        for (int i = 0; i < 4; i++)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        table.Controls.Add(CreateMeterCard("CPU UTILIZATION", Color.FromArgb(37, 99, 235),
            out _cpuKpiValueLabel, out _cpuKpiSubLabel, out _cpuProgressBar), 0, 0);
        table.Controls.Add(CreateMeterCard("PHYSICAL MEMORY", Color.FromArgb(5, 150, 105),
            out _memKpiValueLabel, out _memKpiSubLabel, out _memProgressBar), 1, 0);
        table.Controls.Add(CreateTextCard("COMMIT & KERNEL POOLS",
            out _commitKpiValueLabel, out _commitKpiSubLabel), 2, 0);
        table.Controls.Add(CreateTextCard("SYSTEM & UPTIME",
            out _sysKpiValueLabel, out _sysKpiSubLabel), 3, 0);

        wrapper.Controls.Add(table);
        return wrapper;
    }

    private static Panel CreateMeterCard(
        string heading,
        Color accentColor,
        out Label valueLabel,
        out Label subLabel,
        out ProgressBar progressBar)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Margin = new Padding(4, 0, 4, 0),
            Padding = new Padding(0),
            BorderStyle = BorderStyle.FixedSingle
        };

        var accent = new Panel
        {
            Dock = DockStyle.Left,
            Width = 4,
            BackColor = accentColor
        };

        var head = new Label
        {
            Text = heading,
            Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(14, 6),
            AutoSize = true
        };

        var val = new Label
        {
            Text = "Sampling...",
            Font = new Font("Segoe UI", 14F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(12, 22),
            Size = new Size(190, 26)
        };

        var bar = new ProgressBar
        {
            Location = new Point(14, 50),
            Size = new Size(160, 7),
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Continuous
        };

        var sub = new Label
        {
            Text = "Waiting for telemetry...",
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            ForeColor = Color.FromArgb(71, 85, 105),
            Location = new Point(14, 60),
            Size = new Size(160, 16),
            AutoEllipsis = true
        };

        card.Resize += (_, _) =>
        {
            int contentWidth = Math.Max(80, card.ClientSize.Width - 26);
            bar.Width = contentWidth;
            sub.Width = contentWidth;
            val.Width = contentWidth;
        };

        valueLabel = val;
        progressBar = bar;
        subLabel = sub;
        card.Controls.AddRange([sub, bar, val, head, accent]);
        return card;
    }

    private static Panel CreateTextCard(string heading, out Label valueLabel, out Label subLabel)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            Margin = new Padding(4, 0, 4, 0),
            Padding = new Padding(0),
            BorderStyle = BorderStyle.FixedSingle
        };

        var head = new Label
        {
            Text = heading,
            Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(10, 6),
            AutoSize = true
        };

        var val = new Label
        {
            Text = "Sampling...",
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(10, 24),
            Size = new Size(170, 24),
            AutoEllipsis = true
        };

        var sub = new Label
        {
            Text = "Collecting kernel metrics...",
            Font = new Font("Segoe UI", 8F, FontStyle.Regular),
            ForeColor = Color.FromArgb(71, 85, 105),
            Location = new Point(10, 52),
            Size = new Size(170, 24),
            AutoEllipsis = true
        };

        card.Resize += (_, _) =>
        {
            int contentWidth = Math.Max(80, card.ClientSize.Width - 20);
            val.Width = contentWidth;
            sub.Width = contentWidth;
        };

        valueLabel = val;
        subLabel = sub;
        card.Controls.AddRange([sub, val, head]);
        return card;
    }

    private Panel BuildToolbarPanel()
    {
        var toolbar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(14, 6, 14, 6),
            BackColor = Color.FromArgb(245, 247, 250)
        };

        var searchLabel = new Label
        {
            Text = "Search:",
            AutoSize = true,
            Location = new Point(14, 12),
            ForeColor = Color.FromArgb(51, 65, 85)
        };

        _searchBox = new TextBox
        {
            Location = new Point(70, 9),
            Size = new Size(280, 24),
            PlaceholderText = "Filter by name, PID, or status..."
        };
        _searchBox.TextChanged += (_, _) =>
        {
            ApplyProcessFilterAndSort();
            ApplyServiceFilter();
        };

        var clearSearchBtn = new Button
        {
            Text = "Clear",
            Location = new Point(356, 8),
            Size = new Size(56, 26),
            FlatStyle = FlatStyle.System
        };
        clearSearchBtn.Click += (_, _) => _searchBox.Clear();

        var intervalLabel = new Label
        {
            Text = "Refresh:",
            AutoSize = true,
            Location = new Point(428, 12),
            ForeColor = Color.FromArgb(51, 65, 85)
        };

        _intervalCombo = new ComboBox
        {
            Location = new Point(486, 8),
            Size = new Size(88, 25),
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _intervalCombo.Items.AddRange(["1 sec", "2 sec", "5 sec"]);
        _intervalCombo.SelectedIndex = 1;
        _intervalCombo.SelectedIndexChanged += (_, _) =>
        {
            _refreshTimer.Interval = _intervalCombo.SelectedIndex switch
            {
                0 => 1000,
                2 => 5000,
                _ => 2000
            };
        };

        _pauseResumeButton = new Button
        {
            Text = "Pause",
            Location = new Point(584, 8),
            Size = new Size(80, 26)
        };
        _pauseResumeButton.Click += (_, _) => TogglePause();

        _refreshNowButton = new Button
        {
            Text = "Refresh Now",
            Location = new Point(670, 8),
            Size = new Size(98, 26)
        };
        _refreshNowButton.Click += async (_, _) => await RefreshDataAsync(includeServices: true);

        _toolbarSummaryLabel = new Label
        {
            Text = "Initializing...",
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleRight,
            Location = new Point(778, 11),
            Size = new Size(320, 20),
            AutoEllipsis = true
        };
        toolbar.Resize += (_, _) =>
        {
            _toolbarSummaryLabel.Width = Math.Max(120, toolbar.ClientSize.Width - 792);
        };

        toolbar.Controls.AddRange([
            searchLabel, _searchBox, clearSearchBtn,
            intervalLabel, _intervalCombo, _pauseResumeButton, _refreshNowButton,
            _toolbarSummaryLabel
        ]);
        return toolbar;
    }

    private TabControl BuildMainTabs()
    {
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(12, 6)
        };

        var processesTab = new TabPage("Processes") { BackColor = Color.FromArgb(245, 247, 250), Padding = new Padding(8) };
        BuildProcessesTab(processesTab);

        var performanceTab = new TabPage("Performance") { BackColor = Color.FromArgb(245, 247, 250), Padding = new Padding(10) };
        BuildPerformanceTab(performanceTab);

        var servicesTab = new TabPage("Services (Read-Only)") { BackColor = Color.FromArgb(245, 247, 250), Padding = new Padding(8) };
        BuildServicesTab(servicesTab);

        var helpTab = new TabPage("Help & About") { BackColor = Color.White, Padding = new Padding(12) };
        BuildHelpTab(helpTab);

        tabs.TabPages.AddRange([processesTab, performanceTab, servicesTab, helpTab]);
        tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (tabs.SelectedIndex == 2 && _allServices.Count == 0)
            {
                await RefreshDataAsync(includeServices: true);
            }
        };

        return tabs;
    }

    private void BuildProcessesTab(TabPage tab)
    {
        _processSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            BackColor = Color.FromArgb(226, 232, 240)
        };

        _processGrid = new BufferedDataGridView { Dock = DockStyle.Fill };
        _processGrid.Columns.AddRange([
            CreateColumn("Name", "Process Name", 190, DataGridViewContentAlignment.MiddleLeft, DataGridViewAutoSizeColumnMode.Fill),
            CreateColumn("Pid", "PID", 70, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("Status", "Status", 135, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("Cpu", "CPU %", 75, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("WorkingSet", "Memory (WS)", 105, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("PrivateMem", "Private Bytes", 105, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("Threads", "Threads", 72, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("Session", "Session", 68, DataGridViewContentAlignment.MiddleRight)
        ]);
        _processGrid.ColumnHeaderMouseClick += ProcessGrid_ColumnHeaderMouseClick;
        _processGrid.SelectionChanged += async (_, _) => await HandleProcessSelectionChangedAsync();

        var gridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Color.FromArgb(215, 222, 232) };
        gridHost.Controls.Add(_processGrid);
        _processSplit.Panel1.Controls.Add(gridHost);

        // Right-hand Process Details & Termination Panel
        var detailContainer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(12)
        };

        _procHeaderLabel = new Label
        {
            Text = "Select a process to inspect details",
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Dock = DockStyle.Top,
            Height = 28,
            AutoEllipsis = true
        };

        _procProtectionBanner = new Label
        {
            Text = "Protection status will appear here when a process is selected.",
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(51, 65, 85),
            Padding = new Padding(8, 6, 8, 6),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular)
        };

        var detailScroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(0, 8, 0, 8)
        };

        _procDetailsTable = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 0,
            Padding = new Padding(0)
        };
        _procDetailsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        _procDetailsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        string[] detailKeys =
        [
            "PID", "Status", "Session ID", "Executable Path", "Window Title",
            "Start Time", "CPU %", "Total CPU Time", "User / Kernel CPU",
            "Working Set", "Peak Working Set", "Private Bytes", "Paged / Virtual",
            "Threads / Handles", "Priority", "Access Notes"
        ];
        foreach (string key in detailKeys)
        {
            AddKeyValueRow(_procDetailsTable, key, _detailValueLabels);
        }

        detailScroll.Resize += (_, _) =>
        {
            int maxWidth = Math.Max(140, detailScroll.ClientSize.Width - 155);
            foreach (Label lbl in _detailValueLabels.Values)
            {
                lbl.MaximumSize = new Size(maxWidth, 0);
            }
        };

        detailScroll.Controls.Add(_procDetailsTable);

        var actionPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 76,
            Padding = new Padding(0, 8, 0, 0),
            BackColor = Color.White
        };

        _endProcessHintLabel = new Label
        {
            Text = "Select a non-protected user process to enable termination.",
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Dock = DockStyle.Top,
            Height = 34
        };

        _endProcessButton = new Button
        {
            Text = "End Process...",
            Enabled = false,
            Dock = DockStyle.Bottom,
            Height = 34,
            BackColor = Color.FromArgb(185, 28, 28),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold)
        };
        _endProcessButton.FlatAppearance.BorderSize = 0;
        _endProcessButton.Click += async (_, _) => await RequestTerminateSelectedProcessAsync();

        actionPanel.Controls.AddRange([_endProcessHintLabel, _endProcessButton]);

        detailContainer.Controls.Add(detailScroll);
        detailContainer.Controls.Add(actionPanel);
        detailContainer.Controls.Add(_procProtectionBanner);
        detailContainer.Controls.Add(_procHeaderLabel);

        _processSplit.Panel2.Controls.Add(detailContainer);
        tab.Controls.Add(_processSplit);
    }

    private void BuildPerformanceTab(TabPage tab)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 2
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

        _cpuHistoryChart = new MetricsHistoryChart { Dock = DockStyle.Fill, Margin = new Padding(4) };
        _cpuHistoryChart.Configure(
            "CPU Utilization History (%)",
            "Total CPU",
            Color.FromArgb(37, 99, 235),
            "Kernel",
            Color.FromArgb(220, 38, 38));

        _memHistoryChart = new MetricsHistoryChart { Dock = DockStyle.Fill, Margin = new Padding(4) };
        _memHistoryChart.Configure(
            "Physical Memory Utilization History (%)",
            "RAM In Use",
            Color.FromArgb(5, 150, 105));

        layout.Controls.Add(_cpuHistoryChart, 0, 0);
        layout.Controls.Add(_memHistoryChart, 1, 0);

        Panel cpuDetailCard = BuildPerfDetailCard(
            "CPU & Kernel Execution Details",
            ["Total CPU", "Kernel Time", "User Time", "Logical Processors", "System Processes", "System Threads", "System Handles", "System Uptime"],
            out var cpuLabels);

        Panel memDetailCard = BuildPerfDetailCard(
            "Physical, Commit & Kernel Pool Memory",
            ["Total Physical RAM", "Available Physical RAM", "In Use Physical RAM", "Commit Charge", "System Cache", "Kernel Paged Pool", "Kernel Nonpaged Pool", "OS Memory Page Size"],
            out var memLabels);

        foreach (var kv in cpuLabels) _perfValueLabels[kv.Key] = kv.Value;
        foreach (var kv in memLabels) _perfValueLabels[kv.Key] = kv.Value;

        layout.Controls.Add(cpuDetailCard, 0, 1);
        layout.Controls.Add(memDetailCard, 1, 1);

        _perfSourceNoteLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "Telemetry Source: Initializing...",
            ForeColor = Color.FromArgb(71, 85, 105),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(6, 0, 0, 0)
        };
        layout.SetColumnSpan(_perfSourceNoteLabel, 2);
        layout.Controls.Add(_perfSourceNoteLabel, 0, 2);

        tab.Controls.Add(layout);
    }

    private static Panel BuildPerfDetailCard(
        string heading,
        string[] keys,
        out Dictionary<string, Label> labels)
    {
        labels = new Dictionary<string, Label>();
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(4),
            Padding = new Padding(12)
        };

        var title = new Label
        {
            Text = heading,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Dock = DockStyle.Top,
            Height = 26
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 0,
            AutoScroll = true
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        foreach (string key in keys)
        {
            AddKeyValueRow(table, key, labels);
        }

        card.Controls.Add(table);
        card.Controls.Add(title);
        return card;
    }

    private void BuildServicesTab(TabPage tab)
    {
        var bannerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 38,
            BackColor = Color.FromArgb(239, 246, 255),
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 6, 10, 6)
        };

        var bannerLabel = new Label
        {
            Text = "Read-Only Windows Services View — Service Control Manager (SCM) status only. Starting, stopping, or reconfiguring services is disabled.",
            ForeColor = Color.FromArgb(30, 64, 175),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Location = new Point(10, 9),
            Size = new Size(400, 20),
            AutoEllipsis = true
        };

        var filterLabel = new Label
        {
            Text = "Status:",
            AutoSize = true,
            Location = new Point(bannerPanel.Width - 195, 10),
            ForeColor = Color.FromArgb(30, 64, 175)
        };

        _serviceStatusFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 120,
            Location = new Point(bannerPanel.Width - 135, 6)
        };
        _serviceStatusFilter.Items.AddRange(["All", "Running", "Stopped", "Paused"]);
        _serviceStatusFilter.SelectedIndex = 0;
        _serviceStatusFilter.SelectedIndexChanged += (_, _) => ApplyServiceFilter();

        bannerPanel.Resize += (_, _) =>
        {
            _serviceStatusFilter.Left = bannerPanel.ClientSize.Width - _serviceStatusFilter.Width - 10;
            filterLabel.Left = _serviceStatusFilter.Left - filterLabel.Width - 6;
            bannerLabel.Width = Math.Max(200, filterLabel.Left - 20);
        };
        bannerPanel.Controls.AddRange([bannerLabel, filterLabel, _serviceStatusFilter]);

        _serviceErrorBanner = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Visible = false,
            BackColor = Color.FromArgb(254, 242, 242),
            ForeColor = Color.FromArgb(153, 27, 27),
            Padding = new Padding(10, 4, 10, 4)
        };

        _serviceSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 6,
            BackColor = Color.FromArgb(226, 232, 240)
        };

        _serviceGrid = new BufferedDataGridView { Dock = DockStyle.Fill };
        _serviceGrid.Columns.AddRange([
            CreateColumn("DisplayName", "Display Name", 240, DataGridViewContentAlignment.MiddleLeft, DataGridViewAutoSizeColumnMode.Fill),
            CreateColumn("ServiceName", "Service Name", 150, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("Status", "Status", 95, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("StartupType", "Startup Type", 105, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("ServiceType", "Type", 130, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("CanStop", "Can Stop", 76, DataGridViewContentAlignment.MiddleCenter)
        ]);
        _serviceGrid.SelectionChanged += (_, _) => UpdateSelectedServiceDetails();

        var serviceGridHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), BackColor = Color.FromArgb(215, 222, 232) };
        serviceGridHost.Controls.Add(_serviceGrid);
        _serviceSplit.Panel1.Controls.Add(serviceGridHost);

        var serviceDetailCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(12)
        };

        _serviceDetailHeader = new Label
        {
            Text = "Select a service to view read-only details",
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Dock = DockStyle.Top,
            Height = 28,
            AutoEllipsis = true
        };

        _serviceDetailsBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            Text = "Choose a Windows service from the list to inspect its status, startup mode, and service dependency graph."
        };

        serviceDetailCard.Controls.Add(_serviceDetailsBox);
        serviceDetailCard.Controls.Add(_serviceDetailHeader);
        _serviceSplit.Panel2.Controls.Add(serviceDetailCard);

        tab.Controls.Add(_serviceSplit);
        tab.Controls.Add(_serviceErrorBanner);
        tab.Controls.Add(bannerPanel);
    }

    private static void BuildHelpTab(TabPage tab)
    {
        var box = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            DetectUrls = false,
            Padding = new Padding(16)
        };

        box.Text =
            "WINDOWS SYSTEM MONITOR & PROCESS MANAGER — OPERATING SYSTEMS COURSE GUIDE\n" +
            "============================================================================\n\n" +
            "1. WINDOWS PROCESS & MEMORY MODEL\n" +
            "• Process & PID: Every running Windows program is managed as an Executive Process object (EPROCESS) identified by a Process ID (PID). PID 0 (System Idle Process) and PID 4 (Windows Kernel System) are kernel abstractions, not normal user executables.\n" +
            "• Working Set vs. Private Bytes: Working Set is the physical RAM currently mapped into the process address space (some pages may be shared DLLs). Private Bytes represents committed virtual memory exclusive to that process.\n" +
            "• Handles & Threads: Windows isolates kernel resources (files, events, registry keys, mutexes) behind an integer Handle table per process, while scheduling CPU execution at the Thread level.\n\n" +
            "2. CPU & MEMORY TELEMETRY APIS DEMONSTRATED\n" +
            "• Performance Counters (PDH): Uses System.Diagnostics.PerformanceCounter ('Processor' \\ '% Processor Time' \\ '_Total') when enabled on the system. Because PDH counters measure rates over time, the first sample primes the baseline.\n" +
            "• Win32 GetSystemTimes (kernel32.dll): Measures cumulative 100-nanosecond Idle, Kernel, and User CPU ticks across all logical processors. In Windows, lpKernelTime includes lpIdleTime, so active kernel CPU is computed as (KernelDelta - IdleDelta). Used both for Kernel/User breakdown and as an automatic fallback if Performance Counters are unavailable.\n" +
            "• Win32 GlobalMemoryStatusEx & GetPerformanceInfo (psapi.dll): Reports installed physical RAM, available RAM, total commit charge vs. commit limit, system file cache, and kernel paged/nonpaged pool usage.\n\n" +
            "3. PROCESS PERMISSIONS & SAFE TERMINATION\n" +
            "• Protected & Critical Processes: Core Windows processes (e.g., Idle, System, Registry, smss, csrss, wininit, services, lsass, winlogon, dwm, svchost, explorer, Defender PPL services) and any process flagged by Win32 IsProcessCritical() are blocked from termination by policy.\n" +
            "• Access Boundaries (UAC / Integrity Levels): Under a standard user token, Windows isolates processes running as Administrator, NT AUTHORITY\\SYSTEM, or Protected Process Light (PPL). Querying executable paths or CPU time on those processes may show 'Access denied' or 'Unavailable', and attempting termination returns ERROR_ACCESS_DENIED.\n" +
            "• Data Loss Risk: Process termination calls TerminateProcess (Process.Kill) without giving the target process an opportunity to save open documents or flush I/O.\n\n" +
            "4. READ-ONLY WINDOWS SERVICES (SCM)\n" +
            "• Uses System.ServiceProcess.ServiceController to query the Windows Service Control Manager (SCM) for service names, status, startup modes, and dependency graphs.\n" +
            "• Strictly read-only: this tool never starts, stops, pauses, or modifies any Windows service.\n\n" +
            "5. SAFETY & PRIVACY GUARANTEES\n" +
            "• No Windows Registry modifications.\n" +
            "• No arbitrary shell or PowerShell commands executed.\n" +
            "• No automatic privilege elevation (UAC bypass or elevation prompts).\n" +
            "• No network communication — all telemetry stays local to this desktop session.";

        tab.Controls.Add(box);
    }

    private StatusStrip BuildStatusStrip()
    {
        var strip = new StatusStrip { BackColor = Color.FromArgb(241, 245, 249) };
        _statusMainLabel = new ToolStripStatusLabel("Ready — collecting local Windows telemetry...")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _statusRightLabel = new ToolStripStatusLabel("Local Only | Read-Only Services | Safe Termination Policy Active")
        {
            ForeColor = Color.FromArgb(71, 85, 105)
        };
        strip.Items.AddRange([_statusMainLabel, _statusRightLabel]);
        return strip;
    }

    private async Task RefreshDataAsync(bool includeServices)
    {
        if (_isRefreshing || IsDisposed || _lifecycleCts.IsCancellationRequested)
        {
            return;
        }

        if (_isPaused && !includeServices)
        {
            return;
        }

        _isRefreshing = true;
        _tickCounter++;
        bool shouldRefreshServices = includeServices || (_tabControl.SelectedIndex == 2 && _tickCounter % 5 == 0);

        try
        {
            CancellationToken ct = _lifecycleCts.Token;

            Task<SystemSnapshot> sysTask = Task.Run(() => _resourceMonitor.CaptureSnapshot(), ct);
            Task<IReadOnlyList<ProcessEntry>> procTask = _processService.GetProcessesAsync(ct);
            Task<(IReadOnlyList<ServiceEntry> Services, string? ErrorNote)>? svcTask =
                shouldRefreshServices ? _serviceMonitor.GetServicesAsync(ct) : null;

            Task[] pendingTasks = svcTask is null
                ? [sysTask, procTask]
                : [sysTask, procTask, svcTask];
            await Task.WhenAll(pendingTasks);

            if (IsDisposed || Disposing || ct.IsCancellationRequested)
            {
                return;
            }

            SystemSnapshot snapshot = await sysTask;
            _allProcesses = await procTask;
            IReadOnlyList<MetricHistoryPoint> history = _resourceMonitor.GetHistorySnapshot();

            UpdateSystemOverviewUi(snapshot, history);
            ApplyProcessFilterAndSort();

            if (svcTask is not null)
            {
                (IReadOnlyList<ServiceEntry> services, string? svcError) = await svcTask;
                _allServices = services;
                _serviceErrorBanner.Visible = !string.IsNullOrEmpty(svcError);
                _serviceErrorBanner.Text = svcError ?? string.Empty;
                ApplyServiceFilter();
            }

            if (_selectedPid.HasValue)
            {
                ProcessEntry? selectedEntry = _allProcesses.FirstOrDefault(p => p.Pid == _selectedPid.Value);
                if (selectedEntry is not null)
                {
                    _ = LoadProcessDetailsAsync(selectedEntry.Pid, selectedEntry.CpuPercent);
                }
                else
                {
                    ShowProcessExitedInDetails(_selectedPid.Value);
                }
            }

            _toolbarSummaryLabel.Text =
                $"{_allProcesses.Count} processes  |  {_allServices.Count} services  |  Updated {snapshot.CapturedAtLocal:HH:mm:ss}";

            _statusMainLabel.Text = string.IsNullOrEmpty(snapshot.WarningNote)
                ? $"Last refresh succeeded at {snapshot.CapturedAtLocal:HH:mm:ss} ({snapshot.CpuTelemetrySource})"
                : $"Active with fallback notes: {snapshot.WarningNote}";
        }
        catch (OperationCanceledException)
        {
            // Shutdown or cancellation in progress.
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _statusMainLabel.Text = $"Refresh warning: {ex.Message}";
            }
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void UpdateSystemOverviewUi(SystemSnapshot s, IReadOnlyList<MetricHistoryPoint> history)
    {
        if (s.CpuTotalPercent.HasValue)
        {
            _cpuKpiValueLabel.Text = $"{s.CpuTotalPercent.Value:0.0}%";
            _cpuProgressBar.Value = Math.Clamp((int)Math.Round(s.CpuTotalPercent.Value), 0, 100);
            _cpuKpiSubLabel.Text = s.CpuKernelPercent.HasValue && s.CpuUserPercent.HasValue
                ? $"Kernel: {s.CpuKernelPercent.Value:0.0}% | User: {s.CpuUserPercent.Value:0.0}%"
                : s.CpuTelemetrySource;
        }
        else
        {
            _cpuKpiValueLabel.Text = "Sampling...";
            _cpuKpiSubLabel.Text = s.CpuTelemetrySource;
        }

        if (s.MemoryUsagePercent.HasValue && s.TotalPhysicalBytes.HasValue && s.UsedPhysicalBytes.HasValue)
        {
            _memKpiValueLabel.Text = $"{s.MemoryUsagePercent.Value:0.0}%";
            _memProgressBar.Value = Math.Clamp((int)Math.Round(s.MemoryUsagePercent.Value), 0, 100);
            _memKpiSubLabel.Text =
                $"{MetricFormatter.FormatBytes(s.UsedPhysicalBytes)} / {MetricFormatter.FormatBytes(s.TotalPhysicalBytes)} " +
                $"(Free: {MetricFormatter.FormatBytes(s.AvailablePhysicalBytes)})";
        }
        else
        {
            _memKpiValueLabel.Text = "Unavailable";
            _memKpiSubLabel.Text = "Physical memory counters unavailable";
        }

        _commitKpiValueLabel.Text = s.CommitTotalBytes.HasValue && s.CommitLimitBytes.HasValue
            ? $"{MetricFormatter.FormatBytes(s.CommitTotalBytes)} / {MetricFormatter.FormatBytes(s.CommitLimitBytes)}"
            : "Unavailable";
        _commitKpiSubLabel.Text = s.KernelPagedBytes.HasValue
            ? $"Paged: {MetricFormatter.FormatBytes(s.KernelPagedBytes)} | Nonpaged: {MetricFormatter.FormatBytes(s.KernelNonpagedBytes)}"
            : "Kernel pool metrics unavailable";

        uint procDisplay = s.SystemProcessCount ?? (uint)_allProcesses.Count;
        _sysKpiValueLabel.Text = $"{procDisplay} Processes  |  {s.LogicalProcessorCount} Cores";
        _sysKpiSubLabel.Text = s.SystemThreadCount.HasValue && s.SystemHandleCount.HasValue
            ? $"Threads: {s.SystemThreadCount.Value:N0} | Handles: {s.SystemHandleCount.Value:N0} | Up: {MetricFormatter.FormatTimeSpan(s.SystemUptime)}"
            : $"Uptime: {MetricFormatter.FormatTimeSpan(s.SystemUptime)}";

        // Update Performance tab charts and detail table
        double[]? kernelSeries = history.Any(h => h.CpuKernelPercent.HasValue)
            ? history.Select(h => h.CpuKernelPercent ?? 0.0).ToArray()
            : null;
        _cpuHistoryChart.UpdateValues(
            history.Select(h => h.CpuPercent).ToArray(),
            kernelSeries);
        _memHistoryChart.UpdateValues(history.Select(h => h.MemoryPercent).ToArray());

        SetPerfLabel("Total CPU", s.CpuTotalPercent.HasValue ? $"{s.CpuTotalPercent.Value:0.0}%" : "Sampling...");
        SetPerfLabel("Kernel Time", s.CpuKernelPercent.HasValue ? $"{s.CpuKernelPercent.Value:0.0}%" : "Unavailable");
        SetPerfLabel("User Time", s.CpuUserPercent.HasValue ? $"{s.CpuUserPercent.Value:0.0}%" : "Unavailable");
        SetPerfLabel("Logical Processors", s.LogicalProcessorCount.ToString());
        SetPerfLabel("System Processes", s.SystemProcessCount?.ToString("N0") ?? _allProcesses.Count.ToString("N0"));
        SetPerfLabel("System Threads", s.SystemThreadCount?.ToString("N0") ?? "Unavailable");
        SetPerfLabel("System Handles", s.SystemHandleCount?.ToString("N0") ?? "Unavailable");
        SetPerfLabel("System Uptime", MetricFormatter.FormatTimeSpan(s.SystemUptime));

        SetPerfLabel("Total Physical RAM", MetricFormatter.FormatBytes(s.TotalPhysicalBytes));
        SetPerfLabel("Available Physical RAM", MetricFormatter.FormatBytes(s.AvailablePhysicalBytes));
        SetPerfLabel("In Use Physical RAM", MetricFormatter.FormatBytes(s.UsedPhysicalBytes));
        SetPerfLabel("Commit Charge", s.CommitTotalBytes.HasValue && s.CommitLimitBytes.HasValue
            ? $"{MetricFormatter.FormatBytes(s.CommitTotalBytes)} / {MetricFormatter.FormatBytes(s.CommitLimitBytes)}"
            : "Unavailable");
        SetPerfLabel("System Cache", MetricFormatter.FormatBytes(s.SystemCacheBytes));
        SetPerfLabel("Kernel Paged Pool", MetricFormatter.FormatBytes(s.KernelPagedBytes));
        SetPerfLabel("Kernel Nonpaged Pool", MetricFormatter.FormatBytes(s.KernelNonpagedBytes));
        SetPerfLabel("OS Memory Page Size", MetricFormatter.FormatBytes(s.PageSizeBytes));

        _perfSourceNoteLabel.Text = $"CPU Telemetry Source: {s.CpuTelemetrySource}" +
            (string.IsNullOrEmpty(s.WarningNote) ? string.Empty : $"   |   Note: {s.WarningNote}");
    }

    private void ApplyProcessFilterAndSort()
    {
        string query = _searchBox.Text.Trim();
        IEnumerable<ProcessEntry> filtered = _allProcesses;

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(p =>
                p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)
                || p.Status.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        List<ProcessEntry> sorted = SortProcesses(filtered).ToList();

        _isUpdatingProcessGrid = true;
        int prevScroll = _processGrid.FirstDisplayedScrollingRowIndex;
        _processGrid.SuspendLayout();
        try
        {
            _processGrid.Rows.Clear();
            var rows = new List<DataGridViewRow>(sorted.Count);

            foreach (ProcessEntry p in sorted)
            {
                var row = new DataGridViewRow { Tag = p };
                row.CreateCells(
                    _processGrid,
                    p.Name,
                    p.Pid,
                    p.Status,
                    p.CpuPercent.HasValue ? $"{p.CpuPercent.Value:0.0}%" : "—",
                    MetricFormatter.FormatMegabytes(p.WorkingSetBytes),
                    MetricFormatter.FormatMegabytes(p.PrivateMemoryBytes),
                    p.ThreadCount?.ToString("N0") ?? "Unavailable",
                    p.SessionId?.ToString() ?? "N/A");

                if (p.Status == "Not Responding")
                {
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(185, 28, 28);
                }
                else if (p.IsProtectedOrCritical)
                {
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(85, 98, 118);
                }

                rows.Add(row);
            }

            if (rows.Count > 0)
            {
                _processGrid.Rows.AddRange(rows.ToArray());
            }

            UpdateSortGlyphs();

            if (_selectedPid.HasValue)
            {
                foreach (DataGridViewRow row in _processGrid.Rows)
                {
                    if (row.Tag is ProcessEntry entry && entry.Pid == _selectedPid.Value)
                    {
                        row.Selected = true;
                        if (row.Cells.Count > 0 && row.Cells[0].Visible)
                        {
                            _processGrid.CurrentCell = row.Cells[0];
                        }
                        break;
                    }
                }
            }
            else
            {
                _processGrid.ClearSelection();
            }

            if (prevScroll >= 0 && prevScroll < _processGrid.RowCount)
            {
                _processGrid.FirstDisplayedScrollingRowIndex = prevScroll;
            }
        }
        finally
        {
            _processGrid.ResumeLayout();
            _isUpdatingProcessGrid = false;
        }
    }

    private IEnumerable<ProcessEntry> SortProcesses(IEnumerable<ProcessEntry> source)
    {
        bool desc = _sortDirection == SortOrder.Descending;

        IOrderedEnumerable<ProcessEntry> ordered = _sortColumn switch
        {
            ProcessSortColumn.Pid => desc ? source.OrderByDescending(p => p.Pid) : source.OrderBy(p => p.Pid),
            ProcessSortColumn.Status => desc
                ? source.OrderByDescending(p => p.Status, StringComparer.OrdinalIgnoreCase)
                : source.OrderBy(p => p.Status, StringComparer.OrdinalIgnoreCase),
            ProcessSortColumn.CpuPercent => desc
                ? source.OrderByDescending(p => p.CpuPercent ?? -1.0)
                : source.OrderBy(p => p.CpuPercent ?? -1.0),
            ProcessSortColumn.WorkingSet => desc
                ? source.OrderByDescending(p => p.WorkingSetBytes ?? -1L)
                : source.OrderBy(p => p.WorkingSetBytes ?? -1L),
            ProcessSortColumn.PrivateMemory => desc
                ? source.OrderByDescending(p => p.PrivateMemoryBytes ?? -1L)
                : source.OrderBy(p => p.PrivateMemoryBytes ?? -1L),
            ProcessSortColumn.Threads => desc
                ? source.OrderByDescending(p => p.ThreadCount ?? -1)
                : source.OrderBy(p => p.ThreadCount ?? -1),
            ProcessSortColumn.Session => desc
                ? source.OrderByDescending(p => p.SessionId ?? -1)
                : source.OrderBy(p => p.SessionId ?? -1),
            _ => desc
                ? source.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase)
                : source.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        };

        return ordered.ThenBy(p => p.Pid);
    }

    private void ProcessGrid_ColumnHeaderMouseClick(object? sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.ColumnIndex < 0 || e.ColumnIndex >= _processGrid.Columns.Count)
        {
            return;
        }

        ProcessSortColumn clicked = e.ColumnIndex switch
        {
            1 => ProcessSortColumn.Pid,
            2 => ProcessSortColumn.Status,
            3 => ProcessSortColumn.CpuPercent,
            4 => ProcessSortColumn.WorkingSet,
            5 => ProcessSortColumn.PrivateMemory,
            6 => ProcessSortColumn.Threads,
            7 => ProcessSortColumn.Session,
            _ => ProcessSortColumn.Name
        };

        if (_sortColumn == clicked)
        {
            _sortDirection = _sortDirection == SortOrder.Ascending ? SortOrder.Descending : SortOrder.Ascending;
        }
        else
        {
            _sortColumn = clicked;
            _sortDirection = clicked is ProcessSortColumn.CpuPercent or ProcessSortColumn.WorkingSet or ProcessSortColumn.PrivateMemory or ProcessSortColumn.Threads
                ? SortOrder.Descending
                : SortOrder.Ascending;
        }

        ApplyProcessFilterAndSort();
    }

    private void UpdateSortGlyphs()
    {
        int activeIndex = _sortColumn switch
        {
            ProcessSortColumn.Pid => 1,
            ProcessSortColumn.Status => 2,
            ProcessSortColumn.CpuPercent => 3,
            ProcessSortColumn.WorkingSet => 4,
            ProcessSortColumn.PrivateMemory => 5,
            ProcessSortColumn.Threads => 6,
            ProcessSortColumn.Session => 7,
            _ => 0
        };

        for (int i = 0; i < _processGrid.Columns.Count; i++)
        {
            _processGrid.Columns[i].HeaderCell.SortGlyphDirection =
                i == activeIndex ? _sortDirection : SortOrder.None;
        }
    }

    private async Task HandleProcessSelectionChangedAsync()
    {
        if (_isUpdatingProcessGrid)
        {
            return;
        }

        if (_processGrid.SelectedRows.Count == 0 || _processGrid.SelectedRows[0].Tag is not ProcessEntry entry)
        {
            _selectedPid = null;
            _endProcessButton.Enabled = false;
            return;
        }

        _selectedPid = entry.Pid;
        await LoadProcessDetailsAsync(entry.Pid, entry.CpuPercent);
    }

    private async Task LoadProcessDetailsAsync(int pid, double? cpuPercent)
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycleCts.Token);
        CancellationToken ct = _detailCts.Token;

        try
        {
            ProcessDetailInfo? detail = await _processService.GetProcessDetailsAsync(pid, cpuPercent, ct);
            if (IsDisposed || ct.IsCancellationRequested || _selectedPid != pid)
            {
                return;
            }

            if (detail is null)
            {
                ShowProcessExitedInDetails(pid);
                return;
            }

            RenderProcessDetails(detail);
        }
        catch (OperationCanceledException)
        {
            // Selection changed rapidly.
        }
    }

    private void RenderProcessDetails(ProcessDetailInfo d)
    {
        _procHeaderLabel.Text = $"{d.Name} (PID {d.Pid})";

        if (d.IsProtectedOrCritical)
        {
            _procProtectionBanner.BackColor = Color.FromArgb(254, 243, 199);
            _procProtectionBanner.ForeColor = Color.FromArgb(146, 64, 14);
            _procProtectionBanner.Text = $"Protected / Critical Process: {d.ProtectionReason}";
            _endProcessButton.Enabled = false;
            _endProcessHintLabel.Text = "Termination is disabled for protected or critical Windows processes.";
        }
        else
        {
            _procProtectionBanner.BackColor = Color.FromArgb(236, 253, 245);
            _procProtectionBanner.ForeColor = Color.FromArgb(6, 95, 70);
            _procProtectionBanner.Text = "Standard / Non-Critical Process: Eligible for user-confirmed termination (subject to Windows permissions).";
            _endProcessButton.Enabled = true;
            _endProcessHintLabel.Text = "Clicking 'End Process...' opens a confirmation warning before requesting termination.";
        }

        SetDetailLabel("PID", d.Pid.ToString());
        SetDetailLabel("Status", d.Status);
        SetDetailLabel("Session ID", d.SessionId?.ToString() ?? "Unavailable");
        SetDetailLabel("Executable Path", d.ExecutablePath);
        SetDetailLabel("Window Title", string.IsNullOrWhiteSpace(d.WindowTitle) ? "(None)" : d.WindowTitle);
        SetDetailLabel("Start Time", d.StartTimeLocal.HasValue
            ? $"{d.StartTimeLocal.Value:yyyy-MM-dd HH:mm:ss} ({MetricFormatter.FormatTimeSpan(DateTime.Now - d.StartTimeLocal.Value)})"
            : "Unavailable (Access Denied / Kernel)");
        SetDetailLabel("CPU %", d.CpuPercent.HasValue ? $"{d.CpuPercent.Value:0.0}%" : "Sampling...");
        SetDetailLabel("Total CPU Time", MetricFormatter.FormatTimeSpan(d.TotalProcessorTime));
        SetDetailLabel("User / Kernel CPU", d.UserProcessorTime.HasValue && d.PrivilegedProcessorTime.HasValue
            ? $"User: {MetricFormatter.FormatTimeSpan(d.UserProcessorTime)} | Kernel: {MetricFormatter.FormatTimeSpan(d.PrivilegedProcessorTime)}"
            : "Unavailable");
        SetDetailLabel("Working Set", MetricFormatter.FormatMegabytes(d.WorkingSetBytes));
        SetDetailLabel("Peak Working Set", MetricFormatter.FormatMegabytes(d.PeakWorkingSetBytes));
        SetDetailLabel("Private Bytes", MetricFormatter.FormatMegabytes(d.PrivateMemoryBytes));
        SetDetailLabel("Paged / Virtual",
            $"{MetricFormatter.FormatMegabytes(d.PagedMemoryBytes)} / {MetricFormatter.FormatMegabytes(d.VirtualMemoryBytes)}");
        SetDetailLabel("Threads / Handles",
            $"{d.ThreadCount?.ToString("N0") ?? "N/A"} threads / {d.HandleCount?.ToString("N0") ?? "N/A"} handles");
        SetDetailLabel("Priority", $"{d.PriorityClass} (Base: {d.BasePriority?.ToString() ?? "N/A"})");
        SetDetailLabel("Access Notes", d.AccessNotes);
    }

    private void ShowProcessExitedInDetails(int pid)
    {
        _procHeaderLabel.Text = $"Process PID {pid} (Exited)";
        _procProtectionBanner.BackColor = Color.FromArgb(241, 245, 249);
        _procProtectionBanner.ForeColor = Color.FromArgb(71, 85, 105);
        _procProtectionBanner.Text = "This process is no longer running.";
        _endProcessButton.Enabled = false;
        _endProcessHintLabel.Text = "The selected process has exited.";
    }

    private async Task RequestTerminateSelectedProcessAsync()
    {
        if (!_selectedPid.HasValue)
        {
            return;
        }

        int pid = _selectedPid.Value;
        ProcessDetailInfo? detail = await _processService.GetProcessDetailsAsync(pid, null, _lifecycleCts.Token);

        if (IsDisposed)
        {
            return;
        }

        if (detail is null)
        {
            MessageBox.Show(
                this,
                $"Process PID {pid} has already exited.",
                "Process Exited",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            await RefreshDataAsync(includeServices: false);
            return;
        }

        if (detail.IsProtectedOrCritical)
        {
            MessageBox.Show(
                this,
                detail.ProtectionReason,
                "Action Blocked — Protected Process",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            RenderProcessDetails(detail);
            return;
        }

        using var dialog = new ConfirmTerminateDialog(detail);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _endProcessButton.Enabled = false;
        ProcessTerminationResult result = await _processService.TerminateProcessAsync(detail.Pid, detail.Name);
        if (IsDisposed)
        {
            return;
        }

        MessageBoxIcon icon = result.Outcome switch
        {
            TerminationOutcome.Succeeded => MessageBoxIcon.Information,
            TerminationOutcome.BlockedProtected or TerminationOutcome.AccessDenied => MessageBoxIcon.Warning,
            TerminationOutcome.ProcessExited => MessageBoxIcon.Information,
            _ => MessageBoxIcon.Error
        };

        MessageBox.Show(this, result.Message, result.Title, MessageBoxButtons.OK, icon);
        await RefreshDataAsync(includeServices: false);
    }

    private void ApplyServiceFilter()
    {
        string query = _searchBox.Text.Trim();
        string statusFilter = _serviceStatusFilter.SelectedItem?.ToString() ?? "All";

        IEnumerable<ServiceEntry> filtered = _allServices;
        if (!string.Equals(statusFilter, "All", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(s => string.Equals(s.Status, statusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(s =>
                s.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.ServiceName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Status.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        List<ServiceEntry> rowsData = filtered.ToList();

        _isUpdatingServiceGrid = true;
        int prevScroll = _serviceGrid.FirstDisplayedScrollingRowIndex;
        _serviceGrid.SuspendLayout();
        try
        {
            _serviceGrid.Rows.Clear();
            var rows = new List<DataGridViewRow>(rowsData.Count);

            foreach (ServiceEntry svc in rowsData)
            {
                var row = new DataGridViewRow { Tag = svc };
                row.CreateCells(
                    _serviceGrid,
                    svc.DisplayName,
                    svc.ServiceName,
                    svc.Status,
                    svc.StartupType,
                    svc.ServiceType,
                    svc.CanStop.HasValue ? (svc.CanStop.Value ? "Yes" : "No") : "Unavailable");

                if (svc.Status == "Running")
                {
                    row.Cells[2].Style.ForeColor = Color.FromArgb(5, 150, 105);
                    row.Cells[2].Style.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
                }

                rows.Add(row);
            }

            if (rows.Count > 0)
            {
                _serviceGrid.Rows.AddRange(rows.ToArray());
            }

            if (!string.IsNullOrEmpty(_selectedServiceName))
            {
                foreach (DataGridViewRow row in _serviceGrid.Rows)
                {
                    if (row.Tag is ServiceEntry s &&
                        string.Equals(s.ServiceName, _selectedServiceName, StringComparison.OrdinalIgnoreCase))
                    {
                        row.Selected = true;
                        if (row.Cells.Count > 0 && row.Cells[0].Visible)
                        {
                            _serviceGrid.CurrentCell = row.Cells[0];
                        }
                        break;
                    }
                }
            }

            if (prevScroll >= 0 && prevScroll < _serviceGrid.RowCount)
            {
                _serviceGrid.FirstDisplayedScrollingRowIndex = prevScroll;
            }
        }
        finally
        {
            _serviceGrid.ResumeLayout();
            _isUpdatingServiceGrid = false;
        }
    }

    private void UpdateSelectedServiceDetails()
    {
        if (_isUpdatingServiceGrid)
        {
            return;
        }

        if (_serviceGrid.SelectedRows.Count == 0 || _serviceGrid.SelectedRows[0].Tag is not ServiceEntry svc)
        {
            return;
        }

        _selectedServiceName = svc.ServiceName;
        _serviceDetailHeader.Text = $"{svc.DisplayName} ({svc.ServiceName})";

        string deps = svc.DependsOn.Count > 0
            ? string.Join(Environment.NewLine + "  • ", svc.DependsOn)
            : "(None reported or access restricted)";
        string dependents = svc.DependentServices.Count > 0
            ? string.Join(Environment.NewLine + "  • ", svc.DependentServices)
            : "(None reported)";

        _serviceDetailsBox.Text =
            $"Display Name: {svc.DisplayName}\r\n" +
            $"Service Name: {svc.ServiceName}\r\n" +
            $"Current Status: {svc.Status}\r\n" +
            $"Startup Type: {svc.StartupType}\r\n" +
            $"Service Type: {svc.ServiceType}\r\n" +
            $"Reports CanStop: {(svc.CanStop.HasValue ? svc.CanStop.Value.ToString() : "Unavailable")}\r\n" +
            (string.IsNullOrEmpty(svc.AccessNote) ? string.Empty : $"Access Note: {svc.AccessNote}\r\n") +
            "\r\n[Read-Only Enforcement]\r\n" +
            "Control actions (Start/Stop/Pause/Configure) are intentionally omitted.\r\n\r\n" +
            $"Services This Service Depends On ({svc.DependsOn.Count}):\r\n  • {deps}\r\n\r\n" +
            $"Services Dependent On This Service ({svc.DependentServices.Count}):\r\n  • {dependents}";
    }

    private void TogglePause()
    {
        _isPaused = !_isPaused;
        _pauseResumeButton.Text = _isPaused ? "Resume" : "Pause";
        _statusMainLabel.Text = _isPaused
            ? "Auto-refresh paused by user. Click Resume or Refresh Now to update."
            : "Auto-refresh resumed.";
    }

    private static DataGridViewTextBoxColumn CreateColumn(
        string name,
        string header,
        int width,
        DataGridViewContentAlignment alignment,
        DataGridViewAutoSizeColumnMode autoSizeMode = DataGridViewAutoSizeColumnMode.None)
    {
        return new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            Width = width,
            MinimumWidth = Math.Min(width, 60),
            SortMode = DataGridViewColumnSortMode.Programmatic,
            AutoSizeMode = autoSizeMode,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = alignment }
        };
    }

    private static void AddKeyValueRow(
        TableLayoutPanel table,
        string key,
        Dictionary<string, Label> valueRegistry)
    {
        int rowIndex = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var keyLabel = new Label
        {
            Text = key + ":",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(71, 85, 105),
            AutoSize = true,
            Margin = new Padding(0, 4, 8, 4)
        };

        var valLabel = new Label
        {
            Text = "—",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(15, 23, 42),
            AutoSize = true,
            MaximumSize = new Size(310, 0),
            Margin = new Padding(0, 4, 0, 4)
        };

        valueRegistry[key] = valLabel;
        table.Controls.Add(keyLabel, 0, rowIndex);
        table.Controls.Add(valLabel, 1, rowIndex);
    }

    private void SetDetailLabel(string key, string value)
    {
        if (_detailValueLabels.TryGetValue(key, out Label? lbl))
        {
            lbl.Text = value;
        }
    }

    private void SetPerfLabel(string key, string value)
    {
        if (_perfValueLabels.TryGetValue(key, out Label? lbl))
        {
            lbl.Text = value;
        }
    }

    private static void ApplySafeSplitterDistance(
        SplitContainer split,
        int desiredDistance,
        int panel1Min,
        int panel2Min)
    {
        if (split.Width <= panel1Min + panel2Min + split.SplitterWidth)
        {
            return;
        }

        split.Panel1MinSize = panel1Min;
        split.Panel2MinSize = panel2Min;
        int maxAllowed = split.Width - panel2Min - split.SplitterWidth;
        split.SplitterDistance = Math.Clamp(desiredDistance, panel1Min, Math.Max(panel1Min, maxAllowed));
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
