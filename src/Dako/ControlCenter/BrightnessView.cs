using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dako.Controls;
using Dako.Icons;

namespace Dako.ControlCenter;

internal sealed class BrightnessView : IDisposable
{
    private readonly string displayDevice;
    private readonly DispatcherTimer update = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly ModuleSlider slider = new() { Icon = IconRegistry.Create(Icon.Brightness), IsEnabled = false };
    private readonly TextBlock detail = new() { Text = "Checking brightness…", FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
        TextTrimming = TextTrimming.CharacterEllipsis };
    private BrightnessTarget? target;
    private string? rejectedTarget;
    private bool writing;
    private bool reading;
    private bool updatingValue;
    private bool readFailed;
    private bool closed;

    internal BrightnessView(string displayDevice, Action<string> open)
    {
        this.displayDevice = displayDevice;
        Panel.Children.Add(slider);
        Panel.Children.Add(detail);
        Panel.Children.Add(UtilityUi.Button("Display settings", () => open("ms-settings:display")));
        AutomationProperties.SetName(slider, "Display brightness");
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        slider.ValueChanged += (_, _) =>
        {
            if (closed || updatingValue || target is null) return;
            update.Stop();
            update.Start();
        };
        update.Tick += async (_, _) => await Apply();
    }

    internal StackPanel Panel { get; } = new();

    internal async Task Refresh()
    {
        if (closed || reading || writing || update.IsEnabled || slider.IsMouseCaptureWithin) return;
        reading = true;
        try
        {
            var targets = await Task.Run(DisplayBrightness.Read);
            if (closed || update.IsEnabled || slider.IsMouseCaptureWithin) return;
            readFailed = false;
            var activeDisplay = targets.FirstOrDefault(item => item.Screen?.DeviceName == displayDevice);
            var builtIn = targets.Where(item => item.Screen is null).Take(2).ToArray();
            var available = activeDisplay ?? (builtIn.Length == 1 ? builtIn[0] : null);
            if (available is null)
            {
                SetAvailability(null, "Brightness unavailable for this display.");
                return;
            }
            if (available.Id == rejectedTarget)
            {
                SetAvailability(null, "Brightness could not be changed. Open Display settings.");
                return;
            }
            SetAvailability(available, $"{available.Label} · {available.Level}%");
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            if (!readFailed) SettingsStore.Log(error);
            readFailed = true;
            if (!closed && !update.IsEnabled)
                SetAvailability(null, "Brightness unavailable for this display.");
        }
        finally { reading = false; }
    }

    private async Task Apply()
    {
        if (closed || reading || writing) return;
        update.Stop();
        if (target is not { } selected) return;
        int level = (int)Math.Round(slider.Value);
        writing = true;
        try
        {
            await Task.Run(() => DisplayBrightness.Set(selected, level));
            if (!closed)
                SetDetail($"{selected.Label} · {level}%");
        }
        catch (Exception error) when (ControlCenterView.Unavailable(error))
        {
            SettingsStore.Log(error);
            if (!closed)
            {
                update.Stop();
                rejectedTarget = selected.Id;
                SetAvailability(null, "Brightness could not be changed. Open Display settings.");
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

    public void Dispose()
    {
        closed = true;
        update.Stop();
    }
}
