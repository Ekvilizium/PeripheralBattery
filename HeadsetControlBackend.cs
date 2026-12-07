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
using System.Threading.Tasks;

static class HeadsetControlBackend
{
    // The standard output below is tied to the checksum of the upstream 4.3.0 executable.
    internal const string Sha256 = "E371DA043710DDB8FC70AF77F2CCAD1CD03F8C6F49BA423E08764AD7A94A3C40";
    private static readonly Regex DeviceLine = new Regex(
        @"^ (?<name>[^\r\n]+) \[0x(?<vendor>[0-9a-f]{4}):0x(?<product>[0-9a-f]{4})\]$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly HashSet<string> SkippedProducts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // These receiver modes can interfere with playback and are unsuitable for automatic polling.
        "046D:0ACB", "1532:1014",
        // These HeadsetControl drivers are documented for Linux and/or macOS, not Windows.
        "0B0E:24C7", "0B0E:2519", "0B0E:2E57", "1395:009A"
    };

    public static List<Reading> Read(IEnumerable<Reading> existing = null)
    {
        var readings = new List<Reading>();
        var executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ThirdParty", "HeadsetControl",
            "headsetcontrol-windows-x86_64.exe");
        if (!Environment.Is64BitOperatingSystem || !File.Exists(executable)) return readings;

        var accurate = (existing ?? Enumerable.Empty<Reading>()).Where(reading => reading.Level.HasValue &&
            !reading.IsStale && !reading.Approximate && reading.Connection.StartsWith("USB", StringComparison.Ordinal))
            .ToList();
        var roots = Native.FindHeadsetControlUsbDevices();
        try
        {
            using (var input = File.OpenRead(executable))
            using (var sha = SHA256.Create())
            {
                if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != Sha256) return readings;

                // Structured formats ask for every readable capability even with --battery.
                // The standard capability listing never sends a feature request.
                var advertised = ParseBatteryProducts(Run(executable, "--capabilities", 2000));
                var candidates = roots.Where(root => advertised.Contains(root.Key) && !SkippedProducts.Contains(root.Key) &&
                    !accurate.Any(reading => reading.Id == root.Value || reading.ProductCode == root.Key));
                var clock = Stopwatch.StartNew();
                foreach (var root in candidates)
                {
                    int remaining = 8000 - (int)clock.ElapsedMilliseconds;
                    if (remaining <= 0) break;
                    var output = Run(executable, "--battery --device " + root.Key, Math.Min(remaining, 2400));
                    var sample = ParseBattery(output, root.Key, root.Value);
                    if (sample != null) readings.Add(sample);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (SecurityException) { }
        catch (Win32Exception) { }
        return readings;
    }

    private static string Run(string executable, string args, int timeout)
    {
        var start = new ProcessStartInfo(executable, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using (var process = Process.Start(start))
        {
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                process.WaitForExit(300);
                return null;
            }
            try
            {
                if (!Task.WaitAll(new Task[] { output, error }, 300) || process.ExitCode != 0 || output.Result.Length > 256 * 1024)
                    return null;
                return output.Result;
            }
            catch (AggregateException) { return null; }
        }
    }

    internal static HashSet<string> ParseBatteryProducts(string output)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (output == null) return result;
        string productCode = null;
        using (var reader = new StringReader(output))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var device = DeviceLine.Match(line);
                if (device.Success) productCode = ProductCode(device);
                else if (productCode != null && line.Trim() == "* battery") result.Add(productCode);
            }
        }
        return result;
    }

    internal static Reading ParseBattery(string output, string productCode, string id)
    {
        if (output == null) return null;
        string name = null;
        string batteryStatus = null;
        int? charge = null;
        using (var reader = new StringReader(output))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var device = DeviceLine.Match(line);
                if (device.Success)
                {
                    if (name != null || !string.Equals(ProductCode(device), productCode, StringComparison.OrdinalIgnoreCase))
                        return null;
                    name = device.Groups["name"].Value.Trim();
                    continue;
                }
                if (name == null) continue;
                var field = line.Trim();
                const string statusPrefix = "Status: ";
                const string levelPrefix = "Level: ";
                if (field.StartsWith(statusPrefix, StringComparison.Ordinal)) batteryStatus = field.Substring(statusPrefix.Length);
                else if (field.StartsWith(levelPrefix, StringComparison.Ordinal) && field.EndsWith("%", StringComparison.Ordinal))
                {
                    int value;
                    if (int.TryParse(field.Substring(levelPrefix.Length, field.Length - levelPrefix.Length - 1),
                        NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= 100)
                        charge = value;
                }
            }
        }
        bool charging = batteryStatus == "BATTERY_CHARGING";
        if (string.IsNullOrWhiteSpace(name) || (!charging && (batteryStatus != "BATTERY_AVAILABLE" || !charge.HasValue)))
            return null;
        return new Reading(name, "USB", charge, charging ? "Заряджається" : "Рівень заряду отримано", DeviceKind.Headphones,
            id, productCode, charging: charging ? (bool?)true : null);
    }

    private static string ProductCode(Match device)
    {
        return (device.Groups["vendor"].Value + ":" + device.Groups["product"].Value).ToUpperInvariant();
    }
}

static partial class Native
{
    internal static Dictionary<string, string> FindHeadsetControlUsbDevices()
    {
        // HeadsetControl reports only one result per VID:PID. Keep it unassigned when several physical roots share that ID.
        return PresentUsbRoots(false).Where(root => !root.ProductCode.StartsWith("0000:", StringComparison.Ordinal) &&
                !root.ProductCode.EndsWith(":0000", StringComparison.Ordinal))
            .GroupBy(root => root.ProductCode, StringComparer.OrdinalIgnoreCase)
            .Where(roots => roots.Count() == 1)
            .ToDictionary(roots => roots.Key, roots => roots.Single().Id, StringComparer.OrdinalIgnoreCase);
    }
}
