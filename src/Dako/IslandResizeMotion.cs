using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandResizeMotion
{
    private const double OvershootLimit = 12;
    private const double SettledDistance = .5;
    private readonly List<Leg> width = new();
    private readonly List<Leg> height = new();
    private ClockGroup? clock;
    private double begin;

    internal ClockGroup Retarget(Size drawn, Size target, double maximumWidth = double.PositiveInfinity)
    {
        double now = begin + (clock?.CurrentTime?.TotalSeconds ?? 0);
        if (clock?.CurrentState == ClockState.Active &&
            CanContinue(width, target.Width) && CanContinue(height, target.Height))
        {
            if (width[^1].To != target.Width)
                width.Add(new Leg(now, width[^1].To, target.Width, true));
            if (height[^1].To != target.Height)
                height.Add(new Leg(now, height[^1].To, target.Height, false));
        }
        else
        {
            width.Clear();
            height.Clear();
            width.Add(new Leg(now, drawn.Width, target.Width, true));
            height.Add(new Leg(now, drawn.Height, target.Height, false));
        }
        begin = now;

        const double step = 1.0 / 240;
        double duration = step;
        for (double elapsed = step; elapsed < 2; elapsed += step)
            if (Math.Abs(ValueAt(width, begin + elapsed) - target.Width) > SettledDistance ||
                Math.Abs(ValueAt(height, begin + elapsed) - target.Height) > SettledDistance)
                duration = elapsed + step;

        var timeline = new ParallelTimeline
        {
            Duration = new Duration(TimeSpan.FromSeconds(duration)),
            FillBehavior = FillBehavior.Stop
        };
        int count = Math.Max(1, (int)Math.Ceiling(duration * 120));
        timeline.Children.Add(Frames(width, target.Width, duration, count, maximumWidth));
        timeline.Children.Add(Frames(height, target.Height, duration, count, double.PositiveInfinity));
        timeline.Freeze();
        clock = (ClockGroup)timeline.CreateClock();
        return clock;
    }

    private DoubleAnimationUsingKeyFrames Frames(List<Leg> axis, double target, double duration, int count, double maximum)
    {
        var frames = new DoubleAnimationUsingKeyFrames
        {
            Duration = new Duration(TimeSpan.FromSeconds(duration)),
            FillBehavior = FillBehavior.Stop
        };
        for (int frame = 0; frame <= count; frame++)
        {
            double elapsed = duration * frame / count;
            double value = frame == count ? target : Math.Min(maximum, ValueAt(axis, begin + elapsed));
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(elapsed))));
        }
        return frames;
    }

    internal void Reset()
    {
        clock = null;
        width.Clear();
        height.Clear();
        begin = 0;
    }

    private static bool CanContinue(List<Leg> axis, double target)
    {
        double change = target - axis[^1].To;
        double heading = axis[^1].To - axis[0].From;
        return change == 0 || heading == 0 || Math.Sign(change) == Math.Sign(heading);
    }

    private static double ValueAt(List<Leg> legs, double time)
    {
        double value = legs[0].From;
        foreach (var leg in legs)
            value += (leg.To - leg.From) * leg.Progress(time);
        return Math.Clamp(value, 0, Math.Max(legs[0].From, legs[^1].To) + OvershootLimit);
    }

    private readonly record struct Leg(double Begin, double From, double To, double Natural, double Damping)
    {
        internal Leg(double begin, double from, double to, bool width)
            : this(begin, from, to, 2 * Math.PI / (to > from ? width ? .44 : .38 : width ? .30 : .26),
                DampingFor(to - from, width)) { }

        private static double DampingFor(double travel, bool width)
        {
            if (travel <= 0)
                return 1;
            double damping = width ? .75 : .78;
            if (travel <= OvershootLimit)
                return damping;
            double share = Math.Log(OvershootLimit / travel);
            return Math.Max(damping, -share / Math.Sqrt(Math.PI * Math.PI + share * share));
        }

        internal double Progress(double time)
        {
            double elapsed = (time - Begin) * Natural;
            if (elapsed <= 0)
                return 0;
            if (Damping >= 1)
                return 1 - Math.Exp(-elapsed) * (1 + elapsed);
            double frequency = Math.Sqrt(1 - Damping * Damping);
            double phase = frequency * elapsed;
            return 1 - Math.Exp(-Damping * elapsed) *
                (Math.Cos(phase) + Damping / frequency * Math.Sin(phase));
        }
    }
}
