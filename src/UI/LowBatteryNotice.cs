using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Linq;
using Windows.UI.Notifications;

sealed class LowBatteryNotice : Form
{
    private readonly Timer timeout = new Timer { Interval = 7000 };
    private readonly Label title, body;
    private readonly Panel badge;
    private readonly Font heading = new Font("Segoe UI Semibold", 12);

    public LowBatteryNotice(Action openDevices)
    {
        Text = "Низький заряд";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        DoubleBuffered = true;
        Font = SystemFonts.MessageBoxFont;
        ClientSize = new Size(336, 94);
        badge = new Panel { Location = new Point(14, 12), Size = new Size(32, 32), Cursor = Cursors.Hand };
        badge.Paint += PaintBadge;
        title = new Label { Text = Text, Font = heading, Location = new Point(56, 16), AutoSize = true, Cursor = Cursors.Hand };
        body = new Label { Location = new Point(16, 52), AutoEllipsis = true, UseMnemonic = false, Cursor = Cursors.Hand };
        var dismiss = new DashboardButton { Text = "×", Quiet = true, AccessibleName = "Закрити сповіщення", Size = new Size(28, 27),
            Location = new Point(295, 12), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        dismiss.Click += delegate { Hide(); };
        body.Click += delegate { Hide(); openDevices(); };
        title.Click += delegate { Hide(); openDevices(); };
        badge.Click += delegate { Hide(); openDevices(); };
        Controls.Add(badge);
        Controls.Add(title);
        Controls.Add(body);
        Controls.Add(dismiss);
        ApplyPalette();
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
        var lines = readings.Take(3).Select(reading => reading.Name + " · " + reading.PercentText).ToList();
        if (readings.Count > 3) lines.Add("Інші пристрої: " + (readings.Count - 3));
        if (WindowsCompatibility.HasPackageIdentity)
        {
            ShowSystemNotice(lines);
            return;
        }
        ApplyPalette();
        body.Text = string.Join(Environment.NewLine, lines);
        body.Size = new Size(ClientSize.Width - 2 * body.Left, lines.Count * Font.Height + LogicalToDeviceUnits(3));
        ClientSize = new Size(ClientSize.Width, body.Bottom + LogicalToDeviceUnits(15));
        Location = new Point(workArea.Right - Width - LogicalToDeviceUnits(14), workArea.Bottom - Height - LogicalToDeviceUnits(12));
        timeout.Stop();
        if (!Visible) Show();
        timeout.Start();
    }

    private void ShowSystemNotice(IEnumerable<string> lines)
    {
        try
        {
            var notifier = ToastNotificationManager.CreateToastNotifier();
            if (notifier.Setting != NotificationSetting.Enabled) return;
            var content = new XElement("toast", new XAttribute("activationType", "protocol"),
                new XAttribute("launch", "peripheralbattery:devices"),
                new XAttribute("protocolActivationTargetApplicationPfn", Windows.ApplicationModel.Package.Current.Id.FamilyName),
                new XElement("visual", new XElement("binding", new XAttribute("template", "ToastGeneric"),
                    new XElement("text", Text), new XElement("text", string.Join(Environment.NewLine, lines)))));
            var document = new Windows.Data.Xml.Dom.XmlDocument();
            document.LoadXml(content.ToString(SaveOptions.DisableFormatting));
            notifier.Show(new ToastNotification(document) { ExpirationTime = DateTimeOffset.Now.AddMinutes(10) });
        }
        catch (UnauthorizedAccessException) { }
        catch (InvalidOperationException) { }
        catch (COMException) { }
    }

    private void ApplyPalette()
    {
        bool contrast = SystemInformation.HighContrast;
        BackColor = contrast ? SystemColors.Window : WidgetMenuRenderer.Surface;
        ForeColor = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Text;
        body.ForeColor = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted;
        badge.Invalidate();
        Invalidate();
    }

    private void PaintBadge(object sender, PaintEventArgs e)
    {
        bool contrast = SystemInformation.HighContrast;
        var g = e.Graphics;
        var scale = DeviceDpi / 96f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (!contrast)
        {
            using (var fill = new SolidBrush(WidgetMenuRenderer.Blend(BackColor, WidgetMenuRenderer.Warning, 0.14f)))
            using (var shape = WidgetMenuRenderer.Rounded(badge.ClientRectangle, 10 * scale))
                g.FillPath(fill, shape);
        }
        g.TranslateTransform((badge.Width - 16 * scale) / 2, (badge.Height - 16 * scale) / 2);
        g.ScaleTransform(scale, scale);
        using (var ink = new Pen(contrast ? SystemColors.WindowText : WidgetMenuRenderer.Warning, 1.35f)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            WidgetMenuRenderer.DrawIcon(g, ink, MenuIcon.Alert);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var border = SystemInformation.HighContrast ? SystemColors.WindowText : WidgetMenuRenderer.Border;
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, border, ButtonBorderStyle.Solid);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timeout.Dispose(); heading.Dispose(); }
        base.Dispose(disposing);
    }
}
