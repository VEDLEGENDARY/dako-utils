using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Dako.Icons;

internal sealed class IconContourMotion
{
    private const int Points = 24;
    private static readonly (Icon, Icon)[] Pairs = [(Icon.Play, Icon.Pause), (Icon.Record, Icon.Stop), (Icon.Moon, Icon.Sun)];
    private readonly Point[][] from;
    private readonly Point[][] to;
    private readonly PathGeometry drawing = new();

    internal IconContourMotion(Icon first, Icon second)
    {
        var a = Contours(IconRegistry.Get(first));
        var b = Contours(IconRegistry.Get(second));
        int count = Math.Max(a.Length, b.Length);
        from = new Point[count][];
        to = new Point[count][];
        for (int i = 0; i < count; i++)
        {
            from[i] = i < a.Length ? a[i] : Hidden(b[i]);
            to[i] = i < b.Length ? b[i] : Hidden(a[i]);
            var line = new PolyLineSegment();
            for (int j = 1; j < Points; j++) line.Points.Add(default);
            drawing.Figures.Add(new PathFigure { Segments = [line] });
        }
    }

    internal Geometry At(double amount)
    {
        for (int i = 0; i < from.Length; i++)
        {
            var figure = drawing.Figures[i];
            figure.StartPoint = Mix(from[i][0], to[i][0], amount);
            var line = (PolyLineSegment)figure.Segments[0];
            for (int j = 1; j < Points; j++)
                line.Points[j - 1] = Mix(from[i][j], to[i][j], amount);
        }
        return drawing;
    }

    internal static (Icon First, Icon Second)? Pair(Icon first, Icon second)
    {
        foreach (var pair in Pairs)
            if (first == pair.Item1 && second == pair.Item2 || first == pair.Item2 && second == pair.Item1)
                return pair;
        return null;
    }

    private static Point[][] Contours(Geometry geometry) =>
        geometry.GetFlattenedPathGeometry(.14, ToleranceType.Absolute).Figures
            .Select(Outline).OrderByDescending(points => Length(points)).Select(Sample).ToArray();

    private static Point[] Outline(PathFigure figure)
    {
        var points = figure.Segments.SelectMany(segment => segment switch
        {
            PolyLineSegment path => path.Points.AsEnumerable(),
            LineSegment line => new[] { line.Point },
            _ => Array.Empty<Point>()
        }).Prepend(figure.StartPoint);
        return figure.IsClosed ? points.Append(figure.StartPoint).ToArray() : points.ToArray();
    }

    private static double Length(Point[] points)
    {
        double distance = 0;
        for (int i = 1; i < points.Length; i++) distance += (points[i] - points[i - 1]).Length;
        return distance;
    }

    private static Point[] Sample(Point[] points)
    {
        var sample = new Point[Points];
        double stride = Length(points) / (Points - 1);
        int segment = 1;
        double consumed = 0;
        for (int i = 0; i < Points; i++)
        {
            double distance = i * stride;
            while (segment < points.Length)
            {
                double length = (points[segment] - points[segment - 1]).Length;
                if (consumed + length >= distance && length > 0)
                {
                    sample[i] = Mix(points[segment - 1], points[segment], (distance - consumed) / length);
                    break;
                }
                consumed += length;
                segment++;
            }
            if (segment >= points.Length) sample[i] = points[^1];
        }
        return sample;
    }

    private static Point[] Hidden(Point[] visible)
    {
        var center = new Point(visible.Average(point => point.X), visible.Average(point => point.Y));
        var points = new Point[Points];
        Array.Fill(points, center);
        return points;
    }

    private static Point Mix(Point from, Point to, double amount) => from + (to - from) * amount;
}
