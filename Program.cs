using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("1.4.5.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.5.0")]
[assembly: System.Reflection.AssemblyTitle("PeripheralBattery")]
[assembly: System.Reflection.AssemblyDescription("Заряд підключених пристроїв на панелі завдань Windows")]

static class Program
{
    internal static readonly int ShowDetailsMessage = RegisterWindowMessage("PeripheralBattery.ShowDetails");

    [STAThread]
    private static void Main(string[] args)
    {
        var ukrainian = CultureInfo.GetCultureInfo("uk-UA");
        Thread.CurrentThread.CurrentCulture = ukrainian;
        Thread.CurrentThread.CurrentUICulture = ukrainian;
        if (!WindowsCompatibility.HasFramework48())
        {
            const string message = "Щоб запустити програму, установіть .NET Framework 4.8 або новішу версію.";
            if (args.Length == 2 && args[0] == "--scan") File.WriteAllText(args[1], message);
            else MessageBox.Show(message, "Заряд пристроїв", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                    (row.Charging == true ? " · Заряджається" : row.Charging == false ? " · Не заряджається" : "")));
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

        bool background = (args.Length == 1 && args[0] == "--background") || LoginStartup.IsStartupActivation();
        bool firstInstance;
        using (var instance = new Mutex(true, "Local\\PeripheralBattery", out firstInstance))
        {
            if (!firstInstance)
            {
                if (!background) PostMessage(new IntPtr(0xffff), ShowDetailsMessage, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var window = new BatteryWindow();
            if (background) window.Shown += delegate { window.Hide(); };
            Application.Run(window);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}

sealed class BatteryWindow : Form
{
    private static Color Background { get { return SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Background; } }
    private static Color Primary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Text; } }
    private static Color Secondary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted; } }
    private static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.Highlight : WidgetMenuRenderer.Accent; } }
    private readonly FlowLayoutPanel list;
    private readonly Label summary;
    private readonly Label status;
    private readonly TableLayoutPanel columnHeader;
    private readonly TableLayoutPanel layout, frame;
    private readonly DashboardCard searchField;
    private readonly TextBox search;
    private readonly DashboardButton searchButton, clearSearch;
    private readonly ToolTip tips = new ToolTip { AutoPopDelay = 10000 };
    private readonly Button refresh;
    private readonly TaskbarWidget widget;
    private readonly ContextMenuStrip menu;
    private readonly LastCharge lastCharge = new LastCharge();
    private readonly LowBatteryNotice lowBatteryNotice;
    private readonly System.Windows.Forms.Timer connectionRefresh;
    private readonly System.Windows.Forms.Timer receiverProbe;
    private BluetoothConnections bluetoothConnections;
    private readonly WidgetSettings settings = new WidgetSettings(WindowsCompatibility.SettingsFile());
    private IList<Reading> currentReadings = new Reading[0];
    private readonly System.Windows.Forms.Timer timer;
    private readonly Icon batteryIcon;
    private readonly Font heading = new Font("Segoe UI Semibold", 22);
    private readonly Font deviceFont = new Font("Segoe UI Semibold", 11.5f);
    private readonly Font percentageFont = new Font("Segoe UI Semibold", 20);
    private readonly Font regular = new Font("Segoe UI", 10);
    private readonly Font small = new Font("Segoe UI", 9);
    private const string NoDevicesMessage = "Увімкніть бездротовий пристрій і підключіть його через Bluetooth або USB‑приймач.";
    private string emptyMessage = NoDevicesMessage;
    private bool scanning, probing, refreshPending, exiting, initialSizeAdjusted, firstScanCompleted, devicesAvailable, searchOpen;
    private Task refreshWork, probeWork;
    private const int InitialClientHeight = 510;
    private const int DeviceRowHeight = 78;
    private const int DeviceRowGap = 8;

    public BatteryWindow()
    {
        Text = "Заряд пристроїв";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Background;
        ForeColor = Primary;
        Font = regular;
        ClientSize = new Size(806, InitialClientHeight);
        MinimumSize = new Size(680, 360);
        KeyPreview = true;

        layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(25, 14, 25, 14), ColumnCount = 1, RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 84));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        Controls.Add(layout);

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), ColumnCount = 5, RowCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 63));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 37));
        var logo = DeviceMark(DeviceKind.Other, true, 48);
        header.Controls.Add(logo, 0, 0);
        header.SetRowSpan(logo, 2);
        var title = new Label { Text = Text, Font = heading, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.BottomLeft, AutoEllipsis = true };
        summary = new Label { Text = "Пошук пристроїв…", Dock = DockStyle.Fill, Margin = Padding.Empty,
            Font = small, ForeColor = Secondary, TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true };
        header.Controls.Add(title, 1, 0);
        header.Controls.Add(summary, 1, 1);
        searchButton = new DashboardButton { Glyph = MenuIcon.Search, Size = new Size(37, 37), Anchor = AnchorStyles.Left,
            Margin = Padding.Empty, AccessibleName = "Пошук пристроїв", Enabled = false };
        searchButton.Click += delegate { SetSearchOpen(!searchOpen, true); };
        tips.SetToolTip(searchButton, "Пошук пристроїв (Ctrl+F)");
        header.Controls.Add(searchButton, 2, 0);
        header.SetRowSpan(searchButton, 2);
        refresh = new DashboardButton { Text = "Оновити", Glyph = MenuIcon.Refresh, Prominent = true,
            Size = new Size(112, 37), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        refresh.Click += delegate { RefreshReadings(); };
        header.Controls.Add(refresh, 4, 0);
        header.SetRowSpan(refresh, 2);
        layout.Controls.Add(header, 0, 0);

        searchField = new DashboardCard { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8),
            Padding = new Padding(10, 2, 6, 2), ColumnCount = 4, RowCount = 1, Visible = false };
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 25));
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 53));
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchField.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        searchField.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var magnifier = new DashboardGlyph(MenuIcon.Search) { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var searchLabel = new Label { Text = "Пошук", ForeColor = Secondary, Font = small, Dock = DockStyle.Fill,
            Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.IBeam };
        search = new TextBox
        {
            BorderStyle = BorderStyle.None, MaxLength = 120, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty,
            AccessibleName = "Пошук пристроїв", BackColor = searchField.BackColor, ForeColor = Primary
        };
        magnifier.Click += delegate { search.Focus(); };
        searchLabel.Click += delegate { search.Focus(); };
        searchField.Click += delegate { search.Focus(); };
        search.Enter += delegate { searchField.Invalidate(); };
        search.Leave += delegate { searchField.Invalidate(); };
        searchField.Controls.Add(magnifier, 0, 0);
        searchField.Controls.Add(searchLabel, 1, 0);
        searchField.Controls.Add(search, 2, 0);
        clearSearch = new DashboardButton
        {
            Text = "×", Quiet = true, Dock = DockStyle.Fill, Margin = Padding.Empty,
            Font = deviceFont, Visible = false, AccessibleName = "Очистити пошук"
        };
        clearSearch.Click += delegate { search.Focus(); search.Clear(); };
        searchField.Controls.Add(clearSearch, 3, 0);
        layout.Controls.Add(searchField, 0, 1);

        frame = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 2
        };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        columnHeader = new TableLayoutPanel { Margin = Padding.Empty, Visible = false };
        DeviceTile.SetColumns(columnHeader, value => value, 0);
        columnHeader.Dock = DockStyle.Fill;
        columnHeader.BackColor = SystemInformation.HighContrast ? SystemColors.Control : WidgetMenuRenderer.Background;
        columnHeader.Controls.Add(ColumnLabel("Пристрій"), 0, 0);
        columnHeader.Controls.Add(ColumnLabel("Заряд"), 1, 0);
        var widgetLabel = ColumnLabel("На панелі", ContentAlignment.MiddleCenter);
        widgetLabel.Margin = new Padding(0, 0, 34, 0);
        columnHeader.Controls.Add(widgetLabel, 2, 0);
        frame.Controls.Add(columnHeader, 0, 0);
        list = new DashboardList { Dock = DockStyle.Fill, Margin = Padding.Empty,
            AccessibleName = "Підключені пристрої", BackColor = Background };
        list.SizeChanged += delegate { ResizeRows(); };
        frame.Controls.Add(list, 0, 1);
        layout.Controls.Add(frame, 0, 2);
        search.TextChanged += delegate { ApplySearch(); };
        DpiChanged += delegate
        {
            BeginInvoke(new Action(() =>
            {
                if (exiting) return;
                foreach (var row in list.Controls.OfType<DeviceTile>().ToList()) row.Dispose();
                RenderDashboardList(currentReadings, true);
            }));
        };

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 8, 0, 0),
            ColumnCount = 4, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 223));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        status = new Label { Dock = DockStyle.Fill, ForeColor = Secondary, Font = small, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        footer.Controls.Add(status, 0, 0);
        var help = new DashboardButton { Text = "Довідка", Glyph = MenuIcon.Help, Quiet = true, Size = new Size(100, 36),
            Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        help.Click += delegate { OpenUsageGuide(); };
        footer.Controls.Add(help, 1, 0);
        var diagnostics = new DashboardButton { Text = "Перевірити підключення", Glyph = MenuIcon.Diagnostics, Size = new Size(216, 36),
            Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        diagnostics.Click += delegate { OpenDiagnostics(); };
        footer.Controls.Add(diagnostics, 2, 0);
        var quit = new DashboardButton { Text = "Вихід", Glyph = MenuIcon.Exit, Quiet = true, Size = new Size(90, 36),
            Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        quit.Click += delegate { ExitApplication(); };
        footer.Controls.Add(quit, 3, 0);
        layout.Controls.Add(footer, 0, 3);

        batteryIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? (Icon)SystemIcons.Application.Clone();
        Icon = batteryIcon;
        menu = new ContextMenuStrip();
        var openWindow = new ToolStripMenuItem("Відкрити список пристроїв", null, delegate { ShowWindow(); }) { Tag = MenuIcon.Devices };
        menu.Opening += delegate { openWindow.Available = !Visible; };
        menu.Items.Add(openWindow);
        var withCharge = new ToolStripMenuItem("На панелі лише з відомим зарядом") { Tag = MenuIcon.Charge, CheckOnClick = true, Checked = settings.OnlyWithCharge };
        withCharge.CheckedChanged += delegate
        {
            settings.OnlyWithCharge = withCharge.Checked;
            ApplyVisibility();
            SaveSettings();
        };
        var devices = new ToolStripMenuItem("Пристрої на панелі") { Tag = MenuIcon.Visibility };
        var deviceMenu = (ToolStripDropDownMenu)devices.DropDown;
        WidgetMenuRenderer.Style(deviceMenu, regular);
        devices.DropDownOpening += delegate
        {
            deviceMenu.SuspendLayout();
            try
            {
                while (devices.DropDownItems.Count > 0) devices.DropDownItems[0].Dispose();
                foreach (var reading in PresentedReadings(currentReadings))
                {
                    var label = (reading.Name + " · " + reading.ConnectionLabel).Replace("&", "&&");
                    var item = new ToolStripMenuItem(label)
                    {
                        Checked = settings.IsEnabled(reading.Id), CheckOnClick = true, Tag = reading.Kind
                    };
                    item.CheckedChanged += delegate
                    {
                        SetDeviceVisibility(reading.Id, item.Checked);
                        ShowReadings(currentReadings);
                    };
                    devices.DropDownItems.Add(item);
                }
                if (devices.DropDownItems.Count == 0)
                    devices.DropDownItems.Add(new ToolStripMenuItem("Пристроїв не знайдено") { Enabled = false });
                WidgetMenuRenderer.PrepareMenu(deviceMenu);
            }
            finally { deviceMenu.ResumeLayout(true); }
        };
        devices.DropDownItems.Add(new ToolStripMenuItem()); // Keeps the submenu available before the first scan.
        menu.Items.Add(devices);
        var deviceOrder = new ToolStripMenuItem("Налаштування пристроїв", null, delegate { EditDevice(null); }) { Tag = MenuIcon.Order };
        menu.Opening += delegate { deviceOrder.Enabled = currentReadings.Count > 0; };
        menu.Items.Add(deviceOrder);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Оновити заряд", null, delegate { RefreshReadings(); }) { Tag = MenuIcon.Refresh });
        menu.Items.Add(withCharge);
        var startup = new ToolStripMenuItem("Запускати разом із Windows") { Tag = MenuIcon.Startup };
        bool startupBusy = false;
        menu.Opening += async delegate
        {
            if (startupBusy) return;
            startupBusy = true;
            startup.Enabled = false;
            try { startup.Checked = await LoginStartup.IsRegistered(); startup.Enabled = true; }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (IOException) { }
            catch (InvalidOperationException) { }
            catch (COMException) { }
            finally { startupBusy = false; }
        };
        startup.Click += async delegate
        {
            if (startupBusy) return;
            startupBusy = true;
            startup.Enabled = false;
            try
            {
                bool requested = !startup.Checked;
                startup.Checked = await LoginStartup.SetRegistered(requested, Application.ExecutablePath);
                if (startup.Checked != requested) ReportStartupError();
            }
            catch (UnauthorizedAccessException) { ReportStartupError(); }
            catch (SecurityException) { ReportStartupError(); }
            catch (IOException) { ReportStartupError(); }
            catch (InvalidOperationException) { ReportStartupError(); }
            catch (COMException) { ReportStartupError(); }
            finally { startupBusy = false; startup.Enabled = true; }
        };
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Перевірити підключення", null, delegate { OpenDiagnostics(); }) { Tag = MenuIcon.Diagnostics });
        menu.Items.Add(new ToolStripMenuItem("Довідка", null, delegate { OpenUsageGuide(); }) { Tag = MenuIcon.Help });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Вихід", null, delegate { ExitApplication(); }) { Tag = MenuIcon.Exit });
        WidgetMenuRenderer.Style(menu, regular);
        var options = new DashboardButton { Text = "Налаштування", Glyph = MenuIcon.Settings, Size = new Size(136, 37),
            Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        options.Click += delegate { menu.Show(options, new Point(options.Width, options.Height + LogicalToDeviceUnits(6)), ToolStripDropDownDirection.BelowLeft); };
        header.Controls.Add(options, 3, 0);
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
            RenderDashboardList(currentReadings, false);
            widget.Start();
            bluetoothConnections = new BluetoothConnections(RequestConnectionRefresh);
            timer.Start();
            receiverProbe.Start();
            RefreshReadings();
        };
    }

    private void RefreshReadings()
    {
        if (exiting) return;
        if (scanning || probing) { refreshPending = true; return; }
        refreshWork = UpdateReadings();
    }

    private async Task UpdateReadings()
    {
        scanning = true;
        refresh.Enabled = false;
        status.Text = "Перевіряємо пристрої…";
        try
        {
            var scan = await Hardware.Scan();
            if (exiting) return;
            firstScanCompleted = true;
            currentReadings = lastCharge.Merge(scan.Readings, DateTimeOffset.Now);
            AdjustInitialHeight(currentReadings.Count);
            ShowReadings(currentReadings, animate: true);
            status.Text = scan.StatusMessage == null ? "Оновлено о " + DateTime.Now.ToString("HH:mm") :
                "Не всі пристрої перевірено";
            ApplyVisibility();
            ShowLowChargeAlerts();
        }
        catch (Exception)
        {
            if (exiting) return;
            firstScanCompleted = true;
            status.Text = "Не вдалося оновити заряд";
            if (currentReadings.Count == 0)
                ShowReadings(currentReadings, "Не вдалося перевірити пристрої. Натисніть «Оновити».");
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

    private void ProbeSleepingReceivers()
    {
        if (scanning || probing || exiting) return;
        var candidates = new HashSet<string>(currentReadings.Where(reading =>
                (reading.IsStale || !reading.Level.HasValue) &&
                (reading.ProductCode == "3151:402D" || reading.ProductCode == "03F0:06BE" || reading.ProductCode == "03F0:02CC"))
            .Select(reading => reading.Id), StringComparer.OrdinalIgnoreCase);
        if (candidates.Count == 0) return;
        var receivers = new HashSet<string>(candidates.Select(id => id.EndsWith(":keyboard", StringComparison.OrdinalIgnoreCase)
            ? id.Substring(0, id.Length - ":keyboard".Length) : id), StringComparer.OrdinalIgnoreCase);
        probeWork = ProbeReceivers(candidates, receivers);
    }

    private async Task ProbeReceivers(HashSet<string> candidates, HashSet<string> receivers)
    {
        probing = true;
        try
        {
            var readings = await Task.Run(() => Native.ReadUsbDevices(null, receivers));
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

    private void ApplyVisibility()
    {
        widget.SetReadings(PresentedReadings(currentReadings).Where(IsShownInWidget));
        UpdateSummary();
    }

    private bool IsShownInWidget(Reading reading)
    {
        return settings.IsEnabled(reading.Id) && (!settings.OnlyWithCharge || reading.Level.HasValue);
    }

    private IEnumerable<Reading> PresentedReadings(IEnumerable<Reading> readings)
    {
        return settings.InDisplayOrder(readings).Select(reading =>
        {
            var alias = settings.AliasFor(reading.Id);
            return alias.Length == 0 ? reading : reading.WithName(alias);
        });
    }

    private void EditDevice(string id)
    {
        if (currentReadings.Count == 0) return;
        ShowWindow();
        using (var editor = new DeviceOrderWindow(settings.InDisplayOrder(currentReadings), settings, id))
        {
            if (editor.ShowDialog(this) != DialogResult.OK) return;
            editor.Apply(settings);
        }
        ShowReadings(currentReadings);
        ApplyVisibility();
        SaveSettings();
        RequestConnectionRefresh();
    }

    private void SetDeviceVisibility(string id, bool enabled)
    {
        settings.SetEnabled(id, enabled);
        ApplyVisibility();
        SaveSettings();
    }

    private void SaveSettings()
    {
        try { settings.Save(); }
        catch (IOException) { status.Text = "Не збережено налаштування"; }
        catch (UnauthorizedAccessException) { status.Text = "Не збережено налаштування"; }
    }

    private void ReportStartupError()
    {
        ShowWindow();
        status.Text = "Не вдалося змінити автозапуск";
    }

    private void OpenDiagnostics()
    {
        ShowWindow();
        using (var window = new BatteryDiagnosticsWindow(currentReadings, RefreshDiagnosticsSnapshot)) window.ShowDialog(this);
    }

    private async Task<IList<Reading>> RefreshDiagnosticsSnapshot()
    {
        if (probing && probeWork != null) await probeWork;
        if (!scanning) RefreshReadings();
        if (refreshWork != null) await refreshWork;
        return currentReadings;
    }

    private void OpenUsageGuide()
    {
        ShowWindow();
        DialogResult choice;
        using (var window = new UsageGuideWindow()) choice = window.ShowDialog(this);
        if (choice == DialogResult.Retry) OpenDiagnostics();
    }

    private void ExitApplication()
    {
        exiting = true;
        Close();
    }

    private void ShowReadings(IList<Reading> readings, string message = null, bool animate = false)
    {
        emptyMessage = message ?? NoDevicesMessage;
        RenderDashboardList(readings, true, animate);
    }

    private void ApplySearch()
    {
        clearSearch.Visible = search.TextLength > 0;
        RenderDashboardList(currentReadings, false);
    }

    private void SetSearchOpen(bool open, bool focus)
    {
        if (open && !devicesAvailable) return;
        if (searchOpen != open)
        {
            searchOpen = open;
            searchButton.Selected = open;
            searchField.Visible = open;
            layout.RowStyles[1].Height = open ? LogicalToDeviceUnits(46) : 0;
            if (!open) search.Clear();
        }
        if (!focus) return;
        if (open)
        {
            search.Focus();
            search.SelectAll();
        }
        else searchButton.Focus();
    }

    private void AdjustInitialHeight(int count)
    {
        if (initialSizeAdjusted) return;
        initialSizeAdjusted = true;
        if (WindowState != FormWindowState.Normal || ClientSize.Height != LogicalToDeviceUnits(InitialClientHeight)) return;
        int rows = Math.Max(2, Math.Min(5, count));
        var area = Screen.FromControl(this).WorkingArea;
        int desired = LogicalToDeviceUnits(count == 0 ? 350 : 190 + (DeviceRowHeight + DeviceRowGap) * rows);
        ClientSize = new Size(ClientSize.Width, Math.Min(desired, area.Height - (Height - ClientSize.Height)));
        Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
    }

    private void RenderDashboardList(IList<Reading> readings, bool keepScroll, bool animate = false)
    {
        SetDevicesAvailable(readings.Count > 0);
        int scroll = keepScroll ? Math.Abs(list.AutoScrollPosition.Y) : 0;
        string query = searchOpen ? search.Text.Trim().Replace('‑', '-') : "";
        var originals = readings.GroupBy(reading => reading.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Name, StringComparer.OrdinalIgnoreCase);
        var result = PresentedReadings(readings).Where(reading => MatchesSearch(reading, query, originals[reading.Id]))
            .GroupBy(reading => reading.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
        UpdateSummary();
        tips.SetToolTip(refresh, "Оновити заряд (F5)");

        var currentTiles = list.Controls.OfType<DeviceTile>().ToDictionary(row => row.DeviceId, StringComparer.OrdinalIgnoreCase);
        var oldEmpty = list.Controls.Cast<Control>().FirstOrDefault(control => !(control is DeviceTile));
        list.SuspendLayout();
        for (int i = 0; i < result.Count; i++)
        {
            var reading = result[i];
            DeviceTile row;
            if (!currentTiles.TryGetValue(reading.Id, out row))
            {
                row = new DeviceTile(reading, DeviceDpi, DeviceRowHeight, DeviceRowGap, deviceFont, small,
                    percentageFont, SetDeviceVisibility, EditDevice);
                list.Controls.Add(row);
            }
            else currentTiles.Remove(reading.Id);
            row.SetReading(reading, originals[reading.Id], IsLow(reading, settings.ThresholdFor(reading)),
                settings.IsEnabled(reading.Id), animate, tips);
            if (list.Controls.GetChildIndex(row) != i) list.Controls.SetChildIndex(row, i);
        }
        foreach (var row in currentTiles.Values) row.Dispose();
        if (result.Count == 0)
        {
            var key = readings.Count == 0 ? "empty:" + firstScanCompleted + ":" + emptyMessage : "no-matches";
            if (oldEmpty == null || !Equals(oldEmpty.Tag, key))
            {
                if (oldEmpty != null) oldEmpty.Dispose();
                var empty = CreateEmptyCard(readings.Count == 0);
                empty.Tag = key;
                list.Controls.Add(empty);
            }
        }
        else if (oldEmpty != null) oldEmpty.Dispose();
        ResizeRows();
        list.ResumeLayout();
        list.AutoScrollPosition = new Point(0, scroll);
    }

    private void SetDevicesAvailable(bool available)
    {
        if (devicesAvailable == available) return;
        devicesAvailable = available;
        searchButton.Enabled = available;
        columnHeader.Visible = available;
        frame.RowStyles[0].Height = available ? LogicalToDeviceUnits(29) : 0;
        if (!available) SetSearchOpen(false, false);
    }

    private void UpdateSummary()
    {
        summary.Text = currentReadings.Count > 0 ? "Підключено " + currentReadings.Count + "   ·   На панелі " +
            currentReadings.Count(IsShownInWidget) : firstScanCompleted ? "" : "Шукаємо пристрої…";
        tips.SetToolTip(summary, "Перемикачі в списку визначають, які пристрої видно на панелі завдань");
    }

    private Control CreateEmptyCard(bool noDevices)
    {
        var card = new DashboardCard { Height = LogicalToDeviceUnits(noDevices ? 162 : 131), Margin = Padding.Empty,
            ColumnCount = 1, RowCount = 3, Padding = new Padding(LogicalToDeviceUnits(20), LogicalToDeviceUnits(15),
                LogicalToDeviceUnits(20), LogicalToDeviceUnits(13)) };
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(24)));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(noDevices ? 48 : 33)));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        card.Controls.Add(new Label { Text = noDevices ? (firstScanCompleted ? "Підключіть пристрій" : "Шукаємо пристрої") : "Збігів немає",
            Font = deviceFont, ForeColor = Primary, Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 0);
        card.Controls.Add(new Label { Text = noDevices ? (firstScanCompleted ? emptyMessage :
            "Перевіряємо, які пристрої підключено. Їхній заряд з’явиться тут і на панелі завдань.") :
            "Перевірте назву або очистьте пошук.",
            ForeColor = Secondary, Dock = DockStyle.Fill, Margin = Padding.Empty, AutoEllipsis = true }, 0, 1);
        var action = new DashboardButton
        {
            Text = noDevices ? "Як підключити" : "Очистити пошук", Glyph = noDevices ? (MenuIcon?)MenuIcon.Help : null,
            Margin = Padding.Empty, Size = LogicalToDeviceUnits(new Size(166, 34)), Anchor = AnchorStyles.Left
        };
        action.Click += delegate
        {
            if (noDevices) OpenUsageGuide();
            else { search.Focus(); search.Clear(); }
        };
        card.Controls.Add(action, 0, 2);
        return card;
    }

    private static bool MatchesSearch(Reading reading, string query, string originalName)
    {
        if (query.Length == 0) return true;
        var fields = new[] { reading.Name, reading.Connection, reading.ConnectionLabel, reading.ProductCode, originalName };
        return fields.Any(value => value != null && value.Replace('‑', '-').IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    private static bool IsLow(Reading reading, int threshold)
    {
        return !reading.IsStale && reading.Level.HasValue && threshold > 0 && reading.Level <= threshold &&
            reading.Charging != true && !reading.UsbPowered;
    }

    private Label ColumnLabel(string label, ContentAlignment alignment = ContentAlignment.MiddleLeft)
    {
        return new Label
        {
            Text = label, Font = small, ForeColor = Secondary, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = alignment, AutoEllipsis = true
        };
    }

    internal static Control DeviceMark(DeviceKind kind, bool header, int size)
    {
        var mark = new Panel { Size = new Size(size, size), Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        mark.Paint += delegate(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool contrast = SystemInformation.HighContrast;
            Color tint = WidgetMenuRenderer.Blend(WidgetMenuRenderer.Surface, WidgetMenuRenderer.Accent, header ? 0.27f : 0.11f);
            using (var badge = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, mark.Width - 1, mark.Height - 1), mark.Width * 0.26f))
            using (var background = contrast ? (Brush)new SolidBrush(SystemColors.Control) :
                new LinearGradientBrush(mark.ClientRectangle, tint, WidgetMenuRenderer.Blend(tint, Background, 0.4f), 55))
            using (var edge = new Pen(contrast ? SystemColors.WindowText : WidgetMenuRenderer.Blend(tint, Primary, 0.12f)))
            {
                g.FillPath(background, badge);
                g.DrawPath(edge, badge);
            }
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
        DeviceTile.AdjustColumns(columnHeader, width, DeviceDpi);
        foreach (var row in rows)
        {
            if (row.Width != width) row.Width = width;
            var tile = row as DeviceTile;
            if (tile != null) DeviceTile.AdjustColumns(tile, width, DeviceDpi);
        }
        if (!overflowing) list.AutoScrollPosition = Point.Empty;
        list.AutoScroll = overflowing;
        list.ResumeLayout();
        list.PerformLayout();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.F1)
        {
            OpenUsageGuide();
            return true;
        }
        if (keyData == Keys.F5)
        {
            RefreshReadings();
            return true;
        }
        if (keyData == (Keys.Control | Keys.F) && devicesAvailable)
        {
            SetSearchOpen(true, true);
            return true;
        }
        if (keyData == Keys.Escape && searchOpen)
        {
            SetSearchOpen(false, true);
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

}
