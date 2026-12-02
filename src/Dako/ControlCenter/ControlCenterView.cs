using System;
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
using Dako.Material;
using Dako.Menus;
using Dako.Motion;
using System.Windows.Input;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using Windows.Networking.Connectivity;
using static Dako.ShellStrings;
using ThemeEnvironment = Dako.Theme.Environment;

namespace Dako.ControlCenter;

internal sealed class ControlCenterView : IDisposable
{
    private IDisposable? audioWatch;
    private IDisposable? deviceRefresh;
    private KeepAwakeFeature? awakeWatch;
    private readonly IslandMedia media = new();
    private readonly Action<string> open;
    private readonly Func<KeepAwakeFeature?>? keepAwake;
    private readonly Func<CaptureFeature?>? capture;
    private readonly ConnectivityView connectivity;
    private readonly ModuleTile dark;
    private readonly TextBlock darkStatus = new()
    {
        FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 4, 3, 0), Visibility = Visibility.Collapsed
    };
    private readonly Button awake;
    private readonly BrightnessView brightness;
    private readonly PowerModeView power;
    private readonly ModuleSlider volume = Slider(Icon.Sound, Text("IslandOutputVolume"));
    private readonly Button mute;
    private readonly IconMorph muteGlyph = new() { Width = 20, Height = 20, Symbol = Icon.Sound };
    private readonly Grid scene = new();
    private Border? details;
    private ScrollViewer? dashboard;
    private readonly PopUpButton output = new() { Label = Text("ControlCenterOutput") };
    private readonly PopUpButton input = new() { Label = Text("ControlCenterInput") };
    private readonly TextBlock soundStatus = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel playback = new() { Orientation = Orientation.Horizontal };
    private readonly Card playing;
    private readonly AudioService? audio;
    private AudioEndpoint? endpoint;
    private string? audioError;
    private MediaSnapshot? track;
    private bool refreshingAudio;
    private bool refreshingMedia;
    private bool running;
    private bool closed;

    internal ControlCenterView(Action<string> open, string displayDevice, Func<KeepAwakeFeature?>? keepAwake, Func<CaptureFeature?>? capture)
    {
        this.open = open;
        this.keepAwake = keepAwake;
        this.capture = capture;
        try { audio = new AudioService(); }
        catch (Exception error) when (Unavailable(error)) { SettingsStore.Log(error); }

        connectivity = new(open);
        brightness = new(displayDevice, open);
        power = new(open);
        dark = new(Icon.Moon, Text("ControlCenterDarkMode"), Text("ControlCenterChecking"), ToggleDark, Icon.Sun);
        ToolTipService.SetShowOnDisabled(dark, true);
        var appearance = new StackPanel();
        var focus = new ModuleTile(Icon.Focus, Text("IslandPomodoroFocus"), Text("Settings"), () => open("ms-settings:quiethours"));
        focus.ShowDetail = () => OpenDetail(focus, Icon.Focus, "ms-settings:quiethours");
        appearance.Children.Add(focus);
        appearance.Children.Add(dark);
        dark.ShowDetail = () => OpenDetail(dark, Icon.Moon, "ms-settings:colors");
        var night = new ModuleTile(Icon.Brightness, Text("ControlCenterNightLight"), Text("Settings"), () => open("ms-settings:nightlight"));
        night.ShowDetail = () => OpenDetail(night, Icon.Brightness, "ms-settings:nightlight");
        appearance.Children.Add(night);
        darkStatus.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        AutomationProperties.SetLiveSetting(darkStatus, AutomationLiveSetting.Polite);
        appearance.Children.Add(darkStatus);
        appearance.Children.Add(UtilityUi.Button(Text("ControlCenterAppearanceSettings"), () => open("ms-settings:colors")));
        var top = new Grid();
        top.ColumnDefinitions.Add(new() { Width = new GridLength(3, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star) });
        top.Children.Add(new Card { Child = connectivity.Panel, Padding = new Thickness(4), Margin = new Thickness(0, 0, 4, 8) });
        var appearanceCard = new Card { Child = appearance, Padding = new Thickness(4), Margin = new Thickness(4, 0, 0, 8) };
        Grid.SetColumn(appearanceCard, 1);
        top.Children.Add(appearanceCard);

        var modules = new StackPanel();
        modules.Children.Add(top);
        modules.Children.Add(Section(Text("IslandDisplay"), brightness.Panel));

        var sound = new StackPanel();
        var volumeRow = new DockPanel();
        mute = UtilityUi.Button(Text("ControlCenterMute"), () => ChangeAudio(null, endpoint?.Muted != true));
        muteGlyph.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
        mute.Content = muteGlyph;
        AutomationProperties.SetName(mute, Text("ControlCenterMute"));
        DockPanel.SetDock(mute, Dock.Right);
        mute.Margin = new Thickness(6, 0, 0, 0);
        volumeRow.Children.Add(mute);
        volumeRow.Children.Add(volume);
        sound.Children.Add(volumeRow);
        soundStatus.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        AutomationProperties.SetLiveSetting(soundStatus, AutomationLiveSetting.Polite);
        sound.Children.Add(soundStatus);
        var endpoints = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        endpoints.Children.Add(output);
        endpoints.Children.Add(input);
        output.HorizontalAlignment = input.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(output, Text("ControlCenterOutputDevice"));
        AutomationProperties.SetName(input, Text("ControlCenterInputDevice"));
        output.SetMenu(() => EndpointMenu(DataFlow.Render));
        input.SetMenu(() => EndpointMenu(DataFlow.Capture));
        var expander = new Expander { Header = Text("ControlCenterSoundDevices"), Content = endpoints, Margin = new Thickness(0, 3, 0, 0) };
        expander.SetResourceReference(Control.ForegroundProperty, "Label.Primary");
        sound.Children.Add(expander);
        volume.ValueChanged += OnVolumeChanged;
        modules.Children.Add(Section(Text("Sound"), sound));

        playing = Section(Text("IslandNowPlaying"), playback);
        playing.Visibility = Visibility.Collapsed;
        modules.Children.Add(playing);
        var shortcuts = new UniformGrid { Columns = 2 };
        awake = UtilityUi.Button(Text("IslandKeepAwake"), () => this.keepAwake?.Invoke()?.Toggle());
        shortcuts.Children.Add(awake);
        shortcuts.Children.Add(power.Button);
        shortcuts.Children.Add(UtilityUi.Button(Text("ControlCenterCapture"), () =>
        {
            if (this.capture?.Invoke() is not { } feature) { open("ms-screenclip:"); return; }
            shortcuts.Dispatcher.BeginInvoke(() => feature.Open());
            Window.GetWindow(shortcuts)?.Close();
        }));
        shortcuts.Children.Add(UtilityUi.Button(Text("ControlCenterCast"), () => open("ms-settings-connectabledevices:devicediscovery")));
        var shortcutGroup = new StackPanel();
        shortcutGroup.Children.Add(shortcuts);
        shortcutGroup.Children.Add(power.Status);
        modules.Children.Add(new Card { Child = shortcutGroup, Padding = new Thickness(4) });
        modules.Children.Add(UtilityUi.Button(Text("ControlCenterSoundSettings"), () => open("ms-settings:sound")));
        modules.Children.Add(UtilityUi.Button(Text("ControlCenterAirplaneSettings"), () => open("ms-settings:network-airplanemode")));
        dashboard = new ScrollViewer { Content = modules, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        scene.Children.Add(dashboard);
        Root = new GlassSurface { Padding = new Thickness(12), Child = scene };
        Root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || details is null) return;
            CloseDetail();
            e.Handled = true;
        };
        UtilityUi.ApplyTheme(Root.Resources);
        Root.Loaded += OnLoaded;
        Root.Unloaded += OnUnloaded;
    }

    internal GlassSurface Root { get; }

    private void SetMuteLabel(bool muted)
    {
        muteGlyph.Symbol = muted ? Icon.Mute : Icon.Sound;
        var label = Text(muted ? "ControlCenterUnmute" : "ControlCenterMute");
        AutomationProperties.SetName(mute, label);
        mute.ToolTip = label;
    }

    private void OpenDetail(ModuleTile tile, Icon icon, string settings)
    {
        if (!scene.IsAncestorOf(tile) || dashboard is null) return;
        var origin = tile.TransformToAncestor(scene).TransformBounds(new Rect(tile.RenderSize));
        CloseDetail();
        var body = new StackPanel();
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(IconRegistry.Create(icon, 24));
        var label = new TextBlock { Text = AutomationProperties.GetName(tile), Margin = new Thickness(8, 0, 0, 0) };
        label.SetResourceReference(FrameworkElement.StyleProperty, "Type.Header");
        heading.Children.Add(label);
        body.Children.Add(heading);
        var status = new TextBlock { Text = AutomationProperties.GetHelpText(tile), TextWrapping = TextWrapping.Wrap };
        status.SetResourceReference(FrameworkElement.StyleProperty, "Type.Body");
        body.Children.Add(status);
        body.Children.Add(UtilityUi.Button(Text("Settings"), () => open(settings)));
        var back = UtilityUi.Button(Text("Close"), () => { CloseDetail(); tile.Focus(); });
        body.Children.Add(back);

        var plate = new GlassSurface { Child = body, Padding = new Thickness(16), Elevation = Elevation.Raised,
            VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Stretch };
        details = plate;
        dashboard.Visibility = Visibility.Hidden;
        scene.Children.Add(plate);
        plate.UpdateLayout();
        back.Focus();
        MotionEffects.Enter(plate);
        if (ThemeEnvironment.Motion != MotionLevel.Full || ThemeEnvironment.ContrastActive) return;
        var shift = new TranslateTransform();
        var scale = new ScaleTransform(1, 1);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(shift);
        plate.RenderTransform = group;
        MotionEffects.Apply(shift, TranslateTransform.XProperty, SpringAnimation.Bake(Tokens.Settle, origin.X, 0));
        MotionEffects.Apply(shift, TranslateTransform.YProperty, SpringAnimation.Bake(Tokens.Settle, origin.Y, 0));
        MotionEffects.Apply(scale, ScaleTransform.ScaleXProperty,
            SpringAnimation.Bake(Tokens.Settle, Math.Min(1, origin.Width / Math.Max(1, plate.ActualWidth)), 1));
        MotionEffects.Apply(scale, ScaleTransform.ScaleYProperty,
            SpringAnimation.Bake(Tokens.Settle, Math.Min(1, origin.Height / Math.Max(1, plate.ActualHeight)), 1));
    }

    private void CloseDetail()
    {
        if (details is null) return;
        scene.Children.Remove(details);
        details = null;
        if (dashboard is not null) dashboard.Visibility = Visibility.Visible;
    }

    private void RefreshDevices()
    {
        if (!running) return;
        connectivity.Refresh();
        _ = brightness.Refresh();
        power.Refresh();
    }

    private void Refresh()
    {
        if (!running) return;
        bool adjustable = !ThemeEnvironment.HighContrast;
        bool isDark = adjustable && ThemeEnvironment.IsDark;
        dark.IsEnabled = adjustable;
        dark.Update(Text(!adjustable ? "ControlCenterUnavailable" : isDark ? "ControlCenterOn" : "ControlCenterOff"), isDark);
        awake.IsEnabled = awakeWatch is not null;
        awake.Content = Text(awakeWatch?.IsActive == true ? "ControlCenterKeepAwakeOn" : "IslandKeepAwake");
    }

    private void RefreshAudio()
    {
        refreshingAudio = true;
        try
        {
            var snapshot = audio is null ? null : AudioModel.Current;
            endpoint = ReadAudioDevice(snapshot, DataFlow.Render, output, Text("ControlCenterOutput"));
            ReadAudioDevice(snapshot, DataFlow.Capture, input, Text("ControlCenterInput"));
            volume.IsEnabled = mute.IsEnabled = endpoint is not null;
            if (endpoint is { } selected)
            {
                if (!volume.IsMouseCaptureWithin)
                    volume.Value = selected.Volume * 100;
                SetMuteLabel(selected.Muted);
            }
            else
                SetMuteLabel(false);
            UpdateSoundStatus();
        }
        finally { refreshingAudio = false; }
    }

    private static AudioEndpoint? ReadAudioDevice(AudioSnapshot? snapshot, DataFlow flow, PopUpButton button, string kind)
    {
        if (snapshot is null)
        {
            SetDeviceLabel(button, string.Format(Text("ControlCenterAudioUnavailable"), kind));
            return null;
        }
        string? id = flow == DataFlow.Render ? snapshot.DefaultOutput : snapshot.DefaultInput;
        var endpoints = flow == DataFlow.Render ? snapshot.Outputs : snapshot.Inputs;
        var active = endpoints.FirstOrDefault(item => AudioService.SameEndpoint(item.Id, id));
        SetDeviceLabel(button, active?.Name ?? string.Format(Text(endpoints.Length == 0
            ? "ControlCenterAudioNoDevices" : "ControlCenterAudioChooseDevice"), kind));
        return active;
    }

    private static void SetDeviceLabel(PopUpButton button, string label)
    {
        if (Equals(button.Label, label)) return;
        button.Label = label;
        button.ToolTip = label;
        AutomationProperties.SetHelpText(button, label);
    }

    private MenuEntry[] EndpointMenu(DataFlow flow)
    {
        string kind = Text(flow == DataFlow.Render ? "ControlCenterOutput" : "ControlCenterInput");
        var settings = new MenuEntry(Text("ControlCenterSoundSettings"), Invoke: () => open("ms-settings:sound"));
        if (audio is null || AudioModel.Current is not { } snapshot)
            return [new(string.Format(Text("ControlCenterAudioUnavailable"), kind), MenuKind.Header), settings];
        string? active = flow == DataFlow.Render ? snapshot.DefaultOutput : snapshot.DefaultInput;
        var devices = flow == DataFlow.Render ? snapshot.Outputs : snapshot.Inputs;
        if (devices.Length == 0)
            return [new(string.Format(Text("ControlCenterAudioNoDevices"), kind), MenuKind.Header), settings];
        return
        [
            .. devices.Select(item => new MenuEntry(item.Name, MenuKind.Radio,
                Checked: AudioService.SameEndpoint(item.Id, active), Invoke: () => SwitchAudio(item.Id, flow, kind))),
            MenuEntry.Separator, settings
        ];
    }

    private void SwitchAudio(string id, DataFlow flow, string kind)
    {
        if (!running || audio is null) return;
        try
        {
            audio.Switch(id, flow);
            audioError = null;
        }
        catch (Exception error) when (Unavailable(error))
        {
            SettingsStore.Log(error);
            audioError = string.Format(Text("ControlCenterAudioSwitchFailed"), kind);
        }
        RefreshAudio();
    }

    private void ChangeAudio(float? value, bool? muted)
    {
        if (!running || audio is null || endpoint is not { } selected) return;
        try
        {
            if (!AudioService.SameEndpoint(selected.Id, audio.Default(DataFlow.Render)))
            {
                audioError = Text("ControlCenterAudioOutputChanged");
                RefreshAudio();
                return;
            }
            audio.SetEndpoint(selected.Id, value, muted);
            audioError = null;
        }
        catch (Exception error) when (Unavailable(error))
        {
            SettingsStore.Log(error);
            audioError = Text("ControlCenterAudioVolumeFailed");
        }
        if (muted.HasValue) RefreshAudio();
        else UpdateSoundStatus();
    }

    private void UpdateSoundStatus()
    {
        var message = audioError ?? (endpoint is null ? Text("IslandNoAudioOutput") : "");
        soundStatus.Text = message;
        soundStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(volume, message);
    }

    private void ToggleDark()
    {
        if (!running || ThemeEnvironment.HighContrast) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            int light = ThemeEnvironment.IsDark ? 1 : 0;
            key.SetValue("AppsUseLightTheme", light, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", light, RegistryValueKind.DWord);
            SendNotifyMessage(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ImmersiveColorSet");
            darkStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception error) when (Unavailable(error) || error is System.Security.SecurityException)
        {
            SettingsStore.Log(error);
            darkStatus.Text = Text("ControlCenterDarkModeFailed");
            darkStatus.Visibility = Visibility.Visible;
        }
    }

    private async Task RefreshPlayback()
    {
        if (refreshingMedia) return;
        refreshingMedia = true;
        try
        {
            var next = await media.ReadAsync(track?.Session, track?.Artwork, track?.Title, track?.Artist);
            if (!running) return;
            if (next is null)
            {
                track = null;
                playing.Visibility = Visibility.Collapsed;
                return;
            }
            var previous = track;
            track = next;
            if (previous?.Title == next.Title && previous.Artwork == next.Artwork &&
                previous.Playing == next.Playing && CanChangePlayback(previous) == CanChangePlayback(next)) return;
            playback.Children.Clear();
            if (next.Artwork is not null)
                playback.Children.Add(new Image { Source = next.Artwork, Width = 40, Height = 40, Margin = new Thickness(0, 0, 6, 0) });
            playback.Children.Add(new TextBlock { Text = next.Title, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center });
            var transport = new Button
            {
                Content = Text(next.Playing ? "IslandPause" : "IslandPlay"), Margin = new Thickness(2),
                Padding = new Thickness(6, 4, 6, 4), IsEnabled = CanChangePlayback(next)
            };
            transport.Click += async (_, _) =>
            {
                if (!running || track is not { } current || !CanChangePlayback(current)) return;
                try
                {
                    bool changed = current.CanToggle
                        ? await current.Session.TryTogglePlayPauseAsync()
                        : current.Playing ? await current.Session.TryPauseAsync() : await current.Session.TryPlayAsync();
                    if (!changed && running) transport.ToolTip = Text("IslandPlaybackFailed");
                }
                catch (Exception error) when (Unavailable(error))
                {
                    SettingsStore.Log(error);
                    if (running) transport.ToolTip = Text("IslandPlaybackFailed");
                }
            };
            playback.Children.Add(transport);
            playing.Visibility = Visibility.Visible;
        }
        catch (Exception error) when (Unavailable(error)) { SettingsStore.Log(error); }
        finally { refreshingMedia = false; }
    }

    private static bool CanChangePlayback(MediaSnapshot item) => item.CanToggle || (item.Playing ? item.CanPause : item.CanPlay);

    private static Card Section(string label, UIElement elements)
    {
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
        body.Children.Add(elements);
        return new Card { Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 8), Child = body };
    }

    private static ModuleSlider Slider(Icon icon, string label)
    {
        var slider = new ModuleSlider { Icon = IconRegistry.Create(icon), IsEnabled = false };
        AutomationProperties.SetName(slider, label);
        return slider;
    }

    internal static bool Unavailable(Exception error) =>
        error is ExternalException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException or
            System.Management.ManagementException;

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (closed || running) return;
        running = true;
        connectivity.Resume();
        brightness.Resume();
        awakeWatch = keepAwake?.Invoke();
        if (awakeWatch is not null) awakeWatch.StateChanged += Refresh;
        ThemeEnvironment.Changed += Refresh;
        SystemEvents.DisplaySettingsChanged += DisplaysChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        NetworkInformation.NetworkStatusChanged += NetworkChanged;
        Refresh();
        RefreshDevices();
        audioWatch = AudioModel.Watch(_ => RefreshAudio());
        RefreshAudio();
        _ = media.WatchAsync(() => Root.Dispatcher.InvokeAsync(() => _ = RefreshPlayback()), () => running);
        // External hotspot and monitor brightness changes do not always produce a notification.
        deviceRefresh = UiScheduler.Current.Every(Root.Dispatcher, TimeSpan.FromSeconds(10), RefreshDevices);
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => StopRefresh();
    private void DisplaysChanged(object? sender, EventArgs args) => QueueRefresh(() => _ = brightness.Refresh());
    private void PowerChanged(object sender, PowerModeChangedEventArgs args)
    {
        if (args.Mode == PowerModes.Resume) QueueRefresh(RefreshDevices);
        else if (args.Mode == PowerModes.StatusChange) QueueRefresh(power.Refresh);
    }
    private void NetworkChanged(object sender) => QueueRefresh(connectivity.Refresh);
    private void QueueRefresh(Action action) => Root.Dispatcher.InvokeAsync(() =>
    {
        if (running) action();
    }, DispatcherPriority.Background);

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (!refreshingAudio) ChangeAudio((float)(args.NewValue / 100), null);
    }

    private void StopRefresh()
    {
        if (!running) return;
        running = false;
        if (awakeWatch is not null) awakeWatch.StateChanged -= Refresh;
        awakeWatch = null;
        ThemeEnvironment.Changed -= Refresh;
        SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        NetworkInformation.NetworkStatusChanged -= NetworkChanged;
        audioWatch?.Dispose();
        audioWatch = null;
        media.StopWatching();
        deviceRefresh?.Dispose();
        deviceRefresh = null;
        connectivity.Pause();
        brightness.Pause();
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        StopRefresh();
        Root.Loaded -= OnLoaded;
        Root.Unloaded -= OnUnloaded;
        volume.ValueChanged -= OnVolumeChanged;
        connectivity.Dispose();
        brightness.Dispose();
        audio?.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SendNotifyMessage(IntPtr window, int message, IntPtr wParam, string setting);
}
