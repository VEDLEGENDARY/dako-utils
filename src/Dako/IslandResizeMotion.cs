using System;
using System.Windows;
using System.Windows.Media.Animation;
using Dako.Core;
using Dako.Motion;

namespace Dako;

internal sealed class IslandResizeMotion
{
    private const double Tolerance = .25;
    internal const double ExpansionRoom = 14;
    private SpringTrajectory width;
    private SpringTrajectory height;
    private ClockGroup? clock;

    internal ClockGroup Retarget(Size drawn, Size target, double maximumWidth)
    {
        double vx = 0, vy = 0;
        if (clock?.CurrentState == ClockState.Active && clock.CurrentTime is { } elapsed)
        {
            vx = width.Sample(elapsed.TotalSeconds).Velocity;
            vy = height.Sample(elapsed.TotalSeconds).Velocity;
            if (drawn.Width >= maximumWidth && vx > 0) vx = 0;
        }

        width = Axis(drawn.Width, vx, target.Width);
        height = Axis(drawn.Height, vy, target.Height);
        double duration = Math.Max(width.SettleTime(Tolerance), height.SettleTime(Tolerance));
        var timeline = new ParallelTimeline { Duration = TimeSpan.FromSeconds(duration), FillBehavior = FillBehavior.Stop };
        timeline.Children.Add(SpringAnimation.Bake(width, Tolerance, 0, Limit(width, maximumWidth), duration));
        timeline.Children.Add(SpringAnimation.Bake(height, Tolerance, 0, Limit(height, double.PositiveInfinity), duration));
        timeline.Freeze();
        clock = (ClockGroup)timeline.CreateClock();
        return clock;
    }

    private static SpringTrajectory Axis(double drawn, double velocity, double target) =>
        (target > drawn ? Tokens.Expand : Tokens.Collapse).Retarget(drawn, velocity, target);

    private static double Limit(SpringTrajectory axis, double maximum) =>
        Math.Min(maximum, Math.Max(axis.From, axis.Target) + ExpansionRoom);

    internal void Reset() => clock = null;
}
