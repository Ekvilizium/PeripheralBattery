using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Storage.Streams;

enum DeviceKind { Other, Mouse, Headphones, Keyboard }

sealed class Reading
{
    public readonly string Name, Connection, Status, Id, ProductCode;
    public readonly int? Level;
    public readonly DeviceKind Kind;
    public readonly DateTimeOffset? SampledAt;
    public readonly bool IsStale;
    public readonly bool? Charging;
    public readonly bool UsbPowered;

    public Reading(string name, string connection, int? level, string status = "Нет данных о заряде", DeviceKind kind = DeviceKind.Other,
                   string id = null, string productCode = null, DateTimeOffset? sampledAt = null, bool isStale = false,
                   bool? charging = null, bool usbPowered = false)
    {
        Name = name;
        Connection = connection;
        Level = level;
        Status = status;
        Kind = kind;
        Id = id ?? connection + ":" + name;
        ProductCode = productCode;
        SampledAt = sampledAt;
        IsStale = isStale;
        Charging = isStale ? null : charging;
        UsbPowered = usbPowered;
    }

    public Reading WithSample(int level, DateTimeOffset sampledAt, bool isStale)
    {
        return new Reading(Name, Connection, level, Status, Kind, Id, ProductCode, sampledAt, isStale, Charging, UsbPowered);
    }

    public Reading WithName(string name)
    {
        return new Reading(name, Connection, Level, Status, Kind, Id, ProductCode, SampledAt, IsStale, Charging, UsbPowered);
    }

    public Reading WithId(string id)
    {
        return new Reading(Name, Connection, Level, Status, Kind, id, ProductCode, SampledAt, IsStale, Charging, UsbPowered);
    }

    public string SampleTime
    {
        get { return SampledAt.HasValue ? SampledAt.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") : ""; }
    }
}

sealed class ScanResult
{
    public readonly List<Reading> Readings;
    public readonly bool BluetoothUnavailable;

    public ScanResult(List<Reading> readings, bool bluetoothUnavailable)
    {
        Readings = readings;
        BluetoothUnavailable = bluetoothUnavailable;
    }
}

static class Hardware
{
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string Container = "System.Devices.ContainerId";
    private const string BatteryLife = "System.Devices.BatteryLife";
    private const string ChargingState = "System.Devices.ChargingState";
    private const string AppearanceCategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string AppearanceSubcategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";
    private const string ClassicMajorClass = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string ClassicMinorClass = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private static readonly Regex Mac = new Regex(@"(?<![0-9a-f])[0-9a-f]{12}(?![0-9a-f])", RegexOptions.IgnoreCase);
    private static readonly Guid BatteryService = new Guid("0000180f-0000-1000-8000-00805f9b34fb");
    private static readonly Guid BatteryLevel = new Guid("00002a19-0000-1000-8000-00805f9b34fb");
    private static readonly Guid BatteryLevelStatus = new Guid("00002bed-0000-1000-8000-00805f9b34fb");

    internal static bool? DecodeChargingState(object value)
    {
        int state;
        if (value == null || !int.TryParse(value.ToString(), out state) || state < 0 || state > 1) return null;
        return state == 1;
    }

