using System;
using System.Windows;
using System.Windows.Media;

namespace Dako;

internal static class IslandShape
{
    internal static double CompactEdgeInset(double width, double height, double boxHeight, double radius)
    {
        var (shoulder, corner) = NotchCorners(width, height);
        const double gap = 5;
        double reach = corner - radius - gap;
        double drop = corner - radius - (height - boxHeight) / 2;
        if (reach <= 0 || drop <= 0)
            return shoulder + gap;
        double span = reach > drop ? Math.Sqrt(reach * reach - drop * drop) : 0;
        return Math.Max(shoulder + gap, shoulder + corner - radius - span);
    }

    internal static (double Shoulder, double Bottom) NotchCorners(double width, double height)
    {
        double shoulder = Math.Min(Math.Min(14, height * 0.19), width / 2);
        return (shoulder, Math.Min(Math.Min(28, height * 0.34), (width - 2 * shoulder) / 2));
    }

    internal static Geometry Outline(double width, double height, bool attached, double margin)
    {
        if (attached)
            return AttachedNotchOutline(width, height);
        double bodyWidth = Math.Max(0, width - 2 * margin);
        double bodyHeight = Math.Max(0, height - 2 * margin);
        double radius = Math.Min(28, Math.Min(bodyWidth, bodyHeight) / 2);
        var geometry = new RectangleGeometry(new Rect(margin, margin, bodyWidth, bodyHeight), radius, radius);
        geometry.Freeze();
        return geometry;
    }

    private static Geometry AttachedNotchOutline(double width, double height)
    {
        const double tangent = 0.55228475;
        var (shoulder, bottom) = NotchCorners(width, height);
        double shoulderControl = shoulder * (1 - tangent);
        double bottomControl = bottom * (1 - tangent);
        var shape = new StreamGeometry();
        using (var outline = shape.Open())
        {
            outline.BeginFigure(new Point(0, 0), isFilled: true, isClosed: true);
            outline.LineTo(new Point(width, 0), true, false);
            outline.BezierTo(new Point(width - shoulder * tangent, 0), new Point(width - shoulder, shoulderControl),
                new Point(width - shoulder, shoulder), true, false);
            outline.LineTo(new Point(width - shoulder, height - bottom), true, false);
            outline.BezierTo(new Point(width - shoulder, height - bottomControl),
                new Point(width - shoulder - bottomControl, height), new Point(width - shoulder - bottom, height), true, false);
            outline.LineTo(new Point(shoulder + bottom, height), true, false);
            outline.BezierTo(new Point(shoulder + bottomControl, height), new Point(shoulder, height - bottomControl),
                new Point(shoulder, height - bottom), true, false);
            outline.LineTo(new Point(shoulder, shoulder), true, false);
            outline.BezierTo(new Point(shoulder, shoulderControl), new Point(shoulder * tangent, 0),
                new Point(0, 0), true, false);
        }
        shape.Freeze();
        return shape;
    }
}
