using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

static partial class Native
{
    // Protocol descriptions and Windows packet captures:
    // https://github.com/HeyOkay/HaloBattery/blob/main/docs/protocols.md#controllers
    // GameSir G7 Pro 8K edition IDs: https://github.com/broroeror/gamesir-linux-tools#readme
    private static readonly Dictionary<string, AdditionalBatteryProfile> AdditionalBatteryProfiles =
        new Dictionary<string, AdditionalBatteryProfile>(StringComparer.OrdinalIgnoreCase)
        {
            { "3537:10C6", GameSirBatteryProfile("GameSir G7 Pro 8K (Aimlabs)", false) },
            { "3537:10C5", GameSirBatteryProfile("GameSir G7 Pro 8K (Aimlabs)", true) },
            { "3537:10C8", GameSirBatteryProfile("GameSir G7 Pro 8K (Nioh)", false) },
            { "3537:10C7", GameSirBatteryProfile("GameSir G7 Pro 8K (Nioh)", true) },
            { "3537:10B9", GameSirBatteryProfile("GameSir G7 Pro 8K (Championship)", false) },
            { "3537:10B7", GameSirBatteryProfile("GameSir G7 Pro 8K (Championship)", true) },
            { "3537:1033", GameSirBatteryProfile("GameSir G7 Pro 8K (Royal2)", false) },
            { "3537:1032", GameSirBatteryProfile("GameSir G7 Pro 8K (Royal2)", true) },
            { "3537:1035", GameSirBatteryProfile("GameSir G7 Pro 8K", false) },
            { "3537:1034", GameSirBatteryProfile("GameSir G7 Pro 8K", true) },
            { "3537:0914", GameSirBatteryProfile("GameSir G7 Pro 8K", false) },
            { "3537:0913", GameSirBatteryProfile("GameSir G7 Pro 8K", true) },
            { "3537:100B", GameSirBatteryProfile("GameSir Cyclone 2", false) },
            { "3537:0575", GameSirBatteryProfile("GameSir Cyclone 2", true) },
            { "0B05:1C92", new AdditionalBatteryProfile("ASUS ROG Raikiri II", false,
                0xFF03, 1, new byte[] { 0xB0, 0x12, 0x04 }, DecodeRaikiriBattery) },
            { "20BC:515C", new AdditionalBatteryProfile("BEITONG KP40D", false,
                0x00FF, 3, new byte[] { 0x02, 0x15 }, DecodeBeitongBattery) },
            { "2DC8:310B", new AdditionalBatteryProfile("8BitDo Ultimate 2 Wireless", false,
                0xFF7A, 1, new byte[] { 0x81, 0x04, 0x21, 0x01, 0, 0, 0x06 }, DecodeUltimate2Battery) },
            { "37D7:2401", FlydigiBatteryProfile("Flydigi Vader 5 Pro", 0, 20) },
            { "37D7:2501", FlydigiBatteryProfile("Flydigi Apex 5", 3, 20) },
            { "37D7:2502", FlydigiBatteryProfile("Flydigi Apex 6", 0, 10) },
            { "2DC8:6012", EightBitDoBatteryProfile("8BitDo Ultimate 2 Wireless", false, 0x01) },
            { "2DC8:6009", EightBitDoBatteryProfile("8BitDo Pro 3", true, 0x04) },
            { "2DC8:6003", EightBitDoBatteryProfile("8BitDo Pro 2", true, 0x04) },
            { "2DC8:6006", EightBitDoBatteryProfile("8BitDo Pro 2", true, 0x04) },
            { "2DC8:6001", EightBitDoBatteryProfile("8BitDo SN30 Pro", true, 0x04) },
            { "2DC8:6101", EightBitDoBatteryProfile("8BitDo SN30 Pro", true, 0x04) },
            { "2DC8:6000", EightBitDoBatteryProfile("8BitDo SF30 Pro", true, 0x04) },
            { "2DC8:6100", EightBitDoBatteryProfile("8BitDo SF30 Pro", true, 0x04) },

            // Exact IDs from the vendor protocol mappings and the hardware captures documented in HaloBattery.
            { "3554:F508", CompXBatteryProfile("Pulsar X2 V2 Mini", false) },
            { "3554:F507", CompXBatteryProfile("Pulsar X2 V2 Mini", true) },
            { "3710:5406", CompXBatteryProfile("Pulsar 8K Dongle Gen.2", false) },
            { "3710:3414", CompXBatteryProfile("Pulsar X2 CrazyLight Mini", true) },
            { "3710:3510", CompXBatteryProfile("Pulsar X2N CrazyLight", true) },
            { "3554:F58A", CompXBatteryProfile("VXE R1 Pro / R1 Pro Max", false) },
            { "3554:F58C", CompXBatteryProfile("VXE R1 Pro Max", true) },
            { "373B:1273", CompXBatteryProfile("VXE R1 Pro Max", true) },
            { "373B:1085", CompXBatteryProfile("VXE R1 SE+", false) },
            { "3554:F58F", CompXBatteryProfile("VXE R1 SE+", true) },
            { "373B:11D9", CompXBatteryProfile("ATK A9 Ultimate", false) },
            { "373B:11B6", CompXBatteryProfile("ATK A9 Ultimate", true) },
            { "373B:10C9", CompXBatteryProfile("ATK A9 SE", false) },
            { "373B:101A", CompXBatteryProfile("ATK X1 Pro", false) },
            { "373B:101B", CompXBatteryProfile("ATK Fire X 8K", false) },
            { "3554:F505", CompXBatteryProfile("VGN Dragonfly 4K", false) },
            { "3554:F506", CompXBatteryProfile("VGN Dragonfly 4K", true) },
            { "3554:F5F7", CompXBatteryProfile("Scyrox 8K", false) },
            { "3554:F5F6", CompXBatteryProfile("Scyrox", true) },
            { "3554:F5DF", CompXBatteryProfile("Cougar Revenger Pro 4K", false) },
            { "3554:F5DE", CompXBatteryProfile("Cougar Revenger Pro 4K", true) },
            { "3554:F5DC", CompXBatteryProfile("Cougar Revenger Pro", false) },
            { "3770:0300", CompXBatteryProfile("Hitscan Hyperlight 8K", false) },
            { "3770:0200", CompXBatteryProfile("Hitscan Hyperlight", false) },
            { "3770:0100", CompXBatteryProfile("Hitscan Hyperlight", true) },
            { "33E4:3854", CompXBatteryProfile("G-Wolves 8K Receiver", false) },
            { "3554:F5D5", CompXBatteryProfile("Redragon M991 / K1NG Max", false) },
            { "3554:F55E", CompXBatteryProfile("Redragon M991", true) },
            { "3554:F50D", CompXBatteryProfile("LAMZU Atlantis", false) },
            { "3554:F50F", CompXBatteryProfile("LAMZU Atlantis / Thorn", true) },
            { "3554:F527", CompXBatteryProfile("Zaopin Z2 4K", false) },
            { "3554:F526", CompXBatteryProfile("Zaopin Z2 4K", true) },
            { "1B1C:2B2A", CompXBatteryProfile("Corsair Sabre v2 Pro Ultralight", false) },
            { "03F0:0D97", Haste2BatteryProfile() },
            { "03F0:0F98", Haste2BatteryProfile() }
        };

