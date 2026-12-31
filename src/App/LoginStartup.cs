using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;

static class LoginStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PeripheralBattery";
    private const string TaskId = "PeripheralBatteryStartup";

    public static bool IsStartupActivation()
    {
        if (!WindowsCompatibility.HasPackageIdentity) return false;
        try
        {
            var activation = AppInstance.GetActivatedEventArgs() as IStartupTaskActivatedEventArgs;
            return activation != null && activation.TaskId == TaskId;
        }
        catch (InvalidOperationException) { return false; }
        catch (COMException) { return false; }
    }

    public static async Task<bool> IsRegistered()
    {
        if (WindowsCompatibility.HasPackageIdentity)
            return IsEnabled((await WindowsCompatibility.Complete(StartupTask.GetAsync(TaskId))).State);
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && key.GetValue(ValueName) is string;
    }

    public static async Task<bool> SetRegistered(bool enabled, string executable)
    {
        if (WindowsCompatibility.HasPackageIdentity)
        {
            var task = await WindowsCompatibility.Complete(StartupTask.GetAsync(TaskId));
            if (enabled) return IsEnabled(await WindowsCompatibility.Complete(task.RequestEnableAsync()));
            if (task.State == StartupTaskState.Enabled) task.Disable();
            return IsEnabled(task.State);
        }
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
        return enabled;
    }

    private static bool IsEnabled(StartupTaskState state)
    {
        return state == StartupTaskState.Enabled || state == StartupTaskState.EnabledByPolicy;
    }
}
