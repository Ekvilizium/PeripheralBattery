using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

static class BatteryTrayBackend
{
    // The diagnostic output is a text format. This parser targets BatteryTray 2.4.2.
    internal const string Sha256 = "DD0B135C28338801752A12E78A621145819E318EA38CE9787509FA76CEDF6144";
    private static readonly Regex Entry = new Regex(
        @"^\[(?<provider>[^\]]+)\] DeviceReading \{ Id = (?<id>.+?), Name = (?<name>.+?), Kind = (?<kind>\w+), Via = (?<via>.*?), Online = (?<online>True|False), Level = (?<level>[0-9]{0,3}), Estimate = (?<estimate>True|False), Charging = (?<charging>True|False), FullOnCharger = (?<full>True|False), Detail = .*?, Time = [0-9.]+ [0-9:]+ \}$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex ProductInId = new Regex(@"(?:^|:)(?<vid>[0-9a-f]{4}):(?<pid>[0-9a-f]{4})(?:$|:)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ReceiverRoute = new Regex(@"2[.,]4\s*(?:g|г)|\b(?:dongle|receiver)\b|при[её]мник|приймач",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Wireless24 = new Regex(@"2[.,]4\s*(?:g|г)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static List<Reading> Read()
    {
        var executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ThirdParty", "BatteryTray", "BatteryTray.exe");
        if (!Environment.Is64BitOperatingSystem || !File.Exists(executable)) return new List<Reading>();
        var work = Path.Combine(Path.GetTempPath(), "PeripheralBattery-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var input = File.OpenRead(executable))
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != Sha256)
                    return new List<Reading>();

            Directory.CreateDirectory(work);
            var report = Path.Combine(work, "snapshot.txt");
            var start = new ProcessStartInfo(executable, "--dump \"" + report + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = work
            };
            // Keep transient settings and diagnostic output isolated from an installed BatteryTray.
            start.EnvironmentVariables["LOCALAPPDATA"] = work;
            using (var process = Process.Start(start))
            {
                if (!process.WaitForExit(12000))
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    process.WaitForExit(1000);
                    return new List<Reading>();
                }
                if (process.ExitCode != 0 || !File.Exists(report) || new FileInfo(report).Length > 1024 * 1024)
                    return new List<Reading>();
                return Parse(File.ReadLines(report, Encoding.UTF8));
            }
        }
        catch (IOException) { return new List<Reading>(); }
        catch (UnauthorizedAccessException) { return new List<Reading>(); }
        catch (SecurityException) { return new List<Reading>(); }
        catch (Win32Exception) { return new List<Reading>(); }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static List<Reading> Parse(IEnumerable<string> lines)
    {
        var result = new List<Reading>();
        foreach (var line in lines)
        {
            if (line.Length > 4096) continue;
            Match match;
            try { match = Entry.Match(line); }
            catch (RegexMatchTimeoutException) { continue; }
            if (!match.Success || !IsAdditionalSource(match)) continue;

            string id = match.Groups["id"].Value;
            var identity = ProductInId.Match(id);
            var product = identity.Success
                ? (identity.Groups["vid"].Value + ":" + identity.Groups["pid"].Value).ToUpperInvariant() : null;
            var name = match.Groups["name"].Value.Trim();
            string via = match.Groups["via"].Value;
            bool? charging = match.Groups["charging"].Value == "True" ? (bool?)true : null;
            int value;
            int? level = int.TryParse(match.Groups["level"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
                value <= 100 ? (int?)value : null;
            if (!level.HasValue && charging != true) continue;
            bool estimate = match.Groups["estimate"].Value == "True";
            var status = !level.HasValue ? "Відсоток недоступний" : estimate ? "Орієнтовний заряд" : "Рівень заряду отримано";
            result.Add(new Reading(name, Connection(via), level, status,
                Kind(match.Groups["kind"].Value, name), "bttray:" + id, product, charging: charging,
                usbPowered: match.Groups["full"].Value == "True" && IsWired(via),
                approximate: estimate));
        }
        return result;
    }

    private static bool IsAdditionalSource(Match match)
    {
        var provider = match.Groups["provider"].Value;
        var via = match.Groups["via"].Value;
        return match.Groups["online"].Value == "True" &&
            provider != "Bluetooth" && provider != "Razer Barracuda X" && provider != "XInput" &&
            provider != "HID Battery Strength" && provider != "UPS" &&
            via.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) < 0 &&
            (ReceiverRoute.IsMatch(via) || IsWired(via) || via.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static bool IsWired(string via)
    {
        return via.IndexOf("cable", StringComparison.OrdinalIgnoreCase) >= 0 ||
               via.IndexOf("wired", StringComparison.OrdinalIgnoreCase) == 0 ||
               via.IndexOf("кабель", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string Connection(string via)
    {
        if (IsWired(via)) return "USB · кабель";
        if (Wireless24.IsMatch(via)) return "USB · 2,4 ГГц";
        return ReceiverRoute.IsMatch(via) ? "USB · приймач" : "USB";
    }

    private static DeviceKind Kind(string kind, string name)
    {
        switch (kind)
        {
            case "Headset": return DeviceKind.Headphones;
            case "Mouse": return DeviceKind.Mouse;
            case "Keyboard": return DeviceKind.Keyboard;
            case "Gamepad": return DeviceKind.Gamepad;
            case "Phone":
            case "Tablet": return DeviceKind.Phone;
            default: return Hardware.GuessDeviceKind(name);
        }
    }
}

static class UsbBatterySources
{
    private static readonly Regex ModelNoise = new Regex(@"\b(?:2[.,]4\s*(?:ghz|ггц)|usb\s+(?:audio|аудио|аудіо)|usb|dongle|receiver|при[её]мник|приймач)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static List<Reading> Merge(IEnumerable<Reading> nativeReadings, IEnumerable<Reading> providerReadings)
    {
        var readings = nativeReadings.ToList();
        var nativeUsb = readings.Where(reading => reading.Connection.StartsWith("USB", StringComparison.Ordinal)).ToList();
        var options = providerReadings.GroupBy(reading => reading.Id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.First()).ToList();
        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in options)
        {
            string model = Model(sample.Name);
            var exactId = nativeUsb.Where(reading => string.Equals(reading.Id, sample.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            var sameName = nativeUsb.Where(reading => CompatibleKind(reading, sample) && model.Length != 0 &&
                Model(reading.Name) == model && (reading.ProductCode == null || sample.ProductCode == null || SameProduct(reading, sample)))
                .ToList();
            var candidates = exactId.Count != 0 ? exactId : sameName.Count != 0 ? sameName :
                nativeUsb.Where(reading => CompatibleKind(reading, sample) && SameProduct(reading, sample)).ToList();
            if (candidates.Count == 0)
            {
                readings.Add(sample);
                continue;
            }
            if (candidates.Count != 1 || (exactId.Count == 0 &&
                options.Count(item => CompatibleKind(item, sample) && (sameName.Count != 0
                    ? Model(item.Name) == model : SameProduct(item, sample))) != 1)) continue;
            var current = candidates[0];
            if (!matched.Add(current.Id)) continue;
            bool useProvider = sample.Level.HasValue && (!current.Level.HasValue || (current.Approximate && !sample.Approximate));
            var battery = useProvider ? sample : current;
            var connection = current.Connection == "USB" || current.Connection == "USB · аудіо" ||
                current.Connection == "USB · HID" ? sample.Connection : current.Connection;
            readings[readings.IndexOf(current)] = new Reading(
                current.Kind == DeviceKind.Other ? sample.Name : current.Name, connection, battery.Level, battery.Status,
                current.Kind == DeviceKind.Other ? sample.Kind : current.Kind, current.Id, current.ProductCode ?? sample.ProductCode,
                charging: current.Charging ?? sample.Charging, usbPowered: current.UsbPowered || sample.UsbPowered,
                approximate: battery.Approximate);
        }
        return readings;
    }

    private static bool CompatibleKind(Reading first, Reading second)
    {
        return first.Kind == second.Kind || first.Kind == DeviceKind.Other || second.Kind == DeviceKind.Other;
    }

    private static bool SameProduct(Reading first, Reading second)
    {
        return first.ProductCode != null && second.ProductCode != null &&
            string.Equals(first.ProductCode, second.ProductCode, StringComparison.OrdinalIgnoreCase);
    }

    private static string Model(string name)
    {
        return new string(ModelNoise.Replace(name, "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
    }
}