    private static AdditionalBatteryProfile GameSirBatteryProfile(string name, bool wired)
    {
        return new AdditionalBatteryProfile(name, wired, 0xFFF0, 0x0040,
            new byte[] { 0x0F, 0x0B }, DecodeGameSirBattery);
    }

    private static AdditionalBatteryProfile EightBitDoBatteryProfile(string name, bool wired, byte reportId)
    {
        return new AdditionalBatteryProfile(name, wired, 1, 5, null,
            (report, length) => DecodeEightBitDoBattery(report, length, reportId));
    }

    private static AdditionalBatteryProfile FlydigiBatteryProfile(string name, byte reportId, int step)
    {
        // SDL hidapi: request the device info record. Never acquire the controller or change its mode.
        // https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_flydigi.c
        return new AdditionalBatteryProfile(name, null, 0xFFA0, 1,
            new byte[] { reportId, 0x5A, 0xA5, 0x01, 0x02, 0 },
            (report, length) => DecodeFlydigiBattery(report, length, step), approximate: true);
    }

    private static AdditionalBatteryProfile CompXBatteryProfile(string name, bool wired)
    {
        // https://github.com/sopparus/hitscan-battery#protocol
        // https://github.com/HeyOkay/HaloBattery/blob/main/providers/pulsar.py
        var statusQuery = new byte[17];
        statusQuery[0] = 0x08;
        statusQuery[1] = 0x04;
        statusQuery[16] = 0x49;
        return new AdditionalBatteryProfile(name, wired, 0xFF02, 2, statusQuery, DecodeCompXBattery,
            kind: DeviceKind.Mouse, powerFlagOnly: true, exactOutputLength: true);
    }

