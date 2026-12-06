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
using static Dako.ShellStrings;

namespace Dako;

internal enum AwakeCondition { OnAcPower, MultipleDisplays, SelectedApp, BatteryAboveMinimum }

internal sealed class KeepAwakeFeature(HotkeyService hotkeys, Func<AppSettings> read, Action<AppSettings> save,
    Func<bool, IDisposable?>? createRequest = null, Func<long>? elapsedMilliseconds = null,
    Func<TimeSpan, Action, IDisposable>? scheduleCheck = null) : IOpenableFeature
{
    internal const string Id = "keep-awake";
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private Window? overlay;
    private TextBlock? indicator;
    private IDisposable? check;
    private IDisposable? indicatorClock;
    private IDisposable? windowWatch;
    private bool powerWatching;
    private bool displayWatching;
    private bool disposed;
    private long end;
    private bool active;
    private bool requestedDisplay;
    private IDisposable? powerRequest;
    private bool renewRequest;
    private bool displayOn;
    private AwakeCondition? condition;
    private string? appPath;
    private string? statusError;
    private (bool Active, AwakeCondition? Condition, long End, string? Error) published;
    internal bool IsActive => active;
    internal event Action? StateChanged;
    internal bool IsConditional => condition is not null;
    private long ElapsedMilliseconds => elapsedMilliseconds?.Invoke() ?? Environment.TickCount64;
    internal TimeSpan? Remaining => active && condition is null && end != long.MaxValue
        ? TimeSpan.FromMilliseconds(Math.Max(0, end - ElapsedMilliseconds)) : null;
    internal string StatusText => statusError is { } error ? Text(error)
        : condition is not null ? Text(active ? "KeepAwakeConditionActive" : "KeepAwakeConditionWaiting")
        : Remaining is { } remaining ? FormatRemaining((long)remaining.TotalMilliseconds)
        : Text(active ? "IslandKeepAwakeUntilStopped" : "ControlCenterOff");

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

    public void Start(FeatureContext context) =>
        context.Own(hotkeys.Register("awake.open", Text("KeepAwakeOpen"), 3, 0x41, Open));

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Release();
        overlay?.Close();
    }
    public FrameworkElement SettingsView => SettingsSchema.Command(Text("KeepAwakeOpen"), Open);
    public void Open()
    {
        if (!disposed)
            UtilityUi.Show(overlay, Text("IslandKeepAwake"), 440, 500, Build, window => overlay = window);
    }

    private FrameworkElement Build(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(UtilityUi.Text(Text("IslandKeepAwake"), 17));
        var saved = read();
        var display = SettingsSchema.ToggleControl(Text("KeepAwakeDisplay"), active || condition is not null ? displayOn : saved.KeepAwakeDisplayOn, enabled =>
        {
            if (active && !SetRequest(true, enabled))
            {
                if (indicator is not null) indicator.Text = Text("KeepAwakeDisplayRejected");
                return;
            }
            displayOn = enabled;
            save(read() with { KeepAwakeDisplayOn = enabled });
            Evaluate();
        });
        panel.Children.Add(display);
        var buttons = new WrapPanel();
        foreach (var minutes in new[] { 15, 30, 60, 0 })
        {
            var label = minutes == 0 ? Text("KeepAwakeUntilStopped") : string.Format(Text("IslandTimerMinutes"), minutes);
            buttons.Children.Add(UtilityUi.Button(label, () => Activate(minutes, display.IsChecked == true)));
        }
        panel.Children.Add(buttons);
        var duration = Number(panel, Text("KeepAwakeCustomDuration"), saved.KeepAwakeCustomMinutes);
        panel.Children.Add(UtilityUi.Button(Text("KeepAwakeStartTimer"), () =>
        {
            if (!int.TryParse(duration.Text, out var minutes) || minutes is < 1 or > 720)
                throw new InvalidOperationException(Text("KeepAwakeInvalidDuration"));
            Activate(minutes, display.IsChecked == true);
            save(read() with { KeepAwakeCustomMinutes = minutes });
        }));
        panel.Children.Add(UtilityUi.Button(Text("KeepAwakeExtend"), () =>
        {
            if (active && condition is null && end != long.MaxValue)
            {
                end = Math.Min(end + 300_000, ElapsedMilliseconds + 720 * 60_000L);
                Evaluate();
            }
        }));
        panel.Children.Add(UtilityUi.Text(Text("KeepAwakeRuleIntroduction")));
        var rule = new ComboBox
        {
            ItemsSource = new[] { Text("KeepAwakeOnAc"), Text("KeepAwakeMultipleDisplays"),
                Text("KeepAwakeAppHasWindow"), Text("KeepAwakeBatteryThreshold") },
            SelectedIndex = (int)(condition ?? saved.KeepAwakeCondition)
        };
        panel.Children.Add(rule);
        System.Windows.Automation.AutomationProperties.SetName(rule, Text("KeepAwakeRuleIntroduction"));
        var battery = new StackPanel();
        var minimum = Number(battery, Text("KeepAwakeMinimumBattery"), saved.KeepAwakeBatteryMinimum);
        panel.Children.Add(battery);
        var selectedPath = appPath ?? saved.KeepAwakeAppPath;
        var chooseApp = new Button { Margin = new Thickness(2), Padding = new Thickness(6, 4, 6, 4) };
        chooseApp.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = Text("KeepAwakeApplications") + "|*.exe" };
            if (picker.ShowDialog(owner) != true)
                return;
            selectedPath = picker.FileName;
            RefreshApp();
        };
        void RefreshApp()
        {
            chooseApp.Content = selectedPath is null ? Text("KeepAwakeChooseApp") : Path.GetFileName(selectedPath);
            chooseApp.ToolTip = selectedPath;
            chooseApp.Visibility = rule.SelectedIndex == (int)AwakeCondition.SelectedApp ? Visibility.Visible : Visibility.Collapsed;
            battery.Visibility = rule.SelectedIndex == (int)AwakeCondition.BatteryAboveMinimum ? Visibility.Visible : Visibility.Collapsed;
        }
        panel.Children.Add(chooseApp);
        rule.SelectionChanged += (_, _) => RefreshApp();
        RefreshApp();
        panel.Children.Add(UtilityUi.Button(Text("KeepAwakeStartCondition"), () =>
        {
            var selected = (AwakeCondition)rule.SelectedIndex;
            if (selected == AwakeCondition.SelectedApp && selectedPath is null)
            {
                indicator!.Text = Text("KeepAwakeAppRequired");
                return;
            }
            var level = read().KeepAwakeBatteryMinimum;
            if (selected == AwakeCondition.BatteryAboveMinimum && (!int.TryParse(minimum.Text, out level) || level is < 5 or > 95))
                throw new InvalidOperationException(Text("KeepAwakeInvalidBattery"));
            save(read() with { KeepAwakeCondition = selected, KeepAwakeAppPath = selectedPath, KeepAwakeBatteryMinimum = level });
            condition = selected;
            appPath = selectedPath;
            end = 0;
            displayOn = display.IsChecked == true;
            UpdateSubscriptions();
            Evaluate();
        }));
        panel.Children.Add(UtilityUi.Button(Text("KeepAwakeStop"), Release));
        indicator = UtilityUi.Text(string.Empty);
        indicator.IsVisibleChanged += (_, _) => UpdateIndicator();
        owner.Closed += (_, _) =>
        {
            indicator = null;
            UpdateIndicator();
        };
        panel.Children.Add(indicator);
        UpdateIndicator();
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
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!SetRequest(true, display))
            throw new InvalidOperationException(Text("KeepAwakeRequestRejected"));
        condition = null;
        displayOn = display;
        end = minutes == 0 ? long.MaxValue : ElapsedMilliseconds + minutes * 60_000L;
        UpdateSubscriptions();
        try { save(read() with { KeepAwakeLastMinutes = minutes }); }
        finally { Evaluate(); }
    }

    private void Release()
    {
        condition = null;
        appPath = null;
        end = 0;
        renewRequest = false;
        statusError = null;
        SetRequest(false, false);
        check?.Dispose();
        check = null;
        UpdateSubscriptions();
        PublishState();
    }

    private void UpdateSubscriptions()
    {
        bool needsPower = active || condition is not null;
        if (powerWatching != needsPower)
        {
            powerWatching = needsPower;
            if (needsPower)
            {
                SystemEvents.PowerModeChanged += PowerModeChanged;
                SystemEvents.TimeChanged += TimeChanged;
            }
            else
            {
                SystemEvents.PowerModeChanged -= PowerModeChanged;
                SystemEvents.TimeChanged -= TimeChanged;
            }
        }

        bool needsDisplays = condition == AwakeCondition.MultipleDisplays;
        if (displayWatching != needsDisplays)
        {
            displayWatching = needsDisplays;
            if (needsDisplays) SystemEvents.DisplaySettingsChanged += DisplaysChanged;
            else SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        }
        if (condition == AwakeCondition.SelectedApp)
            windowWatch ??= WindowCatalog.Watch(Evaluate);
        else
        {
            windowWatch?.Dispose();
            windowWatch = null;
        }
    }

    private void PowerModeChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Suspend) return;
        ui.InvokeAsync(() =>
        {
            if (disposed || !powerWatching) return;
            if (args.Mode == PowerModes.Resume)
                renewRequest = active;
            else if (condition is not (AwakeCondition.OnAcPower or AwakeCondition.BatteryAboveMinimum))
                return;
            Evaluate();
        }, DispatcherPriority.Background);
    }

    private void TimeChanged(object? sender, EventArgs args) => ui.InvokeAsync(Evaluate, DispatcherPriority.Background);
    private void DisplaysChanged(object? sender, EventArgs args) => ui.InvokeAsync(() =>
    {
        if (condition == AwakeCondition.MultipleDisplays) Evaluate();
    }, DispatcherPriority.Background);

    private void Evaluate()
    {
        if (disposed) return;
        if (condition is { } rule)
        {
            var shouldStayAwake = rule switch
            {
                AwakeCondition.OnAcPower => Forms.SystemInformation.PowerStatus.PowerLineStatus == Forms.PowerLineStatus.Online,
                AwakeCondition.MultipleDisplays => Forms.Screen.AllScreens.Length > 1,
                AwakeCondition.BatteryAboveMinimum => HasMinimumBattery(read().KeepAwakeBatteryMinimum),
                _ => WindowCatalog.Snapshot().Select(window => window.ProcessId).Distinct()
                    .Any(pid => string.Equals(WindowAppInfo.Executable(pid), appPath, StringComparison.OrdinalIgnoreCase))
            };
            statusError = SetRequest(shouldStayAwake, shouldStayAwake && displayOn) ? null : "KeepAwakeRequestRejected";
        }
        else if (active && end <= ElapsedMilliseconds)
        {
            Release();
            return;
        }
        else
            statusError = renewRequest && !SetRequest(true, displayOn) ? "KeepAwakeRenewalFailed" : null;

        ScheduleCheck();
        PublishState();
    }

    private void ScheduleCheck()
    {
        check?.Dispose();
        check = null;
        long delay = Remaining is { } remaining ? (long)remaining.TotalMilliseconds : long.MaxValue;
        // The general Windows power event can skip individual battery percentage changes.
        if (condition == AwakeCondition.BatteryAboveMinimum)
            delay = Math.Min(delay, 15_000);
        if (statusError is not null)
            delay = Math.Min(delay, 5_000);
        if (delay == long.MaxValue) return;
        check = scheduleCheck is not null
            ? scheduleCheck(TimeSpan.FromMilliseconds(delay), Evaluate)
            : UiScheduler.Current.After(ui, TimeSpan.FromMilliseconds(delay), Evaluate);
    }

    private void PublishState()
    {
        UpdateIndicator();
        var state = (active, condition, end, statusError);
        if (state == published) return;
        published = state;
        StateChanged?.Invoke();
    }

    private void UpdateIndicator()
    {
        if (indicator is { } label)
            label.Text = StatusText;
        if (!disposed && indicator?.IsVisible == true && Remaining is not null)
            indicatorClock ??= UiScheduler.Current.Every(ui, TimeSpan.FromSeconds(1), UpdateIndicator);
        else
        {
            indicatorClock?.Dispose();
            indicatorClock = null;
        }
    }

    internal static bool BatteryMeetsMinimum(float charge, int minimum) => charge is >= 0 and <= 1 && charge >= minimum / 100f;

    private static bool HasMinimumBattery(int minimum)
    {
        var power = Forms.SystemInformation.PowerStatus;
        return power.BatteryChargeStatus != Forms.BatteryChargeStatus.Unknown &&
            (power.BatteryChargeStatus & Forms.BatteryChargeStatus.NoSystemBattery) == 0 &&
            BatteryMeetsMinimum(power.BatteryLifePercent, minimum);
    }

    private static string FormatRemaining(long milliseconds)
    {
        var seconds = (Math.Max(0, milliseconds) + 999) / 1000;
        return string.Format(Text("KeepAwakeRemaining"), $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    private bool SetRequest(bool enabled, bool display)
    {
        if (!renewRequest && active == enabled && requestedDisplay == display)
            return true;
        IDisposable? next = null;
        if (enabled)
        {
            next = createRequest is null ? CreatePowerRequest(display) : createRequest(display);
            if (next is null)
                return false;
        }
        powerRequest?.Dispose();
        powerRequest = next;
        renewRequest = false;
        active = enabled;
        requestedDisplay = display;
        return true;
    }

    private static IDisposable? CreatePowerRequest(bool display)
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
            return new PowerRequest(request, display);
        }
        finally { Marshal.FreeHGlobal(reason); }
    }

    private sealed class PowerRequest(SafeFileHandle handle, bool display) : IDisposable
    {
        public void Dispose()
        {
            using (handle)
            {
                if (display) PowerClearRequest(handle, RequestType.Display);
                PowerClearRequest(handle, RequestType.System);
            }
        }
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
