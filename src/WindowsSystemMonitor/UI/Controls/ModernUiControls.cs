using System.Drawing.Drawing2D;

namespace WindowsSystemMonitor.UI.Controls;

/// <summary>
/// Clean card surface with a soft hairline border and optional left/top accent stripe,
/// replacing legacy WinForms FixedSingle black borders.
/// </summary>
internal sealed class ModernCardPanel : Panel
{
    public Color BorderColor { get; set; } = Color.FromArgb(226, 232, 240);
    public Color AccentColor { get; set; } = Color.Empty;
    public int AccentThickness { get; set; } = 3;

    public ModernCardPanel()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw,
            true);
        BackColor = Color.White;
        BorderStyle = BorderStyle.None;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;

        if (AccentColor != Color.Empty)
        {
            int stripeHeight = LogicalToDeviceUnits(AccentThickness);
            using var accentBrush = new SolidBrush(AccentColor);
            g.FillRectangle(accentBrush, 0, 0, ClientSize.Width, stripeHeight);
        }

        using var borderPen = new Pen(BorderColor, 1f);
        g.DrawRectangle(borderPen, 0, 0, Math.Max(0, ClientSize.Width - 1), Math.Max(0, ClientSize.Height - 1));
    }
}

/// <summary>
/// Smooth flat progress bar for Windows 11-style KPI utilization cards.
/// </summary>
internal sealed class ModernProgressBar : Control
{
    private double _percent;

    public Color TrackColor { get; set; } = Color.FromArgb(226, 232, 240);
    public Color FillColor { get; set; } = Color.FromArgb(37, 99, 235);

    public double Percent
    {
        get => _percent;
        set
        {
            double clamped = Math.Clamp(value, 0.0, 100.0);
            if (Math.Abs(_percent - clamped) > 0.05)
            {
                _percent = clamped;
                Invalidate();
            }
        }
    }

    public ModernProgressBar()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
            | ControlStyles.UserPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw,
            true);
        BackColor = Color.White;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 2 || h <= 2)
        {
            return;
        }

        using var trackBrush = new SolidBrush(TrackColor);
        g.FillRectangle(trackBrush, 0, 0, w, h);

        int fillWidth = (int)Math.Round(w * (_percent / 100.0));
        if (fillWidth > 0)
        {
            using var fillBrush = new SolidBrush(FillColor);
            g.FillRectangle(fillBrush, 0, 0, Math.Min(w, fillWidth), h);
        }
    }
}

/// <summary>
/// Flat navigation tab button with a bottom active indicator bar.
/// </summary>
internal sealed class ModernNavTabButton : Button
{
    private bool _isActive;

    public Color ActiveAccentColor { get; set; } = Color.FromArgb(37, 99, 235);

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                ForeColor = value ? Color.FromArgb(15, 23, 42) : Color.FromArgb(100, 116, 139);
                Font = new Font("Segoe UI", 9.5F, value ? FontStyle.Bold : FontStyle.Regular);
                Invalidate();
            }
        }
    }

    public ModernNavTabButton(string text)
    {
        Text = text;
        UseMnemonic = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.FromArgb(241, 245, 249);
        FlatAppearance.MouseDownBackColor = Color.FromArgb(226, 232, 240);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(100, 116, 139);
        Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 6, 0);
        Padding = new Padding(14, 10, 14, 12);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_isActive)
        {
            int barHeight = Math.Max(2, LogicalToDeviceUnits(3));
            using var brush = new SolidBrush(ActiveAccentColor);
            e.Graphics.FillRectangle(brush, 8, ClientSize.Height - barHeight, Math.Max(0, ClientSize.Width - 16), barHeight);
        }
    }
}

internal static class UiHelpers
{
    public static Label CreateLabel(
        string text,
        float fontSize = 9F,
        FontStyle style = FontStyle.Regular,
        Color? foreColor = null)
    {
        return new Label
        {
            Text = text,
            UseMnemonic = false,
            AutoSize = true,
            Font = new Font("Segoe UI", fontSize, style),
            ForeColor = foreColor ?? Color.FromArgb(15, 23, 42)
        };
    }

    public static Button CreateSecondaryButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            UseMnemonic = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(30, 41, 59),
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            Cursor = Cursors.Hand,
            Padding = new Padding(10, 4, 10, 4)
        };
        btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(248, 250, 252);
        btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(241, 245, 249);
        return btn;
    }
}
