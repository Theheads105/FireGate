#if WINDOWS_GUI
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FireGate.Gui;

internal static class UiPalette
{
    public static readonly Color WindowBg = Color.FromArgb(241, 245, 249);      // #F1F5F9
    public static readonly Color HeaderDark = Color.FromArgb(11, 21, 40);       // #0B1528
    public static readonly Color CyanAccent = Color.FromArgb(56, 189, 248);     // #38BDF8
    public static readonly Color OrangeBadge = Color.FromArgb(217, 93, 22);     // #D95D16
    public static readonly Color GreenBtn = Color.FromArgb(22, 163, 74);        // #16A34A
    public static readonly Color BlueBtn = Color.FromArgb(37, 99, 235);         // #2563EB

    // Row states (White = Unconfigured, Mint Green = Protected, Warm Amber = Quarantined)
    public static readonly Color CardWhiteBg = Color.White;
    public static readonly Color CardWhiteBorder = Color.FromArgb(203, 213, 225);

    public static readonly Color CardGreenBg = Color.FromArgb(236, 253, 245);   // #ECFDF5
    public static readonly Color CardGreenBorder = Color.FromArgb(52, 211, 153);// #34D399
    public static readonly Color CardGreenText = Color.FromArgb(21, 128, 61);

    public static readonly Color CardAmberBg = Color.FromArgb(255, 243, 224);   // #FFF3E0
    public static readonly Color CardAmberBorder = Color.FromArgb(249, 115, 22);// #F97316
    public static readonly Color CardAmberText = Color.FromArgb(194, 65, 12);

    public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);
    public static readonly Color TextSecondary = Color.FromArgb(71, 85, 105);
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);
}

internal static class GraphicsHelpers
{
    public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (bounds.Width <= 0 || bounds.Height <= 0) return path;
        var d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (d <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Icon LoadEmbeddedAppIcon()
    {
        using var s = typeof(GraphicsHelpers).Assembly.GetManifestResourceStream("firegate.ico");
        if (s is not null) return new Icon(s);
        return SystemIcons.Shield;
    }

    public static Image? LoadEmbeddedLogoPng()
    {
        using var s = typeof(GraphicsHelpers).Assembly.GetManifestResourceStream("firegate-logo.png");
        if (s is not null) return Image.FromStream(s);
        return null;
    }
}

internal static class WindowsStartupHelper
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FireGate";

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var val = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetStartupEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null) return;
            if (enable)
            {
                var exePath = Environment.ProcessPath ?? Application.ExecutablePath;
                key.SetValue(ValueName, $"\"{exePath}\" --tray");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry errors
        }
    }
}

internal sealed class RoundedPanel : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius { get; set; } = 10;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = Color.White;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = UiPalette.CardWhiteBorder;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float BorderWidth { get; set; } = 1.2f;

    public RoundedPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = GraphicsHelpers.CreateRoundedRect(rect, CornerRadius);
        using var brush = new SolidBrush(FillColor);
        e.Graphics.FillPath(brush, path);
        if (BorderWidth > 0)
        {
            using var pen = new Pen(BorderColor, BorderWidth);
            e.Graphics.DrawPath(pen, path);
        }
        base.OnPaint(e);
    }
}

internal sealed class PillButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = UiPalette.BlueBtn;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverColor { get; set; } = Color.FromArgb(29, 78, 216);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderStrokeColor { get; set; } = Color.Transparent;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius { get; set; } = 7;
    private bool _hovered;

    public PillButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI Semibold", 9.5f);
        ForeColor = Color.White;
        BackColor = Color.Transparent;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        pevent.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        pevent.Graphics.Clear(Parent?.BackColor ?? UiPalette.WindowBg);

        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = GraphicsHelpers.CreateRoundedRect(rect, CornerRadius);
        using var brush = new SolidBrush(_hovered ? HoverColor : FillColor);
        pevent.Graphics.FillPath(brush, path);

        if (BorderStrokeColor != Color.Transparent)
        {
            using var pen = new Pen(BorderStrokeColor, 1.2f);
            pevent.Graphics.DrawPath(pen, path);
        }

        TextRenderer.DrawText(
            pevent.Graphics,
            Text,
            Font,
            rect,
            ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}
#endif
