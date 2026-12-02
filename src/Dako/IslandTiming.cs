using System;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Core;
using Dako.Motion;

namespace Dako;

internal static class IslandTiming
{
    internal static IEasingFunction EaseOut { get; } = new CubicEase { EasingMode = EasingMode.EaseOut };

    internal static DoubleAnimationUsingKeyFrames ContentReveal(bool animateShape) =>
        SpringAnimation.Bake(Tokens.Glide.Retarget(0, 0, 1), .02, 0, 1,
            delay: animateShape ? Tokens.SmallFade.TimeSpan : TimeSpan.Zero);

    internal static DoubleAnimationUsingKeyFrames Smooth(double from, double to, SpringSpec spec) =>
        SpringAnimation.Bake(spec, from, to);

}
