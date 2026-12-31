using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

// Головне вікно зі списком пристроїв. Воно ж володіє віджетом на панелі завдань, значком в області сповіщень і меню.
sealed class BatteryWindow : Form
{
    private static Color Background { get { return SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Background; } }
    private static Color Primary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Text; } }
    private static Color Secondary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted; } }
    private readonly AppOptions options;
    private readonly WidgetSettings settings;
    private readonly DeviceMonitor monitor;
    private readonly FlowLayoutPanel list;
    private readonly Label status, widgetLabel;
    private readonly TableLayoutPanel layout;
    private readonly DashboardMotion entrance;
    private readonly DashboardCard searchField;
    private readonly TextBox search;
    private readonly DashboardButton searchButton, clearSearch, menuButton;
    private readonly ToolTip tips = new ToolTip { AutoPopDelay = 10000 };
    private readonly DashboardButton refresh;
    private TaskbarWidget widget;
    private bool widgetStarted;
    private readonly NotifyIcon trayIcon;
    private readonly ContextMenuStrip menu;
    private readonly LowBatteryNotice lowBatteryNotice;
    // Значок в області сповіщень з’являється, коли віджет не видно довше за цей час: наприклад, на панелі бракує місця.
    private readonly Timer trayFallback = new Timer { Interval = 3000 };
    private readonly Icon batteryIcon;
    private readonly Font deviceFont = new Font("Segoe UI Semibold", 10.5f);
    private readonly Font titleFont = new Font("Segoe UI Semibold", 12);
    private readonly Font percentageFont = Theme.DisplayFont(21);
    private readonly Font regular = new Font("Segoe UI", 10);
    private readonly Font small = new Font("Segoe UI", 9);
    private const string NoDevicesMessage = "Увімкніть бездротовий пристрій і підключіть його через Bluetooth або USB‑приймач.";
    private string emptyMessage = NoDevicesMessage;
    private bool started, exiting, devicesAvailable, searchOpen, loaded, dialogOpen;
    private int restTop;
    private const int FlyoutWidth = 468;
    private const int DeviceRowHeight = 64;
    private const int DeviceRowGap = 6;
    private const int MaxVisibleRows = 6;


    private IList<Reading> CurrentReadings { get { return monitor.Readings; } }

    public BatteryWindow(AppOptions options)
    {
        this.options = options;
        settings = new WidgetSettings(options.SettingsFile);
        Text = options.Demo ? "Заряд пристроїв (демо)" : "Заряд пристроїв";
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        // Панель біля годинника, як системні панелі гучності чи мережі: без рамки, зникає після натискання поза нею.
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Background;
        ForeColor = Primary;
        Font = regular;
        ClientSize = new Size(FlyoutWidth, 260);
        KeyPreview = true;
        entrance = new DashboardMotion(this, 1, delegate
        {
            if (IsDisposed || !loaded) return;
            Opacity = entrance.Value;
            Top = restTop + (int)Math.Round((1 - entrance.Value) * LogicalToDeviceUnits(12));
        });

        layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 6), ColumnCount = 1, RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);

        var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 4, RowCount = 1 };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
        toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        toolbar.Controls.Add(new Label { Text = Text, Font = titleFont, Dock = DockStyle.Fill, Margin = new Padding(4, 0, 0, 0),
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 0, 0);
        searchButton = new DashboardButton { Glyph = MenuIcon.Search, Quiet = true, Size = new Size(36, 36), Anchor = AnchorStyles.Left,
            Margin = Padding.Empty, AccessibleName = "Пошук пристроїв", Enabled = false };
        searchButton.Click += delegate { SetSearchOpen(!searchOpen, true); };
        tips.SetToolTip(searchButton, "Пошук пристроїв (Ctrl+F)");
        toolbar.Controls.Add(searchButton, 1, 0);
        refresh = new DashboardButton { Glyph = MenuIcon.Refresh, Quiet = true, Size = new Size(36, 36), Anchor = AnchorStyles.Left,
            Margin = Padding.Empty, AccessibleName = "Оновити заряд" };
        refresh.Click += delegate { monitor.Refresh(); };
        tips.SetToolTip(refresh, "Оновити заряд (F5)");
        toolbar.Controls.Add(refresh, 2, 0);
        layout.Controls.Add(toolbar, 0, 0);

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

        // Під заголовком: ліворуч час останнього оновлення, праворуч підпис стовпця перемикачів.
        var captions = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        captions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        captions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        captions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        status = new Label { Text = "Шукаємо пристрої…", Dock = DockStyle.Fill, ForeColor = Secondary, Font = small,
            Margin = new Padding(4, 0, 0, 0), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        captions.Controls.Add(status, 0, 0);
        widgetLabel = new Label { Text = "На панелі", Dock = DockStyle.Fill, ForeColor = Secondary, Font = small, Visible = false,
            Margin = new Padding(0, 0, 26, 0), TextAlign = ContentAlignment.MiddleRight };
        captions.Controls.Add(widgetLabel, 1, 0);
        layout.Controls.Add(captions, 0, 2);
        list = new DashboardList { Dock = DockStyle.Fill, Margin = Padding.Empty,
            AccessibleName = "Підключені пристрої", BackColor = Background };
        list.SizeChanged += delegate { ResizeRows(); };
        layout.Controls.Add(list, 0, 3);
        search.TextChanged += delegate { ApplySearch(); };
        DpiChanged += delegate
        {
            BeginInvoke(new Action(() =>
            {
                if (exiting) return;
                foreach (var row in list.Controls.Cast<Control>().ToList()) row.Dispose();
                RenderDashboardList(CurrentReadings, true);
            }));
        };

        batteryIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? (Icon)SystemIcons.Application.Clone();
        Icon = batteryIcon;
        menu = BuildMenu();
        menuButton = new DashboardButton { Glyph = MenuIcon.Settings, Quiet = true, Size = new Size(36, 36),
            Anchor = AnchorStyles.Left, Margin = Padding.Empty, AccessibleName = "Меню" };
        menuButton.Click += delegate
        {
            menu.Show(menuButton, new Point(menuButton.Width, menuButton.Height + LogicalToDeviceUnits(6)), ToolStripDropDownDirection.BelowLeft);
        };
        tips.SetToolTip(menuButton, "Меню: налаштування, перевірка підключення, довідка, вихід");
        toolbar.Controls.Add(menuButton, 3, 0);

        CreateWidget();
        trayIcon = new NotifyIcon { Icon = batteryIcon, Text = Text, ContextMenuStrip = menu };
        trayIcon.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };
        trayFallback.Tick += delegate
        {
            trayFallback.Stop();
            if (!exiting && !widget.Visible) trayIcon.Visible = true;
        };
        lowBatteryNotice = new LowBatteryNotice(ShowWindow);

        if (options.Demo)
            monitor = new DeviceMonitor(new DemoDevices().Scan, null);
        else
            monitor = new DeviceMonitor(Hardware.Scan, receivers => Native.ReadUsbDevices(null, receivers));
        monitor.ScanStarted += delegate
        {
            refresh.Spinning = true;
        };
        monitor.ScanCompleted += OnScanCompleted;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    private ContextMenuStrip BuildMenu()
    {
        var result = new ContextMenuStrip();
        var openWindow = new ToolStripMenuItem("Відкрити список пристроїв", null, delegate { ShowWindow(); }) { Tag = MenuIcon.Devices };
        result.Opening += delegate { openWindow.Available = !Visible; };
        result.Items.Add(openWindow);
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
                foreach (var reading in PresentedReadings(CurrentReadings))
                {
                    var id = reading.Id;
                    var label = (reading.Name + " · " + reading.ConnectionLabel).Replace("&", "&&");
                    var item = new ToolStripMenuItem(label)
                    {
                        Checked = settings.IsEnabled(id), CheckOnClick = true, Tag = reading.Kind
                    };
                    item.CheckedChanged += delegate
                    {
                        SetDeviceVisibility(id, item.Checked);
                        ShowReadings(CurrentReadings);
                    };
                    devices.DropDownItems.Add(item);
                }
                if (devices.DropDownItems.Count == 0)
                    devices.DropDownItems.Add(new ToolStripMenuItem("Пристроїв не знайдено") { Enabled = false });
                WidgetMenuRenderer.PrepareMenu(deviceMenu);
            }
            finally { deviceMenu.ResumeLayout(true); }
        };
        devices.DropDownItems.Add(new ToolStripMenuItem()); // Тримає підменю доступним до першого опитування.
        result.Items.Add(devices);
        var deviceOrder = new ToolStripMenuItem("Налаштування пристроїв", null, delegate { EditDevice(null); }) { Tag = MenuIcon.Order };
        result.Opening += delegate { deviceOrder.Enabled = CurrentReadings.Count > 0; };
        result.Items.Add(deviceOrder);
        result.Items.Add(new ToolStripSeparator());
        result.Items.Add(new ToolStripMenuItem("Оновити заряд", null, delegate { monitor.Refresh(); }) { Tag = MenuIcon.Refresh });
        result.Items.Add(withCharge);
        result.Items.Add(BuildStartupItem(result));
        result.Items.Add(new ToolStripSeparator());
        result.Items.Add(new ToolStripMenuItem("Перевірити підключення", null, delegate { OpenDiagnostics(); }) { Tag = MenuIcon.Diagnostics });
        result.Items.Add(new ToolStripMenuItem("Довідка", null, delegate { OpenUsageGuide(); }) { Tag = MenuIcon.Help });
        result.Items.Add(new ToolStripSeparator());
        result.Items.Add(new ToolStripMenuItem("Вихід", null, delegate { ExitApplication(); }) { Tag = MenuIcon.Exit });
        WidgetMenuRenderer.Style(result, regular);
        return result;
    }

    private ToolStripMenuItem BuildStartupItem(ContextMenuStrip owner)
    {
        var startup = new ToolStripMenuItem("Запускати разом із Windows") { Tag = MenuIcon.Startup };
        if (options.Demo)
        {
            startup.Enabled = false; // Демо-режим не змінює автозапуск.
            return startup;
        }
        bool busy = false;
        owner.Opening += async delegate
        {
            if (busy) return;
            busy = true;
            startup.Enabled = false;
            try { startup.Checked = await LoginStartup.IsRegistered(); startup.Enabled = true; }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (IOException) { }
            catch (InvalidOperationException) { }
            catch (COMException) { }
            finally { busy = false; }
        };
        startup.Click += async delegate
        {
            if (busy) return;
            busy = true;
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
            finally { busy = false; startup.Enabled = true; }
        };
        return startup;
    }

    // Application.Run показує головну форму. Під час першого показу запускаємо опитування й віджет,
    // а у фоновому режимі лишаємо вікно прихованим: воно не блимає під час входу в Windows.
    protected override void SetVisibleCore(bool value)
    {
        if (started)
        {
            base.SetVisibleCore(value);
            return;
        }
        started = true;
        if (!IsHandleCreated) CreateHandle();
        base.SetVisibleCore(value && !options.Background);
        RenderDashboardList(CurrentReadings, false);
        widgetStarted = true;
        widget.Start();
        UpdateTrayFallback();
        monitor.Start(options.Demo ? (Func<Action, IDisposable>)null : changed => new BluetoothConnections(changed));
        if (options.Demo) monitor.Refresh(); // Друге опитування показує застаріле значення геймпада.
    }

    // До цієї події розміри ще не масштабовано під DPI монітора.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        loaded = true;
        FitToContent();
        PlayEntrance();
    }

    // Панель стоїть у куті над панеллю завдань, а її висота відповідає кількості пристроїв.
    private void FitToContent()
    {
        if (!loaded) return;
        int count = CurrentReadings.Count;
        int rows = Math.Min(MaxVisibleRows, count == 0 && !monitor.FirstScanCompleted ? 2 : count);
        // Кожен рядок має нижній відступ, тому під останнім лишається шість пікселів і ще шість дає поле панелі.
        int body = rows == 0 ? 162 + DeviceRowGap : rows * (DeviceRowHeight + DeviceRowGap);
        int height = LogicalToDeviceUnits(8 + 44 + (searchOpen ? 46 : 0) + 24 + body + 6);
        var area = Screen.PrimaryScreen.WorkingArea;
        int gap = LogicalToDeviceUnits(12);
        height = Math.Min(height, area.Height - 2 * gap);
        int width = LogicalToDeviceUnits(FlyoutWidth);
        restTop = area.Bottom - height - gap;
        var bounds = new Rectangle(Math.Max(area.Left, area.Right - width - gap), restTop, width, height);
        if (Bounds != bounds) Bounds = bounds;
    }

    // Єдина анімація без дії користувача: панель піднімається від панелі завдань, шкали заповнюються по черзі.
    private void PlayEntrance()
    {
        entrance.Play(0, 1, 170, 0);
        int index = 0;
        foreach (var row in list.Controls.OfType<DeviceRow>()) row.PlayEntrance(60 + 55 * index++);
    }

    private void UpdateTrayFallback()
    {
        trayFallback.Stop();
        if (exiting) return;
        if (widget.Visible) trayIcon.Visible = false;
        else trayFallback.Start();
    }

    private void OnScanCompleted(ScanReport report)
    {
        if (exiting) return;
        refresh.Spinning = false;
        if (report.Failed)
        {
            status.Text = "Не вдалося оновити заряд";
            ShowReadings(CurrentReadings, CurrentReadings.Count == 0 ? "Не вдалося перевірити пристрої. Натисніть «Оновити»." : null);
            ApplyVisibility();
            return;
        }
        ShowReadings(CurrentReadings, animate: true);
        status.Text = report.StatusMessage ?? "Оновлено о " + DateTime.Now.ToString("HH:mm");
        ApplyVisibility();
        ShowLowChargeAlerts();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (exiting || IsDisposed) return;
        ApplyTheme(Theme.Refresh());
    }

    private void ApplyTheme(Palette previous)
    {
        if (previous == null || SystemInformation.HighContrast) return;
        Theme.Remap(this, previous, Theme.Current);
        Theme.Remap(lowBatteryNotice, previous, Theme.Current);
        ShowReadings(CurrentReadings); // Картки передають кольори шкалам під час оновлення.
        if (IsHandleCreated) WidgetMenuRenderer.StyleFlyout(Handle);
    }

    private void ShowLowChargeAlerts()
    {
        var alerts = new List<Reading>();
        bool dirty = false;
        foreach (var reading in PresentedReadings(CurrentReadings))
        {
            bool changed;
            if (settings.ObserveLowCharge(reading, out changed)) alerts.Add(reading);
            dirty |= changed;
        }
        if (dirty) SaveSettings();
        // У відкритому вікні низький заряд уже позначено в рядку пристрою, а сповіщення закрило б сам список.
        if (!Visible) lowBatteryNotice.ShowReadings(alerts, Screen.FromControl(widget).WorkingArea);
    }

    private void CreateWidget()
    {
        widget = new TaskbarWidget(ToggleWindow) { ContextMenuStrip = menu, AvoidOtherWidgets = options.Demo };
        widget.VisibleChanged += delegate { UpdateTrayFallback(); };
        widget.Lost += OnWidgetLost;
    }

    // Перезапуск Explorer знищує панель завдань разом із вбудованим у неї вікном віджета.
    // Стан знищеного ззовні вікна WinForms ненадійний, тому віджет створюється заново.
    private void OnWidgetLost(object sender, EventArgs e)
    {
        if (exiting || IsDisposed || !IsHandleCreated) return;
        var lost = (TaskbarWidget)sender;
        BeginInvoke((Action)delegate
        {
            if (exiting || IsDisposed || lost != widget) return;
            AppLog.Write("Панель завдань перезапущено, віджет створено заново");
            lost.Lost -= OnWidgetLost;
            lost.ContextMenuStrip = null;
            lost.Dispose();
            CreateWidget();
            ApplyVisibility();
            if (widgetStarted) widget.Start();
            UpdateTrayFallback();
        });
    }

    private void ApplyVisibility()
    {
        var shown = PresentedReadings(CurrentReadings).Where(IsShownInWidget).ToList();
        widget.SetReadings(shown);
        trayIcon.Text = TrayText(shown);
    }

    // Підказка значка в області сповіщень обмежена 63 символами.
    internal static string TrayText(IList<Reading> shown)
    {
        const string title = "Заряд пристроїв";
        var text = title;
        foreach (var reading in shown.Where(item => item.Level.HasValue))
        {
            var next = text + Environment.NewLine + reading.Name + " " + reading.PercentText;
            if (next.Length > 63) break;
            text = next;
        }
        return text;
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
        if (CurrentReadings.Count == 0) return;
        ShowWindow();
        using (var editor = new DeviceOrderWindow(settings.InDisplayOrder(CurrentReadings), settings, id))
        {
            if (ShowOwned(editor) != DialogResult.OK) return;
            editor.Apply(settings);
        }
        ShowReadings(CurrentReadings);
        ApplyVisibility();
        SaveSettings();
        monitor.RefreshSoon();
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
        catch (IOException error) { ReportSaveError(error); }
        catch (UnauthorizedAccessException error) { ReportSaveError(error); }
    }

    private void ReportSaveError(Exception error)
    {
        AppLog.WriteOnce("Збереження налаштувань", error);
        status.Text = "Не збережено налаштування";
    }

    private void ReportStartupError()
    {
        ShowWindow();
        status.Text = "Не вдалося змінити автозапуск";
    }

    private void OpenDiagnostics()
    {
        ShowWindow();
        using (var window = new BatteryDiagnosticsWindow(CurrentReadings, monitor.RefreshAndWait)) ShowOwned(window);
    }

    private void OpenUsageGuide()
    {
        ShowWindow();
        DialogResult choice;
        using (var window = new UsageGuideWindow()) choice = ShowOwned(window);
        if (choice == DialogResult.Retry) OpenDiagnostics();
    }

    // Діалог ширший за панель і відкривається над нею, у межах екрана. Поки він відкритий, панель не зникає.
    private DialogResult ShowOwned(Form dialog)
    {
        dialogOpen = true;
        try
        {
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Load += delegate
            {
                var area = Screen.FromControl(this).WorkingArea;
                int gap = LogicalToDeviceUnits(12);
                dialog.Location = new Point(Math.Max(area.Left + gap, Math.Min(Right, area.Right - gap) - dialog.Width),
                    Math.Max(area.Top + gap, Math.Min(Bottom, area.Bottom - gap) - dialog.Height));
            };
            return dialog.ShowDialog(this);
        }
        finally
        {
            dialogOpen = false;
            if (!exiting && Visible) Activate();
        }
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
        RenderDashboardList(CurrentReadings, false);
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
            FitToContent();
        }
        if (!focus) return;
        if (open)
        {
            search.Focus();
            search.SelectAll();
        }
        else searchButton.Focus();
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

        FitToContent();
        var currentTiles = list.Controls.OfType<DeviceRow>().ToDictionary(row => row.DeviceId, StringComparer.OrdinalIgnoreCase);
        var oldEmpty = list.Controls.Cast<Control>().FirstOrDefault(control => !(control is DeviceRow));
        list.SuspendLayout();
        for (int i = 0; i < result.Count; i++)
        {
            var reading = result[i];
            DeviceRow row;
            if (!currentTiles.TryGetValue(reading.Id, out row))
            {
                row = new DeviceRow(reading, DeviceDpi, DeviceRowHeight, DeviceRowGap, deviceFont, small,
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
            var key = readings.Count == 0 ? "empty:" + monitor.FirstScanCompleted + ":" + emptyMessage : "no-matches";
            if (oldEmpty == null || !Equals(oldEmpty.Tag, key))
            {
                if (oldEmpty != null) oldEmpty.Dispose();
                var empty = readings.Count == 0 && !monitor.FirstScanCompleted
                    ? new DeviceRowsSkeleton(2, LogicalToDeviceUnits(DeviceRowHeight), LogicalToDeviceUnits(DeviceRowGap))
                    : CreateEmptyCard(readings.Count == 0);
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
        widgetLabel.Visible = available;
        if (!available) SetSearchOpen(false, false);
    }

    private Control CreateEmptyCard(bool noDevices)
    {
        var card = new DashboardCard { Height = LogicalToDeviceUnits(noDevices ? 162 : 131), Margin = Padding.Empty,
            ColumnCount = 1, RowCount = 3, Padding = new Padding(LogicalToDeviceUnits(20), LogicalToDeviceUnits(15),
                LogicalToDeviceUnits(20), LogicalToDeviceUnits(13)) };
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(24)));
        card.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(noDevices ? 48 : 33)));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        card.Controls.Add(new Label { Text = noDevices ? "Підключіть пристрій" : "Збігів немає",
            Font = deviceFont, ForeColor = Primary, Dock = DockStyle.Fill, Margin = Padding.Empty }, 0, 0);
        card.Controls.Add(new Label { Text = noDevices ? emptyMessage : "Перевірте назву або очистьте пошук.",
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

    internal static bool IsLow(Reading reading, int threshold)
    {
        return !reading.IsStale && reading.Level.HasValue && threshold > 0 && reading.Level <= threshold &&
            reading.Charging != true && !reading.UsbPowered;
    }

    private void ResizeRows()
    {
        var rows = list.Controls.Cast<Control>();
        bool overflowing = rows.Sum(row => row.Height + row.Margin.Vertical) > list.Height;
        int scrollWidth = overflowing ? Math.Max(SystemInformation.VerticalScrollBarWidth, LogicalToDeviceUnits(17)) : 0;
        int width = Math.Max(1, list.Width - scrollWidth);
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
        if (keyData == Keys.F1)
        {
            OpenUsageGuide();
            return true;
        }
        if (keyData == Keys.F5)
        {
            monitor.Refresh();
            return true;
        }
        if (keyData == Keys.F9 && options.Demo)
        {
            ApplyTheme(Theme.Toggle()); // Лише в демо: перевірка зміни теми без зміни параметрів Windows.
            return true;
        }
        if (keyData == (Keys.Control | Keys.F) && devicesAvailable)
        {
            SetSearchOpen(true, true);
            return true;
        }
        if (keyData == Keys.Escape)
        {
            if (searchOpen) SetSearchOpen(false, true);
            else Hide();
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    // Повторний запуск застосунку. Викликається з потоку пулу.
    public void ShowFromAnotherInstance()
    {
        try { BeginInvoke(new Action(delegate { if (!exiting) ShowWindow(); })); }
        catch (InvalidOperationException) { } // Вікно вже закривається.
    }

    private void ShowWindow()
    {
        if (!Visible)
        {
            FitToContent();
            Show();
            if (loaded) PlayEntrance();
        }
        Activate();
    }

    // Натискання віджета відкриває панель, повторне натискання її ховає.
    private void ToggleWindow()
    {
        if (Visible && !dialogOpen) Hide();
        else ShowWindow();
    }

    // Як системні панелі біля годинника: зникає, коли користувач переходить до іншого вікна.
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // У демо-режимі панель лишається на екрані: так зручніше робити знімки.
        if (started && !exiting && !dialogOpen && Visible && !options.Demo) Hide();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW: панель не потрапляє до Alt+Tab.
            // У Windows 10 система не малює тінь вікнам без рамки.
            if (!WindowsCompatibility.SupportsCaptionColors) parameters.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return parameters;
        }
    }

    // Тонка обвідка для Windows 10 і режиму високої контрастності, де система її не малює.
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (WindowsCompatibility.SupportsCaptionColors && !SystemInformation.HighContrast) return;
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Border,
            ButtonBorderStyle.Solid);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0219 && monitor != null) // WM_DEVICECHANGE
        {
            int change = m.WParam.ToInt32();
            if (change == 0x0007 || change == 0x8000 || change == 0x8004) monitor.RefreshSoon();
        }
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleFlyout(Handle);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            Hide();
            e.Cancel = true;
        }
        else
        {
            exiting = true;
            trayFallback.Stop();
            trayIcon.Visible = false;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            monitor.Dispose();
            trayFallback.Dispose();
            trayIcon.Dispose();
            lowBatteryNotice.Dispose();
            widget.Dispose();
            menu.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            batteryIcon.Dispose();
            deviceFont.Dispose();
            titleFont.Dispose();
            percentageFont.Dispose();
            regular.Dispose();
            small.Dispose();
        }
    }
}
