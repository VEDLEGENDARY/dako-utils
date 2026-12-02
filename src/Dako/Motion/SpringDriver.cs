using System;
using Dako.Core;

namespace Dako.Motion;

internal sealed class SpringDriver : IDisposable
{
    private readonly Action<double> apply;
    private readonly Action<TimeSpan> tick;
    private readonly double tolerance;
    private readonly FrameClock clock;
    private SpringSpec spec;
    private SpringTrajectory trajectory;
    private double value;
    private double velocity;
    private TimeSpan? started;
    private TimeSpan? lastFrame;
    private double settleTime;
    private bool running;
    private MotionLevel level;
    private readonly bool calmFade;

    internal SpringDriver(double initial, SpringSpec spec, Action<double> apply, double tolerance = .01, bool calmFade = false)
    {
        value = initial;
        this.spec = spec;
        this.apply = apply;
        this.tolerance = tolerance;
        this.calmFade = calmFade;
        trajectory = spec.Retarget(initial, 0, initial);
        clock = MotionClock.Current;
        tick = Tick;
    }

    internal SpringDriver(double initial, Spring spring, Action<double> apply, double tolerance = .01)
        : this(initial, new SpringSpec(spring.Response, spring.Damping), apply, tolerance) { }

    internal void To(double target, Spring spring, double? velocity = null) =>
        To(target, new SpringSpec(spring.Response, spring.Damping), velocity);

    internal double Value => value;
    internal double Velocity => velocity;

    internal void To(double target, SpringSpec? spring = null, double? velocity = null)
    {
        var nextLevel = Theme.Environment.Motion;
        var next = spring ?? spec;
        if (running && trajectory.Target == target && next == spec && nextLevel == level && velocity is null) return;
        level = nextLevel;
        spec = next;
        trajectory = spec.Retarget(value, velocity ?? this.velocity, target);
        if (level == MotionLevel.Off || (level == MotionLevel.Calm && !calmFade) || trajectory.IsSettled(value, trajectory.Velocity, tolerance))
        {
            SnapTo(target);
            return;
        }

        settleTime = level == MotionLevel.Calm ? Tokens.SmallFade.TimeSpan.TotalSeconds : trajectory.SettleTime(tolerance);
        started = lastFrame;
        if (running) return;
        running = true;
        clock.Start(tick);
    }

    internal void SnapTo(double target)
    {
        Stop();
        value = target;
        trajectory = spec.Retarget(target, 0, target);
        apply(value);
    }

    private void Tick(TimeSpan now)
    {
        lastFrame = now;
        started ??= now - TimeSpan.FromSeconds(1d / 120);
        double seconds = (now - started.Value).TotalSeconds;
        if (Theme.Environment.Motion != level || seconds >= settleTime)
            SnapTo(trajectory.Target);
        else
        {
            if (level == MotionLevel.Calm)
                value = trajectory.From + (trajectory.Target - trajectory.From) * Math.Clamp(seconds / settleTime, 0, 1);
            else
                (value, velocity) = trajectory.Sample(seconds);
            apply(value);
        }
    }

    private void Stop()
    {
        if (running) clock.Stop(tick);
        running = false;
        velocity = 0;
        started = lastFrame = null;
    }

    public void Dispose() => Stop();
}
