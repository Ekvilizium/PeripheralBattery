using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed class DashboardButton : Button
{
    public MenuIcon? Glyph;
    public bool Prominent;
    public bool Quiet;
    private bool selected;
    private bool pressed;
    private readonly DashboardMotion hover;

    public bool Selected
    {
        get { return selected; }
        set
        {
            if (selected == value) return;
            selected = value;
            Invalidate();
        }
    }

    public DashboardButton()
    {
        FlatStyle = FlatStyle.Flat;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        hover = new DashboardMotion(this);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover.MoveTo(1, 125); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); pressed = false; hover.MoveTo(0, 160); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; base.OnMouseUp(e); Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; base.OnMouseCaptureChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast)
        {
            base.OnPaint(e);
            if (selected) ControlPaint.DrawBorder(e.Graphics, ClientRectangle, SystemColors.Highlight, ButtonBorderStyle.Solid);
            if (Text.Length == 0 && Glyph.HasValue)
            {
                float dpiScale = DeviceDpi / 96f;
                var previous = e.Graphics.Save();
                e.Graphics.TranslateTransform((Width - 16 * dpiScale) / 2, (Height - 16 * dpiScale) / 2);
                e.Graphics.ScaleTransform(dpiScale, dpiScale);
                using (var ink = new Pen(Enabled ? SystemColors.ControlText : SystemColors.GrayText, 1.5f)
                    { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    WidgetMenuRenderer.DrawIcon(e.Graphics, ink, Glyph.Value);
                e.Graphics.Restore(previous);
            }
            return;
        }
        if (Width < 2 || Height < 2) return;
        float scale = DeviceDpi / 96f;
        var g = e.Graphics;
        var background = Parent == null ? BackColor : Parent.BackColor;
        g.Clear(background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool highlight = Prominent && Enabled;
        var neutral = highlight ? WidgetMenuRenderer.Accent : selected ? WidgetMenuRenderer.Selection :
            Quiet ? background : WidgetMenuRenderer.Surface;
        var hoverColor = highlight ? WidgetMenuRenderer.Blend(WidgetMenuRenderer.Accent, WidgetMenuRenderer.Text, 0.25f) :
            selected ? WidgetMenuRenderer.Blend(WidgetMenuRenderer.Selection, WidgetMenuRenderer.Accent, 0.14f) : WidgetMenuRenderer.Border;
        var fill = WidgetMenuRenderer.Blend(neutral, hoverColor, Enabled ? hover.Value : 0);
        if (pressed) fill = WidgetMenuRenderer.Blend(fill, background, 0.24f);
        var border = selected ? WidgetMenuRenderer.Blend(WidgetMenuRenderer.Selection, WidgetMenuRenderer.Accent, 0.43f) :
            highlight || Quiet ? fill : WidgetMenuRenderer.Border;
        using (var shape = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 9 * scale))
        using (var brush = new SolidBrush(fill))
        using (var outline = new Pen(Focused && ShowFocusCues ? WidgetMenuRenderer.Text : border))
        {
            g.FillPath(brush, shape);
            g.DrawPath(outline, shape);
        }

        var textColor = highlight ? WidgetMenuRenderer.Background : selected ? WidgetMenuRenderer.Accent :
            Enabled ? WidgetMenuRenderer.Text : WidgetMenuRenderer.Muted;
        var area = ClientRectangle;
        if (Glyph.HasValue)
        {
            float inset = Text.Length == 0 ? (Width - 16 * scale) / 2 : 11 * scale;
            var state = g.Save();
            g.TranslateTransform(inset, (Height - 16 * scale) / 2);
            g.ScaleTransform(scale, scale);
            using (var pen = new Pen(highlight ? textColor : WidgetMenuRenderer.Muted, 1.35f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                WidgetMenuRenderer.DrawIcon(g, pen, Glyph.Value);
            g.Restore(state);
            if (Text.Length == 0) return;
            area.X += (int)(26 * scale);
            area.Width -= (int)(31 * scale);
        }
        TextRenderer.DrawText(g, Text, Font, area, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}

sealed class DashboardState : Label
{
    public bool Emphasized;

    public DashboardState()
    {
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
        int textLeft = 2 * inset + dot;
        int top = (Height - height) / 2;
        if (Emphasized)
        {
            using (var tint = new SolidBrush(Color.FromArgb(27, ForeColor)))
            using (var shape = WidgetMenuRenderer.Rounded(new Rectangle(0, top, width, height), 5 * scale))
                g.FillPath(tint, shape);
        }
        using (var ink = new SolidBrush(ForeColor))
            g.FillEllipse(ink, inset, (Height - dot) / 2f, dot, dot);
        var area = new Rectangle(textLeft, top, Math.Max(1, Width - textLeft), height);
        TextRenderer.DrawText(g, Text, Font, area, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

sealed class DashboardGlyph : Control
{
    private readonly MenuIcon icon;
    public bool Badge;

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
        bool contrast = SystemInformation.HighContrast;
        if (Badge)
        {
            using (var tile = WidgetMenuRenderer.Rounded(ClientRectangle, 11 * scale))
            using (var fill = new SolidBrush(contrast ? SystemColors.Control : WidgetMenuRenderer.Selection))
                graphics.FillPath(fill, tile);
        }
        var state = graphics.Save();
        graphics.TranslateTransform((Width - 16 * scale) / 2, (Height - 16 * scale) / 2);
        graphics.ScaleTransform(scale, scale);
        using (var pen = new Pen(contrast ? SystemColors.WindowText : Badge ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Muted, 1.35f)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            WidgetMenuRenderer.DrawIcon(graphics, pen, icon);
        graphics.Restore(state);
    }
}

sealed class DashboardMeter : Control
{
    private readonly DashboardMotion fillMotion;
    private Color fill;
    private bool stale, available;

    public DashboardMeter()
    {
        fillMotion = new DashboardMotion(this);
        TabStop = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    public void SetReading(int? percentage, Color ink, bool isStale, bool animate)
    {
        available = percentage.HasValue;
        stale = isStale;
        fill = ink;
        fillMotion.MoveTo((percentage ?? 0) / 100f, 340, animate && available && !stale);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var track = new SolidBrush(SystemInformation.HighContrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border))
        using (var shape = WidgetMenuRenderer.Rounded(ClientRectangle, Height / 2f))
            g.FillPath(track, shape);
        float width = Width * fillMotion.Value;
        if (!available || width <= 0) return;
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
    private readonly DashboardMotion thumb;

    public DashboardSwitch()
    {
        FlatStyle = FlatStyle.Flat;
        CheckAlign = ContentAlignment.MiddleCenter;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        thumb = new DashboardMotion(this);
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        if (thumb != null) thumb.MoveTo(Checked ? 1 : 0, 180);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        float scale = DeviceDpi / 96f;
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        WidgetMenuRenderer.DrawToggle(e.Graphics, thumb.Value, Enabled, Width / 2 + (int)(26 * scale), Height, scale);
        if (Focused && ShowFocusCues)
        {
            var focus = new Rectangle((Width - (int)(40 * scale)) / 2, (Height - (int)(25 * scale)) / 2,
                (int)(40 * scale), (int)(25 * scale));
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, WidgetMenuRenderer.Text, Parent == null ? BackColor : Parent.BackColor);
        }
    }
}

class DashboardCard : TableLayoutPanel
{
    private int cornerRadius = 12;

    public int CornerRadius
    {
        get { return cornerRadius; }
        set
        {
            if (cornerRadius == value) return;
            cornerRadius = Math.Max(0, value);
            UpdateRegion();
        }
    }

    public DashboardCard()
    {
        DoubleBuffered = true;
        BackColor = SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Surface;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateRegion();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateRegion();
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Invalidate();
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Invalidate();
    }

    private void UpdateRegion()
    {
        var previous = Region;
        if (Width > 3 && Height > 3 && cornerRadius > 0 && !SystemInformation.HighContrast)
        {
            using (var path = WidgetMenuRenderer.Rounded(ClientRectangle, cornerRadius * DeviceDpi / 96f))
                Region = new Region(path);
        }
        else if (previous != null) Region = null;
        if (previous != null) previous.Dispose();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 3 || Height <= 3) return;
        if (SystemInformation.HighContrast || cornerRadius == 0)
        {
            var edge = SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Border;
            ControlPaint.DrawBorder(e.Graphics, ClientRectangle, edge, ButtonBorderStyle.Solid);
            return;
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(ContainsFocus ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Border))
        using (var outline = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), cornerRadius * DeviceDpi / 96f))
            e.Graphics.DrawPath(pen, outline);
    }
}

sealed class DashboardList : FlowLayoutPanel
{
    public DashboardList()
    {
        DoubleBuffered = true;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
    }
}
