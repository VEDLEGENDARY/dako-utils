using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace Dako.Motion;

internal static class MotionEffects
{
    internal static void Apply(IAnimatable target, DependencyProperty property, AnimationTimeline? animation) =>
        target.BeginAnimation(property, animation);

    internal static void Opacity(UIElement target, double value, Duration? duration = null)
    {
        var previous = target.Opacity;
        target.BeginAnimation(UIElement.OpacityProperty, null);
        target.Opacity = value;
        if (Theme.Environment.Motion != MotionLevel.Off && !Theme.Environment.ContrastActive && previous != value)
            target.BeginAnimation(UIElement.OpacityProperty, Tokens.Fade(previous, value, duration));
    }

    internal static void Breathe(UIElement target, bool active)
    {
        if (!active)
        {
            Apply(target, UIElement.OpacityProperty, null);
            return;
        }
        var fade = Tokens.Fade(.58, 1, Tokens.AgentBreath);
        fade.AutoReverse = true;
        fade.RepeatBehavior = RepeatBehavior.Forever;
        Apply(target, UIElement.OpacityProperty, fade);
    }

    internal static void Enter(UIElement target, int index = 0)
    {
        if (Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive) return;
        var fade = Tokens.Fade(0, target.Opacity, Tokens.MediumFade);
        fade.BeginTime = Theme.Environment.Motion == MotionLevel.Full ? Tokens.Stagger(index) : TimeSpan.Zero;
        if (fade.BeginTime > TimeSpan.Zero)
        {
            // Hold the first value through the stagger so the item never flashes before it enters.
            var frames = new DoubleAnimationUsingKeyFrames { Duration = fade.BeginTime.Value + fade.Duration.TimeSpan, FillBehavior = FillBehavior.Stop };
            frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, TimeSpan.Zero));
            frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, fade.BeginTime.Value));
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(target.Opacity, frames.Duration.TimeSpan));
            frames.Freeze();
            target.BeginAnimation(UIElement.OpacityProperty, frames);
        }
        else target.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
