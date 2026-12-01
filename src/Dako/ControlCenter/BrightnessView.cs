using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Icons;
using static Dako.ShellStrings;

namespace Dako.ControlCenter;

internal sealed class BrightnessView : IDisposable
{
    private readonly string displayDevice;
    private readonly Func<IReadOnlyList<BrightnessTarget>> read;
    private readonly Action<BrightnessTarget, int> write;
    private IDisposable? update;
    private readonly ModuleSlider slider = new() { Icon = IconRegistry.Create(Icon.Brightness), IsEnabled = false };
    private readonly TextBlock detail = new() { Text = Text("ControlCenterCheckingBrightness"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis };
    private BrightnessTarget? target;
    private string? rejectedTarget;
    private bool writing;
    private bool reading;
    private bool pendingApply;
    private bool updatingValue;
    private bool readFailed;
    private bool paused;
    private bool closed;

    internal BrightnessView(string displayDevice, Action<string> open,
        Func<IReadOnlyList<BrightnessTarget>>? read = null, Action<BrightnessTarget, int>? write = null)
    {
        this.displayDevice = displayDevice;
        this.read = read ?? DisplayBrightness.Read;
        this.write = write ?? DisplayBrightness.Set;
        Panel.Children.Add(slider);
        Panel.Children.Add(detail);
        Panel.Children.Add(UtilityUi.Button(Text("ControlCenterDisplaySettings"), () => open("ms-settings:display")));
        AutomationProperties.SetName(slider, Text("ControlCenterDisplayBrightness"));
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        slider.ValueChanged += OnValueChanged;
    }

    internal StackPanel Panel { get; } = new();

    internal async Task Refresh()
    {
        if (closed || paused || reading || writing || pendingApply || slider.IsMouseCaptureWithin) return;
        reading = true;
        try
        {
            var targets = await Task.Run(read);
            if (closed || paused || pendingApply || slider.IsMouseCaptureWithin) return;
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
            if (!closed && !paused && !pendingApply)
                SetAvailability(null, Text("ControlCenterBrightnessUnavailable"));
        }
        finally
        {
            reading = false;
            ApplyWhenReady();
        }
    }

    private async Task Apply()
    {
        pendingApply = false;
        if (target is not { } selected) return;
        int level = (int)Math.Round(slider.Value);
        writing = true;
        try
        {
            await Task.Run(() => write(selected, level));
            rejectedTarget = null;
            if (!closed && !paused && !pendingApply)
                SetDetail(FormatLevel(selected, level));
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            SettingsStore.Log(error);
            if (!closed && !paused && !pendingApply)
            {
                rejectedTarget = selected.Id;
                SetAvailability(null, Text("ControlCenterBrightnessFailed"));
            }
        }
        finally
        {
            writing = false;
            ApplyWhenReady();
        }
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
        pendingApply = true;
        update?.Dispose();
        update = UiScheduler.Current.At(Panel.Dispatcher, DateTimeOffset.UtcNow.AddMilliseconds(140), () =>
        {
            update = null;
            ApplyWhenReady();
        });
    }

    private void ApplyWhenReady()
    {
        if (!closed && !paused && !reading && !writing && pendingApply && update is null)
            _ = Apply();
    }

    internal void Resume() => paused = false;

    internal void Pause()
    {
        paused = true;
        pendingApply = false;
        update?.Dispose();
        update = null;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        Pause();
        slider.ValueChanged -= OnValueChanged;
        target = null;
    }
}
