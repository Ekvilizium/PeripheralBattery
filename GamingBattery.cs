using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Gaming.Input;
using Windows.System.Power;

static class GamingBattery
{
    public static IEnumerable<Reading> Merge(IEnumerable<Reading> connected)
    {
        return Merge(connected, Scan());
    }

    private static List<Reading> Scan()
    {
        var readings = new List<Reading>();
        try
        {
            foreach (var controller in RawGameController.RawGameControllers)
            {
                try
                {
                    var id = controller.NonRoamableId;
                    if (string.IsNullOrEmpty(id)) continue;
                    var productCode = controller.HardwareVendorId.ToString("X4") + ":" +
                        controller.HardwareProductId.ToString("X4");
                    var name = controller.DisplayName;
                    var report = controller.TryGetBatteryReport();
                    int? level = null;
                    bool? charging = null;
                    if (report != null && report.Status != BatteryStatus.NotPresent)
                    {
                        var remaining = report.RemainingCapacityInMilliwattHours;
                        var full = report.FullChargeCapacityInMilliwattHours;
                        if (!(remaining == 1000 && full == 1000 && Native.HasUnreliableGamingBattery(productCode)))
                        {
                            level = CapacityPercent(remaining, full);
                            charging = report.Status == BatteryStatus.Charging;
                        }
                    }
                    // Include other controllers when checking whether a model is unique.
                    readings.Add(new Reading(string.IsNullOrWhiteSpace(name) ? "Игровой контроллер" : name,
                        "Windows · контроллер", level, "Контроллер не передал процент заряда", DeviceKind.Gamepad,
                        "game:" + id, productCode, charging: charging));
                }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }
        return readings;
    }

    internal static int? CapacityPercent(int? remaining, int? full)
    {
        if (!remaining.HasValue || !full.HasValue || remaining < 0 || full <= 0 || remaining > full) return null;
        return (int)Math.Round(100.0 * remaining.Value / full.Value, MidpointRounding.AwayFromZero);
    }

    internal static IEnumerable<Reading> Merge(IEnumerable<Reading> connected, IEnumerable<Reading> controllers)
    {
        var readings = connected.ToList();
        var connectedPads = readings.Where(reading => reading.Kind == DeviceKind.Gamepad).ToList();
        var merged = new HashSet<Reading>();
        var reports = controllers.ToList();
        var groups = reports.GroupBy(reading => reading.ProductCode, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var samples = group.Where(reading => reading.Level.HasValue || reading.Charging.HasValue).ToList();
            if (samples.Count == 0) continue;

            var matches = connectedPads.Where(reading => reading.ProductCode != null &&
                string.Equals(group.Key, reading.ProductCode, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
            {
                // Fall back to an exact model label when a Bluetooth registration lacks VID/PID.
                matches = connectedPads.Where(reading => reading.ProductCode == null &&
                    group.Any(controller => string.Equals(controller.Name, reading.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            }
            if (matches.Count == 0)
            {
                readings.AddRange(samples);
                continue;
            }
            if (matches.Count != 1 || group.Count() != 1) continue;

            var connectedPad = matches[0];
            var sample = samples[0];
            if (connectedPad.ProductCode == null && reports.Count(controller =>
                string.Equals(controller.Name, connectedPad.Name, StringComparison.OrdinalIgnoreCase)) != 1) continue;
            if (!merged.Add(connectedPad)) continue;
            bool useWindowsLevel = sample.Level.HasValue && (!connectedPad.Level.HasValue || connectedPad.Approximate);
            readings[readings.IndexOf(connectedPad)] = new Reading(connectedPad.Name, connectedPad.Connection,
                useWindowsLevel ? sample.Level : connectedPad.Level, connectedPad.Status,
                DeviceKind.Gamepad, connectedPad.Id, connectedPad.ProductCode ?? sample.ProductCode,
                charging: connectedPad.Charging ?? sample.Charging, usbPowered: connectedPad.UsbPowered,
                approximate: !useWindowsLevel && connectedPad.Approximate);
        }
        return readings;
    }
}
