using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class TestData
{
    public static Reading Mouse(int? level, string id = "mouse", bool? charging = null, bool usbPowered = false)
    {
        return new Reading("Миша", "USB · 2,4 ГГц", level, kind: DeviceKind.Mouse, id: id, charging: charging, usbPowered: usbPowered);
    }

    public static string TempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "PeripheralBattery.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}

static class WidgetSettingsTests
{
    private static WidgetSettings Fresh()
    {
        return new WidgetSettings(Path.Combine(TestData.TempFolder(), "settings.xml"));
    }

    public static void DefaultThresholdDependsOnDeviceKind()
    {
        var settings = Fresh();
        Check.Equal(15, settings.ThresholdFor(TestData.Mouse(50)));
        Check.Equal(25, settings.ThresholdFor(new Reading("Г", "Bluetooth", 50, kind: DeviceKind.Headphones)));
        Check.Equal(20, settings.ThresholdFor(new Reading("К", "Bluetooth", 50, kind: DeviceKind.Keyboard)));
        Check.Equal(0, settings.ThresholdFor(new Reading("Г", "Bluetooth", 50, kind: DeviceKind.Gamepad)));
    }

    public static void SavedSettingsSurviveReload()
    {
        var file = Path.Combine(TestData.TempFolder(), "settings.xml");
        var settings = new WidgetSettings(file);
        var mouse = TestData.Mouse(50);
        settings.OnlyWithCharge = true;
        settings.SetEnabled("hidden-device", false);
        settings.SetAlias("mouse", "  Ігрова\tмиша ");
        settings.SetThreshold(mouse, 30);
        settings.SetOrder(new[] { "b", "a" });
        settings.Save();

        var loaded = new WidgetSettings(file);
        Check.True(loaded.OnlyWithCharge);
        Check.False(loaded.IsEnabled("hidden-device"));
        Check.True(loaded.IsEnabled("mouse"));
        Check.Equal("Ігровамиша", loaded.AliasFor("mouse"), "control characters are dropped");
        Check.Equal(30, loaded.ThresholdFor(mouse));
        Check.Sequence(new[] { "b", "a" }, loaded.InDisplayOrder(new[] { TestData.Mouse(1, "a"), TestData.Mouse(1, "b") }).Select(r => r.Id));
        Check.False(File.Exists(file + ".tmp"), "temporary file is removed");
    }

    public static void DamagedFileFallsBackToDefaults()
    {
        var file = Path.Combine(TestData.TempFolder(), "settings.xml");
        File.WriteAllText(file, "<batteryWidget><hidden>x</hidd");
        var settings = new WidgetSettings(file);
        Check.True(settings.IsEnabled("x"));
        settings.Save();
        Check.True(new WidgetSettings(file).IsEnabled("x"));
    }

    public static void ReorderKeepsDisconnectedDevicesInPlace()
    {
        var settings = Fresh();
        settings.SetOrder(new[] { "a", "offline", "b" });
        settings.SetOrder(new[] { "b", "a" }); // The editor only lists connected devices.
        var all = new[] { "a", "b", "offline" }.Select(id => TestData.Mouse(1, id));
        Check.Sequence(new[] { "b", "offline", "a" }, settings.InDisplayOrder(all).Select(r => r.Id));
    }

    public static void UnknownDevicesGoLast()
    {
        var settings = Fresh();
        settings.SetOrder(new[] { "known" });
        Check.Sequence(new[] { "known", "new" },
            settings.InDisplayOrder(new[] { TestData.Mouse(1, "new"), TestData.Mouse(1, "known") }).Select(r => r.Id));
    }

    public static void LowChargeAlertsOncePerDischarge()
    {
        var settings = Fresh();
        bool changed;
        Check.False(settings.ObserveLowCharge(TestData.Mouse(16), out changed), "above threshold");
        Check.True(settings.ObserveLowCharge(TestData.Mouse(15), out changed), "at threshold");
        Check.True(changed);
        Check.False(settings.ObserveLowCharge(TestData.Mouse(9), out changed), "already alerted");
        Check.False(settings.ObserveLowCharge(TestData.Mouse(18), out changed), "inside hysteresis band");
        Check.False(settings.ObserveLowCharge(TestData.Mouse(14), out changed), "still the same discharge");
        Check.False(settings.ObserveLowCharge(TestData.Mouse(20), out changed), "recharged past threshold + 5");
        Check.True(changed, "alert state is cleared");
        Check.True(settings.ObserveLowCharge(TestData.Mouse(15), out changed), "next discharge alerts again");
    }

    public static void NoAlertWhileChargingOrStale()
    {
        var settings = Fresh();
        bool changed;
        Check.False(settings.ObserveLowCharge(TestData.Mouse(5, charging: true), out changed));
        Check.False(settings.ObserveLowCharge(TestData.Mouse(5, usbPowered: true), out changed));
        Check.False(settings.ObserveLowCharge(TestData.Mouse(5).WithSample(5, DateTimeOffset.Now, true), out changed));
        Check.False(settings.ObserveLowCharge(TestData.Mouse(null), out changed));
    }

    public static void ChangingThresholdRearmsAlert()
    {
        var settings = Fresh();
        bool changed;
        var mouse = TestData.Mouse(15);
        Check.True(settings.ObserveLowCharge(mouse, out changed));
        settings.SetThreshold(mouse, 40);
        Check.True(settings.ObserveLowCharge(mouse, out changed));
        settings.SetThreshold(mouse, 0);
        Check.False(settings.ObserveLowCharge(TestData.Mouse(1), out changed), "zero disables the reminder");
    }
}

static class ReadingTests
{
    public static void PercentText()
    {
        Check.Equal("82%", TestData.Mouse(82).PercentText);
        Check.Equal("—", TestData.Mouse(null).PercentText);
        Check.Equal("≈50%", new Reading("x", "USB", 50, approximate: true).PercentText);
    }

    public static void ConnectionLabel()
    {
        Check.Equal("USB‑приймач", new Reading("x", "USB · 2,4 ГГц", 1).ConnectionLabel);
        Check.Equal("USB‑кабель", new Reading("x", "USB · кабель", 1).ConnectionLabel);
        Check.Equal("Bluetooth", new Reading("x", "Bluetooth LE", 1).ConnectionLabel);
        Check.Equal("Тип підключення невідомий", new Reading("x", " ", 1).ConnectionLabel);
    }

    public static void FailedScanKeepsLevelAsStale()
    {
        var stale = TestData.Mouse(40, charging: true).WithoutFreshTelemetry();
        Check.Equal(40, stale.Level.Value);
        Check.True(stale.IsStale);
        Check.Equal(null, stale.Charging);
        Check.False(TestData.Mouse(null).WithoutFreshTelemetry().IsStale, "nothing to be stale without a level");
    }

    public static void LowChargeRule()
    {
        Check.True(BatteryWindow.IsLow(TestData.Mouse(15), 15));
        Check.False(BatteryWindow.IsLow(TestData.Mouse(16), 15));
        Check.False(BatteryWindow.IsLow(TestData.Mouse(5), 0));
        Check.False(BatteryWindow.IsLow(TestData.Mouse(5, charging: true), 15));
        Check.False(BatteryWindow.IsLow(TestData.Mouse(5).WithSample(5, DateTimeOffset.Now, true), 15));
    }

    public static void MissingChargeReasonPrefersDeviceStatus()
    {
        var asleep = new Reading("Миша", "USB · 2,4 ГГц", null, "Миша в режимі сну або вимкнена.");
        Check.Equal("Миша в режимі сну або вимкнена", DeviceRow.MissingChargeReason(asleep));
        Check.Equal("Немає даних", DeviceRow.MissingChargeReason(new Reading("Миша", "USB", null, " ")));
    }

    public static void SecondLineNamesTheStateThatNeedsAttention()
    {
        Check.Equal("USB‑приймач", DeviceRow.DetailText(TestData.Mouse(82), false));
        Check.Equal("Низький заряд", DeviceRow.DetailText(TestData.Mouse(12), true));
        Check.Equal("Миша в режимі сну або вимкнена", DeviceRow.DetailText(new Reading("Миша", "USB", null, "Миша в режимі сну або вимкнена"), false));
        var measured = new DateTimeOffset(2026, 1, 1, 9, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 1, 1)));
        Check.Equal("Останнє значення о 09:05", DeviceRow.DetailText(TestData.Mouse(52).WithSample(52, measured, true), false));
    }
}