    public static async Task<ScanResult> Scan()
    {
        var native = Task.Run(() =>
        {
            var nodes = Native.ReadBatteryProperties();
            return new { BatteryNodes = nodes, Usb = Native.ReadUsbDevices(nodes) };
        });
        var classic = Connected(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        var le = Connected(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        await Task.WhenAll(classic, le, native);
        var snapshot = await native;
        var classicDevices = await classic;
        var leDevices = await le;
        var endpoints = (classicDevices ?? Enumerable.Empty<DeviceInformation>()).Concat(leDevices ?? Enumerable.Empty<DeviceInformation>());
        var groups = endpoints.GroupBy(device => DeviceAddress(device) ?? ContainerId(device) ?? device.Id,
                                       StringComparer.OrdinalIgnoreCase);
        var bluetooth = await Task.WhenAll(groups.Select(async group =>
        {
            var device = group.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Name)) ?? group.First();
            var containers = group.Select(item => Property(item, Container)).OfType<Guid>().Where(id => id != Guid.Empty).ToArray();
            var level = group.Select(item => Percent(Property(item, BatteryLife))).FirstOrDefault(value => value.HasValue);
            var charging = group.Select(item => DecodeChargingState(Property(item, ChargingState))).FirstOrDefault(value => value.HasValue);
            if (!level.HasValue || !charging.HasValue)
            {
                var node = snapshot.BatteryNodes.FirstOrDefault(item => containers.Contains(item.Container) ||
                    Mac.Matches(item.Id).Cast<Match>().Any(match => match.Value.Equals(group.Key, StringComparison.OrdinalIgnoreCase)));
                if (node != null)
                {
                    level = level ?? node.Level;
                    charging = charging ?? node.Charging;
                }
            }
            if (!level.HasValue || !charging.HasValue)
            {
                var leDevice = group.FirstOrDefault(item => item.Id.StartsWith("BluetoothLE#", StringComparison.OrdinalIgnoreCase));
                if (leDevice != null)
                {
                    var gatt = await ReadGatt(leDevice.Id, !level.HasValue, !charging.HasValue);
                    level = level ?? gatt.Item1;
                    charging = charging ?? gatt.Item2;
                }
            }
            var name = string.IsNullOrWhiteSpace(device.Name) ? "Устройство Bluetooth" : device.Name;
            var kind = group.Select(BluetoothKind).FirstOrDefault(item => item != DeviceKind.Other);
            var connection = group.All(item => item.Id.StartsWith("BluetoothLE#", StringComparison.OrdinalIgnoreCase))
                ? "Bluetooth LE" : "Bluetooth";
            return new Reading(name, connection, level, kind: kind == DeviceKind.Other ? GuessDeviceKind(name) : kind,
                id: "bt:" + group.Key, charging: charging);
        }));
        var readings = DistinguishMatchingNames(snapshot.Usb.Concat(bluetooth));
        return new ScanResult(readings, classicDevices == null || leDevices == null);
    }

    internal static List<Reading> DistinguishMatchingNames(IEnumerable<Reading> readings)
    {
        return readings.OrderBy(item => item.Connection).ThenBy(item => item.Name).ThenBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .GroupBy(item => item.Connection + "\n" + item.Name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Count() == 1 ? group : group.Select((item, index) => new Reading(
                item.Name + " (" + (index + 1) + ")", item.Connection, item.Level, item.Status, item.Kind, item.Id, item.ProductCode,
                item.SampledAt, item.IsStale, item.Charging, item.UsbPowered)))
            .ToList();
    }

    private static DeviceKind BluetoothKind(DeviceInformation device)
    {
        return BluetoothKind(Property(device, AppearanceCategory) as ushort?, Property(device, AppearanceSubcategory) as ushort?,
            Property(device, ClassicMajorClass) as ushort?, Property(device, ClassicMinorClass) as ushort?);
    }

    internal static DeviceKind BluetoothKind(ushort? category, ushort? subtype, ushort? major, ushort? minor)
    {
        if (category == BluetoothLEAppearanceCategories.HumanInterfaceDevice)
        {
            if (subtype == BluetoothLEAppearanceSubcategories.Keyboard) return DeviceKind.Keyboard;
            if (subtype == BluetoothLEAppearanceSubcategories.Mouse) return DeviceKind.Mouse;
        }
        if (category == 0x25 && subtype >= 1 && subtype <= 4) return DeviceKind.Headphones; // Wearable Audio
        if (major == (ushort)BluetoothMajorClass.AudioVideo &&
            (minor == (ushort)BluetoothMinorClass.AudioVideoWearableHeadset ||
             minor == (ushort)BluetoothMinorClass.AudioVideoHeadphones)) return DeviceKind.Headphones;
        if (major == (ushort)BluetoothMajorClass.Peripheral && minor.HasValue)
        {
            // Bits 4 and 5 of the six-bit minor class describe the input device.
            if ((minor.Value & 0x30) == 0x10) return DeviceKind.Keyboard;
            if ((minor.Value & 0x30) == 0x20 && (minor.Value & 0x0f) == 0) return DeviceKind.Mouse;
        }
        return DeviceKind.Other;
    }

