using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Dako;

internal sealed class IslandArrival
{
    private static readonly TimeSpan RevealDuration = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan RevealHold = TimeSpan.FromMilliseconds(157.5);
    private static readonly TimeSpan BlurDuration = TimeSpan.FromMilliseconds(180);
    private readonly FrameworkElement content;
    private readonly ScaleTransform scale = new(1, 1);
    private readonly DispatcherTimer blurStart;
    private BlurEffect? blur;

    internal IslandArrival(FrameworkElement content)
    {
        this.content = content;
        content.RenderTransformOrigin = new Point(.5, 0);
        content.RenderTransform = scale;
        blurStart = new DispatcherTimer(DispatcherPriority.Render, content.Dispatcher) { Interval = RevealHold };
        blurStart.Tick += StartBlur;
        content.Unloaded += (_, _) => Stop();
    }

    internal void SetExpanded(bool expanded)
    {
        Stop();
        content.Visibility = expanded ? Visibility.Visible : Visibility.Hidden;
        content.Opacity = expanded ? 1 : 0;
        if (!expanded) return;

        bool animated = Theme.Environment.MotionOn;
        var duration = animated ? RevealDuration : TimeSpan.FromMilliseconds(200);
        var hold = animated ? RevealHold : TimeSpan.FromMilliseconds(50);
        content.BeginAnimation(UIElement.OpacityProperty, Arrival(0, hold, duration));
        if (!animated) return;

        var approach = Arrival(.96, TimeSpan.Zero, duration);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, approach);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, approach);
        blurStart.Start();
    }

    private static DoubleAnimationUsingKeyFrames Arrival(double from, TimeSpan hold, TimeSpan duration)
    {
        var animation = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (hold > TimeSpan.Zero)
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(hold)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(duration), new KeySpline(0, 0, .58, 1)));
        return animation;
    }

    private void StartBlur(object? sender, EventArgs args)
    {
        blurStart.Stop();
        if (!content.IsVisible || !Theme.Environment.MotionOn) return;

        var effect = new BlurEffect { Radius = 8, RenderingBias = RenderingBias.Performance };
        content.Effect = blur = effect;
        var animation = new DoubleAnimation(8, 0, BlurDuration);
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(blur, effect))
                ClearBlur();
        };
        effect.BeginAnimation(BlurEffect.RadiusProperty, animation);
    }

    private void Stop()
    {
        blurStart.Stop();
        ClearBlur();
        content.BeginAnimation(UIElement.OpacityProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }

    private void ClearBlur()
    {
        if (blur is not { } effect) return;
        blur = null;
        content.Effect = null;
        effect.BeginAnimation(BlurEffect.RadiusProperty, null);
    }
}
