using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Icons;
using Dako.Menus;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;
using static Dako.ShellStrings;

namespace Dako.ControlCenter;

internal sealed class ConnectivityView : IDisposable
{
    private readonly ModuleTile wifi;
    private readonly ModuleTile bluetooth;
    private readonly ModuleTile hotspot;
    private readonly TextBlock failure = new()
    {
        FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 4, 4, 0), Visibility = Visibility.Collapsed
    };
    private bool reading;
    private bool changing;
    private bool radioReadFailed;
    private bool hotspotReadFailed;
    private bool paused;
    private bool closed;

    internal ConnectivityView(Action<string> open)
    {
        wifi = new(Icon.Wifi, Text("ControlCenterWifi"), Text("ControlCenterChecking"), () => _ = ToggleRadio(RadioKind.WiFi));
        bluetooth = new(Icon.Bluetooth, Text("ControlCenterBluetooth"), Text("ControlCenterChecking"), () => _ = ToggleRadio(RadioKind.Bluetooth));
        hotspot = new(Icon.Hotspot, Text("ControlCenterHotspot"), Text("ControlCenterChecking"), () => _ = ToggleHotspot());
        Panel.Children.Add(wifi);
        Panel.Children.Add(bluetooth);
        Panel.Children.Add(hotspot);
        failure.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        AutomationProperties.SetLiveSetting(failure, AutomationLiveSetting.Polite);
        Panel.Children.Add(failure);
        var settings = new PopUpButton { Label = Text("ControlCenterNetworkSettings"), Margin = new Thickness(0, 3, 0, 0) };
        AutomationProperties.SetName(settings, Text("ControlCenterNetworkSettings"));
        settings.SetMenu(() =>
        [
            new MenuEntry(Text("ControlCenterWifi"), Invoke: () => open("ms-settings:network-wifi")),
            new MenuEntry(Text("ControlCenterBluetooth"), Invoke: () => open("ms-settings:bluetooth")),
            new MenuEntry(Text("ControlCenterHotspot"), Invoke: () => open("ms-settings:network-mobilehotspot"))
        ]);
        Panel.Children.Add(settings);
    }

    internal StackPanel Panel { get; } = new();

    internal void Refresh()
    {
        if (closed || paused || changing || reading) return;
        RefreshHotspot();
        _ = RefreshRadios();
    }

    private async Task RefreshRadios()
    {
        reading = true;
        try
        {
            var radios = await Radio.GetRadiosAsync();
            if (closed || paused || changing) return;
            var wireless = FindRadio(radios, RadioKind.WiFi);
            var ssid = wireless?.State == RadioState.On ? ConnectedSsid() : null;
            UpdateRadio(wifi, wireless, ssid);
            UpdateRadio(bluetooth, FindRadio(radios, RadioKind.Bluetooth));
            radioReadFailed = false;
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            if (!radioReadFailed) SettingsStore.Log(error);
            radioReadFailed = true;
            if (closed || paused || changing) return;
            wifi.Update(Text("ControlCenterUnavailable"));
            bluetooth.Update(Text("ControlCenterUnavailable"));
        }
        finally { reading = false; }
    }

    private static string? ConnectedSsid()
    {
        try
        {
            return NetworkInformation.GetConnectionProfiles().FirstOrDefault(profile =>
                profile.IsWlanConnectionProfile && profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                ?.WlanConnectionProfileDetails?.GetConnectedSsid();
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error)) { return null; }
    }

    private static Radio? FindRadio(IEnumerable<Radio> radios, RadioKind kind) =>
        radios.Where(radio => radio.Kind == kind)
            .FirstOrDefault(radio => radio.State is RadioState.On or RadioState.Off);

    private static void UpdateRadio(ModuleTile tile, Radio? radio, string? activeDetail = null)
    {
        var state = radio?.State;
        tile.Update(state switch
        {
            RadioState.On => string.IsNullOrWhiteSpace(activeDetail) ? Text("ControlCenterOn") : activeDetail,
            RadioState.Off => Text("ControlCenterOff"),
            _ => Text("ControlCenterUnavailable")
        }, state == RadioState.On);
    }

    private void RefreshHotspot()
    {
        try
        {
            var state = GetTethering()?.TetheringOperationalState;
            hotspot.Update(state switch
            {
                TetheringOperationalState.On => Text("ControlCenterOn"),
                TetheringOperationalState.Off => Text("ControlCenterOff"),
                TetheringOperationalState.InTransition => Text("ControlCenterChanging"),
                _ => Text("ControlCenterUnavailable")
            }, state == TetheringOperationalState.On);
            hotspotReadFailed = false;
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            if (!hotspotReadFailed) SettingsStore.Log(error);
            hotspotReadFailed = true;
            hotspot.Update(Text("ControlCenterUnavailable"));
        }
    }

    private async Task ToggleRadio(RadioKind kind)
    {
        if (closed || paused || changing) return;
        var tile = kind == RadioKind.WiFi ? wifi : bluetooth;
        var changed = false;
        SetBusy(tile);
        try
        {
            if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed && !closed && !paused &&
                FindRadio(await Radio.GetRadiosAsync(), kind) is { } radio && !closed && !paused)
            {
                var state = radio.State;
                if (state is RadioState.On or RadioState.Off)
                    changed = await radio.SetStateAsync(state == RadioState.On ? RadioState.Off : RadioState.On) ==
                        RadioAccessStatus.Allowed;
            }
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error)) { SettingsStore.Log(error); }
        finally { changing = false; }
        Finish(changed, kind == RadioKind.WiFi ? "ControlCenterWifiFailed" : "ControlCenterBluetoothFailed");
    }

    private static NetworkOperatorTetheringManager? GetTethering() =>
        NetworkInformation.GetInternetConnectionProfile() is { } profile &&
        NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.Enabled
            ? NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile) : null;

    private async Task ToggleHotspot()
    {
        if (closed || paused || changing) return;
        var tile = hotspot;
        var changed = false;
        SetBusy(tile);
        try
        {
            if (GetTethering() is { } tethering)
            {
                var state = tethering.TetheringOperationalState;
                if (state is TetheringOperationalState.On or TetheringOperationalState.Off)
                {
                    var result = state == TetheringOperationalState.On
                        ? await tethering.StopTetheringAsync() : await tethering.StartTetheringAsync();
                    changed = result.Status == TetheringOperationStatus.Success;
                }
                else
                    changed = state == TetheringOperationalState.InTransition;
            }
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error)) { SettingsStore.Log(error); }
        finally { changing = false; }
        Finish(changed, "ControlCenterHotspotFailed");
    }

    private void SetBusy(ModuleTile tile)
    {
        changing = true;
        failure.Visibility = Visibility.Collapsed;
        tile.Update(Text("ControlCenterChanging"));
        wifi.IsEnabled = bluetooth.IsEnabled = hotspot.IsEnabled = false;
    }

    private void Finish(bool changed, string error)
    {
        if (closed) return;
        wifi.IsEnabled = bluetooth.IsEnabled = hotspot.IsEnabled = true;
        if (!changed)
        {
            failure.Text = Text(error);
            failure.Visibility = Visibility.Visible;
        }
        Refresh();
    }

    internal void Resume() => paused = false;
    internal void Pause() => paused = true;
    public void Dispose() => closed = true;
}
