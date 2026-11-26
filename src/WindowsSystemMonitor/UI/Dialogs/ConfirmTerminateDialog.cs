using WindowsSystemMonitor.Models;

namespace WindowsSystemMonitor.UI.Dialogs;

/// <summary>
/// Explicit confirmation modal required before requesting process termination.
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
        BackColor = Color.White;
        Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        ClientSize = new Size(520, 325);

        var iconBox = new PictureBox
        {
            Image = SystemIcons.Warning.ToBitmap(),
            SizeMode = PictureBoxSizeMode.AutoSize,
            Location = new Point(20, 20)
        };

        var titleLabel = new Label
        {
            Text = $"Terminate '{detail.Name}' (PID {detail.Pid})?",
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            ForeColor = Color.FromArgb(153, 27, 27),
            Location = new Point(66, 20),
            Size = new Size(430, 28),
            AutoEllipsis = true
        };

        var subtitleLabel = new Label
        {
            Text = "Please review the process details and risks before continuing.",
            ForeColor = Color.FromArgb(71, 85, 105),
            Location = new Point(66, 48),
            Size = new Size(430, 22)
        };

        var metaPanel = new Panel
        {
            Location = new Point(20, 82),
            Size = new Size(480, 74),
            BackColor = Color.FromArgb(248, 250, 252),
            BorderStyle = BorderStyle.FixedSingle
        };

        var metaLabel = new Label
        {
            Location = new Point(10, 8),
            Size = new Size(458, 58),
            ForeColor = Color.FromArgb(30, 41, 59),
            Text =
                $"Process: {detail.Name}   |   PID: {detail.Pid}   |   Session: {detail.SessionId?.ToString() ?? "N/A"}\n" +
                $"Working Set: {MetricFormatter.FormatMegabytes(detail.WorkingSetBytes)}   |   Status: {detail.Status}\n" +
                $"Executable: {detail.ExecutablePath}",
            AutoEllipsis = true
        };
        metaPanel.Controls.Add(metaLabel);

        var warningPanel = new Panel
        {
            Location = new Point(20, 168),
            Size = new Size(480, 96),
            BackColor = Color.FromArgb(254, 242, 242),
            BorderStyle = BorderStyle.FixedSingle
        };

        var warningLabel = new Label
        {
            Location = new Point(10, 8),
            Size = new Size(458, 80),
            ForeColor = Color.FromArgb(127, 29, 29),
            Text =
                "• Data Loss Risk: Terminating a process forces it to exit immediately without saving open documents, flushing buffers, or closing connections. Unsaved work will be lost.\n" +
                "• Access Permissions: Windows may deny termination if the target runs with elevated privileges, under SYSTEM, or as a protected process."
        };
        warningPanel.Controls.Add(warningLabel);

        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(284, 278),
            Size = new Size(100, 32),
            TabIndex = 0
        };

        var terminateButton = new Button
        {
            Text = "Terminate Process",
            DialogResult = DialogResult.OK,
            Location = new Point(392, 278),
            Size = new Size(128, 32),
            BackColor = Color.FromArgb(185, 28, 28),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            TabIndex = 1
        };
        terminateButton.FlatAppearance.BorderSize = 0;

        Controls.AddRange([iconBox, titleLabel, subtitleLabel, metaPanel, warningPanel, cancelButton, terminateButton]);

        // Cancel is set as both CancelButton and initial focus so accidental Enter never terminates.
        CancelButton = cancelButton;
        AcceptButton = null;
    }
}
