namespace WindowsSystemMonitor.UI.Controls;

/// <summary>
/// DataGridView with double buffering enabled and modern flat styling to eliminate flicker
/// during periodic live updates and scale cleanly on High-DPI screens.
/// </summary>
internal sealed class BufferedDataGridView : DataGridView
{
    public BufferedDataGridView()
    {
        DoubleBuffered = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AutoGenerateColumns = false;
        MultiSelect = false;
        ReadOnly = true;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        BackgroundColor = Color.White;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        GridColor = Color.FromArgb(241, 245, 249);
        EnableHeadersVisualStyles = false;

        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(248, 250, 252),
            ForeColor = Color.FromArgb(71, 85, 105),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Padding = new Padding(8, 6, 8, 6),
            SelectionBackColor = Color.FromArgb(241, 245, 249),
            SelectionForeColor = Color.FromArgb(51, 65, 85)
        };
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.White,
            ForeColor = Color.FromArgb(15, 23, 42),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Padding = new Padding(8, 4, 8, 4),
            SelectionBackColor = Color.FromArgb(239, 246, 255),
            SelectionForeColor = Color.FromArgb(30, 58, 138)
        };
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(250, 252, 255),
            ForeColor = Color.FromArgb(15, 23, 42),
            SelectionBackColor = Color.FromArgb(239, 246, 255),
            SelectionForeColor = Color.FromArgb(30, 58, 138)
        };
    }

    public void ApplyDpiMetrics()
    {
        ColumnHeadersHeight = LogicalToDeviceUnits(38);
        RowTemplate.Height = LogicalToDeviceUnits(32);
    }
}
