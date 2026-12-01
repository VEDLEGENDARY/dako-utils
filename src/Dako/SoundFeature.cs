using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace Dako;

internal sealed class SoundFeature(HotkeyService hotkeys, Func<AppSettings> readSettings, Action<AppSettings> save) : IFeature
{
    internal const string Id = "volume-mixer";
    private IDisposable? endpointWatch;
    private string[] lastTopology = [];
    private readonly List<IDisposable> shortcuts = [];
    private AudioService? audio;
    private string? lastOutput;
    private bool lastOutputWasHeadphones;
    private readonly HashSet<IDisposable> viewWatches = [];
    private event Action? PreferencesChanged;
    internal AudioService? PanelAudio => audio;
    internal bool? MicrophonesMuted
    {
        get
        {
            if (audio is null) return null;
            var inputs = audio.Endpoints(DataFlow.Capture);
            return inputs.Length == 0 ? null : inputs.All(input => input.Muted);
        }
    }
    internal void ToggleMicrophones() => audio?.ToggleMicrophones();

    public void Start()
    {
        audio = new();
        Register("sound.output", "Cycle Audio Outputs", 0x4F, CycleOutput);
        Register("sound.mic", "Toggle Microphones", 0x4D, () => audio?.ToggleMicrophones());
        SettingsChanged();
    }

    public void SettingsChanged()
    {
        var settings = readSettings();
        if (settings.LowerVolumeOnHeadphoneDisconnect || settings.AudioDevicePriority.Count > 0)
        {
            endpointWatch ??= AudioModel.Watch(OnAudioChange);
            lastTopology = [];
            OnAudioChange(AudioModel.Current);
        }
        else
        {
            endpointWatch?.Dispose();
            endpointWatch = null;
            lastOutput = null;
            lastOutputWasHeadphones = false;
            lastTopology = [];
        }
        PreferencesChanged?.Invoke();
    }

    public void Dispose()
    {
        endpointWatch?.Dispose();
        endpointWatch = null;
        foreach (var watch in viewWatches)
            watch.Dispose();
        viewWatches.Clear();
        foreach (var shortcut in shortcuts)
            shortcut.Dispose();
        shortcuts.Clear();
        audio?.Dispose();
        audio = null;
    }

    private void Register(string id, string label, uint key, Action action)
    {
        try { shortcuts.Add(hotkeys.Register(id, label, 3, key, () => Try(action))); }
        catch (Win32Exception error) { SettingsStore.Log(error); }
    }

    private void OnAudioChange(AudioSnapshot? snapshot) => Try(() =>
    {
        if (audio is null || snapshot is null)
            return;
        var outputs = snapshot.Outputs;
        var output = snapshot.DefaultOutput;
        var device = outputs.FirstOrDefault(item => AudioService.SameEndpoint(item.Id, output));
        var settings = readSettings();
        var topology = outputs.Select(item => item.Id).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (!topology.SequenceEqual(lastTopology, StringComparer.OrdinalIgnoreCase))
        {
            lastTopology = topology;
            var preferred = settings.AudioDevicePriority.FirstOrDefault(id => topology.Contains(id, StringComparer.OrdinalIgnoreCase));
            if (preferred is not null && !AudioService.SameEndpoint(preferred, output))
                audio.Switch(preferred, DataFlow.Render);
        }
        if (device is null)
            return;
        var cap = settings.HeadphoneDisconnectVolume / 100f;
        if (settings.LowerVolumeOnHeadphoneDisconnect && ShouldCapOutput(lastOutput, lastOutputWasHeadphones, device, outputs, cap))
            audio.SetEndpoint(device.Id, cap);
        lastOutput = output;
        lastOutputWasHeadphones = device.Headphones;
    });

    internal static bool ShouldCapOutput(string? previous, bool wasHeadphones, AudioEndpoint current,
        AudioEndpoint[] available, float cap) =>
        wasHeadphones && previous is not null && current.Volume > cap &&
        !AudioService.SameEndpoint(previous, current.Id) &&
        available.All(device => !AudioService.SameEndpoint(device.Id, previous));

