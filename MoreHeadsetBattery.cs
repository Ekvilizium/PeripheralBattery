using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    private const string G435HoltekProduct = "046D:0ADF";
    private const int G435ReportLength = 65;
    private static readonly object G435SessionLock = new object();
    private static readonly Dictionary<string, G435Sample> G435Samples =
        new Dictionary<string, G435Sample>(StringComparer.OrdinalIgnoreCase);

    private sealed class G435Sample
    {
        public int? Level;
        public DateTimeOffset SampledAt;
        public DateTimeOffset NextQuery;
    }

    private static Reading TryReadMoreHeadsetBattery(string path, string id, string productCode)
    {
        if (productCode == G435HoltekProduct && UsbProductCode(path) == productCode)
            return ReadG435Battery(path, id);
        JblBatteryProfile profile;
        if (productCode != null && JblBatteryProfiles.TryGetValue(productCode, out profile) &&
            UsbProductCode(path) == productCode)
            return ReadJblBattery(path, id, productCode, profile);
        return null;
    }

    private static bool TryGetHeadsetCaps(string path, out HidCaps caps)
    {
        caps = new HidCaps();
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return false;
            try { return HidP_GetCaps(preparsed, out caps) == HidSuccess; }
            finally { HidD_FreePreparsedData(preparsed); }
        }
    }

    private static Reading ReadG435Battery(string path, string id)
    {
        HidCaps caps;
        if (!TryGetHeadsetCaps(path, out caps) || caps.UsagePage != 0xff00 || caps.Usage != 1 ||
            caps.InputLength != G435ReportLength || caps.OutputLength != G435ReportLength) return null;
        lock (G435SessionLock)
        {
            G435Sample sample;
            if (!G435Samples.TryGetValue(path, out sample) || sample.NextQuery <= DateTimeOffset.UtcNow)
            {
                int? millivolts = null;
                using (var handle = CreateFileW(path, 0xc0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
                {
                    if (handle.IsInvalid) return null;
                    try
                    {
                        using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                            millivolts = QueryG435Battery(handle, stream);
                    }
                    catch (IOException) { }
                    catch (OperationCanceledException) { }
                }

                // Frequent queries can wake a sleeping headset (BatteryHub issue 399).
                var sampledAt = DateTimeOffset.UtcNow;
                sample = new G435Sample
                {
                    Level = millivolts.HasValue ? (int?)EstimateG435Battery(millivolts.Value) : null,
                    SampledAt = sampledAt,
                    NextQuery = sampledAt.AddMinutes(millivolts.HasValue ? 5 : 15)
                };
                G435Samples[path] = sample;
            }
            return new Reading("Logitech G435 LIGHTSPEED", "USB · 2,4 ГГц", sample.Level,
                sample.Level.HasValue ? "Орієнтовний заряд за напругою" : "Гарнітура не повідомила рівень заряду",
                DeviceKind.Headphones, id, G435HoltekProduct, sampledAt: sample.Level.HasValue ? (DateTimeOffset?)sample.SampledAt : null,
                approximate: sample.Level.HasValue);
        }
    }

    // Protocol captured in github.com/portyporty/g435-battery-percentage (MIT).
    // The session opens a temporary route to the headset and closes it after the voltage query.
    private static int? QueryG435Battery(SafeFileHandle handle, FileStream stream)
    {
        try
        {
            WriteG435Step(handle, stream, 0x84, 50, 0x01);
            WriteG435Step(handle, stream, 0x85, 50, 0x01);
            WriteG435Step(handle, stream, 0x80, 450, 0x50, 0x41, 0x06, 0x01, 0x0d, 0x00, 0x25, 0x34,
                0x12, 0x5a, 0x5a, 0x01, 0x00, 0x00, 0x00, 0xf0, 0x00, 0x00, 0x00);
            WriteG435Step(handle, stream, 0x80, 120, 0x50, 0x41, 0x0e, 0x02, 0x01, 0xe0);
            WriteG435Step(handle, stream, 0x80, 120, 0x50, 0x41, 0x0e, 0x03, 0x02, 0xe1, 0x01);
            WriteG435Step(handle, stream, 0x80, 120, 0x50, 0x41, 0x0e, 0x04, 0x01, 0xe0);
            WriteG435Step(handle, stream, 0x80, 0, 0x50, 0x41, 0x06, 0x05, 0x01, 0x00, 0x31);

            var reply = new byte[G435ReportLength];
            using (var timeout = new CancellationTokenSource(250))
            {
                while (!timeout.IsCancellationRequested)
                {
                    int count = stream.ReadAsync(reply, 0, reply.Length, timeout.Token).GetAwaiter().GetResult();
                    if (count == 0) break;
                    int? voltage = DecodeG435Voltage(reply, count);
                    if (voltage.HasValue) return voltage;
                }
            }
            return null;
        }
        finally
        {
            try { WriteG435Step(handle, stream, 0x85, 50, 0x02); }
            catch (IOException) { }
            catch (OperationCanceledException) { }
        }
    }

    private static void WriteG435Step(SafeFileHandle handle, FileStream stream, byte command, int settleMs,
        params byte[] payload)
    {
        HidD_FlushQueue(handle);
        var report = BuildG435Frame(command, payload);
        using (var timeout = new CancellationTokenSource(400))
            stream.WriteAsync(report, 0, report.Length, timeout.Token).GetAwaiter().GetResult();
        if (settleMs > 0) Thread.Sleep(settleMs);
    }

    internal static byte[] BuildG435Frame(byte command, byte[] payload)
    {
        var report = new byte[G435ReportLength];
        report[1] = command;
        report[2] = checked((byte)payload.Length);
        Array.Copy(payload, 0, report, 5, payload.Length);
        // XMODEM starts at zero, so the leading Windows report ID zero has no effect.
        ushort crc = BarracudaCrc(report);
        report[3] = (byte)crc;
        report[4] = (byte)(crc >> 8);
        return report;
    }

    internal static int? DecodeG435Voltage(byte[] reply, int count)
    {
        if (reply == null || count != G435ReportLength || reply.Length < count || reply[0] != 0) return null;
        for (int offset = 1; offset + 7 < count; offset++)
        {
            if (reply[offset] != 0 || reply[offset + 1] != 7 || reply[offset + 2] != 0 || reply[offset + 3] != 6 ||
                reply[offset + 5] != 0) continue;
            int voltage = reply[offset + 6] | reply[offset + 7] << 8;
            if (voltage >= 2500 && voltage <= 4500) return voltage;
        }
        return null;
    }

    private static readonly int[] G435Voltages = { 3400, 3500, 3550, 3600, 3650, 3700, 3750, 3800, 3850, 3900,
        3950, 4000, 4050, 4100, 4150, 4200 };
    private static readonly int[] G435Percentages = { 0, 5, 10, 15, 25, 35, 45, 55, 62, 70, 75, 80, 85, 90, 95, 100 };

    internal static int EstimateG435Battery(int voltage)
    {
        if (voltage <= G435Voltages[0]) return 0;
        for (int index = 1; index < G435Voltages.Length; index++)
        {
            if (voltage > G435Voltages[index]) continue;
            int low = G435Voltages[index - 1];
            int range = G435Voltages[index] - low;
            int increase = G435Percentages[index] - G435Percentages[index - 1];
            return G435Percentages[index - 1] + ((voltage - low) * increase + range / 2) / range;
        }
        return 100;
    }

    private sealed class JblBatteryProfile
    {
        public readonly string Name, InterfaceMarker;
        public readonly ushort Page, Usage;
        public readonly bool Wired;

        public JblBatteryProfile(string name, string interfaceMarker, ushort page, ushort usage)
        {
            Name = "JBL Quantum " + name;
            InterfaceMarker = interfaceMarker;
            Page = page;
            Usage = usage;
        }

        public JblBatteryProfile(string name, bool wired)
        {
            Name = "JBL Quantum " + name + " Wireless";
            Page = 0xff12;
            Wired = wired;
        }
    }

    // JBL QuantumENGINE report formats and product IDs are documented by notjiccu's battery monitor.
    // The Quantum 800 matches BatteryHub PR 443. The 610 collection is confirmed by QUANTUM610_PACKETS.md.
    private static readonly Dictionary<string, JblBatteryProfile> JblBatteryProfiles =
        new Dictionary<string, JblBatteryProfile>(StringComparer.Ordinal)
        {
            { "0ECB:203E", new JblBatteryProfile("800", "&mi_05", 0xff00, 1) },
            { "0ECB:206B", new JblBatteryProfile("350 Wireless", "&mi_03", 1, 0) },
            { "0ECB:2115", new JblBatteryProfile("360 Wireless", "&mi_05", 1, 0) },
            { "0ECB:205C", new JblBatteryProfile("610 Wireless", "&mi_05", 0xff13, 1) },
            { "0ECB:218D", new JblBatteryProfile("520", false) },
            { "0ECB:218E", new JblBatteryProfile("520", true) },
            { "0ECB:21A7", new JblBatteryProfile("520X", false) },
            { "0ECB:21A9", new JblBatteryProfile("520X", true) },
            { "0ECB:2125", new JblBatteryProfile("650", false) },
            { "0ECB:2126", new JblBatteryProfile("650", true) },
            { "0ECB:213B", new JblBatteryProfile("650X", false) },
            { "0ECB:213D", new JblBatteryProfile("650X", true) },
            { "0ECB:219A", new JblBatteryProfile("850", false) },
            { "0ECB:219B", new JblBatteryProfile("850", true) },
            { "0ECB:2127", new JblBatteryProfile("950", false) },
            { "0ECB:2128", new JblBatteryProfile("950", true) },
            { "0ECB:213E", new JblBatteryProfile("950X", false) },
            { "0ECB:2140", new JblBatteryProfile("950X", true) }
        };

    private static Reading ReadJblBattery(string path, string id, string productCode, JblBatteryProfile profile)
    {
        bool hidV3 = profile.Page == 0xff12;
        if (!hidV3 && path.IndexOf(profile.InterfaceMarker, StringComparison.OrdinalIgnoreCase) < 0) return null;
        HidCaps caps;
        if (!TryGetHeadsetCaps(path, out caps) || caps.UsagePage != profile.Page) return null;

        bool? charging = null;
        int? level = null;
        if (hidV3)
        {
            if (caps.FeatureLength < 11 || caps.InputLength < 16) return null;
            level = ReadJblHidV3(path, caps, out charging);
        }
        else
        {
            if (caps.Usage != profile.Usage || caps.FeatureLength < 2 ||
                (productCode == "0ECB:203E" && caps.FeatureLength != 64)) return null;
            using (var handle = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (!handle.IsInvalid && ReadJblFeatureByte(handle, caps.FeatureLength, 0x68, 1) == 1)
                    level = ReadJblFeatureByte(handle, caps.FeatureLength, 0x49, 100);
            }
        }

        return new Reading(profile.Name, profile.Wired ? "USB · кабель" : "USB · 2,4 ГГц", level,
            level.HasValue ? "Рівень заряду отримано від гарнітури" : "Гарнітура не повідомила рівень заряду",
            DeviceKind.Headphones, id, productCode, charging: charging, usbPowered: profile.Wired);
    }

    private static int? ReadJblFeatureByte(SafeFileHandle handle, int reportLength, byte reportId, int maximum)
    {
        var report = new byte[reportLength];
        report[0] = reportId;
        return HidD_GetFeature(handle, report, report.Length) ? DecodeJblFeatureByte(report, reportId, maximum) : null;
    }

    internal static int? DecodeJblFeatureByte(byte[] report, byte reportId, int maximum)
    {
        return report != null && report.Length >= 2 && report[0] == reportId && report[1] <= maximum
            ? (int?)report[1] : null;
    }

    private static int? ReadJblHidV3(string path, HidCaps caps, out bool? charging)
    {
        charging = null;
        using (var writer = CreateFileW(path, 0xc0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        using (var reader = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (writer.IsInvalid || reader.IsInvalid) return null;
            using (var stream = new FileStream(reader, FileAccess.Read, 1, true))
            using (var timeout = new CancellationTokenSource(800))
            {
                // Device info (command 0x0001), battery feature 0x000d.
                var request = new byte[caps.FeatureLength];
                byte[] header = { 0x88, 0x00, 0xdd, 0x01, 0x00, 0x01, 0x00, 0x02, 0x00, 0x0d, 0x00 };
                Array.Copy(header, request, header.Length);
                var report = new byte[caps.InputLength];
                HidD_FlushQueue(reader);
                try
                {
                    var pending = stream.ReadAsync(report, 0, report.Length, timeout.Token);
                    if (!HidD_SetFeature(writer, request, request.Length))
                    {
                        timeout.Cancel();
                        pending.GetAwaiter().GetResult();
                        return null;
                    }
                    while (!timeout.IsCancellationRequested)
                    {
                        int count = pending.GetAwaiter().GetResult();
                        if (count == 0) break;
                        int? level = DecodeJblHidV3(report, count, out charging);
                        if (level.HasValue) return level;
                        pending = stream.ReadAsync(report, 0, report.Length, timeout.Token);
                    }
                }
                catch (OperationCanceledException) { }
            }
        }
        return null;
    }

    internal static int? DecodeJblHidV3(byte[] report, int count, out bool? charging)
    {
        charging = null;
        if (report == null || count < 16 || count > report.Length || report[0] != 0x86 || report[1] != 0 ||
            report[2] != 0xdd || report[3] != 1 || report[4] != 0 || report[5] != 1 || report[6] != 0 ||
            (report[10] & 0x80) != 0 || report[11] != 0x0d || report[12] != 0 || report[13] != 1 || report[14] != 0)
            return null;
        int level = report[15] & 0x7f;
        if (level > 100) return null;
        charging = (report[15] & 0x80) != 0;
        return level;
    }
}
