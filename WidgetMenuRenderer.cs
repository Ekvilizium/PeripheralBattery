using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

enum MenuIcon { Devices, Refresh, Visibility, Order, Charge, Alert, Startup, Copy, Exit, Search, Settings, Filter }

sealed class WidgetMenuRenderer : ToolStripProfessionalRenderer
{
    internal static readonly Color Background = Color.FromArgb(22, 25, 30);
    internal static readonly Color Surface = Color.FromArgb(32, 36, 43);
    internal static readonly Color Border = Color.FromArgb(52, 58, 69);
    internal static readonly Color Text = Color.FromArgb(240, 243, 248);
    internal static readonly Color Muted = Color.FromArgb(170, 178, 192);
    internal static readonly Color Accent = Color.FromArgb(126, 232, 184);
    internal static readonly Color Warning = Color.FromArgb(255, 188, 140);
    private static readonly Color Selection = Color.FromArgb(42, 48, 57);
    private static readonly Color Danger = Color.FromArgb(255, 161, 156);

    internal static void StyleCaption(IntPtr window)
    {
        if (SystemInformation.HighContrast || !WindowsCompatibility.SupportsCaptionColors) return;
        int caption = ColorTranslator.ToWin32(Background);
        int title = ColorTranslator.ToWin32(Text);
        DwmSetWindowAttribute(window, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
        DwmSetWindowAttribute(window, 36, ref title, sizeof(int)); // DWMWA_TEXT_COLOR
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Style(ToolStripDropDownMenu popup, Font font)
    {
        popup.Font = font;
        popup.ShowImageMargin = true;
        popup.ShowCheckMargin = false;
        var renderer = new WidgetMenuRenderer();
        popup.Opening += delegate
        {
            bool custom = !SystemInformation.HighContrast;
            popup.Renderer = custom ? (ToolStripRenderer)renderer : new ToolStripSystemRenderer();
            popup.ShowCheckMargin = !custom;
            int scale = popup.DeviceDpi;
            foreach (ToolStripItem item in popup.Items)
            {
                if (item is ToolStripSeparator) continue;
                item.Padding = custom ? new Padding(0, 6 * scale / 96, 44 * scale / 96, 6 * scale / 96) : Padding.Empty;
            }
            var textWidth = popup.Items.OfType<ToolStripMenuItem>()
                .Select(item => TextRenderer.MeasureText(item.Text, item.Font, Size.Empty, TextFormatFlags.SingleLine).Width)
                .DefaultIfEmpty().Max();
            popup.MinimumSize = custom ? new Size(textWidth + 100 * scale / 96, 0) : Size.Empty;
            Shape(popup);
        };
        popup.SizeChanged += delegate { Shape(popup); };
    }

    private static void Shape(ToolStripDropDownMenu popup)
    {
        if (popup.Width < 3 || popup.Height < 3) return;
        var old = popup.Region;
        if (SystemInformation.HighContrast) popup.Region = null;
        else
        {
            using (var path = Rounded(new RectangleF(0, 0, popup.Width, popup.Height), 11 * popup.DeviceDpi / 96f))
                popup.Region = new Region(path);
        }
        if (old != null) old.Dispose();
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using (var brush = new SolidBrush(Background)) e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Border))
        using (var path = Rounded(new RectangleF(0.5f, 0.5f, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1), 11 * e.Graphics.DpiX / 96f))
            e.Graphics.DrawPath(pen, path);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = (ToolStripMenuItem)e.Item;
        var graphics = e.Graphics;
        float scale = graphics.DpiX / 96f;
        int width = VisibleWidth(item);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (item.Selected && item.Enabled)
        {
            using (var brush = new SolidBrush(Selection))
            using (var path = Rounded(new RectangleF(5 * scale, 1, width - 10 * scale, item.Height - 2), 7 * scale))
                graphics.FillPath(brush, path);
        }

        var icon = item.Tag as MenuIcon?;
        var kind = item.Tag as DeviceKind?;
        if (icon.HasValue || kind.HasValue)
        {
            var state = graphics.Save();
            graphics.TranslateTransform(12 * scale, (item.Height - 16 * scale) / 2);
            graphics.ScaleTransform(scale, scale);
            var ink = icon == MenuIcon.Exit ? Danger : item.Selected ? Accent : Muted;
            using (var pen = new Pen(ink, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind.HasValue) TaskbarWidget.DrawGlyph(graphics, pen, kind.Value, 8, 0);
                else DrawIcon(graphics, pen, icon.Value);
            }
            graphics.Restore(state);
        }

        if (HasToggle(item)) DrawToggle(graphics, item.Checked, item.Enabled, width, item.Height, scale);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? Color.FromArgb(115, 135, 152) :
            Equals(e.Item.Tag, MenuIcon.Exit) ? Danger : Text;
        int dpi = (int)e.Graphics.DpiX;
        int start = 45 * dpi / 96;
        int end = (HasToggle(e.Item) ? 47 : 22) * dpi / 96;
        e.TextRectangle = new Rectangle(start, 0, Math.Max(1, VisibleWidth(e.Item) - start - end), e.Item.Height);
        e.TextFormat = (e.TextFormat & ~TextFormatFlags.Bottom) | TextFormatFlags.VerticalCenter |
                       TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        base.OnRenderItemText(e);
    }

    private static int VisibleWidth(ToolStripItem item)
    {
        var parent = item.GetCurrentParent();
        return parent == null ? item.Width : Math.Min(item.Width, parent.ClientSize.Width - item.Bounds.Left);
    }

