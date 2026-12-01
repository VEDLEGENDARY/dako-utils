using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.Controls;
using Dako.Icons;
using Dako.Menus;
using NAudio.CoreAudioApi;
using static Dako.ShellStrings;

namespace Dako.MenuPanel;

internal static class TrayPanelSections
{
    private static readonly ControlTemplate UtilityTileTemplate = CreateTileTemplate(14);
    private static readonly ControlTemplate ToggleTileTemplate = CreateTileTemplate(32);

    internal static FrameworkElement Awake(KeepAwakeFeature feature, Func<AppSettings> settings)
    {
        var body = new StackPanel();
        var durations = new SegmentedControl();
        int?[] minutes = [null, 30, 60, 120, 0];
        durations.ItemsSource = new[]
        {
            Text("ControlCenterOff"), string.Format(Text("IslandCompactTimerMinutes"), 30),
            string.Format(Text("KeepAwakeCompactHours"), 1), string.Format(Text("KeepAwakeCompactHours"), 2), "∞"
        };
        AutomationProperties.SetName(durations, Text("KeepAwakeDuration"));
        body.Children.Add(durations);
        string? error = null;
        bool synchronizing = false;
        IDisposable? clock = null;
        bool watching = false;
        var status = Label("");
        status.Margin = new Thickness(0, 5, 0, 3);
        body.Children.Add(status);
        var end = new TextBox { Width = 64, ToolTip = Text("KeepAwakeLocalEndTime"), Margin = new Thickness(0, 0, 5, 0),
            Text = DateTime.Now.AddHours(1).ToString("HH:mm", CultureInfo.CurrentCulture) };
        AutomationProperties.SetName(end, Text("KeepAwakeLocalEndTime"));
        var times = new StackPanel { Orientation = Orientation.Horizontal };
        times.Children.Add(end);
        times.Children.Add(Button(Text("KeepAwakeUntil"), () =>
        {
            if (!TimeOnly.TryParse(end.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var time))
            {
                error = string.Format(Text("KeepAwakeInvalidTime"), new TimeOnly(18, 30).ToString("t", CultureInfo.CurrentCulture));
                Sync();
                return;
            }
            var now = DateTime.Now;
            var until = now.Date + time.ToTimeSpan();
            if (until <= now) until = until.AddDays(1);
            Apply((int)Math.Ceiling((until - now).TotalMinutes));
        }));
        body.Children.Add(times);
        body.Children.Add(Button(Text("KeepAwakeOptions"), feature.Open));
        void Sync()
        {
            synchronizing = true;
            durations.SelectedIndex = feature.IsConditional ? -1 :
                feature.IsActive ? Array.IndexOf(minutes, settings().KeepAwakeLastMinutes) : 0;
            synchronizing = false;
            status.Text = error ?? feature.StatusText;
            if (watching && feature.Remaining is not null)
                clock ??= UiScheduler.Current.Every(body.Dispatcher, TimeSpan.FromSeconds(1), Sync);
            else
            {
                clock?.Dispose();
                clock = null;
            }
        }
        void Apply(int? duration)
        {
            error = null;
            try { feature.SetPanelDuration(duration); }
            catch (Exception failure)
            {
                SettingsStore.Log(failure);
                error = failure.Message;
            }
            Sync();
        }
        durations.SelectionChanged += (_, _) =>
        {
            if (!synchronizing && durations.SelectedIndex >= 0)
                Apply(minutes[durations.SelectedIndex]);
        };
        void Watch(bool visible)
        {
            if (watching == visible) return;
            watching = visible;
            if (watching) feature.StateChanged += Sync;
            else feature.StateChanged -= Sync;
            Sync();
        }
        body.Loaded += (_, _) => Watch(body.IsVisible);
        body.IsVisibleChanged += (_, _) => Watch(body.IsLoaded && body.IsVisible);
        body.Unloaded += (_, _) => Watch(false);
        Sync();
        return body;
    }

