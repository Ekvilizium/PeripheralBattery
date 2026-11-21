using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

sealed class BatteryAlertsWindow : Form
{
    private readonly List<KeyValuePair<Reading, NumericUpDown>> inputs = new List<KeyValuePair<Reading, NumericUpDown>>();

    public BatteryAlertsWindow(IEnumerable<Reading> readings, WidgetSettings settings)
    {
        Text = "Пороги предупреждений";
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new Size(438, 288);
        MinimumSize = new Size(380, 250);
        MaximizeBox = false;
        MinimizeBox = false;
        bool custom = !SystemInformation.HighContrast;
        if (custom) { BackColor = WidgetMenuRenderer.Background; ForeColor = WidgetMenuRenderer.Text; }

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = "Порог заряда в процентах. 0 — выключено.", AutoSize = true,
            Margin = new Padding(0, 0, 0, 10), ForeColor = custom ? WidgetMenuRenderer.Muted : SystemColors.WindowText }, 0, 0);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        foreach (var reading in readings)
        {
            int row = inputs.Count;
            var device = new Label { Text = reading.Name, Dock = DockStyle.Fill, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft, Height = 30 };
            var threshold = new NumericUpDown { AccessibleName = "Порог для " + reading.Name, Minimum = 0, Maximum = 99,
                Value = settings.ThresholdFor(reading), Anchor = AnchorStyles.Right, Width = 64 };
            if (custom)
            {
                threshold.BackColor = WidgetMenuRenderer.Surface;
                threshold.ForeColor = WidgetMenuRenderer.Text;
            }
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            rows.Controls.Add(device, 0, row);
            rows.Controls.Add(threshold, 1, row);
            inputs.Add(new KeyValuePair<Reading, NumericUpDown>(reading, threshold));
        }
        scroll.Controls.Add(rows);
        layout.Controls.Add(scroll, 0, 1);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var save = new DashboardButton { Text = "Сохранить", Size = new Size(92, 33), DialogResult = DialogResult.OK };
        var cancel = new DashboardButton { Text = "Отмена", Size = new Size(80, 33), DialogResult = DialogResult.Cancel };
        actions.Controls.Add(save);
        actions.Controls.Add(cancel);
        layout.Controls.Add(actions, 0, 2);
        AcceptButton = save;
        CancelButton = cancel;
        Controls.Add(layout);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleCaption(Handle);
    }

    public void Apply(WidgetSettings settings)
    {
        foreach (var input in inputs) settings.SetThreshold(input.Key, (int)input.Value.Value);
    }
}
