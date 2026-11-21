using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    internal const string WiredX3Product = "3151:402A";
    internal const string X3ReceiverProduct = "3151:402D";
    private static readonly Regex UsbProductPattern = new Regex(@"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
    private static readonly Regex ReceiverName = new Regex(@"2[.,]4\s*(?:g(?:hz)?|ггц)\b|\b(?:dongle|receiver)\b|при[её]мник", RegexOptions.IgnoreCase);
    private static readonly Regex WirelessName = new Regex(@"\bwireless\b|беспровод", RegexOptions.IgnoreCase);

    private static string UsbProductCode(string instance)
    {
        var match = UsbProductPattern.Match(instance);
        return match.Success ? (match.Groups[1].Value + ":" + match.Groups[2].Value).ToUpperInvariant() : null;
    }

    private static string UsbId(Guid container, string fallback)
    {
        return "usb:" + (container == Guid.Empty ? fallback : container.ToString("D"));
    }

    private static Guid ReadContainer(IntPtr set, ref DeviceData device)
    {
        var key = new PropertyKey("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        var buffer = new byte[16];
        uint type, size;
        return SetupDiGetDevicePropertyW(set, ref device, ref key, out type, buffer, buffer.Length, out size, 0) &&
               type == 13 && size == 16 ? new Guid(buffer) : Guid.Empty;
    }

    private static Reading ReadWiredX3(string path, string id, Guid container, List<BatteryNode> nodes)
    {
        using (var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            var name = new byte[256];
            if (handle.IsInvalid || !HidD_GetProductString(handle, name, name.Length) ||
                !Encoding.Unicode.GetString(name).TrimEnd('\0').Trim().Equals("X3PRO", StringComparison.OrdinalIgnoreCase)) return null;
        }
        DeviceKind collectionKind;
        var standard = ReadStandardHid(path, id, container, nodes, out collectionKind);
        return new Reading("Attack Shark X3 Pro", "USB · кабель", standard == null ? null : standard.Level,
            "Питание от USB", DeviceKind.Mouse, id, WiredX3Product,
            charging: standard == null ? null : standard.Charging, usbPowered: true);
    }

    private static string FindX3ReceiverAtCablePort(Guid cableContainer)
    {
        const string cablePrefix = @"USB\VID_3151&PID_402A\";
        const string receiverPrefix = @"USB\VID_3151&PID_402D\";
        var set = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, 4); // Include disconnected receivers.
        if (set == new IntPtr(-1)) return null;
        var ports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string cablePort = null;
        try
        {
            var node = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            var buffer = new StringBuilder(256);
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref node); index++)
            {
                if (!SetupDiGetDeviceInstanceIdW(set, ref node, buffer, buffer.Capacity, IntPtr.Zero)) continue;
                var instance = buffer.ToString();
                if (instance.StartsWith(cablePrefix, StringComparison.OrdinalIgnoreCase) && ReadContainer(set, ref node) == cableContainer)
                    cablePort = instance.Substring(cablePrefix.Length);
                else if (instance.StartsWith(receiverPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var container = ReadContainer(set, ref node);
                    if (container != Guid.Empty) ports[instance.Substring(receiverPrefix.Length)] = UsbId(container, instance);
                }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        string id;
        return cablePort != null && ports.TryGetValue(cablePort, out id) ? id : null;
    }

    private static Dictionary<string, Reading> ReadUsbAudio(List<BatteryNode> nodes)
    {
        var result = new Dictionary<string, Reading>(StringComparer.OrdinalIgnoreCase);
        var media = new Guid("4d36e96c-e325-11ce-bfc1-08002be10318");
        var set = SetupDiGetClassDevsW(ref media, "USB", IntPtr.Zero, 2); // Present USB media devices
        if (set == new IntPtr(-1)) return result;
        try
        {
            var device = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            var id = new StringBuilder(256);
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref device); index++)
            {
                if (!SetupDiGetDeviceInstanceIdW(set, ref device, id, id.Capacity, IntPtr.Zero)) continue;
                var instance = id.ToString();
                var name = ReadString(set, ref device, new PropertyKey("a45c254e-df1c-4efd-8020-67d146a850e0", 14)) ??
                           ReadString(set, ref device, new PropertyKey("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4)) ??
                           ReadString(set, ref device, new PropertyKey("a45c254e-df1c-4efd-8020-67d146a850e0", 2));
                if (string.IsNullOrWhiteSpace(name)) continue;
                var container = ReadContainer(set, ref device);
                string key = UsbId(container, instance);
                var battery = nodes.FirstOrDefault(node => instance.Equals(node.Id, StringComparison.OrdinalIgnoreCase) ||
                    (container != Guid.Empty && node.Container == container));
                if (!result.ContainsKey(key))
                    result.Add(key, new Reading(name, ReceiverName.IsMatch(name) ? "USB · приёмник" : "USB · аудио",
                        battery == null ? (int?)null : battery.Level,
                        "Устройство не передало заряд", DeviceKind.Headphones, key, UsbProductCode(instance),
                        charging: battery == null ? null : battery.Charging));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    private static string ReadString(IntPtr set, ref DeviceData device, PropertyKey key)
    {
        uint type, size;
        var buffer = new byte[1024];
        if (!SetupDiGetDevicePropertyW(set, ref device, ref key, out type, buffer, buffer.Length, out size, 0) || type != 18) return null;
        return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0').Trim();
    }

    private static Reading ReadStandardHid(string path, string id, Guid container, List<BatteryNode> nodes, out DeviceKind collectionKind)
    {
        collectionKind = DeviceKind.Other;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                HidCaps caps;
                if (HidP_GetCaps(preparsed, out caps) != 0x110000) return null;
                if (caps.UsagePage == 1 && caps.Usage == 2) collectionKind = DeviceKind.Mouse;
                if (caps.UsagePage == 1 && caps.Usage == 6) collectionKind = DeviceKind.Keyboard;
                var battery = container == Guid.Empty ? null : nodes.FirstOrDefault(node => node.Container == container);
                bool reportsBattery = battery != null;
                int? level = battery == null ? ReadHidBattery(path, preparsed, caps, out reportsBattery) : battery.Level;
                var buffer = new byte[256];
                var name = HidD_GetProductString(metadata, buffer, buffer.Length) ? Encoding.Unicode.GetString(buffer).TrimEnd('\0').Trim() : "";
                bool receiver = ReceiverName.IsMatch(name);
                if (!reportsBattery && !receiver && !WirelessName.IsMatch(name)) return null;
                var kind = Hardware.GuessDeviceKind(name);
                return new Reading(string.IsNullOrWhiteSpace(name) ? "Устройство USB HID" : name,
                    receiver ? "USB · приёмник" : "USB · HID", level,
                    reportsBattery ? "Показание заряда недоступно" : "Устройство не передало заряд",
                    kind, id, UsbProductCode(path), charging: battery == null ? null : battery.Charging);
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }
    }

    private static int? ReadHidBattery(string path, IntPtr preparsed, HidCaps caps, out bool reportsBattery)
    {
        var features = caps.FeatureLength == 0 ? new List<BatteryValue>() : BatteryValues(preparsed, 2);
        var input = caps.InputLength == 0 ? new List<BatteryValue>() : BatteryValues(preparsed, 0);
        reportsBattery = features.Count != 0 || input.Count != 0;
        if (!reportsBattery) return null;
        using (var handle = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (handle.IsInvalid) return null;
            foreach (var feature in features)
            {
                var report = new byte[caps.FeatureLength];
                report[0] = feature.Caps.ReportId;
                int? level = HidD_GetFeature(handle, report, report.Length) ? DecodeBattery(preparsed, 2, feature, report) : null;
                if (level.HasValue) return level;
            }
            if (input.Count == 0) return null;
            try
            {
                using (var stream = new FileStream(handle, FileAccess.Read, 1, true))
                using (var timeout = new CancellationTokenSource(400))
                {
                    var report = new byte[caps.InputLength];
                    while (!timeout.IsCancellationRequested &&
                        stream.ReadAsync(report, 0, report.Length, timeout.Token).GetAwaiter().GetResult() == report.Length)
                    {
                        foreach (var value in input.Where(item => item.Caps.ReportId == report[0]))
                        {
                            var level = DecodeBattery(preparsed, 0, value, report);
                            if (level.HasValue) return level;
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (OperationCanceledException) { }
        }
        return null;
    }

    internal static Reading CombineUsbReadings(Reading current, Reading candidate)
    {
        var sample = !current.Level.HasValue && candidate.Level.HasValue ? candidate : current;
        var identity = current.Kind == DeviceKind.Other &&
            (candidate.Kind != DeviceKind.Other || current.Name == "Устройство USB HID") ? candidate : current;
        var connection = current.Connection == "USB · приёмник" || candidate.Connection == "USB · HID"
            ? current.Connection : candidate.Connection;
        return new Reading(identity.Name, connection, sample.Level, sample.Status, identity.Kind, current.Id,
            current.ProductCode ?? candidate.ProductCode, charging: sample.Charging ?? current.Charging ?? candidate.Charging);
    }

    private static List<BatteryValue> BatteryValues(IntPtr preparsed, int reportType)
    {
        var result = new List<BatteryValue>();
        AddBatteryValues(result, preparsed, reportType, 0x85, 0x64); // Relative State of Charge
        AddBatteryValues(result, preparsed, reportType, 0x06, 0x20); // Battery Strength
        return result;
    }

    private static void AddBatteryValues(List<BatteryValue> result, IntPtr preparsed, int reportType, ushort page, ushort usage)
    {
        var buffer = new ValueCaps[8];
        ushort count = (ushort)buffer.Length;
        if (HidP_GetSpecificValueCaps(reportType, page, 0, usage, buffer, ref count, preparsed) != 0x110000) return;
        for (int index = 0; index < count; index++)
        {
            var caps = buffer[index];
            if (caps.Absolute != 0 && caps.LogicalMin == 0 && caps.LogicalMax > 0)
                result.Add(new BatteryValue { Caps = caps, Usage = usage });
        }
    }

    private static int? DecodeBattery(IntPtr data, int type, BatteryValue value, byte[] report)
    {
        uint raw;
        var caps = value.Caps;
        if (HidP_GetUsageValue(type, caps.UsagePage, caps.LinkCollection, value.Usage, out raw, data, report, report.Length) != 0x110000 ||
            raw > caps.LogicalMax) return null;
        if (caps.UsagePage == 0x85) return raw <= 100 ? (int?)raw : null;
        return (int)Math.Round(raw * 100.0 / caps.LogicalMax);
    }

    private struct BatteryValue { public ValueCaps Caps; public ushort Usage; }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct ValueCaps
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(2)] public byte ReportId;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(15)] public byte Absolute;
        [FieldOffset(40)] public int LogicalMin;
        [FieldOffset(44)] public int LogicalMax;
    }

    [DllImport("hid.dll")]
    private static extern int HidP_GetSpecificValueCaps(int type, ushort page, ushort link, ushort usage, [Out] ValueCaps[] buffer, ref ushort count, IntPtr data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr data, byte[] report, int length);
}
