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
            panel.Children.Add(Label("Mouse and Keyboard", true));
            var pause = new Button { Content = paused ? "Resume Input Enhancements" : "Pause Input Enhancements" };
            pause.ToolTip = hotkeys.Describe("input.pause");
            pause.Click += (_, _) =>
            {
                TogglePause();
                pause.Content = paused ? "Resume Input Enhancements" : "Pause Input Enhancements";
            };
            panel.Children.Add(pause);
            var smooth = AddToggle(panel, "Smooth scrolling", settings.SmoothScroll,
                (value, state) => state with { SmoothScroll = value });
            {
                var options = UtilityUi.ToggleDetails(panel, smooth);
                options.Children.Add(Label("Smooth scroll delay"));
                var values = new[] { 8, 12, 18, 25, 40, 60, 80 }.Append(settings.SmoothScrollDelayMilliseconds).Distinct().Order().ToArray();
                var delay = new ComboBox { ItemsSource = values.Select(value => $"{value} ms").ToArray(),
                    SelectedIndex = Array.IndexOf(values, settings.SmoothScrollDelayMilliseconds) };
                System.Windows.Automation.AutomationProperties.SetName(delay, "Smooth scroll delay");
                delay.SelectionChanged += (_, _) =>
                {
                    if (delay.SelectedIndex >= 0)
                        Change(state => state with { SmoothScrollDelayMilliseconds = values[delay.SelectedIndex] });
                };
                options.Children.Add(delay);
            }
            AddToggle(panel, "Linear scrolling", settings.LinearScroll, (value, state) => state with { LinearScroll = value });
            AddToggle(panel, "Invert vertical scrolling", settings.InvertVertical, (value, state) => state with { InvertVertical = value });
            AddToggle(panel, "Invert horizontal scrolling", settings.InvertHorizontal, (value, state) => state with { InvertHorizontal = value });
            AddToggle(panel, "Scroll sideways while holding Shift", settings.HorizontalWhileShift, (value, state) => state with { HorizontalWhileShift = value });
            var zoom = AddToggle(panel, ShellStrings.Text("InputZoomWhileAlt"), settings.ZoomWhileAlt, (value, state) =>
                state with { ZoomWhileAlt = value, FastScrollWhileAlt = value ? false : state.FastScrollWhileAlt });
            var fast = AddToggle(panel, "Scroll faster while holding Alt", settings.FastScrollWhileAlt, (value, state) =>
                state with { FastScrollWhileAlt = value, ZoomWhileAlt = value ? false : state.ZoomWhileAlt });
            zoom.Click += (_, _) => fast.IsChecked = read().Input.FastScrollWhileAlt;
            fast.Click += (_, _) => zoom.IsChecked = read().Input.ZoomWhileAlt;
            {
                var options = UtilityUi.ToggleDetails(panel, fast);
                options.Children.Add(Label("Alt scroll speed"));
                var values = Enumerable.Range(2, 14).ToArray();
                var speed = new ComboBox { ItemsSource = values.Select(value => $"{value}×"), SelectedIndex = Array.IndexOf(values, settings.FastScrollMultiplier) };
                System.Windows.Automation.AutomationProperties.SetName(speed, "Alt scroll speed");
                speed.SelectionChanged += (_, _) =>
                {
                    if (speed.SelectedIndex >= 0)
                        Change(state => state with { FastScrollMultiplier = values[speed.SelectedIndex] });
                };
                options.Children.Add(speed);
            }
            panel.Children.Add(UtilityUi.Button(ShellStrings.Text("InputTouchpadMiddleClick"),
                () => UtilityUi.ShellOpen("ms-settings:devices-touchpad")));
            var sides = AddToggle(panel, "Remap mouse side buttons", settings.SideButtons, (value, state) => state with { SideButtons = value });
            var sideOptions = UtilityUi.ToggleDetails(panel, sides);
            AddSidePicker(sideOptions, "First side button", settings.FirstSideButton, (value, state) => state with { FirstSideButton = value });
            AddSidePicker(sideOptions, "Second side button", settings.SecondSideButton, (value, state) => state with { SecondSideButton = value });
            AddToggle(panel, "Disable pointer acceleration (system-wide)", settings.DisableAcceleration, (value, state) => state with { DisableAcceleration = value });
            var focus = AddToggle(panel, "Focus follows mouse (system-wide)", settings.FocusFollowsMouse,
                (value, state) => state with { FocusFollowsMouse = value });
            {
                var options = UtilityUi.ToggleDetails(panel, focus);
                var delays = new int?[] { null, 0, 100, 250, 500, 750, 1000, 2000 }.Append(settings.FocusMouseDelayMilliseconds).Distinct().Order().ToArray();
                AddChoice(options, "Focus delay", delays.Select(ms => ms is null ? "Use Windows setting" : $"{ms} ms").ToArray(),
                    Array.IndexOf(delays, settings.FocusMouseDelayMilliseconds),
                    index => Change(state => state with { FocusMouseDelayMilliseconds = delays[index] }));
                AddChoice(options, "Raise window on focus", ["Use Windows setting", "Raise window", "Keep window order"],
                    settings.FocusMouseRaisesWindow is { } raise ? raise ? 1 : 2 : 0,
                    index => Change(state => state with { FocusMouseRaisesWindow = index == 0 ? null : index == 1 }));
            }
            var caps = AddToggle(panel, "Caps Lock as Super Key", settings.CapsLockSuper,
                (value, state) => state with { CapsLockSuper = value });
            UtilityUi.ToggleDetails(panel, caps).Children.Add(Label("Tap for Caps Lock. Hold with another key for Ctrl+Alt+Shift+Win."));
            AddDebounce(panel, "Extra click filter", settings.ClickDebounceMilliseconds, (value, state) => state with { ClickDebounceMilliseconds = value });
            AddDebounce(panel, "Key debounce", settings.KeyDebounceMilliseconds, (value, state) => state with { KeyDebounceMilliseconds = value });
            AddExclusions(panel);
            return panel;
        }
    }

    private void AddSidePicker(StackPanel panel, string label, SideButtonAction selected, Func<SideButtonAction, InputPreferences, InputPreferences> update)
        => AddChoice(panel, label, ["Keep original", "Back", "Forward", "Middle click", "Mute or unmute audio"],
            (int)selected, index => Change(state => update((SideButtonAction)index, state)));

    private static void AddChoice(StackPanel panel, string label, string[] choices, int selected, Action<int> change)
    {
        panel.Children.Add(Label(label));
        var picker = new ComboBox { ItemsSource = choices, SelectedIndex = selected };
        System.Windows.Automation.AutomationProperties.SetName(picker, label);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0)
                change(picker.SelectedIndex);
        };
        panel.Children.Add(picker);
    }

    private CheckBox AddToggle(StackPanel panel, string label, bool enabled, Func<bool, InputPreferences, InputPreferences> update)
    {
        var box = SettingsSchema.ToggleControl(label, enabled, value => Change(settings => update(value, settings)));
        panel.Children.Add(box);
        return box;
    }

    private void AddDebounce(StackPanel panel, string label, int value, Func<int, InputPreferences, InputPreferences> update)
    {
        panel.Children.Add(Label(label));
        int[] delays = [0, 10, 20, 35, 50, 75, 100, 150];
        if (!delays.Contains(value))
            delays = delays.Append(value).Order().ToArray();
        var picker = new ComboBox { ItemsSource = delays.Select(delay => delay == 0 ? "Off" : $"{delay} ms"), SelectedIndex = Array.IndexOf(delays, value) };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0)
                Change(settings => update(delays[picker.SelectedIndex], settings));
        };
        panel.Children.Add(picker);
    }

    private void AddExclusions(StackPanel panel)
    {
        panel.Children.Add(Label("Apps to leave alone", true));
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

        var add = new Button { Content = "Add excluded app…" };
        add.ToolTip = "Excludes the app from Dako’s mouse and keyboard filters.";
        add.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Windows applications (*.exe)|*.exe" };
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
