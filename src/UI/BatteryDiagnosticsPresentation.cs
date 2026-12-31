using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

enum DiagnosticTone { Neutral, Good, Attention }

sealed class DiagnosticItem
{
    public readonly string Name, Summary, State;
    public readonly DiagnosticTone Tone;
    public readonly bool CanCheckReceiver;

    public DiagnosticItem(string name, string summary, string state, DiagnosticTone tone = DiagnosticTone.Neutral, bool canCheckReceiver = false)
    {
        Name = name;
        Summary = summary;
        State = state;
        Tone = tone;
        CanCheckReceiver = canCheckReceiver;
    }
}

sealed class DiagnosticPage
{
    public readonly string Title, Summary, Guidance;
    public readonly DiagnosticTone Tone;
    public readonly IList<DiagnosticItem> Items;
    public readonly IList<string> Report;

    public DiagnosticPage(string title, string summary, string guidance, DiagnosticTone tone,
        IList<DiagnosticItem> items = null, IList<string> report = null)
    {
        Title = title;
        Summary = summary;
        Guidance = guidance;
        Tone = tone;
        Items = items ?? new DiagnosticItem[0];
        Report = report;
    }
}

static class BatteryDiagnosticsPresentation
{
    private const string Divider = " · ";
    internal const string G321ReceiverCountLabel = "USB‑приймачі G321 у Windows";
    internal const string G321InterfaceCountLabel = "Знайдено HID‑колекцій приймача";
    internal const string G321HidErrorPrefix = "Не вдалося відкрити список HID у Windows";
    internal const string G321ChargePhrase = "передав заряд";
    internal const string G321AcceptedPhrase = "прийняв запит";
    private static readonly Regex G321Percent = new Regex(Regex.Escape(G321ChargePhrase) + @"\s+((?:100|\d{1,2})\s*%)", RegexOptions.CultureInvariant);

    public static DiagnosticPage Overview(IList<Reading> devices)
    {
        var items = devices.Select(device => new DiagnosticItem(device.Name, device.ConnectionLabel,
            device.Level.HasValue ? (device.IsStale ? "Було " : "") + device.PercentText : "Заряд невідомий",
            device.Level.HasValue && !device.IsStale ? DiagnosticTone.Good : DiagnosticTone.Attention,
            IsG321Receiver(device.ProductCode))).ToList();
        var report = devices.Select(device =>
        {
            var parts = new List<string> { device.Name, device.Connection };
            if (device.ProductCode != null) parts.Add("VID:PID " + device.ProductCode);
            if (device.Level.HasValue) parts.Add(device.PercentText);
            if (device.IsStale && device.SampledAt.HasValue) parts.Add("Останнє вимірювання " + device.SampleTime);
            if (device.Charging == true) parts.Add("Заряджається");
            if (device.UsbPowered) parts.Add("Живлення від USB");
            if ((!device.Level.HasValue || device.IsStale) && !string.IsNullOrWhiteSpace(device.Status)) parts.Add(device.Status);
            return string.Join(Divider, parts);
        }).ToList();
        return OverviewPage(items, report);
    }

    private static DiagnosticPage OverviewPage(IList<DiagnosticItem> items, IList<string> report)
    {
        if (items.Count == 0)
            return new DiagnosticPage("Пристрої поки не знайдено", "",
                "Увімкніть пристрої й натисніть «Оновити». Приймачі можна знайти у вкладці «USB‑пристрої».",
                DiagnosticTone.Attention, items, EmptyReport(report, "Пристрої не знайдено."));

        int ready = items.Count(item => item.Tone == DiagnosticTone.Good);
        string title = ready == 0 ? "Заряд поки невідомий" : "Заряд відомий для " + ready + " із " + items.Count;
        return new DiagnosticPage(title, "",
            ready < items.Count ? "Увімкніть пристрої й оновіть показання." : "",
            ready < items.Count ? DiagnosticTone.Attention : DiagnosticTone.Good, items, report);
    }

