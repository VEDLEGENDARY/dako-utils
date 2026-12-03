using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandBrightnessControls : Grid
{
    private readonly Func<AppSettings> settings;
    private readonly Action<AppSettings> save;
    private readonly Func<Task<IReadOnlyList<BrightnessTarget>>> read;
    private readonly Func<BrightnessTarget, int, Task> write;
    private IDisposable? refreshJob;
    private readonly Grid setup = new();
    private readonly Grid controls = new();
    private readonly TextBlock name;
    private readonly TextBlock settingsLabel;
    private readonly Button settingsButton;
    private readonly Slider level;
    private readonly TextBlock unavailable;
    private readonly Button picker;
    private IReadOnlyList<BrightnessTarget> targets = [];
    private BrightnessTarget? selected;
    private (BrightnessTarget Target, int Level)? pending;
    private bool updating;
    private bool reading;
    private bool writing;
    private string? writeError;
    private int generation;
    internal event Action<bool>? MenuOpenChanged;

    internal IslandBrightnessControls(Func<AppSettings> settings, Action<AppSettings> save, Action openSettings,
        Func<Task<IReadOnlyList<BrightnessTarget>>>? read = null, Func<BrightnessTarget, int, Task>? write = null)
    {
        this.settings = settings;
        this.save = save;
        this.read = read ?? (() => Task.Run(DisplayBrightness.Read));
        this.write = write ?? ((target, value) => Task.Run(() => DisplayBrightness.Set(target, value)));
        Height = 28;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        ColumnDefinitions.Add(new ColumnDefinition());
        var sun = IslandControlTile.Icon("brightness", Dako.ThemeInk.Island);
        sun.Width = sun.Height = 12;
        sun.HorizontalAlignment = HorizontalAlignment.Left;
        sun.Margin = new Thickness(3, 0, 0, 0);
        Children.Add(sun);
        name = new TextBlock { Text = Text("IslandBrightness"), FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = Dako.ThemeInk.Island, VerticalAlignment = VerticalAlignment.Center };
        setup.Children.Add(name);
        settingsLabel = new TextBlock { Text = Text("Settings"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        settingsButton = new Button { Content = settingsLabel, Height = 28, Style = OverlayHost.ShellStyle("IslandMusicTitleButton"),
            Foreground = Dako.ThemeInk.Brush("Island.LabelSecondary"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(settingsButton, Text("IslandBrightness") + " · " + Text("Settings"));
        settingsButton.Click += (_, _) => openSettings();
        setup.Children.Add(settingsButton);
        Grid.SetColumn(setup, 1);
        Children.Add(setup);
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        level = new Dako.Controls.ModuleSlider { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, Height = 24,
            VerticalAlignment = VerticalAlignment.Center, Foreground = Dako.ThemeInk.Island };
        AutomationProperties.SetName(level, Text("IslandBrightness"));
        level.ValueChanged += (_, args) =>
        {
            if (updating || selected is null) return;
            writeError = null;
            generation++;
            selected = selected with { Level = (int)Math.Round(args.NewValue) };
            pending = (selected, selected.Level);
            _ = FlushAsync();
        };
        controls.Children.Add(level);
        unavailable = new TextBlock { Text = Text("IslandBrightnessNoDisplays"), FontSize = 10,
            Foreground = Dako.ThemeInk.Brush("Island.LabelSecondary"), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(unavailable);
        picker = new Button { Width = 16, Height = 24, Margin = new Thickness(6, 0, 0, 0),
            Content = new System.Windows.Shapes.Path { Data = Dako.Icons.IconRegistry.BrightnessChevronMark, Stroke = Dako.ThemeInk.Island,
                StrokeThickness = 1, Width = 9, Height = 9, Stretch = Stretch.Uniform },
            Style = OverlayHost.ShellStyle("IslandIconButton") };
        AutomationProperties.SetName(picker, Text("IslandBrightnessDisplay"));
        picker.Click += (_, _) => OpenPicker();
        Grid.SetColumn(picker, 1);
        controls.Children.Add(picker);
        Grid.SetColumn(controls, 1);
        Children.Add(controls);
        SizeChanged += (_, _) => FitSetup();
        Loaded += (_, _) => SyncRefresh();
        IsVisibleChanged += (_, _) => SyncRefresh();
        Unloaded += (_, _) => Stop();
        Render();
    }

    private void Stop()
    {
        if (refreshJob is not null)
        {
            SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            refreshJob.Dispose();
            refreshJob = null;
        }
        generation++;
        pending = null;
        if (picker.ContextMenu is { } menu) menu.IsOpen = false;
    }

    internal void SyncRefresh()
    {
        if (!IsLoaded || !IsVisible || !settings().IslandBrightnessEnabled)
        {
            Stop();
            Render();
            return;
        }
        if (refreshJob is null)
        {
            refreshJob = UiScheduler.Current.EveryAsync(Dispatcher, TimeSpan.FromSeconds(5), RefreshAsync);
            SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
        }
        _ = RefreshAsync();
    }

    private void DisplaySettingsChanged(object? sender, EventArgs args) =>
        Dispatcher.InvokeAsync(() => _ = RefreshAsync(), DispatcherPriority.Background);

    private async Task RefreshAsync()
    {
        Render();
        if (!IsLoaded || !IsVisible || !settings().IslandBrightnessEnabled || reading || writing || level.IsMouseCaptureWithin) return;
        int revision = generation;
        reading = true;
        try
        {
            var result = await read();
            if (revision != generation || !IsLoaded || !IsVisible) return;
            targets = result;
            selected = DisplaysFeature.SelectBrightnessTarget(targets, settings().PreferredBrightnessDisplay);
            Render();
        }
        catch (Exception error)
        {
            if (revision != generation) return;
            SettingsStore.Log(error);
            targets = [];
            selected = null;
            Render();
            ToolTip = Text("IslandBrightnessFailed");
        }
        finally
        {
            reading = false;
            if (revision != generation && IsLoaded && IsVisible) await RefreshAsync();
        }
    }

    private async Task FlushAsync()
    {
        if (writing) return;
        writing = true;
        try
        {
            while (pending is { } request && IsLoaded && IsVisible && settings().IslandBrightnessEnabled)
            {
                pending = null;
                try
                {
                    await write(request.Target, request.Level);
                    if (IsLoaded && IsVisible) LevelHud.Show(LevelKind.Brightness, request.Level);
                }
                catch (Exception error)
                {
                    SettingsStore.Log(error);
                    if (pending is null && IsLoaded && IsVisible && settings().IslandBrightnessEnabled &&
                        selected?.Id == request.Target.Id)
                        writeError = Text("IslandBrightnessFailed");
                }
            }
        }
        finally { writing = false; if (IsLoaded && IsVisible) await RefreshAsync(); }
    }

    private void Render()
    {
        bool enabled = settings().IslandBrightnessEnabled;
        setup.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        controls.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        level.Visibility = selected is null ? Visibility.Collapsed : Visibility.Visible;
        unavailable.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
        picker.Visibility = targets.Count > 1 && selected is not null ? Visibility.Visible : Visibility.Collapsed;
        level.IsEnabled = selected is not null;
        if (!level.IsMouseCaptureWithin)
        {
            updating = true;
            try { level.Value = selected?.Level ?? 0; }
            finally { updating = false; }
        }
        ToolTip = writeError ?? selected?.Label ?? Text("IslandBrightnessNoDisplays");
        AutomationProperties.SetHelpText(picker, selected?.Label ?? Text("IslandBrightnessNoDisplays"));
        FitSetup();
    }

    private void FitSetup()
    {
        double WidthOf(TextBlock text) => new FormattedText(text.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Dako.ThemeInk.Island,
            VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
        // The wide source row has three 8-point gaps and a four-point spacer.
        // Measure strings directly: a collapsed TextBlock reports zero desired size.
        bool wide = 18 + 8 + WidthOf(name) + 8 + 4 + 8 + WidthOf(settingsLabel) <= ActualWidth;
        ColumnDefinitions[0].Width = new GridLength(wide && !settings().IslandBrightnessEnabled ? 26 : 24);
        double room = Math.Max(1, ActualWidth - (wide ? 26 : 24));
        name.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        settingsButton.HorizontalAlignment = wide ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        settingsButton.MaxWidth = room;
    }

    private void OpenPicker()
    {
        var menu = new SurfaceContextMenu { PlacementTarget = picker };
        foreach (var target in targets)
        {
            var item = new MenuItem { Header = target.Label, IsCheckable = true, IsChecked = target.Id == selected?.Id };
            item.Click += (_, _) => { selected = target; writeError = null; save(settings() with { PreferredBrightnessDisplay = target.Id }); Render(); };
            menu.Items.Add(item);
        }
        menu.Opened += (_, _) => MenuOpenChanged?.Invoke(true);
        menu.Closed += (_, _) => MenuOpenChanged?.Invoke(false);
        picker.ContextMenu = menu;
        menu.IsOpen = true;
    }
}
