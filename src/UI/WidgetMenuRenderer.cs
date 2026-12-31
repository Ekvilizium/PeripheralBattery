using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

enum MenuIcon { Devices, Refresh, Visibility, Order, Charge, Alert, Startup, Copy, Exit, Search, Settings, Diagnostics, Help, More, Up, Down }

sealed class WidgetMenuRenderer : ToolStripProfessionalRenderer
{
    // Кольори беруться з поточної теми під час кожного малювання, тому меню й елементи міняються разом із темою Windows.
    internal static Color Background { get { return Theme.Current.Background; } }
    internal static Color Surface { get { return Theme.Current.Surface; } }
    internal static Color Border { get { return Theme.Current.Border; } }
    internal static Color Text { get { return Theme.Current.Text; } }
    internal static Color Muted { get { return Theme.Current.Muted; } }
    internal static Color Accent { get { return Theme.Current.Accent; } }
    internal static Color Warning { get { return Theme.Current.Warning; } }
    internal static Color Selection { get { return Theme.Current.Selection; } }
    internal static Color Charging { get { return Theme.Current.Charging; } }
    private const int MenuRadius = 8;
    private const int RowInset = 5;
    private const int TextStart = 48;
    private const int EndSpace = 28;
    private const int ControlSpace = 60;

    private sealed class MenuGap : ToolStripLabel
    {
        public MenuGap()
        {
            AutoSize = false;
            Margin = Padding.Empty;
        }
    }

