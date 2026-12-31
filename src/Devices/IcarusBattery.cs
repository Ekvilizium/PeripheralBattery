using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static partial class Native
{
    private const string IcarusProduct = "7768:6434";
    private const int IcarusReportSize = 64;

    private static Reading ReadIcarusBattery(string path, string id)
    {
        using (var metadata = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            IntPtr preparsed;
            if (metadata.IsInvalid || !HidD_GetPreparsedData(metadata, out preparsed)) return null;
            try
            {
                HidCaps caps;
                if (HidP_GetCaps(preparsed, out caps) != HidSuccess || caps.UsagePage != 0xFFB2 || caps.Usage != 1 ||
                    caps.InputLength != IcarusReportSize || caps.OutputLength != IcarusReportSize) return null;
            }
            finally { HidD_FreePreparsedData(preparsed); }
        }

        int? level = null;
        using (var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero))
        {
            if (!handle.IsInvalid)
            {
                using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                    level = QueryIcarusLevel(handle, stream);
            }
        }
        return new Reading("Press Play ICARUS V2 NearLink", "USB · 2,4 ГГц", level, "Миша не повідомила рівень заряду",
            DeviceKind.Mouse, id, IcarusProduct);
    }

    private static int? QueryIcarusLevel(SafeFileHandle handle, FileStream stream)
    {
        // Captured battery-only request: github.com/notjiccu/wireless-device-battery-monitor/blob/main/src/drivers/pressplay_icarus.cpp
        var request = new byte[IcarusReportSize];
        request[0] = 6;
        request[1] = 5;
        var response = new byte[IcarusReportSize];
        if (!HidD_SetOutputReport(handle, request, request.Length)) return null;
        using (var timeout = new CancellationTokenSource(500))
        {
            try
            {
                while (!timeout.IsCancellationRequested)
                {
                    int count = stream.ReadAsync(response, 0, response.Length, timeout.Token).GetAwaiter().GetResult();
                    if (count == 0) break;
                    var value = DecodeIcarusBattery(response, count);
                    if (value.HasValue) return value;
                }
            }
            catch (OperationCanceledException) { }
        }
        return null;
    }

    internal static int? DecodeIcarusBattery(byte[] response, int count)
    {
        return response != null && count >= 14 && count <= response.Length &&
            response[0] == 6 && response[1] == 5 && response[2] == 0x26 && response[13] <= 100
            ? (int?)response[13] : null;
    }

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetOutputReport(SafeFileHandle handle, byte[] report, int length);
}
