using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Menus;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using ThemeEnvironment = Dako.Theme.Environment;

namespace Dako.ControlCenter;

internal sealed class ControlCenterView : IDisposable
{
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer deviceRefresh = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly IslandMedia media = new();
    private readonly Action<string> open;
    private readonly Func<KeepAwakeFeature?>? keepAwake;
    private readonly Func<CaptureFeature?>? capture;
    private readonly ConnectivityView connectivity;
    private readonly ModuleTile dark;
    private readonly Button awake;
    private readonly BrightnessView brightness;
    private readonly ModuleSlider volume = Slider(Icon.Sound, "Output volume");
    private readonly Button mute;
    private readonly PopUpButton output = new() { Label = "Output" };
    private readonly PopUpButton input = new() { Label = "Input" };
    private readonly TextBlock soundStatus = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel playback = new() { Orientation = Orientation.Horizontal };
    private readonly Card playing;
    private readonly AudioService? audio;
    private AudioEndpoint? endpoint;
    private string? audioError;
    private bool outputReadFailed;
    private bool inputReadFailed;
    private MediaSnapshot? track;
    private bool refreshingAudio;
    private bool refreshingMedia;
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
        dark = new(Icon.Moon, "Dark Mode", "Appearance", ToggleDark);
        var appearance = new StackPanel();
        appearance.Children.Add(new ModuleTile(Icon.Focus, "Focus", "Settings", () => open("ms-settings:quietmomentshome")));
        appearance.Children.Add(dark);
        appearance.Children.Add(new ModuleTile(Icon.Brightness, "Night Light", "Settings", () => open("ms-settings:nightlight")));
        var top = new Grid();
        top.ColumnDefinitions.Add(new() { Width = new GridLength(3, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star) });
        top.Children.Add(new Card { Child = connectivity.Panel, Padding = new Thickness(4), Margin = new Thickness(0, 0, 4, 8) });
        var appearanceCard = new Card { Child = appearance, Padding = new Thickness(4), Margin = new Thickness(4, 0, 0, 8) };
        Grid.SetColumn(appearanceCard, 1);
        top.Children.Add(appearanceCard);

        var modules = new StackPanel();
        modules.Children.Add(top);
        modules.Children.Add(Section("Display", brightness.Panel));

        var sound = new StackPanel();
        var volumeRow = new DockPanel();
        mute = UtilityUi.Button("Mute", () => ChangeAudio(null, endpoint?.Muted != true));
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
        AutomationProperties.SetName(output, "Output device");
        AutomationProperties.SetName(input, "Input device");
        output.SetMenu(() => EndpointMenu(DataFlow.Render));
        input.SetMenu(() => EndpointMenu(DataFlow.Capture));
        var expander = new Expander { Header = "Sound devices", Content = endpoints, Margin = new Thickness(0, 3, 0, 0) };
        expander.SetResourceReference(Control.ForegroundProperty, "Label.Primary");
        sound.Children.Add(expander);
        volume.ValueChanged += (_, _) => { if (!refreshingAudio) ChangeAudio((float)(volume.Value / 100), null); };
        modules.Children.Add(Section("Sound", sound));

