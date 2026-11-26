using System.Security.Principal;
using WindowsSystemMonitor.Models;
using WindowsSystemMonitor.Services;
using WindowsSystemMonitor.UI.Controls;
using WindowsSystemMonitor.UI.Dialogs;

namespace WindowsSystemMonitor.UI;

/// <summary>
/// Modern Windows 11-inspired Fluent dashboard for monitoring CPU, memory, processes,
/// and read-only Windows services. Uses AutoSize flow/table layouts and LogicalToDeviceUnits
/// scaling so text and controls render cleanly across all Windows DPI settings.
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
    private int _activeTabIndex;
    private bool _isRefreshing;
    private bool _isPaused;
    private bool _isUpdatingProcessGrid;
    private bool _isUpdatingServiceGrid;
    private bool _processSplitInitialized;
    private bool _serviceSplitInitialized;
    private int _tickCounter;

    // KPI card controls
    private Label _cpuKpiValueLabel = null!;
    private Label _cpuKpiSubLabel = null!;
    private ModernProgressBar _cpuProgressBar = null!;
    private Label _memKpiValueLabel = null!;
    private Label _memKpiSubLabel = null!;
    private ModernProgressBar _memProgressBar = null!;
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

    // Navigation & pages
    private readonly List<ModernNavTabButton> _navButtons = new();
    private readonly List<Panel> _pages = new();

    // SplitContainers
    private SplitContainer _processSplit = null!;
    private SplitContainer _serviceSplit = null!;

    // Processes tab
    private BufferedDataGridView _processGrid = null!;
    private Label _procHeaderLabel = null!;
    private ModernCardPanel _procProtectionCard = null!;
    private Label _procProtectionBanner = null!;
    private TableLayoutPanel _procDetailsTable = null!;
    private Panel _procDetailScroll = null!;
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
    private ModernCardPanel _serviceErrorCard = null!;
    private Label _serviceErrorBanner = null!;

    // Status strip
    private ToolStripStatusLabel _statusMainLabel = null!;
    private ToolStripStatusLabel _statusRightLabel = null!;

    public MainForm()
    {
        Text = "Windows System Monitor & Process Manager";
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(243, 245, 249);
        Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        AutoScaleMode = AutoScaleMode.Dpi;

        Size = LogicalToDeviceUnits(new Size(1340, 840));
        MinimumSize = LogicalToDeviceUnits(new Size(1020, 660));

        InitializeLayout();

        _refreshTimer.Interval = 2000;
        _refreshTimer.Tick += async (_, _) => await RefreshDataAsync(includeServices: false);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _processGrid.ApplyDpiMetrics();
        _serviceGrid.ApplyDpiMetrics();
        ApplyGridColumnScaling();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        TryInitializeProcessSplit();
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
        Panel kpiStrip = BuildKpiStrip();
        Panel toolbarStrip = BuildToolbarPanel();
        Panel navBar = BuildNavigationBar();

        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(LogicalToDeviceUnits(14), LogicalToDeviceUnits(10), LogicalToDeviceUnits(14), LogicalToDeviceUnits(10)),
            BackColor = Color.FromArgb(243, 245, 249)
        };

        Panel processesPage = BuildProcessesPage();
        Panel performancePage = BuildPerformancePage();
        Panel servicesPage = BuildServicesPage();
        Panel helpPage = BuildHelpPage();

        _pages.AddRange([processesPage, performancePage, servicesPage, helpPage]);
        foreach (Panel page in _pages)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            contentHost.Controls.Add(page);
        }

        StatusStrip statusStrip = BuildStatusStrip();

        Controls.Add(contentHost);
        Controls.Add(navBar);
        Controls.Add(toolbarStrip);
        Controls.Add(kpiStrip);
        Controls.Add(headerPanel);
        Controls.Add(statusStrip);

        SwitchTab(0);
    }

    private Panel BuildHeaderPanel()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(15, 23, 42),
            Padding = new Padding(LogicalToDeviceUnits(18), LogicalToDeviceUnits(12), LogicalToDeviceUnits(18), LogicalToDeviceUnits(12))
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var leftStack = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };

        Label titleLabel = UiHelpers.CreateLabel(
            "Windows System Monitor & Process Manager",
            13.5F,
            FontStyle.Bold,
            Color.White);
        titleLabel.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(2));

        Label subLabel = UiHelpers.CreateLabel(
            $"OS: {Environment.OSVersion.VersionString}   •   Machine: {Environment.MachineName}   •   Local Read-Only Telemetry",
            8.5F,
            FontStyle.Regular,
            Color.FromArgb(148, 163, 184));
        subLabel.Margin = new Padding(0);

        leftStack.Controls.Add(titleLabel, 0, 0);
        leftStack.Controls.Add(subLabel, 0, 1);

        bool isAdmin = IsRunningAsAdministrator();
        Label privilegeBadge = UiHelpers.CreateLabel(
            isAdmin ? "Privilege: Administrator" : "Privilege: Standard User",
            8.5F,
            FontStyle.Bold,
            Color.White);
        privilegeBadge.BackColor = isAdmin ? Color.FromArgb(180, 83, 9) : Color.FromArgb(37, 99, 235);
        privilegeBadge.Padding = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(6), LogicalToDeviceUnits(12), LogicalToDeviceUnits(6));
        privilegeBadge.Anchor = AnchorStyles.Right;

        layout.Controls.Add(leftStack, 0, 0);
        layout.Controls.Add(privilegeBadge, 1, 0);
        panel.Controls.Add(layout);
        return panel;
    }

    private Panel BuildKpiStrip()
    {
        var wrapper = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(10), LogicalToDeviceUnits(10), LogicalToDeviceUnits(4)),
            BackColor = Color.FromArgb(243, 245, 249)
        };

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0)
        };
        for (int i = 0; i < 4; i++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        }

        grid.Controls.Add(CreateMeterCard("CPU UTILIZATION", Color.FromArgb(37, 99, 235),
            out _cpuKpiValueLabel, out _cpuKpiSubLabel, out _cpuProgressBar), 0, 0);
        grid.Controls.Add(CreateMeterCard("PHYSICAL MEMORY", Color.FromArgb(5, 150, 105),
            out _memKpiValueLabel, out _memKpiSubLabel, out _memProgressBar), 1, 0);
        grid.Controls.Add(CreateTextCard("COMMIT & KERNEL POOLS", Color.FromArgb(124, 58, 237),
            out _commitKpiValueLabel, out _commitKpiSubLabel), 2, 0);
        grid.Controls.Add(CreateTextCard("SYSTEM & UPTIME", Color.FromArgb(2, 132, 199),
            out _sysKpiValueLabel, out _sysKpiSubLabel), 3, 0);

        wrapper.Controls.Add(grid);
        return wrapper;
    }

    private ModernCardPanel CreateMeterCard(
        string heading,
        Color accentColor,
        out Label valueLabel,
        out Label subLabel,
        out ModernProgressBar progressBar)
    {
        var card = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AccentColor = accentColor,
            Margin = new Padding(LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), 0),
            Padding = new Padding(LogicalToDeviceUnits(14), LogicalToDeviceUnits(12), LogicalToDeviceUnits(14), LogicalToDeviceUnits(10))
        };

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0)
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        Label head = UiHelpers.CreateLabel(heading, 7.5F, FontStyle.Bold, Color.FromArgb(100, 116, 139));
        head.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(2));

        var val = UiHelpers.CreateLabel("Sampling...", 16F, FontStyle.Bold, Color.FromArgb(15, 23, 42));
        val.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6));

        var bar = new ModernProgressBar
        {
            Dock = DockStyle.Top,
            Height = LogicalToDeviceUnits(6),
            FillColor = accentColor,
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6))
        };

        var sub = UiHelpers.CreateLabel("Waiting for telemetry...", 8.5F, FontStyle.Regular, Color.FromArgb(71, 85, 105));
        sub.Dock = DockStyle.Top;
        sub.AutoSize = true;
        sub.AutoEllipsis = true;
        sub.Margin = new Padding(0);

        stack.Controls.Add(head, 0, 0);
        stack.Controls.Add(val, 0, 1);
        stack.Controls.Add(bar, 0, 2);
        stack.Controls.Add(sub, 0, 3);

        card.Controls.Add(stack);

        valueLabel = val;
        progressBar = bar;
        subLabel = sub;
        return card;
    }

    private ModernCardPanel CreateTextCard(
        string heading,
        Color accentColor,
        out Label valueLabel,
        out Label subLabel)
    {
        var card = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            AccentColor = accentColor,
            Margin = new Padding(LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), 0),
            Padding = new Padding(LogicalToDeviceUnits(14), LogicalToDeviceUnits(12), LogicalToDeviceUnits(14), LogicalToDeviceUnits(10))
        };

        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0)
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        Label head = UiHelpers.CreateLabel(heading, 7.5F, FontStyle.Bold, Color.FromArgb(100, 116, 139));
        head.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(4));

        var val = UiHelpers.CreateLabel("Sampling...", 12.5F, FontStyle.Bold, Color.FromArgb(15, 23, 42));
        val.Dock = DockStyle.Top;
        val.AutoSize = true;
        val.AutoEllipsis = true;
        val.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6));

        var sub = UiHelpers.CreateLabel("Collecting kernel metrics...", 8.5F, FontStyle.Regular, Color.FromArgb(71, 85, 105));
        sub.Dock = DockStyle.Top;
        sub.AutoSize = true;
        sub.AutoEllipsis = true;
        sub.Margin = new Padding(0);

        stack.Controls.Add(head, 0, 0);
        stack.Controls.Add(val, 0, 1);
        stack.Controls.Add(sub, 0, 2);

        card.Controls.Add(stack);

        valueLabel = val;
        subLabel = sub;
        return card;
    }

    private Panel BuildToolbarPanel()
    {
        var outer = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(LogicalToDeviceUnits(14), LogicalToDeviceUnits(4), LogicalToDeviceUnits(14), LogicalToDeviceUnits(8)),
            BackColor = Color.FromArgb(243, 245, 249)
        };

        var card = new ModernCardPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(8), LogicalToDeviceUnits(12), LogicalToDeviceUnits(8))
        };

        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0)
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var leftControls = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0)
        };

        Label searchLabel = UiHelpers.CreateLabel("Search:", 9F, FontStyle.Bold, Color.FromArgb(51, 65, 85));
        searchLabel.Anchor = AnchorStyles.None;
        searchLabel.Margin = new Padding(0, 0, LogicalToDeviceUnits(6), 0);

        int searchPadX = LogicalToDeviceUnits(8);
        int searchPadY = LogicalToDeviceUnits(5);
        _searchBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Width = LogicalToDeviceUnits(230),
            Location = new Point(searchPadX, searchPadY),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            PlaceholderText = "Filter by name, PID, or status..."
        };
        _searchBox.TextChanged += (_, _) =>
        {
            ApplyProcessFilterAndSort();
            ApplyServiceFilter();
        };

        var searchWrap = new ModernCardPanel
        {
            Size = new Size(_searchBox.Width + searchPadX * 2, _searchBox.PreferredHeight + searchPadY * 2),
            BorderColor = Color.FromArgb(203, 213, 225),
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 0, LogicalToDeviceUnits(6), 0)
        };
        searchWrap.Controls.Add(_searchBox);

        Button clearBtn = UiHelpers.CreateSecondaryButton("Clear");
        clearBtn.Anchor = AnchorStyles.None;
        clearBtn.Margin = new Padding(0, 0, LogicalToDeviceUnits(16), 0);
        clearBtn.Click += (_, _) => _searchBox.Clear();

        Label intervalLabel = UiHelpers.CreateLabel("Refresh:", 9F, FontStyle.Bold, Color.FromArgb(51, 65, 85));
        intervalLabel.Anchor = AnchorStyles.None;
        intervalLabel.Margin = new Padding(0, 0, LogicalToDeviceUnits(6), 0);

        _intervalCombo = new ComboBox
        {
            Width = LogicalToDeviceUnits(92),
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 0, LogicalToDeviceUnits(8), 0)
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

        _pauseResumeButton = UiHelpers.CreateSecondaryButton("Pause");
        _pauseResumeButton.Anchor = AnchorStyles.None;
        _pauseResumeButton.Margin = new Padding(0, 0, LogicalToDeviceUnits(6), 0);
        _pauseResumeButton.Click += (_, _) => TogglePause();

        _refreshNowButton = UiHelpers.CreateSecondaryButton("Refresh Now");
        _refreshNowButton.Anchor = AnchorStyles.None;
        _refreshNowButton.Margin = new Padding(0);
        _refreshNowButton.Click += async (_, _) => await RefreshDataAsync(includeServices: true);

        leftControls.Controls.AddRange([
            searchLabel, searchWrap, clearBtn,
            intervalLabel, _intervalCombo, _pauseResumeButton, _refreshNowButton
        ]);

        _toolbarSummaryLabel = UiHelpers.CreateLabel("Initializing...", 8.5F, FontStyle.Regular, Color.FromArgb(71, 85, 105));
        _toolbarSummaryLabel.Anchor = AnchorStyles.Right;
        _toolbarSummaryLabel.Margin = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(6), 0, 0);

        bar.Controls.Add(leftControls, 0, 0);
        bar.Controls.Add(_toolbarSummaryLabel, 1, 0);
        card.Controls.Add(bar);
        outer.Controls.Add(card);
        return outer;
    }

    private Panel BuildNavigationBar()
    {
        var navHost = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(LogicalToDeviceUnits(14), 0, LogicalToDeviceUnits(14), 0)
        };

        var bottomLine = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 1,
            BackColor = Color.FromArgb(226, 232, 240)
        };

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.White,
            Margin = new Padding(0)
        };

        string[] tabTitles = ["Processes", "Performance", "Services (Read-Only)", "Help & About"];
        for (int i = 0; i < tabTitles.Length; i++)
        {
            int index = i;
            var btn = new ModernNavTabButton(tabTitles[i]);
            btn.Click += async (_, _) =>
            {
                SwitchTab(index);
                if (index == 2 && _allServices.Count == 0)
                {
                    await RefreshDataAsync(includeServices: true);
                }
            };
            _navButtons.Add(btn);
            flow.Controls.Add(btn);
        }

        navHost.Controls.Add(flow);
        navHost.Controls.Add(bottomLine);
        return navHost;
    }

    private void SwitchTab(int index)
    {
        _activeTabIndex = index;
        for (int i = 0; i < _navButtons.Count; i++)
        {
            _navButtons[i].IsActive = (i == index);
        }

        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Visible = (i == index);
        }

        if (index == 0)
        {
            TryInitializeProcessSplit();
        }
        else if (index == 2)
        {
            TryInitializeServiceSplit();
        }
    }

    private Panel BuildProcessesPage()
    {
        var page = new Panel { BackColor = Color.FromArgb(243, 245, 249) };

        _processSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = LogicalToDeviceUnits(8),
            BackColor = Color.FromArgb(243, 245, 249)
        };
        _processSplit.SizeChanged += (_, _) => TryInitializeProcessSplit();

        _processGrid = new BufferedDataGridView { Dock = DockStyle.Fill };
        _processGrid.Columns.AddRange([
            CreateColumn("Name", "Process Name", 180, DataGridViewContentAlignment.MiddleLeft, DataGridViewAutoSizeColumnMode.Fill),
            CreateColumn("Pid", "PID", 78, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("Status", "Status", 140, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("Cpu", "CPU %", 78, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("WorkingSet", "Memory (WS)", 112, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("PrivateMem", "Private Bytes", 112, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("Threads", "Threads", 82, DataGridViewContentAlignment.MiddleRight),
            CreateColumn("Session", "Session", 76, DataGridViewContentAlignment.MiddleRight)
        ]);
        _processGrid.ColumnHeaderMouseClick += ProcessGrid_ColumnHeaderMouseClick;
        _processGrid.SelectionChanged += async (_, _) => await HandleProcessSelectionChangedAsync();

        var gridCard = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(1)
        };
        gridCard.Controls.Add(_processGrid);
        _processSplit.Panel1.Controls.Add(gridCard);

        // Right Process Details Card
        var detailCard = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(LogicalToDeviceUnits(14))
        };

        var headerArea = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        headerArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        _procHeaderLabel = UiHelpers.CreateLabel(
            "Select a process to inspect details",
            11.5F,
            FontStyle.Bold,
            Color.FromArgb(15, 23, 42));
        _procHeaderLabel.Dock = DockStyle.Top;
        _procHeaderLabel.AutoSize = true;
        _procHeaderLabel.AutoEllipsis = true;
        _procHeaderLabel.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8));

        _procProtectionCard = new ModernCardPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(248, 250, 252),
            BorderColor = Color.FromArgb(226, 232, 240),
            Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(8), LogicalToDeviceUnits(10), LogicalToDeviceUnits(8)),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8))
        };

        _procProtectionBanner = UiHelpers.CreateLabel(
            "Protection status and security boundaries appear here when a process is selected.",
            8.5F,
            FontStyle.Regular,
            Color.FromArgb(71, 85, 105));
        _procProtectionBanner.Dock = DockStyle.Top;
        _procProtectionBanner.AutoSize = true;
        _procProtectionCard.Controls.Add(_procProtectionBanner);

        headerArea.Controls.Add(_procHeaderLabel, 0, 0);
        headerArea.Controls.Add(_procProtectionCard, 0, 1);

        _procDetailScroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(0, LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4))
        };

        _procDetailsTable = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 0,
            Padding = new Padding(0)
        };
        _procDetailsTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _procDetailsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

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

        _procDetailScroll.Resize += (_, _) => SyncProcessDetailWrapWidths();
        _procDetailScroll.Controls.Add(_procDetailsTable);

        // Bottom Action Area (AutoSize so button never clips)
        var actionPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(0, LogicalToDeviceUnits(8), 0, 0),
            BackColor = Color.White
        };
        actionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var divider = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = Color.FromArgb(226, 232, 240),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8))
        };

        _endProcessHintLabel = UiHelpers.CreateLabel(
            "Select a non-protected user process to enable termination.",
            8.5F,
            FontStyle.Regular,
            Color.FromArgb(100, 116, 139));
        _endProcessHintLabel.Dock = DockStyle.Top;
        _endProcessHintLabel.AutoSize = true;
        _endProcessHintLabel.Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8));

        _endProcessButton = new Button
        {
            Text = "End Process...",
            UseMnemonic = false,
            Enabled = false,
            Dock = DockStyle.Top,
            Height = LogicalToDeviceUnits(38),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _endProcessButton.FlatAppearance.BorderSize = 0;
        SetEndProcessButtonVisualState(false);
        _endProcessButton.Click += async (_, _) => await RequestTerminateSelectedProcessAsync();

        actionPanel.Controls.Add(divider, 0, 0);
        actionPanel.Controls.Add(_endProcessHintLabel, 0, 1);
        actionPanel.Controls.Add(_endProcessButton, 0, 2);

        detailCard.Resize += (_, _) =>
        {
            int bannerMax = Math.Max(140, detailCard.ClientSize.Width - LogicalToDeviceUnits(52));
            _procProtectionBanner.MaximumSize = new Size(bannerMax, 0);
            _endProcessHintLabel.MaximumSize = new Size(bannerMax, 0);
        };

        detailCard.Controls.Add(_procDetailScroll);
        detailCard.Controls.Add(actionPanel);
        detailCard.Controls.Add(headerArea);

        _processSplit.Panel2.Controls.Add(detailCard);
        page.Controls.Add(_processSplit);
        return page;
    }

    private Panel BuildPerformancePage()
    {
        var page = new Panel { BackColor = Color.FromArgb(243, 245, 249) };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 3,
            ColumnCount = 2
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 52F));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _cpuHistoryChart = new MetricsHistoryChart
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, LogicalToDeviceUnits(6), LogicalToDeviceUnits(8))
        };
        _cpuHistoryChart.Configure(
            "CPU Utilization History (%)",
            "Total CPU",
            Color.FromArgb(37, 99, 235),
            "Kernel",
            Color.FromArgb(220, 38, 38));

        _memHistoryChart = new MetricsHistoryChart
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(LogicalToDeviceUnits(6), 0, 0, LogicalToDeviceUnits(8))
        };
        _memHistoryChart.Configure(
            "Physical Memory Utilization History (%)",
            "RAM In Use",
            Color.FromArgb(5, 150, 105));

        layout.Controls.Add(_cpuHistoryChart, 0, 0);
        layout.Controls.Add(_memHistoryChart, 1, 0);

        Panel cpuDetailCard = BuildPerfDetailCard(
            "CPU & Kernel Execution Details",
            ["Total CPU", "Kernel Time", "User Time", "Logical Processors", "System Processes", "System Threads", "System Handles", "System Uptime"],
            new Padding(0, 0, LogicalToDeviceUnits(6), LogicalToDeviceUnits(4)),
            out var cpuLabels);

        Panel memDetailCard = BuildPerfDetailCard(
            "Physical, Commit & Kernel Pool Memory",
            ["Total Physical RAM", "Available Physical RAM", "In Use Physical RAM", "Commit Charge", "System Cache", "Kernel Paged Pool", "Kernel Nonpaged Pool", "OS Memory Page Size"],
            new Padding(LogicalToDeviceUnits(6), 0, 0, LogicalToDeviceUnits(4)),
            out var memLabels);

        foreach (var kv in cpuLabels) _perfValueLabels[kv.Key] = kv.Value;
        foreach (var kv in memLabels) _perfValueLabels[kv.Key] = kv.Value;

        layout.Controls.Add(cpuDetailCard, 0, 1);
        layout.Controls.Add(memDetailCard, 1, 1);

        _perfSourceNoteLabel = UiHelpers.CreateLabel(
            "Telemetry Source: Initializing...",
            8.5F,
            FontStyle.Regular,
            Color.FromArgb(71, 85, 105));
        _perfSourceNoteLabel.Dock = DockStyle.Fill;
        _perfSourceNoteLabel.Padding = new Padding(LogicalToDeviceUnits(2), LogicalToDeviceUnits(6), 0, 0);
        layout.SetColumnSpan(_perfSourceNoteLabel, 2);
        layout.Controls.Add(_perfSourceNoteLabel, 0, 2);

        page.Controls.Add(layout);
        return page;
    }

    private Panel BuildPerfDetailCard(
        string heading,
        string[] keys,
        Padding margin,
        out Dictionary<string, Label> labels)
    {
        labels = new Dictionary<string, Label>();
        var card = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            Margin = margin,
            Padding = new Padding(LogicalToDeviceUnits(14))
        };

        Label title = UiHelpers.CreateLabel(heading, 10.5F, FontStyle.Bold, Color.FromArgb(15, 23, 42));
        title.Dock = DockStyle.Top;
        title.Padding = new Padding(0, 0, 0, LogicalToDeviceUnits(8));

        var scroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true
        };

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 0
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        foreach (string key in keys)
        {
            AddKeyValueRow(table, key, labels);
        }

        scroll.Controls.Add(table);
        card.Controls.Add(scroll);
        card.Controls.Add(title);
        return card;
    }

    private Panel BuildServicesPage()
    {
        var page = new Panel { BackColor = Color.FromArgb(243, 245, 249) };

        var bannerCard = new ModernCardPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(239, 246, 255),
            BorderColor = Color.FromArgb(191, 219, 254),
            Padding = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(8), LogicalToDeviceUnits(12), LogicalToDeviceUnits(8)),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(8))
        };

        var bannerLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1
        };
        bannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bannerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        Label bannerLabel = UiHelpers.CreateLabel(
            "Read-Only Windows Services View — Service Control Manager (SCM) status only. Starting, stopping, or modifying services is disabled.",
            9F,
            FontStyle.Bold,
            Color.FromArgb(30, 64, 175));
        bannerLabel.Dock = DockStyle.Fill;
        bannerLabel.AutoEllipsis = true;
        bannerLabel.Margin = new Padding(0, LogicalToDeviceUnits(4), LogicalToDeviceUnits(12), 0);

        var rightFilter = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0)
        };

        Label filterLabel = UiHelpers.CreateLabel("Status:", 9F, FontStyle.Bold, Color.FromArgb(30, 64, 175));
        filterLabel.Margin = new Padding(0, LogicalToDeviceUnits(4), LogicalToDeviceUnits(6), 0);

        _serviceStatusFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = LogicalToDeviceUnits(120),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular)
        };
        _serviceStatusFilter.Items.AddRange(["All", "Running", "Stopped", "Paused"]);
        _serviceStatusFilter.SelectedIndex = 0;
        _serviceStatusFilter.SelectedIndexChanged += (_, _) => ApplyServiceFilter();

        rightFilter.Controls.AddRange([filterLabel, _serviceStatusFilter]);
        bannerLayout.Controls.Add(bannerLabel, 0, 0);
        bannerLayout.Controls.Add(rightFilter, 1, 0);
        bannerCard.Controls.Add(bannerLayout);

        _serviceErrorCard = new ModernCardPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Visible = false,
            BackColor = Color.FromArgb(254, 242, 242),
            BorderColor = Color.FromArgb(254, 202, 202),
            Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(6), LogicalToDeviceUnits(10), LogicalToDeviceUnits(6))
        };
        _serviceErrorBanner = UiHelpers.CreateLabel(string.Empty, 8.5F, FontStyle.Regular, Color.FromArgb(153, 27, 27));
        _serviceErrorBanner.Dock = DockStyle.Top;
        _serviceErrorCard.Controls.Add(_serviceErrorBanner);

        var splitHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, LogicalToDeviceUnits(8), 0, 0)
        };

        _serviceSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = LogicalToDeviceUnits(8),
            BackColor = Color.FromArgb(243, 245, 249)
        };
        _serviceSplit.SizeChanged += (_, _) => TryInitializeServiceSplit();

        _serviceGrid = new BufferedDataGridView { Dock = DockStyle.Fill };
        _serviceGrid.Columns.AddRange([
            CreateColumn("DisplayName", "Display Name", 220, DataGridViewContentAlignment.MiddleLeft, DataGridViewAutoSizeColumnMode.Fill),
            CreateColumn("ServiceName", "Service Name", 150, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("Status", "Status", 96, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("StartupType", "Startup Type", 115, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("ServiceType", "Type", 135, DataGridViewContentAlignment.MiddleLeft),
            CreateColumn("CanStop", "Can Stop", 82, DataGridViewContentAlignment.MiddleCenter)
        ]);
        _serviceGrid.SelectionChanged += (_, _) => UpdateSelectedServiceDetails();

        var serviceGridCard = new ModernCardPanel { Dock = DockStyle.Fill, Padding = new Padding(1) };
        serviceGridCard.Controls.Add(_serviceGrid);
        _serviceSplit.Panel1.Controls.Add(serviceGridCard);

        var serviceDetailCard = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(LogicalToDeviceUnits(14))
        };

        _serviceDetailHeader = UiHelpers.CreateLabel(
            "Select a service to view read-only details",
            11F,
            FontStyle.Bold,
            Color.FromArgb(15, 23, 42));
        _serviceDetailHeader.Dock = DockStyle.Top;
        _serviceDetailHeader.AutoEllipsis = true;
        _serviceDetailHeader.Padding = new Padding(0, 0, 0, LogicalToDeviceUnits(8));

        _serviceDetailsBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(30, 41, 59),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            Text = "Choose a Windows service from the list to inspect its status, startup mode, and service dependency graph."
        };

        serviceDetailCard.Controls.Add(_serviceDetailsBox);
        serviceDetailCard.Controls.Add(_serviceDetailHeader);
        _serviceSplit.Panel2.Controls.Add(serviceDetailCard);

        splitHost.Controls.Add(_serviceSplit);
        page.Controls.Add(splitHost);
        page.Controls.Add(_serviceErrorCard);
        page.Controls.Add(bannerCard);
        return page;
    }

    private Panel BuildHelpPage()
    {
        var page = new Panel { BackColor = Color.FromArgb(243, 245, 249) };
        var card = new ModernCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(LogicalToDeviceUnits(18))
        };

        var box = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(15, 23, 42),
            Font = new Font("Segoe UI", 10F, FontStyle.Regular),
            DetectUrls = false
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

        card.Controls.Add(box);
        page.Controls.Add(card);
        return page;
    }

    private StatusStrip BuildStatusStrip()
    {
        var strip = new StatusStrip
        {
            BackColor = Color.White,
            SizingGrip = false,
            Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(3), LogicalToDeviceUnits(10), LogicalToDeviceUnits(3))
        };
        _statusMainLabel = new ToolStripStatusLabel("Ready — collecting local Windows telemetry...")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.FromArgb(51, 65, 85)
        };
        _statusRightLabel = new ToolStripStatusLabel("Local Only  •  Read-Only Services  •  Safe Termination Policy Active")
        {
            ForeColor = Color.FromArgb(100, 116, 139)
        };
        strip.Items.AddRange([_statusMainLabel, _statusRightLabel]);
        return strip;
    }

    private void ApplyGridColumnScaling()
    {
        ScaleGridColumns(_processGrid, [180, 78, 140, 78, 112, 112, 82, 76]);
        ScaleGridColumns(_serviceGrid, [220, 150, 96, 115, 135, 82]);
    }

    private void ScaleGridColumns(DataGridView grid, int[] logicalWidths)
    {
        for (int i = 0; i < Math.Min(grid.Columns.Count, logicalWidths.Length); i++)
        {
            int scaled = LogicalToDeviceUnits(logicalWidths[i]);
            grid.Columns[i].MinimumWidth = Math.Min(scaled, LogicalToDeviceUnits(64));
            if (grid.Columns[i].AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill)
            {
                grid.Columns[i].Width = scaled;
            }
            else
            {
                grid.Columns[i].MinimumWidth = scaled;
            }
        }
    }

    private void TryInitializeProcessSplit()
    {
        if (_processSplitInitialized || _processSplit.Width <= 0)
        {
            return;
        }

        int p1Min = LogicalToDeviceUnits(480);
        int p2Min = LogicalToDeviceUnits(320);
        if (_processSplit.Width > p1Min + p2Min + _processSplit.SplitterWidth)
        {
            ApplySafeSplitterDistance(_processSplit, (int)(_processSplit.Width * 0.63), p1Min, p2Min);
            _processSplitInitialized = true;
            SyncProcessDetailWrapWidths();
        }
    }

    private void TryInitializeServiceSplit()
    {
        if (_serviceSplitInitialized || _serviceSplit.Width <= 0)
        {
            return;
        }

        int p1Min = LogicalToDeviceUnits(480);
        int p2Min = LogicalToDeviceUnits(300);
        if (_serviceSplit.Width > p1Min + p2Min + _serviceSplit.SplitterWidth)
        {
            ApplySafeSplitterDistance(_serviceSplit, (int)(_serviceSplit.Width * 0.64), p1Min, p2Min);
            _serviceSplitInitialized = true;
        }
    }

    private void SyncProcessDetailWrapWidths()
    {
        if (_procDetailScroll is null || _procDetailsTable is null)
        {
            return;
        }

        int labelColWidth = LogicalToDeviceUnits(145);
        int maxWidth = Math.Max(LogicalToDeviceUnits(140), _procDetailScroll.ClientSize.Width - labelColWidth - LogicalToDeviceUnits(28));
        foreach (Label lbl in _detailValueLabels.Values)
        {
            lbl.MaximumSize = new Size(maxWidth, 0);
        }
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
        bool shouldRefreshServices = includeServices || (_activeTabIndex == 2 && _tickCounter % 5 == 0);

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
                _serviceErrorCard.Visible = !string.IsNullOrEmpty(svcError);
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
                $"{_allProcesses.Count} processes  •  {_allServices.Count} services  •  {snapshot.CapturedAtLocal:HH:mm:ss}";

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
            _cpuProgressBar.Percent = s.CpuTotalPercent.Value;
            _cpuKpiSubLabel.Text = s.CpuKernelPercent.HasValue && s.CpuUserPercent.HasValue
                ? $"Kernel: {s.CpuKernelPercent.Value:0.0}%  •  User: {s.CpuUserPercent.Value:0.0}%"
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
            _memProgressBar.Percent = s.MemoryUsagePercent.Value;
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
            ? $"Paged: {MetricFormatter.FormatBytes(s.KernelPagedBytes)}  •  Nonpaged: {MetricFormatter.FormatBytes(s.KernelNonpagedBytes)}"
            : "Kernel pool metrics unavailable";

        uint procDisplay = s.SystemProcessCount ?? (uint)_allProcesses.Count;
        _sysKpiValueLabel.Text = $"{procDisplay} Processes  •  {s.LogicalProcessorCount} Cores";
        _sysKpiSubLabel.Text = s.SystemThreadCount.HasValue && s.SystemHandleCount.HasValue
            ? $"Threads: {s.SystemThreadCount.Value:N0}  •  Handles: {s.SystemHandleCount.Value:N0}  •  Up: {MetricFormatter.FormatTimeSpan(s.SystemUptime)}"
            : $"Uptime: {MetricFormatter.FormatTimeSpan(s.SystemUptime)}";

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
                    row.DefaultCellStyle.ForeColor = Color.FromArgb(100, 116, 139);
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
            SetEndProcessButtonVisualState(false);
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
        _procHeaderLabel.Text = $"{d.Name}  (PID {d.Pid})";

        if (d.IsProtectedOrCritical)
        {
            _procProtectionCard.BackColor = Color.FromArgb(255, 251, 235);
            _procProtectionCard.BorderColor = Color.FromArgb(253, 230, 138);
            _procProtectionBanner.ForeColor = Color.FromArgb(146, 64, 14);
            _procProtectionBanner.Text = $"Protected / Critical Process: {d.ProtectionReason}";
            SetEndProcessButtonVisualState(false);
            _endProcessHintLabel.Text = "Termination is blocked for protected or critical Windows processes.";
        }
        else
        {
            _procProtectionCard.BackColor = Color.FromArgb(236, 253, 245);
            _procProtectionCard.BorderColor = Color.FromArgb(167, 243, 208);
            _procProtectionBanner.ForeColor = Color.FromArgb(6, 95, 70);
            _procProtectionBanner.Text = "Standard / Non-Critical Process: Eligible for user-confirmed termination (subject to Windows permissions).";
            SetEndProcessButtonVisualState(true);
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
        _procProtectionCard.BackColor = Color.FromArgb(248, 250, 252);
        _procProtectionCard.BorderColor = Color.FromArgb(226, 232, 240);
        _procProtectionBanner.ForeColor = Color.FromArgb(71, 85, 105);
        _procProtectionBanner.Text = "This process is no longer running.";
        SetEndProcessButtonVisualState(false);
        _endProcessHintLabel.Text = "The selected process has exited.";
    }

    private void SetEndProcessButtonVisualState(bool enabled)
    {
        _endProcessButton.Enabled = enabled;
        _endProcessButton.BackColor = enabled
            ? Color.FromArgb(220, 38, 38)
            : Color.FromArgb(226, 232, 240);
        _endProcessButton.ForeColor = enabled
            ? Color.White
            : Color.FromArgb(100, 116, 139);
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

        SetEndProcessButtonVisualState(false);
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
        _pauseResumeButton.BackColor = _isPaused ? Color.FromArgb(239, 246, 255) : Color.White;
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

        Label keyLabel = UiHelpers.CreateLabel(key + ":", 8.5F, FontStyle.Bold, Color.FromArgb(71, 85, 105));
        keyLabel.Margin = new Padding(0, 4, 12, 4);

        Label valLabel = UiHelpers.CreateLabel("—", 8.5F, FontStyle.Regular, Color.FromArgb(15, 23, 42));
        valLabel.Margin = new Padding(0, 4, 0, 4);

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
