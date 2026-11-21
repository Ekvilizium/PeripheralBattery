using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

sealed class TaskbarWidget : Form
{
    private readonly Action openDetails;
    private readonly Timer timer = new Timer { Interval = 800 };
    private readonly Timer hoverTimer = new Timer { Interval = 450 };
    private readonly DeviceTooltip tooltip = new DeviceTooltip();
    private Reading[] readings = new Reading[0];
    private bool checking;
    private string lastContent;
    private Rectangle lastBounds;
    private float lastScale;
    private int shownDevices, shownColumns;
    private int hoverColumn = -1;

    public TaskbarWidget(Action openDetails)
    {
        this.openDetails = openDetails;
        Text = "Заряд устройств · панель задач";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Cursor = Cursors.Hand;
        timer.Tick += delegate { UpdatePlacement(); };
        hoverTimer.Tick += delegate { ShowDeviceTooltip(); };
        VisibleChanged += OnHidden;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08080080; // WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TOOLWINDOW
            return parameters;
        }
    }

    public void Start()
    {
        timer.Start();
        UpdatePlacement();
    }

    public void SetReadings(IEnumerable<Reading> newReadings)
    {
        readings = newReadings.ToArray();
        UpdatePlacement();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        DismissTooltip();
        if (e.Button == MouseButtons.Left) openDetails();
        base.OnMouseUp(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (shownColumns == 0 || e.X < 0 || e.X >= lastBounds.Width) return;
        int column = e.X * shownColumns / lastBounds.Width;
        if (column < 0 || column >= shownColumns || column == hoverColumn) return;
        DismissTooltip();
        hoverColumn = column;
        hoverTimer.Start();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        DismissTooltip();
        base.OnMouseLeave(e);
    }

    private void DismissTooltip()
    {
        hoverTimer.Stop();
        tooltip.Hide();
        hoverColumn = -1;
    }

    private void ShowDeviceTooltip()
    {
        hoverTimer.Stop();
        if (!Visible || hoverColumn < 0 || hoverColumn >= shownColumns ||
            (ContextMenuStrip != null && ContextMenuStrip.Visible)) return;
        string text;
        if (hoverColumn < shownDevices && hoverColumn < readings.Length)
        {
            var reading = readings[hoverColumn];
            var charge = reading.Level.HasValue ? reading.Level.Value + "%" : reading.Status;
            if (reading.Charging == true) charge += " · Заряжается";
            else if (reading.UsbPowered && reading.Level.HasValue) charge += " · Питание от USB";
            if (reading.SampledAt.HasValue)
                charge += "\n" + (reading.IsStale ? "Последний замер " : "Замер ") + reading.SampleTime;
            text = reading.Name + "\n" + charge;
        }
        else text = readings.Length == 0 ? "Заряд устройств" : "Открыть полный список устройств";
        var center = (int)((hoverColumn + 0.5) * lastBounds.Width / shownColumns);
        tooltip.ShowText(text, lastBounds, lastBounds.Left + center, lastScale);
    }

    private async void UpdatePlacement()
    {
        if (checking || IsDisposed) return;
        checking = true;
        try
        {
            var placement = await Task.Run(() => FindPlacement());
            if (IsDisposed) return;
            if (placement == null || !DrawAt(placement)) Hide();
        }
        finally { checking = false; }
    }

    private bool DrawAt(Placement placement)
    {
        float scale = placement.Scale;
        int maxWidth = placement.Right - placement.Left;
        int availableColumns = (int)Math.Floor(maxWidth / (31 * scale));
        if (availableColumns < 1) return false;
        int displayed = readings.Length <= availableColumns ? readings.Length : availableColumns - 1;
        int remaining = readings.Length - displayed;
        int columns = Math.Max(displayed + (remaining > 0 ? 1 : 0), 1);
        int width = Math.Min((int)Math.Ceiling(columns * 43 * scale), maxWidth);
        var bounds = new Rectangle(placement.Right - width, placement.Bar.Top, width, placement.Bar.Height);
        var ink = ForegroundColor();
        var content = ink.ToArgb() + "/" + remaining + "/" + string.Join("/", readings.Take(displayed)
            .Select(item => (int)item.Kind + ":" + item.Level + ":" + item.IsStale + ":" + item.Charging + ":" + item.UsbPowered));
        if (!Visible || content != lastContent || bounds != lastBounds || scale != lastScale)
        {
            using (var bitmap = Render(bounds.Size, scale, ink, columns, displayed, remaining))
                if (!Present(bitmap, bounds.Location)) return false;
            lastContent = content;
            lastBounds = bounds;
            lastScale = scale;
            shownDevices = displayed;
            shownColumns = columns;
            if (!Visible) Show();
        }
        // Explorer can raise its taskbar over the widget without moving or repainting it.
        if (!SitsAbove(Handle, placement.Taskbar))
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // TOPMOST, NOACTIVATE, NOMOVE, NOSIZE
        return true;
    }

    private Bitmap Render(Size size, float scale, Color ink, int columns, int displayed, int remaining)
    {
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var pen = new Pen(ink, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var brush = new SolidBrush(ink))
        using (var mutedPen = (Pen)pen.Clone())
        using (var mutedBrush = new SolidBrush(Color.FromArgb(150, ink)))
        using (var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            mutedPen.Color = mutedBrush.Color;
            graphics.Clear(Color.FromArgb(1, ink)); // Keep the whole indicator clickable without a visible background.
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.ScaleTransform(scale, scale);

            float column = size.Width / scale / columns;
            float top = (size.Height / scale - 31) / 2;
            if (readings.Length == 0)
            {
                DrawGlyph(graphics, pen, DeviceKind.Other, column / 2, top);
                graphics.DrawString("—", font, brush, new RectangleF(0, top + 17, column, 14), format);
            }
            for (int index = 0; index < displayed; index++)
            {
                var reading = readings[index];
                float left = index * column;
                DrawGlyph(graphics, reading.IsStale ? mutedPen : pen, reading.Kind, left + column / 2, top);
                var value = reading.Level.HasValue ? reading.Level.Value + "%" : "—";
                float textOffset = 0;
                if (reading.Charging == true || reading.UsbPowered)
                {
                    if (column >= 42)
                    {
                        DrawPowerGlyph(graphics, brush, left + 3, top + 18, 1, reading.Charging == true);
                        textOffset = 9;
                    }
                    else DrawPowerGlyph(graphics, brush, left + column / 2 + 8, top + 2, 0.85f, reading.Charging == true);
                }
                graphics.DrawString(value, font, reading.IsStale ? mutedBrush : brush,
                    new RectangleF(left + textOffset, top + 17, column - textOffset, 14), format);
            }
            if (remaining > 0)
            {
                float left = displayed * column;
                for (int dot = -1; dot <= 1; dot++)
                    graphics.FillEllipse(brush, left + column / 2 + dot * 4 - 1, top + 7, 2, 2);
                graphics.DrawString("+" + remaining, font, brush, new RectangleF(left, top + 17, column, 14), format);
            }
        }
        return bitmap;
    }

    internal static void DrawGlyph(Graphics graphics, Pen pen, DeviceKind kind, float center, float top)
    {
        var state = graphics.Save();
        graphics.TranslateTransform(center - 8, top);
        switch (kind)
        {
            case DeviceKind.Headphones:
                graphics.DrawArc(pen, 1.6f, 1.4f, 12.8f, 12f, 180, 180);
                graphics.DrawLine(pen, 1.6f, 7.4f, 1.6f, 10.8f);
                graphics.DrawLine(pen, 14.4f, 7.4f, 14.4f, 10.8f);
                graphics.DrawRectangle(pen, 1.6f, 8.8f, 3.1f, 5.5f);
                graphics.DrawRectangle(pen, 11.3f, 8.8f, 3.1f, 5.5f);
                break;
            case DeviceKind.Mouse:
                using (var path = new GraphicsPath())
                {
                    path.AddArc(3, 1, 10, 9, 180, 180);
                    path.AddArc(3, 6, 10, 9, 0, 180);
                    path.CloseFigure();
                    graphics.DrawPath(pen, path);
                }
                graphics.DrawLine(pen, 8, 1.4f, 8, 5.9f);
                break;
            case DeviceKind.Keyboard:
                graphics.DrawRectangle(pen, 1, 3.9f, 14, 8.3f);
                graphics.DrawLine(pen, 4, 9.5f, 12, 9.5f);
                graphics.DrawLine(pen, 4, 6.6f, 4.8f, 6.6f);
                graphics.DrawLine(pen, 7.6f, 6.6f, 8.4f, 6.6f);
                graphics.DrawLine(pen, 11.2f, 6.6f, 12, 6.6f);
                break;
            default:
                graphics.DrawRectangle(pen, 1.6f, 4.2f, 11.5f, 7.6f);
                graphics.DrawLine(pen, 15, 6.5f, 15, 9.5f);
                break;
        }
        graphics.Restore(state);
    }

    private static Color ForegroundColor()
    {
        if (SystemInformation.HighContrast) return SystemColors.WindowText;
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        var light = Registry.GetValue(personalize, "SystemUsesLightTheme", 0);
        return Equals(light, 1) ? Color.FromArgb(27, 27, 27) : Color.White;
    }

    internal static void DrawPowerGlyph(Graphics graphics, Brush brush, float left, float top, float scale, bool charging)
    {
        if (!charging)
        {
            using (var outline = new Pen(brush, Math.Max(1, 1.1f * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                graphics.DrawRectangle(outline, left + scale, top + 3 * scale, 5 * scale, 4 * scale);
                graphics.DrawLine(outline, left + 2 * scale, top + scale, left + 2 * scale, top + 3 * scale);
                graphics.DrawLine(outline, left + 5 * scale, top + scale, left + 5 * scale, top + 3 * scale);
                graphics.DrawLine(outline, left + 3.5f * scale, top + 7 * scale, left + 3.5f * scale, top + 11 * scale);
            }
            return;
        }
        graphics.FillPolygon(brush, new[]
        {
            new PointF(left + 4 * scale, top), new PointF(left, top + 7 * scale),
            new PointF(left + 3 * scale, top + 7 * scale), new PointF(left + 2 * scale, top + 12 * scale),
            new PointF(left + 7 * scale, top + 5 * scale), new PointF(left + 4 * scale, top + 5 * scale)
        });
    }

    private sealed class Placement
    {
        public IntPtr Taskbar;
        public Rectangle Bar;
        public int Left, Right;
        public float Scale;
    }

    private static Placement FindPlacement()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        Rectangle bar, notification;
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !TryBounds(taskbar, out bar) ||
            !TryBounds(tray, out notification) || bar.Width <= bar.Height) return null;

        var monitor = Screen.FromHandle(taskbar).Bounds;
        float scale = Math.Max(1, GetDpiForWindow(taskbar)) / 96f;
        if (bar.Height < 34 * scale || Rectangle.Intersect(bar, monitor).Height < bar.Height - 2) return null;

        var foreground = GetForegroundWindow();
        NativeRect foregroundBounds;
        if (foreground != IntPtr.Zero && foreground != taskbar && !IsIconic(foreground) &&
            DwmGetWindowAttribute(foreground, 9, out foregroundBounds, Marshal.SizeOf(typeof(NativeRect))) == 0 &&
            foregroundBounds.Rectangle.Contains(monitor) && SitsAbove(foreground, taskbar)) return null;

        int left = bar.Left;
        int right = notification.Left;
        if (right <= left || right >= bar.Right) return null;
        try
        {
            var taskbarElement = AutomationElement.FromHandle(taskbar);
            var buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var cache = new CacheRequest();
            cache.Add(AutomationElement.BoundingRectangleProperty);
            int found = 0;
            using (cache.Activate())
            {
                foreach (AutomationElement button in taskbarElement.FindAll(TreeScope.Descendants, buttons))
                {
                    var rect = button.Cached.BoundingRectangle;
                    if (rect.IsEmpty || rect.Bottom <= bar.Top || rect.Top >= bar.Bottom || rect.Left >= right) continue;
                    left = Math.Max(left, (int)Math.Ceiling(rect.Right));
                    found++;
                }
            }
            if (found == 0) return null;
        }
        catch (ElementNotAvailableException) { return null; }
        catch (COMException) { return null; }
        catch (InvalidOperationException) { return null; }

        int margin = (int)Math.Ceiling(8 * scale);
        return new Placement { Taskbar = taskbar, Bar = bar, Left = left + margin, Right = right - margin, Scale = scale };
    }

    private static bool SitsAbove(IntPtr window, IntPtr taskbar)
    {
        // A maximized window can fill the monitor when the taskbar is set to auto-hide.
        // In that case the widget can return as soon as the revealed taskbar is above it.
        for (var above = GetWindow(taskbar, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
            if (above == window) return true;
        return false;
    }

    private static bool TryBounds(IntPtr window, out Rectangle bounds)
    {
        NativeRect rect;
        if (window != IntPtr.Zero && GetWindowRect(window, out rect))
        {
            bounds = rect.Rectangle;
            return bounds.Width > 0 && bounds.Height > 0;
        }
        bounds = Rectangle.Empty;
        return false;
    }

    private bool Present(Bitmap bitmap, Point target)
    {
        var size = bitmap.Size;
        var bitmapInfo = new DibHeader
        {
            Size = (uint)Marshal.SizeOf(typeof(DibHeader)), Width = size.Width, Height = -size.Height,
            Planes = 1, BitsPerPixel = 32
        };
        IntPtr pixelData;
        var dib = CreateDIBSection(IntPtr.Zero, ref bitmapInfo, 0, out pixelData, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) return false;
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) { DeleteObject(dib); return false; }
        var previous = SelectObject(dc, dib);
        try
        {
            var pixels = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                byte[] data = new byte[size.Width * 4];
                for (int row = 0; row < size.Height; row++)
                {
                    Marshal.Copy(IntPtr.Add(pixels.Scan0, row * pixels.Stride), data, 0, data.Length);
                    Marshal.Copy(data, 0, IntPtr.Add(pixelData, row * data.Length), data.Length);
                }
            }
            finally { bitmap.UnlockBits(pixels); }

            var source = Point.Empty;
            var blend = new Blend { Alpha = 255, Format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
            return UpdateLayeredWindow(Handle, IntPtr.Zero, ref target, ref size, dc, ref source, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteDC(dc);
            DeleteObject(dib);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            VisibleChanged -= OnHidden;
            DismissTooltip();
            hoverTimer.Dispose();
            tooltip.Dispose();
            timer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void OnHidden(object sender, EventArgs e)
    {
        if (!Visible) DismissTooltip();
    }

    private sealed class DeviceTooltip : Form
    {
        private readonly Label message = new Label
        {
            AutoSize = false, Font = SystemFonts.MessageBoxFont,
            ForeColor = SystemColors.InfoText, BackColor = SystemColors.Info
        };

        public DeviceTooltip()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = SystemColors.ControlDark;
            AccessibleRole = AccessibleRole.ToolTip;
            Controls.Add(message);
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

        public void ShowText(string text, Rectangle taskbar, int center, float scale)
        {
            Text = text;
            message.Text = text;
            int padding = (int)Math.Ceiling(7 * scale);
            message.Padding = new Padding(padding);
            message.Size = message.GetPreferredSize(new Size((int)(320 * scale), 0));
            message.Location = new Point(1, 1);
            ClientSize = new Size(message.Width + 2, message.Height + 2);
            var screen = Screen.FromRectangle(taskbar).Bounds;
            int x = Math.Max(screen.Left, Math.Min(center - Width / 2, screen.Right - Width));
            int y = taskbar.Top >= screen.Top + Height + padding ? taskbar.Top - Height - padding : taskbar.Bottom + padding;
            Location = new Point(x, y);
            if (!Visible) Show();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Rectangle { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitsPerPixel;
        public uint Compression, ImageSize;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ImportantColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend { public byte Operation, Flags, Alpha, Format; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect rect, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref DibHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr targetDc, ref Point point, ref Size size,
        IntPtr sourceDc, ref Point source, uint key, ref Blend blend, uint flags);
}
