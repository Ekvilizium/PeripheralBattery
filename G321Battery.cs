using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    private const string G321Product = "046D:0B39";
    private const int G321FeatureLength = 67;
    private const int G321InputLength = 61;

    private static Reading G321Reading(string id, int? level, bool? charging = null)
    {
        return new Reading("Logitech G321 LIGHTSPEED", "USB · 2,4 ГГц", level,
            "Приёмник подключён · гарнитура не передала заряд", DeviceKind.Headphones, id, G321Product, charging: charging);
    }

    private static Reading TryReadG321Battery(string path, string id)
    {
        if (path.IndexOf("&mi_03&col02#", StringComparison.OrdinalIgnoreCase) < 0) return null;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                HidCaps caps;
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess || !IsG321BatteryCollection(
                    caps.UsagePage, caps.Usage, caps.FeatureLength, caps.InputLength)) return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        using (var reader = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        using (var writer = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (!reader.IsInvalid && !writer.IsInvalid)
            {
                using (var stream = new FileStream(reader, FileAccess.Read, 1, true))
                    return G321Reading(id, QueryG321Battery(reader, writer, stream));
            }
        }
        return G321Reading(id, null);
    }

    internal static bool IsG321BatteryCollection(ushort page, ushort usage, ushort featureLength, ushort inputLength)
    {
        return page == 0xFF00 && usage == 0x0212 &&
            featureLength == G321FeatureLength && inputLength == G321InputLength;
    }

    private static int? QueryG321Battery(SafeFileHandle reader, SafeFileHandle writer, FileStream stream)
    {
        // Battery status only: github.com/ferloom/Wireless-Device-Battery-Monitor/pull/107.
        var request = new byte[G321FeatureLength];
        request[0] = 0x24;
        request[1] = 0x2B;
        HidD_FlushQueue(reader);
        var reply = new byte[G321InputLength];
        using (var timeout = new CancellationTokenSource(800))
        {
            try
            {
                var pending = stream.ReadAsync(reply, 0, reply.Length, timeout.Token);
                if (!HidD_SetFeature(writer, request, request.Length))
                {
                    timeout.Cancel();
                    pending.GetAwaiter().GetResult();
                    return null;
                }
                while (!timeout.IsCancellationRequested)
                {
                    var count = pending.GetAwaiter().GetResult();
                    if (count == 0) break;
                    var level = DecodeG321Battery(reply, count);
                    if (level.HasValue) return level;
                    pending = stream.ReadAsync(reply, 0, reply.Length, timeout.Token);
                }
            }
            catch (OperationCanceledException) { }
        }
        return null;
    }

    internal static int? DecodeG321Battery(byte[] reply, int count)
    {
        if (reply == null || count != G321InputLength || count > reply.Length || reply[0] != 0x27 || reply[1] != 0x2B ||
            reply[2] != 0 || reply[3] != 0x0B || reply[14] > 100) return null;
        return reply[14];
    }

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FlushQueue(SafeFileHandle handle);
}
