using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Forms = System.Windows.Forms;

namespace Dako;

internal enum AwakeCondition { OnAcPower, MultipleDisplays, SelectedApp, BatteryAboveMinimum }

internal sealed class KeepAwakeFeature(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save) : IFeature
{
    internal const string Id = "keep-awake";
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private Window? overlay;
    private IDisposable? shortcut;
    private TextBlock? indicator;
    private long end;
    private bool active;
    private bool requestedDisplay;
    private SafeFileHandle? powerRequest;
    private bool renewRequest;
    private bool displayOn;
    private AwakeCondition? condition;
    private string? appPath;
    internal bool IsActive => active;
    internal bool IsConditional => condition is not null;
    internal TimeSpan? Remaining => active && condition is null && end != long.MaxValue
        ? TimeSpan.FromMilliseconds(Math.Max(0, end - Environment.TickCount64)) : null;

    internal void SetPanelDuration(int? minutes)
    {
        if (minutes is int duration) Activate(duration, read().KeepAwakeDisplayOn);
        else Release();
    }

    internal void Toggle()
    {
        if (active) Release();
        else Activate(read().KeepAwakeLastMinutes, read().KeepAwakeDisplayOn);
    }

    public void Start()
    {
        timer.Tick += Tick;
        shortcut = hotkeys.Register("awake.open", "Open Keep Awake", 3, 0x41, Open);
        SystemEvents.PowerModeChanged += PowerModeChanged;
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= PowerModeChanged;
        Release();
        timer.Tick -= Tick;
        overlay?.Close();
        shortcut?.Dispose();
        shortcut = null;
    }
    public FrameworkElement SettingsView => UtilityUi.Button("Open Keep Awake", Open);
    internal void Open() => UtilityUi.Show(overlay, "Keep Awake", 440, 500, Build, window => overlay = window);

