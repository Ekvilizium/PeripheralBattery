using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    private const string BarracudaYsTech = "1532:0550";
    private const string BarracudaMacronix = "1532:0552";
    private const byte BarracudaRoute = 0x0e;
    private const byte BarracudaBattery = 0x06;
    private static int barracudaSequence;

    private static bool IsBarracudaReceiver(string productCode)
    {
        return productCode == BarracudaYsTech || productCode == BarracudaMacronix;
    }

    private static Reading TryReadRazerBattery(string path, string id, string productCode)
    {
        if (!IsBarracudaReceiver(productCode) || UsbProductCode(path) != productCode) return null;
        HidCaps caps;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess || caps.UsagePage != 0xff00 ||
                    caps.InputLength < 64 || caps.InputLength > 65 || caps.OutputLength < 64 || caps.OutputLength > 65)
                    return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        int? millivolts = null;
        var events = new BarracudaEvents();
        using (var handle = CreateFileW(path, 0xc0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (handle.IsInvalid) return null;
            try
            {
                using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                {
                    var bridge = productCode == BarracudaYsTech ? (byte)2 : (byte)1;
                    millivolts = ReadBarracudaVoltage(stream, handle, caps, bridge, events);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        int? level = events.Connected == false || events.Charging == true ? null : events.Level;
        bool approximate = false;
        if (!level.HasValue && events.Connected != false && events.Charging != true && millivolts.HasValue)
        {
            level = EstimateBarracudaPercent(millivolts.Value);
            approximate = level.HasValue;
        }
        string status = approximate ? "Орієнтовний заряд за напругою" : level.HasValue ? "Рівень заряду отримано від гарнітури" :
            events.Charging == true ? "Заряджається · відсоток недоступний" : "Гарнітура не повідомила рівень заряду";
        return new Reading("Razer Barracuda X (2022)", "USB · 2,4 ГГц", level, status, DeviceKind.Headphones,
            id, productCode, charging: events.Charging, approximate: approximate);
    }

    // The vendor channel temporarily routes queries to the headset. The normal route is restored
    // even if the acknowledgement is lost. No headset settings or firmware are modified.
    // Framing: github.com/mehdibouchami/razer-barracuda-x-battery (Protocol.cs, MIT).
    private static int? ReadBarracudaVoltage(FileStream stream, SafeFileHandle handle, HidCaps caps,
        byte bridge, BarracudaEvents events)
    {
        if (bridge == 1)
        {
            var handshake = new byte[caps.OutputLength];
            handshake[0] = 1;
            handshake[1] = 0x40;
            try
            {
                using (var timeout = new CancellationTokenSource(650))
                {
                    stream.WriteAsync(handshake, 0, handshake.Length, timeout.Token).GetAwaiter().GetResult();
                    if (!ReadBarracudaReports(stream, caps.InputLength, timeout.Token,
                        (report, length) => length >= 4 && report[0] == 1 && report[1] == 0x40 &&
                            report[2] == 1 && report[3] == 1)) return null;
                }
            }
            catch (IOException) { return null; }
            catch (OperationCanceledException) { return null; }
        }

        try
        {
            if (!SendBarracudaQuery(stream, handle, caps, bridge, BarracudaRoute, 2, 0xe1, 1, events).HasValue)
                return null;
            return SendBarracudaQuery(stream, handle, caps, bridge, BarracudaBattery, 1, 0, 0x31, events);
        }
        finally
        {
            SendBarracudaQuery(stream, handle, caps, bridge, BarracudaRoute, 2, 0xe1, 0, events);
        }
    }

    private static int? SendBarracudaQuery(FileStream stream, SafeFileHandle handle, HidCaps caps,
        byte bridge, byte group, byte body0, byte body1, byte body2, BarracudaEvents events)
    {
        byte sequence = (byte)((unchecked((uint)Interlocked.Increment(ref barracudaSequence)) % 127) + 1);
        var frame = new byte[caps.OutputLength];
        frame[0] = bridge;
        frame[1] = 0x80;
        frame[2] = 7;
        int header = bridge == 2 ? 5 : 3;
        frame[header] = 0x50;
        frame[header + 1] = 0x41;
        frame[header + 2] = group;
        frame[header + 3] = sequence;
        frame[header + 4] = body0;
        frame[header + 5] = body1;
        frame[header + 6] = body2;
        if (bridge == 2)
        {
            ushort check = BarracudaCrc(frame);
            frame[3] = (byte)check;
            frame[4] = (byte)(check >> 8);
        }

        try
        {
            using (var timeout = new CancellationTokenSource(750))
            {
                if (!WriteBarracudaQuery(stream, handle, frame, caps.InputLength, bridge, timeout.Token)) return null;
                int? value = null;
                ReadBarracudaReports(stream, caps.InputLength, timeout.Token, (report, length) =>
                    ParseBarracudaReply(report, length, bridge, group, sequence, events, out value));
                return value;
            }
        }
        catch (IOException) { return null; }
        catch (OperationCanceledException) { return null; }
    }

    private static bool WriteBarracudaQuery(FileStream stream, SafeFileHandle handle, byte[] frame,
        int inputLength, byte bridge, CancellationToken token)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            stream.WriteAsync(frame, 0, frame.Length, token).GetAwaiter().GetResult();
            if (bridge != 2) return true;
            var ack = new byte[inputLength];
            ack[0] = 2;
            if (!HidD_GetBarracudaInputReport(handle, ack, ack.Length) || ack[0] != 2) return false;
            if (ack[1] == 'O') return true;
            if (ack[1] != 'F') return false;
            if (token.WaitHandle.WaitOne(50)) return false;
        }
        return false;
    }

    private static bool ReadBarracudaReports(FileStream stream, int reportSize, CancellationToken token,
        Func<byte[], int, bool> accept)
    {
        var report = new byte[reportSize];
        while (!token.IsCancellationRequested)
        {
            int length = stream.ReadAsync(report, 0, report.Length, token).GetAwaiter().GetResult();
            if (length == 0) break;
            if (accept(report, length)) return true;
        }
        return false;
    }

    internal sealed class BarracudaEvents
    {
        public int? Level;
        public bool? Charging, Connected;

        public void Observe(byte field, byte value)
        {
            // Passive notifications identified by BatteryTray while capturing the receiver's input.
            if (field == 0x20 && value <= 1)
            {
                Connected = value == 1;
                if (Connected == false) Level = null;
                Charging = null;
            }
            else if (field == 0x21 && value <= 100)
            {
                Connected = true;
                Level = value;
            }
            else if (field == 0x2a && value <= 1 && Connected != false) Charging = value == 1;
        }
    }

    internal static bool ParseBarracudaReply(byte[] report, int length, byte bridge, byte group, byte sequence,
        BarracudaEvents events, out int? value)
    {
        value = null;
        if (report == null || length < 2 || length > report.Length || (bridge != 1 && bridge != 2) ||
            report[0] != bridge) return false;
        int offset = bridge == 2 ? 2 : 3;
        if (length < offset || (bridge == 1 && report[1] != 0x80)) return false;
        int end = offset + report[offset - 1];
        if (end > length) return false;

        bool matched = false;
        // RACE frames may share one HID report. Limit each payload to its announced byte count.
        for (int start = offset; start + 10 <= end;)
        {
            if (report[start] != 0x50 || report[start + 1] != 0x49) break;
            int count = report[start + 8] | report[start + 9] << 8;
            int body = start + 10;
            if (body + count > end) break;
            if (report[start + 2] == 8)
            {
                if (count >= 4 && report[body + 1] == 2 && report[body + 2] == 1)
                    events.Observe(report[body], report[body + 3]);
            }
            else if (!matched && count >= 3 && report[body] == group && report[body + 1] == (0x80 | sequence))
            {
                matched = true;
                if (report[body + 2] == 0)
                {
                    if (group == BarracudaRoute) value = 0;
                    else if (group == BarracudaBattery && count >= 5)
                    {
                        int voltage = report[body + 3] | report[body + 4] << 8;
                        if (voltage >= 2500 && voltage <= 4500) value = voltage;
                    }
                }
            }
            start = body + count;
        }
        return matched;
    }

    internal static ushort BarracudaCrc(byte[] bytes)
    {
        int crc = 0;
        foreach (byte data in bytes)
        {
            crc ^= data << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = ((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0)) & 0xffff;
        }
        return (ushort)crc;
    }

    private static readonly int[] BarracudaDischarge = { 3300, 3680, 3750, 3790, 3830, 3870, 3910, 3960, 4020, 4080, 4150 };

    internal static int? EstimateBarracudaPercent(int voltage)
    {
        // Calibrated Li-ion curve from the MIT protocol notes. Charge voltage near 4.2 V cannot
        // be interpreted as a resting battery level. Round estimates to five-point steps.
        if (voltage < 2500 || voltage >= 4180) return null;
        for (int index = 1; index < BarracudaDischarge.Length; index++)
        {
            int high = BarracudaDischarge[index];
            if (voltage > high) continue;
            int low = BarracudaDischarge[index - 1];
            int percent = 10 * (index - 1) + 10 * Math.Max(0, voltage - low) / (high - low);
            return (percent + 2) / 5 * 5;
        }
        return 100;
    }

    [DllImport("hid.dll", EntryPoint = "HidD_GetInputReport")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetBarracudaInputReport(SafeFileHandle handle, [In, Out] byte[] buffer, int length);
}
