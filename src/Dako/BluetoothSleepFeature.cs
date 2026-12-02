using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Windows.Devices.Radios;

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
            var panel = new StackPanel();
            var status = UtilityUi.Text(enabled ? "Bluetooth sleep handling is enabled." : "Bluetooth sleep handling is off.");
            var toggle = new CheckBox { Content = "Turn Bluetooth off during sleep", IsChecked = enabled, Foreground = System.Windows.Media.Brushes.White };
            toggle.Click += async (_, _) =>
            {
                var turnOff = toggle.IsChecked == true;
                if (!turnOff)
                {
                    save(read() with { BluetoothOffDuringSleep = false });
                    return;
                }

                toggle.IsEnabled = false;
                status.Text = "Checking Windows radio access…";
                try
                {
                    var access = await Radio.RequestAccessAsync();
                    if (!running)
                        return;
                    if (access == RadioAccessStatus.Allowed && (await Radio.GetRadiosAsync()).Any(radio => radio.Kind == RadioKind.Bluetooth))
                    {
                        save(read() with { BluetoothOffDuringSleep = true });
                        toggle.IsChecked = read().BluetoothOffDuringSleep;
                        status.Text = toggle.IsChecked == true ? "Bluetooth sleep handling is enabled." : "The preference could not be saved.";
                    }
                    else
                    {
                        toggle.IsChecked = false;
                        status.Text = "Bluetooth radio control is unavailable.";
                    }
                }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    toggle.IsChecked = false;
                    status.Text = "Windows did not grant radio control.";
                }
                finally { toggle.IsEnabled = running; }
            };
            panel.Children.Add(toggle);
            panel.Children.Add(status);
            var radios = UtilityUi.Text(string.Empty);
            var refresh = new Button { Content = "Check Bluetooth Radios" };
            refresh.Click += async (_, _) =>
            {
                refresh.IsEnabled = false;
                try
                {
                    var available = (await Radio.GetRadiosAsync()).Where(radio => radio.Kind == RadioKind.Bluetooth).ToArray();
                    radios.Text = available.Length == 0 ? "No Bluetooth radios reported." :
                        string.Join(Environment.NewLine, available.Select(radio => $"{radio.Name} · {radio.State}"));
                }
                catch (Exception error) { SettingsStore.Log(error); radios.Text = "Bluetooth status is unavailable."; }
                finally { refresh.IsEnabled = running; }
            };
            panel.Children.Add(refresh);
            panel.Children.Add(radios);
            return panel;
        }
    }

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
