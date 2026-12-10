using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FcoTool;

internal static class DwmHelper
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void EnableDarkTitleBar(IntPtr hwnd)
    {
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
        }
        catch { }
    }
}

internal static class UiTheme
{
    public static readonly Color BgWindow = Color.FromArgb(15, 19, 28);
    public static readonly Color BgSidebar = Color.FromArgb(19, 24, 36);
    public static readonly Color BgCard = Color.FromArgb(24, 30, 44);
    public static readonly Color BgInput = Color.FromArgb(14, 18, 26);
    public static readonly Color BorderSubtle = Color.FromArgb(42, 52, 72);
    public static readonly Color NavHover = Color.FromArgb(30, 38, 56);
    public static readonly Color NavActive = Color.FromArgb(34, 46, 70);

    public static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
    public static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);
    public static readonly Color AccentPurple = Color.FromArgb(139, 92, 246);
    public static readonly Color AccentRed = Color.FromArgb(239, 68, 68);
    public static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);
    public static readonly Color BtnNeutral = Color.FromArgb(44, 54, 74);

    public static readonly Color TextPrimary = Color.FromArgb(238, 242, 249);
    public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
    public static readonly Color TextDim = Color.FromArgb(100, 116, 139);

    public static GraphicsPath CreateRoundedRect(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class RoundedCard : Panel
{
    public int Radius { get; set; } = 10;
    public Color FillColor { get; set; } = UiTheme.BgCard;
    public Color BorderColor { get; set; } = UiTheme.BorderSubtle;

    public RoundedCard()
    {
        DoubleBuffered = true;
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiTheme.CreateRoundedRect(rect, Radius);
        using var fill = new SolidBrush(FillColor);
        using var pen = new Pen(BorderColor, 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(pen, path);
    }
}

internal sealed class RoundedButton : Button
{
    private bool _hovered;
    public int Radius { get; set; } = 8;
    public Color NormalColor { get; set; } = UiTheme.AccentBlue;
    public Color HoverColor { get; set; } = Color.FromArgb(77, 146, 255);

    public RoundedButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        ForeColor = Color.White;
        Font = new Font("Segoe UI Semibold", 9.3f);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color clearBg = Parent is RoundedCard rc ? rc.FillColor : (Parent?.BackColor ?? UiTheme.BgCard);
        if (clearBg.A == 0) clearBg = UiTheme.BgCard;
        e.Graphics.Clear(clearBg);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = UiTheme.CreateRoundedRect(rect, Radius);
        using var brush = new SolidBrush(_hovered ? HoverColor : NormalColor);
        e.Graphics.FillPath(brush, path);

        int textOffsetX = 0;
        if (Image != null)
        {
            int iy = (Height - Image.Height) / 2;
            int ix = 10;
            e.Graphics.DrawImage(Image, ix, iy, Image.Width, Image.Height);
            textOffsetX = Image.Width + 6;
        }

        var textRect = new Rectangle(textOffsetX, 0, Width - textOffsetX, Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textRect, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}

internal sealed class SidebarNavButton : Button
{
    private bool _hovered;
    public bool IsActive { get; set; }
    public string HotkeyTag { get; set; } = string.Empty;
    public Color AccentColor { get; set; } = UiTheme.AccentBlue;

    public SidebarNavButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        Height = 40;
        ForeColor = UiTheme.TextSecondary;
        Font = new Font("Segoe UI Semibold", 9.5f);
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(UiTheme.BgSidebar);

        var rect = new Rectangle(6, 2, Width - 12, Height - 4);
        if (IsActive || _hovered)
        {
            using var path = UiTheme.CreateRoundedRect(rect, 8);
            using var bg = new SolidBrush(IsActive ? UiTheme.NavActive : UiTheme.NavHover);
            e.Graphics.FillPath(bg, path);
        }

        if (IsActive)
        {
            using var bar = new SolidBrush(AccentColor);
            e.Graphics.FillRectangle(bar, 6, 9, 3, Height - 18);
        }

        Color textCol = IsActive ? UiTheme.TextPrimary : (_hovered ? UiTheme.TextPrimary : UiTheme.TextSecondary);
        var textRect = new Rectangle(18, 0, Width - 58, Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textRect, textCol,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (!string.IsNullOrEmpty(HotkeyTag))
        {
            var tagRect = new Rectangle(Width - 44, (Height - 18) / 2, 30, 18);
            using var tagPath = UiTheme.CreateRoundedRect(tagRect, 4);
            using var tagBg = new SolidBrush(Color.FromArgb(30, 41, 59));
            e.Graphics.FillPath(tagBg, tagPath);
            using var tagFont = new Font("Consolas", 7.8f, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, HotkeyTag, tagFont, tagRect,
                IsActive ? AccentColor : UiTheme.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
