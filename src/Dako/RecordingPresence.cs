using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Motion;

namespace Dako;

internal sealed class RecordingPresence : StackPanel
{
    private readonly RollingText elapsed = new(fontSize: 13, lineHeight: 16, announceChanges: false);
    private readonly PeakMeter meter = new() { Width = 24, Height = 3, VerticalAlignment = VerticalAlignment.Center };
    private readonly IconMorph activity = new() { Width = 15, Height = 15, Symbol = Icon.Record };
    private readonly Action<TimeSpan> tick;
    private Func<TimeSpan>? time;
    private Func<float>? level;
    private int second = -1;
    private IDisposable? elapsedJob;

    internal RecordingPresence(Action stop)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        tick = _ => Update();
        activity.SetResourceReference(IconMorph.InkProperty, "Recording.Signal");
        elapsed.Margin = new Thickness(6, 0, 6, 0);
        meter.Margin = new Thickness(0, 0, 6, 0);
        Children.Add(activity);
        Children.Add(elapsed);
        Children.Add(meter);
        var stopIcon = new IconMorph { Width = 16, Height = 16, Symbol = Icon.Stop };
        stopIcon.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
        var button = new Button { Content = stopIcon, Style = ControlTheme.Get("SmallIconButtonStyle") };
        button.Click += (_, _) => stop();
        var label = ShellStrings.Text("IslandStopRecording");
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        Children.Add(button);
        IsVisibleChanged += (_, _) => RefreshMotion();
        Loaded += (_, _) =>
        {
            Theme.Environment.Changed += RefreshMotion;
            RefreshMotion();
        };
        Unloaded += (_, _) =>
        {
            Theme.Environment.Changed -= RefreshMotion;
            elapsedJob?.Dispose();
            elapsedJob = null;
            MotionClock.Current.Stop(tick);
            MotionEffects.Breathe(activity, false);
        };
    }

    internal void Attach(Func<TimeSpan> elapsedTime, Func<float>? microphone)
    {
        time = elapsedTime;
        level = microphone;
        second = -1;
        meter.Visibility = microphone is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshMotion();
    }

    private void RefreshMotion()
    {
        bool visible = IsVisible && IsLoaded && time is not null;
        if (visible && level is not null) MotionClock.Current.Start(tick);
        else MotionClock.Current.Stop(tick);
        if (visible && level is null) elapsedJob ??= UiScheduler.Current.Every(Dispatcher, TimeSpan.FromSeconds(1), Update);
        else { elapsedJob?.Dispose(); elapsedJob = null; }
        MotionEffects.Breathe(activity, visible && Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive);
        if (visible) Update();
    }

    private void Update()
    {
        if (time is null) return;
        var now = time();
        int next = (int)now.TotalSeconds;
        if (next != second)
        {
            second = next;
            elapsed.Update(now.TotalHours >= 1 ? now.ToString(@"h\:mm\:ss") : now.ToString(@"m\:ss"), false);
            AutomationProperties.SetName(elapsed, elapsed.Text);
        }
        if (level is not null) meter.Set(level());
    }

    internal static async Task Countdown(System.Windows.Forms.Screen display, CancellationToken token)
    {
        var window = OverlayHost.Create(ShellStrings.Text("CaptureRecordAction"), false, 124, 62, layered: true);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        var countdown = new RollingText(fontSize: 30, lineHeight: 39, announceChanges: true)
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var plate = new GlassSurface { Child = countdown };
        window.Content = plate;
        OverlayHost.ExcludeFromCapture(window);
        OverlayHost.SetClickThrough(window, true);
        window.Show();
        var work = display.WorkingArea;
        WindowStateHelper.PlacePhysical(window, new System.Drawing.Rectangle(work.Left + work.Width / 2 - 62, work.Bottom - 133, 124, 62));
        try
        {
            for (int number = 3; number >= 1; number--)
            {
                countdown.Update(number.ToString(System.Globalization.CultureInfo.CurrentCulture), true);
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        finally { window.Close(); }
    }
}
