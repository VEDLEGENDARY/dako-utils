using System;
using System.Collections.Generic;
using Dako.Motion;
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
        var status = Label(Text("TrayReadingDisplays"));
        var controls = new Dictionary<string, BrightnessRow>(StringComparer.OrdinalIgnoreCase);
        body.Children.Add(status);
        body.Children.Add(values);
        body.Children.Add(Button(Text("TrayDisplayOptions"), feature.Open));
        bool loading = false;
        async Task Read()
        {
            if (loading || !body.IsVisible) return;
            loading = true;
            try
            {
                var targets = await Task.Run(DisplayBrightness.Read);
                if (!body.IsVisible) return;
                var ids = targets.Select(target => target.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var key in controls.Keys.Where(key => !ids.Contains(key)).ToArray())
                {
                    values.Children.Remove(controls[key].Panel);
                    controls.Remove(key);
                }
                status.Text = targets.Count == 0 ? Text("TrayBrightnessUnavailable") : "";
                for (int i = 0; i < targets.Count; i++)
                {
                    var target = targets[i];
                    if (!controls.TryGetValue(target.Id, out var row))
                    {
                        row = new BrightnessRow(target, status);
                        controls.Add(target.Id, row);
                    }
                    row.Update(target);
                    Place(values, row.Panel, i);
                }
            }
            catch (Exception error) { Report(status, error); }
            finally { loading = false; }
        }
        body.IsVisibleChanged += (_, _) => _ = Read();
        body.Loaded += (_, _) => _ = Read();
        return body;
    }

    private sealed class BrightnessRow
    {
        private BrightnessTarget target;
        private readonly ModuleSlider slider;
        private readonly TextBlock name;
        private bool restoring;
        private int? pending;
        private bool writing;

        internal StackPanel Panel { get; } = new();

        internal BrightnessRow(BrightnessTarget target, TextBlock status)
        {
            this.target = target;
            name = Label(target.Label);
            slider = Slider(target.Level, target.Label, Icon.Brightness);
            Panel.Children.Add(name);
            Panel.Children.Add(slider);
            slider.ValueChanged += async (_, args) =>
            {
                if (restoring) return;
                pending = (int)Math.Round(args.NewValue);
                if (writing) return;
                writing = true;
                try
                {
                    while (pending is int value)
                    {
                        pending = null;
                        var device = this.target;
                        await Task.Run(() => DisplayBrightness.Set(device, value));
                    }
                    status.Text = "";
                }
                catch (Exception error) { Report(status, error); }
                finally { writing = false; }
            };
        }

        internal void Update(BrightnessTarget next)
        {
            target = next;
            name.Text = next.Label;
            if (writing || slider.IsMouseCaptureWithin) return;
            restoring = true;
            slider.Value = next.Level;
            restoring = false;
        }
    }

    private static void Place(StackPanel panel, UIElement item, int index)
    {
        int before = panel.Children.IndexOf(item);
        if (before == index) return;
        if (before >= 0) panel.Children.RemoveAt(before);
        panel.Children.Insert(index, item);
    }

    internal static FrameworkElement Mixer(AudioService audio, InputHookService input, Action showSettings, Action<long, long>? measureSample = null)
    {
        var body = new StackPanel();
        var status = Label("");
        var output = new PopUpButton { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(output, Text("TrayAudioOutput"));
        body.Children.Add(output);
        body.Children.Add(status);
        var rows = new StackPanel();
        body.Children.Add(rows);
        body.Children.Add(Button(Text("TraySoundOptions"), showSettings));
        AudioSnapshot? state = null;
        var appRows = new Dictionary<string, MixerRow>(StringComparer.OrdinalIgnoreCase);
        var order = new List<MixerRow>();
        var empty = Label(Text("TrayMixerNoApps"));
        AudioService.AudioPeakRoster? peaks = null;
        TimeSpan nextSample = TimeSpan.Zero, lastSort = TimeSpan.Zero;
        TimeSpan meterInterval = TimeSpan.FromSeconds(1d / 30);
        Action<TimeSpan> meterTick = Tick;
        string? outputId = null;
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
                var before = state;
                state = AudioModel.Current;
                if (state is null) return;
                if (ReferenceEquals(before, state) && peaks is not null) return;
                var master = state.Outputs.FirstOrDefault(device => AudioService.SameEndpoint(device.Id, state.DefaultOutput));
                output.IsEnabled = state.Outputs.Length > 0;
                output.Label = master?.Name ?? Text("TrayAudioUnavailable");
                var ids = state.Apps.Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (master is not null) ids.Add("");
                bool topology = peaks is null || before is null || !before.Apps.Select(app => app.Sessions).SequenceEqual(state.Apps.Select(app => app.Sessions)) ||
                    !AudioService.SameEndpoint(outputId, state.DefaultOutput) || !ids.SetEquals(appRows.Keys);
                foreach (var key in appRows.Keys.Where(key => !ids.Contains(key)).ToArray())
                {
                    var stale = appRows[key];
                    rows.Children.Remove(stale.Panel);
                    order.Remove(stale);
                    appRows.Remove(key);
                }
                if (master is not null)
                {
                    var endpoint = master.Id;
                    if (!AudioService.SameEndpoint(outputId, endpoint) && appRows.Remove("", out var previous))
                    {
                        rows.Children.Remove(previous.Panel);
                        order.Remove(previous);
                    }
                    var row = Row("", Text("TrayMasterVolume"), null, level => Apply(() => audio.SetEndpoint(endpoint, volume: level)),
                        muted => Apply(() => audio.SetEndpoint(endpoint, mute: muted)));
                    row.Set(master.Volume, master.Muted);
                }
                foreach (var app in state.Apps)
                {
                    var id = app.Id;
                    var row = Row(id, app.Name, appRows.ContainsKey(id) ? null : WindowAppInfo.Icon(id), level => Apply(() => audio.SetApp(id, level, null)),
                        muted => Apply(() => audio.SetApp(id, null, muted)));
                    row.Set(app.Volume, app.Muted);
                }
                if (topology)
                {
                    outputId = state.DefaultOutput;
                    peaks = audio.OpenPeaks(state.Outputs, state.DefaultOutput);
                    Arrange();
                    if (order.Count > 0) MotionClock.Current.Start(meterTick);
                    else MotionClock.Current.Stop(meterTick);
                }
                if (state.Apps.Length == 0) Place(rows, empty, rows.Children.Count - (rows.Children.Contains(empty) ? 1 : 0));
                else rows.Children.Remove(empty);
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
            MotionClock.Current.Stop(meterTick);
            nextSample = lastSort = TimeSpan.Zero;
            peaks = null;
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

        MixerRow Row(string key, string title, ImageSource? icon, Action<float> volume, Func<bool, bool> mute)
        {
            if (appRows.TryGetValue(key, out var row)) return row;
            row = new MixerRow(key, title, icon, volume, mute);
            appRows.Add(key, row);
            order.Add(row);
            return row;
        }

        void Tick(TimeSpan now)
        {
            if (!body.IsVisible || peaks is null || now < nextSample) return;
            // Hold roughly 30 samples per second even when display callbacks arrive faster.
            nextSample = now - nextSample >= meterInterval ? now + meterInterval : nextSample + meterInterval;
            long before = measureSample is null ? 0 : GC.GetAllocatedBytesForCurrentThread();
            long audioBytes = 0;
            bool audible = false;
            foreach (var row in order)
            {
                long beforeRead = measureSample is null ? 0 : GC.GetAllocatedBytesForCurrentThread();
                row.Peak = peaks.Read(row.Key);
                if (measureSample is not null) audioBytes += GC.GetAllocatedBytesForCurrentThread() - beforeRead;
                row.Meter.Set(row.Peak);
                audible |= row.Peak >= .02f;
            }
            measureSample?.Invoke(audioBytes, GC.GetAllocatedBytesForCurrentThread() - before - audioBytes);
            if (!audible || now - lastSort < Tokens.PanelFade.TimeSpan * 3 || rows.IsKeyboardFocusWithin || rows.IsMouseCaptureWithin) return;
            lastSort = now;
            Arrange();
        }

        void Arrange()
        {
            order.Sort(MixerRow.Compare);
            bool unchanged = rows.Children.Count >= order.Count;
            for (int i = 0; unchanged && i < order.Count; i++) unchanged = rows.Children[i] == order[i].Panel;
            if (unchanged) return;
            bool animated = rows.IsLoaded && rows.IsVisible && Theme.Environment.Motion == MotionLevel.Full &&
                !Theme.Environment.ContrastActive;
            var before = animated ? order.Where(row => rows.Children.Contains(row.Panel)).ToDictionary(row => row,
                row => row.Panel.TranslatePoint(new Point(), rows).Y) : null;
            for (int i = 0; i < order.Count; i++) Place(rows, order[i].Panel, i);
            if (before is null) return;
            rows.UpdateLayout();
            foreach (var (row, y) in before)
            {
                double distance = y - row.Panel.TranslatePoint(new Point(), rows).Y;
                if (Math.Abs(distance) < .1) continue;
                var shift = row.Panel.RenderTransform as TranslateTransform ?? new TranslateTransform();
                row.Panel.RenderTransform = shift;
                MotionEffects.Apply(shift, TranslateTransform.YProperty, SpringAnimation.Bake(Tokens.Glide, distance, 0));
            }
        }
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
        var button = new Button { Style = OverlayHost.ShellStyle(round ? "TrayRoundTile" : "TrayUtilityTile") };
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

    private sealed class MixerRow
    {
        private readonly ModuleSlider slider;
        private readonly IconMorph glyph;
        private readonly Button mute;
        private readonly string name;
        private bool muted;
        private bool restoring;
        internal string Key { get; }
        internal float Peak { get; set; }
        internal StackPanel Panel { get; } = new() { Margin = new Thickness(0, 2, 0, 2) };
        internal PeakMeter Meter { get; } = new();

        internal MixerRow(string key, string name, ImageSource? icon, Action<float> setVolume, Func<bool, bool> setMute)
        {
            Key = key;
            this.name = name;
            var row = new DockPanel();
            bool master = key.Length == 0;
            slider = Slider(0, name, master ? Icon.Sound : null);
            slider.Width = master ? 136 : 96;
            slider.ValueChanged += (_, args) => { if (!restoring) setVolume((float)(args.NewValue / 100)); };
            mute = TrayPanelView.IconButton(name, Icon.Sound, () => { }, 24);
            glyph = new IconMorph { Width = 14, Height = 14, Symbol = Icon.Sound };
            glyph.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
            mute.Content = glyph;
            mute.Click += (_, _) => { if (setMute(!muted)) Set((float)(slider.Value / 100), !muted); };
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
            Panel.Children.Add(row);
            Panel.Children.Add(Meter);
        }

        internal void Set(float value, bool muted)
        {
            if (!slider.IsMouseCaptureWithin)
            {
                restoring = true;
                slider.Value = value * 100;
                restoring = false;
            }
            this.muted = muted;
            glyph.Symbol = muted ? Icon.Mute : Icon.Sound;
            string title = string.Format(Text(muted ? "TrayMixerUnmute" : "TrayMixerMute"), name);
            mute.ToolTip = title;
            AutomationProperties.SetName(mute, title);
        }

        internal static int Compare(MixerRow left, MixerRow right)
        {
            if (left.Key.Length == 0) return right.Key.Length == 0 ? 0 : -1;
            if (right.Key.Length == 0) return 1;
            int byPeak = MathF.Round(right.Peak * 10).CompareTo(MathF.Round(left.Peak * 10));
            return byPeak != 0 ? byPeak : StringComparer.CurrentCultureIgnoreCase.Compare(left.name, right.name);
        }
    }

    private static void SetActive(Button button, bool active)
    {
        button.SetResourceReference(StateSurface.FillProperty, active ? "ShellSelection" : "Fill.Control");
        button.SetResourceReference(StateSurface.InkProperty, active ? "Selection.Text" : "Label.Primary");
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
