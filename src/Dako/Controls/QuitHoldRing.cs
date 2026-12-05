using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Icons;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class QuitHoldRing : Grid
{
    private const double Radius = 19;
    private static readonly Point Center = new(22, 22);
    private readonly StreamGeometry arc = new();
    private readonly SpringDriver rewind;
    private Pen? rail, fill;
    private Action? finish;
    internal double Progress { get; private set; }

    internal QuitHoldRing(ImageSource? appIcon)
    {
        Width = Height = 44;
        IsHitTestVisible = false;
        Children.Add(appIcon is null ? IconRegistry.Create(Icon.Window, 23) : new Image
        {
            Source = appIcon, Width = 24, Height = 24,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        AutomationProperties.SetName(this, ShellStrings.Text("QuitHoldProgress"));
        rewind = new SpringDriver(0, Tokens.Settle, value =>
        {
            SetProgress(value);
            if (value <= 0) Finish();
        }, .004);
        Loaded += (_, _) => Theme.Environment.Changed += InvalidateVisual;
        Unloaded += (_, _) =>
        {
            Theme.Environment.Changed -= InvalidateVisual;
            finish = null;
            rewind.Dispose();
            MotionEffects.Apply(this, OpacityProperty, null);
        };
    }

    internal void SetProgress(double progress)
    {
        progress = Math.Clamp(progress, 0, 1);
        if (Progress == progress) return;
        Progress = progress;
        if (Theme.Environment.Motion != MotionLevel.Off || progress == 1) InvalidateVisual();
    }

    internal void End(bool completed, Action close)
    {
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive || (!completed && Progress <= 0))
        {
            close();
            return;
        }
        finish = close;
        if (completed)
        {
            SetProgress(1);
            var pulse = Tokens.Fade(1, .55, Tokens.SmallFade);
            pulse.AutoReverse = true;
            pulse.Completed += (_, _) => Finish();
            MotionEffects.Apply(this, OpacityProperty, pulse);
        }
        else
        {
            rewind.SnapTo(Progress);
            rewind.To(0);
        }
    }

    private void Finish()
    {
        var close = finish;
        finish = null;
        close?.Invoke();
    }

    protected override void OnRender(DrawingContext context)
    {
        var railInk = ThemeInk.Brush("ShellBorder");
        var fillInk = ThemeInk.Accent;
        if (rail?.Brush != railInk) rail = new Pen(railInk, 2);
        if (fill?.Brush != fillInk) fill = new Pen(fillInk, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        context.DrawEllipse(null, rail, Center, Radius, Radius);
        if (Progress <= 0 || (Theme.Environment.Motion == MotionLevel.Off && Progress < 1)) return;
        if (Progress >= 1)
        {
            context.DrawEllipse(null, fill, Center, Radius, Radius);
            return;
        }

        var (sin, cos) = Math.SinCos(Progress * Math.Tau);
        using (var path = arc.Open())
        {
            path.BeginFigure(new Point(Center.X, Center.Y - Radius), false, false);
            path.ArcTo(new Point(Center.X + Radius * sin, Center.Y - Radius * cos), new Size(Radius, Radius), 0,
                Progress > .5, SweepDirection.Clockwise, true, false);
        }
        context.DrawGeometry(null, fill, arc);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RingPeer(this);

    private sealed class RingPeer(QuitHoldRing owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
    }
}
