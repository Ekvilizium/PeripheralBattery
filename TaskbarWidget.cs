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
    private bool lastVertical;
    private int shownDevices, shownCells;
    private int hoverCell = -1;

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
        int offset = lastVertical ? e.Y : e.X;
        int length = lastVertical ? lastBounds.Height : lastBounds.Width;
        if (shownCells == 0 || offset < 0 || offset >= length) return;
        int cell = offset * shownCells / length;
        if (cell == hoverCell) return;
        DismissTooltip();
        hoverCell = cell;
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
        hoverCell = -1;
    }

    private void ShowDeviceTooltip()
    {
        hoverTimer.Stop();
        if (!Visible || hoverCell < 0 || hoverCell >= shownCells ||
            (ContextMenuStrip != null && ContextMenuStrip.Visible)) return;
        string text;
        if (hoverCell < shownDevices && hoverCell < readings.Length)
        {
            var reading = readings[hoverCell];
            var charge = reading.Level.HasValue ? reading.PercentText : reading.Status;
            if (reading.Charging == true) charge += " · Заряжается";
            else if (reading.UsbPowered && reading.Level.HasValue) charge += " · Питание от USB";
            if (reading.SampledAt.HasValue)
                charge += "\n" + (reading.IsStale ? "Последний замер " : "Замер ") + reading.SampleTime;
            text = reading.Name + "\n" + reading.Connection + "\n" + charge;
        }
        else text = readings.Length == 0 ? "Заряд устройств" : "Открыть полный список устройств";
        int length = lastVertical ? lastBounds.Height : lastBounds.Width;
        int origin = lastVertical ? lastBounds.Top : lastBounds.Left;
        var center = origin + (int)((hoverCell + 0.5) * length / shownCells);
        tooltip.ShowText(text, lastBounds, center, lastScale, lastVertical);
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
        int maxLength = placement.End - placement.Start;
        int availableCells = (int)Math.Floor(maxLength / (31 * scale));
        if (availableCells < 1) return false;
        int displayed = readings.Length <= availableCells ? readings.Length : availableCells - 1;
        int remaining = readings.Length - displayed;
        int cells = Math.Max(displayed + (remaining > 0 ? 1 : 0), 1);
        int length = Math.Min((int)Math.Ceiling(cells * 43 * scale), maxLength);
        var bounds = placement.Vertical
            ? new Rectangle(placement.Bar.Left, placement.End - length, placement.Bar.Width, length)
            : new Rectangle(placement.End - length, placement.Bar.Top, length, placement.Bar.Height);
        var ink = ForegroundColor();
        var content = ink.ToArgb() + "/" + remaining + "/" + string.Join("/", readings.Take(displayed)
            .Select(item => (int)item.Kind + ":" + item.PercentText + ":" + item.IsStale + ":" + item.Charging + ":" + item.UsbPowered));
        if (!Visible || content != lastContent || bounds != lastBounds || scale != lastScale || placement.Vertical != lastVertical)
        {
            using (var bitmap = Render(bounds.Size, scale, ink, cells, displayed, remaining, placement.Vertical))
                if (!Present(bitmap, bounds.Location)) return false;
            lastContent = content;
            lastBounds = bounds;
            lastScale = scale;
            lastVertical = placement.Vertical;
            shownDevices = displayed;
            shownCells = cells;
            if (!Visible) Show();
        }
        // Explorer can raise its taskbar over the widget without moving or repainting it.
        if (!SitsAbove(Handle, placement.Taskbar))
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // TOPMOST, NOACTIVATE, NOMOVE, NOSIZE
        return true;
    }

    private Bitmap Render(Size size, float scale, Color ink, int cells, int displayed, int remaining, bool vertical)
    {
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var pen = new Pen(ink, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var brush = new SolidBrush(ink))
        using (var mutedPen = (Pen)pen.Clone())
        using (var mutedBrush = new SolidBrush(Color.FromArgb(150, ink)))
        using (var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var compactFont = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            mutedPen.Color = mutedBrush.Color;
            graphics.Clear(Color.FromArgb(1, ink)); // Keep the whole indicator clickable without a visible background.
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float cellHeight = vertical ? (float)size.Height / cells : size.Height;
            float cellWidth = vertical ? size.Width : (float)size.Width / cells;
            scale = Math.Min(scale, cellHeight / 33f);
            if (vertical) scale = Math.Min(scale, cellWidth / 31f);
            graphics.ScaleTransform(scale, scale);

            float column = cellWidth / scale;
            float row = cellHeight / scale;
            for (int index = 0; index < cells; index++)
            {
                float left = vertical ? 0 : index * column;
                float top = (row - 31) / 2 + (vertical ? index * row : 0);
                if (index >= displayed)
                {
                    if (remaining == 0)
                        DrawGlyph(graphics, pen, DeviceKind.Other, left + column / 2, top);
                    else
                        for (int dot = -1; dot <= 1; dot++)
                            graphics.FillEllipse(brush, left + column / 2 + dot * 4 - 1, top + 7, 2, 2);
                    graphics.DrawString(remaining == 0 ? "—" : "+" + remaining, font, brush,
                        new RectangleF(left, top + 17, column, 14), format);
                    continue;
                }
                var reading = readings[index];
                DrawGlyph(graphics, reading.IsStale ? mutedPen : pen, reading.Kind, left + column / 2, top);
                var value = reading.PercentText;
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
                var valueFont = reading.Approximate && column - textOffset < 39 ? compactFont : font;
                graphics.DrawString(value, valueFont, reading.IsStale ? mutedBrush : brush,
                    new RectangleF(left + textOffset, top + 17, column - textOffset, 14), format);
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
            case DeviceKind.Gamepad:
                using (var body = new GraphicsPath())
                {
                    body.AddBezier(6, 4, 2, 2, 1, 6, 1.5f, 11);
                    body.AddBezier(1.5f, 11, 1.7f, 13, 3.3f, 13, 4.5f, 11.5f);
                    body.AddLines(new[] { new PointF(4.5f, 11.5f), new PointF(6, 10), new PointF(10, 10), new PointF(11.5f, 11.5f) });
                    body.AddBezier(11.5f, 11.5f, 12.7f, 13, 14.3f, 13, 14.5f, 11);
                    body.AddBezier(14.5f, 11, 15, 6, 14, 2, 10, 4);
                    body.CloseFigure();
                    graphics.DrawPath(pen, body);
                }
                graphics.DrawLine(pen, 5, 5.9f, 5, 9);
                graphics.DrawLine(pen, 3.5f, 7.45f, 6.5f, 7.45f);
                graphics.DrawLine(pen, 10.5f, 7.45f, 10.6f, 7.45f);
                graphics.DrawLine(pen, 12.5f, 6.1f, 12.6f, 6.1f);
                break;
            case DeviceKind.Speaker:
                graphics.DrawPolygon(pen, new[] { new PointF(2, 6), new PointF(5.2f, 6), new PointF(8.5f, 3),
                    new PointF(8.5f, 13), new PointF(5.2f, 10), new PointF(2, 10) });
                graphics.DrawArc(pen, 6.5f, 4.7f, 5.3f, 6.6f, -48, 96);
                graphics.DrawArc(pen, 5.1f, 2.5f, 9.4f, 11, -46, 92);
                break;
            case DeviceKind.Stylus:
                graphics.DrawPolygon(pen, new[] { new PointF(2, 14), new PointF(3, 10), new PointF(11.8f, 1.5f),
                    new PointF(14.5f, 4.2f), new PointF(6, 13) });
                graphics.DrawLine(pen, 10, 3.3f, 12.7f, 6);
                break;
            case DeviceKind.Phone:
                using (var phone = WidgetMenuRenderer.Rounded(new RectangleF(4, 1.3f, 8, 13.4f), 1.6f))
                    graphics.DrawPath(pen, phone);
                graphics.DrawLine(pen, 7, 12.1f, 9, 12.1f);
                break;
            case DeviceKind.Watch:
                using (var dial = WidgetMenuRenderer.Rounded(new RectangleF(3.3f, 4, 9.4f, 8), 2.3f))
                    graphics.DrawPath(pen, dial);
                graphics.DrawLines(pen, new[] { new PointF(5.3f, 3.7f), new PointF(5.8f, 1.3f),
                    new PointF(10.2f, 1.3f), new PointF(10.7f, 3.7f) });
                graphics.DrawLines(pen, new[] { new PointF(5.3f, 12.3f), new PointF(5.8f, 14.7f),
                    new PointF(10.2f, 14.7f), new PointF(10.7f, 12.3f) });
                graphics.DrawLines(pen, new[] { new PointF(8, 6.1f), new PointF(8, 8.2f), new PointF(9.7f, 8.2f) });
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
        public int Start, End;
        public float Scale;
        public bool Vertical;
    }

    private static Placement FindPlacement()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        Rectangle bar, notification;
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !TryBounds(taskbar, out bar)) return null;
        var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (!IsWindowVisible(tray) || !TryBounds(tray, out notification)) return null;

        var monitor = Screen.FromHandle(taskbar).Bounds;
        bool vertical = bar.Height > bar.Width;
        float scale = WindowsCompatibility.WindowDpi(taskbar) / 96f;
        var visible = Rectangle.Intersect(bar, monitor);
        int thickness = vertical ? bar.Width : bar.Height;
        if (thickness < 23 * scale || visible.Height < bar.Height - 2 || visible.Width < bar.Width - 2) return null;

        var foreground = GetForegroundWindow();
        NativeRect foregroundBounds;
        if (foreground != IntPtr.Zero && foreground != taskbar && !IsIconic(foreground) &&
            DwmGetWindowAttribute(foreground, 9, out foregroundBounds, Marshal.SizeOf(typeof(NativeRect))) == 0 &&
            foregroundBounds.Rectangle.Contains(monitor) && SitsAbove(foreground, taskbar)) return null;

        int start = AxisStart(bar, vertical);
        int end = AxisStart(notification, vertical);
        if (end <= start || end >= AxisEnd(bar, vertical)) return null;
        int margin = (int)Math.Ceiling(8 * scale);
        var occupied = new List<Rectangle>();
        // The classic task list lives below the taskbar rebar and its task-switching band.
        // Source: github.com/microsoft/PowerToys/blob/main/doc/devdocs/modules/shortcut_guide.md
        var rebar = FindWindowEx(taskbar, IntPtr.Zero, "ReBarWindow32", null);
        var band = rebar == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(rebar, IntPtr.Zero, "MSTaskSwWClass", null);
        var list = band == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(band, IntPtr.Zero, "MSTaskListWClass", null);
        if (list != IntPtr.Zero && IsWindowVisible(list))
        {
            Rectangle listBounds;
            if (!TryBounds(list, out listBounds)) return null;
            var visibleList = Rectangle.Intersect(listBounds, bar);
            if (!TryClassicButtons(list, visibleList, occupied)) return null;
            AddSiblingBounds(taskbar, rebar, tray, occupied);
            AddSiblingBounds(rebar, band, IntPtr.Zero, occupied);
            AddSiblingBounds(band, list, IntPtr.Zero, occupied);
            if (!TryFindFreeRange(bar, end, vertical, occupied, margin,
                (int)Math.Ceiling(31 * scale), out start, out end)) return null;
        }
        else
        {
            // Keep the modern taskbar's fast path when it has no classic HWND task list.
            if (vertical || !TryAutomationButtons(taskbar, bar, false, occupied)) return null;
            var buttons = occupied.Where(button => button.Left < end).ToList();
            if (buttons.Count == 0) return null;
            start = buttons.Max(button => button.Right) + margin;
            end -= margin;
        }
        return new Placement { Taskbar = taskbar, Bar = bar, Start = start, End = end, Scale = scale, Vertical = vertical };
    }

    internal static bool TryFindFreeRange(Rectangle bar, int beforeTray, bool vertical, IEnumerable<Rectangle> occupied,
        int margin, int minimum, out int start, out int end)
    {
        int barStart = AxisStart(bar, vertical);
        int cursor = beforeTray;
        foreach (var rect in occupied.Select(item => Rectangle.Intersect(bar, item))
            .Where(item => item.Width > 0 && item.Height > 0 && AxisStart(item, vertical) < beforeTray)
            .OrderByDescending(item => AxisEnd(item, vertical)))
        {
            int blockedEnd = AxisEnd(rect, vertical);
            if (cursor - blockedEnd >= minimum + 2 * margin)
            {
                start = blockedEnd + margin;
                end = cursor - margin;
                return true;
            }
            cursor = Math.Min(cursor, AxisStart(rect, vertical));
        }
        start = barStart + margin;
        end = cursor - margin;
        return end - start >= minimum;
    }

    private static int AxisStart(Rectangle rect, bool vertical) { return vertical ? rect.Top : rect.Left; }
    private static int AxisEnd(Rectangle rect, bool vertical) { return vertical ? rect.Bottom : rect.Right; }

    private static void AddSiblingBounds(IntPtr parent, IntPtr branch, IntPtr tray, List<Rectangle> occupied)
    {
        // Search, task-view and desktop toolbars can occupy a separate HWND next to the task list.
        for (var child = FindWindowEx(parent, IntPtr.Zero, null, null); child != IntPtr.Zero;
            child = FindWindowEx(parent, child, null, null))
        {
            Rectangle bounds;
            if (child != branch && child != tray && IsWindowVisible(child) && TryBounds(child, out bounds))
                occupied.Add(bounds);
        }
    }

    private static bool TryClassicButtons(IntPtr list, Rectangle visibleList, List<Rectangle> occupied)
    {
        if (visibleList.Width <= 0 || visibleList.Height <= 0) return false;
        var taskButtons = new List<Rectangle>();
        if (!TryAutomationButtons(list, visibleList, true, taskButtons) || taskButtons.Count == 0)
        {
            taskButtons.Clear();
            if (!TryAccessibleButtons(list, visibleList, taskButtons)) return false;
        }
        occupied.AddRange(taskButtons);
        return true;
    }

    private static bool TryAutomationButtons(IntPtr window, Rectangle bounds, bool classic, List<Rectangle> occupied)
    {
        try
        {
            var element = AutomationElement.FromHandle(window);
            Condition buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            if (classic) buttons = new OrCondition(buttons,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            var cache = new CacheRequest();
            cache.Add(AutomationElement.BoundingRectangleProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            using (cache.Activate())
            {
                foreach (AutomationElement button in element.FindAll(TreeScope.Descendants, buttons))
                {
                    if (button.Cached.IsOffscreen) continue;
                    var rect = button.Cached.BoundingRectangle;
                    if (rect.IsEmpty) continue;
                    double left = Math.Max(rect.Left, bounds.Left), top = Math.Max(rect.Top, bounds.Top);
                    double right = Math.Min(rect.Right, bounds.Right), bottom = Math.Min(rect.Bottom, bounds.Bottom);
                    if (left < right && top < bottom)
                        occupied.Add(Rectangle.FromLTRB((int)Math.Floor(left), (int)Math.Floor(top), (int)Math.Ceiling(right), (int)Math.Ceiling(bottom)));
                }
            }
            return true;
        }
        catch (ElementNotAvailableException) { return false; }
        catch (COMException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool TryAccessibleButtons(IntPtr window, Rectangle bounds, List<Rectangle> occupied)
    {
        object client;
        var iid = typeof(Accessibility.IAccessible).GUID;
        try
        {
            if (AccessibleObjectFromWindow(window, 0xFFFFFFFC, ref iid, out client) != 0) return false; // OBJID_CLIENT
            var parent = client as Accessibility.IAccessible;
            if (parent == null) return false;
            int count = parent.accChildCount;
            if (count == 0) return true;
            if (count < 0 || count > 2048) return false;
            int obtained;
            var children = new object[count];
            if (AccessibleChildren(parent, 0, count, children, out obtained) < 0 || obtained != count) return false;
            foreach (var child in children)
            {
                var accessible = child as Accessibility.IAccessible;
                bool full = accessible != null;
                if (!full && !(child is int)) return false;
                var target = full ? accessible : parent;
                var id = full ? 0 : child;
                var state = target.get_accState(id);
                if (state is int && ((int)state & 0x18000) != 0) continue; // Invisible or offscreen.
                int x, y, width, height;
                target.accLocation(out x, out y, out width, out height, id);
                if (width <= 0 || height <= 0) continue;
                var clipped = Rectangle.Intersect(bounds, new Rectangle(x, y, width, height));
                if (clipped.Width > 0 && clipped.Height > 0) occupied.Add(clipped);
            }
            return true;
        }
        catch (COMException) { return false; }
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

        public void ShowText(string text, Rectangle taskbar, int center, float scale, bool vertical)
        {
            Text = text;
            message.Text = text;
            int padding = (int)Math.Ceiling(7 * scale);
            message.Padding = new Padding(padding);
            message.Size = message.GetPreferredSize(new Size((int)(320 * scale), 0));
            message.Location = new Point(1, 1);
            ClientSize = new Size(message.Width + 2, message.Height + 2);
            var screen = Screen.FromRectangle(taskbar).Bounds;
            int x = vertical
                ? taskbar.Right + Width + padding <= screen.Right ? taskbar.Right + padding : taskbar.Left - Width - padding
                : center - Width / 2;
            int y = vertical ? center - Height / 2
                : taskbar.Top >= screen.Top + Height + padding ? taskbar.Top - Height - padding : taskbar.Bottom + padding;
            x = Math.Max(screen.Left, Math.Min(x, screen.Right - Width));
            y = Math.Max(screen.Top, Math.Min(y, screen.Bottom - Height));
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
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(IntPtr window, uint objectId, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out object accessible);
    [DllImport("oleacc.dll")] private static extern int AccessibleChildren(Accessibility.IAccessible accessible, int first, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2, ArraySubType = UnmanagedType.Struct)] object[] children, out int obtained);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out NativeRect rect, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref DibHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr targetDc, ref Point point, ref Size size,
        IntPtr sourceDc, ref Point source, uint key, ref Blend blend, uint flags);
}
