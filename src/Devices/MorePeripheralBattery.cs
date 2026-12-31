using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    private enum PeripheralBatteryProtocol { Cherry, Arbiter, Vaxee, Endgame }

    private sealed class PeripheralBatteryProfile
    {
        internal readonly string Name;
        internal readonly PeripheralBatteryProtocol Protocol;
        internal readonly bool Wired;

        internal PeripheralBatteryProfile(string name, PeripheralBatteryProtocol protocol, bool wired = false)
        {
            Name = name;
            Protocol = protocol;
            Wired = wired;
        }
    }

    private static readonly Dictionary<string, PeripheralBatteryProfile> MorePeripheralProfiles =
        new Dictionary<string, PeripheralBatteryProfile>(StringComparer.OrdinalIgnoreCase)
        {
            { "046A:00EA", new PeripheralBatteryProfile("CHERRY MX 3.0S Wireless", PeripheralBatteryProtocol.Cherry) },
            { "046A:00E3", new PeripheralBatteryProfile("CHERRY MX 3.0S Wireless", PeripheralBatteryProtocol.Cherry, true) },
            { "046A:01E4", new PeripheralBatteryProfile("CHERRY PIXIU 75", PeripheralBatteryProtocol.Cherry) },
            { "373E:000A", new PeripheralBatteryProfile("Arbiter Studio Akitsu", PeripheralBatteryProtocol.Arbiter) },
            { "373E:0009", new PeripheralBatteryProfile("Arbiter Studio Akitsu", PeripheralBatteryProtocol.Arbiter, true) },
            { "373E:0039", new PeripheralBatteryProfile("Arbiter Studio Akitsu 3950", PeripheralBatteryProtocol.Arbiter) },
            { "373E:0038", new PeripheralBatteryProfile("Arbiter Studio Akitsu 3950", PeripheralBatteryProtocol.Arbiter, true) },
            { "373E:0067", new PeripheralBatteryProfile("Arbiter Studio Akitsu Medium", PeripheralBatteryProtocol.Arbiter) },
            { "373E:0066", new PeripheralBatteryProfile("Arbiter Studio Akitsu Medium", PeripheralBatteryProtocol.Arbiter, true) },
            { "3057:0005", new PeripheralBatteryProfile("VAXEE Wireless", PeripheralBatteryProtocol.Vaxee) },
            { "3057:1001", new PeripheralBatteryProfile("VAXEE Wireless", PeripheralBatteryProtocol.Vaxee) },
            { "3057:1002", new PeripheralBatteryProfile("VAXEE 4K Wireless", PeripheralBatteryProtocol.Vaxee) },
            { "3057:2001", new PeripheralBatteryProfile("VAXEE 4K Dual-track Wireless", PeripheralBatteryProtocol.Vaxee) },
            { "3057:2002", new PeripheralBatteryProfile("VAXEE 8K Wireless", PeripheralBatteryProtocol.Vaxee) },
            { "3057:1003", new PeripheralBatteryProfile("VAXEE XE Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1004", new PeripheralBatteryProfile("ZYGEN NP-01S Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1005", new PeripheralBatteryProfile("VAXEE AX Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1006", new PeripheralBatteryProfile("ZYGEN NP-01 Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1007", new PeripheralBatteryProfile("VAXEE XE-S Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1008", new PeripheralBatteryProfile("VAXEE XE-S-L Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1009", new PeripheralBatteryProfile("VAXEE x Ninjutso Sora Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1010", new PeripheralBatteryProfile("VAXEE E1 Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1011", new PeripheralBatteryProfile("ZYGEN NP-01S V2 Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1012", new PeripheralBatteryProfile("VAXEE XE V2 Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3057:1013", new PeripheralBatteryProfile("ZYGEN NP-01S Ergo Wireless", PeripheralBatteryProtocol.Vaxee, true) },
            { "3367:1970", new PeripheralBatteryProfile("Endgame Gear 4K Wireless", PeripheralBatteryProtocol.Endgame) },
            { "3367:1972", new PeripheralBatteryProfile("Endgame Gear OP1w 4K", PeripheralBatteryProtocol.Endgame, true) },
            { "3367:1984", new PeripheralBatteryProfile("Endgame Gear OP1w 4K v2", PeripheralBatteryProtocol.Endgame, true) },
            { "3367:1968", new PeripheralBatteryProfile("Endgame Gear XM2w 4K", PeripheralBatteryProtocol.Endgame, true) },
            { "3367:1982", new PeripheralBatteryProfile("Endgame Gear XM2w 4K v2", PeripheralBatteryProtocol.Endgame, true) }
        };

    // B1Chat/BatteryWatch and notjiccu/wireless-device-battery-monitor src/drivers/cherry.cpp.
    // 0x72 is the sum of 1A + 03 + 55 for this one status query.
    private static readonly byte[] CherryStatusRequest = { 0x04, 0x72, 0x00, 0x1A, 0x03, 0x00, 0x00, 0x55 };
    private static readonly AdditionalBatteryProfile CherryStatusProfile = new AdditionalBatteryProfile("CHERRY", null,
        0xFF1C, 0x0092, CherryStatusRequest, DecodeCherryStatus, kind: DeviceKind.Keyboard);

    private static Reading TryReadMorePeripheralBattery(string path, string id, string productCode)
    {
        PeripheralBatteryProfile profile;
        if (productCode == null || !MorePeripheralProfiles.TryGetValue(productCode, out profile) ||
            !string.Equals(productCode, UsbProductCode(path), StringComparison.OrdinalIgnoreCase)) return null;

        HidCaps caps;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess || !MatchesMorePeripheralCaps(profile.Protocol, caps))
                    return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        string name = profile.Name;
        int? level = null;
        bool? charging = null;
        bool usbPowered = profile.Wired;
        bool asleep = false;
        var kind = profile.Protocol == PeripheralBatteryProtocol.Cherry ? DeviceKind.Keyboard : DeviceKind.Mouse;
        if (profile.Protocol == PeripheralBatteryProtocol.Cherry)
        {
            var sample = ReadAdditionalBattery(path, caps, CherryStatusProfile);
            if (sample != null)
            {
                level = sample.Item1;
                usbPowered = usbPowered || sample.Item2 == true;
            }
        }
        else
        {
            using (var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (!handle.IsInvalid)
                {
                    switch (profile.Protocol)
                    {
                        case PeripheralBatteryProtocol.Arbiter:
                            level = ReadArbiterBattery(handle, profile.Wired, out charging, out asleep);
                            break;
                        case PeripheralBatteryProtocol.Vaxee:
                            level = ReadVaxeeBattery(handle, out charging);
                            break;
                        case PeripheralBatteryProtocol.Endgame:
                            level = ReadEndgameBattery(handle, caps.FeatureLength, profile.Wired, out asleep, ref name);
                            // Below 100 the wired report is a charging indicator and its percentage is unreliable.
                            if (profile.Wired && level.HasValue)
                            {
                                charging = level.Value < 100;
                                if (charging.Value) level = null;
                            }
                            break;
                    }
                }
            }
        }

        return new Reading(name, profile.Wired ? "USB · кабель" : "USB · 2,4 ГГц", level,
            level.HasValue ? "Рівень заряду отримано" : charging == true ? "Заряджається" :
                asleep ? "Пристрій у режимі сну або вимкнено" : "Пристрій не повідомив рівень заряду",
            kind, id, productCode, charging: charging, usbPowered: usbPowered);
    }

    private static bool MatchesMorePeripheralCaps(PeripheralBatteryProtocol protocol, HidCaps caps)
    {
        switch (protocol)
        {
            case PeripheralBatteryProtocol.Cherry:
                return caps.UsagePage == 0xFF1C && caps.Usage == 0x0092 && caps.InputLength == 64 && caps.OutputLength == 64;
            case PeripheralBatteryProtocol.Arbiter:
                return caps.UsagePage == 0xFFFF && caps.Usage == 0 && caps.FeatureLength == 65;
            case PeripheralBatteryProtocol.Vaxee:
                return caps.UsagePage == 0xFF05 && caps.Usage == 1 && caps.FeatureLength == 64;
            case PeripheralBatteryProtocol.Endgame:
                return caps.UsagePage == 0xFF01 && caps.Usage == 2 && caps.FeatureLength == 64;
            default:
                return false;
        }
    }

    private static Tuple<int, bool?> DecodeCherryStatus(byte[] report, int length)
    {
        if (length < 10 || report[0] != 0x04 || report[3] != 0x1A || report[8] > 100) return null;
        bool requestEcho = true;
        for (int index = 0; index < length && requestEcho; index++)
            requestEcho = report[index] == (index < CherryStatusRequest.Length ? CherryStatusRequest[index] : 0);
        if (requestEcho) return null;
        return Tuple.Create((int)report[8], (bool?)(report[9] != 0));
    }

    private static int? ReadArbiterBattery(SafeFileHandle handle, bool wired, out bool? charging, out bool asleep)
    {
        // Arbiter Web HUB's DriverCore battery request, as documented in HaloBattery/providers/arbiter.py.
        var request = new byte[65];
        request[3] = 0x02;
        request[4] = 0x02;
        request[6] = 0x83;
        return DecodeArbiterStatus(ExchangePeripheralFeature(handle, request, 100), wired, out charging, out asleep);
    }

    private static int? DecodeArbiterStatus(byte[] reply, bool wired, out bool? charging, out bool asleep)
    {
        charging = null;
        asleep = false;
        if (reply == null) return null;
        int statusIndex;
        if (reply.Length >= 9 && reply[0] == 0 && reply[4] == 0x02 && reply[6] == 0x83) statusIndex = 1;
        else if (reply.Length >= 8 && reply[3] == 0x02 && reply[5] == 0x83) statusIndex = 0;
        else return null;

        int status = reply[statusIndex];
        if (status != 0xA0 && status != 0xA1 && status != 0xA2) return null;
        int percent = reply[statusIndex + 7];
        int power = reply[statusIndex + 6];
        asleep = status == 0xA0 || (!wired && percent == 0 && power == 0);
        if (asleep || percent > 100) return null;
        if (power <= 1) charging = power == 1;
        return percent;
    }

    private static int? ReadVaxeeBattery(SafeFileHandle handle, out bool? charging)
    {
        charging = null;
        var percent = ReadVaxeeValue(handle, 0x0B, 20);
        if (!percent.HasValue) percent = ReadVaxeeValue(handle, 0x0B, 20);
        if (!percent.HasValue) return null;
        var power = ReadVaxeeValue(handle, 0x10, byte.MaxValue);
        if (power.HasValue) charging = power.Value != 0;
        return percent.Value * 5;
    }

    private static int? ReadVaxeeValue(SafeFileHandle handle, byte command, int maximum)
    {
        // stuffz/mouse-battery-monitor docs/VAXEE.md. Byte 3 is the read flag.
        var request = new byte[64];
        request[0] = 0x0E;
        request[1] = 0xA5;
        request[2] = command;
        request[3] = 0x01;
        request[4] = 0x01;
        return DecodeVaxeeValue(ExchangePeripheralFeature(handle, request, 100), command, maximum);
    }

    private static int? DecodeVaxeeValue(byte[] reply, byte command, int maximum)
    {
        if (reply == null || reply.Length < 6 || reply[0] != 0x0E || reply[1] != 0xA5 ||
            reply[2] != command || reply[4] != 1 || reply[5] > maximum) return null;
        return reply[5];
    }

    private static int? ReadEndgameBattery(SafeFileHandle handle, int length, bool wired, out bool asleep, ref string name)
    {
        // johanneszab/vole re/PROTOCOL.md. Probe only when the receiver does not return a known status.
        var battery = QueryEndgameFeature(handle, length, 0xB4, 0);
        int status = EndgameStatus(battery);
        if (!wired && status != 1 && status != 8 && status != 0x11)
        {
            var probe = QueryEndgameFeature(handle, length, 0x0F, 0x0F);
            if (EndgameStatus(probe) == 1) battery = QueryEndgameFeature(handle, length, 0xB4, 0);
        }
        var percent = DecodeEndgameBattery(battery, out asleep);
        if (percent.HasValue && !wired)
        {
            var info = QueryEndgameFeature(handle, length, 0x0E, 0);
            if (EndgameStatus(info) == 1 && info[16] == 0x67 && info[17] == 0x33)
            {
                PeripheralBatteryProfile profile;
                var code = "3367:" + (info[18] | (info[19] << 8)).ToString("X4");
                if (MorePeripheralProfiles.TryGetValue(code, out profile) && profile.Wired) name = profile.Name;
            }
        }
        return percent;
    }

    private static byte[] QueryEndgameFeature(SafeFileHandle handle, int length, byte command, byte target)
    {
        var request = new byte[length];
        request[0] = 0xA1;
        request[1] = command;
        request[2] = target;
        var reply = ExchangePeripheralFeature(handle, request, 150);
        for (int attempt = 0; attempt < 2 && EndgameStatus(reply) == 3; attempt++)
        {
            Thread.Sleep(200);
            reply = ReadPeripheralFeature(handle, length, 0xA1);
        }
        return reply;
    }

    private static int EndgameStatus(byte[] reply)
    {
        return reply != null && reply.Length >= 20 && reply[0] == 0xA1 ? reply[1] : -1;
    }

    private static int? DecodeEndgameBattery(byte[] reply, out bool asleep)
    {
        int status = EndgameStatus(reply);
        asleep = status == 8 || status == 0x11;
        return status == 1 && reply[16] <= 100 ? (int?)reply[16] : null;
    }

    private static byte[] ExchangePeripheralFeature(SafeFileHandle handle, byte[] request, int waitMilliseconds)
    {
        if (!HidD_SetFeature(handle, request, request.Length)) return null;
        Thread.Sleep(waitMilliseconds);
        return ReadPeripheralFeature(handle, request.Length, request[0]);
    }

    private static byte[] ReadPeripheralFeature(SafeFileHandle handle, int length, byte reportId)
    {
        var reply = new byte[length];
        reply[0] = reportId;
        return HidD_GetFeature(handle, reply, reply.Length) ? reply : null;
    }
}
