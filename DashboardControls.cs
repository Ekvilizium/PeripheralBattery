using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed class DashboardButton : Button
{
    public MenuIcon? Glyph;
    public bool Prominent;
    public bool Quiet;

    public DashboardButton()
    {
        FlatStyle = FlatStyle.Flat;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        if (Width < 2 || Height < 2) return;
        float scale = DeviceDpi / 96f;
        var g = e.Graphics;
        var background = Parent == null ? BackColor : Parent.BackColor;
        g.Clear(background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var over = ClientRectangle.Contains(PointToClient(Cursor.Position));
        bool highlight = Prominent && Enabled;
        var fill = highlight ? (over ? Color.FromArgb(160, 240, 204) : WidgetMenuRenderer.Accent) :
            over && Enabled ? WidgetMenuRenderer.Border : Quiet ? background : WidgetMenuRenderer.Surface;
        var border = highlight || Quiet ? fill : WidgetMenuRenderer.Border;
        using (var shape = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 6 * scale))
        using (var brush = new SolidBrush(fill))
        using (var outline = new Pen(Focused && ShowFocusCues ? WidgetMenuRenderer.Text : border))
        {
            g.FillPath(brush, shape);
            g.DrawPath(outline, shape);
        }

        var textColor = highlight ? WidgetMenuRenderer.Background : Enabled ? WidgetMenuRenderer.Text : WidgetMenuRenderer.Muted;
        var area = ClientRectangle;
        if (Glyph.HasValue)
        {
            float inset = 11 * scale;
            var state = g.Save();
            g.TranslateTransform(inset, (Height - 16 * scale) / 2);
            g.ScaleTransform(scale, scale);
            using (var pen = new Pen(highlight ? textColor : WidgetMenuRenderer.Muted, 1.35f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                WidgetMenuRenderer.DrawIcon(g, pen, Glyph.Value);
            g.Restore(state);
            area.X += (int)(26 * scale);
            area.Width -= (int)(31 * scale);
        }
        TextRenderer.DrawText(g, Text, Font, area, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}

sealed class DashboardState : Label
{
    private readonly bool emphasized;

    public DashboardState(Color ink, bool emphasized)
    {
        ForeColor = ink;
        this.emphasized = emphasized;
        TextAlign = ContentAlignment.MiddleLeft;
        AutoEllipsis = true;
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        int inset = (int)Math.Round(8 * scale);
        int dot = (int)Math.Round(5 * scale);
        int height = (int)Math.Round(25 * scale);
        int width = Math.Min(Width, TextRenderer.MeasureText(g, Text, Font).Width + 2 * inset + dot);
        if (width <= 2 * inset + dot || Height < height) return;
        int top = (Height - height) / 2;
        if (emphasized)
        {
            using (var tint = new SolidBrush(Color.FromArgb(27, ForeColor)))
            using (var shape = WidgetMenuRenderer.Rounded(new Rectangle(0, top, width, height), 5 * scale))
                g.FillPath(tint, shape);
        }
        using (var ink = new SolidBrush(ForeColor))
            g.FillEllipse(ink, inset, (Height - dot) / 2f, dot, dot);
        int textLeft = 2 * inset + dot;
        var area = new Rectangle(textLeft, top, Math.Max(1, Width - textLeft), height);
        TextRenderer.DrawText(g, Text, Font, area, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

sealed class DashboardGlyph : Control
{
    private readonly MenuIcon icon;

    public DashboardGlyph(MenuIcon icon)
    {
        this.icon = icon;
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        graphics.TranslateTransform((Width - 16 * scale) / 2, (Height - 16 * scale) / 2);
        graphics.ScaleTransform(scale, scale);
        using (var pen = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted, 1.35f)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            WidgetMenuRenderer.DrawIcon(graphics, pen, icon);
    }
}

sealed class DashboardMeter : Control
{
    private readonly int percentage;
    private readonly Color fill;
    private readonly bool stale;

    public DashboardMeter(int percentage, Color fill, bool stale)
    {
        this.percentage = percentage;
        this.fill = fill;
        this.stale = stale;
        TabStop = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var track = new SolidBrush(SystemInformation.HighContrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border))
        using (var shape = WidgetMenuRenderer.Rounded(ClientRectangle, Height / 2f))
            g.FillPath(track, shape);
        float width = Width * percentage / 100f;
        if (width <= 0) return;
        var bounds = new RectangleF(0, 0, width, Height);
        using (var shape = WidgetMenuRenderer.Rounded(bounds, Height / 2f))
        {
            if (stale && !SystemInformation.HighContrast)
            {
                using (var brush = new HatchBrush(HatchStyle.LightDownwardDiagonal, fill, WidgetMenuRenderer.Border))
                    g.FillPath(brush, shape);
                return;
            }
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, shape);
        }
    }
}

sealed class DashboardSwitch : CheckBox
{
    public DashboardSwitch()
    {
        FlatStyle = FlatStyle.Flat;
        CheckAlign = ContentAlignment.MiddleCenter;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        float scale = DeviceDpi / 96f;
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        WidgetMenuRenderer.DrawToggle(e.Graphics, Checked, Enabled, Width / 2 + (int)(26 * scale), Height, scale);
        if (Focused && ShowFocusCues)
        {
            var focus = new Rectangle((Width - (int)(40 * scale)) / 2, (Height - (int)(25 * scale)) / 2,
                (int)(40 * scale), (int)(25 * scale));
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, WidgetMenuRenderer.Text, Parent == null ? BackColor : Parent.BackColor);
        }
    }
}

sealed class DashboardCard : TableLayoutPanel
{
    public DashboardCard()
    {
        DoubleBuffered = true;
        BackColor = SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Surface;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width <= 3 || Height <= 3 || SystemInformation.HighContrast) return;
        var previous = Region;
        using (var path = WidgetMenuRenderer.Rounded(ClientRectangle, 6 * DeviceDpi / 96f)) Region = new Region(path);
        if (previous != null) previous.Dispose();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 3 || Height <= 3 || SystemInformation.HighContrast) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(ContainsFocus ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Border))
        using (var outline = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 6 * DeviceDpi / 96f))
            e.Graphics.DrawPath(pen, outline);
    }
}
