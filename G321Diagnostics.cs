using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

static partial class Native
{
    private const int G321DiagnosticTimeoutMs = 6000;
    private const int G321DiagnosticAttemptLimit = 4;
    private const int G321DiagnosticCollectionLimit = 16;
    private static int g321DiagnosticRunning;
    private static readonly Regex G321InterfaceLabel = new Regex(@"&mi_([0-9a-f]{2})(?:&col([0-9a-f]{2}))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static List<string> ReadG321Diagnostics()
    {
        if (Interlocked.CompareExchange(ref g321DiagnosticRunning, 1, 0) != 0)
            return G321DiagnosticMessage("Перевірка приймача вже триває");
        using (var deadline = new CancellationTokenSource(G321DiagnosticTimeoutMs))
        {
            var token = deadline.Token;
            var work = Task.Run(() =>
            {
                try { return ReadG321DiagnosticSnapshot(token); }
                finally { Volatile.Write(ref g321DiagnosticRunning, 0); }
            });
            try
            {
                if (work.Wait(G321DiagnosticTimeoutMs)) return work.GetAwaiter().GetResult();
                deadline.Cancel();
                return G321DiagnosticMessage("Windows не завершила перевірку приймача за 6 секунд");
            }
            catch (AggregateException)
            {
                return G321DiagnosticMessage("Не вдалося завершити перевірку приймача у Windows");
            }
        }
    }

    private static List<string> G321DiagnosticMessage(string message)
    {
        return new List<string> { "Logitech G321 LIGHTSPEED · USB 046D:0B39", message };
    }

    private static List<string> ReadG321DiagnosticSnapshot(CancellationToken token)
    {
        int roots = PresentUsbRoots(false).Count(root => root.ProductCode == G321Product);
        var lines = G321DiagnosticMessage(BatteryDiagnosticsPresentation.G321ReceiverCountLabel + " · " + roots);
        var paths = FindG321DiagnosticCollections(token, lines);
        lines.Add(BatteryDiagnosticsPresentation.G321InterfaceCountLabel + " · " + paths.Count);
        if (paths.Count == 0) return lines;

        int remaining = G321DiagnosticAttemptLimit;
        foreach (var path in paths.OrderByDescending(item =>
            item.IndexOf("&mi_03&col02#", StringComparison.OrdinalIgnoreCase) >= 0))
        {
            if (token.IsCancellationRequested) break;
            var label = G321CollectionDescription(path);
            HidCaps caps;
            string error;
            if (!TryReadG321Caps(path, out caps, out error))
            {
                lines.Add(label + " · " + error);
                continue;
            }

            string metadata = string.Format("{0} · HID {1:X4}/{2:X4} · функціональний звіт {3} · вхідний звіт {4}",
                label, caps.UsagePage, caps.Usage, caps.FeatureLength, caps.InputLength);
            if (!IsG321ControlInterface(path) || !IsG321BatteryCollection(
                caps.UsagePage, caps.Usage, caps.FeatureLength, caps.InputLength))
            {
                lines.Add(metadata + " · без запиту");
                continue;
            }

            if (remaining > 0)
            {
                remaining--;
                string status;
                ReadG321Level(path, caps, out status);
                lines.Add(metadata + " · " + status);
            }
            else lines.Add(metadata + " · вичерпано ліміт запитів");
        }
        return lines;
    }

    private static string G321CollectionDescription(string path)
    {
        var match = G321InterfaceLabel.Match(path);
        if (!match.Success) return "USB HID";
        return "MI_" + match.Groups[1].Value.ToUpperInvariant() +
            (match.Groups[2].Success ? " COL" + match.Groups[2].Value.ToUpperInvariant() : "");
    }

    private static List<string> FindG321DiagnosticCollections(CancellationToken token, List<string> lines)
    {
        var paths = new List<string>();
        Guid hid;
        HidD_GetHidGuid(out hid);
        var set = SetupDiGetClassDevsW(ref hid, null, IntPtr.Zero, 0x12);
        if (set == new IntPtr(-1))
        {
            lines.Add(BatteryDiagnosticsPresentation.G321HidErrorPrefix + " · код " + Marshal.GetLastWin32Error());
            return paths;
        }
        try
        {
            var data = new DeviceData { Size = Marshal.SizeOf(typeof(DeviceData)) };
            for (uint index = 0; !token.IsCancellationRequested && paths.Count < G321DiagnosticCollectionLimit; index++)
            {
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, index, ref data)) break;
                Guid container;
                string instance;
                var path = InterfacePath(set, ref data, out container, out instance);
                if (path != null && UsbProductCode(path) == G321Product) paths.Add(path);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return paths;
    }
}