    private static bool HasToggle(ToolStripItem item)
    {
        var menuItem = item as ToolStripMenuItem;
        return (menuItem != null && menuItem.CheckOnClick) || Equals(item.Tag, MenuIcon.Startup);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item.Selected ? Accent : Muted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (var pen = new Pen(Border))
            e.Graphics.DrawLine(pen, 14, e.Item.Height / 2, VisibleWidth(e.Item) - 14, e.Item.Height / 2);
    }

    internal static void DrawToggle(Graphics graphics, bool enabled, bool available, int width, int height, float scale)
    {
        float right = width - 14 * scale;
        float top = (height - 13 * scale) / 2;
        var bounds = new RectangleF(right - 24 * scale, top, 24 * scale, 13 * scale);
        using (var track = new SolidBrush(enabled && available ? Accent : Border))
        using (var shape = Rounded(bounds, 6.5f * scale))
        using (var knob = new SolidBrush(enabled && available ? Background : Muted))
        {
            graphics.FillPath(track, shape);
            graphics.FillEllipse(knob, bounds.Left + (enabled ? 13 : 3) * scale, top + 2.5f * scale, 8 * scale, 8 * scale);
        }
    }

    internal static void DrawIcon(Graphics g, Pen p, MenuIcon icon)
    {
        switch (icon)
        {
            case MenuIcon.Devices:
                g.DrawRectangle(p, 1.5f, 2, 13, 9);
                g.DrawLine(p, 8, 11, 8, 14);
                g.DrawLine(p, 4.5f, 14, 11.5f, 14);
                break;
            case MenuIcon.Refresh:
                g.DrawArc(p, 2, 2, 12, 12, 42, 284);
                g.DrawLines(p, new[] { new PointF(10, 5), new PointF(13.5f, 5), new PointF(13.5f, 1.5f) });
                break;
            case MenuIcon.Visibility:
                using (var eye = new GraphicsPath())
                {
                    eye.AddBezier(1, 8, 5, 2, 11, 2, 15, 8);
                    eye.AddBezier(15, 8, 11, 14, 5, 14, 1, 8);
                    g.DrawPath(p, eye);
                }
                g.DrawEllipse(p, 6, 6, 4, 4);
                break;
            case MenuIcon.Order:
                g.DrawLine(p, 1.5f, 3, 6.5f, 3);
                g.DrawLine(p, 1.5f, 8, 6.5f, 8);
                g.DrawLine(p, 1.5f, 13, 6.5f, 13);
                g.DrawLine(p, 12, 3, 12, 13);
                g.DrawLines(p, new[] { new PointF(9.5f, 5.5f), new PointF(12, 3), new PointF(14.5f, 5.5f) });
                g.DrawLines(p, new[] { new PointF(9.5f, 10.5f), new PointF(12, 13), new PointF(14.5f, 10.5f) });
                break;
            case MenuIcon.Charge:
                TaskbarWidget.DrawGlyph(g, p, DeviceKind.Other, 8, 0);
                break;
            case MenuIcon.Alert:
                g.DrawArc(p, 3.5f, 2, 9, 10, 180, 180);
                g.DrawLines(p, new[] { new PointF(3.5f, 7), new PointF(3.5f, 10), new PointF(2, 12),
                    new PointF(14, 12), new PointF(12.5f, 10), new PointF(12.5f, 7) });
                g.DrawArc(p, 6.5f, 12, 3, 3.5f, 0, 180);
                break;
            case MenuIcon.Startup:
                g.DrawEllipse(p, 1.5f, 1.5f, 13, 13);
                g.DrawLines(p, new[] { new PointF(6.5f, 4.7f), new PointF(10.6f, 8), new PointF(6.5f, 11.3f), new PointF(6.5f, 4.7f) });
                break;
            case MenuIcon.Copy:
                g.DrawRectangle(p, 5.5f, 5.5f, 8.5f, 8.5f);
                g.DrawLines(p, new[] { new PointF(11, 2), new PointF(2, 2), new PointF(2, 11) });
                break;
            case MenuIcon.Exit:
                g.DrawLines(p, new[] { new PointF(8, 2), new PointF(2, 2), new PointF(2, 14), new PointF(8, 14) });
                g.DrawLine(p, 5.5f, 8, 14.5f, 8);
                g.DrawLines(p, new[] { new PointF(11, 4.5f), new PointF(14.5f, 8), new PointF(11, 11.5f) });
                break;
            case MenuIcon.Search:
                g.DrawEllipse(p, 2, 2, 8.5f, 8.5f);
                g.DrawLine(p, 9.5f, 9.5f, 14, 14);
                break;
            case MenuIcon.Settings:
                g.DrawLine(p, 1.5f, 4, 5, 4);
                g.DrawLine(p, 8, 4, 14.5f, 4);
                g.DrawLine(p, 1.5f, 12, 8.5f, 12);
                g.DrawLine(p, 11.5f, 12, 14.5f, 12);
                g.DrawEllipse(p, 5, 2.5f, 3, 3);
                g.DrawEllipse(p, 8.5f, 10.5f, 3, 3);
                break;
            case MenuIcon.Filter:
                g.DrawLines(p, new[] { new PointF(3.5f, 6), new PointF(8, 10.5f), new PointF(12.5f, 6) });
                break;
        }
    }

    internal static GraphicsPath Rounded(RectangleF bounds, float corner)
    {
        float d = Math.Min(corner * 2, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        if (d <= 0) return path;
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