    private void CycleOutput()
    {
        if (audio is null)
            return;
        var outputs = audio.Endpoints(DataFlow.Render);
        if (outputs.Length < 2)
            return;
        var current = audio.Default(DataFlow.Render);
        var index = Array.FindIndex(outputs, output => AudioService.SameEndpoint(output.Id, current));
        audio.Switch(outputs[(index + 1) % outputs.Length].Id, DataFlow.Render);
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var view = new StackPanel();
            var notice = Text(string.Empty);
            System.Windows.Automation.AutomationProperties.SetLiveSetting(notice, System.Windows.Automation.AutomationLiveSetting.Polite);
            var body = new StackPanel();
            view.Children.Add(new TextBlock { Text = "VOLUME MIXER", FontWeight = FontWeights.Bold, FontSize = 12,
                Foreground = Brushes.Silver, Margin = new Thickness(0, 0, 0, 7) });
            view.Children.Add(notice);
            view.Children.Add(body);
            var protect = UtilityUi.Toggle("Lower volume when headphones disconnect", readSettings().LowerVolumeOnHeadphoneDisconnect,
                enabled => save(readSettings() with { LowerVolumeOnHeadphoneDisconnect = enabled }));
            view.Children.Add(protect);
            var safetyOptions = UtilityUi.ToggleDetails(view, protect);
            var options = new[] { 0, 10, 20, 30, 40, 50, 75, 100 }.Append(readSettings().HeadphoneDisconnectVolume).Distinct().Order().ToArray();
            var limit = new ComboBox { ItemsSource = options.Select(value => $"{value}%").ToArray(),
                SelectedIndex = Array.IndexOf(options, readSettings().HeadphoneDisconnectVolume) };
            var limitLabel = Text("Volume cap after headphone disconnect");
            System.Windows.Automation.AutomationProperties.SetLabeledBy(limit, limitLabel);
            limit.SelectionChanged += (_, _) =>
            {
                if (limit.SelectedIndex >= 0)
                    save(readSettings() with { HeadphoneDisconnectVolume = options[limit.SelectedIndex] });
            };
            safetyOptions.Children.Add(limitLabel);
            safetyOptions.Children.Add(limit);
            var system = Button("Per-app output in Windows", () => Process.Start(new ProcessStartInfo("ms-settings:apps-volume")
            { UseShellExecute = true }));
            view.Children.Add(system);

            AudioSnapshot? last = null;
            void Refresh(bool force = false)
            {
                if (audio is null)
                    return;
                try
                {
                    var current = AudioModel.Current;
                    if (current is null) return;
                    if (!force && last is not null && Same(last, current))
                        return;
                    last = current;
                    notice.Text = string.Empty;
                    Render(body, current, notice, () => Refresh(true));
                }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    notice.Text = "Windows audio is unavailable.";
                }
            }

