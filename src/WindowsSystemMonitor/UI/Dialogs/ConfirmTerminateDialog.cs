using WindowsSystemMonitor.Models;
using WindowsSystemMonitor.UI.Controls;

namespace WindowsSystemMonitor.UI.Dialogs;

/// <summary>
/// High-DPI responsive confirmation modal required before requesting process termination.
/// Explains data-loss risks and Windows permission/access-denied behavior.
/// </summary>
internal sealed class ConfirmTerminateDialog : Form
{
    public ConfirmTerminateDialog(ProcessDetailInfo detail)
    {
        Text = "Confirm Process Termination";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(248, 250, 252);
        Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        int wrapWidth = LogicalToDeviceUnits(480);

        var root = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(LogicalToDeviceUnits(20))
        };

        // Header
        var headerRow = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(12))
        };

        var iconBox = new PictureBox
        {
            Image = SystemIcons.Warning.ToBitmap(),
            SizeMode = PictureBoxSizeMode.AutoSize,
            Margin = new Padding(0, 2, LogicalToDeviceUnits(12), 0)
        };

        var titleStack = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2
        };

        Label titleLabel = UiHelpers.CreateLabel(
            $"Terminate '{detail.Name}' (PID {detail.Pid})?",
            12F,
            FontStyle.Bold,
            Color.FromArgb(153, 27, 27));
        titleLabel.MaximumSize = new Size(wrapWidth - LogicalToDeviceUnits(48), 0);

        Label subtitleLabel = UiHelpers.CreateLabel(
            "Review the process details and OS risks below before confirming.",
            9F,
            FontStyle.Regular,
            Color.FromArgb(71, 85, 105));
        subtitleLabel.MaximumSize = new Size(wrapWidth - LogicalToDeviceUnits(48), 0);

        titleStack.Controls.Add(titleLabel, 0, 0);
        titleStack.Controls.Add(subtitleLabel, 0, 1);
        headerRow.Controls.Add(iconBox, 0, 0);
        headerRow.Controls.Add(titleStack, 1, 0);

        // Process Metadata Card
        var metaCard = new ModernCardPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(LogicalToDeviceUnits(12)),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(12)),
            MinimumSize = new Size(wrapWidth, 0)
        };

        Label metaLabel = UiHelpers.CreateLabel(
            $"Process: {detail.Name}   |   PID: {detail.Pid}   |   Session: {detail.SessionId?.ToString() ?? "N/A"}\n" +
            $"Working Set: {MetricFormatter.FormatMegabytes(detail.WorkingSetBytes)}   |   Status: {detail.Status}\n" +
            $"Executable: {detail.ExecutablePath}",
            9F,
            FontStyle.Regular,
            Color.FromArgb(30, 41, 59));
        metaLabel.MaximumSize = new Size(wrapWidth - LogicalToDeviceUnits(24), 0);
        metaLabel.Dock = DockStyle.Top;
        metaCard.Controls.Add(metaLabel);

        // Risk Warning Card
        var warnCard = new ModernCardPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(254, 242, 242),
            BorderColor = Color.FromArgb(254, 202, 202),
            AccentColor = Color.FromArgb(220, 38, 38),
            Padding = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(14), LogicalToDeviceUnits(12), LogicalToDeviceUnits(12)),
            Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(16)),
            MinimumSize = new Size(wrapWidth, 0)
        };

        Label warnLabel = UiHelpers.CreateLabel(
            "• Data Loss Risk: Terminating a process stops it immediately without saving open files or flushing buffers. Unsaved work will be lost.\n\n" +
            "• Access Permissions: Windows may deny termination if the target process runs as Administrator, SYSTEM, or as a Protected Process.",
            9F,
            FontStyle.Regular,
            Color.FromArgb(127, 29, 29));
        warnLabel.MaximumSize = new Size(wrapWidth - LogicalToDeviceUnits(24), 0);
        warnLabel.Dock = DockStyle.Top;
        warnCard.Controls.Add(warnLabel);

        // Action Buttons
        var buttonBar = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };

        var cancelButton = UiHelpers.CreateSecondaryButton("Cancel");
        cancelButton.DialogResult = DialogResult.Cancel;
        cancelButton.MinimumSize = new Size(LogicalToDeviceUnits(100), LogicalToDeviceUnits(34));
        cancelButton.TabIndex = 0;

        var terminateButton = new Button
        {
            Text = "Terminate Process",
            UseMnemonic = false,
            DialogResult = DialogResult.OK,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(LogicalToDeviceUnits(145), LogicalToDeviceUnits(34)),
            Padding = new Padding(14, 6, 14, 6),
            Margin = new Padding(0, 0, LogicalToDeviceUnits(8), 0),
            BackColor = Color.FromArgb(185, 28, 28),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabIndex = 1
        };
        terminateButton.FlatAppearance.BorderSize = 0;

        buttonBar.Controls.Add(cancelButton);
        buttonBar.Controls.Add(terminateButton);

        root.Controls.Add(headerRow, 0, 0);
        root.Controls.Add(metaCard, 0, 1);
        root.Controls.Add(warnCard, 0, 2);
        root.Controls.Add(buttonBar, 0, 3);

        Controls.Add(root);

        // Cancel is both CancelButton and first focus so accidental Enter never kills a process.
        CancelButton = cancelButton;
        AcceptButton = null;
    }
}
