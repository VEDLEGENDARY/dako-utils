using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Controls;
using Dako.Motion;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandSpeedTestCard : Border
{
    private readonly NetworkSpeedTest speed;
    private readonly Button run;
    private readonly TextBlock result;
    private readonly TextBlock detail;
    private readonly TaskProgress progress = new(showBar: false);
    private bool showingRun;
    private readonly SpeedGauge gauge = new();
    private readonly Action<TimeSpan> readSample;
    private double pendingRate = -1;
    private bool reading;

    internal IslandSpeedTestCard(NetworkSpeedTest speed)
    {
        this.speed = speed;
        readSample = _ => ReadSample();
        SetResourceReference(CornerRadiusProperty, "Radius.Tile");
        SetResourceReference(BackgroundProperty, "Island.Wash.Subtle");
        Padding = new Thickness(12);
        var root = new StackPanel();
        run = UtilityUi.Button(Text("SpeedTestRun"), () => _ = speed.StartAsync());
        run.HorizontalAlignment = HorizontalAlignment.Right;
        root.Children.Add(run);
        root.Children.Add(progress);
        root.Children.Add(gauge);
        result = UtilityUi.Text(string.Empty);
        root.Children.Add(result);
        detail = UtilityUi.Text(string.Empty, 10);
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
        root.Children.Add(detail);
        Child = root;
        Loaded += (_, _) => { speed.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => { speed.Changed -= Refresh; StopSamples(); };
        IsVisibleChanged += (_, _) => SyncSamples();
        Refresh();
    }

    private void SyncSamples()
    {
        if (!IsVisible || !IsLoaded || speed.Phase is not (SpeedPhase.Download or SpeedPhase.Upload))
        {
            StopSamples();
            return;
        }
        if (reading) return;
        reading = true;
        speed.Throughput += Sample;
        MotionClock.Current.Start(readSample);
    }

    private void StopSamples()
    {
        if (reading)
        {
            reading = false;
            speed.Throughput -= Sample;
            MotionClock.Current.Stop(readSample);
        }
        Interlocked.Exchange(ref pendingRate, -1);
        gauge.Stop();
    }

    // Upload samples can arrive on a transport worker. Publish the latest value without posting an operation per sample.
    private void Sample(double rate) => Interlocked.Exchange(ref pendingRate, rate);

    private void ReadSample()
    {
        double rate = Interlocked.Exchange(ref pendingRate, -1);
        if (rate >= 0) gauge.Push(rate);
    }

    private void Refresh()
    {
        run.Content = Text(speed.Download is null ? "SpeedTestRun" : "SpeedTestAgain");
        run.Visibility = speed.Running ? Visibility.Collapsed : Visibility.Visible;
        var phase = Text(speed.Phase switch
        {
            SpeedPhase.Latency => "SpeedTestLatency",
            SpeedPhase.Download => "IslandDownloads",
            SpeedPhase.Upload => "SpeedTestUpload",
            SpeedPhase.Done => "SpeedTestComplete",
            _ => "SpeedTestRun"
        });
        if (speed.Running)
        {
            if (showingRun) progress.SetPhase(phase);
            else progress.Begin(phase, speed.Cancel);
        }
        else if (speed.Phase == SpeedPhase.Done) progress.Complete(phase);
        else progress.Reset();
        showingRun = speed.Running;
        if (speed.Phase is SpeedPhase.Idle or SpeedPhase.Latency) gauge.Clear();
        SyncSamples();
        result.Text = speed.Download is { } down && speed.Upload is { } up ? $"↓{down:F1} ↑{up:F1} Mbps" : "";
        detail.Text = speed.Phase == SpeedPhase.Failed ? Text("SpeedTestFailed") :
            speed.Latency is { } latency ? $"{Text("SpeedTestLatency")} · {latency:F0} ms" : "";
        detail.SetResourceReference(TextBlock.ForegroundProperty, speed.Phase == SpeedPhase.Failed ? "Status.Warning" : "Island.LabelSecondary");
    }

    private sealed class SpeedGauge : FrameworkElement
    {
        private readonly SpringDriver needle;
        private readonly double[] samples = new double[32];
        private int write, count;
        private Pen? gaugeInk, gaugeRail;

        internal SpeedGauge()
        {
            Height = 84;
            needle = new SpringDriver(0, Tokens.Glide, _ => InvalidateVisual(), .002);
            IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        }

        internal void Push(double value)
        {
            double scaled = Math.Clamp(Math.Log10(1 + Math.Max(0, value)) / 3, 0, 1);
            samples[write] = scaled;
            write = (write + 1) % samples.Length;
            count = Math.Min(count + 1, samples.Length);
            if (Theme.Environment.Motion == MotionLevel.Full && IsVisible && !Theme.Environment.ContrastActive) needle.To(scaled);
            else needle.SnapTo(scaled);
            InvalidateVisual();
        }

        internal void Clear() { write = count = 0; needle.SnapTo(0); }
        internal void Stop() => needle.Dispose();

        protected override void OnRender(DrawingContext ctx)
        {
            base.OnRender(ctx);
            if (ActualWidth <= 0) return;
            var accent = ThemeInk.Accent;
            var neutral = ThemeInk.Secondary;
            if (gaugeInk?.Brush != accent) gaugeInk = new Pen(accent, 2);
            if (gaugeRail?.Brush != neutral) gaugeRail = new Pen(neutral, 1);
            var ink = gaugeInk;
            var rail = gaugeRail;
            var center = new Point(ActualWidth / 2, 51);
            const double radius = 34;
            Point PointAt(double phase)
            {
                double angle = Math.PI * (1 - phase);
                return center + new Vector(Math.Cos(angle) * radius, -Math.Sin(angle) * radius);
            }
            for (int index = 0; index < 24; index++)
                ctx.DrawLine(rail, PointAt(index / 24d), PointAt((index + 1) / 24d));
            ctx.DrawLine(ink, center, PointAt(Math.Clamp(needle.Value, 0, 1)));
            for (int i = 1; i < count; i++)
            {
                int from = (write - count + i - 1 + samples.Length) % samples.Length;
                int to = (from + 1) % samples.Length;
                ctx.DrawLine(ink, new Point((i - 1) * ActualWidth / (samples.Length - 1), 80 - samples[from] * 21),
                    new Point(i * ActualWidth / (samples.Length - 1), 80 - samples[to] * 21));
            }
        }
    }
}
