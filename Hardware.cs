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

enum DeviceKind { Other, Mouse, Headphones, Keyboard, Gamepad, Speaker, Stylus, Phone, Watch }

sealed class Reading
{
    public readonly string Name, Connection, Status, Id, ProductCode;
    public readonly int? Level;
    public readonly DeviceKind Kind;
    public readonly DateTimeOffset? SampledAt;
    public readonly bool IsStale;
    public readonly bool? Charging;
    public readonly bool UsbPowered, Approximate;

    public Reading(string name, string connection, int? level, string status = "Нет данных о заряде", DeviceKind kind = DeviceKind.Other,
                   string id = null, string productCode = null, DateTimeOffset? sampledAt = null, bool isStale = false,
                   bool? charging = null, bool usbPowered = false, bool approximate = false)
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
        Charging = charging;
        UsbPowered = usbPowered;
        Approximate = approximate;
    }

    public string PercentText
    {
        get { return Level.HasValue ? (Approximate ? "≈" : "") + Level.Value + "%" : "—"; }
    }

    public string ConnectionLabel
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Connection)) return "Подключение не определено";
            if (Connection.StartsWith("Bluetooth", StringComparison.OrdinalIgnoreCase)) return "Bluetooth";
            switch (Connection)
            {
                case "USB · 2,4 ГГц":
                case "USB · приёмник": return "USB‑приёмник";
                case "USB · кабель": return "USB‑кабель";
                case "USB · аудио":
                case "USB · HID": return "USB";
                default: return Connection;
            }
        }
    }

    public Reading WithSample(int level, DateTimeOffset sampledAt, bool isStale, bool? approximate = null)
    {
        return new Reading(Name, Connection, level, Status, Kind, Id, ProductCode, sampledAt, isStale, Charging, UsbPowered,
            approximate ?? Approximate);
    }

    public Reading WithoutFreshTelemetry()
    {
        return new Reading(Name, Connection, Level, "Ожидание обновления", Kind, Id, ProductCode, SampledAt, Level.HasValue,
            approximate: Approximate);
    }

    public Reading WithName(string name)
    {
        return new Reading(name, Connection, Level, Status, Kind, Id, ProductCode, SampledAt, IsStale, Charging, UsbPowered, Approximate);
    }

    public Reading WithId(string id)
    {
        return new Reading(Name, Connection, Level, Status, Kind, id, ProductCode, SampledAt, IsStale, Charging, UsbPowered, Approximate);
    }

    public string SampleTime
    {
        get { return SampledAt.HasValue ? SampledAt.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") : ""; }
    }
}

sealed class ScanResult
{
    public readonly List<Reading> Readings;
    public readonly bool BluetoothUnavailable, WindowsDevicesUnavailable;

    public ScanResult(List<Reading> readings, bool bluetoothUnavailable, bool windowsDevicesUnavailable)
    {
        Readings = readings;
        BluetoothUnavailable = bluetoothUnavailable;
        WindowsDevicesUnavailable = windowsDevicesUnavailable;
    }

    public string StatusMessage
    {
        get
        {
            if (BluetoothUnavailable && WindowsDevicesUnavailable) return "Проверка устройств завершилась частично";
            if (WindowsDevicesUnavailable) return "Часть данных Windows недоступна";
            return BluetoothUnavailable ? "Часть данных Bluetooth недоступна" : null;
        }
    }
}