static class LastChargeTests
{
    public static void SleepingDeviceShowsLastLevelAsStale()
    {
        var history = new LastCharge();
        var start = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var first = history.Merge(new[] { TestData.Mouse(52) }, start);
        Check.False(first[0].IsStale);
        Check.Equal(start, first[0].SampledAt.Value);

        var later = history.Merge(new[] { TestData.Mouse(null) }, start.AddMinutes(30));
        Check.Equal(52, later[0].Level.Value);
        Check.True(later[0].IsStale);
        Check.Equal(start, later[0].SampledAt.Value, "the time of the real measurement is kept");

        var fresh = history.Merge(new[] { TestData.Mouse(49) }, start.AddMinutes(31));
        Check.False(fresh[0].IsStale);
        Check.Equal(49, fresh[0].Level.Value);
    }

    public static void ShortDisconnectKeepsSampleLongOneDropsIt()
    {
        var history = new LastCharge();
        var start = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        history.Merge(new[] { TestData.Mouse(52) }, start);
        history.Merge(new Reading[0], start.AddMinutes(1));
        Check.Equal(52, history.Merge(new[] { TestData.Mouse(null) }, start.AddMinutes(1.5))[0].Level.Value);

        history.Merge(new Reading[0], start.AddMinutes(10));
        Check.False(history.Merge(new[] { TestData.Mouse(null) }, start.AddMinutes(11))[0].Level.HasValue);
    }
}

