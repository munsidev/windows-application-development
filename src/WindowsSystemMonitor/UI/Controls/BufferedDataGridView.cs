namespace WindowsSystemMonitor.UI.Controls;

/// <summary>
/// DataGridView with double buffering enabled to eliminate flicker during periodic live updates.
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
        GridColor = Color.FromArgb(232, 236, 242);
        EnableHeadersVisualStyles = false;

        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(244, 246, 250),
            ForeColor = Color.FromArgb(35, 45, 62),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Padding = new Padding(6, 6, 6, 6),
            SelectionBackColor = Color.FromArgb(234, 238, 245),
            SelectionForeColor = Color.FromArgb(35, 45, 62)
        };
        ColumnHeadersHeight = 32;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.White,
            ForeColor = Color.FromArgb(30, 35, 45),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Padding = new Padding(6, 3, 6, 3),
            SelectionBackColor = Color.FromArgb(219, 234, 254),
            SelectionForeColor = Color.FromArgb(18, 42, 78)
        };
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(250, 251, 253),
            ForeColor = Color.FromArgb(30, 35, 45),
            SelectionBackColor = Color.FromArgb(219, 234, 254),
            SelectionForeColor = Color.FromArgb(18, 42, 78)
        };
        RowTemplate.Height = 26;
    }
}
