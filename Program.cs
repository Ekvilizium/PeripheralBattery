using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    internal static readonly int ShowDetailsMessage = RegisterWindowMessage("PeripheralBattery.ShowDetails");

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--scan")
        {
            try
            {
                var scan = Hardware.Scan().GetAwaiter().GetResult();
                var rows = scan.Readings.Select(row => string.Join("\t", row.Name, row.Connection,
                    (row.Level.HasValue ? row.Level + "%" : row.Status) +
                    (row.Charging == true ? " · Заряжается" : row.Charging == false ? " · Не заряжается" : "")));
                if (scan.BluetoothUnavailable) rows = rows.Concat(new[] { "Bluetooth недоступен" });
                File.WriteAllLines(args[1], rows);
            }
            catch (Exception error)
            {
                File.WriteAllText(args[1], error.ToString());
                Environment.ExitCode = 1;
            }
            return;
        }

        bool firstInstance;
        using (var instance = new Mutex(true, "Local\\PeripheralBattery", out firstInstance))
        {
            if (!firstInstance)
            {
                PostMessage(new IntPtr(0xffff), ShowDetailsMessage, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // Per-monitor DPI awareness v2
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var window = new BatteryWindow();
            if (args.Length == 1 && args[0] == "--background")
                window.Shown += delegate { window.Hide(); };
            Application.Run(window);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
}

sealed class BatteryWindow : Form
{
    private static Color Background { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(19, 25, 32); } }
    private static Color Primary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Text; } }
    private static Color Secondary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted; } }
    private static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.Highlight : WidgetMenuRenderer.Accent; } }
    private readonly FlowLayoutPanel list;
    private readonly Label status;
    private readonly Button refresh;
    private readonly TaskbarWidget widget;
    private readonly ContextMenuStrip menu;
    private readonly LastCharge lastCharge = new LastCharge();
    private readonly LowBatteryNotice lowBatteryNotice;
    private readonly System.Windows.Forms.Timer connectionRefresh;
    private readonly System.Windows.Forms.Timer receiverProbe;
    private BluetoothConnections bluetoothConnections;
    private readonly WidgetSettings settings = new WidgetSettings(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeripheralBattery", "settings.xml"));
    private IList<Reading> currentReadings = new Reading[0];
    private readonly System.Windows.Forms.Timer timer;
    private readonly Icon batteryIcon;
    private readonly Font heading = new Font("Segoe UI Semibold", 21);
    private readonly Font deviceFont = new Font("Segoe UI Semibold", 12);
    private readonly Font percentageFont = new Font("Segoe UI Semibold", 19);
    private readonly Font regular = new Font("Segoe UI", 10);
    private bool scanning, probing, refreshPending, exiting;

    public BatteryWindow()
    {
        Text = "Заряд устройств";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Background;
        ForeColor = Primary;
        Font = regular;
        ClientSize = new Size(530, 438);
        MinimumSize = new Size(440, 340);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 13, 22, 12), ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 67));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 47));
        Controls.Add(layout);

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10), ColumnCount = 3 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 51));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 119));
        var title = new Label { Text = Text, Font = heading, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        refresh = new DashboardButton { Text = "Обновить", Glyph = MenuIcon.Refresh,
            Anchor = AnchorStyles.Right, Size = new Size(117, 36), Margin = Padding.Empty };
        refresh.Click += delegate { RefreshReadings(); };
        header.Controls.Add(DeviceMark(DeviceKind.Other, true), 0, 0);
        header.Controls.Add(title, 1, 0);
        header.Controls.Add(refresh, 2, 0);
        layout.Controls.Add(header, 0, 0);

        list = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        list.ClientSizeChanged += delegate { ResizeRows(); };
        layout.Controls.Add(list, 0, 1);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 7, 0, 0), ColumnCount = 3, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 94));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        footer.Paint += delegate(object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(WidgetMenuRenderer.Border)) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };
        status = new Label { Dock = DockStyle.Fill, ForeColor = Secondary, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        footer.Controls.Add(status, 0, 0);
        var quit = new DashboardButton { Text = "Выход", Glyph = MenuIcon.Exit, Size = new Size(82, 33), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        quit.Click += delegate { ExitApplication(); };
        footer.Controls.Add(quit, 2, 0);
        layout.Controls.Add(footer, 0, 2);

        batteryIcon = CreateBatteryIcon();
        Icon = batteryIcon;
        menu = new ContextMenuStrip();
        WidgetMenuRenderer.Style(menu, regular);
        menu.Items.Add(new ToolStripMenuItem("Управление устройствами", null, delegate { ShowWindow(); }) { Tag = MenuIcon.Devices });
        var withCharge = new ToolStripMenuItem("Только устройства с процентом") { Tag = MenuIcon.Charge, CheckOnClick = true, Checked = settings.OnlyWithCharge };
        withCharge.CheckedChanged += delegate
        {
            settings.OnlyWithCharge = withCharge.Checked;
            ApplyVisibility();
            SaveSettings();
        };
        var devices = new ToolStripMenuItem("Устройства на панели") { Tag = MenuIcon.Visibility };
        WidgetMenuRenderer.Style((ToolStripDropDownMenu)devices.DropDown, regular);
        devices.DropDownOpening += delegate
        {
            while (devices.DropDownItems.Count > 0) devices.DropDownItems[0].Dispose();
            foreach (var reading in PresentedReadings(currentReadings))
            {
                var item = new ToolStripMenuItem(reading.Name + " · " + reading.Connection)
                {
                    Checked = settings.IsEnabled(reading.Id), CheckOnClick = true, Tag = reading.Kind
                };
                item.CheckedChanged += delegate
                {
                    SetDeviceVisibility(reading, item.Checked);
                    ShowReadings(currentReadings);
                };
                devices.DropDownItems.Add(item);
            }
            if (devices.DropDownItems.Count == 0)
                devices.DropDownItems.Add(new ToolStripMenuItem("Устройства не найдены") { Enabled = false });
        };
        devices.DropDownItems.Add(new ToolStripMenuItem()); // Keeps the submenu available before the first scan.
        menu.Items.Add(devices);
        var deviceOrder = new ToolStripMenuItem("Имена и порядок", null, delegate { EditDeviceOrder(); }) { Tag = MenuIcon.Order };
        menu.Opening += delegate { deviceOrder.Enabled = currentReadings.Count > 0; };
        menu.Items.Add(deviceOrder);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Обновить заряд", null, delegate { RefreshReadings(); }) { Tag = MenuIcon.Refresh });
        menu.Items.Add(withCharge);
        var alertSettings = new ToolStripMenuItem("Пороги предупреждений", null, delegate { EditThresholds(); }) { Tag = MenuIcon.Alert };
        menu.Opening += delegate { alertSettings.Enabled = currentReadings.Count > 0; };
        menu.Items.Add(alertSettings);
        var startup = new ToolStripMenuItem("Запускать с Windows") { Tag = MenuIcon.Startup };
        menu.Opening += delegate
        {
            try { startup.Checked = LoginStartup.IsRegistered(); startup.Enabled = true; }
            catch (UnauthorizedAccessException) { startup.Enabled = false; }
            catch (SecurityException) { startup.Enabled = false; }
            catch (IOException) { startup.Enabled = false; }
        };
        startup.Click += delegate
        {
            try
            {
                LoginStartup.SetRegistered(!startup.Checked, Application.ExecutablePath);
                startup.Checked = !startup.Checked;
            }
            catch (UnauthorizedAccessException) { ReportStartupError(); }
            catch (SecurityException) { ReportStartupError(); }
            catch (IOException) { ReportStartupError(); }
        };
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Скопировать сведения об устройствах", null, delegate { CopyDeviceInfo(); }) { Tag = MenuIcon.Copy });
        menu.Items.Add(new ToolStripMenuItem("Выход", null, delegate { ExitApplication(); }) { Tag = MenuIcon.Exit });
        var options = new DashboardButton { Text = "Меню", Size = new Size(80, 33), Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 5, 0) };
        options.Click += delegate { menu.Show(options, new Point(0, options.Height)); };
        footer.Controls.Add(options, 1, 0);
        widget = new TaskbarWidget(ShowWindow) { ContextMenuStrip = menu };
        lowBatteryNotice = new LowBatteryNotice(ShowWindow);
        connectionRefresh = new System.Windows.Forms.Timer { Interval = 350 };
        connectionRefresh.Tick += delegate { connectionRefresh.Stop(); RefreshReadings(); };
        receiverProbe = new System.Windows.Forms.Timer { Interval = 3500 };
        receiverProbe.Tick += delegate { ProbeSleepingReceivers(); };
        timer = new System.Windows.Forms.Timer { Interval = 30000 };
        timer.Tick += delegate { RefreshReadings(); };
        Shown += delegate
        {
            widget.Start();
            bluetoothConnections = new BluetoothConnections(RequestConnectionRefresh);
            timer.Start();
            receiverProbe.Start();
            RefreshReadings();
        };
    }

    private async void RefreshReadings()
    {
        if (exiting) return;
        if (scanning || probing) { refreshPending = true; return; }
        scanning = true;
        refresh.Enabled = false;
        status.Text = "Проверка устройств…";
        try
        {
            var scan = await Hardware.Scan();
            if (exiting) return;
            currentReadings = lastCharge.Merge(scan.Readings, DateTimeOffset.Now);
            ShowReadings(currentReadings);
            status.Text = scan.BluetoothUnavailable ? "Bluetooth недоступен" :
                "Обновлено в " + DateTime.Now.ToString("HH:mm:ss");
            ApplyVisibility();
            ShowLowChargeAlerts();
        }
        catch (Exception)
        {
            if (exiting) return;
            status.Text = "Ошибка обновления";
            if (currentReadings.Count == 0)
                ShowReadings(currentReadings, "Не удалось проверить устройства. Нажмите «Обновить».");
            else
            {
                currentReadings = currentReadings.Select(reading => reading.Level.HasValue && reading.SampledAt.HasValue
                    ? reading.WithSample(reading.Level.Value, reading.SampledAt.Value, true) : reading).ToList();
                ShowReadings(currentReadings);
                ApplyVisibility();
            }
        }
        finally
        {
            scanning = false;
            if (!exiting)
            {
                refresh.Enabled = true;
                RefreshIfPending();
            }
        }
    }

    private void RequestConnectionRefresh()
    {
        if (exiting || IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(RequestConnectionRefresh)); }
            catch (InvalidOperationException) { }
            return;
        }
        connectionRefresh.Stop();
        connectionRefresh.Start();
    }

    private async void ProbeSleepingReceivers()
    {
        if (scanning || probing || exiting) return;
        var candidates = new HashSet<string>(currentReadings.Where(reading =>
                (reading.IsStale || !reading.Level.HasValue) &&
                (reading.ProductCode == "3151:402D" || reading.ProductCode == "03F0:06BE" || reading.ProductCode == "03F0:02CC"))
            .Select(reading => reading.Id), StringComparer.OrdinalIgnoreCase);
        if (candidates.Count == 0) return;
        var receivers = new HashSet<string>(candidates.Select(id => id.EndsWith(":keyboard", StringComparison.OrdinalIgnoreCase)
            ? id.Substring(0, id.Length - ":keyboard".Length) : id), StringComparer.OrdinalIgnoreCase);
        probing = true;
        try
        {
            var readings = await System.Threading.Tasks.Task.Run(() => Native.ReadUsbDevices(null, receivers));
            if (!exiting && readings.Any(reading => candidates.Contains(reading.Id) && reading.Level.HasValue)) refreshPending = true;
        }
        catch (System.ComponentModel.Win32Exception) { } // The periodic scan retries after handles change.
        finally { probing = false; RefreshIfPending(); }
    }

    private void RefreshIfPending()
    {
        if (exiting || !refreshPending) return;
        refreshPending = false;
        RefreshReadings();
    }

    private void ShowLowChargeAlerts()
    {
        var alerts = new List<Reading>();
        bool dirty = false;
        foreach (var reading in PresentedReadings(currentReadings))
        {
            bool changed;
            if (settings.ObserveLowCharge(reading, out changed)) alerts.Add(reading);
            dirty |= changed;
        }
        if (dirty) SaveSettings();
        lowBatteryNotice.ShowReadings(alerts, Screen.FromControl(widget).WorkingArea);
    }

    private void EditThresholds()
    {
        if (currentReadings.Count == 0) return;
        ShowWindow();
        using (var editor = new BatteryAlertsWindow(PresentedReadings(currentReadings), settings))
        {
            if (editor.ShowDialog(this) != DialogResult.OK) return;
            editor.Apply(settings);
        }
        SaveSettings();
        RequestConnectionRefresh();
    }

    private void ApplyVisibility()
    {
        widget.SetReadings(PresentedReadings(currentReadings).Where(reading => settings.IsEnabled(reading.Id) &&
            (!settings.OnlyWithCharge || reading.Level.HasValue)));
    }

    private IEnumerable<Reading> PresentedReadings(IEnumerable<Reading> readings)
    {
        return settings.InDisplayOrder(readings).Select(reading =>
        {
            var alias = settings.AliasFor(reading.Id);
            return alias.Length == 0 ? reading : reading.WithName(alias);
        });
    }

    private void EditDeviceOrder()
    {
        if (currentReadings.Count == 0) return;
        ShowWindow();
        using (var editor = new DeviceOrderWindow(settings.InDisplayOrder(currentReadings), settings))
        {
            if (editor.ShowDialog(this) != DialogResult.OK) return;
            editor.Apply(settings);
        }
        ShowReadings(currentReadings);
        ApplyVisibility();
        SaveSettings();
    }

    private void SetDeviceVisibility(Reading reading, bool enabled)
    {
        settings.SetEnabled(reading.Id, enabled);
        ApplyVisibility();
        SaveSettings();
    }

    private void SaveSettings()
    {
        try { settings.Save(); }
        catch (IOException) { status.Text = "Настройки не удалось сохранить"; }
        catch (UnauthorizedAccessException) { status.Text = "Настройки не удалось сохранить"; }
    }

    private void CopyDeviceInfo()
    {
        var lines = currentReadings.Select(reading => reading.Name + " · " + reading.Connection +
            (reading.ProductCode == null ? "" : " · " + reading.ProductCode) + " · " +
            (reading.Level.HasValue ? reading.Level.Value + "%" + (reading.IsStale ? " (замер " + reading.SampleTime + ")" : "") : reading.Status) +
            (reading.Charging == true ? " · Заряжается" : reading.UsbPowered && reading.Level.HasValue ? " · Питание от USB" : ""));
        try
        {
            Clipboard.SetText(currentReadings.Count == 0 ? "Устройства не найдены" : string.Join(Environment.NewLine, lines));
        }
        catch (ExternalException)
        {
            ShowWindow();
            status.Text = "Буфер обмена недоступен";
        }
    }

    private void ReportStartupError()
    {
        ShowWindow();
        status.Text = "Не удалось изменить автозапуск";
    }

    private void ExitApplication()
    {
        exiting = true;
        Close();
    }

    private void ShowReadings(IList<Reading> readings, string emptyMessage = "Подключите устройство по Bluetooth или через USB-приёмник.")
    {
        var scroll = list.AutoScrollPosition;
        list.SuspendLayout();
        while (list.Controls.Count > 0) list.Controls[0].Dispose();
        foreach (var reading in PresentedReadings(readings)) list.Controls.Add(CreateRow(reading));
        if (readings.Count == 0)
            list.Controls.Add(new Label { Text = emptyMessage, ForeColor = Secondary, Height = 70, TextAlign = ContentAlignment.MiddleLeft });
        ResizeRows();
        list.ResumeLayout();
        list.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
    }

    private Control CreateRow(Reading reading)
    {
        string detail = reading.Charging == true ? "Заряжается" : reading.UsbPowered ? "Питание от USB" : null;
        if (reading.IsStale) detail = detail == null ? "Последний замер · " + reading.SampleTime : detail + " · Замер " + reading.SampleTime;
        if (detail == null && !reading.Level.HasValue) detail = reading.Status;
        var row = new DashboardCard
        {
            Height = detail == null ? 116 : 137, Margin = new Padding(0, 0, 0, 10), Padding = new Padding(15, 10, 15, 8),
            ColumnCount = 3, RowCount = 5
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bool showPower = reading.Charging == true || reading.UsbPowered;
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, showPower ? 100 : 84));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, detail == null ? 0 : 21));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 2 };
        title.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        title.Controls.Add(new Label { Text = reading.Name, Font = deviceFont, Dock = DockStyle.Fill, Margin = Padding.Empty,
            AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        title.Controls.Add(new Label { Text = reading.Connection, ForeColor = Secondary, Dock = DockStyle.Fill,
            Margin = Padding.Empty, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        var color = reading.IsStale ? Secondary : reading.Level <= 20 ? Color.FromArgb(255, 171, 142) : Accent;
        var percent = new Label
        {
            Text = reading.Level.HasValue ? reading.Level + "%" : "—", Font = percentageFont,
            ForeColor = reading.Level.HasValue ? color : Secondary, Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleRight
        };
        var bar = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 6) };
        bar.Paint += delegate(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = new SolidBrush(SystemInformation.HighContrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border))
            using (var trackShape = WidgetMenuRenderer.Rounded(bar.ClientRectangle, bar.Height / 2f))
                e.Graphics.FillPath(track, trackShape);
            int width = bar.Width * reading.Level.GetValueOrDefault() / 100;
            if (width <= 0) return;
            using (var fill = new SolidBrush(color))
            using (var fillShape = WidgetMenuRenderer.Rounded(new RectangleF(0, 0, width, bar.Height), bar.Height / 2f))
                e.Graphics.FillPath(fill, fillShape);
        };
        bar.Resize += delegate { bar.Invalidate(); };
        row.Controls.Add(DeviceMark(reading.Kind, false), 0, 0);
        row.Controls.Add(title, 1, 0);
        if (showPower)
        {
            var value = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
            value.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20));
            value.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var power = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                AccessibleName = reading.Charging == true ? "Заряжается" : "Питание от USB" };
            power.Paint += delegate(object sender, PaintEventArgs e)
            {
                float scale = 1.35f * power.DeviceDpi / 96f;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(Accent))
                    TaskbarWidget.DrawPowerGlyph(e.Graphics, fill, power.Width / 2f - 3.5f * scale, power.Height / 2f - 6 * scale,
                        scale, reading.Charging == true);
            };
            value.Controls.Add(power, 0, 0);
            value.Controls.Add(percent, 1, 0);
            row.Controls.Add(value, 2, 0);
        }
        else row.Controls.Add(percent, 2, 0);
        if (detail != null)
        {
            var statusLine = new Label { Text = detail, ForeColor = Secondary, Dock = DockStyle.Fill,
                Margin = Padding.Empty, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
            row.Controls.Add(statusLine, 0, 1);
            row.SetColumnSpan(statusLine, 3);
        }
        row.Controls.Add(bar, 0, 2);
        row.SetColumnSpan(bar, 3);
        var divider = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            BackColor = SystemInformation.HighContrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border };
        row.Controls.Add(divider, 0, 3);
        row.SetColumnSpan(divider, 3);
        var visible = new DashboardSwitch
        {
            Text = "На панели задач", AccessibleName = "Показывать на панели задач: " + reading.Name,
            ForeColor = Secondary, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 0), Checked = settings.IsEnabled(reading.Id)
        };
        visible.CheckedChanged += delegate { SetDeviceVisibility(reading, visible.Checked); };
        row.Controls.Add(visible, 0, 4);
        row.SetColumnSpan(visible, 3);
        return row;
    }

    private static Control DeviceMark(DeviceKind kind, bool header)
    {
        var mark = new Panel { Size = new Size(38, 38), Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        mark.Paint += delegate(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color tint = SystemInformation.HighContrast ? SystemColors.Control :
                header ? Color.FromArgb(35, 63, 57) : WidgetMenuRenderer.Border;
            using (var background = new SolidBrush(tint))
            using (var badge = WidgetMenuRenderer.Rounded(mark.ClientRectangle, mark.Width * 0.26f))
                g.FillPath(background, badge);
            float scale = mark.Width / 30f;
            var state = g.Save();
            g.TranslateTransform(mark.Width / 2f, (mark.Height - 16 * scale) / 2f);
            g.ScaleTransform(scale, scale);
            using (var stroke = new Pen(header ? Accent : Primary, 1.35f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                TaskbarWidget.DrawGlyph(g, stroke, kind, 0, 0);
            g.Restore(state);
        };
        return mark;
    }

    private void ResizeRows()
    {
        var width = Math.Max(1, list.Width - (list.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0));
        foreach (Control row in list.Controls)
            if (row.Width != width) row.Width = width;
    }

    private void ShowWindow()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Program.ShowDetailsMessage && widget != null && !exiting) ShowWindow();
        if (m.Msg == 0x0219 && connectionRefresh != null) // WM_DEVICECHANGE
        {
            int change = m.WParam.ToInt32();
            if (change == 0x0007 || change == 0x8000 || change == 0x8004) RequestConnectionRefresh();
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleCaption(Handle);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            Hide();
            e.Cancel = true;
        }
        else exiting = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            receiverProbe.Dispose();
            connectionRefresh.Dispose();
            if (bluetoothConnections != null) bluetoothConnections.Dispose();
            lowBatteryNotice.Dispose();
            widget.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            batteryIcon.Dispose();
            heading.Dispose();
            deviceFont.Dispose();
            percentageFont.Dispose();
            regular.Dispose();
        }
    }

    private static Icon CreateBatteryIcon()
    {
        using (var bitmap = new Bitmap(32, 32))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var outline = new Pen(Accent, 2))
        using (var fill = new SolidBrush(Accent))
        {
            graphics.DrawRectangle(outline, 3, 8, 23, 16);
            graphics.FillRectangle(fill, 27, 12, 3, 8);
            graphics.FillRectangle(fill, 7, 12, 15, 8);
            return CopyIcon(bitmap);
        }
    }

    private static Icon CopyIcon(Bitmap bitmap)
    {
        var handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
