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
        if (!WindowsCompatibility.HasFramework48())
        {
            const string message = "Для запуска установите .NET Framework 4.8 или новее.";
            if (args.Length == 2 && args[0] == "--scan") File.WriteAllText(args[1], message);
            else MessageBox.Show(message, "Заряд устройств", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Environment.ExitCode = 1;
            return;
        }
        if (args.Length == 2 && args[0] == "--scan")
        {
            try
            {
                var scan = Hardware.Scan().GetAwaiter().GetResult();
                var rows = scan.Readings.Select(row => string.Join("\t", row.Name, row.Connection,
                    (row.Level.HasValue ? row.PercentText : row.Status) +
                    (row.Charging == true ? " · Заряжается" : row.Charging == false ? " · Не заряжается" : "")));
                if (scan.StatusMessage != null) rows = rows.Concat(new[] { scan.StatusMessage });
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
}

sealed class BatteryWindow : Form
{
    private static Color Background { get { return SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Background; } }
    private static Color Surface { get { return SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Surface; } }
    private static Color Line { get { return SystemInformation.HighContrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border; } }
    private static Color Primary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Text; } }
    private static Color Secondary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted; } }
    private static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.Highlight : WidgetMenuRenderer.Accent; } }
    private readonly FlowLayoutPanel list;
    private readonly Label summary;
    private readonly Label status;
    private readonly TableLayoutPanel columnHeader;
    private readonly TextBox search;
    private readonly ContextMenuStrip filterMenu;
    private readonly ToolTip tips = new ToolTip { AutoPopDelay = 10000 };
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
    private readonly Font heading = new Font("Segoe UI Semibold", 23);
    private readonly Font deviceFont = new Font("Segoe UI Semibold", 11);
    private readonly Font percentageFont = new Font("Segoe UI Semibold", 16);
    private readonly Font regular = new Font("Segoe UI", 10);
    private readonly Font small = new Font("Segoe UI", 9);
    private string emptyMessage = "Подключите устройство по Bluetooth, через USB-приёмник или кабель.";
    private int selectedFilter;
    private bool scanning, probing, refreshPending, exiting, initialSizeAdjusted;
    private const int InitialClientHeight = 580;
    private const int DeviceRowHeight = 66;

    public BatteryWindow()
    {
        Text = "Заряд устройств";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Background;
        ForeColor = Primary;
        Font = regular;
        ClientSize = new Size(746, InitialClientHeight);
        MinimumSize = new Size(634, 360);
        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(24, 14, 24, 8), ColumnCount = 1, RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        Controls.Add(layout);

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12), ColumnCount = 4, RowCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 55));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 63));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 37));
        var logo = DeviceMark(DeviceKind.Other, true, 42);
        header.Controls.Add(logo, 0, 0);
        header.SetRowSpan(logo, 2);
        var title = new Label { Text = Text, Font = heading, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.BottomLeft, AutoEllipsis = true };
        summary = new Label { Text = "Поиск устройств…", Dock = DockStyle.Fill, Margin = Padding.Empty,
            Font = small, ForeColor = Secondary, TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true };
        header.Controls.Add(title, 1, 0);
        header.Controls.Add(summary, 1, 1);
        refresh = new DashboardButton { Text = "Обновить", Glyph = MenuIcon.Refresh, Prominent = true,
            Size = new Size(114, 36), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        refresh.Click += delegate { RefreshReadings(); };
        header.Controls.Add(refresh, 3, 0);
        header.SetRowSpan(refresh, 2);
        layout.Controls.Add(header, 0, 0);

        var tools = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12), ColumnCount = 2, RowCount = 1 };
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        tools.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var searchField = new DashboardCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0),
            Padding = new Padding(10, 0, 10, 0), ColumnCount = 3, RowCount = 1 };
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 25));
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchField.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var magnifier = new DashboardGlyph(MenuIcon.Search) { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var searchLabel = new Label { Text = "Поиск", ForeColor = Secondary, Font = small, Dock = DockStyle.Fill,
            Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.IBeam };
        search = new TextBox
        {
            BorderStyle = BorderStyle.None, MaxLength = 120, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty,
            AccessibleName = "Поиск устройств", BackColor = searchField.BackColor, ForeColor = Primary
        };
        magnifier.Click += delegate { search.Focus(); };
        searchLabel.Click += delegate { search.Focus(); };
        searchField.Click += delegate { search.Focus(); };
        search.Enter += delegate { searchField.Invalidate(); };
        search.Leave += delegate { searchField.Invalidate(); };
        searchField.Controls.Add(magnifier, 0, 0);
        searchField.Controls.Add(searchLabel, 1, 0);
        searchField.Controls.Add(search, 2, 0);
        tools.Controls.Add(searchField, 0, 0);
        var filter = new DashboardButton
        {
            Text = "Все устройства", Glyph = MenuIcon.Filter, Dock = DockStyle.Fill, Margin = Padding.Empty,
            AccessibleDescription = "Фильтр списка по состоянию заряда"
        };
        filterMenu = new ContextMenuStrip();
        WidgetMenuRenderer.Style(filterMenu, regular);
        var filterOptions = new[] { "Все устройства", "Актуальный заряд", "Последний замер", "Без процента" };
        for (int index = 0; index < filterOptions.Length; index++)
        {
            int option = index;
            var item = new ToolStripMenuItem(filterOptions[index]) { CheckOnClick = true, Checked = index == 0 };
            item.Click += delegate
            {
                selectedFilter = option;
                foreach (ToolStripMenuItem choice in filterMenu.Items) choice.Checked = choice == item;
                filter.Text = item.Text;
                ApplyDashboardFilter();
            };
            filterMenu.Items.Add(item);
        }
        filter.Click += delegate { filterMenu.Show(filter, new Point(filter.Width, filter.Height), ToolStripDropDownDirection.BelowLeft); };
        tools.Controls.Add(filter, 1, 0);
        layout.Controls.Add(tools, 0, 1);

        var frame = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(1), ColumnCount = 1, RowCount = 2,
            BackColor = Line
        };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        columnHeader = DeviceColumns(false);
        columnHeader.Dock = DockStyle.Fill;
        columnHeader.BackColor = SystemInformation.HighContrast ? SystemColors.Control : WidgetMenuRenderer.Background;
        columnHeader.Controls.Add(ColumnLabel("Устройство"), 0, 0);
        columnHeader.Controls.Add(ColumnLabel("Заряд"), 1, 0);
        columnHeader.Controls.Add(ColumnLabel("Состояние"), 2, 0);
        columnHeader.Controls.Add(ColumnLabel("Виджет", ContentAlignment.MiddleCenter), 3, 0);
        frame.Controls.Add(columnHeader, 0, 0);
        list = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AccessibleName = "Подключённые устройства", BackColor = Surface };
        list.SizeChanged += delegate { ResizeRows(); };
        frame.Controls.Add(list, 0, 1);
        layout.Controls.Add(frame, 0, 2);
        search.TextChanged += delegate { ApplyDashboardFilter(); };
        DpiChanged += delegate { BeginInvoke(new Action(() => { if (!exiting) RenderDashboardList(currentReadings, true); })); };

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 8, 0, 0),
            ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        status = new Label { Dock = DockStyle.Fill, ForeColor = Secondary, Font = small, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        footer.Controls.Add(status, 0, 0);
        var quit = new DashboardButton { Text = "Выход", Glyph = MenuIcon.Exit, Quiet = true, Size = new Size(89, 33),
            Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        quit.Click += delegate { ExitApplication(); };
        footer.Controls.Add(quit, 1, 0);
        layout.Controls.Add(footer, 0, 3);

        batteryIcon = CreateBatteryIcon();
        Icon = batteryIcon;
        menu = new ContextMenuStrip();
        WidgetMenuRenderer.Style(menu, regular);
        menu.Items.Add(new ToolStripMenuItem("Управление устройствами", null, delegate { ShowWindow(); }) { Tag = MenuIcon.Devices });
        var withCharge = new ToolStripMenuItem("На панели только с процентом") { Tag = MenuIcon.Charge, CheckOnClick = true, Checked = settings.OnlyWithCharge };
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
        menu.Items.Add(new ToolStripMenuItem("Скопировать список USB-устройств", null, delegate { CopyUsbInventory(); }) { Tag = MenuIcon.Copy });
        menu.Items.Add(new ToolStripMenuItem("Выход", null, delegate { ExitApplication(); }) { Tag = MenuIcon.Exit });
        var options = new DashboardButton { Text = "Настройки", Glyph = MenuIcon.Settings, Size = new Size(116, 36),
            Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        options.Click += delegate { menu.Show(options, new Point(0, options.Height)); };
        header.Controls.Add(options, 2, 0);
        header.SetRowSpan(options, 2);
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
            AdjustInitialHeight(currentReadings.Count);
            ShowReadings(currentReadings);
            status.Text = scan.StatusMessage ?? "Обновлено в " + DateTime.Now.ToString("HH:mm:ss");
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
                currentReadings = currentReadings.Select(reading => reading.WithoutFreshTelemetry()).ToList();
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
        ShowReadings(currentReadings);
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
        var lines = currentReadings.Select(reading =>
        {
            var state = reading.Level.HasValue ? reading.PercentText : reading.Status;
            if (reading.IsStale && reading.SampledAt.HasValue)
                state += " (последний замер " + reading.SampleTime + ") · " + reading.Status;
            var power = reading.Charging == true ? "Заряжается" : reading.UsbPowered ? "Питание от USB" : "";
            if (power.Length > 0 && state.IndexOf(power, StringComparison.OrdinalIgnoreCase) < 0) state += " · " + power;
            return reading.Name + " · " + reading.Connection +
                (reading.ProductCode == null ? "" : " · VID:PID " + reading.ProductCode) + " · " + state;
        });
        try
        {
            Clipboard.SetText(currentReadings.Count == 0 ? "Устройства не найдены" : string.Join(Environment.NewLine, lines));
            status.Text = "Сведения скопированы";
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

    private async void CopyUsbInventory()
    {
        var lines = await System.Threading.Tasks.Task.Run(() => Native.ReadUsbInventory());
        if (exiting) return;
        try
        {
            Clipboard.SetText(lines.Count == 0 ? "USB-устройства не найдены" : string.Join(Environment.NewLine, lines));
            status.Text = "Список USB-устройств скопирован";
        }
        catch (ExternalException)
        {
            ShowWindow();
            status.Text = "Буфер обмена недоступен";
        }
    }

    private void ExitApplication()
    {
        exiting = true;
        Close();
    }

    private void ShowReadings(IList<Reading> readings, string message = null)
    {
        emptyMessage = message ?? "Подключите устройство по Bluetooth, через USB-приёмник или кабель.";
        RenderDashboardList(readings, true);
    }

    private void ApplyDashboardFilter()
    {
        RenderDashboardList(currentReadings, false);
    }

    private void AdjustInitialHeight(int count)
    {
        if (initialSizeAdjusted) return;
        initialSizeAdjusted = true;
        if (WindowState != FormWindowState.Normal || ClientSize.Height != LogicalToDeviceUnits(InitialClientHeight)) return;
        int rows = Math.Max(2, Math.Min(5, count));
        ClientSize = new Size(ClientSize.Width, LogicalToDeviceUnits(250 + DeviceRowHeight * rows));
    }

    private void RenderDashboardList(IList<Reading> readings, bool keepScroll)
    {
        int scroll = keepScroll ? Math.Abs(list.AutoScrollPosition.Y) : 0;
        var focus = list.Controls.Cast<Control>().FirstOrDefault(card => card.ContainsFocus);
        var focusedDevice = focus == null ? null : focus.Tag as string;
        string query = search.Text.Trim();
        var originals = readings.GroupBy(reading => reading.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Name, StringComparer.OrdinalIgnoreCase);
        var result = PresentedReadings(readings).Where(reading => MatchesFilter(reading, selectedFilter) &&
            MatchesSearch(reading, query, originals[reading.Id])).ToList();
        var fresh = readings.Count(reading => MatchesFilter(reading, 1));
        summary.Text = result.Count == readings.Count
            ? "Всего " + readings.Count + "  ·  Актуальных замеров " + fresh
            : "Показано " + result.Count + " из " + readings.Count;
        tips.RemoveAll();
        tips.SetToolTip(refresh, "Обновить заряд (F5)");
        tips.SetToolTip(summary, summary.Text);

        list.SuspendLayout();
        list.AutoScroll = false;
        while (list.Controls.Count > 0) list.Controls[0].Dispose();
        DashboardSwitch restoreFocus = null;
        foreach (var reading in result)
        {
            var row = CreateRow(reading);
            list.Controls.Add(row);
            if (string.Equals(reading.Id, focusedDevice, StringComparison.OrdinalIgnoreCase))
                restoreFocus = row.Controls.OfType<DashboardSwitch>().FirstOrDefault();
        }
        if (result.Count == 0)
            list.Controls.Add(CreateEmptyCard(readings.Count == 0));
        ResizeRows();
        list.ResumeLayout();
        if (restoreFocus != null) restoreFocus.Focus();
        list.AutoScrollPosition = new Point(0, scroll);
    }

    private Control CreateEmptyCard(bool noDevices)
    {
        var card = new TableLayoutPanel { Height = LogicalToDeviceUnits(96), Margin = Padding.Empty, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(LogicalToDeviceUnits(15)) };
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        card.Controls.Add(new Label { Text = noDevices ? "Список устройств пуст" : "Совпадений нет",
            Font = deviceFont, ForeColor = Primary, Dock = DockStyle.Fill, Margin = Padding.Empty, AutoEllipsis = true }, 0, 0);
        card.Controls.Add(new Label { Text = noDevices ? emptyMessage : "Измените запрос или фильтр.",
            ForeColor = Secondary, Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 1);
        return card;
    }

    private static bool MatchesSearch(Reading reading, string query, string originalName)
    {
        if (query.Length == 0) return true;
        var fields = new[] { reading.Name, reading.Connection, reading.ProductCode, originalName };
        return fields.Any(value => value != null && value.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    internal static bool MatchesFilter(Reading reading, int selection)
    {
        switch (selection)
        {
            case 1: return reading.Level.HasValue && !reading.IsStale;
            case 2: return reading.Level.HasValue && reading.IsStale;
            case 3: return !reading.Level.HasValue;
            default: return true;
        }
    }

    private const int ChargeColumnWidth = 115;
    private const int StateColumnWidth = 145;
    private const int WidgetColumnWidth = 65;
    private const int DeviceInset = 14;

    private TableLayoutPanel DeviceColumns(bool scale)
    {
        var row = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        row.Padding = new Padding(scale ? LogicalToDeviceUnits(DeviceInset) : DeviceInset, scale ? 1 : 0, 0, 0);
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, scale ? LogicalToDeviceUnits(ChargeColumnWidth) : ChargeColumnWidth));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, scale ? LogicalToDeviceUnits(StateColumnWidth) : StateColumnWidth));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, scale ? LogicalToDeviceUnits(WidgetColumnWidth) : WidgetColumnWidth));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return row;
    }

    private Label ColumnLabel(string label, ContentAlignment alignment = ContentAlignment.MiddleLeft)
    {
        return new Label
        {
            Text = label, Font = small, ForeColor = Secondary, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = alignment, AutoEllipsis = true
        };
    }

    private Control CreateRow(Reading reading)
    {
        int threshold = settings.ThresholdFor(reading);
        bool low = !reading.IsStale && reading.Level.HasValue && threshold > 0 && reading.Level <= threshold &&
            reading.Charging != true && !reading.UsbPowered;
        bool powered = reading.Charging == true || reading.UsbPowered;
        string state = reading.Charging == true ? "Заряжается" :
            reading.UsbPowered ? "Питание от USB" :
            reading.IsStale ? "Последний замер" :
            !reading.Level.HasValue ? reading.Status : low ? "Низкий заряд" :
            reading.Approximate ? "Оценка заряда" : "Актуально";

        var row = DeviceColumns(true);
        row.Tag = reading.Id;
        row.Height = LogicalToDeviceUnits(DeviceRowHeight);
        row.AccessibleName = reading.Name;
        row.BackColor = Surface;
        row.Paint += delegate(object sender, PaintEventArgs e)
        {
            using (var pen = new Pen(Line)) e.Graphics.DrawLine(pen, 0, 0, row.Width, 0);
        };

        var device = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, LogicalToDeviceUnits(16), 0),
            ColumnCount = 2, RowCount = 1 };
        device.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LogicalToDeviceUnits(44)));
        device.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        device.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        device.Controls.Add(DeviceMark(reading.Kind, false, LogicalToDeviceUnits(34)), 0, 0);
        var title = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            Padding = new Padding(0, LogicalToDeviceUnits(10), 0, LogicalToDeviceUnits(9)),
            ColumnCount = 1, RowCount = 2 };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
        var name = new Label { Text = reading.Name, Font = deviceFont, ForeColor = Primary, Dock = DockStyle.Fill, Margin = Padding.Empty,
            AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        var transport = ColumnLabel(reading.Connection);
        title.Controls.Add(name, 0, 0);
        title.Controls.Add(transport, 0, 1);
        device.Controls.Add(title, 1, 0);
        row.Controls.Add(device, 0, 0);
        tips.SetToolTip(name, reading.Name);
        tips.SetToolTip(transport, reading.Connection);

        var percentage = new Label
        {
            Text = reading.PercentText, Font = percentageFont,
            ForeColor = reading.IsStale || !reading.Level.HasValue ? Secondary : low && !SystemInformation.HighContrast ?
                WidgetMenuRenderer.Warning : Primary,
            Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft,
            AccessibleName = reading.Level.HasValue ? PercentLabel(reading) : reading.Status
        };

        if (reading.Level.HasValue)
        {
            var charge = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, LogicalToDeviceUnits(22), 0),
                Padding = new Padding(0, LogicalToDeviceUnits(10), 0, LogicalToDeviceUnits(13)), ColumnCount = 1, RowCount = 2 };
            charge.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            charge.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            charge.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(4)));
            var meterColor = reading.IsStale ? Secondary : low && !SystemInformation.HighContrast ? WidgetMenuRenderer.Warning : Accent;
            charge.Controls.Add(percentage, 0, 0);
            charge.Controls.Add(new DashboardMeter(reading.Level.Value, meterColor, reading.IsStale)
                { Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 1);
            row.Controls.Add(charge, 1, 0);
        }
        else row.Controls.Add(percentage, 1, 0);

        var stateInk = SystemInformation.HighContrast ? SystemColors.WindowText : low ? WidgetMenuRenderer.Warning :
            powered ? Accent : Secondary;
        var badge = new DashboardState(stateInk, powered || low)
        {
            Text = state, Font = small, Dock = DockStyle.Fill, Margin = new Padding(0, 0, LogicalToDeviceUnits(8), 0)
        };
        var statusDetail = reading.SampledAt.HasValue ? "Замер " + reading.SampleTime : reading.Status;
        tips.SetToolTip(badge, state == statusDetail ? state : state + Environment.NewLine + statusDetail);
        if (reading.SampledAt.HasValue) tips.SetToolTip(percentage, statusDetail);
        row.Controls.Add(badge, 2, 0);

        var visible = new DashboardSwitch
        {
            AccessibleName = "Показывать на панели задач: " + reading.Name, Dock = DockStyle.Fill,
            Margin = Padding.Empty, Checked = settings.IsEnabled(reading.Id)
        };
        visible.CheckedChanged += delegate { SetDeviceVisibility(reading, visible.Checked); };
        tips.SetToolTip(visible, "Показывать на панели задач");
        row.Controls.Add(visible, 3, 0);
        return row;
    }

    private static string PercentLabel(Reading reading)
    {
        return (reading.IsStale ? "Последний замер " : "Заряд ") + reading.PercentText;
    }

    private static Control DeviceMark(DeviceKind kind, bool header, int size)
    {
        var mark = new Panel { Size = new Size(size, size), Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        mark.Paint += delegate(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color tint = SystemInformation.HighContrast ? SystemColors.Control :
                header ? Color.FromArgb(34, 61, 51) : Color.FromArgb(43, 49, 58);
            using (var background = new SolidBrush(tint))
            using (var badge = WidgetMenuRenderer.Rounded(mark.ClientRectangle, mark.Width * 0.21f))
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
        var rows = list.Controls.Cast<Control>();
        bool overflowing = rows.Sum(row => row.Height + row.Margin.Vertical) > list.Height;
        int scrollWidth = overflowing ? Math.Max(SystemInformation.VerticalScrollBarWidth, LogicalToDeviceUnits(17)) : 0;
        int width = Math.Max(1, list.Width - scrollWidth);
        var headerPadding = columnHeader.Padding;
        if (headerPadding.Right != scrollWidth)
            columnHeader.Padding = new Padding(headerPadding.Left, headerPadding.Top, scrollWidth, headerPadding.Bottom);
        list.SuspendLayout();
        foreach (var row in rows)
            if (row.Width != width) row.Width = width;
        if (!overflowing) list.AutoScrollPosition = Point.Empty;
        list.AutoScroll = overflowing;
        list.ResumeLayout();
        list.PerformLayout();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.F5)
        {
            RefreshReadings();
            return true;
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            search.Focus();
            search.SelectAll();
            return true;
        }
        if (keyData == Keys.Escape && search.ContainsFocus && search.Text.Length > 0)
        {
            search.Clear();
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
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
            filterMenu.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            batteryIcon.Dispose();
            heading.Dispose();
            deviceFont.Dispose();
            percentageFont.Dispose();
            regular.Dispose();
            small.Dispose();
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
