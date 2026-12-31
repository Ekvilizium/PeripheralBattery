using System;
using System.Drawing;
using System.Windows.Forms;

sealed class UsageGuideWindow : Form
{
    private readonly Font heading = new Font("Segoe UI Semibold", 21);
    private readonly Font section = new Font("Segoe UI Semibold", 11);
    private readonly Font regular = new Font("Segoe UI", 10);
    private readonly Font small = new Font("Segoe UI", 9);
    private readonly Color muted;
    private readonly Color border;

    public UsageGuideWindow()
    {
        bool contrast = SystemInformation.HighContrast;
        Text = "Довідка";
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(570, 389);
        MinimumSize = SizeFromClientSize(new Size(462, 378));
        BackColor = contrast ? SystemColors.Window : WidgetMenuRenderer.Background;
        ForeColor = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Text;
        muted = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted;
        border = contrast ? SystemColors.ControlDark : WidgetMenuRenderer.Border;
        Font = regular;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 13, 20, 12), ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        Controls.Add(layout);

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Margin = new Padding(0, 0, 0, 8) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        header.Controls.Add(IconBadge(MenuIcon.Help, 40), 0, 0);
        header.Controls.Add(new Label { Text = "Як користуватися", Font = heading, Dock = DockStyle.Fill,
            Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft }, 1, 0);
        layout.Controls.Add(header, 0, 0);

        var steps = new DashboardCard { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, CornerRadius = 8,
            Margin = Padding.Empty, Padding = new Padding(12, 2, 12, 2) };
        steps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) steps.RowStyles.Add(new RowStyle(SizeType.Percent, 100 / 3f));
        steps.Controls.Add(Step(MenuIcon.Devices, "Підключіть пристрій",
            "Увімкніть пристрій і підключіть його через Bluetooth або USB‑приймач.", false), 0, 0);
        steps.Controls.Add(Step(MenuIcon.Visibility, "Виберіть, що показувати",
            "Перемикач у рядку вмикає показ на панелі завдань. Натисніть рядок, щоб змінити назву й нагадування.", true), 0, 1);
        steps.Controls.Add(Step(MenuIcon.Diagnostics, "Якщо заряд не відображається",
            "Причина написана в рядку пристрою. Виведіть його зі сну й оновіть заряд або перевірте підключення.", true), 0, 2);
        layout.Controls.Add(steps, 0, 1);
        layout.Controls.Add(new Label
        {
            Text = "Панель зникає після натискання поза нею. Вихід із застосунку є в меню.",
            ForeColor = muted, Font = small, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(2, 0, 0, 0)
        }, 0, 2);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 3, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 212));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 95));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var diagnose = new DashboardButton { Text = "Перевірити підключення", Glyph = MenuIcon.Diagnostics, DialogResult = DialogResult.Retry,
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 1) };
        var close = new DashboardButton { Text = "Закрити", Prominent = true, DialogResult = DialogResult.Cancel,
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 1) };
        footer.Controls.Add(new Label { Text = "Версія " + typeof(Program).Assembly.GetName().Version.ToString(3),
            Dock = DockStyle.Fill, ForeColor = muted, Font = small, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 0, 0);
        footer.Controls.Add(diagnose, 1, 0);
        footer.Controls.Add(close, 2, 0);
        layout.Controls.Add(footer, 0, 3);
        CancelButton = close;
        AcceptButton = close;
        ActiveControl = close;
    }

    private static Control IconBadge(MenuIcon icon, int size)
    {
        return new DashboardGlyph(icon) { Anchor = AnchorStyles.Left, Margin = Padding.Empty,
            Size = new Size(size, size), Badge = true };
    }

    private Control Step(MenuIcon icon, string title, string details, bool separator)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2,
            Padding = new Padding(0, 8, 2, 5), Margin = Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 47));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var badge = IconBadge(icon, 34);
        row.Controls.Add(badge, 0, 0);
        row.SetRowSpan(badge, 2);
        row.Controls.Add(new Label { Text = title, Font = section, Dock = DockStyle.Fill, Margin = Padding.Empty }, 1, 0);
        row.Controls.Add(new Label { Text = details, ForeColor = muted, Dock = DockStyle.Fill, Margin = Padding.Empty }, 1, 1);
        if (separator)
            row.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var pen = new Pen(border)) e.Graphics.DrawLine(pen, 0, 0, row.ClientSize.Width, 0);
            };
        return row;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WidgetMenuRenderer.StyleCaption(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            heading.Dispose();
            section.Dispose();
            regular.Dispose();
            small.Dispose();
        }
    }
}
