using System.Drawing.Drawing2D;

namespace WindowsSystemMonitor.UI.Controls;

/// <summary>
/// Lightweight double-buffered GDI+ line/area chart for displaying rolling 0-100% CPU and Memory history.
/// </summary>
internal sealed class MetricsHistoryChart : Control
{
    private IReadOnlyList<double> _primarySeries = Array.Empty<double>();
    private IReadOnlyList<double> _secondarySeries = Array.Empty<double>();
    private string _title = "Utilization";
    private string _primaryLabel = "Total";
    private string _secondaryLabel = string.Empty;
    private Color _primaryColor = Color.FromArgb(37, 99, 235);
    private Color _secondaryColor = Color.FromArgb(220, 38, 38);
    private int _maxCapacity = 60;

    public MetricsHistoryChart()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw,
            true);
        BackColor = Color.White;
        MinimumSize = new Size(220, 140);
    }

    public void Configure(
        string title,
        string primaryLabel,
        Color primaryColor,
        string secondaryLabel = "",
        Color? secondaryColor = null,
        int maxCapacity = 60)
    {
        _title = title;
        _primaryLabel = primaryLabel;
        _primaryColor = primaryColor;
        _secondaryLabel = secondaryLabel;
        _secondaryColor = secondaryColor ?? Color.FromArgb(220, 38, 38);
        _maxCapacity = Math.Max(10, maxCapacity);
        Invalidate();
    }

    public void UpdateValues(IReadOnlyList<double> primaryValues, IReadOnlyList<double>? secondaryValues = null)
    {
        _primarySeries = primaryValues;
        _secondarySeries = secondaryValues ?? Array.Empty<double>();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle bounds = ClientRectangle;
        if (bounds.Width < 40 || bounds.Height < 40)
        {
            return;
        }

        using var borderPen = new Pen(Color.FromArgb(220, 226, 235), 1f);
        g.DrawRectangle(borderPen, 0, 0, bounds.Width - 1, bounds.Height - 1);

        int padLeft = 40;
        int padRight = 14;
        int padTop = 34;
        int padBottom = 24;

        var plotRect = new Rectangle(
            padLeft,
            padTop,
            Math.Max(10, bounds.Width - padLeft - padRight),
            Math.Max(10, bounds.Height - padTop - padBottom));

        using var titleFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        using var labelFont = new Font("Segoe UI", 8F, FontStyle.Regular);
        using var titleBrush = new SolidBrush(Color.FromArgb(30, 41, 59));
        using var mutedBrush = new SolidBrush(Color.FromArgb(100, 116, 139));
        using var plotBgBrush = new SolidBrush(Color.FromArgb(248, 250, 252));

        g.FillRectangle(plotBgBrush, plotRect);
        g.DrawRectangle(borderPen, plotRect);

        // Header title and latest value readout
        g.DrawString(_title, titleFont, titleBrush, 12, 9);
        if (_primarySeries.Count > 0)
        {
            double latest = _primarySeries[^1];
            string readout = string.IsNullOrEmpty(_secondaryLabel) || _secondarySeries.Count == 0
                ? $"{_primaryLabel}: {latest:0.0}%"
                : $"{_primaryLabel}: {latest:0.0}%   {_secondaryLabel}: {_secondarySeries[^1]:0.0}%";
            SizeF size = g.MeasureString(readout, labelFont);
            g.DrawString(readout, labelFont, titleBrush, bounds.Width - size.Width - 12, 11);
        }
        else
        {
            const string waitingText = "Collecting baseline...";
            SizeF size = g.MeasureString(waitingText, labelFont);
            g.DrawString(waitingText, labelFont, mutedBrush, bounds.Width - size.Width - 12, 11);
        }

        // Horizontal 0%, 25%, 50%, 75%, 100% grid lines
        using var gridPen = new Pen(Color.FromArgb(226, 232, 240), 1f) { DashStyle = DashStyle.Dot };
        for (int pct = 0; pct <= 100; pct += 25)
        {
            float y = plotRect.Bottom - (pct / 100f) * plotRect.Height;
            if (pct > 0 && pct < 100)
            {
                g.DrawLine(gridPen, plotRect.Left, y, plotRect.Right, y);
            }

            string pctLabel = $"{pct}%";
            SizeF lblSize = g.MeasureString(pctLabel, labelFont);
            g.DrawString(pctLabel, labelFont, mutedBrush, plotRect.Left - lblSize.Width - 4, y - lblSize.Height / 2f);
        }

        // Vertical grid lines
        for (int i = 1; i < 6; i++)
        {
            float x = plotRect.Left + (plotRect.Width * i / 6f);
            g.DrawLine(gridPen, x, plotRect.Top, x, plotRect.Bottom);
        }

        DrawSeries(g, plotRect, _primarySeries, _primaryColor, fillArea: true, dashed: false);

        if (_secondarySeries.Count >= 2 && !string.IsNullOrEmpty(_secondaryLabel))
        {
            DrawSeries(g, plotRect, _secondarySeries, _secondaryColor, fillArea: false, dashed: true);
        }

        string footerLeft = $"History: last {_maxCapacity} samples";
        g.DrawString(footerLeft, labelFont, mutedBrush, plotRect.Left, plotRect.Bottom + 4);
    }

    private void DrawSeries(
        Graphics g,
        Rectangle plotRect,
        IReadOnlyList<double> values,
        Color color,
        bool fillArea,
        bool dashed)
    {
        if (values.Count < 2)
        {
            return;
        }

        int count = Math.Min(values.Count, _maxCapacity);
        int startIndex = values.Count - count;
        var points = new PointF[count];

        float stepX = (float)plotRect.Width / Math.Max(1, _maxCapacity - 1);
        int offsetSamples = _maxCapacity - count;

        for (int i = 0; i < count; i++)
        {
            double clamped = Math.Clamp(values[startIndex + i], 0.0, 100.0);
            float x = plotRect.Left + (offsetSamples + i) * stepX;
            float y = plotRect.Bottom - (float)(clamped / 100.0) * plotRect.Height;
            points[i] = new PointF(x, y);
        }

        if (fillArea)
        {
            using var areaPath = new GraphicsPath();
            areaPath.AddLine(points[0].X, plotRect.Bottom, points[0].X, points[0].Y);
            areaPath.AddLines(points);
            areaPath.AddLine(points[^1].X, points[^1].Y, points[^1].X, plotRect.Bottom);
            areaPath.CloseFigure();

            using var fillBrush = new SolidBrush(Color.FromArgb(40, color.R, color.G, color.B));
            g.FillPath(fillBrush, areaPath);
        }

        using var linePen = new Pen(color, dashed ? 1.5f : 2.0f);
        if (dashed)
        {
            linePen.DashStyle = DashStyle.Dash;
        }

        g.DrawLines(linePen, points);
    }
}
