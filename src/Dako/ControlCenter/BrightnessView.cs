using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dako.Controls;
using Dako.Icons;
using static Dako.ShellStrings;

namespace Dako.ControlCenter;

internal sealed class BrightnessView : IDisposable
{
    private readonly string displayDevice;
    private readonly DispatcherTimer update = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly ModuleSlider slider = new() { Icon = IconRegistry.Create(Icon.Brightness), IsEnabled = false };
    private readonly TextBlock detail = new() { Text = Text("ControlCenterCheckingBrightness"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis };
    private BrightnessTarget? target;
    private string? rejectedTarget;
    private bool writing;
    private bool reading;
    private bool updatingValue;
    private bool readFailed;
    private bool paused;
    private bool closed;

    internal BrightnessView(string displayDevice, Action<string> open)
    {
        this.displayDevice = displayDevice;
        Panel.Children.Add(slider);
        Panel.Children.Add(detail);
        Panel.Children.Add(UtilityUi.Button(Text("ControlCenterDisplaySettings"), () => open("ms-settings:display")));
        AutomationProperties.SetName(slider, Text("ControlCenterDisplayBrightness"));
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        slider.ValueChanged += OnValueChanged;
        update.Tick += OnTick;
    }

    internal StackPanel Panel { get; } = new();

    internal async Task Refresh()
    {
        if (closed || paused || reading || writing || update.IsEnabled || slider.IsMouseCaptureWithin) return;
        reading = true;
        try
        {
            var targets = await Task.Run(DisplayBrightness.Read);
            if (closed || paused || update.IsEnabled || slider.IsMouseCaptureWithin) return;
            readFailed = false;
            var activeDisplay = targets.FirstOrDefault(item => item.Screen?.DeviceName == displayDevice);
            var builtIn = targets.Where(item => item.Screen is null).Take(2).ToArray();
            var available = activeDisplay ?? (builtIn.Length == 1 ? builtIn[0] : null);
            if (available is null)
            {
                SetAvailability(null, Text("ControlCenterBrightnessUnavailable"));
                return;
            }
            SetAvailability(available, available.Id == rejectedTarget
                ? Text("ControlCenterBrightnessFailed") : FormatLevel(available, available.Level));
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            if (!readFailed) SettingsStore.Log(error);
            readFailed = true;
            if (!closed && !paused && !update.IsEnabled)
                SetAvailability(null, Text("ControlCenterBrightnessUnavailable"));
        }
        finally { reading = false; }
    }

    private async Task Apply()
    {
        if (closed || paused || reading || writing) return;
        update.Stop();
        if (target is not { } selected) return;
        int level = (int)Math.Round(slider.Value);
        writing = true;
        try
        {
            await Task.Run(() => DisplayBrightness.Set(selected, level));
            rejectedTarget = null;
            if (!closed && !paused)
                SetDetail(FormatLevel(selected, level));
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            SettingsStore.Log(error);
            if (!closed && !paused)
            {
                update.Stop();
                rejectedTarget = selected.Id;
                SetAvailability(null, Text("ControlCenterBrightnessFailed"));
            }
        }
        finally { writing = false; }
    }

    private void SetAvailability(BrightnessTarget? value, string message)
    {
        target = value;
        slider.IsEnabled = value is not null;
        if (value is not null)
        {
            updatingValue = true;
            try { slider.Value = value.Level; }
            finally { updatingValue = false; }
        }
        SetDetail(message);
    }

    private void SetDetail(string message)
    {
        detail.Text = message;
        detail.ToolTip = message;
        AutomationProperties.SetHelpText(slider, message);
    }

    private static string FormatLevel(BrightnessTarget display, int level) =>
        string.Format(Text("ControlCenterBrightnessLevel"), display.Screen is null ? Text("ControlCenterBuiltInDisplay") : display.Label, level);

    private void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (closed || paused || updatingValue || target is null) return;
        update.Stop();
        update.Start();
    }

    private async void OnTick(object? sender, EventArgs args) => await Apply();

    internal void Resume() => paused = false;

    internal void Pause()
    {
        paused = true;
        update.Stop();
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        Pause();
        slider.ValueChanged -= OnValueChanged;
        update.Tick -= OnTick;
        target = null;
    }
}
