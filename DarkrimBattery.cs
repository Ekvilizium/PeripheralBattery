using System;
using System.IO;
using System.Threading;

static partial class Native
{
    private const string DarkrimProduct = "3654:6901";
    private static int darkrimSequence;

    private static Reading ReadDarkrimBattery(string path, string id)
    {
        if (path.IndexOf("&mi_03", StringComparison.OrdinalIgnoreCase) < 0) return null;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                HidCaps caps;
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess || caps.UsagePage != 0xFF02 || caps.Usage != 2 ||
                    caps.InputLength != 65 || caps.OutputLength != 65) return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        int? level = null;
        bool? charging = null;
        using (var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (!handle.IsInvalid)
            {
                using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                    level = QueryDarkrim(stream, out charging);
            }
        }
        return new Reading("DARKRIM SHADOW", "USB · 2,4 ГГц", level, "Гарнітура не повідомила рівень заряду",
            DeviceKind.Headphones, id, DarkrimProduct, charging: charging, approximate: level.HasValue);
    }

    private static int? QueryDarkrim(FileStream stream, out bool? charging)
    {
        charging = null;
        var sequence = (byte)(unchecked((uint)Interlocked.Increment(ref darkrimSequence)) % 15 + 1);
        var request = CreateDarkrimRequest(sequence);
        var reply = new byte[65];
        try
        {
            using (var write = new CancellationTokenSource(200))
                stream.WriteAsync(request, 0, request.Length, write.Token).GetAwaiter().GetResult();
            using (var read = new CancellationTokenSource(800))
            {
                while (!read.IsCancellationRequested)
                {
                    int count = stream.ReadAsync(reply, 0, reply.Length, read.Token).GetAwaiter().GetResult();
                    if (count == 0) break;
                    var level = DecodeDarkrimBattery(reply, count, sequence, out charging);
                    if (level.HasValue) return level;
                }
            }
        }
        catch (IOException) { }
        catch (OperationCanceledException) { }
        return null;
    }

    // Device captures: github.com/notjiccu/wireless-device-battery-monitor/blob/main/docs/darkrim.md
    internal static byte[] CreateDarkrimRequest(byte sequence)
    {
        var report = new byte[65];
        byte[] query = { 0xFE, sequence, 0x10, 0, 1, 0, 1, 2, 0, 1, 0 };
        query.CopyTo(report, 1);
        ushort crc = DarkrimChecksum(report, 1, query.Length);
        report[12] = (byte)(crc >> 8);
        report[13] = (byte)crc;
        return report;
    }

    internal static int? DecodeDarkrimBattery(byte[] report, int count, byte sequence, out bool? charging)
    {
        charging = null;
        if (report == null || count < 15 || count > report.Length || report[0] != 0 || report[1] != 0xFE ||
            report[2] != sequence || report[3] != 0x10 || report[4] != 0 || report[5] != 2 ||
            report[6] != 0 || report[7] > 1) return null;
        int payloadEnd = 10 + report[8] + (report[9] << 8);
        if (payloadEnd > count - 2 || DarkrimChecksum(report, 1, payloadEnd - 1) !=
            ((report[payloadEnd] << 8) | report[payloadEnd + 1])) return null;

        int? battery = null;
        for (int index = 10; index < payloadEnd;)
        {
            if (payloadEnd - index < 2) return null;
            int tag = report[index++];
            int size = report[index++];
            if (size > payloadEnd - index) return null;
            if (tag == 1)
            {
                if (size != 1 || battery.HasValue || (report[index] & 0x7F) > 100) return null;
                battery = report[index];
            }
            index += size;
        }
        if (!battery.HasValue) return null;
        charging = (battery.Value & 0x80) != 0;
        return battery.Value & 0x7F;
    }

    private static ushort DarkrimChecksum(byte[] report, int offset, int count)
    {
        int crc = 0xFFFF;
        for (int index = offset; index < offset + count; index++)
        {
            crc ^= report[index] << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = ((crc << 1) ^ ((crc & 0x8000) != 0 ? 0x1021 : 0)) & 0xFFFF;
        }
        return (ushort)crc;
    }
}