    public static DiagnosticPage Usb(IList<string> report)
    {
        var items = report.Select(line =>
        {
            var split = line.IndexOf(Divider, StringComparison.Ordinal);
            var name = split < 0 ? line : line.Substring(split + Divider.Length);
            bool headsetReceiver = split >= 0 && IsG321Receiver(line.Substring(0, split));
            return new DiagnosticItem(name, headsetReceiver ? "Приймач Logitech G321" : "", "", canCheckReceiver: headsetReceiver);
        }).ToList();
        return new DiagnosticPage(items.Count == 0 ? "USB‑пристрої не знайдено" : "USB‑пристрої у Windows", "",
            "Якщо приймача немає у списку, підключіть його до іншого USB‑порту й натисніть «Оновити».",
            items.Count == 0 ? DiagnosticTone.Attention : DiagnosticTone.Good, items, EmptyReport(report, "USB‑пристрої не знайдено."));
    }

    private static bool IsG321Receiver(string productCode)
    {
        return string.Equals(productCode, Native.G321Product, StringComparison.OrdinalIgnoreCase);
    }

    public static DiagnosticPage G321(IList<string> report)
    {
        int? receivers = Count(report, G321ReceiverCountLabel), interfaces = Count(report, G321InterfaceCountLabel);
        bool receiverFound = receivers > 0 || interfaces > 0;
        var sample = G321Percent.Match(string.Join(Environment.NewLine, report));
        if (sample.Success)
            return new DiagnosticPage("Отримано дані про заряд гарнітури", receivers > 1 ?
                "Один із приймачів Logitech G321 повідомив рівень заряду " + sample.Groups[1].Value + "." :
                "Logitech G321 повідомила рівень заряду " + sample.Groups[1].Value + " через USB‑приймач.", "",
                DiagnosticTone.Good, new[] { new DiagnosticItem("USB‑приймач LIGHTSPEED", "", "Знайдено", DiagnosticTone.Good),
                    new DiagnosticItem("Гарнітура", "", "Є відповідь", DiagnosticTone.Good) }, report);

        if (receiverFound)
        {
            bool readable = report.Any(line => line.IndexOf(G321AcceptedPhrase, StringComparison.Ordinal) >= 0);
            return new DiagnosticPage("Приймач знайдено, заряд поки невідомий",
                readable ? "Запит до приймача надіслано. Гарнітура поки не повідомила рівень заряду." :
                    "Windows розпізнала приймач. Отримати показання гарнітури не вдалося.",
                "Увімкніть G321, перемкніть її в режим LIGHTSPEED і натисніть «Повторити».", DiagnosticTone.Attention,
                new[] { new DiagnosticItem("USB‑приймач LIGHTSPEED", "", "Знайдено", DiagnosticTone.Good),
                    new DiagnosticItem("Показання гарнітури", "", "Недоступні", DiagnosticTone.Attention) }, report);
        }

        if (receivers == 0 && interfaces == 0 && !report.Any(line => line.StartsWith(G321HidErrorPrefix, StringComparison.Ordinal)))
            return new DiagnosticPage("USB‑приймач Logitech G321 не знайдено",
                "", "Підключіть приймач LIGHTSPEED і натисніть «Повторити». Для Bluetooth поверніться на вкладку «Стан».",
                DiagnosticTone.Attention, report: report);

        return Failed("Перевірка Logitech G321 поки недоступна", report);
    }

    public static DiagnosticPage Failed(string title, IList<string> report)
    {
        return new DiagnosticPage(title, "", "Запустіть перевірку ще раз.", DiagnosticTone.Attention, report: report);
    }

    private static int? Count(IEnumerable<string> lines, string label)
    {
        var prefix = label + Divider;
        var line = lines.FirstOrDefault(item => item.StartsWith(prefix, StringComparison.Ordinal));
        int count;
        return line != null && int.TryParse(line.Substring(prefix.Length), out count) ? count : (int?)null;
    }

    private static IList<string> EmptyReport(IList<string> report, string empty)
    {
        return report.Count == 0 ? new[] { empty } : report;
    }
}
