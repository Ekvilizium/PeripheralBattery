using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Foundation;

sealed class BluetoothConnections : IDisposable
{
    private const string Connected = "System.Devices.Aep.IsConnected";
    private const string BatteryLife = "System.Devices.BatteryLife";
    private const string ChargingState = "System.Devices.ChargingState";
    private readonly List<Action> shutdown = new List<Action>();

    public BluetoothConnections(Action changed)
    {
        Watch(() => BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), changed);
        Watch(() => BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected), changed);
    }

    private void Watch(Func<string> selector, Action changed)
    {
        var detach = new List<Action>();
        DeviceWatcher watcher = null;
        try
        {
            watcher = DeviceInformation.CreateWatcher(selector(), new[] { Connected, BatteryLife, ChargingState },
                DeviceInformationKind.AssociationEndpoint);
            detach.Add(Subscribe(watcher, "Added", new TypedEventHandler<DeviceWatcher, DeviceInformation>(
                (sender, item) => { if (sender.Status == DeviceWatcherStatus.EnumerationCompleted) changed(); })));
            detach.Add(Subscribe(watcher, "Removed", new TypedEventHandler<DeviceWatcher, DeviceInformationUpdate>(
                (sender, item) => { if (sender.Status == DeviceWatcherStatus.EnumerationCompleted) changed(); })));
            detach.Add(Subscribe(watcher, "Updated", new TypedEventHandler<DeviceWatcher, DeviceInformationUpdate>((sender, item) =>
            {
                if (sender.Status == DeviceWatcherStatus.EnumerationCompleted &&
                    (item.Properties.ContainsKey(Connected) || item.Properties.ContainsKey(BatteryLife) ||
                     item.Properties.ContainsKey(ChargingState))) changed();
            })));
            // Reconcile connections that changed during the first enumeration.
            detach.Add(Subscribe(watcher, "EnumerationCompleted", new TypedEventHandler<DeviceWatcher, object>((sender, item) => changed())));
            watcher.Start();
            shutdown.Add(() => Stop(watcher, detach));
            return;
        }
        catch (UnauthorizedAccessException) { }
        catch (COMException) { }
        catch (TargetInvocationException) { }
        Stop(watcher, detach);
    }

    private static Action Subscribe(DeviceWatcher watcher, string name, Delegate handler)
    {
        // The in-box C# compiler cannot project WinRT event syntax. Keep the event token for removal.
        var subscription = typeof(DeviceWatcher).GetEvent(name);
        var token = subscription.GetAddMethod().Invoke(watcher, new object[] { handler });
        return () => subscription.GetRemoveMethod().Invoke(watcher, new[] { token });
    }

    private static void Stop(DeviceWatcher watcher, IEnumerable<Action> detach)
    {
        try
        {
            if (watcher != null && (watcher.Status == DeviceWatcherStatus.Started || watcher.Status == DeviceWatcherStatus.EnumerationCompleted))
                watcher.Stop();
        }
        catch (COMException) { }
        catch (InvalidOperationException) { }
        foreach (var unsubscribe in detach)
        {
            try { unsubscribe(); }
            catch (TargetInvocationException) { }
        }
    }

    public void Dispose()
    {
        foreach (var stop in shutdown) stop();
        shutdown.Clear();
    }
}
