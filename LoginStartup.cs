using Microsoft.Win32;

static class LoginStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PeripheralBattery";

    public static bool IsRegistered()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && key.GetValue(ValueName) is string;
    }

    public static void SetRegistered(bool enabled, string executable)
    {
        if (enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                key.SetValue(ValueName, "\"" + executable + "\" --background", RegistryValueKind.String);
        }
        else
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (key != null) key.DeleteValue(ValueName, false);
        }
    }
}
