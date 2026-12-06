using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed class DisplaysFeature(Func<AppSettings> read, Action<AppSettings> save, HotkeyService? hotkeys = null) : IOpenableFeature
{
    internal const string Id = "display-controls";
    private Window? overlay;
    private readonly List<IDisposable> bindings = [];
    private bool started;
    private bool brightnessBusy;
    private int lifetime;
    private Action<BrightnessTarget>? brightnessChanged;

    public void Start()
    {
        if (started)
            return;
        started = true;
        if (hotkeys is not null)
        {
            bindings.Add(hotkeys.Register("display.brightness.down", "Decrease display brightness", 3, 0x76, () => _ = Step(-1)));
            bindings.Add(hotkeys.Register("display.brightness.up", "Increase display brightness", 3, 0x77, () => _ = Step(1)));
        }
    }

    public void Dispose()
    {
        started = false;
        lifetime++;
        foreach (var binding in bindings)
            binding.Dispose();
        bindings.Clear();
        overlay?.Close();
    }

    public FrameworkElement SettingsView => SettingsSchema.Command(Dako.ShellStrings.Text("UtilityDisplaysOpenDisplays"), Open);
    public void Open() => UtilityUi.Show(overlay, Dako.ShellStrings.Text("FeatureDisplays"), 475, 390, Build, window =>
    {
        overlay = window;
        if (window is null) brightnessChanged = null;
    });

    private FrameworkElement Build(Window owner)
    {
        var tabs = new TabControl { Margin = new Thickness(10) };
        tabs.Items.Add(new TabItem { Header = "Brightness", Content = Scroll(BuildBrightness(owner)) });
        tabs.Items.Add(new TabItem { Header = "Monitor Speakers", Content = Scroll(BuildSpeakers()) });
        return tabs;
    }

    private static ScrollViewer Scroll(FrameworkElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private async Task Step(int direction)
    {
        if (!started || brightnessBusy)
            return;
        brightnessBusy = true;
        var revision = lifetime;
        try
        {
            var monitors = await Task.Run(DisplayBrightness.Read);
            if (revision != lifetime ||
                SelectBrightnessTarget(monitors, read().PreferredBrightnessDisplay, allowFallback: false) is not { } target)
                return;
            var level = Math.Clamp(target.Level + direction * read().DisplayBrightnessStep, 0, 100);
            if (level == target.Level)
                return;
            await Task.Run(() => DisplayBrightness.Set(target, level));
            if (revision == lifetime)
            {
                brightnessChanged?.Invoke(target with { Level = level });
                LevelHud.Show(LevelKind.Brightness, level);
            }
        }
        catch (Exception error) { SettingsStore.Log(error); }
        finally { brightnessBusy = false; }
    }

    internal static BrightnessTarget? SelectBrightnessTarget(IReadOnlyList<BrightnessTarget> targets, string? selected,
        bool allowFallback = true)
    {
        var match = targets.FirstOrDefault(target => string.Equals(target.Id, selected, StringComparison.OrdinalIgnoreCase));
        if (match is not null || selected is not null && !allowFallback)
            return match;
        return targets.FirstOrDefault(target => target.Screen is null) ?? targets.FirstOrDefault();
    }

    private FrameworkElement BuildSpeakers()
    {
        var root = new StackPanel { Margin = new Thickness(10) };
        var status = new TextBlock { Text = "Scan displays for DDC/CI speaker volume controls.", TextWrapping = TextWrapping.Wrap };
        var list = new ComboBox { DisplayMemberPath = nameof(MonitorAudioTarget.Label), Margin = new Thickness(0, 5, 0, 5) };
        var map = new DisplayMap(device =>
        {
            if (list.ItemsSource is IEnumerable<MonitorAudioTarget> items &&
                items.FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(item.Device, device)) is { } choice)
                list.SelectedItem = choice;
        });
        root.Children.Add(map);
        root.Children.Add(status);
        root.Children.Add(list);
        var absolute = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, IsEnabled = false,
            Style = OverlayHost.ShellStyle("MixerSlider") };
        System.Windows.Automation.AutomationProperties.SetName(absolute, "Monitor speaker volume");
        root.Children.Add(absolute);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is MonitorAudioTarget selected)
            {
                map.SetSelection(selected.Device);
                absolute.Value = selected.Level;
                status.Text = $"Monitor volume: {selected.Level}%";
            }
            absolute.IsEnabled = list.SelectedItem is not null;
        };
        bool busy = false;
        async Task Refresh()
        {
            if (busy)
                return;
            busy = true;
            status.Text = "Scanning…";
            try
            {
                var items = await Task.Run(MonitorVolume.Read);
                map.Refresh();
                var previous = list.SelectedItem as MonitorAudioTarget;
                list.ItemsSource = items;
                list.SelectedItem = items.FirstOrDefault(item => previous is not null && item.Device == previous.Device && item.Index == previous.Index)
                    ?? items.FirstOrDefault();
                if (items.Count == 0)
                    status.Text = "No displays advertise DDC/CI speaker volume.";
            }
            catch (Exception error) { status.Text = error.Message; }
            finally { busy = false; }
        }

        async Task Change(int direction, int? targetPercent = null)
        {
            if (busy || list.SelectedItem is not MonitorAudioTarget target)
                return;
            busy = true;
            try
            {
                var settings = read();
                var level = await Task.Run(() => targetPercent is { } set
                    ? MonitorVolume.Set(target, set, settings.MonitorVolumeMinimum, settings.MonitorVolumeMaximum)
                    : MonitorVolume.Adjust(target, direction * settings.MonitorVolumeStep, settings.MonitorVolumeMinimum, settings.MonitorVolumeMaximum));
                var items = (System.Collections.Generic.IReadOnlyList<MonitorAudioTarget>)list.ItemsSource;
                var updated = target with { Level = level };
                list.ItemsSource = items.Select(item => item == target ? updated : item).ToArray();
                list.SelectedItem = updated;
                map.Pulse();
                LevelHud.Show(LevelKind.Volume, level);
            }
            catch (Exception error) { status.Text = error.Message; }
            finally { busy = false; }
        }

        var actions = new WrapPanel();
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysScanDisplays"), () => _ = Refresh()));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysVolumeDown"), () => _ = Change(-1)));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysVolumeUp"), () => _ = Change(1)));
        actions.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysApplyVolume"), () => _ = Change(0, (int)absolute.Value)));
        root.Children.Add(actions);
        var settingsRow = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        var initial = read();
        TextBox Field(string name, int value)
        {
            var field = new TextBox { Text = value.ToString(), Margin = new Thickness(2), MaxLength = 3 };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = name });
            stack.Children.Add(field);
            System.Windows.Automation.AutomationProperties.SetName(field, name);
            settingsRow.Children.Add(stack);
            return field;
        }
        var step = Field("Step (%)", initial.MonitorVolumeStep);
        var minimum = Field("Minimum (%)", initial.MonitorVolumeMinimum);
        var maximum = Field("Maximum (%)", initial.MonitorVolumeMaximum);
        root.Children.Add(settingsRow);
        root.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysSaveVolumeLimits"), () =>
        {
            if (!int.TryParse(step.Text, out var size) || size is < 1 or > 100 ||
                !int.TryParse(minimum.Text, out var lower) || lower is < 0 or > 100 ||
                !int.TryParse(maximum.Text, out var upper) || upper is < 0 or > 100 || upper < lower)
            {
                status.Text = "Enter a step from 1 to 100 and valid limits from 0 to 100.";
                return;
            }
            save(read() with { MonitorVolumeStep = size, MonitorVolumeMinimum = lower, MonitorVolumeMaximum = upper });
            status.Text = "Monitor speaker limits saved.";
        }));
        return root;
    }

    private FrameworkElement BuildBrightness(Window owner)
    {
        var root = new StackPanel { Margin = new Thickness(15) };
        root.Children.Add(SettingsSchema.ToggleControl(ShellStrings.Text("IslandBrightnessEnable"), read().IslandBrightnessEnabled,
            enabled => save(read() with { IslandBrightnessEnabled = enabled })));
        root.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("FeatureDisplays"), 17));
        var status = UtilityUi.Text(Dako.ShellStrings.Text("UtilityDisplaysLookingForBrightnessControls"));
        root.Children.Add(status);
        var list = new ComboBox { DisplayMemberPath = nameof(BrightnessTarget.Label) };
        var map = new DisplayMap(SelectOnMap);
        root.Children.Add(map);

        void SelectOnMap(string device)
        {
            if (list.ItemsSource is IEnumerable<BrightnessTarget> values &&
                values.FirstOrDefault(value => StringComparer.OrdinalIgnoreCase.Equals(value.Screen?.DeviceName, device)) is { } choice)
                list.SelectedItem = choice;
        }
        System.Windows.Automation.AutomationProperties.SetName(list, "Brightness display");
        root.Children.Add(list);
        var slider = new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true,
            Style = OverlayHost.ShellStyle("MixerSlider"), IsEnabled = false };
        System.Windows.Automation.AutomationProperties.SetName(slider, "Brightness");
        map.CommitBrightness = (device, amount) =>
        {
            SelectOnMap(device);
            if (list.SelectedItem is BrightnessTarget target &&
                StringComparer.OrdinalIgnoreCase.Equals(target.Screen?.DeviceName, device)) _ = Set(amount);
        };
        root.Children.Add(slider);
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is BrightnessTarget selected)
            {
                if (selected.Screen is { } screen) map.SetSelection(screen.DeviceName);
                slider.Value = selected.Level;
                status.Text = $"Brightness: {selected.Level}%";
            }
            slider.IsEnabled = list.SelectedItem is not null;
        };
        slider.ValueChanged += (_, _) =>
        {
            if (list.SelectedItem is not null)
                status.Text = $"{slider.Value:N0}%";
        };
        async Task Refresh()
        {
            if (brightnessBusy)
                return;
            brightnessBusy = true;
            status.Text = "Looking for brightness controls…";
            var previous = (list.SelectedItem as BrightnessTarget)?.Id;
            try
            {
                var monitors = await Task.Run(DisplayBrightness.Read);
                map.Refresh();
                foreach (var item in monitors)
                    if (item.Screen is { } screen) map.SetBrightness(screen.DeviceName, item.Level);
                list.ItemsSource = monitors;
                var preferred = read().PreferredBrightnessDisplay;
                list.SelectedItem = SelectBrightnessTarget(monitors, previous ?? preferred);
                if (monitors.Count == 0)
                    status.Text = "No hardware brightness controls detected.";
                else if (preferred is not null && SelectBrightnessTarget(monitors, preferred, allowFallback: false) is null)
                    status.Text = "The display selected for brightness shortcuts is unavailable.";
            }
            catch (Exception error) { status.Text = error.Message; }
            finally { brightnessBusy = false; }
        }

        void UpdateDisplayed(BrightnessTarget updated)
        {
            if (list.ItemsSource is not IReadOnlyList<BrightnessTarget> monitors)
                return;
            var selectedId = (list.SelectedItem as BrightnessTarget)?.Id;
            var values = monitors.Select(item => item.Id == updated.Id ? updated : item).ToArray();
            list.ItemsSource = values;
            list.SelectedItem = values.FirstOrDefault(item => item.Id == selectedId);
            if (updated.Screen is { } screen) map.SetBrightness(screen.DeviceName, updated.Level);
            map.Pulse();
        }
        brightnessChanged = UpdateDisplayed;

        async Task Set(int? requested = null)
        {
            if (brightnessBusy || list.SelectedItem is not BrightnessTarget target)
                return;
            var level = Math.Clamp(requested ?? (int)slider.Value, 0, 100);
            brightnessBusy = true;
            try
            {
                await Task.Run(() => DisplayBrightness.Set(target, level));
                UpdateDisplayed(target with { Level = level });
                status.Text = $"{level}% applied";
            }
            catch (Exception error) { status.Text = error.Message; }
            finally { brightnessBusy = false; }
        }
        owner.Loaded += (_, _) => _ = Refresh();
        root.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysApplyBrightness"), () => _ = Set()));
        var levels = new WrapPanel();
        foreach (var level in new[] { 25, 50, 75, 100 })
            levels.Children.Add(UtilityUi.Button(string.Format(Dako.ShellStrings.Text("UtilityDisplaysLabel"), level), () => _ = Set(level)));
        root.Children.Add(levels);
        var steps = new[] { 1, 5, 10, 15, 20, 25, 50 }.Append(read().DisplayBrightnessStep).Distinct().Order().ToArray();
        var step = new ComboBox { ItemsSource = steps.Select(value => $"{value}%").ToArray(), SelectedIndex = Array.IndexOf(steps, read().DisplayBrightnessStep) };
        System.Windows.Automation.AutomationProperties.SetName(step, "Brightness shortcut step");
        step.SelectionChanged += (_, _) =>
        {
            if (step.SelectedIndex >= 0)
                save(read() with { DisplayBrightnessStep = steps[step.SelectedIndex] });
        };
        root.Children.Add(UtilityUi.Text(Dako.ShellStrings.Text("UtilityDisplaysBrightnessShortcutStep")));
        root.Children.Add(step);
        root.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysUseSelectedDisplayForShortcuts"), () =>
        {
            if (list.SelectedItem is BrightnessTarget selected)
            {
                save(read() with { PreferredBrightnessDisplay = selected.Id });
                status.Text = read().PreferredBrightnessDisplay == selected.Id ? $"Shortcuts target {selected.Label}." : "The display preference was not saved.";
            }
        }));
        root.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysChooseShortcutDisplayAutomatically"), () =>
        {
            save(read() with { PreferredBrightnessDisplay = null });
            status.Text = read().PreferredBrightnessDisplay is null
                ? "Brightness shortcuts use the available display automatically."
                : "The display preference was not saved.";
        }));
        root.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysRefreshDisplays"), () => _ = Refresh()));
        root.Children.Add(UtilityUi.Button(Dako.ShellStrings.Text("UtilityDisplaysWindowsDisplaySettings"), () => UtilityUi.ShellOpen("ms-settings:display")));
        return root;
    }
}