    internal static void StyleCaption(IntPtr window)
    {
        if (SystemInformation.HighContrast || !WindowsCompatibility.SupportsCaptionColors) return;
        int caption = ColorTranslator.ToWin32(Background);
        int title = ColorTranslator.ToWin32(Text);
        DwmSetWindowAttribute(window, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
        DwmSetWindowAttribute(window, 36, ref title, sizeof(int)); // DWMWA_TEXT_COLOR
    }

    // Вікно без рамки: у Windows 11 система заокруглює кути й малює тінь, колір обвідки беремо з теми.
    internal static void StyleFlyout(IntPtr window)
    {
        if (!WindowsCompatibility.SupportsCaptionColors) return;
        int round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(window, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        int border = ColorTranslator.ToWin32(SystemInformation.HighContrast ? SystemColors.WindowText : Border);
        DwmSetWindowAttribute(window, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Style(ToolStripDropDownMenu popup, Font font)
    {
        popup.Font = font;
        popup.ShowItemToolTips = true;
        popup.DropShadowEnabled = true;
        PrepareMenu(popup);
        popup.Opening += delegate { PrepareMenu(popup); };
        popup.SizeChanged += delegate { Shape(popup); };
    }

    internal static void PrepareMenu(ToolStripDropDownMenu popup)
    {
        bool custom = !SystemInformation.HighContrast;
        int dpi = popup.DeviceDpi;
        popup.SuspendLayout();
        try
        {
            if (custom && !(popup.Renderer is WidgetMenuRenderer)) popup.Renderer = new WidgetMenuRenderer();
            if (!custom && !(popup.Renderer is ToolStripSystemRenderer)) popup.Renderer = new ToolStripSystemRenderer();
            popup.ShowImageMargin = false;
            popup.ShowCheckMargin = !custom;
            UpdateMenuSpacing(popup, dpi, custom);

            int maxWidth = Pixels(412, dpi);
            int size = Pixels(270, dpi);
            foreach (var item in popup.Items.OfType<ToolStripMenuItem>())
            {
                item.Padding = custom ? new Padding(0, Pixels(9, dpi), Pixels(80, dpi), Pixels(9, dpi)) : Padding.Empty;
                if (!item.Available) continue;
                var caption = item.Text.Replace("&&", "&");
                int room = Pixels(TextStart + (HasToggle(item) || item.HasDropDownItems ? ControlSpace : EndSpace), dpi);
                int width = TextRenderer.MeasureText(caption, item.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + room;
                if (custom && width > maxWidth) item.ToolTipText = caption;
                size = Math.Max(size, width);
            }
            popup.MinimumSize = custom ? new Size(Math.Min(size, maxWidth), 0) : Size.Empty;
            popup.MaximumSize = custom ? new Size(maxWidth, 0) : Size.Empty;
        }
        finally { popup.ResumeLayout(true); }
        Shape(popup);
    }

    private static void UpdateMenuSpacing(ToolStripDropDownMenu popup, int dpi, bool custom)
    {
        // ToolStripDropDownMenu resets its Padding while measuring native menu items.
        var gaps = popup.Items.OfType<MenuGap>().ToArray();
        if (custom && gaps.Length == 0)
        {
            gaps = new[] { new MenuGap(), new MenuGap() };
            popup.Items.Insert(0, gaps[0]);
            popup.Items.Add(gaps[1]);
        }
        foreach (var gap in gaps)
        {
            gap.Size = new Size(1, Pixels(7, dpi));
            gap.Available = custom;
        }
    }

    private static void Shape(ToolStripDropDownMenu popup)
    {
        if (popup.Width < 3 || popup.Height < 3) return;
        var old = popup.Region;
        if (!(popup.Renderer is WidgetMenuRenderer)) popup.Region = null;
        else
        {
            using (var path = Rounded(new RectangleF(0, 0, popup.Width, popup.Height), MenuRadius * popup.DeviceDpi / 96f))
                popup.Region = new Region(path);
        }
        if (old != null) old.Dispose();
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var bounds = e.ToolStrip.ClientRectangle;
        if (bounds.Width < 1 || bounds.Height < 1) return;
        using (var brush = new SolidBrush(Surface))
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Border))
        using (var path = Rounded(new RectangleF(0.5f, 0.5f, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1), MenuRadius * e.ToolStrip.DeviceDpi / 96f))
            e.Graphics.DrawPath(pen, path);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = (ToolStripMenuItem)e.Item;
        var graphics = e.Graphics;
        float scale = ItemDpi(item) / 96f;
        int width = VisibleWidth(item);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (item.Selected && item.Enabled)
        {
            using (var brush = new SolidBrush(Selection))
            using (var path = Rounded(new RectangleF(RowInset * scale + 0.5f, 1.5f,
                Math.Max(1, width - 2 * RowInset * scale - 1), Math.Max(1, item.Height - 3)), 5 * scale))
                graphics.FillPath(brush, path);
        }

        var icon = item.Tag as MenuIcon?;
        var kind = item.Tag as DeviceKind?;
        if (icon.HasValue || kind.HasValue)
        {
            var state = graphics.Save();
            graphics.TranslateTransform(19 * scale, (item.Height - 16 * scale) / 2);
            graphics.ScaleTransform(scale, scale);
            var ink = !item.Enabled ? Blend(Surface, Muted, 0.64f) : item.Selected ? Accent : Muted;
            using (var pen = new Pen(ink, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind.HasValue) TaskbarWidget.DrawGlyph(graphics, pen, kind.Value, 8, 0);
                else DrawIcon(graphics, pen, icon.Value);
            }
            graphics.Restore(state);
        }

        if (HasToggle(item)) DrawToggle(graphics, item.Checked, item.Enabled, width - Pixels(10, ItemDpi(item)), item.Height, scale);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Text : Blend(Surface, Muted, 0.68f);
        int dpi = ItemDpi(e.Item);
        int start = Pixels(TextStart, dpi);
        var item = e.Item as ToolStripMenuItem;
        int end = Pixels(HasToggle(e.Item) || (item != null && item.HasDropDownItems) ? ControlSpace : EndSpace, dpi);
        e.TextRectangle = new Rectangle(start, 0, Math.Max(1, VisibleWidth(e.Item) - start - end), e.Item.Height);
        e.TextFormat = (e.TextFormat & ~TextFormatFlags.Bottom) | TextFormatFlags.VerticalCenter |
                       TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        base.OnRenderItemText(e);
    }

    private static int ItemDpi(ToolStripItem item)
    {
        var parent = item.GetCurrentParent() ?? item.Owner;
        return parent == null ? 96 : parent.DeviceDpi;
    }

    private static int Pixels(int value, int dpi) { return (value * dpi + 48) / 96; }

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
        if (!(e.Item is ToolStripMenuItem)) { base.OnRenderArrow(e); return; }
        float scale = ItemDpi(e.Item) / 96f;
        var x = VisibleWidth(e.Item) - 27 * scale;
        var y = e.Item.Height / 2f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(e.Item.Selected ? Accent : Muted, 1.45f * scale)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            float direction = e.Direction == ArrowDirection.Left ? -1 : 1;
            e.Graphics.DrawLines(pen, new[] { new PointF(x - direction * 2 * scale, y - 3.6f * scale),
                new PointF(x + direction * 2 * scale, y), new PointF(x - direction * 2 * scale, y + 3.6f * scale) });
        }
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int inset = Pixels(17, ItemDpi(e.Item));
        int end = VisibleWidth(e.Item) - inset;
        if (end <= inset) return;
        using (var pen = new Pen(Blend(Surface, Border, 0.8f)))
            e.Graphics.DrawLine(pen, inset, e.Item.Height / 2, end, e.Item.Height / 2);
    }

    internal static void DrawToggle(Graphics graphics, bool enabled, bool available, int width, int height, float scale)
    {
        DrawToggle(graphics, enabled ? 1f : 0f, available, width, height, scale);
    }

    internal static void DrawToggle(Graphics graphics, float amount, bool available, int width, int height, float scale)
    {
        float right = width - 14 * scale;
        float top = (height - 13 * scale) / 2;
        var bounds = new RectangleF(right - 24 * scale, top, 24 * scale, 13 * scale);
        using (var track = new SolidBrush(available ? Blend(Border, Accent, amount) : Border))
        using (var shape = Rounded(bounds, 6.5f * scale))
        using (var knob = new SolidBrush(available ? Blend(Muted, Background, amount) : Muted))
        {
            graphics.FillPath(track, shape);
            graphics.FillEllipse(knob, bounds.Left + (3 + 10 * amount) * scale, top + 2.5f * scale, 8 * scale, 8 * scale);
        }
    }

    internal static Color Blend(Color from, Color to, float amount)
    {
        return Color.FromArgb((int)Math.Round(from.R + (to.R - from.R) * amount),
            (int)Math.Round(from.G + (to.G - from.G) * amount), (int)Math.Round(from.B + (to.B - from.B) * amount));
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
            case MenuIcon.Diagnostics:
                g.DrawRectangle(p, 2, 2, 12, 12);
                g.DrawLines(p, new[] { new PointF(4, 8), new PointF(6, 8), new PointF(7.5f, 5),
                    new PointF(9.5f, 11), new PointF(11, 8), new PointF(12, 8) });
                break;
            case MenuIcon.Help:
                g.DrawEllipse(p, 1.5f, 1.5f, 13, 13);
                g.DrawArc(p, 6, 4.4f, 4, 4, 175, 252);
                g.DrawLine(p, 8, 8.3f, 8, 9.3f);
                g.DrawLine(p, 8, 11.4f, 8.05f, 11.4f);
                break;
            case MenuIcon.Up:
                g.DrawLine(p, 8, 13, 8, 3.5f);
                g.DrawLines(p, new[] { new PointF(4, 7.5f), new PointF(8, 3.5f), new PointF(12, 7.5f) });
                break;
            case MenuIcon.Down:
                g.DrawLine(p, 8, 3, 8, 12.5f);
                g.DrawLines(p, new[] { new PointF(4, 8.5f), new PointF(8, 12.5f), new PointF(12, 8.5f) });
                break;
            case MenuIcon.More:
                using (var dot = new SolidBrush(p.Color))
                    foreach (var x in new[] { 3f, 8f, 13f }) g.FillEllipse(dot, x - 1.2f, 6.8f, 2.4f, 2.4f);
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
