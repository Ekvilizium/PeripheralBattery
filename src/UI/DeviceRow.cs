using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Дочірній елемент просить намалювати під собою те саме тло, що й у батьківського: так перемикач лежить на шкалі заряду.
interface IBackdrop
{
    void PaintBackdrop(Graphics graphics, Control child);
}

// Рядок пристрою. Сам рядок є шкалою: зафарбована частина показує заряд, праворуч стоїть число.
// Натискання відкриває налаштування пристрою, перемикач керує показом на панелі завдань.
sealed class DeviceRow : Control, IBackdrop
{
    private readonly DashboardSwitch show;
    private readonly DashboardMotion fill, hover;
    private readonly Font nameFont, detailFont, numberFont;
    private readonly Action<string> editDevice;
    private Reading reading;
    private bool low, updating;

    internal string DeviceId { get; private set; }

    public DeviceRow(Reading reading, int dpi, int height, int gap, Font nameFont, Font detailFont, Font numberFont,
        Action<string, bool> setVisible, Action<string> editDevice)
    {
        this.reading = reading;
        this.nameFont = nameFont;
        this.detailFont = detailFont;
        this.numberFont = numberFont;
        this.editDevice = editDevice;
        DeviceId = reading.Id;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.ListItem;
        AccessibleDefaultActionDescription = "Налаштувати пристрій";
        Height = (height * dpi + 48) / 96;
        Margin = new Padding(0, 0, 0, (gap * dpi + 48) / 96);
        fill = new DashboardMotion(this, 0, delegate { Invalidate(true); });
        hover = new DashboardMotion(this, 0, delegate { Invalidate(true); }); // Перемикач малює те саме тло, що й рядок.
        show = new DashboardSwitch { TabIndex = 0 };
        show.CheckedChanged += delegate { if (!updating) setVisible(DeviceId, show.Checked); };
        Controls.Add(show);
    }

