using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Core;
using Dako.Motion;

namespace Dako;

internal sealed class IslandBody : Grid
{
    internal static readonly DependencyProperty DrawnWidthProperty = RegisterDimension("DrawnWidth");
    internal static readonly DependencyProperty DrawnHeightProperty = RegisterDimension("DrawnHeight");

    private readonly RectangleGeometry pill = new();
    private readonly StreamGeometry splitOutline = new();
    private readonly SpringDriver split;
    private readonly SpringDriver calmFlash;
    private IDisposable? merge;
    private bool paired;
    private readonly PathGeometry notch = new();
    private readonly PathFigure figure = new() { IsClosed = true, IsFilled = true };
    private readonly Border layout = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top
    };
    private bool attached;
    private readonly double inset;

    internal IslandBody(Size initial, bool attached, double inset)
    {
        this.inset = inset;
        split = new SpringDriver(0, Tokens.Glide, _ => InvalidateVisual(), .003);
        calmFlash = new SpringDriver(1, Tokens.Glide, value => Opacity = Math.Clamp(value, 0, 1), calmFade: true);
        Unloaded += (_, _) => { merge?.Dispose(); split.Dispose(); calmFlash.Dispose(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { merge?.Dispose(); split.SnapTo(0); calmFlash.SnapTo(1); paired = false; }
        };
        Children.Add(layout);
        for (int i = 0; i < 4; i++)
        {
            figure.Segments.Add(new LineSegment());
            figure.Segments.Add(new BezierSegment());
        }
        notch.Figures.Add(figure);
        ShapeAttached = attached;
        SetTarget(initial);
    }

    internal bool ShapeAttached
    {
        set
        {
            if (attached == value && Clip is not null) return;
            attached = value;
            InvalidateVisual();
        }
    }

    internal UIElement? Child { set => layout.Child = value; }
    internal Size Target => new(layout.Width, layout.Height);
    internal Size Drawn => new((double)GetValue(DrawnWidthProperty), (double)GetValue(DrawnHeightProperty));

    internal void SetTarget(Size size)
    {
        layout.Width = size.Width;
        layout.Height = size.Height;
        SetCurrentValue(DrawnWidthProperty, size.Width);
        SetCurrentValue(DrawnHeightProperty, size.Height);
    }

    internal void SetActivities(bool pair, bool pulse = false)
    {
        if (paired == pair && !pulse) return;
        paired = pair;
        merge?.Dispose();
        merge = null;
        if (!IsVisible) { split.SnapTo(0); return; }
        if (Theme.Environment.Motion == MotionLevel.Calm)
        {
            split.SnapTo(0);
            calmFlash.SnapTo(.82);
            calmFlash.To(1);
            return;
        }
        split.To(pair || pulse ? 1 : 0);
        if (pulse && !pair && Theme.Environment.Motion == MotionLevel.Full)
            merge = UiScheduler.Current.After(Dispatcher, Tokens.PanelFade.TimeSpan, () => split.To(0));
    }

    protected override void OnRender(DrawingContext drawing)
    {
        Size size = Drawn;
        double x = (RenderSize.Width - size.Width) / 2;
        if (split.Value > .015 && size.Width >= 96 && size.Height is >= 20 and <= 42 &&
            Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
        {
            Clip = splitOutline;
            UpdateSplit(x, size, Math.Clamp(split.Value, 0, 1));
        }
        else if (attached)
        {
            Clip = notch;
            UpdateNotch(x, size.Width, size.Height);
        }
        else
        {
            Clip = pill;
            double width = Math.Max(0, size.Width - 2 * inset);
            double height = Math.Max(0, size.Height - 2 * inset);
            pill.Rect = new Rect(x + inset, inset, width, height);
            pill.RadiusX = pill.RadiusY = Math.Min(28, Math.Min(width, height) / 2);
        }
        if (Background is { } fill) drawing.DrawGeometry(fill, null, Clip);
    }

    private void UpdateSplit(double x, Size size, double progress)
    {
        Span<MorphPoint> points = stackalloc MorphPoint[IslandShapeMorph.Capacity];
        double top = attached ? 0 : inset;
        double height = size.Height - 2 * top;
        double satellite = 34;
        var left = new MorphRect(x + top, top + 2 * progress, satellite, height - 4 * progress);
        var right = new MorphRect(x + top + (satellite + 5) * progress, top,
            size.Width - 2 * top - (satellite + 5) * progress, height);
        var (first, second) = IslandShapeMorph.Outline(left, right, progress, points);
        using var context = splitOutline.Open();
        Write(points[..first], context);
        Write(points.Slice(first, second), context);
    }

    private static void Write(ReadOnlySpan<MorphPoint> path, StreamGeometryContext context)
    {
        if (path.IsEmpty) return;
        context.BeginFigure(new Point(path[0].X, path[0].Y), true, true);
        for (int i = 1; i < path.Length; i++)
            context.LineTo(new Point(path[i].X, path[i].Y), true, false);
    }

    private void UpdateNotch(double left, double width, double height)
    {
        const double tangent = .5522847498;
        var (shoulder, bottom) = IslandShape.NotchCorners(width, height);
        double right = left + width;
        double shoulderControl = shoulder * (1 - tangent);
        double bottomControl = bottom * (1 - tangent);
        figure.StartPoint = new Point(left, 0);
        Line(0, right, 0);
        Bend(1, right - shoulder * tangent, 0, right - shoulder, shoulderControl, right - shoulder, shoulder);
        Line(2, right - shoulder, height - bottom);
        Bend(3, right - shoulder, height - bottomControl, right - shoulder - bottomControl, height, right - shoulder - bottom, height);
        Line(4, left + shoulder + bottom, height);
        Bend(5, left + shoulder + bottomControl, height, left + shoulder, height - bottomControl, left + shoulder, height - bottom);
        Line(6, left + shoulder, shoulder);
        Bend(7, left + shoulder, shoulderControl, left + shoulder * tangent, 0, left, 0);
    }

    private void Line(int index, double x, double y) => ((LineSegment)figure.Segments[index]).Point = new Point(x, y);

    private void Bend(int index, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        var segment = (BezierSegment)figure.Segments[index];
        segment.Point1 = new Point(x1, y1);
        segment.Point2 = new Point(x2, y2);
        segment.Point3 = new Point(x3, y3);
    }

    private static DependencyProperty RegisterDimension(string name) =>
        DependencyProperty.Register(name, typeof(double), typeof(IslandBody),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
}
