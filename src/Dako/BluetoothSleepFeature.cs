using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Controls;
using Microsoft.Win32;
using Windows.Devices.Radios;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class BluetoothSleepFeature(Func<AppSettings> read, Action<AppSettings> save) : IFeature
{
    internal const string Id = "bluetooth-sleep";
    private readonly SemaphoreSlim transition = new(1);
    private readonly List<Radio> disabled = [];
    private volatile bool running;
    private volatile bool enabled;

    public void Start()
    {
        running = true;
        enabled = read().BluetoothOffDuringSleep;
        SystemEvents.PowerModeChanged += OnPowerMode;
    }

    public void SettingsChanged()
    {
        enabled = read().BluetoothOffDuringSleep;
        if (!enabled)
            _ = Transition(suspend: false);
    }

    public void Dispose()
    {
        running = enabled = false;
        SystemEvents.PowerModeChanged -= OnPowerMode;
        _ = Transition(suspend: false);
    }
    public FrameworkElement SettingsView
    {
        get
        {
            var title = Text("BluetoothSleepToggle");
            var refreshTitle = Text("BluetoothSleepRefresh");
            var status = UtilityUi.Text(CurrentStatus());
            var toggle = new Toggle { Content = title, IsChecked = enabled };
            AutomationProperties.SetName(toggle, title);
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            toggle.Click += async (_, _) =>
            {
                var turnOff = toggle.IsChecked == true;
                if (!turnOff)
                {
                    save(read() with { BluetoothOffDuringSleep = false });
                    toggle.IsChecked = read().BluetoothOffDuringSleep;
                    SetStatus(toggle.IsChecked == true ? "BluetoothSleepSaveFailed" : "BluetoothSleepDisabled");
                    return;
                }

                toggle.IsEnabled = false;
                SetStatus("BluetoothSleepChecking");
                try
                {
                    var access = await Radio.RequestAccessAsync();
                    if (!running)
                        return;
                    if (access != RadioAccessStatus.Allowed)
                    {
                        toggle.IsChecked = false;
                        SetStatus("BluetoothSleepDenied");
                        return;
                    }
                    bool available = (await Radio.GetRadiosAsync()).Any(radio => radio.Kind == RadioKind.Bluetooth);
                    if (!running) return;
                    if (!available)
                    {
                        toggle.IsChecked = false;
                        SetStatus("BluetoothSleepUnavailable");
                        return;
                    }
                    save(read() with { BluetoothOffDuringSleep = true });
                    toggle.IsChecked = read().BluetoothOffDuringSleep;
                    SetStatus(toggle.IsChecked == true ? "BluetoothSleepEnabled" : "BluetoothSleepSaveFailed");
                }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    toggle.IsChecked = false;
                    SetStatus("BluetoothSleepDenied");
                }
                finally { toggle.IsEnabled = running; }
            };
            var radios = UtilityUi.Text(string.Empty);
            AutomationProperties.SetLiveSetting(radios, AutomationLiveSetting.Polite);
            var refresh = new Button { Content = refreshTitle };
            refresh.SetResourceReference(FrameworkElement.StyleProperty, "ShellButton");
            refresh.Click += (_, _) => _ = RefreshRadios();
            return SettingsSchema.Rows(
                new SettingsSchema.Row(title, () => toggle),
                new SettingsSchema.Row(string.Empty, () => status),
                new SettingsSchema.Row(refreshTitle, () => refresh),
                new SettingsSchema.Row(string.Empty, () => radios));

            string CurrentStatus() => Text(enabled ? "BluetoothSleepEnabled" : "BluetoothSleepDisabled");

            void SetStatus(string key)
            {
                status.Text = Text(key);
                AccessibilityAnnouncements.Live(status);
            }

            async Task RefreshRadios()
            {
                refresh.IsEnabled = false;
                try
                {
                    var available = (await Radio.GetRadiosAsync()).Where(radio => radio.Kind == RadioKind.Bluetooth).ToArray();
                    radios.Text = available.Length == 0 ? Text("BluetoothSleepNoRadios") :
                        string.Join(Environment.NewLine, available.Select(radio => $"{radio.Name} · {RadioStatus(radio.State)}"));
                }
                catch (Exception error) { SettingsStore.Log(error); radios.Text = Text("BluetoothSleepStatusUnavailable"); }
                finally
                {
                    refresh.IsEnabled = running;
                    AccessibilityAnnouncements.Live(radios);
                }
            }
        }
    }

    private static string RadioStatus(RadioState state) => Text(state switch
    {
        RadioState.On => "BluetoothRadioOn",
        RadioState.Off => "BluetoothRadioOff",
        RadioState.Disabled => "BluetoothRadioDisabled",
        _ => "BluetoothRadioUnknown"
    });

    private void OnPowerMode(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Suspend && enabled)
            _ = Transition(suspend: true);
        else if (args.Mode == PowerModes.Resume)
            _ = Transition(suspend: false);
    }

    private async Task Transition(bool suspend)
    {
        await transition.WaitAsync();
        try
        {
            if (suspend && running && enabled)
            {
                var radios = await Radio.GetRadiosAsync();
                foreach (var radio in radios)
                {
                    if (!running || !enabled)
                        break;
                    try
                    {
                        if (radio.Kind == RadioKind.Bluetooth && radio.State == RadioState.On &&
                            await radio.SetStateAsync(RadioState.Off) == RadioAccessStatus.Allowed && !disabled.Contains(radio))
                            disabled.Add(radio);
                    }
                    catch (Exception error) { SettingsStore.Log(error); }
                }
            }
            else if (!suspend)
            {
                for (var attempt = 0; attempt < 3 && disabled.Count > 0; attempt++)
                {
                    if (attempt > 0)
                        await Task.Delay(TimeSpan.FromMilliseconds(500));

                    foreach (var radio in disabled.ToArray())
                    {
                        try
                        {
                            var state = radio.State;
                            if (state == RadioState.On || (state == RadioState.Off &&
                                await radio.SetStateAsync(RadioState.On) == RadioAccessStatus.Allowed))
                                disabled.Remove(radio);
                        }
                        catch (Exception error) { SettingsStore.Log(error); }
                    }
                }
            }
        }
        catch (Exception error) { SettingsStore.Log(error); }
        finally { transition.Release(); }
    }
}
