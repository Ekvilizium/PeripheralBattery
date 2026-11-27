using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

abstract class SettingsDialog : Form
{
    protected readonly bool Dark = !SystemInformation.HighContrast;
    protected Color Surface { get { return Dark ? WidgetMenuRenderer.Surface : SystemColors.Window; } }
    protected Color Line { get { return Dark ? WidgetMenuRenderer.Border : SystemColors.ControlDark; } }
    protected Color Secondary { get { return Dark ? WidgetMenuRenderer.Muted : SystemColors.WindowText; } }
    protected readonly Font Heading;
    protected readonly Font Strong;

    protected SettingsDialog(string title, Size size, Size minimumSize)
    {
        Text = title;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        Heading = new Font(Font.FontFamily, 17, FontStyle.Bold);
        Strong = new Font(Font, FontStyle.Bold);
        ClientSize = size;
        MinimumSize = minimumSize;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Dark ? WidgetMenuRenderer.Background : SystemColors.Window;
        ForeColor = Dark ? WidgetMenuRenderer.Text : SystemColors.WindowText;
    }

    protected TableLayoutPanel CreateLayout()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 12), ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        return layout;
    }

    protected Control CreateHeader(string title, string description)
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        header.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(new Label { Text = title, Font = Heading, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = Padding.Empty }, 0, 0);
        header.Controls.Add(new Label { Text = description, ForeColor = Secondary, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true, Margin = new Padding(0, 2, 0, 0) }, 0, 1);
        return header;
    }

    protected Control CreateActions()
    {
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Margin = new Padding(0, 10, 0, 0), Padding = new Padding(0, 10, 0, 0) };
        actions.Paint += delegate(object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, 0, 0, actions.Width, 0);
        };
        var save = new DashboardButton { Text = "Сохранить", Prominent = true, Size = new Size(100, 32),
            Margin = Padding.Empty, DialogResult = DialogResult.OK, TabIndex = 1 };
        var cancel = new DashboardButton { Text = "Отмена", Size = new Size(83, 32),
            Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel, TabIndex = 0 };
        actions.Controls.Add(save);
        actions.Controls.Add(cancel);
        AcceptButton = save;
        CancelButton = cancel;
        return actions;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleCaption(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Heading.Dispose();
            Strong.Dispose();
        }
    }
}

sealed class BatteryAlertsWindow : SettingsDialog
{
    private readonly List<KeyValuePair<Reading, NumericUpDown>> inputs = new List<KeyValuePair<Reading, NumericUpDown>>();

    public BatteryAlertsWindow(IEnumerable<Reading> readings, WidgetSettings settings)
        : base("Пороги предупреждений", new Size(460, 345), new Size(395, 280))
    {
        var layout = CreateLayout();
        layout.Controls.Add(CreateHeader("Пороги заряда", "0 отключает предупреждение для устройства."), 0, 0);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty, BackColor = Surface };
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty,
            Padding = new Padding(12, 0, 12, 4), BackColor = Surface };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 75));
        rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        rows.Controls.Add(new Label { Text = "Устройство", ForeColor = Secondary, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty }, 0, 0);
        rows.Controls.Add(new Label { Text = "Порог, %", ForeColor = Secondary, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleRight, Margin = Padding.Empty }, 1, 0);
        rows.CellPaint += delegate(object sender, TableLayoutCellPaintEventArgs e)
        {
            if (e.Row <= 0) return;
            using (var pen = new Pen(Line))
                e.Graphics.DrawLine(pen, e.CellBounds.Left, e.CellBounds.Top, e.CellBounds.Right, e.CellBounds.Top);
        };

        foreach (var reading in readings)
        {
            int row = inputs.Count + 1;
            var device = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill,
                Margin = new Padding(0, 3, 8, 0), TabStop = false };
            device.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
            device.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
            device.Controls.Add(new Label { Text = reading.Name, Font = Strong, Dock = DockStyle.Fill, AutoEllipsis = true,
                TextAlign = ContentAlignment.BottomLeft, Margin = Padding.Empty }, 0, 0);
            device.Controls.Add(new Label { Text = reading.Connection, ForeColor = Secondary, Dock = DockStyle.Fill,
                AutoEllipsis = true, Margin = Padding.Empty }, 0, 1);
            var threshold = new NumericUpDown { AccessibleName = "Порог заряда в процентах для " + reading.Name,
                Minimum = 0, Maximum = 99, Value = settings.ThresholdFor(reading), TextAlign = HorizontalAlignment.Right,
                Anchor = AnchorStyles.Right, Width = 65, Margin = Padding.Empty, TabIndex = row };
            if (Dark) { threshold.BackColor = BackColor; threshold.ForeColor = ForeColor; }
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            rows.Controls.Add(device, 0, row);
            rows.Controls.Add(threshold, 1, row);
            inputs.Add(new KeyValuePair<Reading, NumericUpDown>(reading, threshold));
        }
        scroll.Controls.Add(rows);
        layout.Controls.Add(scroll, 0, 1);
        layout.Controls.Add(CreateActions(), 0, 2);
        Controls.Add(layout);
    }

    public void Apply(WidgetSettings settings)
    {
        foreach (var input in inputs) settings.SetThreshold(input.Key, (int)input.Value.Value);
    }
}
