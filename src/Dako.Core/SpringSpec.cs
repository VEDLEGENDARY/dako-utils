using System;

namespace Dako.Core;

public readonly record struct SpringSpec(double Response, double Damping)
{
    public SpringTrajectory Retarget(double value, double velocity, double newTarget) =>
        new(this, value, velocity, newTarget);

    public double AngularFrequency => Math.Tau / Response;

    public double RestOvershoot => Damping >= 1 ? 0 :
        Math.Exp(-Math.PI * Damping / Math.Sqrt(1 - Damping * Damping));
}

public readonly record struct SpringTrajectory(SpringSpec Spec, double From, double Velocity, double Target)
{
    public (double Value, double Velocity) Sample(double seconds)
    {
        if (seconds <= 0) return (From, Velocity);
        double frequency = Spec.AngularFrequency;
        double decay = Spec.Damping * frequency;
        double offset = From - Target;
        double slope = Velocity + decay * offset;
        double discriminant = frequency * frequency - decay * decay;
        if (Math.Abs(discriminant) <= frequency * frequency * 1e-10)
        {
            double envelope = Math.Exp(-decay * seconds);
            double position = offset + slope * seconds;
            return (Target + envelope * position, envelope * (slope - decay * position));
        }
        if (discriminant > 0)
        {
            double rate = Math.Sqrt(discriminant);
            var (sin, cos) = Math.SinCos(rate * seconds);
            double envelope = Math.Exp(-decay * seconds);
            double position = offset * cos + slope * sin / rate;
            double derivative = slope * cos - offset * rate * sin;
            return (Target + envelope * position, envelope * (derivative - decay * position));
        }

        double gap = Math.Sqrt(-discriminant);
        double fast = -decay - gap;
        double slow = -frequency * frequency / -fast;
        double first = (Velocity - fast * offset) / (slow - fast);
        double a = first * Math.Exp(slow * seconds);
        double b = (offset - first) * Math.Exp(fast * seconds);
        return (Target + a + b, slow * a + fast * b);
    }

    public bool IsSettled(double value, double velocity, double tolerance) =>
        Math.Abs(value - Target) <= tolerance && Math.Abs(velocity) <= tolerance * Spec.AngularFrequency;

    public double SettleTime(double tolerance)
    {
        if (From == Target && Velocity == 0) return 0;
        double step = 1d / 120;
        double duration = step;
        double horizon = Math.Max(2, 8 * Spec.Response);
        for (double time = 0; time <= horizon; time += step)
        {
            var sample = Sample(time);
            if (!IsSettled(sample.Value, sample.Velocity, tolerance)) duration = time + step;
        }
        return duration;
    }
}