    private float Dpi { get { return DeviceDpi / 96f; } }
    private int Px(float value) { return (int)Math.Round(value * Dpi); }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (show == null) return; // Розмір задається в конструкторі до створення перемикача.
        show.Bounds = new Rectangle(Width - Px(76), (Height - Px(28)) / 2, Px(44), Px(28));
    }

    public void SetReading(Reading value, string originalName, bool isLow, bool visible, bool animate, ToolTip tips)
    {
        reading = value;
        low = isLow;
        AccessibleName = value.Name;
        AccessibleDescription = value.ConnectionLabel + ", " + ChargeText(value);
        fill.MoveTo(value.Level.HasValue ? value.Level.Value / 100f : 0, 340, animate && !value.IsStale);
        var name = originalName == value.Name ? value.Name : value.Name + " (" + originalName + ")";
        tips.SetToolTip(this, name + Environment.NewLine + value.ConnectionLabel + Environment.NewLine + ChargeText(value) +
            Environment.NewLine + "Натисніть, щоб змінити назву й нагадування");
        tips.SetToolTip(show, "Показувати заряд цього пристрою на панелі завдань");
        show.AccessibleName = "Показувати на панелі завдань «" + value.Name + "»";
        updating = true;
        try { show.Checked = visible; }
        finally { updating = false; }
        Invalidate(true);
    }

    // Під час відкриття вікна шкали ростуть від нуля одна за одною, а числа дораховуються разом із ними.
    public void PlayEntrance(int delayMilliseconds)
    {
        if (reading.Level.HasValue) fill.Play(0, reading.Level.Value / 100f, 520, delayMilliseconds);
    }

    private static string ChargeText(Reading value)
    {
        if (!value.Level.HasValue)
            return value.Charging == true ? "Заряджається" : value.UsbPowered ? "Живлення від кабелю" : MissingChargeReason(value);
        var text = "Заряд " + value.PercentText;
        if (value.IsStale) text += ", останнє значення" + (value.SampledAt.HasValue ? " " + value.SampleTime : "");
        else if (value.Charging == true) text += ", заряджається";
        else if (value.UsbPowered) text += ", живлення від кабелю";
        else if (value.Approximate) text += ", приблизно";
        return text;
    }

    // Джерело даних зазвичай знає причину: гарнітуру від’єднано, приймач недоступний, пристрій спить.
    internal static string MissingChargeReason(Reading value)
    {
        return string.IsNullOrWhiteSpace(value.Status) ? "Немає даних" : value.Status.Trim().TrimEnd('.');
    }

    // Другий рядок називає стан, що потребує уваги. У звичайному стані там спосіб підключення.
    internal static string DetailText(Reading value, bool isLow)
    {
        if (!value.Level.HasValue)
            return value.Charging == true ? "Заряджається" : value.UsbPowered ? "Живлення від кабелю" : MissingChargeReason(value);
        if (value.IsStale) return "Останнє значення" + (value.SampledAt.HasValue ? " о " + value.SampledAt.Value.ToLocalTime().ToString("HH:mm") : "");
        return isLow ? "Низький заряд" : value.ConnectionLabel;
    }

    private Color Tone
    {
        get
        {
            if (reading.IsStale || !reading.Level.HasValue) return WidgetMenuRenderer.Muted;
            if (reading.Charging == true) return WidgetMenuRenderer.Charging;
            return low ? WidgetMenuRenderer.Warning : WidgetMenuRenderer.Accent;
        }
    }

    public void PaintBackdrop(Graphics graphics, Control child)
    {
        var state = graphics.Save();
        graphics.TranslateTransform(-child.Left, -child.Top);
        PaintSurface(graphics);
        graphics.Restore(state);
    }

    private void PaintSurface(Graphics g)
    {
        bool contrast = SystemInformation.HighContrast;
        g.Clear(Parent == null ? BackColor : Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var surface = contrast ? SystemColors.Window :
            WidgetMenuRenderer.Blend(WidgetMenuRenderer.Surface, WidgetMenuRenderer.Selection, hover.Value * 0.55f);
        using (var shape = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8 * Dpi))
        {
            using (var brush = new SolidBrush(surface)) g.FillPath(brush, shape);
            float width = Width * fill.Value;
            if (!contrast && reading.Level.HasValue && width > 0.5f)
            {
                var clip = g.Clip;
                g.SetClip(shape, CombineMode.Intersect);
                using (var tint = new SolidBrush(WidgetMenuRenderer.Blend(surface, Tone, 0.15f)))
                    g.FillRectangle(tint, 0, 0, width, Height);
                float line = 3 * Dpi;
                if (reading.IsStale)
                    using (var hatch = new HatchBrush(HatchStyle.LightDownwardDiagonal, Tone, surface))
                        g.FillRectangle(hatch, 0, Height - line, width, line);
                else
                    using (var solid = new SolidBrush(Tone)) g.FillRectangle(solid, 0, Height - line, width, line);
                g.Clip = clip;
            }
            var edge = contrast ? SystemColors.WindowText : Focused && ShowFocusCues ? WidgetMenuRenderer.Accent :
                WidgetMenuRenderer.Blend(WidgetMenuRenderer.Border, WidgetMenuRenderer.Muted, hover.Value * 0.5f);
            using (var pen = new Pen(edge)) g.DrawPath(pen, shape);
        }
        g.PixelOffsetMode = PixelOffsetMode.Default;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool contrast = SystemInformation.HighContrast;
        var primary = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Text;
        var muted = contrast ? SystemColors.WindowText : WidgetMenuRenderer.Muted;
        bool known = reading.Level.HasValue;
        bool quiet = reading.IsStale || !known;
        PaintSurface(g);

        float s = Dpi;
        var state = g.Save();
        g.TranslateTransform(Px(16) + 10 * s, (Height - 20 * s) / 2f);
        g.ScaleTransform(1.25f * s, 1.25f * s);
        using (var stroke = new Pen(quiet ? muted : primary, 1.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            TaskbarWidget.DrawGlyph(g, stroke, reading.Kind, 0, 0);
        g.Restore(state);

        // Шеврон показує, що рядок відкриває налаштування.
        float chevronX = Width - Px(18), middle = Height / 2f;
        using (var pen = new Pen(muted, 1.3f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(chevronX - 2.5f * s, middle - 4.5f * s), new PointF(chevronX + 2 * s, middle),
                new PointF(chevronX - 2.5f * s, middle + 4.5f * s) });

        int right = show.Left - Px(14);
        const TextFormatFlags plain = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        if (known)
        {
            // Число дораховується разом зі шкалою й зупиняється точно на значенні пристрою.
            int level = reading.Level.Value;
            int shown = fill.Value * 100 >= level - 0.5f ? level : (int)Math.Round(fill.Value * 100);
            string number = (reading.Approximate ? "≈" : "") + shown;
            var numberSize = TextRenderer.MeasureText(g, number, numberFont, Size.Empty, plain);
            var unitSize = TextRenderer.MeasureText(g, "%", nameFont, Size.Empty, plain);
            int numberLeft = right - unitSize.Width - Px(2) - numberSize.Width;
            int top = (Height - numberSize.Height) / 2;
            var ink = quiet ? muted : low && reading.Charging != true ? (contrast ? primary : WidgetMenuRenderer.Warning) : primary;
            TextRenderer.DrawText(g, number, numberFont, new Point(numberLeft, top), ink, plain);
            TextRenderer.DrawText(g, "%", nameFont, new Point(right - unitSize.Width, top + numberSize.Height - unitSize.Height - Px(4)), muted, plain);
            right = numberLeft - Px(8);
            if (reading.Charging == true || reading.UsbPowered)
            {
                using (var brush = new SolidBrush(contrast ? primary : reading.Charging == true ? WidgetMenuRenderer.Charging : muted))
                    TaskbarWidget.DrawPowerGlyph(g, brush, right - 9 * s, middle - 7 * s, 1.15f * s, reading.Charging == true);
                right -= Px(18);
            }
        }

        int left = Px(52);
        var text = new Rectangle(left, 0, Math.Max(1, right - left), Height);
        int nameHeight = TextRenderer.MeasureText(g, "Ag", nameFont, Size.Empty, plain).Height;
        int detailHeight = TextRenderer.MeasureText(g, "Ag", detailFont, Size.Empty, plain).Height;
        int block = nameHeight + Px(3) + detailHeight;
        int y = (Height - block) / 2 - Px(1);
        TextRenderer.DrawText(g, reading.Name, nameFont, new Rectangle(text.Left, y, text.Width, nameHeight), primary,
            plain | TextFormatFlags.EndEllipsis);
        var detailInk = contrast ? primary : low && known && !reading.IsStale && reading.Charging != true ? WidgetMenuRenderer.Warning : muted;
        TextRenderer.DrawText(g, DetailText(reading, low), detailFont,
            new Rectangle(text.Left, y + nameHeight + Px(3), text.Width, detailHeight), detailInk, plain | TextFormatFlags.EndEllipsis);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover.MoveTo(1, 120); }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        // Перехід курсора на перемикач теж викликає цю подію, хоча курсор лишився в рядку.
        if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) hover.MoveTo(0, 160);
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        editDevice(DeviceId);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Space) return;
        e.Handled = true;
        editDevice(DeviceId);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