static class TaskbarWidgetTests
{
    private static readonly Rectangle Bar = new Rectangle(0, 1040, 1920, 40);

    public static void WidgetTakesGapNextToTray()
    {
        int start, end;
        var buttons = new[] { new Rectangle(0, 1040, 600, 40) };
        Check.True(TaskbarWidget.TryFindFreeRange(Bar, 1700, false, buttons, 8, 31, out start, out end));
        Check.Equal(608, start);
        Check.Equal(1692, end);
    }

    public static void WidgetSkipsToolbarGluedToTray()
    {
        int start, end;
        var occupied = new[] { new Rectangle(0, 1040, 600, 40), new Rectangle(1600, 1040, 100, 40) };
        Check.True(TaskbarWidget.TryFindFreeRange(Bar, 1700, false, occupied, 8, 31, out start, out end));
        Check.Equal(608, start);
        Check.Equal(1592, end);
    }

    public static void FullTaskbarHasNoPlace()
    {
        int start, end;
        var occupied = new[] { new Rectangle(0, 1040, 1690, 40) };
        Check.False(TaskbarWidget.TryFindFreeRange(Bar, 1700, false, occupied, 8, 31, out start, out end));
    }

    public static void VerticalTaskbarUsesVerticalAxis()
    {
        int start, end;
        var bar = new Rectangle(0, 0, 60, 1080);
        var occupied = new[] { new Rectangle(0, 0, 60, 300) };
        Check.True(TaskbarWidget.TryFindFreeRange(bar, 900, true, occupied, 8, 31, out start, out end));
        Check.Equal(308, start);
        Check.Equal(892, end);
    }