    internal static FrameworkElement Brightness(DisplaysFeature feature)
    {
        var body = new StackPanel();
        var values = new StackPanel();
        var status = Label("Reading displays…");
        body.Children.Add(status);
        body.Children.Add(values);
        body.Children.Add(Button("Display options", feature.Open));
        bool loading = false;
        async Task Read()
        {
            if (loading || !body.IsVisible) return;
            loading = true;
            try
            {
                var targets = await Task.Run(DisplayBrightness.Read);
                if (!body.IsVisible) return;
                values.Children.Clear();
                status.Text = targets.Count == 0 ? "No display reports brightness control." : "";
                foreach (var target in targets)
                {
                    var slider = Slider(target.Level, target.Label, Icon.Brightness);
                    values.Children.Add(Label(target.Label));
                    values.Children.Add(slider);
                    int? pending = null;
                    bool writing = false;
                    slider.ValueChanged += async (_, args) =>
                    {
                        pending = (int)Math.Round(args.NewValue);
                        if (writing) return;
                        writing = true;
                        try
                        {
                            while (pending is int value)
                            {
                                pending = null;
                                await Task.Run(() => DisplayBrightness.Set(target, value));
                            }
                            status.Text = "";
                        }
                        catch (Exception error) { Report(status, error); }
                        finally { writing = false; }
                    };
                }
            }
            catch (Exception error) { Report(status, error); }
            finally { loading = false; }
        }
        body.IsVisibleChanged += (_, _) => _ = Read();
        body.Loaded += (_, _) => _ = Read();
        return body;
    }