// Заповнювач на час першого опитування: має форму майбутніх рядків, тож список не стрибає, коли приходять дані.
sealed class DeviceRowsSkeleton : Control
{
    private readonly int rowHeight, gap;

    public DeviceRowsSkeleton(int rows, int rowHeight, int gap)
    {
        this.rowHeight = rowHeight;
        this.gap = gap;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Height = rows * (rowHeight + gap) - gap;
        Margin = Padding.Empty;
        AccessibleName = "Шукаємо пристрої";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        bool contrast = SystemInformation.HighContrast;
        g.Clear(Parent == null ? BackColor : Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var surface = contrast ? SystemColors.Window : WidgetMenuRenderer.Surface;
        var bar = contrast ? SystemColors.GrayText : WidgetMenuRenderer.Blend(WidgetMenuRenderer.Surface, WidgetMenuRenderer.Muted, 0.22f);
        for (int top = 0; top + rowHeight <= Height; top += rowHeight + gap)
        {
            using (var shape = WidgetMenuRenderer.Rounded(new RectangleF(0.5f, top + 0.5f, Width - 1, rowHeight - 1), 8 * s))
            using (var brush = new SolidBrush(surface))
            using (var pen = new Pen(contrast ? SystemColors.WindowText : WidgetMenuRenderer.Border))
            {
                g.FillPath(brush, shape);
                g.DrawPath(pen, shape);
            }
            using (var brush = new SolidBrush(bar))
            {
                float middle = top + rowHeight / 2f;
                using (var icon = WidgetMenuRenderer.Rounded(new RectangleF(16 * s, middle - 10 * s, 20 * s, 20 * s), 5 * s)) g.FillPath(brush, icon);
                using (var name = WidgetMenuRenderer.Rounded(new RectangleF(52 * s, middle - 12 * s, 150 * s, 10 * s), 4 * s)) g.FillPath(brush, name);
                using (var detail = WidgetMenuRenderer.Rounded(new RectangleF(52 * s, middle + 5 * s, 86 * s, 8 * s), 4 * s)) g.FillPath(brush, detail);
                using (var number = WidgetMenuRenderer.Rounded(new RectangleF(Width - 150 * s, middle - 10 * s, 52 * s, 20 * s), 5 * s)) g.FillPath(brush, number);
            }
        }
    }
}
