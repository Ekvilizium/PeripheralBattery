using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

sealed class DeviceOrderWindow : SettingsDialog
{
    private sealed class DeviceEntry
    {
        public Reading Device;
        public string Alias;
        public override string ToString() { return Device.Name + " · " + Device.Connection; }
    }

    private readonly ListBox devices = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly TextBox alias = new TextBox { Dock = DockStyle.Top, MaxLength = 60 };
    private readonly DashboardButton earlier = new DashboardButton { Text = "↑ Выше", Size = new Size(74, 31) };
    private readonly DashboardButton later = new DashboardButton { Text = "↓ Ниже", Size = new Size(74, 31) };
    private bool loadingAlias;

    public DeviceOrderWindow(IEnumerable<Reading> readings, WidgetSettings settings)
        : base("Имена и порядок", new Size(615, 380), new Size(520, 335))
    {
        var layout = CreateLayout();
        layout.Controls.Add(CreateHeader("Имена и порядок", "Выберите устройство, чтобы изменить имя или положение в виджете."), 0, 0);
        var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));

        var orderPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            BackColor = Surface, Margin = new Padding(0, 0, 8, 0), Padding = new Padding(10, 0, 10, 8), TabIndex = 0 };
        orderPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        orderPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        orderPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        orderPanel.Controls.Add(new Label { Text = "Порядок в виджете", ForeColor = Secondary, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty }, 0, 0);
        devices.Margin = Padding.Empty;
        devices.TabIndex = 0;
        orderPanel.Controls.Add(devices, 0, 1);
        var moveButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 8, 0, 0), TabIndex = 1 };
        earlier.Margin = new Padding(0, 0, 7, 0);
        later.Margin = Padding.Empty;
        moveButtons.Controls.Add(earlier);
        moveButtons.Controls.Add(later);
        orderPanel.Controls.Add(moveButtons, 0, 2);

        var namePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
            BackColor = Surface, Padding = new Padding(12, 0, 12, 12), Margin = new Padding(8, 0, 0, 0), TabIndex = 1 };
        namePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        namePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        namePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        namePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        namePanel.Controls.Add(new Label { Text = "Имя в виджете", Font = Strong, Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty }, 0, 0);
        alias.AccessibleName = "Имя на виджете";
        alias.Margin = Padding.Empty;
        namePanel.Controls.Add(alias, 0, 1);
        namePanel.Controls.Add(new Label { Text = "Пустое поле возвращает исходное имя.", ForeColor = Secondary,
            Dock = DockStyle.Fill, AutoEllipsis = true, Margin = Padding.Empty }, 0, 2);

        if (Dark)
        {
            devices.BackColor = Surface;
            devices.ForeColor = ForeColor;
            devices.BorderStyle = BorderStyle.None;
            devices.DrawMode = DrawMode.OwnerDrawFixed;
            devices.DrawItem += DrawDevice;
            DpiChanged += delegate { ResizeDeviceRows(); };
            alias.BackColor = BackColor;
            alias.ForeColor = ForeColor;
            alias.BorderStyle = BorderStyle.FixedSingle;
        }

        editor.Controls.Add(orderPanel, 0, 0);
        editor.Controls.Add(namePanel, 1, 0);
        layout.Controls.Add(editor, 0, 1);
        layout.Controls.Add(CreateActions(), 0, 2);
        Controls.Add(layout);

        foreach (var device in readings)
            devices.Items.Add(new DeviceEntry { Device = device, Alias = settings.AliasFor(device.Id) });
        devices.AccessibleName = "Порядок устройств на виджете";
        devices.SelectedIndexChanged += delegate { LoadSelection(); };
        alias.TextChanged += delegate
        {
            var entry = devices.SelectedItem as DeviceEntry;
            if (!loadingAlias && entry != null)
            {
                entry.Alias = alias.Text;
                devices.Invalidate(devices.GetItemRectangle(devices.SelectedIndex));
            }
        };
        earlier.Click += delegate { MoveSelection(-1); };
        later.Click += delegate { MoveSelection(1); };
        if (devices.Items.Count > 0) devices.SelectedIndex = 0;
        LoadSelection();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (Dark) ResizeDeviceRows();
    }

    private void ResizeDeviceRows()
    {
        devices.ItemHeight = LogicalToDeviceUnits(44);
    }

    private void DrawDevice(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= devices.Items.Count) return;
        var entry = (DeviceEntry)devices.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var brush = new SolidBrush(selected ? Line : Surface)) e.Graphics.FillRectangle(brush, e.Bounds);
        var dividerColor = selected ? WidgetMenuRenderer.Accent : Line;
        using (var divider = new Pen(dividerColor))
        {
            if (selected) e.Graphics.DrawLine(divider, e.Bounds.Left, e.Bounds.Top, e.Bounds.Left, e.Bounds.Bottom - 1);
            else e.Graphics.DrawLine(divider, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }
        var graphics = e.Graphics;
        var state = graphics.Save();
        float scale = DeviceDpi / 96f;
        graphics.TranslateTransform(e.Bounds.Left + 10 * scale, e.Bounds.Top + (e.Bounds.Height - 16 * scale) / 2);
        graphics.ScaleTransform(scale, scale);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(selected ? WidgetMenuRenderer.Accent : Secondary, 1.35f)
        { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            TaskbarWidget.DrawGlyph(graphics, pen, entry.Device.Kind, 8, 0);
        graphics.Restore(state);

        int left = LogicalToDeviceUnits(36);
        var line = new Rectangle(e.Bounds.X + left, e.Bounds.Y, e.Bounds.Width - left - LogicalToDeviceUnits(7), e.Bounds.Height);
        line.Y += e.Bounds.Height / 2 - Font.Height - 1;
        line.Height = Font.Height + 2;
        const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        string name = string.IsNullOrWhiteSpace(entry.Alias) ? entry.Device.Name : entry.Alias.Trim();
        TextRenderer.DrawText(e.Graphics, name, Strong, line, ForeColor, flags);
        line.Y += line.Height;
        TextRenderer.DrawText(e.Graphics, entry.Device.Connection, Font, line, Secondary, flags);
        if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
    }

    private void LoadSelection()
    {
        var entry = devices.SelectedItem as DeviceEntry;
        loadingAlias = true;
        alias.Text = entry == null ? "" : entry.Alias;
        loadingAlias = false;
        alias.Enabled = entry != null;
        earlier.Enabled = devices.SelectedIndex > 0;
        later.Enabled = devices.SelectedIndex >= 0 && devices.SelectedIndex < devices.Items.Count - 1;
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
    }

    public void Apply(WidgetSettings settings)
    {
        var entries = devices.Items.Cast<DeviceEntry>().ToArray();
        foreach (var entry in entries) settings.SetAlias(entry.Device.Id, entry.Alias);
        settings.SetOrder(entries.Select(entry => entry.Device.Id));
    }
}