            IDisposable? watch = null;
            void RefreshPreferences() => Refresh(true);
            void Unwatch()
            {
                if (watch is null) return;
                watch.Dispose();
                viewWatches.Remove(watch);
                watch = null;
                PreferencesChanged -= RefreshPreferences;
            }
            view.IsVisibleChanged += (_, _) =>
            {
                if (view.IsVisible && audio is not null && watch is null)
                {
                    watch = AudioModel.Watch(_ =>
                    {
                        if (!view.IsMouseOver && !view.IsKeyboardFocusWithin)
                            Refresh();
                    });
                    viewWatches.Add(watch);
                    PreferencesChanged += RefreshPreferences;
                    Refresh(true);
                }
                else if (!view.IsVisible)
                    Unwatch();
            };
            view.MouseLeave += (_, _) => Refresh();
            view.LostKeyboardFocus += (_, _) => view.Dispatcher.InvokeAsync(() =>
            {
                if (!view.IsKeyboardFocusWithin) Refresh();
            });
            view.Unloaded += (_, _) => Unwatch();
            return view;
        }
    }

    private static bool Same(AudioSnapshot a, AudioSnapshot b) =>
        a.DefaultInput == b.DefaultInput && a.DefaultOutput == b.DefaultOutput
        && a.Outputs.SequenceEqual(b.Outputs) && a.Inputs.SequenceEqual(b.Inputs) && a.Apps.SequenceEqual(b.Apps);

    private void Render(StackPanel body, AudioSnapshot state, TextBlock notice, Action refresh)
    {
        body.Children.Clear();
        var devices = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var service = audio!;
        bool Apply(Action change)
        {
            if (!Try(change, notice))
                return false;
            notice.Text = string.Empty;
            return true;
        }

        devices.Children.Add(Text("Output"));
        var defaultOutput = state.Outputs.FirstOrDefault(device => AudioService.SameEndpoint(device.Id, state.DefaultOutput));
        if (defaultOutput is not null)
            devices.Children.Add(VolumeRow(defaultOutput.Name, defaultOutput.Volume, defaultOutput.Muted, null,
                value => Apply(() => service.SetEndpoint(defaultOutput.Id, volume: value)),
                value => Apply(() => service.SetEndpoint(defaultOutput.Id, mute: value))));
        devices.Children.Add(DeviceSelector("Default output", state.Outputs, state.DefaultOutput,
            id => SwitchDevice(id, DataFlow.Render), hotkeys.Describe("sound.output")));
        if (state.Outputs.Length > 0)
        {
            var priorities = readSettings().AudioDevicePriority;
            var preferred = new ComboBox { ItemsSource = state.Outputs, DisplayMemberPath = nameof(AudioEndpoint.Name),
                SelectedItem = defaultOutput ?? state.Outputs.FirstOrDefault() };
            System.Windows.Automation.AutomationProperties.SetName(preferred, "Audio device priority");
            devices.Children.Add(preferred);
            devices.Children.Add(Button("Make first choice on connect", () =>
            {
                if (preferred.SelectedItem is AudioEndpoint choice)
                    save(readSettings() with { AudioDevicePriority = new[] { choice.Id }.Concat(priorities
                        .Where(id => !AudioService.SameEndpoint(id, choice.Id))).Take(64).ToList() });
            }));
            if (priorities.Count > 0)
            {
                devices.Children.Add(Text("Priority: " + string.Join(" → ", priorities.Select(id =>
                    state.Outputs.FirstOrDefault(output => AudioService.SameEndpoint(id, output.Id))?.Name ?? "Disconnected device"))));
                devices.Children.Add(Button("Clear audio device priority", () => save(readSettings() with { AudioDevicePriority = [] })));
            }
        }
        devices.Children.Add(Text("Microphone"));
        if (state.Inputs.Length > 0)
            devices.Children.Add(Text($"{state.Inputs.Count(input => input.Muted)} of {state.Inputs.Length} muted"));
        var defaultInput = state.Inputs.FirstOrDefault(device => AudioService.SameEndpoint(device.Id, state.DefaultInput));
        if (defaultInput is not null)
            devices.Children.Add(VolumeRow(defaultInput.Name, defaultInput.Volume, defaultInput.Muted, null,
                value => Apply(() => service.SetEndpoint(defaultInput.Id, volume: value)),
                value => Apply(() => service.SetEndpoint(defaultInput.Id, mute: value))));
        devices.Children.Add(DeviceSelector("Default microphone", state.Inputs, state.DefaultInput,
            id => SwitchDevice(id, DataFlow.Capture), null));
        var muteAll = Button(state.MicrophonesMuted == true ? "Unmute Microphones" : "Mute Microphones",
            () => { if (Apply(service.ToggleMicrophones)) refresh(); });
        muteAll.ToolTip = hotkeys.Describe("sound.mic");
        muteAll.IsEnabled = state.MicrophonesMuted is not null;
        devices.Children.Add(muteAll);

        var applications = new StackPanel();
        body.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(38, 38, 39)), BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 66)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Padding = new Thickness(10), Child = applications
        });
        var favorites = readSettings().AudioFavorites;
        if (state.Apps.Length == 0)
            applications.Children.Add(Text("Play audio in an app to show it here."));
        foreach (var app in state.Apps.OrderBy(item => favorites.FindIndex(id => string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase)) is var index && index >= 0 ? index : int.MaxValue))
        {
            var selected = favorites.Contains(app.Id, StringComparer.OrdinalIgnoreCase);
            var pin = Button(selected ? "★" : "☆", () =>
            {
                var updated = favorites.Where(id => !string.Equals(id, app.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                if (!selected)
                    updated.Add(app.Id);
                save(readSettings() with { AudioFavorites = updated });
            });
            pin.ToolTip = selected ? "Unpin favorite" : "Pin favorite";
            if (selected)
            {
                var order = new SurfaceContextMenu();
                var index = favorites.FindIndex(id => string.Equals(id, app.Id, StringComparison.OrdinalIgnoreCase));
                void AddMove(string label, int offset)
                {
                    var next = index + offset;
                    var item = new MenuItem { Header = label, IsEnabled = next >= 0 && next < favorites.Count };
                    item.Click += (_, _) =>
                    {
                        var updated = new List<string>(favorites);
                        (updated[index], updated[next]) = (updated[next], updated[index]);
                        save(readSettings() with { AudioFavorites = updated });
                    };
                    order.Items.Add(item);
                }
                AddMove("Move Up", -1);
                AddMove("Move Down", 1);
                pin.ContextMenu = order;
            }
            var row = VolumeRow(app.Name, app.Volume, app.Muted, pin,
                value => Apply(() => service.SetApp(app.Id, value, null)),
                value => Apply(() => service.SetApp(app.Id, null, value)));
            if (app.Id != "system-sounds")
                AddAppOutputs(row, app, state.Outputs, service);
            var appRow = new DockPanel { Margin = new Thickness(0, 1, 0, 4) };
            var icon = System.IO.Path.IsPathFullyQualified(app.Id) ? WindowAppInfo.Icon(app.Id) : null;
            FrameworkElement leading = icon is null
                ? new TextBlock { Text = "♪", Foreground = Brushes.White, FontSize = 20, TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center }
                : new Image { Source = icon, Width = 26, Height = 26 };
            var badge = new Border { Width = 32, Height = 32, Background = new SolidColorBrush(Color.FromRgb(55, 55, 60)),
                CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 7, 10, 0), Child = leading };
            DockPanel.SetDock(badge, Dock.Left);
            appRow.Children.Add(badge);
            appRow.Children.Add(row);
            applications.Children.Add(appRow);
        }
        body.Children.Add(devices);

        bool SwitchDevice(string id, DataFlow flow)
        {
            if (!Apply(() => service.Switch(id, flow)))
                return false;
            refresh();
            return true;
        }
    }

    private static void AddAppOutputs(StackPanel row, AudioApp app, AudioEndpoint[] outputs, AudioService service)
    {
        var options = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 0, 4) };
        var choose = Button("App Output…", () =>
        {
            if (options.Visibility == Visibility.Visible)
            {
                options.Visibility = Visibility.Collapsed;
                return;
            }

            options.Children.Clear();
            options.Visibility = Visibility.Visible;
            var status = Text(string.Empty);
            options.Children.Add(status);
            try
            {
                var route = service.ReadAppOutput(app.Id);
                status.Text = route.Mixed ? "Multiple output preferences" :
                    outputs.FirstOrDefault(output => AudioService.SameEndpoint(output.Id, route.Endpoint))?.Name
                    ?? (route.Endpoint is null ? "Windows default" : "Saved output is disconnected");

                void Add(string label, string? endpoint)
                {
                    options.Children.Add(Button(label, () =>
                    {
                        try
                        {
                            service.SetAppOutput(app.Id, endpoint);
                            status.Text = $"Saved: {label}. Reopen the app's audio stream if it keeps playing on the old device.";
                        }
                        catch (Exception error)
                        {
                            SettingsStore.Log(error);
                            status.Text = "Could not set this app’s output. Try the Windows volume mixer.";
                        }
                    }));
                }

                Add("Windows Default", null);
                foreach (var output in outputs)
                    Add(output.Name, output.Id);
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = "Direct app output is unavailable. Use the Windows volume mixer.";
            }
        });
        System.Windows.Automation.AutomationProperties.SetName(choose, app.Name + " output");
        row.Children.Add(choose);
        row.Children.Add(options);
    }

    private static ComboBox DeviceSelector(string name, AudioEndpoint[] devices, string? selectedId, Func<string, bool> change,
        string? tooltip)
    {
        var selected = devices.FirstOrDefault(device => AudioService.SameEndpoint(device.Id, selectedId));
        var picker = new ComboBox
        {
            ItemsSource = devices, DisplayMemberPath = nameof(AudioEndpoint.Name),
            SelectedItem = selected, IsEnabled = devices.Length > 1 || devices.Length == 1 && selected is null, ToolTip = tooltip
        };
        System.Windows.Automation.AutomationProperties.SetName(picker, name);
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is AudioEndpoint device && !AudioService.SameEndpoint(selectedId, device.Id)
                && !change(device.Id))
                picker.SelectedItem = selected;
        };
        return picker;
    }

    private static StackPanel VolumeRow(string name, float volume, bool muted, Button? pin, Func<float, bool> setVolume,
        Func<bool, bool> setMute)
    {
        var row = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        var label = new DockPanel();
        if (pin is not null)
        {
            DockPanel.SetDock(pin, Dock.Right);
            label.Children.Add(pin);
        }
        var mute = Button(muted ? "Unmute" : "Mute");
        System.Windows.Automation.AutomationProperties.SetName(mute, $"{mute.Content} {name}");
        mute.Click += (_, _) =>
        {
            if (!setMute(!muted))
                return;
            muted = !muted;
            mute.Content = muted ? "Unmute" : "Mute";
            System.Windows.Automation.AutomationProperties.SetName(mute, $"{mute.Content} {name}");
        };
        DockPanel.SetDock(mute, Dock.Right);
        label.Children.Add(mute);
        var title = Text(name, 13);
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;
        label.Children.Add(title);
        row.Children.Add(label);
        var level = new DockPanel();
        var numeric = Text($"{Math.Round(volume * 100)}%");
        numeric.Foreground = Brushes.Silver;
        numeric.VerticalAlignment = VerticalAlignment.Center;
        numeric.TextAlignment = TextAlignment.Right;
        numeric.MinWidth = 40;
        DockPanel.SetDock(numeric, Dock.Right);
        level.Children.Add(numeric);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = volume * 100, SmallChange = 1, LargeChange = 5,
            Style = OverlayHost.ShellStyle("MixerSlider") };
        System.Windows.Automation.AutomationProperties.SetName(slider, name + " volume");
        var reverting = false;
        slider.ValueChanged += (_, args) =>
        {
            if (reverting)
                return;
            if (!setVolume((float)args.NewValue / 100))
            {
                reverting = true;
                slider.SetCurrentValue(Slider.ValueProperty, args.OldValue);
                reverting = false;
                return;
            }
            numeric.Text = $"{Math.Round(args.NewValue)}%";
        };
        level.Children.Add(slider);
        row.Children.Add(level);
        return row;
    }

    private static TextBlock Text(string value, double size = 12) => new()
    {
        Text = value, FontSize = size, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static Button Button(string label, Action? action = null)
    {
        var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(8, 3, 8, 3),
            Style = OverlayHost.ShellStyle("ShellButton") };
        if (action is not null)
            button.Click += (_, _) => Try(action);
        return button;
    }

    private static bool Try(Action action, TextBlock? notice = null)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (notice is not null)
                notice.Text = "Unable to change this audio setting.";
            return false;
        }
    }
}
