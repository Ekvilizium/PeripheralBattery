using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    private enum ExtendedBatteryProtocol { G325, MsiPro, NzxtLift, SoraV3, RedSquare, AkkoS9 }

    private sealed class ExtendedReceiverProfile
    {
        internal readonly string Name, Interface, ProductString;
        internal readonly DeviceKind Kind;
        internal readonly ExtendedBatteryProtocol Protocol;
        internal readonly ushort UsagePage, Usage, ReportLength;
        internal readonly bool Wired;

        internal ExtendedReceiverProfile(string name, DeviceKind kind, ExtendedBatteryProtocol protocol, ushort page,
            ushort usage, ushort reportLength, string hidInterface = null, bool wired = false, string productString = null)
        {
            Name = name;
            Kind = kind;
            Protocol = protocol;
            UsagePage = page;
            Usage = usage;
            ReportLength = reportLength;
            Interface = hidInterface;
            Wired = wired;
            ProductString = productString;
        }
    }

    private static readonly Dictionary<string, ExtendedReceiverProfile> ExtendedReceivers =
        new Dictionary<string, ExtendedReceiverProfile>(StringComparer.OrdinalIgnoreCase)
        {
            { "046D:0B21", new ExtendedReceiverProfile("Logitech G325 LIGHTSPEED", DeviceKind.Headphones,
                ExtendedBatteryProtocol.G325, 0xFFA0, 0x0001, 64, "&mi_03") },
            { "0DB0:1FC6", new ExtendedReceiverProfile("MSI VERSA PRO WIRELESS", DeviceKind.Mouse,
                ExtendedBatteryProtocol.MsiPro, 0x00FF, 0x0001, 65, "&mi_01") },
            { "0DB0:1620", new ExtendedReceiverProfile("MSI STRIKE PRO WIRELESS", DeviceKind.Keyboard,
                ExtendedBatteryProtocol.MsiPro, 0x00FF, 0x0001, 65, "&mi_01") },
            { "1E71:2101", new ExtendedReceiverProfile("NZXT Lift Elite Wireless", DeviceKind.Mouse,
                ExtendedBatteryProtocol.NzxtLift, 0xFFCA, 0x0001, 64) },
            { "1E71:2129", new ExtendedReceiverProfile("NZXT Lift Elite Wireless", DeviceKind.Mouse,
                ExtendedBatteryProtocol.NzxtLift, 0xFFCA, 0x0001, 64, wired: true) },
            { "093A:EB02", new ExtendedReceiverProfile("Ninjutso Sora V3", DeviceKind.Mouse,
                ExtendedBatteryProtocol.SoraV3, 0xFF01, 0, 16) },
            { "093A:E010", new ExtendedReceiverProfile("Ninjutso Sora V3", DeviceKind.Mouse,
                ExtendedBatteryProtocol.SoraV3, 0xFF01, 0, 16, wired: true) },
            { "342D:E411", new ExtendedReceiverProfile("Red Square Alumix TKL", DeviceKind.Keyboard,
                ExtendedBatteryProtocol.RedSquare, 0xFF60, 0x0061, 33, productString: "RSQ_20055_2.4G") },
            { "36EB:1087", new ExtendedReceiverProfile("Akko Verge S9 Ultra", DeviceKind.Headphones,
                ExtendedBatteryProtocol.AkkoS9, 0x008C, 0x0001, 64, "&mi_03", productString: "Akko S9 Ultra_Dongle") }
        };

    private static bool IsExtendedReceiver(string productCode)
    {
        return productCode != null && ExtendedReceivers.ContainsKey(productCode);
    }

    private static Reading TryReadExtendedReceiver(string path, string id, string productCode)
    {
        ExtendedReceiverProfile profile;
        if (productCode == null || !ExtendedReceivers.TryGetValue(productCode, out profile) ||
            !string.Equals(UsbProductCode(path), productCode, StringComparison.OrdinalIgnoreCase) ||
            (profile.Interface != null && path.IndexOf(profile.Interface, StringComparison.OrdinalIgnoreCase) < 0))
            return null;

        HidCaps caps;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !MatchesExtendedProduct(metadata, profile.ProductString) ||
                !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess ||
                    (caps.UsagePage != profile.UsagePage && !(profile.Protocol == ExtendedBatteryProtocol.AkkoS9 && caps.UsagePage == 0x000C)) ||
                    (profile.Usage != 0 && caps.Usage != profile.Usage))
                    return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        bool feature = profile.Protocol == ExtendedBatteryProtocol.SoraV3;
        if (feature ? caps.FeatureLength < profile.ReportLength || caps.FeatureLength > 256 :
            caps.InputLength < profile.ReportLength || caps.InputLength > profile.ReportLength + 1 ||
            caps.OutputLength < profile.ReportLength || caps.OutputLength > profile.ReportLength + 1)
            return null;

        int? level = null;
        bool? charging = null;
        using (var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, feature ? 0u : 0x40000000u, IntPtr.Zero))
        {
            if (!handle.IsInvalid)
            {
                if (feature)
                {
                    level = ReadSoraValue(handle, caps.FeatureLength, 0x12, 100);
                    if (level.HasValue)
                    {
                        var power = ReadSoraValue(handle, caps.FeatureLength, 0x11, 1);
                        charging = power.HasValue ? (bool?)(power.Value == 1) : null;
                    }
                }
                else
                {
                    using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                        level = ReadExtendedReport(stream, caps, profile.Protocol, out charging);
                }
            }
        }

        return new Reading(profile.Name, profile.Wired ? "USB · кабель" : "USB · 2,4 ГГц", level,
            level.HasValue ? "Рівень заряду отримано" : "Пристрій не повідомив рівень заряду", profile.Kind, id, productCode,
            charging: charging, usbPowered: profile.Wired);
    }

    private static bool MatchesExtendedProduct(SafeFileHandle metadata, string expected)
    {
        if (expected == null) return true;
        var product = new byte[256];
        return HidD_GetProductString(metadata, product, product.Length) &&
            string.Equals(Encoding.Unicode.GetString(product).TrimEnd('\0').Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] ExtendedRequest(ExtendedBatteryProtocol protocol, bool linkStatus)
    {
        switch (protocol)
        {
            case ExtendedBatteryProtocol.G325:
                // Battery-status transaction measured on the G325: github.com/Sapd/HeadsetControl/issues/581.
                return new byte[] { 0x50, 0x23, 0x0B, 0, 3, 0x1A, 0, 3, 0, 7, 0x0A };
            case ExtendedBatteryProtocol.MsiPro:
                // MSI Center battery-status query: github.com/HeyOkay/HaloBattery/issues/539.
                return new byte[] { 0, 0x0D, 0xB0, 1, 0, 0, 0, 5 };
            case ExtendedBatteryProtocol.NzxtLift:
                // NZXT CAM telemetry get-property transaction: github.com/HeyOkay/HaloBattery/issues/148.
                return new byte[] { 0x4E, 2, 0x81, 0, 0xB0 };
            case ExtendedBatteryProtocol.RedSquare:
                // Configurator's read-only status request: github.com/HeyOkay/HaloBattery/pull/491.
                return new byte[] { 7, 5, 1, 1, 0x0A, 7, 0x8B };
            case ExtendedBatteryProtocol.AkkoS9:
                // Link and battery reads from the Akko capture: github.com/HeyOkay/HaloBattery/issues/505.
                var frame = new byte[64];
                frame[0] = 2;
                frame[1] = linkStatus ? (byte)0x10 : (byte)0x12;
                frame[2] = 1;
                int checksum = AkkoChecksum(frame);
                frame[62] = (byte)(checksum >> 8);
                frame[63] = (byte)checksum;
                return frame;
            default: throw new ArgumentOutOfRangeException("protocol");
        }
    }

    private static int? ReadExtendedReport(FileStream stream, HidCaps caps, ExtendedBatteryProtocol protocol, out bool? charging)
    {
        charging = null;
        try
        {
            using (var timeout = new CancellationTokenSource(650))
            {
                if (protocol == ExtendedBatteryProtocol.AkkoS9 &&
                    ExchangeExtendedReport(stream, caps, protocol, true, timeout.Token, out charging) != 1) return null;
                return ExchangeExtendedReport(stream, caps, protocol, false, timeout.Token, out charging);
            }
        }
        catch (IOException) { }
        catch (OperationCanceledException) { }
        return null;
    }

    private static int? ExchangeExtendedReport(FileStream stream, HidCaps caps, ExtendedBatteryProtocol protocol,
        bool linkStatus, CancellationToken token, out bool? charging)
    {
        charging = null;
        var report = new byte[caps.OutputLength];
        ExtendedRequest(protocol, linkStatus).CopyTo(report, 0);
        stream.WriteAsync(report, 0, report.Length, token).GetAwaiter().GetResult();
        var reply = new byte[caps.InputLength];
        while (!token.IsCancellationRequested)
        {
            var count = stream.ReadAsync(reply, 0, reply.Length, token).GetAwaiter().GetResult();
            if (count == 0) break;
            int? value = linkStatus ? DecodeAkkoReply(reply, count, 0x10, 1) :
                DecodeExtendedReport(protocol, reply, count, out charging);
            if (value.HasValue) return value;
        }
        return null;
    }

    private static int? DecodeExtendedReport(ExtendedBatteryProtocol protocol, byte[] report, int count, out bool? charging)
    {
        charging = null;
        switch (protocol)
        {
            case ExtendedBatteryProtocol.G325:
                if (count < 64 || report[0] != 0x50 || report[1] != 0x23 || report[2] != 0x0B ||
                    report[3] != 0 || report[4] != 3 || report[5] != 0x10 || report[6] != 0 || report[7] != 6 ||
                    report[8] != 0 || report[9] != 7 || report[10] != 0x0A || report[12] > 100 ||
                    (report[13] != 0 && report[13] != 2)) return null;
                charging = report[13] == 2;
                return report[12];
            case ExtendedBatteryProtocol.MsiPro:
                // 0 is observed during power transitions. Byte 10 only proves external power.
                if (count < 65 || report[0] != 0 || report[7] != 5 || report[9] == 0 || report[9] > 100 ||
                    (report[10] != 1 && report[10] != 2)) return null;
                return report[9];
            case ExtendedBatteryProtocol.NzxtLift:
                if (count < 64 || report[0] != 0x4E || report[1] != 2 || report[2] != 0x97) return null;
                int percentage = report[17] | (report[18] << 8);
                if (percentage > 100) return null;
                charging = (report[22] & 1) != 0;
                return percentage;
            case ExtendedBatteryProtocol.RedSquare:
                if (count < 33 || report[0] != 7 || report[1] != 5 || report[2] != 0xA1 || report[3] != 1 ||
                    report[4] != 0x0A || report[5] != 7 || report[6] != 0x8B || report[9] == 0 || report[9] > 100)
                    return null;
                return report[9];
            case ExtendedBatteryProtocol.AkkoS9:
                return DecodeAkkoReply(report, count, 0x12, 100);
            default: return null;
        }
    }

    private static int? DecodeAkkoReply(byte[] report, int count, byte command, int maximum)
    {
        if (count < 64 || report[0] != 2 || report[1] != command || report[2] != 1 || report[3] != 0 ||
            report[4] > maximum || (report[62] << 8 | report[63]) != AkkoChecksum(report)) return null;
        return report[4];
    }

    private static int AkkoChecksum(byte[] report)
    {
        int sum = 0xFFFF;
        for (int i = 0; i < 62; i++)
        {
            sum ^= report[i];
            for (int bit = 0; bit < 8; bit++)
                sum = (sum & 1) != 0 ? (sum >> 1) ^ 0x8005 : sum >> 1;
        }
        return sum;
    }

    private static int? ReadSoraValue(SafeFileHandle handle, int featureLength, byte command, byte maximum)
    {
        // Battery and charging reads use NinjaForce report 6, independently of the active mouse profile.
        // Protocol: github.com/HeyOkay/HaloBattery/blob/main/docs/protocols.md#ninjutso-sora-v3-093aeb02.
        var report = new byte[featureLength];
        report[0] = 6;
        report[1] = command;
        report[4] = 1;
        if (!HidD_SetFeature(handle, report, report.Length)) return null;
        Thread.Sleep(30);
        Array.Clear(report, 1, report.Length - 1);
        return HidD_GetFeature(handle, report, report.Length) ? DecodeSoraReply(report, command, maximum) : null;
    }

    private static int? DecodeSoraReply(byte[] report, byte command, byte maximum)
    {
        if (report.Length < 16 || report[0] != 6 || report[1] != command || report[2] != 0 || report[3] != 0 ||
            report[4] != 1 || report[5] != 0 || report[6] != 1 || report[7] != 0 || report[8] > maximum) return null;
        return report[8];
    }
}
