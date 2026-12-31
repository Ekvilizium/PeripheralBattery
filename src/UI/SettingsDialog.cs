using System;
using System.Drawing;
using System.Windows.Forms;

abstract class SettingsDialog : Form
{
    protected readonly bool Dark = !SystemInformation.HighContrast;
    protected Color Surface { get { return Dark ? WidgetMenuRenderer.Surface : SystemColors.Window; } }
    protected Color Line { get { return Dark ? WidgetMenuRenderer.Border : SystemColors.ControlDark; } }
    protected Color Secondary { get { return Dark ? WidgetMenuRenderer.Muted : SystemColors.WindowText; } }
    protected readonly Font Heading;
    protected readonly Font Strong;
    protected readonly Font Small;
    protected readonly Font Number;
    protected readonly ToolTip Hints = new ToolTip { ShowAlways = true };
    private readonly Font regular;

    protected SettingsDialog(string title, Size size, Size minimumSize)
    {
        Text = title;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        regular = new Font("Segoe UI", 10);
        // Та сама шкала, що й на панелі пристроїв: напівжирним лише назва, решту розрізняє колір.
        Font = regular;
        Heading = new Font("Segoe UI Semibold", 12);
        Strong = new Font("Segoe UI Semibold", 10.5f);
        Small = new Font("Segoe UI", 9);
        Number = Theme.DisplayFont(21);
        ClientSize = size;
        MinimumSize = SizeFromClientSize(minimumSize);
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Dark ? WidgetMenuRenderer.Background : SystemColors.Window;
        ForeColor = Dark ? WidgetMenuRenderer.Text : SystemColors.WindowText;
    }

    protected TableLayoutPanel CreateLayout()
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(19, 13, 19, 13), ColumnCount = 1, RowCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        return layout;
    }

    protected DashboardCard CreateCard(int columns, int rows, Padding padding)
    {
        return new DashboardCard { Dock = DockStyle.Fill, ColumnCount = columns, RowCount = rows,
            Padding = padding, Margin = Padding.Empty, BackColor = Surface };
    }

    protected Control CreateActions()
    {
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
            Margin = new Padding(0, 9, 0, 0), Padding = new Padding(0, 6, 0, 0) };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 91));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var save = new DashboardButton { Text = "Зберегти", Prominent = true, Dock = DockStyle.Fill,
            Margin = Padding.Empty, DialogResult = DialogResult.OK, TabIndex = 1 };
        var cancel = new DashboardButton { Text = "Скасувати", Quiet = true, Dock = DockStyle.Fill, CausesValidation = false,
            Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.Cancel, TabIndex = 0 };
        actions.Controls.Add(cancel, 1, 0);
        actions.Controls.Add(save, 2, 0);
        AcceptButton = save;
        CancelButton = cancel;
        return actions;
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
            Hints.Dispose();
            Heading.Dispose();
            Strong.Dispose();
            Small.Dispose();
            Number.Dispose();
            regular.Dispose();
        }
    }
}
