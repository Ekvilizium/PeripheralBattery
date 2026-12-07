using System;
using System.Drawing;
using System.Windows.Forms;

sealed class DeviceTile : DashboardCard
{
    private readonly Label name, connection, percentage;
    private readonly DashboardMeter meter;
    private readonly DashboardState state;
    private readonly DashboardSwitch show;
    private readonly DashboardButton options;
    private bool updating;

    internal string DeviceId { get; private set; }

    public DeviceTile(Reading reading, int dpi, int height, int gap, Font nameFont, Font detailFont,
        Font chargeFont, Action<string, bool> setVisible, Action<string> editDevice)
    {
        DeviceId = reading.Id;
        Tag = DeviceId;
        Func<int, int> px = value => (value * dpi + 48) / 96;
        Height = px(height);
        Margin = new Padding(0, 0, 0, px(gap));
        SetColumns(this, px, 1);

        var identity = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, px(14), 0), ColumnCount = 2, RowCount = 1 };
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, px(56)));
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        identity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        identity.Controls.Add(BatteryWindow.DeviceMark(reading.Kind, false, px(41)), 0, 0);

        var title = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            Padding = new Padding(0, px(12), 0, px(12)), ColumnCount = 1, RowCount = 2 };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 57));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
        name = TextLabel(nameFont);
        connection = TextLabel(detailFont);
        title.Controls.Add(name, 0, 0);
        title.Controls.Add(connection, 0, 1);
        identity.Controls.Add(title, 1, 0);
        Controls.Add(identity, 0, 0);

        var charge = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, px(26), 0),
            Padding = new Padding(0, px(10), 0, px(16)), ColumnCount = 2, RowCount = 2 };
        charge.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, px(89)));
        charge.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        charge.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        charge.RowStyles.Add(new RowStyle(SizeType.Absolute, px(6)));
        percentage = TextLabel(chargeFont);
        meter = new DashboardMeter { Dock = DockStyle.Fill, Margin = Padding.Empty };
        charge.Controls.Add(percentage, 0, 0);
        charge.Controls.Add(meter, 0, 1);
        charge.SetColumnSpan(meter, 2);

        state = new DashboardState
        {
            Font = detailFont, Dock = DockStyle.Fill, Margin = Padding.Empty
        };
        charge.Controls.Add(state, 1, 0);
        Controls.Add(charge, 1, 0);

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty,
            Padding = new Padding(0, 0, px(8), 0) };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, px(40)));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        show = new DashboardSwitch { Dock = DockStyle.Fill, Margin = Padding.Empty, TabIndex = 0 };
        options = new DashboardButton { Glyph = MenuIcon.More, Quiet = true, Size = new Size(px(32), px(34)),
            Margin = new Padding(px(4), 0, 0, 0), Anchor = AnchorStyles.Left, TabIndex = 1 };
        show.CheckedChanged += delegate { if (!updating) setVisible(DeviceId, show.Checked); };
        options.Click += delegate { editDevice(DeviceId); };
        actions.Controls.Add(show, 0, 0);
        actions.Controls.Add(options, 1, 0);
        Controls.Add(actions, 2, 0);
    }

    internal static void SetColumns(TableLayoutPanel layout, Func<int, int> px, int edge)
    {
        layout.ColumnCount = 3;
        layout.RowCount = 1;
        layout.Padding = new Padding(px(16), edge, 0, edge);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, px(254)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, px(104)));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    }

    internal static void AdjustColumns(TableLayoutPanel layout, int width, int dpi)
    {
        bool compact = width < 715 * dpi / 96;
        float charge = (compact ? 228 : 254) * dpi / 96f;
        if (layout.ColumnStyles[1].Width != charge) layout.ColumnStyles[1].Width = charge;
    }

    public void SetReading(Reading reading, string originalName, bool low, bool visible, bool animate, ToolTip tips)
    {
        bool contrast = SystemInformation.HighContrast;
        var primary = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Text;
        var muted = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted;
        var accent = contrast ? SystemColors.Highlight : WidgetMenuRenderer.Accent;
        var alert = contrast ? primary : WidgetMenuRenderer.Warning;
        bool powered = reading.Charging == true || reading.UsbPowered;
        AccessibleName = reading.Name;
        name.Text = reading.Name;
        name.ForeColor = primary;
        connection.Text = reading.ConnectionLabel;
        connection.ForeColor = muted;
        percentage.Text = reading.PercentText;
        percentage.ForeColor = reading.IsStale || !reading.Level.HasValue ? muted : low ? alert : primary;
        percentage.AccessibleName = reading.Level.HasValue ? (reading.IsStale ? "Попередній заряд " : "Заряд ") + reading.PercentText : "Відсоток заряду недоступний";
        meter.Visible = reading.Level.HasValue;
        meter.SetReading(reading.Level, reading.IsStale ? muted : low ? alert : accent, reading.IsStale, animate);
        state.Text = reading.Charging == true ? "Заряджається" : reading.UsbPowered ? "Від кабелю" :
            !reading.Level.HasValue ? "Немає даних" : low ? "Низький заряд" : "";
        state.Visible = state.Text.Length > 0;
        state.ForeColor = contrast ? primary : powered ? accent : low ? alert : muted;
        state.Emphasized = powered || low;
        state.Invalidate();
        var explanation = ExplainReading(reading, state.Text);
        state.AccessibleDescription = explanation;
        percentage.AccessibleDescription = explanation;
        tips.SetToolTip(state, explanation);
        tips.SetToolTip(percentage, explanation);
        tips.SetToolTip(name, originalName == reading.Name ? reading.Name : reading.Name + Environment.NewLine + originalName);
        tips.SetToolTip(connection, connection.Text);
        tips.SetToolTip(show, "Показувати заряд цього пристрою на панелі завдань");
        tips.SetToolTip(options, "Змінити назву й нагадування");
        show.AccessibleName = "Показувати на панелі завдань «" + reading.Name + "»";
        options.AccessibleName = "Налаштувати «" + reading.Name + "»";
        updating = true;
        try { show.Checked = visible; }
        finally { updating = false; }
    }

    private static string ExplainReading(Reading reading, string shortStatus)
    {
        if (!reading.Level.HasValue && reading.Charging != true && !reading.UsbPowered)
            return "Пристрій знайдено. Щоб дізнатися, чи доступні дані про заряд, натисніть «Перевірити підключення».";
        if (reading.IsStale && reading.SampledAt.HasValue)
            return "Останнє значення " + reading.PercentText + " · " + reading.SampleTime;
        if (reading.Approximate) return "Пристрій повідомляє приблизний рівень заряду.";
        return shortStatus.Length > 0 ? shortStatus : "Заряд " + reading.PercentText;
    }

    private static Label TextLabel(Font font)
    {
        return new Label { Font = font, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    }
}