static class Hardware
{
    private const string Address = "System.Devices.Aep.DeviceAddress";
    private const string Container = "System.Devices.ContainerId";
    private const string AssociationContainer = "System.Devices.Aep.ContainerId";
    private const string BatteryLife = "System.Devices.BatteryLife";
    private const string ChargingState = "System.Devices.ChargingState";
    private const string AppearanceCategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Category";
    private const string AppearanceSubcategory = "System.Devices.Aep.Bluetooth.Le.Appearance.Subcategory";
    private const string ClassicMajorClass = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string ClassicMinorClass = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private static readonly Regex BluetoothInstanceAddress = new Regex(@"(?<![0-9a-f])[0-9a-f]{12}(?![0-9a-f])", RegexOptions.IgnoreCase);
    private static readonly Regex EndpointAddress = new Regex(@"(?:[0-9a-f]{2}:){5}[0-9a-f]{2}$", RegexOptions.IgnoreCase);
    private static readonly Guid LocalComputerContainer = new Guid("00000000-0000-0000-ffff-ffffffffffff");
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
            bool windowsDevicesUnavailable = false;
            var nodes = new List<Native.BatteryNode>();
            IEnumerable<Reading> usb = new Reading[0];
            try { nodes = Native.ReadBatteryProperties(); }
            catch (Win32Exception) { windowsDevicesUnavailable = true; }
            try { usb = Native.ReadUsbDevices(nodes); }
            catch (Win32Exception) { windowsDevicesUnavailable = true; }
            return new { BatteryNodes = nodes, Usb = usb, WindowsDevicesUnavailable = windowsDevicesUnavailable };
        });
        var classic = Connected(() => BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        var le = Connected(() => BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        await Task.WhenAll(classic, le, native);
        var snapshot = await native;
        var classicDevices = await classic;
        var leDevices = await le;
        var endpoints = (classicDevices ?? Enumerable.Empty<DeviceInformation>()).Select(device => new BluetoothEndpoint(device, false))
            .Concat((leDevices ?? Enumerable.Empty<DeviceInformation>()).Select(device => new BluetoothEndpoint(device, true)));
        var groups = GroupBluetoothEndpoints(endpoints);
        var bluetooth = await Task.WhenAll(groups.Select(group => ReadBluetooth(group, snapshot.BatteryNodes)));
        var readings = await Task.Run(() =>
        {
            var usb = UsbBatterySources.Merge(snapshot.Usb, BatteryTrayBackend.Read());
            usb = UsbBatterySources.Merge(usb, HeadsetControlBackend.Read(usb));
            return DistinguishMatchingNames(GamingBattery.Merge(usb.Concat(bluetooth)));
        });
        return new ScanResult(readings, classicDevices == null || leDevices == null, snapshot.WindowsDevicesUnavailable);
    }

    private sealed class BluetoothEndpoint
    {
        public readonly DeviceInformation Device;
        public readonly string MacAddress;
        public readonly Guid? PnpContainer, EndpointContainer;
        public readonly bool LowEnergy;

        public BluetoothEndpoint(DeviceInformation device, bool lowEnergy)
        {
            Device = device;
            MacAddress = DeviceAddress(device);
            PnpContainer = ValidContainer(Property(device, Container));
            EndpointContainer = ValidContainer(Property(device, AssociationContainer));
            LowEnergy = lowEnergy;
        }
    }

    private static IEnumerable<List<BluetoothEndpoint>> GroupBluetoothEndpoints(IEnumerable<BluetoothEndpoint> endpoints)
    {
        var groups = new List<List<BluetoothEndpoint>>();
        foreach (var endpoint in endpoints)
        {
            // One endpoint can connect groups that Windows identified by different keys.
            var matches = groups.Where(group => group.Any(other =>
                (endpoint.MacAddress != null && string.Equals(endpoint.MacAddress, other.MacAddress, StringComparison.OrdinalIgnoreCase)) ||
                (endpoint.PnpContainer.HasValue && endpoint.PnpContainer == other.PnpContainer) ||
                (endpoint.EndpointContainer.HasValue && endpoint.EndpointContainer == other.EndpointContainer) ||
                string.Equals(endpoint.Device.Id, other.Device.Id, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0)
            {
                groups.Add(new List<BluetoothEndpoint> { endpoint });
                continue;
            }
            var combined = matches[0];
            foreach (var match in matches.Skip(1))
            {
                combined.AddRange(match);
                groups.Remove(match);
            }
            combined.Add(endpoint);
        }
        return groups;
    }

    private static async Task<Reading> ReadBluetooth(List<BluetoothEndpoint> endpoints, List<Native.BatteryNode> batteryNodes)
    {
        var name = endpoints.Select(endpoint => endpoint.Device.Name).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
            "Устройство Bluetooth";
        var kind = endpoints.Select(endpoint => BluetoothKind(endpoint.Device)).FirstOrDefault(value => value != DeviceKind.Other);
        var addresses = new HashSet<string>(endpoints.Select(endpoint => endpoint.MacAddress).Where(value => value != null),
            StringComparer.OrdinalIgnoreCase);
        var containers = new HashSet<Guid>(endpoints.Select(endpoint => endpoint.PnpContainer)
            .Where(value => value.HasValue).Select(value => value.Value));
        var level = endpoints.Select(endpoint => Percent(Property(endpoint.Device, BatteryLife))).FirstOrDefault(value => value.HasValue);
        var charging = endpoints.Select(endpoint => DecodeChargingState(Property(endpoint.Device, ChargingState)))
            .FirstOrDefault(value => value.HasValue);
        if (!level.HasValue || !charging.HasValue)
        {
            var node = batteryNodes.FirstOrDefault(item => containers.Contains(item.Container)) ??
                batteryNodes.FirstOrDefault(item => item.Id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) &&
                    BluetoothInstanceAddress.Matches(item.Id).Cast<Match>().Any(match => addresses.Contains(match.Value)));
            if (node != null)
            {
                level = level ?? node.Level;
                charging = charging ?? node.Charging;
            }
        }
        if ((!level.HasValue || !charging.HasValue) && endpoints.Any(endpoint => endpoint.LowEnergy))
        {
            var ids = endpoints.Where(endpoint => endpoint.LowEnergy).Select(endpoint => endpoint.Device.Id).Distinct(StringComparer.OrdinalIgnoreCase);
            var samples = new List<Tuple<int?, bool?>>();
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            {
                foreach (var id in ids)
                {
                    if (timeout.IsCancellationRequested) break;
                    samples.Add(await ReadGatt(id, !level.HasValue, !charging.HasValue, timeout.Token));
                }
            }
            var gatt = CombineGattSamples(samples);
            level = level ?? gatt.Item1;
            charging = charging ?? gatt.Item2;
        }
        var key = endpoints.Select(endpoint => endpoint.MacAddress).FirstOrDefault(value => value != null) ??
            ContainerKey(endpoints[0].PnpContainer) ?? ContainerKey(endpoints[0].EndpointContainer) ?? endpoints[0].Device.Id;
        var connection = endpoints.All(endpoint => endpoint.LowEnergy) ? "Bluetooth LE" : "Bluetooth";
        return new Reading(name, connection, level, kind: kind == DeviceKind.Other ? GuessDeviceKind(name) : kind,
            id: "bt:" + key, charging: charging);
    }

    internal static List<Reading> DistinguishMatchingNames(IEnumerable<Reading> readings)
    {
        return readings.OrderBy(item => item.Connection).ThenBy(item => item.Name).ThenBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .GroupBy(item => item.Connection + "\n" + item.Name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.Count() == 1 ? group : group.Select((item, index) => item.WithName(
                item.Name + " (" + (index + 1) + ")")))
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
            if (subtype == 3 || subtype == 4) return DeviceKind.Gamepad;
            if (subtype == 5 || subtype == 7) return DeviceKind.Stylus;
        }
        if (category == 0x01) return DeviceKind.Phone;
        if (category == 0x03) return DeviceKind.Watch;
        if (category == 0x21 && subtype >= 1 && subtype <= 5) return DeviceKind.Speaker; // Audio Sink
        if (category == 0x25 && subtype >= 1 && subtype <= 4) return DeviceKind.Headphones; // Wearable Audio
        if (major == (ushort)BluetoothMajorClass.Phone) return DeviceKind.Phone;
        if (major == (ushort)BluetoothMajorClass.Wearable && minor == (ushort)BluetoothMinorClass.WearableWristwatch) return DeviceKind.Watch;
        if (major == (ushort)BluetoothMajorClass.AudioVideo)
        {
            if (minor == (ushort)BluetoothMinorClass.AudioVideoWearableHeadset ||
                minor == (ushort)BluetoothMinorClass.AudioVideoHeadphones) return DeviceKind.Headphones;
            if (minor == (ushort)BluetoothMinorClass.AudioVideoLoudspeaker) return DeviceKind.Speaker;
        }
        if (major == (ushort)BluetoothMajorClass.Peripheral && minor.HasValue)
        {
            // Bits 4 and 5 of the six-bit minor class describe the input device.
            if ((minor.Value & 0x30) == 0x10) return DeviceKind.Keyboard;
            if ((minor.Value & 0x30) == 0x20 && (minor.Value & 0x0f) == 0) return DeviceKind.Mouse;
            int peripheralType = minor.Value & 0x0f;
            if (peripheralType == 1 || peripheralType == 2) return DeviceKind.Gamepad;
            if (peripheralType == 5 || peripheralType == 7) return DeviceKind.Stylus;
        }
        return DeviceKind.Other;
    }

    internal static DeviceKind GuessDeviceKind(string name)
    {
        if (Regex.IsMatch(name, "mouse|мышь|x3pro|mx master|mx anywhere", RegexOptions.IgnoreCase)) return DeviceKind.Mouse;
        if (Regex.IsMatch(name, @"headset|headphones|earbuds|buds|airpods|hyperx cloud|\bg321\b|наушники|гарнитура", RegexOptions.IgnoreCase)) return DeviceKind.Headphones;
        if (Regex.IsMatch(name, "keyboard|клавиатура", RegexOptions.IgnoreCase)) return DeviceKind.Keyboard;
        if (Regex.IsMatch(name, "gamepad|joystick|dualsense|dualshock|joy-con|wireless controller|xbox.*controller|геймпад", RegexOptions.IgnoreCase)) return DeviceKind.Gamepad;
        if (Regex.IsMatch(name, "speaker|soundbar|колонка|саундбар", RegexOptions.IgnoreCase)) return DeviceKind.Speaker;
        if (Regex.IsMatch(name, @"\bstylus\b|\b(?:surface|digital) pen\b|стилус", RegexOptions.IgnoreCase)) return DeviceKind.Stylus;
        if (Regex.IsMatch(name, @"\b(?:smartphone|iphone)\b|смартфон", RegexOptions.IgnoreCase)) return DeviceKind.Phone;
        if (Regex.IsMatch(name, @"\b(?:smartwatch|apple watch|galaxy watch)\b|смарт[- ]часы", RegexOptions.IgnoreCase)) return DeviceKind.Watch;
        return DeviceKind.Other;
    }

    private static async Task<IEnumerable<DeviceInformation>> Connected(Func<string> selector)
    {
        try
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                return await Complete(DeviceInformation.FindAllAsync(selector(),
                    new[] { Address, Container, AssociationContainer, BatteryLife, ChargingState, AppearanceCategory, AppearanceSubcategory,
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

    private static Guid? ValidContainer(object value)
    {
        var container = value as Guid?;
        return container == Guid.Empty || container == LocalComputerContainer ? null : container;
    }

    private static string ContainerKey(Guid? value)
    {
        return value.HasValue ? value.Value.ToString() : null;
    }

    private static string DeviceAddress(DeviceInformation device)
    {
        var address = Property(device, Address) as string;
        var normalized = NormalizeAddress(address);
        return normalized ?? NormalizeAddress(EndpointAddress.Match(device.Id).Value);
    }

    internal static string NormalizeAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        address = address.Trim().Replace(":", "").Replace("-", "");
        return address != "000000000000" && address.Length == 12 && address.All(Uri.IsHexDigit) ? address : null;
    }

    private static int? Percent(object value)
    {
        int level;
        return value != null && int.TryParse(value.ToString(), out level) && level >= 0 && level <= 100 ? (int?)level : null;
    }

    private static async Task<Tuple<int?, bool?>> ReadGatt(string id, bool needLevel, bool needCharging, CancellationToken token)
    {
        var samples = new List<Tuple<int?, bool?>>();
        try
        {
            using (var device = await Complete(BluetoothLEDevice.FromIdAsync(id), token))
            {
                if (device == null || device.ConnectionStatus != BluetoothConnectionStatus.Connected) return Tuple.Create<int?, bool?>(null, null);
                var services = await Complete(device.GetGattServicesForUuidAsync(BatteryService, BluetoothCacheMode.Cached), token);
                if (services.Status != GattCommunicationStatus.Success) return Tuple.Create<int?, bool?>(null, null);
                try
                {
                    foreach (var service in services.Services)
                    {
                        if (token.IsCancellationRequested) break;
                        samples.Add(await ReadGattBattery(service, needLevel, needCharging, token));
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
        return CombineGattSamples(samples);
    }

    internal static Tuple<int?, bool?> CombineGattSamples(IEnumerable<Tuple<int?, bool?>> samples)
    {
        var batteries = samples.ToList();
        int? lowest = batteries.Min(item => item.Item1);
        // When we show the lowest level, the charge status refers to that battery.
        var charging = batteries.Where(item => item.Item1 == lowest && item.Item2.HasValue).Select(item => item.Item2.Value).ToList();
        return Tuple.Create(lowest, charging.Count == 0 ? (bool?)null : charging.All(value => value));
    }

    private static async Task<Tuple<int?, bool?>> ReadGattBattery(GattDeviceService service, bool needLevel, bool needCharging,
        CancellationToken token)
    {
        int? level = null;
        bool? charging = null;
        try
        {
            if (needLevel)
            {
                var value = await ReadGattValue(service, BatteryLevel, token);
                if (value != null && value.Length == 1 && value[0] <= 100) level = value[0];
            }
            if (needCharging || (needLevel && !level.HasValue))
            {
                var status = await ReadGattValue(service, BatteryLevelStatus, token);
                int? statusLevel;
                var present = DecodeGattStatus(status, out statusLevel, out charging);
                if (present == false) level = null;
                else if (needLevel) level = level ?? statusLevel;
            }
        }
        catch (OperationCanceledException) { }
        return Tuple.Create(level, charging);
    }

    private static async Task<byte[]> ReadGattValue(GattDeviceService service, Guid uuid, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var result = await Complete(service.GetCharacteristicsForUuidAsync(uuid, BluetoothCacheMode.Cached), token);
            if (result.Status != GattCommunicationStatus.Success) return null;
            foreach (var item in result.Characteristics)
            {
                if ((item.CharacteristicProperties & GattCharacteristicProperties.Read) == 0) continue;
                token.ThrowIfCancellationRequested();
                var value = await Complete(item.ReadValueAsync(BluetoothCacheMode.Uncached), token);
                if (value.Status != GattCommunicationStatus.Success || value.Value == null || value.Value.Length > 32) continue;
                var bytes = new byte[value.Value.Length];
                using (var reader = DataReader.FromBuffer(value.Value)) reader.ReadBytes(bytes);
                return bytes;
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (COMException) { }
        return null;
    }

    internal static bool? DecodeGattStatus(byte[] status, out int? level, out bool? charging)
    {
        level = null;
        charging = null;
        if (status == null || status.Length < 3) return null;
        // BAS 1.1 uses an optional two-byte Identifier before the optional percentage.
        int levelOffset = (status[0] & 1) == 0 ? 3 : 5;
        bool hasLevel = (status[0] & 2) != 0;
        int expectedLength = levelOffset + (hasLevel ? 1 : 0) + ((status[0] & 4) != 0 ? 1 : 0);
        if (status.Length < expectedLength) return null;
        if ((status[1] & 1) == 0) return false;
        int chargeState = (status[1] >> 5) & 3;
        charging = chargeState == 0 ? (bool?)null : chargeState == 1;
        if (hasLevel && status[levelOffset] <= 100) level = status[levelOffset];
        return true;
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
        public string Name;
    }

    public static List<BatteryNode> ReadBatteryProperties()
    {
        var result = new List<BatteryNode>();
        var battery = new PropertyKey("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 2);
        var batteryLife = new PropertyKey("49cd1f76-5626-4b17-a4e8-18b4aa1a2213", 10);
        var chargingState = new PropertyKey("49cd1f76-5626-4b17-a4e8-18b4aa1a2213", 11);
        var set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, 0x06); // Present, all classes
        if (set == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var data = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            var buffer = new byte[16];
            var id = new StringBuilder(256);
            for (uint index = 0; SetupDiEnumDeviceInfo(set, index, ref data); index++)
            {
                var level = ReadInteger(set, ref data, batteryLife, buffer);
                if (!level.HasValue || level < 0 || level > 100) level = ReadInteger(set, ref data, battery, buffer);
                if (!level.HasValue || level < 0 || level > 100 ||
                    !SetupDiGetDeviceInstanceIdW(set, ref data, id, id.Capacity, IntPtr.Zero)) continue;
                var containerId = ReadContainer(set, ref data);
                var charging = Hardware.DecodeChargingState(ReadInteger(set, ref data, chargingState, buffer));
                result.Add(new BatteryNode
                {
                    Id = id.ToString(), Container = containerId, Level = level.Value, Charging = charging,
                    Name = ReadDeviceName(set, ref data)
                });
            }
            if (Marshal.GetLastWin32Error() != 259) throw new Win32Exception();
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    private static int? ReadInteger(IntPtr set, ref DeviceData data, PropertyKey key, byte[] buffer)
    {
        uint type, size;
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buffer, buffer.Length, out size, 0)) return null;
        if (type == 3 && size == 1) return buffer[0]; // DEVPROP_TYPE_BYTE
        if ((type == 6 || type == 7) && size == 4) return BitConverter.ToInt32(buffer, 0);
        return null;
    }

    public static IEnumerable<Reading> ReadUsbDevices(List<BatteryNode> batteryNodes, ISet<string> receiverIds = null)
    {
        var result = receiverIds == null ? ReadUsbAudio(batteryNodes) : new Dictionary<string, Reading>(StringComparer.OrdinalIgnoreCase);
        Guid wiredContainer = Guid.Empty;
        var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collectionKinds = new Dictionary<string, HashSet<DeviceKind>>(StringComparer.OrdinalIgnoreCase);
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
                string instance;
                var path = InterfacePath(set, ref data, out container, out instance);
                if (path == null || path.IndexOf("hid#vid_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var id = UsbId(container, instance ?? path);
                if (handled.Contains(id)) continue;
                var productCode = UsbProductCode(path);
                var mouse = productCode == X3ReceiverProduct;
                var headset = productCode == "03F0:06BE" || productCode == "03F0:02CC";
                var g321 = productCode == G321Product;
                if (receiverIds != null && ((!mouse && !headset) || !receiverIds.Contains(id))) continue;
                Reading currentVendor;
                result.TryGetValue(id, out currentVendor);
                if (g321 || currentVendor == null || !currentVendor.Level.HasValue)
                {
                    var vendor = ReadKnownReceiver(path, id, productCode);
                    if (g321 && vendor != null && vendor.Level.HasValue)
                    {
                        result[id] = currentVendor == null ? vendor : CombineUsbReadings(vendor, currentVendor);
                        handled.Add(id);
                        continue;
                    }
                    if (vendor != null && (currentVendor == null || vendor.Level.HasValue || vendor.Charging == true ||
                        currentVendor.Connection == "USB · аудио" || (g321 && !currentVendor.Level.HasValue)))
                        result[id] = vendor;
                }
                if (productCode == WiredX3Product && path.IndexOf("&mi_02", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var wired = ReadWiredX3(path, id, instance, container, batteryNodes);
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
                    // This XInput identity is shared. Reading the generic gamepad collection can interrupt input.
                    if (productCode == "2DC8:310B") continue;
                    DeviceKind collectionKind;
                    var standard = ReadStandardHid(path, id, instance, container, batteryNodes, out collectionKind);
                    if (collectionKind != DeviceKind.Other)
                    {
                        HashSet<DeviceKind> kinds;
                        if (!collectionKinds.TryGetValue(id, out kinds))
                            collectionKinds.Add(id, kinds = new HashSet<DeviceKind>());
                        kinds.Add(collectionKind);
                    }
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
        if (receiverIds == null)
        {
            AddWindowsUsbReadings(result, batteryNodes);
            var logitech = ReadLogitechBatteries();
            foreach (var receiver in result.Values.Where(reading => IsLogitechBatteryReceiver(reading.ProductCode) &&
                !reading.Level.HasValue && logitech.Any(device =>
                    device.Id.StartsWith(reading.Id + ":logi:", StringComparison.OrdinalIgnoreCase))).ToList())
                result.Remove(receiver.Id);
            foreach (var device in logitech)
            {
                Reading existing;
                if (device.Level.HasValue || !result.TryGetValue(device.Id, out existing) || !existing.Level.HasValue)
                    result[device.Id] = device;
            }
        }
        foreach (var reading in result.Values.Where(item => item.Kind == DeviceKind.Other).ToList())
        {
            HashSet<DeviceKind> kinds;
            if (collectionKinds.TryGetValue(reading.Id, out kinds) && kinds.Count == 1)
                result[reading.Id] = new Reading(reading.Name, reading.Connection, reading.Level, reading.Status,
                    kinds.Single(), reading.Id, reading.ProductCode, reading.SampledAt, reading.IsStale,
                    reading.Charging, reading.UsbPowered, reading.Approximate);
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

    private static Reading ReadKnownReceiver(string path, string id, string productCode)
    {
        try
        {
            if (IsBarracudaReceiver(productCode)) return TryReadRazerBattery(path, id, productCode);
            if (IsExtendedReceiver(productCode)) return TryReadExtendedReceiver(path, id, productCode);
            if (IsAdditionalReceiver(productCode)) return TryReadAdditionalReceiver(path, id, productCode);
            if (productCode == DarkrimProduct) return ReadDarkrimBattery(path, id);
            if (productCode == IcarusProduct) return ReadIcarusBattery(path, id);
            if (productCode == G321Product) return TryReadG321Battery(path, id);
            return TryReadMoreHeadsetBattery(path, id, productCode) ?? TryReadMorePeripheralBattery(path, id, productCode);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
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

    private static string InterfacePath(IntPtr set, ref DeviceData data, out Guid container, out string instance)
    {
        container = Guid.Empty;
        instance = null;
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
            var path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
            if (path != null && path.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase))
            {
                var id = new StringBuilder(256);
                if (SetupDiGetDeviceInstanceIdW(set, ref device, id, id.Capacity, IntPtr.Zero)) instance = id.ToString();
                if (container == Guid.Empty) instance = FindUsbRootInstance(device.FlagsOrInstance) ?? instance;
            }
            return path;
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

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct HidCaps
    {
        [FieldOffset(0)] public ushort Usage;
        [FieldOffset(2)] public ushort UsagePage;
        [FieldOffset(4)] public ushort InputLength;
        [FieldOffset(6)] public ushort OutputLength;
        [FieldOffset(8)] public ushort FeatureLength;
        [FieldOffset(46)] public ushort InputButtonCount;
        [FieldOffset(48)] public ushort InputValueCount;
        [FieldOffset(58)] public ushort FeatureButtonCount;
        [FieldOffset(60)] public ushort FeatureValueCount;
    }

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
