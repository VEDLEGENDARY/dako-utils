using System;
using System.Windows;
using Dako.Motion;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandTrackMotion
{
    internal TranslateTransform Translation { get; } = new();
    private long lastWheel;
    private int wheelTravel;
    private bool wheelFired;

    internal bool? WheelDirection(int delta, long now)
    {
        if (lastWheel == 0 || now - lastWheel >= 180)
        {
            wheelFired = false;
            wheelTravel = 0;
        }
        lastWheel = now;
        if (wheelFired)
            return null;

        wheelTravel += delta;
        if (Math.Abs(wheelTravel) < 120)
            return null;

        wheelFired = true;
        return wheelTravel < 0;
    }

    internal void Play(bool forward)
    {
        if (Theme.Environment.Motion != MotionLevel.Full)
            return;

        double end = forward ? -8 : 8;
        var travel = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(340), FillBehavior = FillBehavior.Stop };
        travel.KeyFrames.Add(new LinearDoubleKeyFrame(Translation.X, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        travel.KeyFrames.Add(new EasingDoubleKeyFrame(end, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        var spring = Tokens.Settle.Retarget(end, 0, 0);
        for (int ms = 100; ms < 340; ms += 10)
            travel.KeyFrames.Add(new LinearDoubleKeyFrame(spring.Sample((ms - 90) / 1000d).Value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        travel.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340))));
        Translation.BeginAnimation(TranslateTransform.XProperty, travel);
    }

    internal void Reset()
    {
        lastWheel = 0;
        wheelFired = false;
        wheelTravel = 0;
        Translation.BeginAnimation(TranslateTransform.XProperty, null);
    }
}
