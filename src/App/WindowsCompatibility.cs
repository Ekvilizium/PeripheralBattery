using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Foundation;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

static class WindowsCompatibility
{
    private const int Framework48Release = 528040;
    private const int DefaultDpi = 96;
    private static readonly Lazy<bool> packageIdentity = new Lazy<bool>(DetectPackageIdentity);

    public static bool HasPackageIdentity { get { return packageIdentity.Value; } }

    public static string SettingsFile()
    {
        var folder = HasPackageIdentity ? Windows.Storage.ApplicationData.Current.LocalFolder.Path : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeripheralBattery");
        return Path.Combine(folder, "settings.xml");
    }

    private static bool DetectPackageIdentity()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, IntPtr.Zero) == 122; // ERROR_INSUFFICIENT_BUFFER
    }

    public static async Task<T> Complete<T>(IAsyncOperation<T> operation, CancellationToken token = default(CancellationToken))
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        operation.Completed = delegate(IAsyncOperation<T> finished, AsyncStatus status)
        {
            try { completion.TrySetResult(finished.GetResults()); }
            catch (Exception error) { completion.TrySetException(error); }
        };
        using (token.Register(delegate { completion.TrySetCanceled(); }))
        {
            try { return await completion.Task; }
            catch (OperationCanceledException)
            {
                operation.Cancel();
                throw;
            }
        }
    }

    public static bool HasFramework48()
    {
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
            {
                var release = key == null ? null : key.GetValue("Release") as int?;
                return release >= Framework48Release;
            }
        }
        catch (SecurityException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    public static bool SupportsCaptionColors
    {
        get { return Environment.OSVersion.Version.Build >= 22000; }
    }

    public static uint WindowDpi(IntPtr window)
    {
        try
        {
            uint dpi = GetDpiForWindow(window);
            if (dpi != 0) return dpi;
        }
        catch (EntryPointNotFoundException) { } // Before Windows 10 version 1607.

        var dc = GetDC(window);
        if (dc == IntPtr.Zero) return DefaultDpi;
        try
        {
            int dpi = GetDeviceCaps(dc, 88); // LOGPIXELSX
            return dpi > 0 ? (uint)dpi : DefaultDpi;
        }
        finally { ReleaseDC(window, dc); }
    }

    [DllImport("kernel32.dll")] private static extern int GetCurrentPackageFullName(ref uint length, IntPtr name);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr context);
    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr context, int capability);
}