    public static void TooltipDescribesDeviceAndOverflow()
    {
        var snapshot = new[]
        {
            TestData.Mouse(82),
            new Reading("Гарнітура", "USB · 2,4 ГГц", null, "Гарнітуру від’єднано від приймача", DeviceKind.Headphones, "h"),
            new Reading("Клавіатура", "Bluetooth", 87, kind: DeviceKind.Keyboard, id: "k", charging: true)
        };
        var first = TaskbarWidget.CellDescription(snapshot, 1, 0);
        Check.True(first.StartsWith("Миша" + Environment.NewLine + "USB‑приймач" + Environment.NewLine + "82%", StringComparison.Ordinal), first);
        var overflow = TaskbarWidget.CellDescription(snapshot, 1, 1);
        Check.True(overflow.Contains("Поза віджетом · 2"), overflow);
        Check.True(overflow.Contains("Гарнітура · Гарнітуру від’єднано від приймача"), "the reason replaces a generic «unavailable»");
        Check.True(overflow.Contains("Клавіатура · 87% · Заряджається"), overflow);
    }

    public static void TrayTooltipFitsWindowsLimit()
    {
        var many = Enumerable.Range(1, 12).Select(i => new Reading("Пристрій з довгою назвою " + i, "USB", 50 + i, id: "d" + i)).ToList();
        var text = BatteryWindow.TrayText(many);
        Check.True(text.Length <= 63, "length " + text.Length);
        Check.True(text.StartsWith("Заряд пристроїв", StringComparison.Ordinal));
        Check.Equal("Заряд пристроїв" + Environment.NewLine + "Миша 82%", BatteryWindow.TrayText(new[] { TestData.Mouse(82), TestData.Mouse(null, "m2") }));
    }
}

static class HardwareDecodingTests
{
    public static void GattBatteryLevelStatus()
    {
        int? level;
        bool? charging;
        // Flags: level present. Power state: battery present, charging.
        Check.Equal(true, Hardware.DecodeGattStatus(new byte[] { 0x02, 0x21, 0x00, 77 }, out level, out charging));
        Check.Equal(77, level.Value);
        Check.Equal(true, charging);
        // Identifier present shifts the level by two bytes; discharging.
        Check.Equal(true, Hardware.DecodeGattStatus(new byte[] { 0x03, 0x41, 0x00, 0xAA, 0xBB, 30 }, out level, out charging));
        Check.Equal(30, level.Value);
        Check.Equal(false, charging);
        Check.Equal(false, Hardware.DecodeGattStatus(new byte[] { 0x00, 0x00, 0x00 }, out level, out charging), "battery not present");
        Check.Equal(null, Hardware.DecodeGattStatus(new byte[] { 0x02, 0x21, 0x00 }, out level, out charging), "truncated");
        Check.Equal(null, Hardware.DecodeGattStatus(null, out level, out charging));
    }

    public static void SeveralBatteriesReportTheLowest()
    {
        var combined = Hardware.CombineGattSamples(new[]
        {
            Tuple.Create((int?)80, (bool?)true), Tuple.Create((int?)35, (bool?)false), Tuple.Create((int?)null, (bool?)null)
        });
        Check.Equal(35, combined.Item1.Value);
        Check.Equal(false, combined.Item2, "charging state belongs to the battery that is shown");
    }

    public static void DeviceKindFromName()
    {
        Check.Equal(DeviceKind.Mouse, Hardware.GuessDeviceKind("MX Master 3S"));
        Check.Equal(DeviceKind.Headphones, Hardware.GuessDeviceKind("HyperX Cloud III S Wireless"));
        Check.Equal(DeviceKind.Keyboard, Hardware.GuessDeviceKind("Бездротова клавіатура"));
        Check.Equal(DeviceKind.Gamepad, Hardware.GuessDeviceKind("Xbox Wireless Controller"));
        Check.Equal(DeviceKind.Other, Hardware.GuessDeviceKind("USB Receiver"));
    }

    public static void BluetoothAddressNormalization()
    {
        Check.Equal("AABBCCDDEEFF", Hardware.NormalizeAddress(" AA:BB:CC:DD:EE:FF "));
        Check.Equal(null, Hardware.NormalizeAddress("00:00:00:00:00:00"));
        Check.Equal(null, Hardware.NormalizeAddress("AA:BB"));
        Check.Equal(null, Hardware.NormalizeAddress(null));
    }

