using System;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal static class IslandTiming
{
    internal static IEasingFunction EaseOut { get; } = new EaseOutCurve();

    internal static DoubleAnimationUsingKeyFrames ContentReveal(bool animateShape)
    {
        var duration = TimeSpan.FromMilliseconds(animateShape ? 450 : 200);
        var hold = duration * (animateShape ? 0.35 : 0.25);
        var reveal = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
        reveal.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        reveal.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(hold)));
        reveal.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(duration), EaseOut));
        return reveal;
    }

    private sealed class EaseOutCurve : IEasingFunction
    {
        private readonly KeySpline spline = new(0, 0, .58, 1);
        internal EaseOutCurve() => spline.Freeze();
        public double Ease(double progress) => spline.GetSplineProgress(progress);
    }

    // The Swift smooth spring has zero bounce. Its duration describes the response,
    // and the tail continues beyond that time until the remaining error is invisible.
    private const double Tail = 12;
    private sealed class SmoothCurve : IEasingFunction
    {
        private static readonly double End = 1 - (1 + Tail) * Math.Exp(-Tail);
        public double Ease(double progress)
        {
            double time = progress * Tail;
            return (1 - (1 + time) * Math.Exp(-time)) / End;
        }
    }

    private static readonly IEasingFunction SmoothEase = new SmoothCurve();
    private static TimeSpan SettlingTime(double response) => TimeSpan.FromSeconds(response * Tail / (2 * Math.PI));

    internal static DoubleAnimation Smooth(double from, double to, double response) =>
        new(from, to, SettlingTime(response)) { EasingFunction = SmoothEase, FillBehavior = FillBehavior.Stop };

    internal static ColorAnimation Smooth(Color from, Color to, double response) =>
        new(from, to, SettlingTime(response)) { EasingFunction = SmoothEase, FillBehavior = FillBehavior.Stop };
}