        playing = Section("Now Playing", playback);
        playing.Visibility = Visibility.Collapsed;
        modules.Children.Add(playing);
        var shortcuts = new UniformGrid { Columns = 2 };
        awake = UtilityUi.Button("Keep Awake", () => this.keepAwake?.Invoke()?.Toggle());
        shortcuts.Children.Add(awake);
        shortcuts.Children.Add(UtilityUi.Button("Power Mode", () => open("ms-settings:powersleep")));
        shortcuts.Children.Add(UtilityUi.Button("Capture", () =>
        {
            if (this.capture?.Invoke() is not { } feature) { open("ms-screenclip:"); return; }
            shortcuts.Dispatcher.BeginInvoke(() => feature.Open());
            Window.GetWindow(shortcuts)?.Close();
        }));
        shortcuts.Children.Add(UtilityUi.Button("Cast", () => open("ms-settings-connectabledevices:devicediscovery")));
        modules.Children.Add(new Card { Child = shortcuts, Padding = new Thickness(4) });
        modules.Children.Add(UtilityUi.Button("Sound Settings…", () => open("ms-settings:sound")));
        modules.Children.Add(UtilityUi.Button("Airplane mode", () => open("ms-settings:network-airplanemode")));
        Root = new GlassSurface { Padding = new Thickness(12), Child = new ScrollViewer { Content = modules,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        UtilityUi.ApplyTheme(Root.Resources);
        Root.Loaded += (_, _) =>
        {
            Refresh();
            RefreshDevices();
            refresh.Start();
            deviceRefresh.Start();
        };
        refresh.Tick += (_, _) => Refresh();
        deviceRefresh.Tick += (_, _) => RefreshDevices();
        // TODO(ui): Add inline expansion for connectivity and display modules.
    }

    internal GlassSurface Root { get; }

    private void RefreshDevices()
    {
        if (closed) return;
        connectivity.Refresh();
        _ = brightness.Refresh();
    }

    private void Refresh()
    {
        if (closed) return;
        dark.Update(ThemeEnvironment.IsDark ? "On" : "Off", ThemeEnvironment.IsDark);
        var feature = keepAwake?.Invoke();
        awake.IsEnabled = feature is not null;
        awake.Content = feature?.IsActive == true ? "Keep Awake · On" : "Keep Awake";
        RefreshAudio();
        _ = RefreshPlayback();
    }

    private void RefreshAudio()
    {
        refreshingAudio = true;
        try
        {
            endpoint = ReadAudioDevice(DataFlow.Render, output, "output", ref outputReadFailed);
            ReadAudioDevice(DataFlow.Capture, input, "input", ref inputReadFailed);
            volume.IsEnabled = mute.IsEnabled = endpoint is not null;
            if (endpoint is { } selected)
            {
                if (!volume.IsMouseCaptureWithin)
                    volume.Value = selected.Volume * 100;
                mute.Content = selected.Muted ? "Unmute" : "Mute";
            }
            else
                mute.Content = "Mute";
            UpdateSoundStatus();
        }
        finally { refreshingAudio = false; }
    }

    private AudioEndpoint? ReadAudioDevice(DataFlow flow, PopUpButton button, string kind, ref bool readFailed)
    {
        if (audio is null)
        {
            SetDeviceLabel(button, $"Audio {kind} unavailable");
            return null;
        }
        try
        {
            string? id = audio.Default(flow);
            var endpoints = audio.Endpoints(flow);
            var active = endpoints.FirstOrDefault(item => AudioService.SameEndpoint(item.Id, id));
            SetDeviceLabel(button, active?.Name ?? (endpoints.Length == 0 ? $"No active {kind} devices" : $"Choose an {kind} device"));
            readFailed = false;
            return active;
        }
        catch (Exception error) when (Unavailable(error))
        {
            if (!readFailed) SettingsStore.Log(error);
            readFailed = true;
            SetDeviceLabel(button, $"Audio {kind} unavailable");
            return null;
        }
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
        string kind = flow == DataFlow.Render ? "output" : "input";
        var settings = new MenuEntry("Open Sound Settings…", Invoke: () => open("ms-settings:sound"));
        if (audio is null) return [new($"Audio {kind} unavailable", MenuKind.Header), settings];
        try
        {
            string? active = audio.Default(flow);
            var devices = audio.Endpoints(flow);
            if (devices.Length == 0) return [new($"No active {kind} devices", MenuKind.Header), settings];
            return
            [
                .. devices.Select(item => new MenuEntry(item.Name, MenuKind.Radio,
                    Checked: AudioService.SameEndpoint(item.Id, active), Invoke: () => SwitchAudio(item.Id, flow, kind))),
                MenuEntry.Separator, settings
            ];
        }
        catch (Exception error) when (Unavailable(error))
        {
            SettingsStore.Log(error);
            return [new($"Could not read audio {kind} devices", MenuKind.Header), settings];
        }
    }

    private void SwitchAudio(string id, DataFlow flow, string kind)
    {
        if (closed || audio is null) return;
        try
        {
            audio.Switch(id, flow);
            audioError = null;
        }
        catch (Exception error) when (Unavailable(error))
        {
            SettingsStore.Log(error);
            audioError = $"Could not switch the {kind} device.";
        }
        RefreshAudio();
    }

    private void ChangeAudio(float? value, bool? muted)
    {
        if (closed || audio is null || endpoint is not { } selected) return;
        try
        {
            if (!AudioService.SameEndpoint(selected.Id, audio.Default(DataFlow.Render)))
            {
                audioError = "The output device changed. Try again.";
                RefreshAudio();
                return;
            }
            audio.SetEndpoint(selected.Id, value, muted);
            audioError = null;
        }
        catch (Exception error) when (Unavailable(error))
        {
            SettingsStore.Log(error);
            audioError = "Could not change the output volume or mute state.";
        }
        if (muted.HasValue) RefreshAudio();
        else UpdateSoundStatus();
    }

    private void UpdateSoundStatus()
    {
        var message = audioError ?? (endpoint is null ? "No output device is available." : "");
        soundStatus.Text = message;
        soundStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(volume, message);
    }

    private void ToggleDark()
    {
        if (ThemeEnvironment.HighContrast) { open("ms-settings:colors"); return; }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            int light = ThemeEnvironment.IsDark ? 1 : 0;
            key.SetValue("AppsUseLightTheme", light, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", light, RegistryValueKind.DWord);
            SendNotifyMessage(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ImmersiveColorSet");
        }
        catch (Exception error) when (Unavailable(error)) { SettingsStore.Log(error); open("ms-settings:colors"); }
    }

    private async Task RefreshPlayback()
    {
        if (refreshingMedia) return;
        refreshingMedia = true;
        try
        {
            var next = await media.ReadAsync(track?.Session, track?.Artwork, track?.Title, track?.Artist);
            if (closed) return;
            if (next is null)
            {
                track = null;
                playing.Visibility = Visibility.Collapsed;
                return;
            }
            if (track?.Title == next.Title && track.Artwork == next.Artwork &&
                track.Playing == next.Playing && track.CanToggle == next.CanToggle) return;
            track = next;
            playback.Children.Clear();
            if (next.Artwork is not null)
                playback.Children.Add(new Image { Source = next.Artwork, Width = 40, Height = 40, Margin = new Thickness(0, 0, 6, 0) });
            playback.Children.Add(new TextBlock { Text = next.Title, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center });
            playback.Children.Add(UtilityUi.Button(next.Playing ? "Pause" : "Play", async () =>
            {
                try { await next.Session.TryTogglePlayPauseAsync(); }
                catch (Exception error) when (Unavailable(error)) { SettingsStore.Log(error); }
            }));
            playing.Visibility = Visibility.Visible;
        }
        finally { refreshingMedia = false; }
    }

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

    public void Dispose()
    {
        closed = true;
        refresh.Stop();
        deviceRefresh.Stop();
        connectivity.Dispose();
        brightness.Dispose();
        audio?.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SendNotifyMessage(IntPtr window, int message, IntPtr wParam, string setting);
}