    internal static FrameworkElement Mixer(AudioService audio, InputHookService input, Action showSettings)
    {
        var body = new StackPanel();
        var status = Label("");
        var output = new PopUpButton { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(output, "Audio output");
        body.Children.Add(output);
        body.Children.Add(status);
        var rows = new StackPanel();
        body.Children.Add(rows);
        body.Children.Add(Button("Sound options", showSettings));
        AudioSnapshot? state = null;
        output.SetMenu(() => state is { } current
            ? current.Outputs.Select(device => new MenuEntry(device.Name, MenuKind.Radio,
                Checked: AudioService.SameEndpoint(device.Id, current.DefaultOutput),
                Invoke: () => Apply(() => audio.Switch(device.Id, DataFlow.Render)))).ToArray()
            : [], input);

        void Read()
        {
            if (!body.IsVisible) return;
            try
            {
                state = AudioModel.Current;
                if (state is null) return;
                rows.Children.Clear();
                var master = state.Outputs.FirstOrDefault(device => AudioService.SameEndpoint(device.Id, state.DefaultOutput));
                output.IsEnabled = state.Outputs.Length > 0;
                output.Label = master?.Name ?? "Audio output unavailable";
                if (master is not null)
                    rows.Children.Add(VolumeRow("Master volume", master.Volume, master.Muted, null,
                        level => Apply(() => audio.SetEndpoint(master.Id, volume: level)),
                        mute => Apply(() => audio.SetEndpoint(master.Id, mute: mute)), master: true));
                foreach (var app in state.Apps)
                    rows.Children.Add(VolumeRow(app.Name, app.Volume, app.Muted, WindowAppInfo.Icon(app.Id),
                        level => Apply(() => audio.SetApp(app.Id, level, null)),
                        mute => Apply(() => audio.SetApp(app.Id, null, mute))));
                if (state.Apps.Length == 0) rows.Children.Add(Label("Play audio in an app to show it here."));
                status.Text = "";
            }
            catch (Exception error) { Report(status, error); }
        }
        bool Apply(Action action)
        {
            try
            {
                action();
                status.Text = "";
                return true;
            }
            catch (Exception error)
            {
                Report(status, error);
                return false;
            }
        }
        IDisposable? watch = null;
        void Stop()
        {
            watch?.Dispose();
            watch = null;
        }
        void Watch()
        {
            if (!body.IsLoaded || !body.IsVisible)
            {
                Stop();
                return;
            }
            watch ??= AudioModel.Watch(_ =>
            {
                if (!body.IsMouseCaptureWithin && !body.IsKeyboardFocusWithin) Read();
            });
            Read();
        }
        body.Loaded += (_, _) => Watch();
        body.IsVisibleChanged += (_, _) => Watch();
        body.Unloaded += (_, _) => Stop();
        body.LostMouseCapture += (_, _) => body.Dispatcher.InvokeAsync(() =>
        {
            if (watch is not null && !body.IsMouseCaptureWithin) Read();
        });
        return body;
    }

    internal static FrameworkElement Toggles()
    {
        var body = new StackPanel();
        var status = Label("");
        var icons = new UniformGrid { Columns = 3 };
        var dark = Tile(Text("ControlCenterDarkMode"), Icon.Moon, null, true);
        var desktop = Tile(Text("TrayDesktopIcons"), Icon.Desktop, null, true);
        var hidden = Tile(Text("TrayHiddenFiles"), Icon.Folder, null, true);
        dark.Click += (_, _) => Toggle(QuickToggles.ToggleTheme);
        desktop.Click += (_, _) => Toggle(QuickToggles.ToggleDesktopIcons);
        hidden.Click += (_, _) => Toggle(ToggleHiddenFiles);
        icons.Children.Add(dark);
        icons.Children.Add(desktop);
        icons.Children.Add(hidden);
        body.Children.Add(icons);
        body.Children.Add(status);
        void Sync()
        {
            var desktopView = QuickToggles.FindDesktopIcons();
            desktop.IsEnabled = desktopView != IntPtr.Zero;
            desktop.ToolTip = Text(desktop.IsEnabled ? "TrayDesktopIcons" : "TrayDesktopUnavailable");
            SetActive(dark, Theme.Environment.IsDark);
            SetActive(desktop, desktop.IsEnabled && (GetWindowLong(desktopView, -16) & 0x10000000) != 0);
            try
            {
                bool showing = ReadHiddenFiles();
                SetActive(hidden, showing);
                AutomationProperties.SetItemStatus(hidden, Text(showing ? "TrayHiddenFilesShown" : "TrayHiddenFilesHidden"));
            }
            catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
            {
                hidden.IsEnabled = false;
                hidden.ToolTip = Text("TrayHiddenFilesUnavailable");
            }
        }
        void Toggle(Action action)
        {
            try
            {
                action();
                status.Text = "";
                body.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Sync));
            }
            catch (Exception error) { Report(status, error); }
        }
        body.Loaded += (_, _) => Theme.Environment.Changed += Sync;
        body.Unloaded += (_, _) => Theme.Environment.Changed -= Sync;
        body.IsVisibleChanged += (_, _) => { if (body.IsVisible) Sync(); };
        return body;
    }

    private const uint ShowAllObjects = 1;

    private static bool ReadHiddenFiles()
    {
        var state = new ExplorerShellState();
        SHGetSetSettings(ref state, ShowAllObjects, false);
        return (state.Flags & ShowAllObjects) != 0;
    }

    private static void ToggleHiddenFiles()
    {
        bool enabled = !ReadHiddenFiles();
        var state = new ExplorerShellState { Flags = enabled ? ShowAllObjects : 0 };
        SHGetSetSettings(ref state, ShowAllObjects, true);
        if (ReadHiddenFiles() != enabled)
            throw new InvalidOperationException("Explorer did not accept the hidden-file setting.");
    }

    // SHELLSTATE uses fixed-width fields on all architectures. fShowAllObjects is bit zero.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct ExplorerShellState
    {
        internal uint Flags;
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void SHGetSetSettings(ref ExplorerShellState state, uint mask, [MarshalAs(UnmanagedType.Bool)] bool set);

    internal static Button Tile(string label, Icon icon, Action? action, bool round = false)
    {
        var button = new Button { Style = ControlTheme.Get("SmallIconButtonStyle"),
            Template = round ? ToggleTileTemplate : UtilityTileTemplate };
        var image = IconRegistry.Create(icon, 20, foregroundSource: button);
        var layout = new StackPanel();
        layout.Children.Add(image);
        var title = new TextBlock { Text = label, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch };
        title.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = button });
        layout.Children.Add(title);
        AutomationProperties.SetName(button, label);
        if (action is not null) button.Click += (_, _) => action();
        button.Content = layout;
        button.MaxWidth = 64;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Height = 64;
        button.Margin = new Thickness(2);
        button.Padding = new Thickness(3);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.ToolTip = label;
        button.SetResourceReference(Control.BackgroundProperty, "Fill.Control");
        return button;
    }

    private static ControlTemplate CreateTileTemplate(double radius)
    {
        var plate = new FrameworkElementFactory(typeof(Border));
        plate.Name = "Plate";
        plate.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        plate.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        plate.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        plate.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        plate.SetResourceReference(Border.BorderBrushProperty, "Separator");
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        plate.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = plate };
        foreach (var property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
        {
            var state = new Trigger { Property = property, Value = true };
            state.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Focus.Stroke"), "Plate"));
            if (property == UIElement.IsKeyboardFocusedProperty)
                state.Setters.Add(new Setter(Border.BorderThicknessProperty, new DynamicResourceExtension("Focus.Thickness"), "Plate"));
            template.Triggers.Add(state);
        }
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .42, "Plate"));
        template.Triggers.Add(disabled);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, .72, "Plate"));
        template.Triggers.Add(pressed);
        return template;
    }

    private static DockPanel VolumeRow(string name, float level, bool muted, ImageSource? icon,
        Action<float> setVolume, Func<bool, bool> setMute, bool master = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var slider = Slider(level * 100, name, master ? Icon.Sound : null);
        slider.Width = master ? 136 : 96;
        slider.ValueChanged += (_, args) => setVolume((float)(args.NewValue / 100));
        var mute = TrayPanelView.IconButton("Mute " + name, muted ? Icon.Mute : Icon.Sound, () => { }, 24);
        void UpdateMute()
        {
            string label = (muted ? "Unmute " : "Mute ") + name;
            mute.Content = IconRegistry.Create(muted ? Icon.Mute : Icon.Sound, 14);
            mute.ToolTip = label;
            AutomationProperties.SetName(mute, label);
        }
        UpdateMute();
        mute.Click += (_, _) =>
        {
            if (!setMute(!muted)) return;
            muted = !muted;
            UpdateMute();
        };
        DockPanel.SetDock(mute, Dock.Right);
        DockPanel.SetDock(slider, Dock.Right);
        row.Children.Add(mute);
        row.Children.Add(slider);
        if (!master)
        {
            var app = icon is null ? IconRegistry.Create(Icon.Apps, 20) :
                (FrameworkElement)new Image { Source = icon, Width = 20, Height = 20 };
            app.Margin = new Thickness(0, 0, 5, 0);
            DockPanel.SetDock(app, Dock.Left);
            row.Children.Add(app);
        }
        var title = Label(name);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.ToolTip = name;
        row.Children.Add(title);
        return row;
    }

    private static void SetActive(Button button, bool active)
    {
        button.SetResourceReference(Control.BackgroundProperty, active ? "ShellSelection" : "Fill.Control");
        button.SetResourceReference(Control.ForegroundProperty, active ? "Selection.Text" : "Label.Primary");
    }

    private static ModuleSlider Slider(double value, string name, Icon? icon)
    {
        var slider = new ModuleSlider { Value = value };
        if (icon is { } glyph) slider.Icon = IconRegistry.Create(glyph, 13);
        AutomationProperties.SetName(slider, name);
        return slider;
    }

    internal static Button Button(string title, Action action)
    {
        var button = UtilityUi.Button(title, action);
        button.Style = OverlayHost.ShellStyle("ShellButton");
        button.Padding = new Thickness(7, 3, 7, 3);
        return button;
    }

    private static TextBlock Label(string text)
    {
        var label = new TextBlock { Text = text, FontSize = 11 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        return label;
    }

    private static void Report(TextBlock status, Exception error)
    {
        SettingsStore.Log(error);
        status.Text = error.Message;
        status.TextWrapping = TextWrapping.Wrap;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(IntPtr hwnd, int index);
}