    public static void ChargingStateProperty()
    {
        Check.Equal(true, Hardware.DecodeChargingState(1));
        Check.Equal(false, Hardware.DecodeChargingState("0"));
        Check.Equal(null, Hardware.DecodeChargingState(2));
        Check.Equal(null, Hardware.DecodeChargingState(null));
    }

    public static void ComboReceiverReportsMouseAndKeyboard()
    {
        // Bytes: [2] keyboard level, [3] mouse level, [4] keyboard offline flag, [5] mouse offline flag.
        var both = Native.DecodeReceiver(new byte[] { 0, 0, 64, 82, 0, 0 }, "Миша", "rx", "3151:402D").ToList();
        Check.Equal(2, both.Count);
        Check.Equal(82, both[0].Level.Value);
        Check.Equal("rx:keyboard", both[1].Id);
        Check.Equal(64, both[1].Level.Value);

        var asleep = Native.DecodeReceiver(new byte[] { 0, 0, 64, 82, 1, 1 }, "Миша", "rx", "3151:402D").ToList();
        Check.Equal(1, asleep.Count);
        Check.False(asleep[0].Level.HasValue, "a retained byte is not a fresh level");
        Check.Equal("Миша в режимі сну або вимкнена", asleep[0].Status);

        Check.False(Native.DecodeReceiver(null, "Миша", "rx", null).Single().Level.HasValue);
    }
}

static class DeviceMonitorTests
{
    private static Task<ScanResult> Result(params Reading[] readings)
    {
        return Task.FromResult(new ScanResult(readings.ToList(), false, false));
    }

    public static void SuccessfulScanPublishesReadings()
    {
        var reports = new List<ScanReport>();
        int started = 0;
        using (var monitor = new DeviceMonitor(() => Result(TestData.Mouse(82)), null))
        {
            monitor.ScanStarted += delegate { started++; };
            monitor.ScanCompleted += reports.Add;
            Check.False(monitor.FirstScanCompleted);
            monitor.Refresh();
            Check.Equal(1, started);
            Check.Equal(1, reports.Count);
            Check.False(reports[0].Failed);
            Check.True(monitor.FirstScanCompleted);
            Check.Equal(82, monitor.Readings.Single().Level.Value);
        }
    }

    public static void FailedScanKeepsDevicesAndMarksThemStale()
    {
        bool fail = false;
        var reports = new List<ScanReport>();
        using (var monitor = new DeviceMonitor(() =>
        {
            if (fail) throw new InvalidOperationException("simulated");
            return Result(TestData.Mouse(82));
        }, null))
        {
            monitor.ScanCompleted += reports.Add;
            monitor.Refresh();
            fail = true;
            monitor.Refresh();
            Check.True(reports[1].Failed);
            Check.Equal(82, monitor.Readings.Single().Level.Value);
            Check.True(monitor.Readings.Single().IsStale);
            fail = false;
            monitor.Refresh();
            Check.False(monitor.Readings.Single().IsStale, "recovers on the next good scan");
        }
    }

    public static void RefreshDuringScanRunsOnceAfterwards()
    {
        var gate = new TaskCompletionSource<ScanResult>();
        int scans = 0, completed = 0;
        using (var monitor = new DeviceMonitor(() => ++scans == 1 ? gate.Task : Result(TestData.Mouse(50)), null))
        {
            monitor.ScanCompleted += delegate { completed++; };
            monitor.Refresh();
            monitor.Refresh();
            monitor.Refresh();
            Check.Equal(1, scans, "no overlapping scans");
            gate.SetResult(new ScanResult(new List<Reading> { TestData.Mouse(60) }, false, false));
            SpinWait.SpinUntil(() => completed == 2, 2000);
            Check.Equal(2, scans, "queued requests collapse into one follow-up scan");
            Check.Equal(50, monitor.Readings.Single().Level.Value);
        }
    }