    internal static DeviceKind GuessDeviceKind(string name)
    {
        if (Regex.IsMatch(name, "mouse|мышь|x3pro|mx master|mx anywhere", RegexOptions.IgnoreCase)) return DeviceKind.Mouse;
        if (Regex.IsMatch(name, "headset|headphones|earbuds|buds|airpods|hyperx cloud|наушники", RegexOptions.IgnoreCase)) return DeviceKind.Headphones;
        if (Regex.IsMatch(name, "keyboard|клавиатура", RegexOptions.IgnoreCase)) return DeviceKind.Keyboard;
        return DeviceKind.Other;
    }

    private static async Task<IEnumerable<DeviceInformation>> Connected(string selector)
    {
        try
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                return await Complete(DeviceInformation.FindAllAsync(selector,
                    new[] { Address, Container, BatteryLife, ChargingState, AppearanceCategory, AppearanceSubcategory,
                        ClassicMajorClass, ClassicMinorClass },
                    DeviceInformationKind.AssociationEndpoint), timeout.Token);
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (OperationCanceledException) { return null; }
        catch (COMException) { return null; }
    }

    private static async Task<T> Complete<T>(IAsyncOperation<T> operation, CancellationToken token)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Completed = delegate(IAsyncOperation<T> finished, AsyncStatus status)
        {
            try { completion.TrySetResult(finished.GetResults()); }
            catch (Exception error) { completion.TrySetException(error); }
        };
        using (token.Register(delegate { completion.TrySetCanceled(); }))
        {
            try { return await completion.Task; }
            catch (OperationCanceledException)
            {
                operation.Cancel();
                throw;
            }
        }
    }

    private static object Property(DeviceInformation device, string key)
    {
        object value;
        return device.Properties.TryGetValue(key, out value) ? value : null;
    }

    private static string ContainerId(DeviceInformation device)
    {
        var container = Property(device, Container) as Guid?;
        return container.HasValue && container.Value != Guid.Empty ? container.Value.ToString() : null;
    }

    private static string DeviceAddress(DeviceInformation device)
    {
        var address = Property(device, Address) as string;
        if (!string.IsNullOrWhiteSpace(address)) return address.Replace(":", "").Replace("-", "");
        var match = Regex.Match(device.Id, @"(?:[0-9a-f]{2}:){5}[0-9a-f]{2}$", RegexOptions.IgnoreCase);
        return match.Success ? match.Value.Replace(":", "") : null;
    }

    private static int? Percent(object value)
    {
        int level;
        return value != null && int.TryParse(value.ToString(), out level) && level >= 0 && level <= 100 ? (int?)level : null;
    }

    private static async Task<Tuple<int?, bool?>> ReadGatt(string id, bool needLevel, bool needCharging)
    {
        var levels = new List<int>();
        bool? charging = null;
        try
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using (var device = await Complete(BluetoothLEDevice.FromIdAsync(id), timeout.Token))
            {
                if (device == null || device.ConnectionStatus != BluetoothConnectionStatus.Connected) return Tuple.Create<int?, bool?>(null, null);
                var services = await Complete(device.GetGattServicesForUuidAsync(BatteryService, BluetoothCacheMode.Cached), timeout.Token);
                if (services.Status != GattCommunicationStatus.Success) return Tuple.Create<int?, bool?>(null, null);
                try
                {
                    foreach (var service in services.Services)
                    {
                        if (needLevel)
                        {
                            var value = await ReadGattValue(service, BatteryLevel, timeout.Token);
                            if (value != null && value.Length == 1 && value[0] <= 100) levels.Add(value[0]);
                        }
                        if (needCharging && charging != true)
                        {
                            var state = DecodeGattCharge(await ReadGattValue(service, BatteryLevelStatus, timeout.Token));
                            charging = state ?? charging;
                        }
                    }
                }
                finally
                {
                    foreach (var service in services.Services) service.Dispose();
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (UnauthorizedAccessException) { }
        catch (COMException) { }
        return Tuple.Create(levels.Count == 0 ? (int?)null : levels.Min(), charging);
    }

    private static async Task<byte[]> ReadGattValue(GattDeviceService service, Guid uuid, CancellationToken token)
    {
        var result = await Complete(service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Cached), token);
        if (result.Status != GattCommunicationStatus.Success) return null;
        foreach (var item in result.Characteristics)
        {
            var value = await Complete(item.ReadValueAsync(BluetoothCacheMode.Uncached), token);
            if (value.Status != GattCommunicationStatus.Success || value.Value.Length > 32) continue;
            var bytes = new byte[value.Value.Length];
            using (var reader = DataReader.FromBuffer(value.Value)) reader.ReadBytes(bytes);
            return bytes;
        }
        return null;
    }

    internal static bool? DecodeGattCharge(byte[] status)
    {
        if (status == null || status.Length < 3 || (status[1] & 1) == 0) return null;
        int chargeState = (status[1] >> 5) & 3; // BAS 1.1 Battery Level Status, Power State bits 5–6.
        return chargeState == 0 ? (bool?)null : chargeState == 1;
    }
}

static partial class Native
{
    internal sealed class BatteryNode
    {
        public string Id;
        public Guid Container;
        public int Level;
        public bool? Charging;
    }