    private FrameworkElement Build(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(UtilityUi.Text("Keep Awake", 17));
        var saved = read();
        var display = UtilityUi.Toggle("Keep display on too", active || condition is not null ? displayOn : saved.KeepAwakeDisplayOn, enabled =>
        {
            if (active && !SetRequest(true, enabled))
            {
                if (indicator is not null) indicator.Text = "Windows did not accept the display request.";
                return;
            }
            displayOn = enabled;
            save(read() with { KeepAwakeDisplayOn = enabled });
            Tick(this, EventArgs.Empty);
        });
        panel.Children.Add(display);
        var buttons = new WrapPanel();
        foreach (var minutes in new[] { 15, 30, 60, 0 })
        {
            var label = minutes == 0 ? "Until Stopped" : $"{minutes} min";
            buttons.Children.Add(UtilityUi.Button(label, () => Activate(minutes, display.IsChecked == true)));
        }
        panel.Children.Add(buttons);
        var duration = Number(panel, "Custom duration (minutes)", saved.KeepAwakeCustomMinutes);
        panel.Children.Add(UtilityUi.Button("Start Custom Timer", () =>
        {
            if (!int.TryParse(duration.Text, out var minutes) || minutes is < 1 or > 720)
                throw new InvalidOperationException("Enter a duration from 1 to 720 minutes.");
            Activate(minutes, display.IsChecked == true);
            save(read() with { KeepAwakeCustomMinutes = minutes });
        }));
        panel.Children.Add(UtilityUi.Button("Add 5 Minutes", () =>
        {
            if (active && condition is null && end != long.MaxValue)
            {
                end = Math.Min(end + 300_000, Environment.TickCount64 + 720 * 60_000L);
                Tick(this, EventArgs.Empty);
            }
        }));
        panel.Children.Add(UtilityUi.Text("Keep awake while"));
        var rule = new ComboBox
        {
            ItemsSource = new[] { "On AC power", "Two or more displays connected", "Selected app has an open window", "Battery meets minimum charge" },
            SelectedIndex = (int)(condition ?? saved.KeepAwakeCondition)
        };
        panel.Children.Add(rule);
        System.Windows.Automation.AutomationProperties.SetName(rule, "Keep Awake condition");
        var battery = new StackPanel();
        var minimum = Number(battery, "Minimum battery charge (%)", saved.KeepAwakeBatteryMinimum);
        panel.Children.Add(battery);
        var selectedPath = appPath ?? saved.KeepAwakeAppPath;
        var chooseApp = new Button { Margin = new Thickness(2), Padding = new Thickness(6, 4, 6, 4) };
        chooseApp.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = "Applications|*.exe" };
            if (picker.ShowDialog(owner) != true)
                return;
            selectedPath = picker.FileName;
            RefreshApp();
        };
        void RefreshApp()
        {
            chooseApp.Content = selectedPath is null ? "Choose an app…" : Path.GetFileName(selectedPath);
            chooseApp.ToolTip = selectedPath;
            chooseApp.Visibility = rule.SelectedIndex == (int)AwakeCondition.SelectedApp ? Visibility.Visible : Visibility.Collapsed;
            battery.Visibility = rule.SelectedIndex == (int)AwakeCondition.BatteryAboveMinimum ? Visibility.Visible : Visibility.Collapsed;
        }
        panel.Children.Add(chooseApp);
        rule.SelectionChanged += (_, _) => RefreshApp();
        RefreshApp();
        panel.Children.Add(UtilityUi.Button("Start Conditional Keep Awake", () =>
        {
            var selected = (AwakeCondition)rule.SelectedIndex;
            if (selected == AwakeCondition.SelectedApp && selectedPath is null)
            {
                indicator!.Text = "Choose an app first.";
                return;
            }
            var level = read().KeepAwakeBatteryMinimum;
            if (selected == AwakeCondition.BatteryAboveMinimum && (!int.TryParse(minimum.Text, out level) || level is < 5 or > 95))
                throw new InvalidOperationException("Enter a minimum battery level from 5 to 95 percent.");
            save(read() with { KeepAwakeCondition = selected, KeepAwakeAppPath = selectedPath, KeepAwakeBatteryMinimum = level });
            condition = selected;
            appPath = selectedPath;
            displayOn = display.IsChecked == true;
            timer.Start();
            Tick(this, EventArgs.Empty);
        }));
        panel.Children.Add(UtilityUi.Button("Stop Keep Awake", Release));
        indicator = UtilityUi.Text("");
        owner.Closed += (_, _) => indicator = null;
        panel.Children.Add(indicator);
        Tick(this, EventArgs.Empty);
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static TextBox Number(StackPanel panel, string label, int value)
    {
        panel.Children.Add(UtilityUi.Text(label));
        var input = new TextBox { Text = value.ToString(), MaxLength = 3 };
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        panel.Children.Add(input);
        return input;
    }

    private void Activate(int minutes, bool display)
    {
        if (!SetRequest(true, display))
            throw new InvalidOperationException("Windows did not accept this power request.");
        condition = null;
        displayOn = display;
        end = minutes == 0 ? long.MaxValue : Environment.TickCount64 + minutes * 60_000L;
        timer.Start();
        Tick(this, EventArgs.Empty);
        save(read() with { KeepAwakeLastMinutes = minutes });
    }

    private void Release()
    {
        condition = null;
        renewRequest = false;
        timer.Stop();
        SetRequest(false, false);
        if (indicator is not null)
            indicator.Text = "Off";
    }

    private void PowerModeChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume)
            ui.BeginInvoke(RestoreAfterResume);
    }

    private void RestoreAfterResume()
    {
        if (!timer.IsEnabled)
            return;
        renewRequest = active;
        Tick(this, EventArgs.Empty);
    }

    private void Tick(object? sender, EventArgs args)
    {
        if (condition is { } rule)
        {
            var shouldStayAwake = rule switch
            {
                AwakeCondition.OnAcPower => Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Online,
                AwakeCondition.MultipleDisplays => Forms.Screen.AllScreens.Length > 1,
                AwakeCondition.BatteryAboveMinimum => HasMinimumBattery(read().KeepAwakeBatteryMinimum),
                _ => WindowService.Enumerate().Select(window => window.ProcessId).Distinct()
                    .Any(pid => string.Equals(WindowAppInfo.Executable(pid), appPath, StringComparison.OrdinalIgnoreCase))
            };
            var desiredDisplay = shouldStayAwake && displayOn;
            var accepted = SetRequest(shouldStayAwake, desiredDisplay);
            if (indicator is not null)
                indicator.Text = !accepted ? "Windows did not accept the power request." :
                    active ? "Keeping awake while the condition is met" : "Waiting for the condition";
            return;
        }
        if (!active)
        {
            if (indicator is not null)
                indicator.Text = "Off";
            return;
        }

        var remaining = end - Environment.TickCount64;
        if (remaining <= 0)
        {
            Release();
            return;
        }
        var restored = !renewRequest || SetRequest(true, displayOn);
        if (indicator is not null)
            indicator.Text = !restored ? "Windows could not renew the power request. Retrying…" :
                end == long.MaxValue ? "Keeping awake until stopped" : FormatRemaining(remaining);
    }

    internal static bool BatteryMeetsMinimum(float charge, int minimum) => charge is >= 0 and <= 1 && charge >= minimum / 100f;

    private static bool HasMinimumBattery(int minimum)
    {
        var power = Forms.SystemInformation.PowerStatus;
        return power.BatteryChargeStatus != Forms.BatteryChargeStatus.Unknown &&
            (power.BatteryChargeStatus & Forms.BatteryChargeStatus.NoSystemBattery) == 0 &&
            BatteryMeetsMinimum(power.BatteryLifePercent, minimum);
    }

    internal static string FormatRemaining(long milliseconds)
    {
        var seconds = (Math.Max(0, milliseconds) + 999) / 1000;
        return $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00} remaining";
    }

    private bool SetRequest(bool enabled, bool display)
    {
        if (!renewRequest && active == enabled && requestedDisplay == display)
            return true;
        SafeFileHandle? next = null;
        if (enabled)
        {
            next = CreatePowerRequest(display);
            if (next is null)
                return false;
        }
        if (powerRequest is { } previous)
        {
            if (requestedDisplay)
                PowerClearRequest(previous, RequestType.Display);
            PowerClearRequest(previous, RequestType.System);
            previous.Dispose();
        }
        powerRequest = next;
        renewRequest = false;
        active = enabled;
        requestedDisplay = display;
        return true;
    }

    internal static SafeFileHandle? CreatePowerRequest(bool display)
    {
        var reason = Marshal.StringToHGlobalUni("Dako Keep Awake");
        try
        {
            var context = new ReasonContext { Flags = 1, SimpleReason = reason };
            var request = PowerCreateRequest(ref context);
            if (request.IsInvalid || !PowerSetRequest(request, RequestType.System))
            {
                request.Dispose();
                return null;
            }
            if (display && !PowerSetRequest(request, RequestType.Display))
            {
                PowerClearRequest(request, RequestType.System);
                request.Dispose();
                return null;
            }
            return request;
        }
        finally { Marshal.FreeHGlobal(reason); }
    }

    private enum RequestType { Display, System }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        internal uint Version;
        internal uint Flags;
        internal IntPtr SimpleReason;
        // Reserve the rest of the native union for its larger detailed-reason member.
        private uint unusedId;
        private uint unusedCount;
        private IntPtr unusedStrings;
    }

    [DllImport("kernel32.dll")]
    private static extern SafeFileHandle PowerCreateRequest(ref ReasonContext context);
    [DllImport("kernel32.dll")]
    private static extern bool PowerSetRequest(SafeFileHandle request, RequestType type);
    [DllImport("kernel32.dll")]
    private static extern bool PowerClearRequest(SafeFileHandle request, RequestType type);
}
