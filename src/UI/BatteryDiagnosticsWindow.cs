using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class BatteryDiagnosticsWindow : Form
{
    private enum Page { Overview, Usb, G321 }

    private sealed class PageState
    {
        public DiagnosticPage Result;
        public bool Loading;
        public bool DetailsOpen;
    }

    private sealed class ResultScroll : Panel
    {
        public ResultScroll()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AutoScroll = true;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Up: case Keys.Down: case Keys.PageUp: case Keys.PageDown: case Keys.Home: case Keys.End: return true;
                default: return base.IsInputKey(keyData);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (!Focused || !VerticalScroll.Visible) return;
            int position = -AutoScrollPosition.Y;
            switch (e.KeyData)
            {
                case Keys.Up: position -= VerticalScroll.SmallChange; break;
                case Keys.Down: position += VerticalScroll.SmallChange; break;
                case Keys.PageUp: position -= ClientSize.Height; break;
                case Keys.PageDown: position += ClientSize.Height; break;
                case Keys.Home: position = 0; break;
                case Keys.End: position = VerticalScroll.Maximum; break;
                default: return;
            }
            AutoScrollPosition = new Point(0, Math.Max(0, position));
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
        }
    }

    private readonly Func<Task<IList<Reading>>> refreshDevices;
    private readonly PageState[] pages = { new PageState(), new PageState(), new PageState() };
    private readonly DashboardButton[] tabs = new DashboardButton[2];
    private readonly Panel scroll;
    private readonly TextBox report;
    private readonly Label status;
    private readonly DashboardCard tabsContainer;
    private readonly DashboardButton returnButton, refresh, details, copy;
    private readonly Font heading = new Font("Segoe UI Semibold", 20);
    private readonly Font title = new Font("Segoe UI Semibold", 15);
    private readonly Font strong = new Font("Segoe UI Semibold", 10);
    private readonly Font regular = new Font("Segoe UI", 10);
    private readonly Font fixedWidth = new Font("Consolas", 10);
    private readonly Color muted, good;
    private readonly List<KeyValuePair<Label, int>> wrappingLabels = new List<KeyValuePair<Label, int>>();
    private TableLayoutPanel cards;
    private Page selected, receiverParent;
    private bool closed;

    public BatteryDiagnosticsWindow(IList<Reading> devices, Func<Task<IList<Reading>>> refreshDevices)
    {
        this.refreshDevices = refreshDevices;
        State(Page.Overview).Result = BatteryDiagnosticsPresentation.Overview(devices);
        bool contrast = SystemInformation.HighContrast;
        Text = "Діагностика пристроїв";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(692, 533);
        MinimumSize = new Size(472, 410);
        BackColor = contrast ? SystemColors.Window : WidgetMenuRenderer.Background;
        ForeColor = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Text;
        muted = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted;
        good = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Accent;
        Font = regular;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 12), ColumnCount = 1, RowCount = 5
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        Controls.Add(layout);
        layout.Controls.Add(Header(), 0, 0);

        var navigation = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Margin = new Padding(0, 7, 0, 9) };
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 135));
        navigation.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var navigationLeft = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        tabsContainer = Tabs();
        navigationLeft.Controls.Add(tabsContainer);
        returnButton = new DashboardButton { Text = "Назад до списку", Location = new Point(0, 3), Size = new Size(145, 34),
            Visible = false };
        returnButton.Click += delegate { SelectPage(receiverParent); };
        navigationLeft.Controls.Add(returnButton);
        navigation.Controls.Add(navigationLeft, 0, 0);
        refresh = new DashboardButton { Text = "Оновити", Glyph = MenuIcon.Refresh, Prominent = true, Dock = DockStyle.Fill,
            Margin = new Padding(0, 3, 0, 3) };
        refresh.Click += delegate { Check(selected); };
        navigation.Controls.Add(refresh, 1, 0);
        layout.Controls.Add(navigation, 0, 1);

        var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        scroll = new ResultScroll { Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = "Результат перевірки" };
        var paper = new DashboardCard { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(12),
            ColumnCount = 1, RowCount = 1, CornerRadius = 8, Visible = false };
        paper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        paper.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        report = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = SystemInformation.HighContrast ? BorderStyle.FixedSingle : BorderStyle.None, Dock = DockStyle.Fill,
            Margin = Padding.Empty, BackColor = contrast ? SystemColors.Window : paper.BackColor, ForeColor = ForeColor,
            Font = fixedWidth, AccessibleName = "Технічний звіт про перевірку" };
        paper.Controls.Add(report, 0, 0);
        body.Controls.Add(scroll);
        body.Controls.Add(paper);
        layout.Controls.Add(body, 0, 2);
        scroll.ClientSizeChanged += delegate { SizeCardLabels(); };

        status = new Label { Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 0), ForeColor = muted,
            AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, AccessibleRole = AccessibleRole.StatusBar, Visible = false };
        layout.Controls.Add(status, 0, 3);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0), ColumnCount = 4, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 143));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 85));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        details = FooterButton("Показати звіт");
        details.Click += delegate
        {
            var state = State(selected);
            state.DetailsOpen = !state.DetailsOpen;
            ShowDetails(state);
            if (state.DetailsOpen) report.Focus();
        };
        footer.Controls.Add(details, 0, 0);
        copy = FooterButton("Скопіювати", MenuIcon.Copy);
        copy.AccessibleName = "Скопіювати звіт";
        copy.Click += delegate
        {
            try
            {
                Clipboard.SetText(report.Text);
                SetStatus("Звіт скопійовано");
            }
            catch (ExternalException) { SetStatus("Буфер обміну зайнятий. Спробуйте ще раз."); }
        };
        footer.Controls.Add(copy, 1, 0);
        var close = FooterButton("Закрити");
        close.Margin = new Padding(0, 0, 0, 1);
        close.DialogResult = DialogResult.Cancel;
        footer.Controls.Add(close, 3, 0);
        CancelButton = close;
        layout.Controls.Add(footer, 0, 4);
        Shown += delegate { SelectPage(Page.Overview); };
        Render();
    }

    private TableLayoutPanel Header()
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var tile = new DashboardGlyph(MenuIcon.Diagnostics) { Size = new Size(38, 38), Anchor = AnchorStyles.Left,
            Margin = Padding.Empty, Badge = true };
        header.Controls.Add(tile, 0, 0);
        header.Controls.Add(new Label { Text = Text, Font = heading, Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft }, 1, 0);
        return header;
    }

    private DashboardCard Tabs()
    {
        var choices = new DashboardCard { Dock = DockStyle.Left, Width = 254, Padding = new Padding(3),
            Margin = Padding.Empty, ColumnCount = 2, RowCount = 1, CornerRadius = 6 };
        choices.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var names = new[] { "Стан", "USB‑пристрої" };
        for (int i = 0; i < names.Length; i++)
        {
            var page = (Page)i;
            choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, i == 0 ? 46 : 54));
            tabs[i] = new DashboardButton { Text = names[i], AccessibleName = names[i], Dock = DockStyle.Fill,
                Quiet = true, Margin = new Padding(0, 0, i + 1 == names.Length ? 0 : 3, 0) };
            tabs[i].Click += delegate { SelectPage(page); };
            choices.Controls.Add(tabs[i], i, 0);
        }
        return choices;
    }

    private static DashboardButton FooterButton(string text, MenuIcon? glyph = null)
    {
        return new DashboardButton { Text = text, Glyph = glyph, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 7, 1) };
    }

    private PageState State(Page page) { return pages[(int)page]; }

    private void SelectPage(Page page)
    {
        selected = page;
        SetStatus("");
        if (State(page).Result == null && !State(page).Loading)
            Check(page);
        else Render();
    }

    private void OpenReceiverCheck()
    {
        receiverParent = selected;
        var state = State(Page.G321);
        if (!state.Loading) state.Result = null;
        SelectPage(Page.G321);
    }

    private async void Check(Page page)
    {
        var state = State(page);
        if (state.Loading || (page == Page.Overview && refreshDevices == null)) return;
        state.Loading = true;
        state.DetailsOpen = false;
        SetStatus("");
        Render();
        try
        {
            switch (page)
            {
                case Page.Overview:
                    state.Result = BatteryDiagnosticsPresentation.Overview(await refreshDevices());
                    break;
                case Page.Usb:
                    state.Result = BatteryDiagnosticsPresentation.Usb(await Task.Run(() => Native.ReadUsbInventory()));
                    break;
                default:
                    state.Result = BatteryDiagnosticsPresentation.G321(await Task.Run(() => Native.ReadG321Diagnostics()));
                    break;
            }
        }
        catch (Win32Exception error)
        {
            state.Result = BatteryDiagnosticsPresentation.Failed("Windows не завершила перевірку",
                new[] { "Код помилки Windows " + error.NativeErrorCode });
        }
        catch (Exception)
        {
            state.Result = BatteryDiagnosticsPresentation.Failed("Перевірку перервано",
                new[] { "Не вдалося завершити перевірку пристроїв." });
        }
        finally
        {
            state.Loading = false;
            if (!closed && !IsDisposed && selected == page) Render();
        }
    }

    private void Render()
    {
        bool isReceiver = selected == Page.G321;
        tabsContainer.Visible = !isReceiver;
        returnButton.Visible = isReceiver;
        for (int i = 0; i < tabs.Length; i++)
        {
            bool active = (Page)i == selected;
            tabs[i].Selected = active;
            tabs[i].AccessibleDescription = active ? "Відкрита вкладка" : "Відкрити вкладку";
        }

        var state = State(selected);
        refresh.Text = isReceiver ? "Повторити" : "Оновити";
        refresh.Visible = selected != Page.Overview || refreshDevices != null;
        refresh.Enabled = refresh.Visible && !state.Loading;
        details.Enabled = copy.Enabled = !state.Loading && state.Result != null;
        report.Text = details.Enabled ? ReportText(state.Result) : "";
        report.SelectionStart = 0;
        var page = state.Loading || state.Result == null ? PendingPage() : state.Result;
        DrawCards(page);
        scroll.TabStop = scroll.VerticalScroll.Visible;
        ShowDetails(state);
    }

    private DiagnosticPage PendingPage()
    {
        if (selected == Page.Usb)
            return new DiagnosticPage("Шукаємо USB‑пристрої…", "", "", DiagnosticTone.Neutral);
        if (selected == Page.G321)
            return new DiagnosticPage("Чекаємо відповіді від Logitech G321…", "", "", DiagnosticTone.Neutral);
        return new DiagnosticPage("Оновлюємо показання…", "", "", DiagnosticTone.Neutral);
    }

    private void ShowDetails(PageState state)
    {
        bool expanded = details.Enabled && state.DetailsOpen;
        details.Text = expanded ? "Приховати звіт" : "Показати звіт";
        scroll.Visible = !expanded;
        report.Parent.Visible = expanded;
    }

    private void DrawCards(DiagnosticPage page)
    {
        scroll.SuspendLayout();
        scroll.AutoScrollPosition = Point.Empty;
        if (cards != null)
        {
            scroll.Controls.Remove(cards);
            cards.Dispose();
        }
        wrappingLabels.Clear();
        cards = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, GrowStyle = TableLayoutPanelGrowStyle.AddRows, Padding = new Padding(0, 0, Px(7), 0) };
        cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var banner = NewCard(1);
        if (!SystemInformation.HighContrast)
            banner.BackColor = WidgetMenuRenderer.Blend(WidgetMenuRenderer.Surface, WidgetMenuRenderer.Accent, 0.075f);
        banner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var bannerCopy = CopyColumn();
        bannerCopy.Controls.Add(CardLabel(page.Title, title, ForeColor, 58));
        if (page.Summary.Length > 0)
        {
            var summary = CardLabel(page.Summary, regular, page.Tone == DiagnosticTone.Good ? good : muted, 58);
            summary.Margin = new Padding(0, Px(4), 0, 0);
            bannerCopy.Controls.Add(summary);
        }
        if (page.Guidance.Length > 0)
        {
            var hint = CardLabel(page.Guidance, regular, muted, 58);
            hint.Margin = new Padding(0, Px(7), 0, 0);
            bannerCopy.Controls.Add(hint);
        }
        int receiverItems = page.Items.Count(item => item.CanCheckReceiver);
        if (receiverItems > 1)
        {
            var action = new DashboardButton { Text = "Перевірити приймачі", AccessibleName = "Перевірити приймачі Logitech G321",
                Size = new Size(Px(177), Px(34)), Anchor = AnchorStyles.Left, Margin = new Padding(0, Px(8), 0, 0) };
            action.Click += delegate { OpenReceiverCheck(); };
            bannerCopy.Controls.Add(action);
        }
        banner.Controls.Add(bannerCopy, 0, 0);
        cards.Controls.Add(banner);

        if (page.Items.Count > 0) cards.Controls.Add(DeviceList(page.Items, receiverItems));
        scroll.Controls.Add(cards);
        SizeCardLabels();
        scroll.ResumeLayout(true);
    }

    private DashboardCard DeviceList(IList<DiagnosticItem> items, int receiverItems)
    {
        var list = NewCard(1);
        list.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        list.Padding = new Padding(Px(14), Px(2), Px(14), Px(2));
        foreach (var item in items)
        {
            bool hasState = item.State.Length > 0;
            bool hasCheck = item.CanCheckReceiver && receiverItems == 1;
            var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = hasCheck ? 3 : 2, RowCount = 1, Padding = new Padding(0, Px(9), 0, Px(9)), Margin = Padding.Empty };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, hasState ? Px(135) : 0));
            if (hasCheck) row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(98)));
            var itemCopy = CopyColumn();
            int itemInset = 55 + (hasState ? 135 : 0) + (hasCheck ? 98 : 0);
            itemCopy.Controls.Add(CardLabel(item.Name, strong, ForeColor, itemInset));
            if (item.Summary.Length > 0)
            {
                var summary = CardLabel(item.Summary, regular, muted, itemInset);
                summary.Margin = new Padding(0, Px(2), 0, 0);
                itemCopy.Controls.Add(summary);
            }
            row.Controls.Add(itemCopy, 0, 0);
            if (hasState)
                row.Controls.Add(new Label { Text = item.State, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight,
                    Margin = new Padding(0, 0, hasCheck ? Px(8) : 0, 0), ForeColor = Ink(item.Tone), Font = strong }, 1, 0);
            if (hasCheck)
            {
                var check = new DashboardButton { Text = "Перевірити", AccessibleName = "Перевірити приймач для «" + item.Name + "»",
                    Size = new Size(Px(98), Px(32)), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
                check.Click += delegate { OpenReceiverCheck(); };
                row.Controls.Add(check, 2, 0);
            }
            if (list.Controls.Count > 0)
                list.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Px(1), Margin = Padding.Empty,
                    BackColor = SystemInformation.HighContrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border });
            list.Controls.Add(row);
        }
        return list;
    }

    private DashboardCard NewCard(int columns)
    {
        return new DashboardCard { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = columns, RowCount = 1, CornerRadius = 8, Padding = new Padding(Px(16)), Margin = new Padding(0, 0, 0, Px(9)) };
    }

    private static TableLayoutPanel CopyColumn()
    {
        var column = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, GrowStyle = TableLayoutPanelGrowStyle.AddRows, Margin = Padding.Empty };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return column;
    }

    private Label CardLabel(string text, Font font, Color color, int horizontalInset)
    {
        var label = new Label { Text = text, AutoSize = true, Font = font, ForeColor = color, Margin = Padding.Empty };
        wrappingLabels.Add(new KeyValuePair<Label, int>(label, horizontalInset));
        return label;
    }

    private void SizeCardLabels()
    {
        if (scroll == null || cards == null || cards.IsDisposed) return;
        int width = scroll.Width - SystemInformation.VerticalScrollBarWidth;
        cards.SuspendLayout();
        foreach (var label in wrappingLabels)
            label.Key.MaximumSize = new Size(Math.Max(Px(72), width - Px(label.Value)), 0);
        cards.ResumeLayout(true);
    }

    private Color Ink(DiagnosticTone tone)
    {
        return tone == DiagnosticTone.Good ? good : tone == DiagnosticTone.Attention ? muted : ForeColor;
    }

    private void SetStatus(string message)
    {
        status.Text = message;
        status.Visible = message.Length > 0;
    }

    private int Px(int dips) { return (int)Math.Round(dips * DeviceDpi / 96f); }

    private static string ReportText(DiagnosticPage page)
    {
        return "PeripheralBattery " + typeof(BatteryDiagnosticsWindow).Assembly.GetName().Version.ToString(3) + Environment.NewLine +
            "Windows · збірка " + Environment.OSVersion.Version.Build +
            (Environment.Is64BitOperatingSystem ? " · 64 біти" : " · 32 біти") + Environment.NewLine + Environment.NewLine +
            page.Title + Environment.NewLine + string.Join(Environment.NewLine, page.Report) + RecentErrors();
    }

    // Останні записи журналу помилок: без них звіт не пояснює, чому віджет зник або опитування не вдалося.
    private static string RecentErrors()
    {
        var lines = AppLog.Tail(10);
        return lines.Count == 0 ? "" : Environment.NewLine + Environment.NewLine + "Останні помилки" + Environment.NewLine +
            string.Join(Environment.NewLine, lines);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleCaption(Handle);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (IsHandleCreated) BeginInvoke(new Action(() => { if (!closed && !IsDisposed) Render(); }));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        closed = true;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        closed = true;
        base.Dispose(disposing);
        if (disposing) { heading.Dispose(); title.Dispose(); strong.Dispose(); regular.Dispose(); fixedWidth.Dispose(); }
    }
}
