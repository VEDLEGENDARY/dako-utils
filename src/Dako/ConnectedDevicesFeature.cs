using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class ConnectedDevicesFeature(Func<AppSettings> read, Action<AppSettings> save, Action<string> notice) : IFeature
{
    internal const string Id = "connected-devices";
    private const string UsbInterface = "System.Devices.InterfaceClassGuid:={a5dcbf10-6530-11d2-901f-00c04fb951ed}";
    private const string BatteryProperty = "System.Devices.BatteryLife";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly List<DeviceWatcher> watchers = [];
    private readonly HashSet<DeviceWatcher> ready = [];
    private readonly Dictionary<(DeviceWatcher Watcher, string Id), DeviceInformation> devices = [];
    private event Action? Changed;
    private int viewers;
    private bool suspended;
    private bool running;

    public void Start()
    {
        running = true;
        SystemEvents.PowerModeChanged += PowerChanged;
        UpdateLifetime();
    }

    public void SettingsChanged() => UpdateLifetime();

    private void UpdateLifetime()
    {
        if (!running || suspended || viewers == 0 && !read().AccessoryNotices)
        {
            StopWatchers();
            return;
        }
        if (watchers.Count > 0) return;
        StartWatcher(UsbInterface, DeviceInformationKind.DeviceInterface, "DevicesUsb");
        StartWatcher(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            DeviceInformationKind.AssociationEndpoint, "DevicesBluetooth");
        StartWatcher(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            DeviceInformationKind.AssociationEndpoint, "DevicesBluetooth");
    }

    private void StartWatcher(string selector, DeviceInformationKind kind, string label)
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(selector, [BatteryProperty], kind);
            watchers.Add(watcher);
            watcher.Added += (sender, device) => Queue(sender, () =>
            {
                bool added = devices.TryAdd((sender, device.Id), device);
                if (added && ready.Contains(sender) && read().AccessoryNotices)
                    Say(device, Text("DevicesConnected"));
                if (added) Changed?.Invoke();
            });
            watcher.Updated += (sender, update) => Queue(sender, () =>
            {
                if (!devices.TryGetValue((sender, update.Id), out var device)) return;
                int? oldBattery = Battery(device);
                device.Update(update);
                if (read().AccessoryNotices && oldBattery is > 20 && Battery(device) is <= 20)
                    Say(device, Text("DevicesLowBattery"));
                Changed?.Invoke();
            });
            watcher.Removed += (sender, update) => Queue(sender, () =>
            {
                if (!devices.Remove((sender, update.Id), out var device)) return;
                if (ready.Contains(sender) && read().AccessoryNotices) Say(device, Text("DevicesDisconnected"));
                Changed?.Invoke();
            });
            watcher.EnumerationCompleted += (sender, _) => Queue(sender, () => { ready.Add(sender); Changed?.Invoke(); });
            watcher.Start();

            void Say(DeviceInformation info, string action)
            {
                string name = string.IsNullOrWhiteSpace(info.Name) ? Text(label) : info.Name;
                var battery = Battery(info);
                notice(battery.HasValue ? $"{name} · {action} · {battery}%" : $"{name} · {action}");
            }
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or ArgumentException)
        {
            SettingsStore.Log(error);
        }
    }

    private static int? Battery(DeviceInformation info) =>
        info.Properties.TryGetValue(BatteryProperty, out var value) ? value switch
        {
            byte percent when percent <= 100 => percent,
            uint percent when percent <= 100 => (int)percent,
            int percent when percent is >= 0 and <= 100 => percent,
            _ => null
        } : null;

    private void Queue(DeviceWatcher source, Action apply) => ui.InvokeAsync(() =>
    {
        if (watchers.Contains(source)) apply();
    }, DispatcherPriority.Background);

    private void PowerChanged(object sender, PowerModeChangedEventArgs args) => ui.InvokeAsync(() =>
    {
        if (args.Mode is PowerModes.Suspend or PowerModes.Resume)
        {
            suspended = args.Mode == PowerModes.Suspend;
            UpdateLifetime();
        }
    });

    private void StopWatchers()
    {
        if (watchers.Count == 0) return;
        foreach (var watcher in watchers)
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                watcher.Stop();
        watchers.Clear();
        ready.Clear();
        devices.Clear();
        Changed?.Invoke();
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var list = new ListBox();
            var status = UtilityUi.Text(string.Empty);
            var title = Text("DevicesTitle");
            System.Windows.Automation.AutomationProperties.SetName(list, title);
            var panel = SettingsSchema.Rows(
                SettingsSchema.Toggle(Text("DevicesNotices"), read().AccessoryNotices,
                    value => save(read() with { AccessoryNotices = value })),
                new SettingsSchema.Row(string.Empty, () => status),
                new SettingsSchema.Row(title, () => list));
            bool watching = false;
            void Update()
            {
                var items = devices.Values.Select(device => (device.Name, Battery(device))).Where(item => !string.IsNullOrWhiteSpace(item.Name))
                    .Distinct().OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                list.ItemsSource = items.Select(item => item.Item2 is { } charge ? $"{item.Name} · {charge}%" : item.Name).ToArray();
                status.Text = items.Length > 0 ? string.Empty : Text(watchers.Count > 0 && ready.Count < watchers.Count
                    ? "DevicesDiscovering" : "DevicesEmpty");
            }
            void SetVisible(bool visible)
            {
                if (watching == visible) return;
                watching = visible;
                if (visible) { viewers++; Changed += Update; }
                else { viewers--; Changed -= Update; }
                UpdateLifetime();
                if (visible) Update();
            }
            panel.Loaded += (_, _) => SetVisible(panel.IsVisible);
            panel.IsVisibleChanged += (_, _) => SetVisible(panel.IsLoaded && panel.IsVisible);
            panel.Unloaded += (_, _) => SetVisible(false);
            return panel;
        }
    }

    public void Dispose()
    {
        running = false;
        SystemEvents.PowerModeChanged -= PowerChanged;
        StopWatchers();
    }
}
