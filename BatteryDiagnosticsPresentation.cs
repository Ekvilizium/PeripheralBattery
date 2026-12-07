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
    private static readonly Regex G321Percent = new Regex(@"передал заряд\s+((?:100|\d{1,2})\s*%)", RegexOptions.CultureInvariant);

    public static DiagnosticPage Overview(IList<Reading> devices)
    {
        var items = devices.Select(device => new DiagnosticItem(device.Name, device.ConnectionLabel,
            device.Level.HasValue ? (device.IsStale ? "Было " : "") + device.PercentText : "Заряд неизвестен",
            device.Level.HasValue && !device.IsStale ? DiagnosticTone.Good : DiagnosticTone.Attention,
            IsG321Receiver(device.ProductCode))).ToList();
        var report = devices.Select(device =>
        {
            var parts = new List<string> { device.Name, device.Connection };
            if (device.ProductCode != null) parts.Add("VID:PID " + device.ProductCode);
            if (device.Level.HasValue) parts.Add(device.PercentText);
            if (device.IsStale && device.SampledAt.HasValue) parts.Add("Последний замер " + device.SampleTime);
            if (device.Charging == true) parts.Add("Заряжается");
            if (device.UsbPowered) parts.Add("Питание от USB");
            if ((!device.Level.HasValue || device.IsStale) && !string.IsNullOrWhiteSpace(device.Status)) parts.Add(device.Status);
            return string.Join(Divider, parts);
        }).ToList();
        return OverviewPage(items, report);
    }

    private static DiagnosticPage OverviewPage(IList<DiagnosticItem> items, IList<string> report)
    {
        if (items.Count == 0)
            return new DiagnosticPage("Устройства пока не найдены", "",
                "Включите периферию и нажмите «Обновить». Приёмники можно найти в разделе «USB-устройства».",
                DiagnosticTone.Attention, items, EmptyReport(report, "Устройства не найдены."));

        int ready = items.Count(item => item.Tone == DiagnosticTone.Good);
        string title = ready == 0 ? "Заряд пока неизвестен" : "Заряд получен для " + ready + " из " + items.Count;
        return new DiagnosticPage(title, "",
            ready < items.Count ? "Включите устройства и обновите показания." : "",
            ready < items.Count ? DiagnosticTone.Attention : DiagnosticTone.Good, items, report);
    }

    public static DiagnosticPage Usb(IList<string> report)
    {
        var items = report.Select(line =>
        {
            var split = line.IndexOf(Divider, StringComparison.Ordinal);
            var name = split < 0 ? line : line.Substring(split + Divider.Length);
            bool headsetReceiver = split >= 0 && IsG321Receiver(line.Substring(0, split));
            return new DiagnosticItem(name, headsetReceiver ? "Приёмник Logitech G321" : "", "", canCheckReceiver: headsetReceiver);
        }).ToList();
        return new DiagnosticPage(items.Count == 0 ? "USB-устройства не обнаружены" : "USB-устройства в Windows", "",
            "Если приёмника нет в списке, подключите его к другому USB-порту и нажмите «Обновить».",
            items.Count == 0 ? DiagnosticTone.Attention : DiagnosticTone.Good, items, EmptyReport(report, "USB-устройства не найдены."));
    }

    private static bool IsG321Receiver(string productCode)
    {
        return string.Equals(productCode, Native.G321Product, StringComparison.OrdinalIgnoreCase);
    }

    public static DiagnosticPage G321(IList<string> report)
    {
        int? receivers = Count(report, "USB‑приёмников G321 в Windows"), interfaces = Count(report, "Найдено HID‑коллекций приёмника");
        bool receiverFound = receivers > 0 || interfaces > 0;
        var sample = G321Percent.Match(string.Join(Environment.NewLine, report));
        if (sample.Success)
            return new DiagnosticPage("Заряд гарнитуры получен", receivers > 1 ?
                "Один из приёмников Logitech G321 передал заряд " + sample.Groups[1].Value + "." :
                "Logitech G321 передала " + sample.Groups[1].Value + " через USB-приёмник.", "",
                DiagnosticTone.Good, new[] { new DiagnosticItem("USB-приёмник LIGHTSPEED", "", "Найден", DiagnosticTone.Good),
                    new DiagnosticItem("Гарнитура", "", "Есть ответ", DiagnosticTone.Good) }, report);

        if (receiverFound)
        {
            bool readable = report.Any(line => line.IndexOf("принял запрос", StringComparison.Ordinal) >= 0);
            return new DiagnosticPage("Приёмник найден, заряд пока неизвестен",
                readable ? "Запрос к приёмнику отправлен. Гарнитура пока не передала заряд." :
                    "Windows видит приёмник. Получить показания гарнитуры не удалось.",
                "Включите G321, переключите её в режим LIGHTSPEED и нажмите «Повторить».", DiagnosticTone.Attention,
                new[] { new DiagnosticItem("USB-приёмник LIGHTSPEED", "", "Найден", DiagnosticTone.Good),
                    new DiagnosticItem("Показания гарнитуры", "", "Недоступны", DiagnosticTone.Attention) }, report);
        }

        if (receivers == 0 && interfaces == 0 && !report.Any(line => line.StartsWith("Windows не открыла список HID", StringComparison.Ordinal)))
            return new DiagnosticPage("USB-приёмник Logitech G321 не найден",
                "", "Подключите приёмник LIGHTSPEED и нажмите «Повторить». Для Bluetooth вернитесь в раздел «Состояние».",
                DiagnosticTone.Attention, report: report);

        return Failed("Проверка Logitech G321 пока недоступна", report);
    }

    public static DiagnosticPage Failed(string title, IList<string> report)
    {
        return new DiagnosticPage(title, "", "Запустите проверку ещё раз.", DiagnosticTone.Attention, report: report);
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
