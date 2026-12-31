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
    private readonly Timer timer = new Timer { Interval = PollInterval };
    private readonly Timer hoverTimer = new Timer { Interval = 450 };
    private readonly DeviceTooltip tooltip = new DeviceTooltip();
    private Reading[] readings = new Reading[0];
    private Reading[] shownReadings = new Reading[0];
    private bool checking;
    private int checkId;
    private DateTime checkStarted;
    private int misses;
    // Під час анімацій панелі Explorer на мить віддає застарілі межі кнопок або не відповідає зовсім.
    // Тому віджет лишається на місці й перепитує частіше; зникає він лише тоді, коли невдача тримається довше.
    private const int ToleratedUnknown = 12; // близько 3 с без відповіді Explorer
    private const int ToleratedNoRoom = 5;   // близько 1,2 с без вільного місця
    private const int PollInterval = 800, RetryInterval = 250;
    // Explorer піднімає панель завдань над віджетом щоразу, коли на ній щось натискають.
    // Подія WinEvent повертає віджет нагору одразу, не чекаючи наступного опитування.
    private delegate void WinEventHandler(IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint thread, uint time);
    private readonly WinEventHandler shellEvent;
    private IntPtr shellHook, hookedTaskbar;
    // Панель завдань, у яку віджет вбудовано дочірнім вікном. Windows 11 під час показу швидких налаштувань
    // переводить панель у вищий системний шар, і жодне звичайне вікно, навіть «поверх усіх», над нею не лишається.
    // Дочірнє вікно малюється разом із панеллю в будь-якому шарі.
    private IntPtr host;
    // Не кожне підняття панелі дає подію, тому порядок вікон ще й перевіряється раз на кадр: це кілька викликів GetWindow.
    private readonly Timer orderTimer = new Timer { Interval = 15 };
    private const string NoRoom = "для віджета не вистачило місця";
    private static readonly HashSet<string> ReportedMisses = new HashSet<string>();
    private string lastContent;
    private Rectangle lastBounds;
    private float lastScale;
    private bool lastVertical;
    private int shownDevices, shownCells;
    private int hoverCell = -1;

    // Демо-режим працює поруч з основним екземпляром і стає лівіше від його віджета.
    public bool AvoidOtherWidgets;
    // Вікно віджета знищено ззовні разом із панеллю завдань; власник має створити новий віджет.
    public event EventHandler Lost;
    private const string WidgetTitle = "Заряд пристроїв · панель завдань";

    public TaskbarWidget(Action openDetails)
    {
        this.openDetails = openDetails;
        Text = WidgetTitle;
        AccessibleName = "Заряд пристроїв";
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleDefaultActionDescription = "Відкрити список пристроїв";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Cursor = Cursors.Hand;
        timer.Tick += delegate { UpdatePlacement(); };
        shellEvent = delegate { StayAboveTaskbar(); };
        orderTimer.Tick += delegate { StayAboveTaskbar(); };
        VisibleChanged += delegate { orderTimer.Enabled = Visible; };
        hoverTimer.Tick += delegate { ShowDeviceTooltip(); };
        VisibleChanged += OnHidden;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override AccessibleObject CreateAccessibilityInstance()
    {
        return new WidgetAccessibleObject(this);
    }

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
            (ContextMenuStrip != null && ContextMenuStrip.Visible))
        {
            tooltip.Hide();
            return;
        }
        int length = lastVertical ? lastBounds.Height : lastBounds.Width;
        int origin = lastVertical ? lastBounds.Top : lastBounds.Left;
        var center = origin + (int)((hoverCell + 0.5) * length / shownCells);
        var text = CellDescription(shownReadings, shownDevices, hoverCell);
        tooltip.ShowText(text, lastBounds, center, lastScale, lastVertical);
    }

    internal static string CellDescription(Reading[] snapshot, int shown, int cell)
    {
        if (cell < shown)
        {
            var reading = snapshot[cell];
            var lines = new List<string> { reading.Name, reading.ConnectionLabel, ChargeDescription(reading) };
            if (!reading.IsStale && reading.SampledAt.HasValue) lines.Add("Оновлено " + reading.SampleTime);
            return string.Join(Environment.NewLine, lines);
        }
        int hidden = snapshot.Length - shown;
        if (hidden <= 0) return "Відкрити список пристроїв";
        var preview = snapshot.Skip(shown).Take(5)
            .Select(reading => reading.Name + " · " + ChargeDescription(reading));
        return string.Join(Environment.NewLine, new[] { "Поза віджетом · " + hidden }.Concat(preview)
            .Concat(new[] { "Відкрити повний список" }));
    }

    private static string ChargeDescription(Reading reading)
    {
        var power = reading.Charging == true ? "Заряджається" : reading.UsbPowered ? "Живлення від кабелю" : null;
        var charge = reading.Level.HasValue ? reading.PercentText : power ?? DeviceRow.MissingChargeReason(reading);
        if (power != null && reading.Level.HasValue) charge += " · " + power;
        if (reading.IsStale)
            charge += " · Останнє вимірювання" + (reading.SampledAt.HasValue ? " " + reading.SampleTime : "");
        return charge;
    }

    private async void UpdatePlacement()
    {
        if (IsDisposed) return;
        // Коли Explorer завершується аварійно, Windows знищує вбудоване вікно без жодного повідомлення,
        // і WinForms далі вважає його живим. Тому існування вікна перевіряється явно.
        if (host != IntPtr.Zero && IsHandleCreated && !IsWindow(Handle))
        {
            ReportLost();
            return;
        }
        // Запит UI Automation до Explorer, який саме завершується, може не повернутися ніколи.
        // Завислу перевірку за десять секунд покидаємо, інакше віджет більше не оновиться.
        if (checking && (DateTime.UtcNow - checkStarted).TotalSeconds < 10) return;
        int id = ++checkId;
        checkStarted = DateTime.UtcNow;
        checking = true;
        try
        {
            var self = AvoidOtherWidgets && IsHandleCreated ? Handle : IntPtr.Zero;
            string miss = null;
            bool uncertain = false;
            var placement = await Task.Run(() => FindPlacement(self, out miss, out uncertain));
            if (IsDisposed || id != checkId) return;
            int tolerated = uncertain ? ToleratedUnknown : miss == NoRoom ? ToleratedNoRoom : 0;
            if (placement != null)
            {
                if (DrawAt(placement))
                {
                    misses = 0;
                    timer.Interval = PollInterval;
                    return;
                }
                miss = NoRoom;
                tolerated = ToleratedNoRoom;
                if (Visible && ReportedMisses.Count < 40 && ReportedMisses.Add(placement.Describe()))
                    AppLog.Write("Немає місця для віджета: " + placement.Describe());
            }
            if (Visible && ++misses <= tolerated)
            {
                timer.Interval = RetryInterval;
                if (ReportedMisses.Add("tolerated|" + miss)) AppLog.Write("Віджет лишено на місці: " + miss);
                return;
            }
            timer.Interval = PollInterval;
            HideBecause(miss);
        }
        catch (Exception error)
        {
            // Розташування залежить від внутрішньої будови панелі завдань, яка змінюється між збірками Windows.
            // Невідома помилка ховає віджет до наступної спроби, а доступ до застосунку дає значок в області сповіщень.
            AppLog.WriteOnce("Розташування віджета", error);
            if (!IsDisposed) Hide();
        }
        finally { if (id == checkId) checking = false; }
    }

    private void HideBecause(string reason)
    {
        if (Visible && reason != null && ReportedMisses.Add(reason)) AppLog.Write("Віджет сховано: " + reason);
        Hide();
    }

    private bool DrawAt(Placement placement)
    {
        float scale = placement.Scale;
        int maxLength = placement.End - placement.Start;
        int availableCells = (int)Math.Floor(maxLength / (31 * scale));
        if (availableCells < 1) return false;
        var snapshot = readings;
        int displayed = snapshot.Length <= availableCells ? snapshot.Length : availableCells - 1;
        int remaining = snapshot.Length - displayed;
        int cells = Math.Max(displayed + (remaining > 0 ? 1 : 0), 1);
        int length = Math.Min((int)Math.Ceiling(cells * 43 * scale), maxLength);
        var bounds = placement.Vertical
            ? new Rectangle(placement.Bar.Left, placement.End - length, placement.Bar.Width, length)
            : new Rectangle(placement.End - length, placement.Bar.Top, length, placement.Bar.Height);
        bool highContrast = SystemInformation.HighContrast;
        var ink = ForegroundColor(highContrast);
        var background = highContrast ? SystemColors.Window : Color.FromArgb(1, ink);
        var content = ink.ToArgb() + "/" + background.ToArgb() + "/" + remaining + "/" + string.Join("/", snapshot.Take(displayed)
            .Select(item => (int)item.Kind + ":" + item.PercentText + ":" + item.IsStale + ":" + item.Charging + ":" + item.UsbPowered));
        bool layoutChanged = bounds != lastBounds || scale != lastScale || placement.Vertical != lastVertical || cells != shownCells;
        if (!Visible || content != lastContent || layoutChanged)
        {
            using (var bitmap = Render(bounds.Size, scale, ink, background, cells, displayed, remaining, placement.Vertical, highContrast, snapshot))
                if (!Present(bitmap, bounds.Location, placement.Taskbar)) return false;
            if (layoutChanged) DismissTooltip();
            lastContent = content;
            lastBounds = bounds;
            lastScale = scale;
            lastVertical = placement.Vertical;
            shownDevices = displayed;
            shownCells = cells;
        }
        if (!ReferenceEquals(shownReadings, snapshot))
        {
            shownReadings = snapshot;
            if (tooltip.Visible) ShowDeviceTooltip();
        }
        if (!Visible) Show();
        WatchTaskbar(placement.Taskbar);
        StayAboveTaskbar();
        return true;
    }

    private bool Embed(IntPtr taskbar)
    {
        var handle = Handle;
        if (host == taskbar && GetParent(handle) == taskbar) return true;
        const int Style = -16, Child = 0x40000000, Popup = unchecked((int)0x80000000);
        int style = GetWindowLong(handle, Style);
        SetWindowLong(handle, Style, (style & ~Popup) | Child);
        if (SetParent(handle, taskbar) == IntPtr.Zero)
        {
            // Старіші збірки Windows не приймають чуже багатошарове вікно; тоді віджет лишається окремим вікном поверх панелі.
            SetWindowLong(handle, Style, style);
            if (ReportedMisses.Add("embed")) AppLog.Write("Віджет не вбудовано в панель завдань, код " + Marshal.GetLastWin32Error());
            host = IntPtr.Zero;
            return false;
        }
        host = taskbar;
        return true;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        // Перезапуск Explorer знищує панель разом із вбудованим віджетом; наступне опитування створить вікно заново.
        bool lost = host != IntPtr.Zero && !Disposing && !IsDisposed && !RecreatingHandle;
        host = IntPtr.Zero;
        lastContent = null;
        base.OnHandleDestroyed(e);
        if (lost) ReportLost();
    }

    private void ReportLost()
    {
        host = IntPtr.Zero;
        timer.Stop();
        orderTimer.Stop();
        var handler = Lost;
        if (handler != null) handler(this, EventArgs.Empty);
    }

    private void WatchTaskbar(IntPtr taskbar)
    {
        if (taskbar == hookedTaskbar) return;
        if (shellHook != IntPtr.Zero) UnhookWinEvent(shellHook);
        hookedTaskbar = taskbar;
        uint process;
        GetWindowThreadProcessId(taskbar, out process);
        // Від EVENT_SYSTEM_FOREGROUND до EVENT_OBJECT_FOCUS, лише від процесу панелі завдань, без впровадження в нього.
        shellHook = SetWinEventHook(0x0003, 0x8005, IntPtr.Zero, shellEvent, process, 0, 0);
    }

    private void StayAboveTaskbar()
    {
        if (IsDisposed || !Visible || !IsHandleCreated || hookedTaskbar == IntPtr.Zero) return;
        if (host != IntPtr.Zero)
        {
            // Серед дочірніх вікон панелі віджет має бути найвищим, інакше його закриє вміст панелі.
            for (var above = GetWindow(Handle, 3); above != IntPtr.Zero; above = GetWindow(above, 3))
                if (IsWindowVisible(above) && !IsWidget(above))
                {
                    SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0013); // HWND_TOP, NOACTIVATE, NOMOVE, NOSIZE
                    break;
                }
            return;
        }
        if (!SitsAbove(Handle, hookedTaskbar))
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013); // TOPMOST, NOACTIVATE, NOMOVE, NOSIZE
    }

    private static Bitmap Render(Size size, float scale, Color ink, Color background, int cells, int displayed, int remaining,
        bool vertical, bool highContrast, Reading[] snapshot)
    {
        var bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var pen = new Pen(ink, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var brush = new SolidBrush(ink))
        using (var powerBrush = new SolidBrush(PowerColor(ink, highContrast)))
        using (var mutedPen = (Pen)pen.Clone())
        using (var mutedBrush = new SolidBrush(Color.FromArgb(highContrast ? 255 : 184, ink)))
        using (var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var compactFont = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var format = StringFormat.GenericTypographic)
        {
            format.Alignment = StringAlignment.Center;
            format.LineAlignment = StringAlignment.Center;
            format.FormatFlags |= StringFormatFlags.NoWrap;
            mutedPen.Color = mutedBrush.Color;
            graphics.Clear(background); // An alpha of one keeps the transparent indicator clickable.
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
                    DrawValue(graphics, remaining == 0 ? "—" : "+" + remaining, font, compactFont, brush, format, left, top, column);
                    continue;
                }
                var reading = snapshot[index];
                bool showPower = reading.Charging == true || reading.UsbPowered;
                var iconPen = reading.IsStale ? mutedPen : pen;
                float center = left + column / 2 - (showPower || reading.IsStale ? 4 : 0);
                DrawGlyph(graphics, iconPen, reading.Kind, center, top);
                if (showPower)
                    DrawPowerGlyph(graphics, powerBrush, center + 8, top + 3, 0.82f, reading.Charging == true);
                if (reading.IsStale)
                {
                    if (showPower) graphics.DrawLine(iconPen, center + 8, top + 14.5f, center + 13.5f, top + 14.5f);
                    else DrawStaleGlyph(graphics, iconPen, center + 9.2f, top + 4.7f);
                }
                DrawValue(graphics, reading.PercentText, font, compactFont, reading.IsStale ? mutedBrush : brush,
                    format, left, top, column);
            }
        }
        return bitmap;
    }

    private static Color PowerColor(Color ink, bool highContrast)
    {
        if (highContrast) return ink;
        // Панель завдань має власну тему, незалежну від теми вікон застосунку.
        return ink.GetBrightness() > 0.5f ? Theme.Dark.Accent : Theme.Light.Accent;
    }

    private static void DrawValue(Graphics graphics, string value, Font font, Font compactFont, Brush brush,
        StringFormat format, float left, float top, float width)
    {
        var bounds = new RectangleF(left + 1, top + 17, width - 2, 14);
        var measured = graphics.MeasureString(value, font, PointF.Empty, format);
        graphics.DrawString(value, measured.Width <= bounds.Width ? font : compactFont, brush, bounds, format);
    }

    private static void DrawStaleGlyph(Graphics graphics, Pen pen, float left, float top)
    {
        graphics.DrawEllipse(pen, left, top, 6.5f, 6.5f);
        graphics.DrawLines(pen, new[] { new PointF(left + 3.25f, top + 1.7f), new PointF(left + 3.25f, top + 3.35f),
            new PointF(left + 4.6f, top + 3.35f) });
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

    private static Color ForegroundColor(bool highContrast)
    {
        if (highContrast) return SystemColors.WindowText;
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
        public List<Rectangle> Occupied;

        // Для журналу: межі вільного проміжку й найправіші елементи панелі, які його обмежують.
        public string Describe()
        {
            return "панель " + Bar + ", проміжок " + Start + "–" + End + ", елементи: " + string.Join(" ", Occupied
                .OrderByDescending(item => item.Right).Take(8).Select(item => item.Left + "–" + item.Right));
        }
    }

    // miss пояснює, чому місця не знайдено; uncertain означає, що Explorer не відповів і стан панелі невідомий.
    private static Placement FindPlacement(IntPtr self, out string miss, out bool uncertain)
    {
        uncertain = false;
        miss = "панель завдань недоступна";
        var taskbar = FindWindow("Shell_TrayWnd", null);
        Rectangle bar, notification;
        if (taskbar == IntPtr.Zero) { uncertain = true; return null; } // Explorer перезапускається.
        if (!IsWindowVisible(taskbar) || !TryBounds(taskbar, out bar)) return null;
        var tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (!IsWindowVisible(tray) || !TryBounds(tray, out notification)) { uncertain = true; miss = "область сповіщень недоступна"; return null; }

        var monitor = Screen.FromHandle(taskbar).Bounds;
        bool vertical = bar.Height > bar.Width;
        float scale = WindowsCompatibility.WindowDpi(taskbar) / 96f;
        var visible = Rectangle.Intersect(bar, monitor);
        int thickness = vertical ? bar.Width : bar.Height;
        miss = "панель завдань прихована або за межами екрана";
        if (thickness < 23 * scale || visible.Height < bar.Height - 2 || visible.Width < bar.Width - 2) return null;

        var foreground = GetForegroundWindow();
        NativeRect foregroundBounds;
        if (foreground != IntPtr.Zero && foreground != taskbar && !IsIconic(foreground) &&
            DwmGetWindowAttribute(foreground, 9, out foregroundBounds, Marshal.SizeOf(typeof(NativeRect))) == 0 &&
            foregroundBounds.Rectangle.Contains(monitor) && SitsAbove(foreground, taskbar))
        {
            miss = "повноекранне вікно";
            return null;
        }
        miss = "область сповіщень має несподіване розташування";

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
            miss = "не вдалося прочитати кнопки панелі завдань";
            if (!TryBounds(list, out listBounds)) { uncertain = true; return null; }
            var visibleList = Rectangle.Intersect(listBounds, bar);
            if (!TryClassicButtons(list, visibleList, occupied)) { uncertain = true; return null; }
            miss = NoRoom;
            AddSiblingBounds(taskbar, rebar, tray, occupied);
            AddSiblingBounds(rebar, band, IntPtr.Zero, occupied);
            AddSiblingBounds(band, list, IntPtr.Zero, occupied);
            if (!TryFindFreeRange(bar, end, vertical, occupied, margin,
                (int)Math.Ceiling(31 * scale), out start, out end)) return null;
        }
        else
        {
            miss = "вертикальна панель завдань без класичного списку";
            if (vertical) return null;
            miss = "не вдалося прочитати кнопки панелі завдань";
            uncertain = true;
            if (!TryModernButtons(taskbar, bar, end, occupied)) return null;
            // Натиснута кнопка області сповіщень на мить розширюється на піксель-два за межу TrayNotifyWnd.
            // Тому кнопкою застосунку вважаємо лише ту, чия середина лежить лівіше області сповіщень.
            var buttons = occupied.Where(button => button.Left + button.Width / 2 < end).ToList();
            if (buttons.Count == 0) return null;
            uncertain = false;
            start = buttons.Max(button => button.Right) + margin;
            end -= margin;
        }
        miss = null;
        if (self != IntPtr.Zero)
        {
            foreach (var other in OtherWidgets(taskbar, self))
            {
                Rectangle taken;
                if (TryBounds(other, out taken) && taken.IntersectsWith(bar))
                    end = Math.Min(end, AxisStart(taken, vertical) - margin);
            }
        }
        return new Placement { Taskbar = taskbar, Bar = bar, Start = start, End = end, Scale = scale, Vertical = vertical, Occupied = occupied };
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
            if (child != branch && child != tray && IsWindowVisible(child) && !IsWidget(child) && TryBounds(child, out bounds))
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

    private static bool TryModernButtons(IntPtr taskbar, Rectangle bar, int beforeTray, List<Rectangle> occupied)
    {
        // On current Windows 11 builds the shell's UI Automation tree starts at
        // the XAML input site instead of exposing descendants on Shell_TrayWnd.
        // See Microsoft PowerToys' tasklist_positions.cpp.
        var bridge = FindWindowEx(taskbar, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
        var input = bridge == IntPtr.Zero ? IntPtr.Zero :
            FindWindowEx(bridge, IntPtr.Zero, "Windows.UI.Input.InputSite.WindowClass", null);
        if (input != IntPtr.Zero && TryAutomationButtons(input, bar, false, occupied) &&
            occupied.Any(button => button.Left < beforeTray)) return true;
        occupied.Clear();
        return TryAutomationButtons(taskbar, bar, false, occupied);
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

    private static bool IsWidget(IntPtr window)
    {
        var title = new System.Text.StringBuilder(64);
        GetWindowText(window, title, title.Capacity);
        return title.ToString() == WidgetTitle;
    }

    // Віджети інших екземплярів: вбудовані в панель або, на старіших збірках, окремі вікна.
    private static IEnumerable<IntPtr> OtherWidgets(IntPtr taskbar, IntPtr self)
    {
        foreach (var parent in new[] { taskbar, IntPtr.Zero })
            for (var other = FindWindowEx(parent, IntPtr.Zero, null, WidgetTitle); other != IntPtr.Zero;
                other = FindWindowEx(parent, other, null, WidgetTitle))
                if (other != self && IsWindowVisible(other)) yield return other;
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

    private bool Present(Bitmap bitmap, Point target, IntPtr taskbar)
    {
        var size = bitmap.Size;
        bool embedded = Embed(taskbar);
        if (embedded)
        {
            // Дочірнє вікно розташовується в координатах панелі, а не екрана.
            var local = target;
            ScreenToClient(taskbar, ref local);
            SetWindowPos(Handle, IntPtr.Zero, local.X, local.Y, size.Width, size.Height, 0x0010); // HWND_TOP, NOACTIVATE
        }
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
            return embedded
                ? UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref source, 0, ref blend, 2)
                : UpdateLayeredWindow(Handle, IntPtr.Zero, ref target, ref size, dc, ref source, 0, ref blend, 2);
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
            if (shellHook != IntPtr.Zero) UnhookWinEvent(shellHook);
            shellHook = IntPtr.Zero;
            orderTimer.Dispose();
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

    private sealed class WidgetAccessibleObject : ControlAccessibleObject
    {
        private readonly TaskbarWidget widget;

        public WidgetAccessibleObject(TaskbarWidget widget) : base(widget) { this.widget = widget; }

        public override string Description
        {
            get
            {
                var snapshot = widget.shownReadings;
                return snapshot.Length == 0 ? "Відкрити список пристроїв" :
                    string.Join(Environment.NewLine, snapshot.Select(reading => reading.Name + " · " + ChargeDescription(reading)));
            }
        }

        public override void DoDefaultAction()
        {
            if (!widget.IsHandleCreated || widget.IsDisposed) return;
            try { widget.BeginInvoke(widget.openDetails); }
            catch (InvalidOperationException) { }
        }
    }

    private sealed class DeviceTooltip : Form
    {
        private readonly Label message = new Label
        {
            AutoSize = false, Font = SystemFonts.MessageBoxFont, UseMnemonic = false
        };

        public DeviceTooltip()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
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
            bool contrast = SystemInformation.HighContrast;
            BackColor = contrast ? SystemColors.InfoText : WidgetMenuRenderer.Border;
            message.ForeColor = contrast ? SystemColors.InfoText : WidgetMenuRenderer.Text;
            message.BackColor = contrast ? SystemColors.Info : WidgetMenuRenderer.Surface;
            int padding = (int)Math.Ceiling(8 * scale);
            int edge = Math.Max(1, (int)Math.Round(scale));
            message.Padding = new Padding(padding + edge, padding, padding + edge, padding);
            message.Size = message.GetPreferredSize(new Size((int)(320 * scale), 0));
            message.Location = new Point(edge, edge);
            ClientSize = new Size(message.Width + 2 * edge, message.Height + 2 * edge);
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
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventHandler handler, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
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
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr targetDc, IntPtr point, ref Size size,
        IntPtr sourceDc, ref Point source, uint key, ref Blend blend, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int capacity);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr targetDc, ref Point point, ref Size size,
        IntPtr sourceDc, ref Point source, uint key, ref Blend blend, uint flags);
}
