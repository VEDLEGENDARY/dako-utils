using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using Dako.Icons;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace Dako.ControlCenter;

internal sealed class ConnectivityView : IDisposable
{
    private readonly Action<string> open;
    private readonly ModuleTile wifi;
    private readonly ModuleTile bluetooth;
    private readonly ModuleTile hotspot;
    private bool reading;
    private bool changing;
    private bool radioReadFailed;
    private bool hotspotReadFailed;
    private bool closed;

    internal ConnectivityView(Action<string> open)
    {
        this.open = open;
        wifi = new(Icon.Wifi, "Wi-Fi", "Checking…", () => _ = ToggleRadio(RadioKind.WiFi));
        bluetooth = new(Icon.Bluetooth, "Bluetooth", "Checking…", () => _ = ToggleRadio(RadioKind.Bluetooth));
        hotspot = new(Icon.Hotspot, "Hotspot", "Checking…", () => _ = ToggleHotspot());
        Panel.Children.Add(wifi);
        Panel.Children.Add(bluetooth);
        Panel.Children.Add(hotspot);
    }

    internal StackPanel Panel { get; } = new();

    internal void Refresh()
    {
        if (closed || changing || reading) return;
        RefreshHotspot();
        _ = RefreshRadios();
    }

    private async Task RefreshRadios()
    {
        reading = true;
        try
        {
            var radios = await Radio.GetRadiosAsync();
            if (closed || changing) return;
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
            if (closed || changing) return;
            wifi.Update("Unavailable · Settings");
            bluetooth.Update("Unavailable · Settings");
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
            RadioState.On => string.IsNullOrWhiteSpace(activeDetail) ? "On" : activeDetail,
            RadioState.Off => "Off",
            _ => "Unavailable · Settings"
        }, state == RadioState.On);
    }

    private void RefreshHotspot()
    {
        try
        {
            var state = GetTethering()?.TetheringOperationalState;
            hotspot.Update(state switch
            {
                TetheringOperationalState.On => "On",
                TetheringOperationalState.Off => "Off",
                TetheringOperationalState.InTransition => "Changing…",
                _ => "Unavailable · Settings"
            }, state == TetheringOperationalState.On);
            hotspotReadFailed = false;
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            if (!hotspotReadFailed) SettingsStore.Log(error);
            hotspotReadFailed = true;
            hotspot.Update("Unavailable · Settings");
        }
    }

    private async Task ToggleRadio(RadioKind kind)
    {
        if (closed || changing) return;
        var tile = kind == RadioKind.WiFi ? wifi : bluetooth;
        var changed = false;
        SetBusy(tile);
        try
        {
            if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed && !closed &&
                FindRadio(await Radio.GetRadiosAsync(), kind) is { } radio && !closed)
            {
                var state = radio.State;
                if (state is RadioState.On or RadioState.Off)
                    changed = await radio.SetStateAsync(state == RadioState.On ? RadioState.Off : RadioState.On) ==
                        RadioAccessStatus.Allowed;
            }
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error)) { SettingsStore.Log(error); }
        finally { changing = false; }
        Finish(tile, changed, kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth");
    }

    private static NetworkOperatorTetheringManager? GetTethering() =>
        NetworkInformation.GetInternetConnectionProfile() is { } profile &&
        NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.Enabled
            ? NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile) : null;

    private async Task ToggleHotspot()
    {
        if (closed || changing) return;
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
        Finish(tile, changed, "ms-settings:network-mobilehotspot");
    }

    private void SetBusy(ModuleTile tile)
    {
        changing = true;
        tile.Update("Changing…");
        tile.IsEnabled = false;
    }

    private void Finish(ModuleTile tile, bool changed, string fallback)
    {
        if (closed) return;
        tile.IsEnabled = true;
        if (changed) Refresh();
        else
        {
            tile.Update("Open settings");
            open(fallback);
        }
    }

    public void Dispose() => closed = true;
}
