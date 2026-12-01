using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using static Dako.ShellStrings;

namespace Dako;

// The source's 28-point audio band; only the loaded view owns a Core Audio enumerator.
internal sealed class IslandVolumeControls : Grid
{
    private readonly Button mute;
    private readonly Slider level;
    private readonly Button picker;
    private IDisposable? audioWatch;
    private readonly Func<(AudioEndpoint[] Outputs, string? Default)> read;
    private readonly Action<string, float?, bool?> set;
    private readonly Action<string> select;
    private readonly Action? mixer;
    private AudioService? audio;
    private AudioEndpoint? current;
    private bool refreshing;
    private bool failed;
    internal event Action<bool>? MenuOpenChanged;

    internal IslandVolumeControls(Action? mixer = null,
        Func<(AudioEndpoint[], string?)>? read = null,
        Action<string, float?, bool?>? set = null, Action<string>? select = null)
    {
        this.mixer = mixer;
        this.read = read ?? (() =>
        {
            var current = AudioModel.Current;
            return (current?.Outputs ?? [], current?.DefaultOutput);
        });
        this.set = set ?? ((id, volume, muted) => (audio ??= new AudioService()).SetEndpoint(id, volume, muted));
        this.select = select ?? (id => (audio ??= new AudioService()).Switch(id, DataFlow.Render));
        Height = 28;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        mute = new Button { Width = 18, Height = 18, Style = OverlayHost.ShellStyle("IslandIconButton"),
            Foreground = Brushes.White };
        mute.Click += (_, _) =>
        {
            Refresh();
            if (current is { } endpoint)
                Apply(() => this.set(endpoint.Id, null, !endpoint.Muted));
        };
        Children.Add(mute);
        level = new Slider { Minimum = 0, Maximum = 1, SmallChange = .01, LargeChange = .05,
            Height = 24, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.White, Style = OverlayHost.ShellStyle("IslandLevelSlider") };
        AutomationProperties.SetName(level, Text("IslandOutputVolume"));
        level.ValueChanged += (_, args) =>
        {
            if (!refreshing && current is { } endpoint)
                Apply(() => this.set(endpoint.Id, (float)args.NewValue, args.NewValue > 0 ? false : null), refresh: false);
        };
        SetColumn(level, 1);
        Children.Add(level);
        picker = new Button { Width = 16, Height = 24, Style = OverlayHost.ShellStyle("IslandIconButton"),
            Content = Icon("chevron", Brushes.White, 9) };
        picker.Click += (_, _) => OpenPicker();
        SetColumn(picker, 2);
        Children.Add(picker);
        void Watch()
        {
            if (IsLoaded && IsVisible)
            {
                if (read is null) audioWatch ??= AudioModel.Watch(_ => Refresh());
                Refresh();
            }
            else
            {
                audioWatch?.Dispose();
                audioWatch = null;
            }
        }
        Loaded += (_, _) => Watch();
        IsVisibleChanged += (_, _) => Watch();
        level.LostMouseCapture += (_, _) => Refresh();
        Unloaded += (_, _) =>
        {
            audioWatch?.Dispose();
            audioWatch = null;
            if (picker.ContextMenu is { } menu) menu.IsOpen = false;
            audio?.Dispose();
            audio = null;
        };
    }

    internal void Refresh()
    {
        if (level.IsMouseCaptureWithin) return;
        refreshing = true;
        try
        {
            var snapshot = read();
            current = snapshot.Outputs.FirstOrDefault(item => AudioService.SameEndpoint(item.Id, snapshot.Default));
            failed = false;
            level.Value = current is { Muted: false } endpoint ? endpoint.Volume : 0;
        }
        catch (Exception error) when (IsAudioError(error))
        {
            if (!failed) SettingsStore.Log(error);
            failed = true;
            current = null;
            level.Value = 0;
        }
        finally
        {
            refreshing = false;
            mute.IsEnabled = level.IsEnabled = current is not null;
            var ink = current?.Muted == true ? Brushes.IndianRed : Brushes.White;
            mute.Content = Icon(current?.Muted == true ? "muted" : "speaker", ink, 12);
            var muteLabel = Text(current?.Muted == true ? "IslandUnmuteOutput" : "IslandMuteOutput");
            mute.ToolTip = muteLabel;
            AutomationProperties.SetName(mute, muteLabel);
            var outputLabel = current?.Name ?? Text(failed ? "IslandAudioFailed" : "IslandNoAudioOutput");
            picker.ToolTip = outputLabel;
            AutomationProperties.SetName(picker, Text("IslandSoundOutput") + ": " + outputLabel);
            level.ToolTip = current is null ? outputLabel : $"{Math.Round(level.Value * 100)}%";
        }
    }

    private void OpenPicker()
    {
        Refresh();
        var menu = new SurfaceContextMenu { PlacementTarget = picker };
        try
        {
            foreach (var endpoint in read().Outputs)
            {
                var item = new MenuItem { Header = endpoint.Name, IsCheckable = true,
                    IsChecked = AudioService.SameEndpoint(endpoint.Id, current?.Id) };
                item.Click += (_, _) => Apply(() => select(endpoint.Id));
                menu.Items.Add(item);
            }
        }
        catch (Exception error) when (IsAudioError(error)) { SettingsStore.Log(error); }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = Text(failed ? "IslandAudioFailed" : "IslandNoAudioOutput"), IsEnabled = false });
        if (mixer is not null)
        {
            menu.Items.Add(new Separator());
            var item = new MenuItem { Header = Text("IslandMixer") };
            item.Click += (_, _) => mixer();
            menu.Items.Add(item);
        }
        picker.ContextMenu = menu;
        menu.Opened += (_, _) => MenuOpenChanged?.Invoke(true);
        menu.Closed += (_, _) => MenuOpenChanged?.Invoke(false);
        menu.IsOpen = true;
    }

    private void Apply(Action action, bool refresh = true)
    {
        try { action(); }
        catch (Exception error) when (IsAudioError(error))
        {
            SettingsStore.Log(error);
            Refresh();
            level.ToolTip = picker.ToolTip = Text("IslandAudioFailed");
            return;
        }
        if (refresh) Refresh();
    }

    private static bool IsAudioError(Exception error) => error is COMException or UnauthorizedAccessException or InvalidOperationException;

    private static Image Icon(string name, Brush ink, double size)
    {
        var drawing = new DrawingGroup();
        var pen = new Pen(ink, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (name == "chevron")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,4 L 6,9 11,4")));
        else
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 1,4 L 3,4 6,1 6,11 3,8 1,8 Z")));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(name == "muted"
                ? "M 8,4 L 11,8 M 11,4 L 8,8"
                : "M 8,3 Q 11,6 8,9 M 10,1 Q 15,6 10,11")));
        }
        // Stable view box keeps different speaker states from shifting their optical center.
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 14, 12))));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = size, Height = size, IsHitTestVisible = false };
    }
}
