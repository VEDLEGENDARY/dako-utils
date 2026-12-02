using System;

namespace Dako.Core;

public readonly record struct MorphPoint(double X, double Y);
public readonly record struct MorphRect(double X, double Y, double Width, double Height)
{
    public bool Usable => Width > 0 && Height > 0 && double.IsFinite(X) && double.IsFinite(Y) &&
        double.IsFinite(Width) && double.IsFinite(Height);
    internal double CenterY => Y + Height / 2;
}

public static class IslandShapeMorph
{
    public const int Samples = 33;
    public const int Capacity = Samples * 4;

    // The first contour occupies [0, First); a detached second contour follows it.
    public static (int First, int Second) Outline(MorphRect first, MorphRect second, double progress, Span<MorphPoint> output)
    {
        if (output.Length < Capacity) throw new ArgumentException("Outline buffer is too small.", nameof(output));
        if (!first.Usable) return second.Usable ? (Trace(second, default, 0, output), 0) : default;
        if (!second.Usable) return (Trace(first, default, 0, output), 0);
        if (first.X > second.X) (first, second) = (second, first);

        double separation = second.X - first.X - first.Width;
        double softness = 20 * (1 - Math.Clamp(double.IsFinite(progress) ? progress : 1, 0, 1));
        double verticalGap = Math.Max(first.Y, second.Y) - Math.Min(first.Y + first.Height, second.Y + second.Height);
        if (Math.Max(separation, verticalGap) > softness / 2)
        {
            int count = Trace(first, default, 0, output);
            return (count, Trace(second, default, 0, output[count..]));
        }
        return (Trace(first, second, softness, output), 0);
    }

    private static int Trace(MorphRect a, MorphRect b, double smooth, Span<MorphPoint> output)
    {
        bool pair = b.Usable;
        double left = a.X, right = pair ? Math.Max(a.X + a.Width, b.X + b.Width) : a.X + a.Width;
        double top = pair ? Math.Min(a.Y, b.Y) - smooth / 4 : a.Y;
        double bottom = pair ? Math.Max(a.Y + a.Height, b.Y + b.Height) + smooth / 4 : a.Y + a.Height;
        for (int i = 0; i < Samples; i++)
        {
            double x = left + (right - left) * i / (Samples - 1);
            double center = a.CenterY;
            if (pair)
            {
                double t = Math.Clamp((x - a.X - a.Width / 2) / Math.Max(1, b.X + b.Width / 2 - a.X - a.Width / 2), 0, 1);
                center += (b.CenterY - a.CenterY) * t;
            }
            double upper = Edge(a, b, smooth, x, center, top);
            double lower = Edge(a, b, smooth, x, center, bottom);
            output[i] = new(x, upper);
            output[Samples * 2 - 1 - i] = new(x, lower);
        }
        return Samples * 2;
    }

    private static double Edge(MorphRect a, MorphRect b, double smooth, double x, double inside, double outside)
    {
        if (Union(a, b, x, inside, smooth) > 0) return inside;
        for (int i = 0; i < 9; i++)
        {
            double middle = (inside + outside) / 2;
            if (Union(a, b, x, middle, smooth) <= 0) inside = middle;
            else outside = middle;
        }
        return inside;
    }

    private static double Union(MorphRect a, MorphRect b, double x, double y, double smooth)
    {
        double first = Distance(a, x, y);
        if (!b.Usable) return first;
        double second = Distance(b, x, y);
        if (smooth <= 0) return Math.Min(first, second);
        double overlap = Math.Max(0, smooth - Math.Abs(first - second)) / smooth;
        return Math.Min(first, second) - smooth * overlap * overlap / 4;
    }

    private static double Distance(MorphRect rect, double x, double y)
    {
        double radius = Math.Min(rect.Width, rect.Height) / 2;
        double dx = Math.Abs(x - rect.X - rect.Width / 2) - rect.Width / 2 + radius;
        double dy = Math.Abs(y - rect.CenterY) - rect.Height / 2 + radius;
        double a = Math.Max(dx, 0), b = Math.Max(dy, 0);
        return Math.Sqrt(a * a + b * b) + Math.Min(0, Math.Max(dx, dy)) - radius;
    }
}
