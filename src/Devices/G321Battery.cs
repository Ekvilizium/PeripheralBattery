using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    internal const string G321Product = "046D:0B39";
    private const int G321FeatureLength = 67;
    private const int G321InputLength = 61;
    private const int G321ReplyTimeoutMs = 800;
    private static readonly object G321QueryLock = new object();

    private static Reading G321Reading(string id, int? level, bool? charging = null, string status = null)
    {
        return new Reading("Logitech G321 LIGHTSPEED", "USB · 2,4 ГГц", level,
            status ?? "Приймач підключено · гарнітура не повідомила рівень заряду", DeviceKind.Headphones, id, G321Product, charging: charging);
    }

    private static Reading TryReadG321Battery(string path, string id)
    {
        if (!IsG321ControlInterface(path)) return null;
        HidCaps caps;
        string error;
        if (!TryReadG321Caps(path, out caps, out error) ||
            !IsG321BatteryCollection(caps.UsagePage, caps.Usage, caps.FeatureLength, caps.InputLength))
            return null;

        string status;
        var level = ReadG321Level(path, caps, out status);
        return G321Reading(id, level, status: level.HasValue ? null : status);
    }

    internal static bool IsG321ControlInterface(string path)
    {
        const string prefix = @"\\?\hid#vid_046d&pid_0b39&mi_03";
        return path != null && path.Length > prefix.Length &&
            path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            (path[prefix.Length] == '&' || path[prefix.Length] == '#');
    }

    internal static bool IsG321BatteryCollection(ushort page, ushort usage, ushort featureLength, ushort inputLength)
    {
        // MI_03 exposes both vendor collections. Confirm the report lengths before any request.
        return ((page == 0xFF00 && usage == 0x0212) || (page == 0xFF0B && usage == 0x0101)) &&
            featureLength == G321FeatureLength && inputLength == G321InputLength;
    }

    private static bool TryReadG321Caps(string path, out HidCaps caps, out string error)
    {
        caps = default(HidCaps);
        error = null;
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (metadata.IsInvalid)
            {
                error = "Не вдалося відкрити HID‑інтерфейс у Windows · код " + Marshal.GetLastWin32Error();
                return false;
            }
            IntPtr preparsed;
            if (!HidD_GetPreparsedData(metadata, out preparsed))
            {
                error = "Windows не надала HID‑дескриптор";
                return false;
            }
            try
            {
                if (HidP_GetCaps(preparsed, out caps) == HidSuccess) return true;
                error = "Не вдалося прочитати розміри HID‑звітів";
                return false;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }
    }

    private static int? ReadG321Level(string path, HidCaps caps, out string status)
    {
        status = null;
        if (!Monitor.TryEnter(G321QueryLock, 150))
        {
            status = "Перевірка Logitech G321 вже триває";
            return null;
        }
        try
        {
            using (var reader = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
            {
                if (reader.IsInvalid)
                {
                    status = "Не вдалося відкрити HID для читання у Windows · код " + Marshal.GetLastWin32Error();
                    return null;
                }
                using (var writer = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (writer.IsInvalid)
                    {
                        status = "Не вдалося відкрити HID для надсилання запиту у Windows · код " + Marshal.GetLastWin32Error();
                        return null;
                    }
                    HidD_FlushQueue(reader);
                    using (var stream = new FileStream(reader, FileAccess.Read, 1, true))
                        return QueryG321Battery(writer, stream, caps, out status);
                }
            }
        }
        catch (IOException)
        {
            status = "Помилка обміну з USB‑приймачем";
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            status = "Windows обмежила доступ до HID‑приймача";
            return null;
        }
        finally { Monitor.Exit(G321QueryLock); }
    }

    private static int? QueryG321Battery(SafeFileHandle writer, FileStream stream, HidCaps caps, out string status)
    {
        // Read-only battery request, documented by G321 Studio and BatteryHub PR #107.
        var request = new byte[caps.FeatureLength];
        request[0] = 0x24;
        request[1] = 0x2B;
        var reply = new byte[caps.InputLength];
        int otherReports = 0;
        using (var timeout = new CancellationTokenSource(G321ReplyTimeoutMs))
        {
            Task<int> pending = null;
            try
            {
                pending = stream.ReadAsync(reply, 0, reply.Length, timeout.Token);
                if (!HidD_SetFeature(writer, request, request.Length))
                {
                    status = "Приймач відхилив запит про рівень заряду";
                    return null;
                }
                // Consume an already completed response even if the timeout fired just after it arrived.
                for (;;)
                {
                    var count = pending.GetAwaiter().GetResult();
                    pending = null;
                    if (count == 0) break;
                    var level = DecodeG321Battery(reply, count);
                    if (level.HasValue)
                    {
                        status = "Приймач " + BatteryDiagnosticsPresentation.G321ChargePhrase + " " + level.Value + "%";
                        return level;
                    }
                    otherReports++;
                    if (timeout.IsCancellationRequested) break;
                    pending = stream.ReadAsync(reply, 0, reply.Length, timeout.Token);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (pending != null)
                {
                    timeout.Cancel();
                    try { pending.GetAwaiter().GetResult(); }
                    catch (OperationCanceledException) { }
                    catch (IOException) { }
                }
            }
        }
        status = "Приймач " + BatteryDiagnosticsPresentation.G321AcceptedPhrase + " · коректної відповіді не отримано за " + G321ReplyTimeoutMs + " мс";
        if (otherReports > 0) status += " · інших звітів " + otherReports;
        return null;
    }

    internal static int? DecodeG321Battery(byte[] reply, int count)
    {
        // The length byte declares an 11-byte payload. Windows may include trailing report padding.
        if (reply == null || count < 15 || count > G321InputLength || count > reply.Length || reply[0] != 0x27 || reply[1] != 0x2B ||
            reply[2] != 0 || reply[3] != 0x0B || reply[14] > 100) return null;
        return reply[14];
    }

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FlushQueue(SafeFileHandle handle);
}
