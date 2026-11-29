using System;

namespace Dako.Motion;

internal readonly record struct Spring(double Response, double Damping)
{
    internal static readonly Spring Hover = new(.32, .75);
    internal static readonly Spring Press = new(.28, .70);
    internal static readonly Spring Select = new(.24, .82);

    internal static Spring FromBounce(double duration, double bounce) => new(duration, 1 - bounce);

    internal void Advance(ref double value, ref double velocity, double target, double seconds)
    {
        double frequency = 2 * Math.PI / Response;
        double stiffness = frequency * frequency;
        double damping = 2 * Damping * frequency;

        while (seconds > 0)
        {
            double step = Math.Min(1d / 240, seconds);
            velocity += (stiffness * (target - value) - damping * velocity) * step;
            value += velocity * step;
            seconds -= step;
        }
    }
}
