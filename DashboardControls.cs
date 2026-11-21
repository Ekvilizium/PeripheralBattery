using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

sealed class DashboardButton : Button
{
    public MenuIcon? Glyph;

    public DashboardButton()
    {
        FlatStyle = FlatStyle.Flat;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        float scale = DeviceDpi / 96f;
        var g = e.Graphics;
        g.Clear(Parent == null ? BackColor : Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var over = ClientRectangle.Contains(PointToClient(Cursor.Position));
        var fill = over && Enabled ? WidgetMenuRenderer.Border : WidgetMenuRenderer.Surface;
        using (var shape = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8 * scale))
        using (var brush = new SolidBrush(fill))
        using (var outline = new Pen(Focused ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Border))
        {
            g.FillPath(brush, shape);
            g.DrawPath(outline, shape);
        }

        var textColor = Enabled ? WidgetMenuRenderer.Text : WidgetMenuRenderer.Muted;
        var area = ClientRectangle;
        if (Glyph.HasValue)
        {
            float inset = 11 * scale;
            var state = g.Save();
            g.TranslateTransform(inset, (Height - 16 * scale) / 2);
            g.ScaleTransform(scale, scale);
            using (var pen = new Pen(Enabled && Glyph == MenuIcon.Refresh ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Muted, 1.35f)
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

sealed class DashboardSwitch : CheckBox
{
    public DashboardSwitch()
    {
        FlatStyle = FlatStyle.Flat;
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        float scale = DeviceDpi / 96f;
        e.Graphics.Clear(Parent == null ? BackColor : Parent.BackColor);
        var textBounds = new Rectangle(0, 0, Math.Max(1, Width - (int)(43 * scale)), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        WidgetMenuRenderer.DrawToggle(e.Graphics, Checked, Enabled, Width + (int)(14 * scale), Height, scale);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1));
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
        using (var path = WidgetMenuRenderer.Rounded(ClientRectangle, 12 * DeviceDpi / 96f)) Region = new Region(path);
        if (previous != null) previous.Dispose();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 3 || Height <= 3 || SystemInformation.HighContrast) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(WidgetMenuRenderer.Border))
        using (var outline = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 12 * DeviceDpi / 96f))
            e.Graphics.DrawPath(pen, outline);
    }
}
