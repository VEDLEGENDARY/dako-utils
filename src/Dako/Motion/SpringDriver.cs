using System;
using System.Windows.Media;

namespace Dako.Motion;

internal sealed class SpringDriver : IDisposable
{
    private readonly Action<double> apply;
    private readonly double tolerance;
    private Spring spring;
    private double value;
    private double velocity;
    private double target;
    private bool running;
    private TimeSpan? lastFrame;

    internal SpringDriver(double initial, Spring spring, Action<double> apply, double tolerance = .01)
    {
        value = target = initial;
        this.spring = spring;
        this.apply = apply;
        this.tolerance = tolerance;
    }

    internal double Value => value;

    internal void To(double target, Spring? spring = null, double? velocity = null)
    {
        if (spring is { } nextSpring)
            this.spring = nextSpring;
        if (velocity is { } nextVelocity)
            this.velocity = nextVelocity;
        this.target = target;

        if (IsSettled || !Theme.Environment.MotionOn)
        {
            SnapTo(target);
            return;
        }
        if (running)
            return;

        running = true;
        lastFrame = null;
        CompositionTarget.Rendering += Tick;
    }

    internal void SnapTo(double target)
    {
        Stop();
        value = this.target = target;
        apply(value);
    }

    private bool IsSettled => Math.Abs(value - target) < tolerance &&
        Math.Abs(velocity) < tolerance * 2 * Math.PI / spring.Response;

    private void Tick(object? sender, EventArgs args)
    {
        if (!running) return;
        var now = ((RenderingEventArgs)args).RenderingTime;
        if (lastFrame == now) return;
        double seconds = lastFrame is { } last
            ? Math.Clamp((now - last).TotalSeconds, 0, 1d / 20)
            : 1d / 120;
        lastFrame = now;
        spring.Advance(ref value, ref velocity, target, seconds);
        if (IsSettled)
            SnapTo(target);
        else
            apply(value);
    }

    private void Stop()
    {
        if (running)
            CompositionTarget.Rendering -= Tick;
        running = false;
        velocity = 0;
    }

    public void Dispose() => Stop();
}
