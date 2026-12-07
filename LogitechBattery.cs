using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static partial class Native
{
    private const byte LogitechShortReport = 0x10;
    private const byte LogitechLongReport = 0x11;
    private const ushort LogitechDeviceInfo = 0x0003;
    private const ushort LogitechDeviceName = 0x0005;
    private const ushort LogitechBatteryLevel = 0x1000;
    private const ushort LogitechBatteryVoltage = 0x1001;
    private const ushort LogitechUnifiedBattery = 0x1004;
    private const string SuperstrikeReceiver = "046D:C54F";
    private const string SuperstrikeCable = "046D:C0A9";

    // Receiver identities registered by Solaar (base_usb.py) and BatteryHub's HID++ receiver table.
    private static readonly HashSet<string> LogitechLightspeed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "046D:C539", "046D:C53A", "046D:C53D", "046D:C53F", "046D:C541", "046D:C545",
        "046D:C547", "046D:C54D", SuperstrikeReceiver
    };

    internal static bool IsLogitechBatteryReceiver(string product)
    {
        return product == "046D:C548" || product == "046D:C52B" || product == "046D:C532" ||
            LogitechLightspeed.Contains(product);
    }

    private static string LogitechConnection(string product)
    {
        if (product == SuperstrikeCable) return "USB · кабель";
        if (product == "046D:C548") return "USB · Logi Bolt";
        return LogitechLightspeed.Contains(product) ? "USB · LIGHTSPEED" : "USB · Unifying";
    }

    internal static List<Reading> ReadLogitechBatteries()
    {
        var receivers = FindLogitechReceivers();
        var results = Task.WhenAll(receivers.Select(ReadLogitechReceiver)).GetAwaiter().GetResult();
        return results.SelectMany(readings => readings).ToList();
    }

    private static IEnumerable<LogitechReceiver> FindLogitechReceivers()
    {
        var receivers = new Dictionary<string, LogitechReceiver>(StringComparer.OrdinalIgnoreCase);
        Guid hid;
        HidD_GetHidGuid(out hid);
        var set = SetupDiGetClassDevsW(ref hid, null, IntPtr.Zero, 0x12);
        if (set == new IntPtr(-1)) return receivers.Values;
        try
        {
            var data = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, index, ref data); index++)
            {
                Guid container;
                string instance;
                var path = InterfacePath(set, ref data, out container, out instance);
                if (path == null || !path.StartsWith(@"\\?\hid#vid_046d&pid_", StringComparison.OrdinalIgnoreCase)) continue;
                var product = UsbProductCode(path);
                if ((!IsLogitechBatteryReceiver(product) && product != SuperstrikeCable) || (container == Guid.Empty &&
                    (instance == null || !instance.StartsWith(@"USB\VID_046D&PID_", StringComparison.OrdinalIgnoreCase)))) continue;

                using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    IntPtr preparsed;
                    if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) continue;
                    HidCaps caps;
                    try
                    {
                        if (HidP_GetCaps(preparsed, out caps) != 0x110000) continue;
                    }
                    finally { HidD_FreePreparsedData(preparsed); }
                    int report = LogitechCollection(product, caps.UsagePage, caps.Usage, caps.InputLength, caps.OutputLength);
                    if (report == 0) continue;

                    var id = UsbId(container, instance);
                    var key = id + ":" + product;
                    LogitechReceiver receiver;
                    if (!receivers.TryGetValue(key, out receiver))
                        receivers.Add(key, receiver = new LogitechReceiver { Id = id, Product = product });
                    bool normalCollection = caps.UsagePage == 0xFF00;
                    if (report == 7)
                    {
                        if (receiver.ShortPath == null || normalCollection) receiver.ShortPath = path;
                    }
                    else if (receiver.LongPath == null ||
                        (caps.OutputLength == 20 && !receiver.LongCanWrite) ||
                        (normalCollection && !receiver.LongIsStandard && (caps.OutputLength == 20) == receiver.LongCanWrite))
                    {
                        receiver.LongPath = path;
                        receiver.LongCanWrite = caps.OutputLength == 20;
                        receiver.LongIsStandard = normalCollection;
                    }
                }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return receivers.Values.Where(receiver => receiver.LongPath != null &&
            (receiver.ShortPath != null || receiver.LongCanWrite));
    }

    internal static int LogitechCollection(string product, ushort page, ushort usage, ushort input, ushort output)
    {
        bool alternate = page == 0xFF43 && (product == SuperstrikeReceiver || product == SuperstrikeCable);
        if (page != 0xFF00 && !alternate) return 0;
        if (usage == (alternate ? 0x0301 : 1) && input == 7 && output == 7) return 7;
        if (usage == (alternate ? 0x0302 : 2) && input == 20) return 20;
        return 0;
    }

    private sealed class LogitechReceiver
    {
        public string Id, Product, ShortPath, LongPath;
        public bool LongCanWrite, LongIsStandard;
    }

    private static async Task<List<Reading>> ReadLogitechReceiver(LogitechReceiver receiver)
    {
        var readings = new List<Reading>();
        using (var shortHandle = receiver.ShortPath == null ? null :
            CreateFileW(receiver.ShortPath, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            bool hasShort = shortHandle != null && !shortHandle.IsInvalid;
            if (!hasShort && !receiver.LongCanWrite) return readings;
            try
            {
                using (var longHandle = CreateFileW(receiver.LongPath, hasShort ? 0x80000000u : 0xC0000000u,
                    3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
                using (var shortStream = hasShort ? new FileStream(shortHandle, FileAccess.ReadWrite, 1, true) : null)
                using (var budget = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
                {
                    if (longHandle.IsInvalid) return readings;
                    using (var longStream = new FileStream(longHandle, hasShort ? FileAccess.Read : FileAccess.ReadWrite, 1, true))
                    {
                        var channel = new LogitechChannel(shortStream, longStream, budget.Token);
                        int first = receiver.Product == SuperstrikeCable ? 0xFF : 1;
                        // C54F exposes its mouse as a single HID++ passthrough slot.
                        int last = receiver.Product == SuperstrikeReceiver ? 1 : receiver.Product == SuperstrikeCable ? 0xFF : 6;
                        for (int slot = first; slot <= last && !budget.IsCancellationRequested; slot++)
                        {
                            var reading = await ReadLogitechSlot(channel, receiver, (byte)slot).ConfigureAwait(false);
                            if (reading != null) readings.Add(reading);
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return readings;
    }

    private static async Task<Reading> ReadLogitechSlot(LogitechChannel channel, LogitechReceiver receiver, byte slot)
    {
        var ping = await channel.Request(slot, 0, 1, 0, 0, 0x53).ConfigureAwait(false);
        if (ping == null || ping[0] < 2 || ping[2] != 0x53) return null;

        var sample = await ReadLogitechCharge(channel, slot).ConfigureAwait(false);
        byte names = await channel.FindFeature(slot, LogitechDeviceName).ConfigureAwait(false);
        var name = names == 0 ? null : await ReadLogitechName(channel, slot, names).ConfigureAwait(false);
        byte[] type = names == 0 ? null : await channel.Request(slot, names, 2).ConfigureAwait(false);
        bool wired = receiver.Product == SuperstrikeCable;
        bool superstrike = wired || receiver.Product == SuperstrikeReceiver;
        var kind = superstrike ? DeviceKind.Mouse : type == null ? Hardware.GuessDeviceKind(name ?? "") : LogitechKind(type[0], name);

        byte infoFeature = await channel.FindFeature(slot, LogitechDeviceInfo).ConfigureAwait(false);
        var info = infoFeature == 0 ? null : await channel.Request(slot, infoFeature, 0).ConfigureAwait(false);
        var identity = wired ? receiver.Id : LogitechIdentity(receiver.Id, slot, name, info);
        var label = name ?? (superstrike ? "Logitech G PRO X3 SUPERSTRIKE" :
            "Пристрій Logitech (" + slot.ToString(CultureInfo.InvariantCulture) + ")");
        return new Reading(label, LogitechConnection(receiver.Product), sample == null ? null : sample.Level,
            sample == null ? "Пристрій не повідомив рівень заряду" : sample.Status, kind, identity, receiver.Product,
            charging: sample == null ? null : sample.Charging, usbPowered: wired);
    }

    private static async Task<LogitechCharge> ReadLogitechCharge(LogitechChannel channel, byte slot)
    {
        LogitechCharge unifiedSample = null;
        byte unified = await channel.FindFeature(slot, LogitechUnifiedBattery).ConfigureAwait(false);
        if (unified != 0)
        {
            var caps = await channel.Request(slot, unified, 0).ConfigureAwait(false);
            var state = await channel.Request(slot, unified, 1).ConfigureAwait(false);
            if (state != null)
            {
                unifiedSample = DecodeLogitechCharge(caps, state, true);
                if (unifiedSample.Level.HasValue) return unifiedSample;
            }
        }
        byte standard = await channel.FindFeature(slot, LogitechBatteryLevel).ConfigureAwait(false);
        if (standard != 0)
        {
            var legacyCapabilities = await channel.Request(slot, standard, 1).ConfigureAwait(false);
            var legacyState = await channel.Request(slot, standard, 0).ConfigureAwait(false);
            if (legacyState != null)
            {
                var standardSample = DecodeLogitechCharge(legacyCapabilities, legacyState, false);
                if (standardSample.Level.HasValue)
                {
                    standardSample.Charging = unifiedSample == null ? standardSample.Charging :
                        unifiedSample.Charging ?? standardSample.Charging;
                    return standardSample;
                }
                unifiedSample = unifiedSample ?? standardSample;
            }
        }
        byte voltage = await channel.FindFeature(slot, LogitechBatteryVoltage).ConfigureAwait(false);
        int? millivolts = voltage == 0 ? null : DecodeLogitechVoltage(await channel.Request(slot, voltage, 0).ConfigureAwait(false));
        if (!millivolts.HasValue) return unifiedSample;
        return new LogitechCharge
        {
            Charging = unifiedSample == null ? null : unifiedSample.Charging,
            Status = "Акумулятор " + millivolts.Value + " мВ"
        };
    }

    internal static int? DecodeLogitechVoltage(byte[] state)
    {
        if (state == null || state.Length < 3) return null;
        int value = (state[0] << 8) | state[1];
        return value >= 1000 && value <= 6000 ? (int?)value : null;
    }

    internal sealed class LogitechCharge
    {
        public int? Level;
        public bool? Charging;
        public string Status;
    }

    internal static LogitechCharge DecodeLogitechCharge(byte[] caps, byte[] state, bool unified)
    {
        var result = new LogitechCharge { Status = "Точний рівень заряду невідомий" };
        if (state == null || state.Length < 3) return result;
        byte power = state[2];
        if (unified)
        {
            // Unified Battery advertises a separate percentage capability. A zero from a
            // device without this capability is a placeholder, never a flat battery.
            if (caps != null && caps.Length >= 2 && (caps[1] & 0x02) != 0 && state[0] <= 100)
                result.Level = state[0];
            if (power <= 4) result.Charging = power == 1 || power == 2;
            byte band = (byte)(state[1] & 0x0F);
            if (band == 1) result.Status = "Критичний рівень заряду";
            if (band == 2) result.Status = "Низький заряд";
            if (band == 4) result.Status = "Достатній заряд";
            if (band == 8) result.Status = "Повністю заряджено";
        }
        else
        {
            if (caps != null && caps.Length >= 2 && caps[0] >= 10 && (caps[1] & 0x02) != 0 &&
                state[0] > 0 && state[0] <= 100) result.Level = state[0];
            if (power <= 7) result.Charging = power == 1 || power == 2 || power == 4;
            if (power == 3) result.Status = "Повністю заряджено";
        }
        if (result.Level.HasValue) result.Status = "HID++";
        return result;
    }

    private static async Task<string> ReadLogitechName(LogitechChannel channel, byte slot, byte feature)
    {
        var countReply = await channel.Request(slot, feature, 0).ConfigureAwait(false);
        if (countReply == null || countReply[0] == 0 || countReply[0] > 96) return null;
        var bytes = new byte[countReply[0]];
        for (int offset = 0; offset < bytes.Length;)
        {
            var chunk = await channel.Request(slot, feature, 1, (byte)offset).ConfigureAwait(false);
            if (chunk == null) return null;
            int copied = Math.Min(chunk.Length, bytes.Length - offset);
            Array.Copy(chunk, 0, bytes, offset, copied);
            offset += copied;
        }
        var label = new string(Encoding.UTF8.GetString(bytes).Where(c => !char.IsControl(c)).ToArray()).Trim();
        return label.Length == 0 ? null : label;
    }

    private static DeviceKind LogitechKind(byte type, string name)
    {
        switch (type)
        {
            case 0:
            case 2: return DeviceKind.Keyboard;
            case 3:
            case 4:
            case 5: return DeviceKind.Mouse;
            case 8: return DeviceKind.Headphones;
            default: return Hardware.GuessDeviceKind(name ?? "");
        }
    }

    internal static string LogitechIdentity(string receiver, byte slot, string name, byte[] info)
    {
        if (info != null && info.Length >= 13 && info.Skip(1).Take(4).Any(value => value != 0) &&
            info.Skip(1).Take(4).Any(value => value != 0xFF))
            return receiver + ":logi:" + BitConverter.ToString(info, 1, 4).Replace("-", "") + ":" +
                BitConverter.ToString(info, 7, 6).Replace("-", "");
        return receiver + ":logi:" + slot.ToString(CultureInfo.InvariantCulture) + ":" + (name ?? "");
    }

    private sealed class LogitechChannel
    {
        private readonly FileStream shortStream, longStream;
        private readonly CancellationToken lifetime;
        private int requestNumber;

        public LogitechChannel(FileStream shortStream, FileStream longStream, CancellationToken lifetime)
        {
            this.shortStream = shortStream;
            this.longStream = longStream;
            this.lifetime = lifetime;
        }

        public async Task<byte> FindFeature(byte slot, ushort feature)
        {
            var response = await Request(slot, 0, 0, (byte)(feature >> 8), (byte)feature).ConfigureAwait(false);
            return response == null ? (byte)0 : response[0];
        }

        public async Task<byte[]> Request(byte slot, byte feature, byte function, byte p0 = 0, byte p1 = 0, byte p2 = 0)
        {
            if (lifetime.IsCancellationRequested) return null;
            // Consecutive root queries have the same feature/function, so vary the
            // software tag to distinguish a delayed reply from the current query.
            byte opcode = (byte)((function << 4) | (9 + requestNumber++ % 6));
            var request = CreateLogitechRequest(shortStream == null, slot, feature, opcode, p0, p1, p2);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime))
            {
                timeout.CancelAfter(175);
                var longReply = ReadLogitechReply(longStream, 20, slot, feature, opcode, timeout.Token);
                var listeners = new List<Task<byte[]>> { longReply };
                if (shortStream != null)
                    listeners.Add(ReadLogitechReply(shortStream, 7, slot, feature, opcode, timeout.Token));
                var pending = new List<Task<byte[]>>(listeners);
                byte[] response = null;
                try
                {
                    var writer = shortStream ?? longStream;
                    await writer.WriteAsync(request, 0, request.Length, timeout.Token).ConfigureAwait(false);
                    while (pending.Count > 0)
                    {
                        var finished = await Task.WhenAny(pending).ConfigureAwait(false);
                        pending.Remove(finished);
                        response = await finished.ConfigureAwait(false);
                        if (response != null) break;
                    }
                }
                catch (IOException) { }
                catch (OperationCanceledException) { }
                // Drain cancellation before using either HID collection for another slot.
                timeout.Cancel();
                await Task.WhenAll(listeners).ConfigureAwait(false);
                return response != null && response.Length != 0 ? response : null;
            }
        }
    }

    internal static byte[] CreateLogitechRequest(bool longReport, byte slot, byte feature, byte opcode, byte p0, byte p1, byte p2)
    {
        var packet = new byte[longReport ? 20 : 7];
        byte[] header = { longReport ? LogitechLongReport : LogitechShortReport, slot, feature, opcode, p0, p1, p2 };
        header.CopyTo(packet, 0);
        return packet;
    }

    private static async Task<byte[]> ReadLogitechReply(FileStream stream, int size, byte slot, byte feature,
        byte opcode, CancellationToken token)
    {
        try
        {
            var packet = new byte[size];
            while (!token.IsCancellationRequested)
            {
                int count = await stream.ReadAsync(packet, 0, size, token).ConfigureAwait(false);
                if (count == 0) break;
                var result = MatchLogitechReply(packet, count, slot, feature, opcode);
                if (result != null) return result;
            }
        }
        catch (IOException) { }
        catch (OperationCanceledException) { }
        return null;
    }

    internal static byte[] MatchLogitechReply(byte[] packet, int count, byte slot, byte feature, byte opcode)
    {
        if (packet == null || count > packet.Length || count < 7 || packet[1] != slot) return null;
        int expectedLength = packet[0] == LogitechShortReport ? 7 : packet[0] == LogitechLongReport ? 20 : 0;
        if (expectedLength == 0 || count < expectedLength) return null;
        if ((packet[2] == 0xFF || packet[2] == 0x8F) && packet[3] == feature && packet[4] == opcode)
            return new byte[0];
        if (packet[2] != feature || packet[3] != opcode) return null;
        var payload = new byte[expectedLength - 4];
        Array.Copy(packet, 4, payload, 0, payload.Length);
        return payload;
    }
}
