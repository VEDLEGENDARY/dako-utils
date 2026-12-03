using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Controls;
using Dako.Icons;
using Dako.Motion;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandSpeedTestCard : Border
{
    private readonly NetworkSpeedTest speed;
    private readonly Button run;
    private readonly TextBlock result;
    private readonly TextBlock detail;
    private readonly ContentControl phase = new();
    private readonly IconMorph indicator = new() { Width = 18, Height = 18, Symbol = Icon.Gauge };
    private readonly SpeedGauge gauge = new();

    internal IslandSpeedTestCard(NetworkSpeedTest speed)
    {
        this.speed = speed;
        SetResourceReference(CornerRadiusProperty, "Radius.Tile");
        SetResourceReference(BackgroundProperty, "Island.Wash.Subtle");
        Padding = new Thickness(12);
        var root = new StackPanel();
        var row = new DockPanel();
        indicator.SetResourceReference(IconMorph.InkProperty, "Island.Label");
        row.Children.Add(indicator);
        run = UtilityUi.Button(Text("SpeedTestRun"), () => { if (speed.Running) speed.Cancel(); else _ = speed.StartAsync(); });
        DockPanel.SetDock(run, Dock.Right);
        row.Children.Add(run);
        DockPanel.SetDock(phase, Dock.Right);
        row.Children.Add(phase);
        root.Children.Add(row);
        root.Children.Add(gauge);
        result = UtilityUi.Text(string.Empty);
        root.Children.Add(result);
        detail = UtilityUi.Text(string.Empty, 10);
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
        root.Children.Add(detail);
        Child = root;
        Loaded += (_, _) => { speed.Changed += Refresh; SyncSamples(); Refresh(); };
        Unloaded += (_, _) => { speed.Changed -= Refresh; speed.Throughput -= Sample; gauge.Stop(); };
        IsVisibleChanged += (_, _) => SyncSamples();
        Refresh();
    }

    private void SyncSamples()
    {
        speed.Throughput -= Sample;
        if (IsVisible && IsLoaded) speed.Throughput += Sample;
        else gauge.Stop();
    }

    private void Sample(double rate)
    {
        if (Dispatcher.CheckAccess()) gauge.Push(rate);
        else Dispatcher.InvokeAsync(() => { if (IsVisible && speed.Running) gauge.Push(rate); });
    }

    private void Refresh()
    {
        run.Content = Text(speed.Running ? "SystemMenuCancel" : speed.Download is null ? "SpeedTestRun" : "SpeedTestAgain");
        indicator.Symbol = speed.Phase == SpeedPhase.Done ? Icon.Check : Icon.Gauge;
        phase.Content = UtilityUi.Text(Text(speed.Phase switch
        {
            SpeedPhase.Latency => "SpeedTestLatency",
            SpeedPhase.Download => "IslandDownloads",
            SpeedPhase.Upload => "SpeedTestUpload",
            SpeedPhase.Done => "SpeedTestComplete",
            _ => "SpeedTestRun"
        }), 10);
        if (IsVisible) MotionEffects.Enter(phase);
        if (speed.Phase is SpeedPhase.Idle or SpeedPhase.Latency) gauge.Clear();
        if (!speed.Running) gauge.Stop();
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
