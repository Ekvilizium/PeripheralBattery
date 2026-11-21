using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed class DeviceOrderWindow : Form
{
    private sealed class DeviceEntry
    {
        public Reading Device;
        public string Alias;
        public override string ToString() { return Device.Name + " · " + Device.Connection; }
    }

    private readonly ListBox devices = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    private readonly TextBox alias = new TextBox { Dock = DockStyle.Top, MaxLength = 60 };
    private readonly Button earlier = new Button { Text = "Выше", AutoSize = true };
    private readonly Button later = new Button { Text = "Ниже", AutoSize = true };
    private bool loadingAlias;

    public DeviceOrderWindow(IEnumerable<Reading> readings, WidgetSettings settings)
    {
        Text = "Имена и порядок";
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new Size(520, 350);
        MinimumSize = new Size(370, 295);
        MaximizeBox = false;
        MinimizeBox = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var moveButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        moveButtons.Controls.Add(earlier);
        moveButtons.Controls.Add(later);
        var editBox = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(3, 12, 3, 9) };
        var label = new Label { Text = "Имя на виджете (можно оставить пустым)", AutoSize = true, Dock = DockStyle.Fill };
        alias.AccessibleName = "Имя на виджете";
        editBox.Controls.Add(label, 0, 0);
        editBox.Controls.Add(alias, 0, 1);

        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var cancel = new Button { Text = "Отмена", AutoSize = true, DialogResult = DialogResult.Cancel };
        var save = new Button { Text = "Сохранить", AutoSize = true, DialogResult = DialogResult.OK };
        actions.Controls.Add(save);
        actions.Controls.Add(cancel);
        AcceptButton = save;
        CancelButton = cancel;
        if (!SystemInformation.HighContrast)
        {
            BackColor = WidgetMenuRenderer.Background;
            ForeColor = WidgetMenuRenderer.Text;
            devices.BackColor = WidgetMenuRenderer.Surface;
            devices.ForeColor = WidgetMenuRenderer.Text;
            devices.BorderStyle = BorderStyle.None;
            devices.DrawMode = DrawMode.OwnerDrawFixed;
            devices.ItemHeight = Font.Height * 3;
            devices.DrawItem += DrawDevice;
            alias.BackColor = WidgetMenuRenderer.Surface;
            alias.ForeColor = WidgetMenuRenderer.Text;
            alias.BorderStyle = BorderStyle.FixedSingle;
            label.ForeColor = WidgetMenuRenderer.Muted;
            foreach (var button in new[] { earlier, later, cancel, save })
            {
                bool confirm = button == save;
                button.FlatStyle = FlatStyle.Flat;
                button.MinimumSize = new Size(78, 32);
                button.ForeColor = confirm ? WidgetMenuRenderer.Background : WidgetMenuRenderer.Text;
                button.BackColor = confirm ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Surface;
                button.FlatAppearance.BorderColor = confirm ? WidgetMenuRenderer.Accent : WidgetMenuRenderer.Border;
                button.FlatAppearance.MouseOverBackColor = confirm ? Color.FromArgb(159, 240, 204) : WidgetMenuRenderer.Border;
            }
        }

        layout.Controls.Add(devices, 0, 0);
        layout.Controls.Add(moveButtons, 0, 1);
        layout.Controls.Add(editBox, 0, 2);
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);

        foreach (var device in readings)
            devices.Items.Add(new DeviceEntry { Device = device, Alias = settings.AliasFor(device.Id) });
        devices.AccessibleName = "Порядок устройств на виджете";
        devices.SelectedIndexChanged += delegate { LoadSelection(); };
        alias.TextChanged += delegate
        {
            var entry = devices.SelectedItem as DeviceEntry;
            if (!loadingAlias && entry != null) entry.Alias = alias.Text;
        };
        earlier.Click += delegate { MoveSelection(-1); };
        later.Click += delegate { MoveSelection(1); };
        if (devices.Items.Count > 0) devices.SelectedIndex = 0;
        LoadSelection();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleCaption(Handle);
    }

    private void DrawDevice(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= devices.Items.Count) return;
        var entry = (DeviceEntry)devices.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var brush = new SolidBrush(selected ? WidgetMenuRenderer.Border : WidgetMenuRenderer.Surface))
            e.Graphics.FillRectangle(brush, e.Bounds);
        var line = Rectangle.Inflate(e.Bounds, -11, 0);
        line.Y += e.Bounds.Height / 2 - Font.Height - 1;
        line.Height = Font.Height + 2;
        const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(e.Graphics, entry.Device.Name, Font, line, WidgetMenuRenderer.Text, flags);
        line.Y += line.Height;
        TextRenderer.DrawText(e.Graphics, entry.Device.Connection, Font, line, WidgetMenuRenderer.Muted, flags);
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