    public static void HandlerErrorDoesNotBlockLaterScans()
    {
        int scans = 0;
        using (var monitor = new DeviceMonitor(() => { scans++; return Result(TestData.Mouse(50)); }, null))
        {
            bool thrown = false;
            monitor.ScanCompleted += delegate { if (!thrown) { thrown = true; throw new InvalidOperationException("ui"); } };
            monitor.Refresh();
            monitor.Refresh();
            Check.Equal(2, scans);
        }
    }

    public static void DemoDevicesCoverEveryTileState()
    {
        var demo = new DemoDevices();
        using (var monitor = new DeviceMonitor(demo.Scan, null))
        {
            monitor.Refresh();
            monitor.Refresh();
            var readings = monitor.Readings;
            Check.True(readings.Any(r => r.Charging == true), "charging");
            Check.True(readings.Any(r => r.IsStale && r.Level.HasValue), "stale");
            Check.True(readings.Any(r => !r.Level.HasValue), "no data");
            Check.True(readings.Any(r => BatteryWindow.IsLow(r, 15)), "low");
        }
    }
}

static class InfrastructureTests
{
    public static void SecondInstanceWakesTheFirst()
    {
        string name = "PeripheralBattery.Tests." + Guid.NewGuid().ToString("N");
        using (var first = new SingleInstance(name))
        using (var shown = new ManualResetEventSlim())
        {
            Check.True(first.IsFirst);
            first.OnShowRequested(shown.Set);
            var worker = new Thread(delegate()
            {
                using (var second = new SingleInstance(name))
                    if (!second.IsFirst) second.RequestShow();
            });
            worker.Start();
            worker.Join();
            Check.True(shown.Wait(3000), "the first instance receives the request");
        }
    }

    public static void LogKeepsRecentErrorsAndDeduplicatesLoops()
    {
        var folder = TestData.TempFolder();
        AppLog.Start(folder);
        try
        {
            AppLog.Write("Тест", new InvalidOperationException("перша"));
            for (int i = 0; i < 5; i++) AppLog.WriteOnce("Цикл", new TimeoutException("повтор"));
            var lines = AppLog.Tail(100);
            Check.Equal(1, lines.Count(line => line.Contains("перша")));
            Check.Equal(1, lines.Count(line => line.Contains("повтор")));
            Check.Equal(1, AppLog.Tail(1).Count);
        }
        finally { AppLog.Start(TestData.TempFolder()); }
    }

    public static void ThemeChangeRemapsStoredColors()
    {
        using (var root = new Panel { BackColor = Theme.Dark.Background, ForeColor = Theme.Dark.Text })
        using (var label = new Label { ForeColor = Theme.Dark.Muted, BackColor = Color.Red })
        {
            root.Controls.Add(label);
            Theme.Remap(root, Theme.Dark, Theme.Light);
            Check.Equal(Theme.Light.Background, root.BackColor);
            Check.Equal(Theme.Light.Text, root.ForeColor);
            Check.Equal(Theme.Light.Muted, label.ForeColor);
            Check.Equal(Color.Red.ToArgb(), label.BackColor.ToArgb(), "colours outside the palette are left alone");
        }
    }

    public static void PalettesHaveReadableText()
    {
        foreach (var palette in new[] { Theme.Dark, Theme.Light })
        {
            Check.True(Contrast(palette.Text, palette.Background) >= 7, "text on background");
            Check.True(Contrast(palette.Muted, palette.Surface) >= 4.5, "secondary text on cards");
            Check.True(Contrast(palette.Accent, palette.Surface) >= 4.5, "accent text on cards");
            Check.True(Contrast(palette.Warning, palette.Surface) >= 4.5, "warning text on cards");
            Check.Equal(9, palette.Colors().Distinct().Count(), "remapping needs distinct colours");
            Check.True(Contrast(palette.Charging, palette.Surface) >= 4.5, "charging mark on cards");
        }
    }

    private static double Contrast(Color a, Color b)
    {
        double first = Luminance(a), second = Luminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static double Luminance(Color color)
    {
        Func<int, double> channel = value =>
        {
            double c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        };
        return 0.2126 * channel(color.R) + 0.7152 * channel(color.G) + 0.0722 * channel(color.B);
    }
}
