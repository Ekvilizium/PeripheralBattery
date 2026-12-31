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
    private const int HidInput = 0;
    private const int HidFeature = 2;
    private const int HidSuccess = 0x110000;
    private const ushort BatterySystemPage = 0x85;
    private const ushort ChargingUsage = 0x44;
    private static readonly Guid SystemContainer = new Guid("00000000-0000-0000-ffff-ffffffffffff");
    private static readonly Regex UsbProductPattern = new Regex(@"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase);
    private static readonly Regex ReceiverName = new Regex(@"2[.,]4\s*(?:g(?:hz)?|ггц)\b|\b(?:dongle|receiver)\b|при[её]мник|приймач", RegexOptions.IgnoreCase);
    private static readonly Regex WirelessName = new Regex(@"\bwireless\b|беспровод|бездротов", RegexOptions.IgnoreCase);
    private static readonly Regex NetworkAdapterName = new Regex(@"\bwi[ -]?fi\b|\bwireless\s+(?:network|ac|ax|lan)\b|802\.11|\bbluetooth\s+(?:usb\s+)?(?:adapter|dongle|radio|receiver)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
        if (!SetupDiGetDevicePropertyW(set, ref device, ref key, out type, buffer, buffer.Length, out size, 0) ||
            type != 13 || size != 16) return Guid.Empty;
        var container = new Guid(buffer);
        return container == SystemContainer ? Guid.Empty : container;
    }

    private static Reading ReadWiredX3(string path, string id, string instance, Guid container, List<BatteryNode> nodes)
    {
        using (var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            var name = new byte[256];
            if (handle.IsInvalid || !HidD_GetProductString(handle, name, name.Length) ||
                !Encoding.Unicode.GetString(name).TrimEnd('\0').Trim().Equals("X3PRO", StringComparison.OrdinalIgnoreCase)) return null;
        }
        DeviceKind collectionKind;
        var standard = ReadStandardHid(path, id, instance, container, nodes, out collectionKind);
        return new Reading("Attack Shark X3 Pro", "USB · кабель", standard == null ? null : standard.Level,
            "Живлення від USB", DeviceKind.Mouse, id, WiredX3Product,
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
                var name = ReadDeviceName(set, ref device);
                if (string.IsNullOrWhiteSpace(name)) continue;
                var container = ReadContainer(set, ref device);
                string key = UsbId(container, container == Guid.Empty ? FindUsbRootInstance(device.FlagsOrInstance) ?? instance : instance);
                var battery = FindUsbBattery(nodes, instance, container);
                var productCode = UsbProductCode(instance);
                var kind = Hardware.GuessDeviceKind(name);
                if (!result.ContainsKey(key))
                    result.Add(key, productCode == G321Product ? G321Reading(key,
                        battery == null ? (int?)null : battery.Level, battery == null ? null : battery.Charging) :
                        new Reading(name, ReceiverName.IsMatch(name) ? "USB · приймач" : "USB · аудіо",
                        battery == null ? (int?)null : battery.Level,
                        "Пристрій не повідомив рівень заряду",
                        kind == DeviceKind.Other ? DeviceKind.Headphones : kind, key, productCode,
                        charging: battery == null ? null : battery.Charging));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    private static void AddWindowsUsbReadings(Dictionary<string, Reading> result, List<BatteryNode> nodes)
    {
        foreach (var root in PresentUsbRoots(true))
        {
            if (result.ContainsKey(root.Id)) continue;
            var battery = FindUsbBattery(nodes, root.Instance, root.Container);
            if (root.ProductCode == G321Product)
            {
                result[root.Id] = G321Reading(root.Id, battery == null ? (int?)null : battery.Level, battery == null ? null : battery.Charging);
                continue;
            }

            var name = root.Name ?? (battery == null ? null : battery.Name) ?? "USB‑пристрій";
            var kind = Hardware.GuessDeviceKind(name);
            bool logitech = IsLogitechBatteryReceiver(root.ProductCode);
            bool receiver = IsWirelessUsbName(name, kind);
            if (battery == null && !logitech && !receiver) continue;
            result[root.Id] = new Reading(name, logitech ? LogitechConnection(root.ProductCode) :
                receiver ? "USB · приймач" : "USB", battery == null ? (int?)null : battery.Level,
                "Windows бачить пристрій · рівень заряду невідомий", kind, root.Id, root.ProductCode,
                charging: battery == null ? null : battery.Charging);
        }
    }

    internal static bool IsWirelessUsbName(string name, DeviceKind kind)
    {
        if (string.IsNullOrWhiteSpace(name) || NetworkAdapterName.IsMatch(name)) return false;
        return ReceiverName.IsMatch(name) || (WirelessName.IsMatch(name) &&
            (kind == DeviceKind.Mouse || kind == DeviceKind.Keyboard || kind == DeviceKind.Headphones || kind == DeviceKind.Gamepad));
    }

    internal static List<string> ReadUsbInventory()
    {
        return PresentUsbRoots(true)
            .Select(root => root.ProductCode + " · " + (root.Name ?? "USB‑пристрій"))
            .GroupBy(line => line, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Key + (group.Count() > 1 ? " ×" + group.Count() : ""))
            .ToList();
    }

    private sealed class UsbRoot
    {
        public Guid Container;
        public string Id, Instance, ProductCode, Name;
    }

    private static IEnumerable<UsbRoot> PresentUsbRoots(bool includeNames)
    {
        var set = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, 6);
        if (set == new IntPtr(-1)) yield break;
        try
        {
            var device = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            var id = new StringBuilder(256);
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref device); index++)
            {
                if (!SetupDiGetDeviceInstanceIdW(set, ref device, id, id.Capacity, IntPtr.Zero)) continue;
                var instance = id.ToString();
                int separator = instance.LastIndexOf('\\');
                if (!instance.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) || separator < 4 ||
                    instance.IndexOf("&MI_", 0, separator, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var productCode = UsbProductCode(instance);
                if (productCode == null) continue;
                var container = ReadContainer(set, ref device);
                yield return new UsbRoot
                {
                    Id = UsbId(container, instance), Instance = instance, ProductCode = productCode, Container = container,
                    Name = includeNames ? ReadDeviceName(set, ref device) : null
                };
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    private static BatteryNode FindUsbBattery(List<BatteryNode> nodes, string instance, Guid container)
    {
        return nodes.FirstOrDefault(node => string.Equals(instance, node.Id, StringComparison.OrdinalIgnoreCase)) ??
            (container == Guid.Empty ? null : nodes.FirstOrDefault(node => node.Container == container));
    }

    private static string FindUsbRootInstance(uint devInst)
    {
        var id = new StringBuilder(256);
        for (int depth = 0; depth < 16 && CM_Get_Device_IDW(devInst, id, id.Capacity, 0) == 0; depth++)
        {
            var instance = id.ToString();
            if (instance.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) return null;
            if (instance.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) &&
                instance.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0) return instance;
            if (CM_Get_Parent(out devInst, devInst, 0) != 0) break;
        }
        return null;
    }

    private static string ReadDeviceName(IntPtr set, ref DeviceData device)
    {
        return ReadString(set, ref device, new PropertyKey("a45c254e-df1c-4efd-8020-67d146a850e0", 14)) ??
            ReadString(set, ref device, new PropertyKey("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4)) ??
            ReadString(set, ref device, new PropertyKey("a45c254e-df1c-4efd-8020-67d146a850e0", 2));
    }

    private static string ReadString(IntPtr set, ref DeviceData device, PropertyKey key)
    {
        uint type, size;
        var buffer = new byte[1024];
        if (!SetupDiGetDevicePropertyW(set, ref device, ref key, out type, buffer, buffer.Length, out size, 0) || type != 18) return null;
        var value = Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0').Trim();
        return value.Length == 0 ? null : value;
    }

    private static Reading ReadStandardHid(string path, string id, string instance, Guid container, List<BatteryNode> nodes, out DeviceKind collectionKind)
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
                collectionKind = KindFromHidUsage(caps.UsagePage, caps.Usage);
                var battery = FindUsbBattery(nodes, instance, container);
                var level = battery == null ? (int?)null : battery.Level;
                var charging = battery == null ? (bool?)null : battery.Charging;
                bool reportsBattery = ReadHidBattery(path, preparsed, caps, ref level, ref charging) || battery != null;
                var buffer = new byte[256];
                var name = HidD_GetProductString(metadata, buffer, buffer.Length) ? Encoding.Unicode.GetString(buffer).TrimEnd('\0').Trim() : "";
                var kind = Hardware.GuessDeviceKind(name);
                if (!reportsBattery && !IsWirelessUsbName(name, kind == DeviceKind.Other ? collectionKind : kind)) return null;
                bool receiver = ReceiverName.IsMatch(name);
                return new Reading(string.IsNullOrWhiteSpace(name) ? "USB‑пристрій HID" : name,
                    receiver ? "USB · приймач" : "USB · HID", level,
                    reportsBattery ? "Не вдалося зчитати рівень заряду" : "Пристрій не повідомив рівень заряду",
                    kind, id, UsbProductCode(path), charging: charging);
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }
    }

    internal static DeviceKind KindFromHidUsage(ushort page, ushort usage)
    {
        if (page == 1)
        {
            if (usage == 2) return DeviceKind.Mouse;
            if (usage == 6) return DeviceKind.Keyboard;
            if (usage == 4 || usage == 5) return DeviceKind.Gamepad;
        }
        if (page == 0x0D && (usage == 2 || usage == 0x20)) return DeviceKind.Stylus;
        return DeviceKind.Other;
    }

    private static bool ReadHidBattery(string path, IntPtr preparsed, HidCaps caps, ref int? level, ref bool? charging)
    {
        if (level.HasValue && charging.HasValue) return true;
        var features = new HidBatteryFields(preparsed, HidFeature, caps.FeatureValueCount, caps.FeatureButtonCount);
        var input = new HidBatteryFields(preparsed, HidInput, caps.InputValueCount, caps.InputButtonCount);
        bool readsFeature = caps.FeatureLength > 0 && features.NeedsSample(level, charging);
        bool readsInput = caps.InputLength > 0 && input.NeedsSample(level, charging);
        bool reportsBattery = features.Available || input.Available;
        if (!readsFeature && !readsInput) return reportsBattery;
        using (var handle = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (handle.IsInvalid) return reportsBattery;
            if (readsFeature)
            {
                foreach (var reportId in features.Values.Select(value => value.Caps.ReportId).Concat(
                    features.Charging.Select(flag => flag.ReportId)).Distinct())
                {
                    var report = new byte[caps.FeatureLength];
                    report[0] = reportId;
                    if (HidD_GetFeature(handle, report, report.Length)) features.Decode(report, ref level, ref charging);
                    if (!features.NeedsSample(level, charging)) break;
                }
            }
            if (!readsInput || !input.NeedsSample(level, charging)) return reportsBattery;
            try
            {
                using (var stream = new FileStream(handle, FileAccess.Read, 1, true))
                using (var timeout = new CancellationTokenSource(400))
                {
                    var report = new byte[caps.InputLength];
                    while (!timeout.IsCancellationRequested && input.NeedsSample(level, charging) &&
                        stream.ReadAsync(report, 0, report.Length, timeout.Token).GetAwaiter().GetResult() == report.Length)
                        input.Decode(report, ref level, ref charging);
                }
            }
            catch (IOException) { }
            catch (OperationCanceledException) { }
        }
        return reportsBattery;
    }

    internal static Reading CombineUsbReadings(Reading current, Reading candidate)
    {
        var sample = candidate.Level.HasValue && (!current.Level.HasValue || (current.Approximate && !candidate.Approximate)) ? candidate : current;
        var identity = current.Kind == DeviceKind.Other &&
            (candidate.Kind != DeviceKind.Other || current.Name == "USB‑пристрій HID") ? candidate : current;
        var connection = current.Connection == "USB · приймач" || candidate.Connection == "USB · HID"
            ? current.Connection : candidate.Connection;
        return new Reading(identity.Name, connection, sample.Level, sample.Status, identity.Kind, current.Id,
            current.ProductCode ?? candidate.ProductCode, charging: sample.Charging ?? current.Charging ?? candidate.Charging,
            usbPowered: current.UsbPowered || candidate.UsbPowered, approximate: sample.Approximate);
    }

    private sealed class HidBatteryFields
    {
        public readonly List<BatteryValue> Values = new List<BatteryValue>();
        public readonly ButtonCaps[] Charging;
        private readonly IntPtr preparsed;
        private readonly int reportType;

        public HidBatteryFields(IntPtr preparsed, int reportType, ushort valueCount, ushort buttonCount)
        {
            this.preparsed = preparsed;
            this.reportType = reportType;
            if (valueCount != 0)
            {
                var buffer = new ValueCaps[valueCount];
                AddValues(buffer, BatterySystemPage, 0x64); // Relative State of Charge
                AddValues(buffer, 0x06, 0x20); // Battery Strength
                AddValues(buffer, 0x0D, 0x3B); // Cordless digitizer transducer battery
            }
            var flags = new ButtonCaps[buttonCount];
            Charging = buttonCount != 0 &&
                HidP_GetSpecificButtonCaps(reportType, BatterySystemPage, 0, ChargingUsage, flags, ref buttonCount, preparsed) == HidSuccess
                ? flags.Take(buttonCount).Where(flag => flag.Absolute != 0).ToArray() : new ButtonCaps[0];
        }

        public bool Available { get { return Values.Count != 0 || Charging.Length != 0; } }

        public bool NeedsSample(int? level, bool? charging)
        {
            return (!level.HasValue && Values.Count != 0) || (!charging.HasValue && Charging.Length != 0);
        }

        private void AddValues(ValueCaps[] buffer, ushort page, ushort usage)
        {
            ushort count = (ushort)buffer.Length;
            if (HidP_GetSpecificValueCaps(reportType, page, 0, usage, buffer, ref count, preparsed) != HidSuccess) return;
            foreach (var caps in buffer.Take(count))
            {
                bool isScalar = caps.ReportCount == 1 || caps.IsRange != 0;
                if (caps.Absolute != 0 && isScalar && caps.BitSize >= 1 && caps.BitSize <= 32 && caps.LogicalMin < caps.LogicalMax)
                    Values.Add(new BatteryValue { Caps = caps, Usage = usage });
            }
        }

        public void Decode(byte[] report, ref int? level, ref bool? charging)
        {
            if (!level.HasValue)
            {
                foreach (var value in Values.Where(item => item.Caps.ReportId == report[0]))
                {
                    uint raw;
                    var caps = value.Caps;
                    if (HidP_GetUsageValue(reportType, caps.UsagePage, caps.LinkCollection, value.Usage,
                        out raw, preparsed, report, report.Length) != HidSuccess) continue;
                    level = DecodeHidBatteryValue(raw, caps.BitSize, caps.LogicalMin, caps.LogicalMax, caps.UsagePage == BatterySystemPage);
                    if (level.HasValue) break;
                }
            }
            if (charging.HasValue) return;
            foreach (var flag in Charging.Where(item => item.ReportId == report[0]))
            {
                uint count = HidP_MaxUsageListLength(reportType, BatterySystemPage, preparsed);
                if (count == 0) return;
                var active = new ushort[count];
                if (HidP_GetUsages(reportType, BatterySystemPage, flag.LinkCollection, active, ref count,
                    preparsed, report, report.Length) != HidSuccess) continue;
                charging = active.Take((int)count).Contains(ChargingUsage);
                break;
            }
        }
    }

    internal static int? DecodeHidBatteryValue(uint raw, int bits, int min, int max, bool percent)
    {
        if (bits < 1 || bits > 32 || min >= max || (bits < 32 && raw >= (1u << bits))) return null;
        long value = raw;
        if (min < 0) value = unchecked((int)(raw << (32 - bits))) >> (32 - bits);
        if (value < min || value > max) return null;
        if (percent) return value >= 0 && value <= 100 ? (int?)value : null;
        return (int)Math.Round((value - min) * 100.0 / ((long)max - min), MidpointRounding.AwayFromZero);
    }

    private struct BatteryValue { public ValueCaps Caps; public ushort Usage; }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct ValueCaps
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(2)] public byte ReportId;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(15)] public byte Absolute;
        [FieldOffset(18)] public ushort BitSize;
        [FieldOffset(20)] public ushort ReportCount;
        [FieldOffset(40)] public int LogicalMin;
        [FieldOffset(44)] public int LogicalMax;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct ButtonCaps
    {
        [FieldOffset(2)] public byte ReportId;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(15)] public byte Absolute;
    }

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint child, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_IDW(uint device, StringBuilder id, int capacity, uint flags);
    [DllImport("hid.dll")]
    private static extern int HidP_GetSpecificValueCaps(int type, ushort page, ushort link, ushort usage, [Out] ValueCaps[] buffer, ref ushort count, IntPtr data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr data, byte[] report, int length);
    [DllImport("hid.dll")]
    private static extern int HidP_GetSpecificButtonCaps(int type, ushort page, ushort link, ushort usage, [Out] ButtonCaps[] buffer, ref ushort count, IntPtr data);
    [DllImport("hid.dll")]
    private static extern uint HidP_MaxUsageListLength(int type, ushort page, IntPtr data);
    [DllImport("hid.dll")]
    private static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] usages, ref uint count, IntPtr data, byte[] report, int length);
}
