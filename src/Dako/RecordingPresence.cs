using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Motion;

namespace Dako;

internal sealed class RecordingPresence : StackPanel
{
    private static readonly DoubleAnimation TickPulse = BuildTickPulse();
    private readonly RollingText elapsed;
    private readonly Func<bool>? animate;
    private readonly PeakMeter meter = new() { Width = 24, Height = 3, VerticalAlignment = VerticalAlignment.Center };
    private readonly IconMorph activity = new() { Width = 15, Height = 15, Symbol = Icon.Record };
    private readonly Action<TimeSpan> tick;
    private readonly Button stopButton;
    private Func<TimeSpan>? time;
    private Func<float>? level;
    private int second = -1;
    private IDisposable? elapsedJob;
    private TimeSpan nextMicSample;

    internal RecordingPresence(Action stop) : this(stop, null) { }

    internal RecordingPresence(Action stop, Func<bool>? animate)
    {
        this.animate = animate;
        elapsed = new RollingText(motion: animate, fontSize: 13, lineHeight: 16, announceChanges: false);
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        tick = SampleMicrophone;
        activity.SetResourceReference(IconMorph.InkProperty, "Recording.Signal");
        elapsed.Margin = new Thickness(6, 0, 6, 0);
        meter.Margin = new Thickness(0, 0, 6, 0);
        Children.Add(activity);
        Children.Add(elapsed);
        Children.Add(meter);
        var stopIcon = new IconMorph { Width = 16, Height = 16, Symbol = Icon.Stop };
        stopIcon.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
        stopButton = new Button { Content = stopIcon, Style = ControlTheme.Get("SmallIconButtonStyle") };
        stopButton.Click += (_, _) => stop();
        var label = ShellStrings.Text("IslandStopRecording");
        stopButton.ToolTip = label;
        AutomationProperties.SetName(stopButton, label);
        Children.Add(stopButton);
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
            StopMicrophoneSampling();
            MotionEffects.Apply(activity, OpacityProperty, null);
        };
    }

    internal void FocusStop() => stopButton.Focus();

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
        else StopMicrophoneSampling();
        if (visible && level is null) elapsedJob ??= UiScheduler.Current.Every(Dispatcher, TimeSpan.FromSeconds(1), Update);
        else { elapsedJob?.Dispose(); elapsedJob = null; }
        if (!visible || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
            MotionEffects.Apply(activity, OpacityProperty, null);
        if (visible) Update();
    }

    private void StopMicrophoneSampling()
    {
        MotionClock.Current.Stop(tick);
        nextMicSample = TimeSpan.Zero;
    }

    private void SampleMicrophone(TimeSpan now)
    {
        if (now < nextMicSample) return;
        var interval = Tokens.MeterSampleInterval;
        nextMicSample = now - nextMicSample >= interval ? now + interval : nextMicSample + interval;
        Update();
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
            if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive && (animate?.Invoke() ?? true))
                MotionEffects.Apply(activity, OpacityProperty, TickPulse);
        }
        if (level is not null) meter.Set(level());
    }

    private static DoubleAnimation BuildTickPulse()
    {
        var pulse = Tokens.Fade(1, .6, Tokens.SmallFade);
        pulse.AutoReverse = true;
        pulse.Freeze();
        return pulse;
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
