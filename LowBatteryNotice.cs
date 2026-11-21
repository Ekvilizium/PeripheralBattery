using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

sealed class LowBatteryNotice : Form
{
    private readonly Timer timeout = new Timer { Interval = 7000 };
    private readonly Label body;
    private readonly Font heading = new Font("Segoe UI Semibold", 12);

    public LowBatteryNotice(Action openDevices)
    {
        Text = "Низкий заряд";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = SystemInformation.HighContrast ? SystemColors.Window : WidgetMenuRenderer.Surface;
        ForeColor = SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Text;
        ClientSize = new Size(318, 94);
        var title = new Label { Text = Text, Font = heading, Location = new Point(15, 11), AutoSize = true };
        body = new Label { Location = new Point(15, 38), AutoEllipsis = true };
        var dismiss = new DashboardButton { Text = "×", AccessibleName = "Закрыть предупреждение", Size = new Size(28, 26),
            Location = new Point(278, 9), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        dismiss.Click += delegate { Hide(); };
        body.Click += delegate { Hide(); openDevices(); };
        title.Click += delegate { Hide(); openDevices(); };
        Controls.Add(title);
        Controls.Add(body);
        Controls.Add(dismiss);
        timeout.Tick += delegate { timeout.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return parameters;
        }
    }

    public void ShowReadings(IList<Reading> readings, Rectangle workArea)
    {
        if (readings.Count == 0) return;
        var lines = readings.Take(3).Select(reading => reading.Name + " · " + reading.Level + "%").ToList();
        if (readings.Count > 3) lines.Add("Ещё устройств: " + (readings.Count - 3));
        body.Text = string.Join(Environment.NewLine, lines);
        body.Size = new Size(ClientSize.Width - 30, lines.Count * Font.Height + 8);
        ClientSize = new Size(ClientSize.Width, body.Bottom + 13);
        Location = new Point(workArea.Right - Width - 14, workArea.Bottom - Height - 12);
        timeout.Stop();
        if (!Visible) Show();
        timeout.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timeout.Dispose(); heading.Dispose(); }
        base.Dispose(disposing);
    }
}
