using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class InputFeature : IFeature
{
    internal const string Id = "input-controls";
    private readonly InputHookService hooks;
    private readonly HotkeyService hotkeys;
    private readonly Func<AppSettings> read;
    private readonly Action<AppSettings> save;
    private readonly Action refreshPanel;
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly PointerModes pointerModes = new();
    private readonly InputFilters filters;
    private Target state = new(new(), IntPtr.Zero);
    private IDisposable? subscription;
    private IDisposable? pauseShortcut;
    private IDisposable? foreground;
    private bool paused;
    private long generation;
    private InputPreferences? applied;

    internal InputFeature(InputHookService hooks, HotkeyService hotkeys, Func<AppSettings> read,
        Action<AppSettings> save, Action refreshPanel)
    {
        this.hooks = hooks;
        this.hotkeys = hotkeys;
        this.read = read;
        this.save = save;
        this.refreshPanel = refreshPanel;
        filters = new(QueueScrollTail);
    }

    public void Start()
    {
        try
        {
            pauseShortcut = hotkeys.Register("input.pause", "Pause or Resume Input Enhancements", 3, 0x79, TogglePause);
        }
        catch (Win32Exception error) { SettingsStore.Log(error); }
        SettingsChanged();
    }

    public void SettingsChanged()
    {
        var settings = paused ? new InputPreferences() : read().Input;
        if (settings == applied)
            return;
        Interlocked.Increment(ref generation);
        pointerModes.Apply(settings.DisableAcceleration, settings.FocusFollowsMouse,
            settings.FocusMouseDelayMilliseconds, settings.FocusMouseRaisesWindow);
        if (!settings.UsesHooks)
        {
            Detach();
            applied = settings;
            return;
        }

        UpdateTarget(WindowService.Foreground);
        if (subscription is not null && applied?.UsesKeyboardHook == settings.UsesKeyboardHook &&
            applied?.UsesMouseHook == settings.UsesMouseHook)
        {
            applied = settings;
            return;
        }

        foreground ??= WindowCatalog.WatchForeground(UpdateTarget, includeOwnProcess: true);
        try
        {
            var previous = subscription;
            if (previous is not null)
                hooks.OnHookThread(filters.Reset);
            subscription = hooks.Subscribe(settings.UsesKeyboardHook ? FilterKeyboard : null,
                settings.UsesMouseHook ? FilterMouse : null, mouseMoves: false);
            previous?.Dispose();
            applied = settings;
        }
        catch
        {
            Detach();
            throw;
        }
    }

    private void UpdateTarget(IntPtr window)
    {
        var settings = read().Input;
        var allowed = !paused && WindowService.IsApplicationWindow(window) && !WindowService.IsFullscreen(window);
        if (allowed && settings.ExcludedApps.Count > 0)
        {
            var executable = WindowAppInfo.Executable(WindowService.ProcessId(window));
            allowed = executable is not null && !settings.ExcludedApps.Contains(executable, StringComparer.OrdinalIgnoreCase);
        }
        var authorizedWindow = allowed ? window : IntPtr.Zero;
        if (Volatile.Read(ref state).Window != authorizedWindow)
            Interlocked.Increment(ref generation);
        Volatile.Write(ref state, new(settings, authorizedWindow));
    }

    private bool FilterKeyboard(InputHookService.InputEvent input)
    {
        var target = Volatile.Read(ref state);
        return filters.Keyboard(input, target.Settings, StillForeground(target.Window));
    }

    private bool FilterMouse(InputHookService.InputEvent input)
    {
        if (input.Message == 0x200)
            return false;
        var target = Volatile.Read(ref state);
        return filters.Mouse(input, target.Settings, StillForeground(target.Window) ? target.Window : IntPtr.Zero);
    }

    private static bool StillForeground(IntPtr window) => window != IntPtr.Zero && WindowService.Foreground == window;

    private void QueueScrollTail(IntPtr target, int delta, bool horizontal)
    {
        var revision = Interlocked.Read(ref generation);
        var delay = Volatile.Read(ref state).Settings.SmoothScrollDelayMilliseconds;
        ui.BeginInvoke(async () =>
        {
            await Task.Delay(delay);
            if (revision == Interlocked.Read(ref generation) && StillForeground(target))
                InputInjection.Wheel(delta, horizontal);
        });
    }

    private void Detach()
    {
        Interlocked.Increment(ref generation);
        Volatile.Write(ref state, new(new(), IntPtr.Zero));
        foreground?.Dispose();
        foreground = null;
        if (subscription is not null)
        {
            hooks.OnHookThread(filters.Reset);
            subscription.Dispose();
            subscription = null;
        }
    }

    public void Dispose()
    {
        Detach();
        pointerModes.Dispose();
        pauseShortcut?.Dispose();
        pauseShortcut = null;
        paused = false;
        applied = null;
    }

    private void TogglePause()
    {
        paused = !paused;
        try { SettingsChanged(); }
        catch (Exception error)
        {
            paused = !paused;
            applied = null;
            try { SettingsChanged(); }
            catch (Exception restoreError) { SettingsStore.Log(restoreError); }
            SettingsStore.Log(error);
        }
        refreshPanel();
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var settings = read().Input;
            var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            panel.Children.Add(Label(Text("FeatureInput"), true));
            string PauseTitle() => Text(paused ? "InputResume" : "InputPause");
            var pause = new Button { Content = PauseTitle() };
            pause.ToolTip = hotkeys.Describe("input.pause");
            pause.Click += (_, _) =>
            {
                TogglePause();
                pause.Content = PauseTitle();
            };
            panel.Children.Add(pause);
            var smooth = AddToggle(panel, Text("InputSmoothScroll"), settings.SmoothScroll,
                (value, state) => state with { SmoothScroll = value });
            {
                var options = UtilityUi.ToggleDetails(panel, smooth);
                var values = new[] { 8, 12, 18, 25, 40, 60, 80 }.Append(settings.SmoothScrollDelayMilliseconds).Distinct().Order().ToArray();
                AddChoice(options, Text("InputSmoothDelay"), values, settings.SmoothScrollDelayMilliseconds, value => $"{value} ms",
                    value => Change(state => state with { SmoothScrollDelayMilliseconds = value }));
            }
            AddToggle(panel, Text("InputLinearScroll"), settings.LinearScroll, (value, state) => state with { LinearScroll = value });
            AddToggle(panel, Text("InputInvertVertical"), settings.InvertVertical, (value, state) => state with { InvertVertical = value });
            AddToggle(panel, Text("InputInvertHorizontal"), settings.InvertHorizontal, (value, state) => state with { InvertHorizontal = value });
            AddToggle(panel, Text("InputShiftScroll"), settings.HorizontalWhileShift, (value, state) => state with { HorizontalWhileShift = value });
            var zoom = AddToggle(panel, ShellStrings.Text("InputZoomWhileAlt"), settings.ZoomWhileAlt, (value, state) =>
                state with { ZoomWhileAlt = value, FastScrollWhileAlt = value ? false : state.FastScrollWhileAlt });
            var fast = AddToggle(panel, Text("InputFastScroll"), settings.FastScrollWhileAlt, (value, state) =>
                state with { FastScrollWhileAlt = value, ZoomWhileAlt = value ? false : state.ZoomWhileAlt });
            zoom.Click += (_, _) => fast.IsChecked = read().Input.FastScrollWhileAlt;
            fast.Click += (_, _) => zoom.IsChecked = read().Input.ZoomWhileAlt;
            {
                var options = UtilityUi.ToggleDetails(panel, fast);
                var values = Enumerable.Range(2, 14).ToArray();
                AddChoice(options, Text("InputAltSpeed"), values, settings.FastScrollMultiplier, value => $"{value}×",
                    value => Change(state => state with { FastScrollMultiplier = value }));
            }
            panel.Children.Add(SettingsSchema.Command(Text("InputTouchpadMiddleClick"),
                () => UtilityUi.ShellOpen("ms-settings:devices-touchpad")));
            var sides = AddToggle(panel, Text("InputRemapButtons"), settings.SideButtons, (value, state) => state with { SideButtons = value });
            var sideOptions = UtilityUi.ToggleDetails(panel, sides);
            AddSidePicker(sideOptions, Text("InputFirstButton"), settings.FirstSideButton, (value, state) => state with { FirstSideButton = value });
            AddSidePicker(sideOptions, Text("InputSecondButton"), settings.SecondSideButton, (value, state) => state with { SecondSideButton = value });
            AddToggle(panel, Text("InputDisableAcceleration"), settings.DisableAcceleration, (value, state) => state with { DisableAcceleration = value });
            var focus = AddToggle(panel, Text("InputFocusFollowsMouse"), settings.FocusFollowsMouse,
                (value, state) => state with { FocusFollowsMouse = value });
            {
                var options = UtilityUi.ToggleDetails(panel, focus);
                var delays = new int?[] { null, 0, 100, 250, 500, 750, 1000, 2000 }.Append(settings.FocusMouseDelayMilliseconds).Distinct().Order().ToArray();
                AddChoice(options, Text("InputFocusDelay"), delays, settings.FocusMouseDelayMilliseconds,
                    ms => ms is null ? Text("InputUseWindowsSetting") : $"{ms} ms",
                    value => Change(state => state with { FocusMouseDelayMilliseconds = value }));
                AddChoice<bool?>(options, Text("InputRaiseOnFocus"), [null, true, false], settings.FocusMouseRaisesWindow,
                    value => Text(value is null ? "InputUseWindowsSetting" : value == true ? "InputRaiseWindow" : "InputKeepWindowOrder"),
                    value => Change(state => state with { FocusMouseRaisesWindow = value }));
            }
            var caps = AddToggle(panel, Text("InputCapsSuper"), settings.CapsLockSuper,
                (value, state) => state with { CapsLockSuper = value });
            UtilityUi.ToggleDetails(panel, caps).Children.Add(SettingsSchema.Rows(SettingsSchema.Info(Text("InputCapsDetail"))));
            AddDebounce(panel, Text("InputClickFilter"), settings.ClickDebounceMilliseconds, (value, state) => state with { ClickDebounceMilliseconds = value });
            AddDebounce(panel, Text("InputKeyDebounce"), settings.KeyDebounceMilliseconds, (value, state) => state with { KeyDebounceMilliseconds = value });
            AddExclusions(panel);
            return panel;
        }
    }

    private void AddSidePicker(StackPanel panel, string label, SideButtonAction selected, Func<SideButtonAction, InputPreferences, InputPreferences> update)
        => AddChoice(panel, label, Enum.GetValues<SideButtonAction>(), selected, value => Text(value switch
        {
            SideButtonAction.Back => "InputActionBack",
            SideButtonAction.Forward => "InputActionForward",
            SideButtonAction.MiddleClick => "InputActionMiddleClick",
            SideButtonAction.MuteAudio => "InputActionMute",
            _ => "InputActionOriginal"
        }), value => Change(state => update(value, state)));

    private static void AddChoice<T>(StackPanel panel, string label, IReadOnlyList<T> choices, T selected,
        Func<T, string> format, Action<T> change) =>
        panel.Children.Add(SettingsSchema.Rows(SettingsSchema.Info(label), SettingsSchema.Choice(label, choices, selected, format, change)));

    private CheckBox AddToggle(StackPanel panel, string label, bool enabled, Func<bool, InputPreferences, InputPreferences> update)
    {
        var box = SettingsSchema.ToggleControl(label, enabled, value => Change(settings => update(value, settings)));
        panel.Children.Add(box);
        return box;
    }

    private void AddDebounce(StackPanel panel, string label, int value, Func<int, InputPreferences, InputPreferences> update)
    {
        int[] delays = [0, 10, 20, 35, 50, 75, 100, 150];
        if (!delays.Contains(value))
            delays = delays.Append(value).Order().ToArray();
        AddChoice(panel, label, delays, value, delay => delay == 0 ? Text("MotionOff") : $"{delay} ms",
            delay => Change(settings => update(delay, settings)));
    }

    private void AddExclusions(StackPanel panel)
    {
        panel.Children.Add(Label(Text("InputExcludedApps"), true));
        var exclusions = new StackPanel();
        panel.Children.Add(exclusions);
        RefreshExclusions();

        void RefreshExclusions()
        {
            exclusions.Children.Clear();
            foreach (var executable in read().Input.ExcludedApps.Order(StringComparer.OrdinalIgnoreCase))
            {
                var remove = UtilityUi.Button(string.Format(Dako.ShellStrings.Text("UtilityInputRemoveApplication"), Path.GetFileNameWithoutExtension(executable)), () =>
                {
                    Change(state => state with
                    {
                        ExcludedApps = new HashSet<string>(state.ExcludedApps.Where(path =>
                            !string.Equals(path, executable, StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase)
                    });
                    RefreshExclusions();
                });
                remove.ToolTip = executable;
                exclusions.Children.Add(remove);
            }
        }

        var add = new Button { Content = Text("InputAddExcludedApp"), ToolTip = Text("InputExcludedAppHint") };
        add.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Text("InputExecutableFilter") + "|*.exe" };
            if (dialog.ShowDialog() == true)
            {
                Change(state => state with { ExcludedApps = new HashSet<string>(state.ExcludedApps, StringComparer.OrdinalIgnoreCase) { dialog.FileName } });
                RefreshExclusions();
            }
        };
        panel.Children.Add(add);
    }

    private void Change(Func<InputPreferences, InputPreferences> update)
    {
        var settings = read();
        save(settings with { Input = update(settings.Input) });
    }

    private static TextBlock Label(string value, bool header = false) => new()
    {
        Text = value, Foreground = Dako.ThemeInk.Primary, Margin = new Thickness(0, 4, 0, 4),
        FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap
    };

    private sealed record Target(InputPreferences Settings, IntPtr Window);
}