    public static List<BatteryNode> ReadBatteryProperties()
    {
        var result = new List<BatteryNode>();
        var battery = new PropertyKey("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 2);
        var batteryLife = new PropertyKey("49cd1f76-5626-4b17-a4e8-18b4aa1a2213", 10);
        var chargingState = new PropertyKey("49cd1f76-5626-4b17-a4e8-18b4aa1a2213", 11);
        var container = new PropertyKey("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
        var set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, 0x06); // Present, all classes
        if (set == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var data = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            var buffer = new byte[16];
            var id = new StringBuilder(256);
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref data); index++)
            {
                uint type, size;
                if (!SetupDiGetDevicePropertyW(set, ref data, ref battery, out type, buffer, buffer.Length, out size, 0) &&
                    !SetupDiGetDevicePropertyW(set, ref data, ref batteryLife, out type, buffer, buffer.Length, out size, 0)) continue;
                int level;
                if (type == 3 && size == 1) level = buffer[0]; // DEVPROP_TYPE_BYTE
                else if ((type == 6 || type == 7) && size == 4) level = BitConverter.ToInt32(buffer, 0);
                else continue;
                if (level < 0 || level > 100 || !SetupDiGetDeviceInstanceIdW(set, ref data, id, id.Capacity, IntPtr.Zero)) continue;
                var containerId = SetupDiGetDevicePropertyW(set, ref data, ref container, out type, buffer, buffer.Length, out size, 0)
                    && type == 13 && size == 16 ? new Guid(buffer) : Guid.Empty;
                bool? charging = SetupDiGetDevicePropertyW(set, ref data, ref chargingState, out type, buffer, buffer.Length, out size, 0)
                    && type == 3 && size == 1 ? Hardware.DecodeChargingState(buffer[0]) : null;
                result.Add(new BatteryNode { Id = id.ToString(), Container = containerId, Level = level, Charging = charging });
            }
            if (Marshal.GetLastWin32Error() != 259) throw new Win32Exception();
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    public static IEnumerable<Reading> ReadUsbDevices(List<BatteryNode> batteryNodes, ISet<string> receiverIds = null)
    {
        var result = receiverIds == null ? ReadUsbAudio(batteryNodes) : new Dictionary<string, Reading>(StringComparer.OrdinalIgnoreCase);
        Guid wiredContainer = Guid.Empty;
        var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mouseCollections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keyboardCollections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var name = "Беспроводная мышь";
        Guid hid;
        HidD_GetHidGuid(out hid);
        var set = SetupDiGetClassDevsW(ref hid, null, IntPtr.Zero, 0x12); // Present, device interfaces
        if (set == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var data = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, index, ref data); index++)
            {
                Guid container;
                var path = InterfacePath(set, ref data, out container);
                if (path == null || path.IndexOf("hid#vid_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var id = UsbId(container, path);
                if (handled.Contains(id)) continue;
                var productCode = UsbProductCode(path);
                var mouse = productCode == X3ReceiverProduct;
                var headset = productCode == "03F0:06BE" || productCode == "03F0:02CC";
                if (receiverIds != null && ((!mouse && !headset) || !receiverIds.Contains(id))) continue;
                if (productCode == WiredX3Product && path.IndexOf("&mi_02", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var wired = ReadWiredX3(path, id, container, batteryNodes);
                    if (wired != null)
                    {
                        result[id] = wired;
                        handled.Add(id);
                        wiredContainer = container;
                        continue;
                    }
                }
                if (!mouse && !headset)
                {
                    DeviceKind collectionKind;
                    var standard = ReadStandardHid(path, id, container, batteryNodes, out collectionKind);
                    if (collectionKind == DeviceKind.Mouse) mouseCollections.Add(id);
                    if (collectionKind == DeviceKind.Keyboard) keyboardCollections.Add(id);
                    if (standard != null)
                    {
                        Reading current;
                        result[id] = result.TryGetValue(id, out current) ? CombineUsbReadings(current, standard) : standard;
                    }
                    continue;
                }
                if (path.IndexOf(mouse ? "&mi_02" : "&mi_03", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (headset)
                    result[id] = new Reading("HyperX Cloud III S Wireless", "USB · 2,4 ГГц", null, "Канал заряда недоступен", DeviceKind.Headphones, id, productCode);
                using (var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, headset ? 0x40000000u : 0u, IntPtr.Zero))
                {
                    if (handle.IsInvalid)
                    {
                        if (mouse) result[id] = new Reading(name, "USB · 2,4 ГГц", null, "Приёмник недоступен", DeviceKind.Mouse, id, productCode);
                        continue;
                    }
                    IntPtr preparsed;
                    if (!HidD_GetPreparsedData(handle, out preparsed)) continue;
                    HidCaps caps;
                    try
                    {
                        if (HidP_GetCaps(preparsed, out caps) != 0x110000) continue;
                    }
                    finally { HidD_FreePreparsedData(preparsed); }
                    if (headset)
                    {
                        if (caps.UsagePage != 0x01C0 || caps.Usage != 1 || caps.InputLength < 7 || caps.OutputLength < 7) continue;
                        bool? charging;
                        var level = QueryHeadset(handle, caps, out charging);
                        result[id] = new Reading("HyperX Cloud III S Wireless", "USB · 2,4 ГГц", level == 255 ? null : level,
                            level == 255 ? "Гарнитура отключена от приёмника" : "Нет данных о заряде", DeviceKind.Headphones, id, productCode,
                            charging: charging);
                        handled.Add(id);
                        continue;
                    }
                    if (caps.UsagePage != 0xFFFF || caps.Usage != 2 || (caps.FeatureLength != 64 && caps.FeatureLength != 65)) continue;
                    var product = new byte[256];
                    string label = HidD_GetProductString(handle, product, product.Length) ? Encoding.Unicode.GetString(product).TrimEnd('\0').Trim() : "";
                    var mouseName = string.IsNullOrWhiteSpace(label) || label == "2.4G Wireless Mouse" ? name : label;
                    foreach (var reading in DecodeReceiver(ReadReceiverStatus(handle, caps.FeatureLength, receiverIds == null ? 4 : 1), mouseName, id, productCode))
                        result[reading.Id] = reading;
                    handled.Add(id);
                }
            }
            if (Marshal.GetLastWin32Error() != 259) throw new Win32Exception();
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        foreach (var reading in result.Values.Where(item => item.Kind == DeviceKind.Other).ToList())
        {
            bool mouse = mouseCollections.Contains(reading.Id);
            bool keyboard = keyboardCollections.Contains(reading.Id);
            if (mouse != keyboard)
                result[reading.Id] = new Reading(reading.Name, reading.Connection, reading.Level, reading.Status,
                    mouse ? DeviceKind.Mouse : DeviceKind.Keyboard, reading.Id, reading.ProductCode, charging: reading.Charging);
        }
        if (receiverIds == null && wiredContainer != Guid.Empty)
        {
            var wired = result.Values.Where(reading => reading.ProductCode == WiredX3Product && reading.UsbPowered).ToList();
            if (wired.Count == 1 && !result.Values.Any(reading => reading.ProductCode == X3ReceiverProduct && reading.Kind == DeviceKind.Mouse))
            {
                var receiverId = FindX3ReceiverAtCablePort(wiredContainer);
                if (receiverId != null && !result.ContainsKey(receiverId))
                {
                    result.Remove(wired[0].Id);
                    result.Add(receiverId, wired[0].WithId(receiverId));
                }
            }
        }
        return result.Values.ToList();
    }

    private static int? QueryHeadset(SafeFileHandle handle, HidCaps caps, out bool? charging)
    {
        charging = null;
        int? level = null;
        try
        {
            using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
            {
                var battery = QueryHeadsetReport(stream, caps, 0x06, 1200);
                if (battery <= 100 || battery == 255) level = battery;
                if (level.HasValue && level <= 100)
                {
                    var charge = QueryHeadsetReport(stream, caps, 0x48, 450);
                    charging = Hardware.DecodeChargingState(charge);
                }
            }
        }
        catch (IOException) { }
        catch (OperationCanceledException) { }
        return level;
    }

    private static byte? QueryHeadsetReport(FileStream stream, HidCaps caps, byte opcode, int timeoutMilliseconds)
    {
        // Cloud III S read-only commands 0x06 (battery) and 0x48 (charging).
        var request = new byte[caps.OutputLength];
        byte[] command = { 0x0C, 0x02, 0x03, 0x01, 0x00, opcode };
        command.CopyTo(request, 0);
        var reply = new byte[caps.InputLength];
        using (var timeout = new CancellationTokenSource(timeoutMilliseconds))
        {
            stream.WriteAsync(request, 0, request.Length, timeout.Token).GetAwaiter().GetResult();
            while (!timeout.IsCancellationRequested)
            {
                var length = stream.ReadAsync(reply, 0, reply.Length, timeout.Token).GetAwaiter().GetResult();
                if (length == 0) break;
                if (length >= 7 && command.SequenceEqual(reply.Take(command.Length))) return reply[6];
            }
        }
        return null;
    }

    private static byte[] ReadReceiverStatus(SafeFileHandle handle, int reportLength, int attempts)
    {
        var request = new byte[reportLength];
        // Rongyuan receiver status command, documented in BatteryTray's rongyuan provider.
        // Windows includes the leading report ID in FeatureReportByteLength.
        request[1] = 0xF7;
        var reply = new byte[reportLength];
        byte[] latest = null;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (!HidD_SetFeature(handle, request, request.Length)) break;
            Thread.Sleep(25);
            Array.Clear(reply, 0, reply.Length);
            if (HidD_GetFeature(handle, reply, reply.Length) && (reply[4] == 1 || reply[6] == 1 || reply[1] == 1))
            {
                latest = (byte[])reply.Clone();
                if ((reply[5] == 0 && ReceiverLevel(reply[3]).HasValue) ||
                    (reply[4] == 0 && ReceiverLevel(reply[2]).HasValue)) break;
            }
            if (attempt < attempts - 1) Thread.Sleep(400);
        }
        return latest;
    }

    internal static IEnumerable<Reading> DecodeReceiver(byte[] reply, string mouseName, string id, string productCode)
    {
        const string connection = "USB · 2,4 ГГц";
        bool mouseOnline = reply != null && reply[5] == 0;
        // The receiver retains both battery bytes while the paired devices are away.
        yield return new Reading(mouseName, connection, mouseOnline ? ReceiverLevel(reply[3]) : null,
            reply != null && !mouseOnline ? "Мышь спит или отключена" : "Нет данных о заряде", DeviceKind.Mouse, id, productCode);
        if (reply != null && reply[4] == 0)
            yield return new Reading("Беспроводная клавиатура", connection, ReceiverLevel(reply[2]),
                kind: DeviceKind.Keyboard, id: id + ":keyboard", productCode: productCode);
    }

    private static int? ReceiverLevel(byte value)
    {
        return value >= 1 && value <= 100 ? (int?)value : null;
    }

    private static string InterfacePath(IntPtr set, ref DeviceData data, out Guid container)
    {
        container = Guid.Empty;
        int size;
        SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out size, IntPtr.Zero);
        if (size < 8) return null;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            var device = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, size, out size, ref device)) return null;
            container = ReadContainer(set, ref device);
            return Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
        public PropertyKey(string format, uint id) { Format = new Guid(format); Id = id; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceData { public int Size; public Guid Class; public uint FlagsOrInstance; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct HidCaps { public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr cls, string enumerator, IntPtr window, uint flags);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid cls, string enumerator, IntPtr window, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceData data);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid cls, uint index, ref DeviceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref DeviceData data, IntPtr detail, int length, out int required, IntPtr device);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref DeviceData data, IntPtr detail, int length, out int required, ref DeviceData device);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref DeviceData data, StringBuilder id, int size, IntPtr required);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref DeviceData data, ref PropertyKey key, out uint type, byte[] buffer, int length, out uint required, int flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetProductString(SafeFileHandle handle, [Out] byte[] buffer, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] buffer, int length);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)] private static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] buffer, int length);
}
