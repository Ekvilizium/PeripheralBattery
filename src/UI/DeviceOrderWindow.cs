using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

sealed class DeviceOrderWindow : SettingsDialog
{
    private const int SuggestedThreshold = 20;
    private const int ThresholdRow = 8;
    private const int ThresholdHeight = 44;
    private const int DeviceTextInset = 36;

    private sealed class DeviceEntry
    {
        public Reading Device;
        public string Alias;
        public bool VisibleOnTaskbar;
        public bool Notify;
        public int AlertAt;
        public string DisplayName { get { return string.IsNullOrWhiteSpace(Alias) ? Device.Name : Alias; } }
        public string Status { get { return VisibleOnTaskbar ? Device.ConnectionLabel : "Не показано на панелі"; } }
        public override string ToString() { return DisplayName + " · " + Status; }
    }

    private readonly ListBox devices = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Margin = Padding.Empty };
    private readonly TextBox alias = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, MaxLength = 60, Margin = Padding.Empty,
        AccessibleName = "Назва на панелі", AccessibleDescription = "Порожнє поле повертає початкову назву пристрою." };
    private readonly TextBox alertAt = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, MaxLength = 6, Margin = Padding.Empty,
        TextAlign = HorizontalAlignment.Right, AccessibleName = "Поріг нагадування у відсотках" };
    private readonly Label deviceName;
    private readonly Label deviceConnection;
    private readonly Label deviceCharge;
    private readonly DashboardButton earlier = new DashboardButton { Glyph = MenuIcon.Up, Quiet = true, AccessibleName = "Перемістити пристрій вище", Dock = DockStyle.Fill };
    private readonly DashboardButton later = new DashboardButton { Glyph = MenuIcon.Down, Quiet = true, AccessibleName = "Перемістити пристрій нижче", Dock = DockStyle.Fill };
    private readonly DashboardButton resetAlias = new DashboardButton { Text = "Скинути", AccessibleName = "Повернути початкову назву", Quiet = true, Dock = DockStyle.Fill };
    private readonly DashboardButton decrease = new DashboardButton { Text = "−", AccessibleName = "Зменшити поріг на один відсотковий пункт", Quiet = true, Dock = DockStyle.Fill };
    private readonly DashboardButton increase = new DashboardButton { Text = "+", AccessibleName = "Збільшити поріг на один відсотковий пункт", Quiet = true, Dock = DockStyle.Fill };
    private readonly CheckBox showOnTaskbar = new SettingsSwitch { Text = "Показувати на панелі завдань", Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly CheckBox notify = new SettingsSwitch { Text = "Нагадувати про низький заряд", Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly DashboardCard editor = new DashboardCard { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10,
        Margin = Padding.Empty };
    private readonly TableLayoutPanel nameLine = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
    private readonly TableLayoutPanel alertLine = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
    private bool loadingSelection;
    private bool orderChanged;
    private int hintedRow = -1;

    public DeviceOrderWindow(IEnumerable<Reading> readings, WidgetSettings settings, string deviceId = null)
        : base("Налаштування пристроїв", new Size(718, 392), new Size(644, 344))
    {
        deviceName = Caption("", Heading);
        deviceConnection = Caption("", Small, Secondary);
        deviceCharge = Caption("", Number);
        deviceCharge.TextAlign = ContentAlignment.MiddleRight;
        deviceCharge.AutoEllipsis = false;
        var layout = CreateLayout();
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 254));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 14));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.Controls.Add(CreateDeviceList(), 0, 0);
        body.Controls.Add(CreateEditor(), 2, 0);
        layout.Controls.Add(body, 0, 0);
        layout.Controls.Add(CreateActions(), 0, 1);
        Controls.Add(layout);

        int initialIndex = 0;
        foreach (var device in readings)
        {
            int threshold = settings.ThresholdFor(device);
            int index = devices.Items.Add(new DeviceEntry { Device = device, Alias = settings.AliasFor(device.Id),
                VisibleOnTaskbar = settings.IsEnabled(device.Id), Notify = threshold > 0,
                AlertAt = threshold > 0 ? threshold : SuggestedThreshold });
            if (string.Equals(deviceId, device.Id, StringComparison.OrdinalIgnoreCase)) initialIndex = index;
        }
        devices.SelectedIndexChanged += delegate { LoadSelection(); };
        devices.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyData == (Keys.Control | Keys.Up)) MoveSelection(-1);
            else if (e.KeyData == (Keys.Control | Keys.Down)) MoveSelection(1);
            else return;
            e.SuppressKeyPress = true;
        };
        earlier.Click += delegate { MoveSelection(-1); if (!earlier.Enabled) devices.Focus(); };
        later.Click += delegate { MoveSelection(1); if (!later.Enabled) devices.Focus(); };
        alias.TextChanged += delegate { UpdateSelectedDevice(); };
        resetAlias.Click += delegate
        {
            var entry = devices.SelectedItem as DeviceEntry;
            if (entry == null) return;
            alias.Text = entry.Device.Name;
            alias.Focus();
            alias.SelectAll();
        };
        showOnTaskbar.CheckedChanged += delegate { UpdateSelectedDevice(); };
        notify.CheckedChanged += delegate { UpdateSelectedDevice(); };
        alertAt.TextChanged += delegate { UpdateSelectedDevice(); };
        alertAt.Leave += delegate { NormalizeThreshold(); };
        alertAt.KeyPress += delegate(object sender, KeyPressEventArgs e)
        {
            e.Handled = !char.IsControl(e.KeyChar) && (e.KeyChar < '0' || e.KeyChar > '9');
        };
        alertAt.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyData != Keys.Up && e.KeyData != Keys.Down) return;
            StepThreshold(e.KeyData == Keys.Up ? 1 : -1);
            alertAt.SelectAll();
            e.SuppressKeyPress = true;
        };
        decrease.Click += delegate { StepThreshold(-1); };
        increase.Click += delegate { StepThreshold(1); };
        DpiChanged += delegate { ResizeDeviceRows(); UpdateEditor(); };
        if (devices.Items.Count > 0)
        {
            devices.SelectedIndex = initialIndex;
            ActiveControl = devices;
        }
        else LoadSelection();
    }

    private Control CreateDeviceList()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Margin = Padding.Empty, Padding = new Padding(0, 8, 0, 8), TabIndex = 0 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(6, 0, 0, 5) };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        heading.Controls.Add(Caption("Порядок на панелі", Small, Secondary), 0, 0);
        earlier.Margin = new Padding(0, 3, 4, 3);
        later.Margin = new Padding(0, 3, 0, 3);
        Hints.SetToolTip(earlier, "Вище у списку й на панелі (Ctrl+↑)");
        Hints.SetToolTip(later, "Нижче у списку й на панелі (Ctrl+↓)");
        heading.Controls.Add(earlier, 1, 0);
        heading.Controls.Add(later, 2, 0);
        panel.Controls.Add(heading, 0, 0);
        devices.BackColor = BackColor;
        devices.ForeColor = ForeColor;
        devices.BorderStyle = Dark ? BorderStyle.None : BorderStyle.FixedSingle;
        devices.DrawMode = DrawMode.OwnerDrawFixed;
        devices.AccessibleName = "Пристрої в порядку показу на панелі";
        devices.AccessibleDescription = "Натисніть Ctrl і стрілку вгору або вниз, щоб перемістити вибраний пристрій.";
        devices.DrawItem += DrawDevice;
        devices.MouseMove += delegate(object sender, MouseEventArgs e) { ShowDeviceHint(devices.IndexFromPoint(e.Location)); };
        devices.MouseLeave += delegate { ShowDeviceHint(-1); };
        panel.Controls.Add(devices, 0, 1);
        return panel;
    }

    private Control CreateEditor()
    {
        editor.TabIndex = 1;
        editor.BackColor = Surface;
        editor.Padding = new Padding(17, 11, 17, 11);
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 46, 6, 26, 36, 14, 1, 40, 40, ThresholdHeight })
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        // Шапка як рядок на панелі: назва й підключення ліворуч, заряд великим числом праворуч.
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
        header.Controls.Add(deviceName, 0, 0);
        header.Controls.Add(deviceConnection, 0, 1);
        header.Controls.Add(deviceCharge, 1, 0);
        header.SetRowSpan(deviceCharge, 2);
        editor.Controls.Add(header, 0, 0);

        editor.Controls.Add(Caption("Назва на панелі", Small, Secondary), 0, 2);
        nameLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nameLine.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
        nameLine.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var nameField = CreateCard(1, 1, new Padding(10, 0, 10, 0));
        nameField.CornerRadius = 6;
        nameField.BackColor = BackColor;
        nameField.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nameField.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        StyleInput(alias);
        nameField.Controls.Add(alias, 0, 0);
        nameLine.Controls.Add(nameField, 0, 0);
        resetAlias.Margin = new Padding(6, 0, 0, 0);
        nameLine.Controls.Add(resetAlias, 1, 0);
        editor.Controls.Add(nameLine, 0, 3);

        editor.Controls.Add(new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Line }, 0, 5);
        editor.Controls.Add(showOnTaskbar, 0, 6);
        editor.Controls.Add(notify, 0, 7);

        alertLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        alertLine.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
        alertLine.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        alertLine.Controls.Add(Caption("Поріг нагадування", Font, Secondary), 0, 0);
        var threshold = CreateCard(4, 1, new Padding(2, 0, 2, 0));
        threshold.CornerRadius = 6;
        threshold.BackColor = BackColor;
        threshold.Margin = new Padding(0, 3, 0, 3);
        threshold.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        threshold.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        threshold.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 22));
        threshold.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        threshold.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        decrease.Margin = new Padding(0, 2, 0, 2);
        increase.Margin = decrease.Margin;
        StyleInput(alertAt);
        alertAt.Font = Strong;
        threshold.Controls.Add(decrease, 0, 0);
        threshold.Controls.Add(alertAt, 1, 0);
        var percent = Caption("%", Font, Secondary);
        percent.AutoEllipsis = false;
        percent.Margin = new Padding(0, 2, 0, 2);
        threshold.Controls.Add(percent, 2, 0);
        threshold.Controls.Add(increase, 3, 0);
        alertLine.Controls.Add(threshold, 1, 0);
        editor.Controls.Add(alertLine, 0, ThresholdRow);
        return editor;
    }

    private void StyleInput(TextBox input)
    {
        if (!Dark) return;
        input.BorderStyle = BorderStyle.None;
        input.BackColor = BackColor;
        input.ForeColor = ForeColor;
    }

    private Label Caption(string text, Font font, Color? color = null)
    {
        return new Label { Text = text, Font = font, ForeColor = color ?? ForeColor, Dock = DockStyle.Fill,
            Margin = Padding.Empty, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ResizeDeviceRows();
    }

    private void ResizeDeviceRows()
    {
        devices.ItemHeight = LogicalToDeviceUnits(48);
    }

    private void DrawDevice(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= devices.Items.Count) return;
        var entry = (DeviceEntry)devices.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var background = selected ? (Dark ? WidgetMenuRenderer.Selection : SystemColors.Highlight) : devices.BackColor;
        var primary = selected && !Dark ? SystemColors.HighlightText : ForeColor;
        var secondary = selected && !Dark ? SystemColors.HighlightText : Secondary;
        var selection = Dark ? WidgetMenuRenderer.Accent : SystemColors.HighlightText;
        var graphics = e.Graphics;
        float scale = DeviceDpi / 96f;
        using (var brush = new SolidBrush(Dark ? devices.BackColor : background)) graphics.FillRectangle(brush, e.Bounds);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (selected && Dark)
        {
            var frame = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(1), -LogicalToDeviceUnits(2));
            using (var shape = WidgetMenuRenderer.Rounded(frame, 8 * scale))
            using (var fill = new SolidBrush(background))
            using (var stroke = new Pen(selection))
            {
                graphics.FillPath(fill, shape);
                // Обвідка показує фокус клавіатури замість системного пунктиру.
                if ((e.State & DrawItemState.Focus) != 0 && (e.State & DrawItemState.NoFocusRect) == 0) graphics.DrawPath(stroke, shape);
            }
        }
        var state = graphics.Save();
        graphics.TranslateTransform(e.Bounds.Left + 11 * scale, e.Bounds.Top + (e.Bounds.Height - 16 * scale) / 2);
        graphics.ScaleTransform(scale, scale);
        using (var pen = new Pen(selected && Dark ? primary : secondary, 1.35f)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            TaskbarWidget.DrawGlyph(graphics, pen, entry.Device.Kind, 8, 0);
        graphics.Restore(state);

        int left = LogicalToDeviceUnits(DeviceTextInset);
        const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int nameHeight = TextRenderer.MeasureText(e.Graphics, "Ag", Strong, Size.Empty, flags).Height;
        int statusHeight = TextRenderer.MeasureText(e.Graphics, "Ag", Small, Size.Empty, flags).Height;
        int spacing = LogicalToDeviceUnits(3);
        var line = new Rectangle(e.Bounds.X + left, e.Bounds.Y + (e.Bounds.Height - nameHeight - spacing - statusHeight) / 2 - LogicalToDeviceUnits(1),
            Math.Max(1, e.Bounds.Width - left - LogicalToDeviceUnits(8)), nameHeight);
        TextRenderer.DrawText(e.Graphics, entry.DisplayName, Strong, line, primary, flags);
        line.Y += nameHeight + spacing;
        line.Height = statusHeight;
        TextRenderer.DrawText(e.Graphics, entry.Status, Small, line, secondary, flags);
        if (!Dark && (e.State & DrawItemState.Focus) != 0)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(3), -LogicalToDeviceUnits(4)), primary, background);
    }

    private void ShowDeviceHint(int index)
    {
        if (index == hintedRow) return;
        hintedRow = index;
        string hint = "";
        if (index >= 0 && index < devices.Items.Count)
        {
            var entry = (DeviceEntry)devices.Items[index];
            int width = devices.ClientSize.Width - LogicalToDeviceUnits(DeviceTextInset + 5);
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            using (var context = devices.CreateGraphics())
            {
                if (TextRenderer.MeasureText(context, entry.DisplayName, Strong, Size.Empty, flags).Width > width ||
                    TextRenderer.MeasureText(context, entry.Status, Small, Size.Empty, flags).Width > width)
                    hint = entry.DisplayName + Environment.NewLine + entry.Status;
            }
        }
        Hints.SetToolTip(devices, hint);
    }

    private void LoadSelection()
    {
        var entry = devices.SelectedItem as DeviceEntry;
        loadingSelection = true;
        try
        {
            alias.Text = entry == null ? "" : entry.DisplayName;
            showOnTaskbar.Checked = entry != null && entry.VisibleOnTaskbar;
            notify.Checked = entry != null && entry.Notify;
            alertAt.Text = (entry == null ? SuggestedThreshold : entry.AlertAt).ToString(CultureInfo.InvariantCulture);
        }
        finally { loadingSelection = false; }

        alias.Enabled = entry != null;
        showOnTaskbar.Enabled = entry != null;
        notify.Enabled = entry != null;
        deviceName.Text = entry == null ? "Пристрій не вибрано" : entry.Device.Name;
        deviceConnection.Text = entry == null ? "" : entry.Device.ConnectionLabel;
        deviceCharge.Text = entry != null && entry.Device.Level.HasValue ? entry.Device.PercentText : "";
        Hints.SetToolTip(deviceName, entry == null ? "" : entry.Device.Name);
        earlier.Enabled = devices.SelectedIndex > 0;
        later.Enabled = devices.SelectedIndex >= 0 && devices.SelectedIndex < devices.Items.Count - 1;
        UpdateEditor();
    }

    private void UpdateSelectedDevice()
    {
        var entry = devices.SelectedItem as DeviceEntry;
        if (loadingSelection || entry == null) return;
        var name = alias.Text.Trim();
        entry.Alias = string.Equals(name, entry.Device.Name, StringComparison.Ordinal) ? "" : name;
        entry.VisibleOnTaskbar = showOnTaskbar.Checked;
        entry.Notify = notify.Checked;
        int value;
        if (int.TryParse(alertAt.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value))
            entry.AlertAt = Math.Max(1, Math.Min(99, value));
        UpdateEditor();
        devices.Invalidate(devices.GetItemRectangle(devices.SelectedIndex));
    }

    private void UpdateEditor()
    {
        var entry = devices.SelectedItem as DeviceEntry;
        bool customName = entry != null && !string.IsNullOrWhiteSpace(entry.Alias);
        resetAlias.Visible = customName;
        nameLine.ColumnStyles[1].Width = customName ? LogicalToDeviceUnits(83) : 0;
        bool alertsEnabled = entry != null && entry.Notify;
        // Рядок порога лишається на місці й лише вимикається, щоб вміст не стрибав.
        alertAt.Enabled = alertsEnabled;
        alertAt.ForeColor = alertsEnabled ? ForeColor : Secondary;
        // Число червоніє за тим самим правилом, що й на панелі, і одразу відгукується на зміну порога.
        bool low = alertsEnabled && BatteryWindow.IsLow(entry.Device, entry.AlertAt);
        deviceCharge.ForeColor = low ? WidgetMenuRenderer.Warning :
            entry != null && entry.Device.IsStale ? Secondary : ForeColor;
        decrease.Enabled = alertsEnabled && entry.AlertAt > 1;
        increase.Enabled = alertsEnabled && entry.AlertAt < 99;
    }

    private void NormalizeThreshold()
    {
        var entry = devices.SelectedItem as DeviceEntry;
        if (!loadingSelection && entry != null)
            alertAt.Text = entry.AlertAt.ToString(CultureInfo.InvariantCulture);
    }

    private void StepThreshold(int direction)
    {
        var entry = devices.SelectedItem as DeviceEntry;
        if (entry == null || !entry.Notify) return;
        int value = Math.Max(1, Math.Min(99, entry.AlertAt + direction));
        alertAt.Text = value.ToString(CultureInfo.InvariantCulture);
    }

    private void MoveSelection(int offset)
    {
        int index = devices.SelectedIndex;
        int target = index + offset;
        if (index < 0 || target < 0 || target >= devices.Items.Count) return;
        var entry = devices.Items[index];
        devices.Items.RemoveAt(index);
        devices.Items.Insert(target, entry);
        devices.SelectedIndex = target;
        ShowDeviceHint(-1);
        orderChanged = true;
    }

    public void Apply(WidgetSettings settings)
    {
        UpdateSelectedDevice();
        var entries = devices.Items.Cast<DeviceEntry>().ToArray();
        foreach (var entry in entries)
        {
            settings.SetAlias(entry.Device.Id, entry.Alias);
            settings.SetEnabled(entry.Device.Id, entry.VisibleOnTaskbar);
            settings.SetThreshold(entry.Device, entry.Notify ? entry.AlertAt : 0);
        }
        if (orderChanged) settings.SetOrder(entries.Select(entry => entry.Device.Id));
    }

    private sealed class SettingsSwitch : CheckBox
    {
        private readonly DashboardMotion thumb;

        public SettingsSwitch()
        {
            FlatStyle = FlatStyle.Flat;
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
            var graphics = e.Graphics;
            var background = Parent == null ? BackColor : Parent.BackColor;
            graphics.Clear(background);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = DeviceDpi / 96f;
            WidgetMenuRenderer.DrawToggle(graphics, thumb.Value, Enabled, Width + (int)(13 * scale), Height, scale);
            var area = new Rectangle(0, 0, Math.Max(1, Width - (int)(35 * scale)), Height);
            var color = Enabled ? WidgetMenuRenderer.Text : WidgetMenuRenderer.Muted;
            TextRenderer.DrawText(graphics, Text, Font, area, color,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -1, -1), color, background);
        }
    }
}