    private static AdditionalBatteryProfile Haste2BatteryProfile()
    {
        // https://github.com/PMarinov1994/ngenuity-linux-cli
        return new AdditionalBatteryProfile("HyperX Pulsefire Haste 2 Wireless", false, 0xFF00, 1,
            new byte[] { 0x50, 0x02 }, DecodeHaste2Battery, kind: DeviceKind.Mouse);
    }

    private static bool IsAdditionalReceiver(string productCode)
    {
        return productCode != null && AdditionalBatteryProfiles.ContainsKey(productCode);
    }

    // For these known identities a 1000/1000 Windows.Gaming.Input report can be a placeholder.
    internal static bool HasUnreliableGamingBattery(string productCode)
    {
        AdditionalBatteryProfile profile;
        return productCode == "3537:1053" || productCode == "3537:1098" ||
            (productCode != null && AdditionalBatteryProfiles.TryGetValue(productCode, out profile) &&
             profile.Kind == DeviceKind.Gamepad && profile.Command != null);
    }

    private static Reading TryReadAdditionalReceiver(string path, string id, string productCode)
    {
        AdditionalBatteryProfile profile;
        if (productCode == null || !AdditionalBatteryProfiles.TryGetValue(productCode, out profile) ||
            !string.Equals(productCode, UsbProductCode(path), StringComparison.OrdinalIgnoreCase)) return null;

        HidCaps caps;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess || caps.UsagePage != profile.UsagePage ||
                    caps.Usage != profile.Usage || caps.InputLength == 0 || caps.InputLength > 128 ||
                    (profile.Command != null && (caps.OutputLength < profile.Command.Length || caps.OutputLength > 128 ||
                     (profile.ExactOutputLength && caps.OutputLength != profile.Command.Length))))
                    return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        var sample = ReadAdditionalBattery(path, caps, profile);
        // 310B is shared by several XInput pads. A valid Ultimate 2 response identifies the device.
        if (sample == null && productCode == "2DC8:310B") return null;
        var connection = profile.Wired == true ? "USB · кабель" : profile.Wired == false ? "USB · 2,4 ГГц" : "USB";
        bool? power = sample == null ? null : sample.Item2;
        return new Reading(profile.Name, connection,
            sample == null ? (int?)null : sample.Item1,
            "Пристрій не повідомив рівень заряду", profile.Kind, id, productCode,
            charging: profile.PowerFlagOnly ? null : power,
            usbPowered: profile.Wired == true || (profile.PowerFlagOnly && power == true),
            approximate: profile.Approximate);
    }

    private static Tuple<int, bool?> ReadAdditionalBattery(string path, HidCaps caps, AdditionalBatteryProfile profile)
    {
        var query = profile.Command;
        using (var handle = CreateFileW(path, query == null ? 0x80000000u : 0xC0000000u, 3,
            IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (handle.IsInvalid) return null;
            try
            {
                using (var timeout = new CancellationTokenSource(550))
                using (var stream = new FileStream(handle, query == null ? FileAccess.Read : FileAccess.ReadWrite, 1, true))
                {
                    if (query != null)
                    {
                        var request = new byte[caps.OutputLength];
                        query.CopyTo(request, 0);
                        stream.WriteAsync(request, 0, request.Length, timeout.Token).GetAwaiter().GetResult();
                    }
                    var report = new byte[caps.InputLength];
                    for (var attempt = 0; attempt < 32 && !timeout.IsCancellationRequested; attempt++)
                    {
                        int length = stream.ReadAsync(report, 0, report.Length, timeout.Token).GetAwaiter().GetResult();
                        if (length == 0) break;
                        var sample = profile.Decode(report, length);
                        if (sample != null) return sample;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (OperationCanceledException) { }
        }
        return null;
    }

    internal static Tuple<int, bool?> DecodeGameSirBattery(byte[] report, int length)
    {
        if (length < 37 || report[0] != 0x12 || report[35] > 1 || report[36] > 100) return null;
        // The charging identity may send an empty 0x12 report before its first measurement.
        if (report[36] == 0 && report[35] == 0) return null;
        return Tuple.Create((int)report[36], (bool?)(report[35] == 1));
    }

    internal static Tuple<int, bool?> DecodeRaikiriBattery(byte[] report, int length)
    {
        if (length < 11 || report[0] != 0xB0 || report[1] != 0x12 || report[2] != 0x04 || report[5] > 100)
            return null;
        bool? charging = report[10] <= 1 ? (bool?)(report[10] == 1) : null;
        return Tuple.Create((int)report[5], charging);
    }

    internal static Tuple<int, bool?> DecodeBeitongBattery(byte[] report, int length)
    {
        if (length < 5 || report[0] != 0x02 || report[1] != 0x15 || report[2] > 100 ||
            (report[4] != 0x50 && report[4] != 0x51)) return null;
        return Tuple.Create((int)report[2], (bool?)(report[4] == 0x51));
    }

    internal static Tuple<int, bool?> DecodeUltimate2Battery(byte[] report, int length)
    {
        if (length != 64 || report[0] != 0x02 || report[1] != 0x04 || report[2] != 0x04 ||
            report[3] != 0 || report[4] != 0x21 || report[5] != 0x01 || report[18] == 0 || report[18] > 100)
            return null;
        return Tuple.Create((int)report[18], (bool?)null);
    }

    internal static Tuple<int, bool?> DecodeEightBitDoBattery(byte[] report, int length, byte reportId)
    {
        if (length < 15 || report[0] != reportId) return null;
        int level = report[14] & 0x7F;
        if (level == 0 || level > 100) return null;
        bool? charging = reportId == 0x04 ? (bool?)((report[14] & 0x80) != 0) : null;
        return Tuple.Create(level, charging);
    }

    internal static Tuple<int, bool?> DecodeFlydigiBattery(byte[] report, int length, int step)
    {
        if (length != 32 && length != 33) return null;
        int offset = report[0] == 0x5A ? 0 : 1;
        if (report[offset] != 0x5A || report[offset + 1] != 0xA5 || report[offset + 2] != 0x01) return null;
        int state = report[offset + 11] >> 4;
        int level = (report[offset + 11] & 0x0F) * step;
        if (state > 2 || level > 100) return null;
        return Tuple.Create(state == 2 ? 100 : level, (bool?)(state == 1));
    }

    internal static Tuple<int, bool?> DecodeCompXBattery(byte[] report, int length)
    {
        if (length < 17 || (report[0] != 8 && report[0] != 9) || report[1] != 4 || report[2] != 0 ||
            report[6] > 100 || report[7] > 1) return null;
        int sum = 0;
        for (int index = 0; index < 17; index++) sum += report[index];
        return (sum & 0xFF) == 0x55 ? Tuple.Create((int)report[6], (bool?)(report[7] == 1)) : null;
    }

    internal static Tuple<int, bool?> DecodeHaste2Battery(byte[] report, int length)
    {
        if (length < 4 || report[0] != 0x51 || report[1] != 2 || report[2] > 100) return null;
        bool? charging = report[3] <= 2 ? (bool?)(report[3] == 1) : null;
        return Tuple.Create((int)report[2], charging);
    }

    private sealed class AdditionalBatteryProfile
    {
        public readonly string Name;
        public readonly bool? Wired;
        public readonly bool Approximate;
        public readonly bool PowerFlagOnly, ExactOutputLength;
        public readonly DeviceKind Kind;
        public readonly ushort UsagePage, Usage;
        public readonly byte[] Command;
        public readonly Func<byte[], int, Tuple<int, bool?>> Decode;

        public AdditionalBatteryProfile(string name, bool? wired, ushort usagePage, ushort usage,
            byte[] command, Func<byte[], int, Tuple<int, bool?>> decode, bool approximate = false,
            DeviceKind kind = DeviceKind.Gamepad, bool powerFlagOnly = false, bool exactOutputLength = false)
        {
            Name = name;
            Wired = wired;
            UsagePage = usagePage;
            Usage = usage;
            Command = command;
            Decode = decode;
            Approximate = approximate;
            Kind = kind;
            PowerFlagOnly = powerFlagOnly;
            ExactOutputLength = exactOutputLength;
        }
    }
}
