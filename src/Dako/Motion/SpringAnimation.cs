using System;
using System.Windows.Media.Animation;
using Dako.Core;

namespace Dako.Motion;

internal static class SpringAnimation
{
    internal static DoubleAnimationUsingKeyFrames Bake(SpringSpec spec, double from, double to,
        double velocity = 0, double tolerance = .001, bool opacity = false) =>
        Bake(spec.Retarget(from, velocity, to), tolerance, opacity ? 0 : double.NegativeInfinity,
            opacity ? 1 : double.PositiveInfinity);

    internal static DoubleAnimationUsingKeyFrames Bake(SpringTrajectory trajectory, double tolerance,
        double min, double max, double? duration = null, TimeSpan delay = default)
    {
        double seconds = duration ?? trajectory.SettleTime(tolerance);
        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = delay + TimeSpan.FromSeconds(seconds),
            FillBehavior = FillBehavior.Stop
        };
        if (delay > TimeSpan.Zero)
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(trajectory.From, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        int count = (int)Math.Ceiling(seconds * 120);
        for (int i = 0; i < count; i++)
        {
            double t = seconds * i / count;
            var (value, _) = trajectory.Sample(t);
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(Math.Clamp(value, min, max),
                KeyTime.FromTimeSpan(delay + TimeSpan.FromSeconds(t))));
        }
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(Math.Clamp(trajectory.Target, min, max),
            KeyTime.FromTimeSpan(animation.Duration.TimeSpan)));
        animation.Freeze();
        return animation;
    }
}
