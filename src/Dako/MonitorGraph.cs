using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Dako.Controls;
using Dako.Motion;

namespace Dako;

internal sealed class MonitorGraph
{
    private readonly Path line;
    private readonly Path area;
    private readonly TranslateTransform slide = new();
    private readonly SpringDriver scroll;
    private readonly Line crosshair = new() { StrokeThickness = 1, Visibility = Visibility.Collapsed };
    private readonly RollingText reading = new(fontSize: 11, lineHeight: 14, announceChanges: false);
    private readonly Border bubble;
    private readonly Ellipse peak = new() { Width = 4, Height = 4 };
    private double?[] samples = [];
    private double lastLimit;
    private int hoverIndex = -1;
    private readonly TextBlock label;
    private readonly Border scale;
    private readonly TextBlock scaleText;
    private readonly Path scaleLine;

    internal MonitorGraph(string title, string colorKey)
    {
        label = new TextBlock { Text = title };
        label.SetResourceReference(FrameworkElement.StyleProperty, "Type.Caption");
        line = new Path { StrokeThickness = 1.7 };
        line.SetResourceReference(Shape.StrokeProperty, colorKey);
        peak.SetResourceReference(Shape.FillProperty, colorKey);
        var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        var upper = new GradientStop(Colors.Transparent, 0);
        gradient.GradientStops.Add(upper);
        gradient.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        DependencyPropertyDescriptor.FromProperty(Shape.StrokeProperty, typeof(Path)).AddValueChanged(line, (_, _) =>
        {
            if (line.Stroke is SolidColorBrush ink) upper.Color = ink.Color with { A = 65 };
        });
        area = new Path { Fill = gradient };
        line.RenderTransform = area.RenderTransform = peak.RenderTransform = slide;
        scroll = new SpringDriver(0, Tokens.Glide, v => slide.X = v, .05);
        var surface = new Canvas { Width = 300, Height = 38, ClipToBounds = true, Background = Brushes.Transparent };
        surface.Children.Add(area);
        surface.Children.Add(line);
        surface.Children.Add(peak);
        crosshair.SetResourceReference(Shape.StrokeProperty, "Label.Secondary");
        crosshair.Y2 = surface.Height;
        surface.Children.Add(crosshair);
        bubble = new Border { Child = reading, Padding = new Thickness(4, 1, 4, 1), Visibility = Visibility.Collapsed };
        bubble.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        bubble.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        surface.Children.Add(bubble);
        surface.MouseMove += (_, e) => Scrub(e.GetPosition(surface).X);
        surface.MouseLeave += (_, _) => { hoverIndex = -1; crosshair.Visibility = bubble.Visibility = Visibility.Collapsed; };
        surface.Unloaded += (_, _) => scroll.SnapTo(0);
        surface.IsVisibleChanged += (_, _) => { if (!surface.IsVisible) scroll.SnapTo(0); };
        var frame = new Viewbox { Stretch = Stretch.Fill, Height = 38, Child = surface };
        var plot = new Grid { Height = 38 };
        plot.Children.Add(frame);
        scaleLine = new Path { Stroke = new SolidColorBrush(Color.FromArgb(61, 255, 255, 255)), StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection([2, 3]), Stretch = Stretch.Fill, Height = 1,
            VerticalAlignment = VerticalAlignment.Top, Data = Dako.Icons.IconRegistry.MonitorScaleMark, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        plot.Children.Add(scaleLine);
        scaleText = new TextBlock { FontSize = 9, Foreground = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)),
            Padding = new Thickness(3, 0, 3, 0) };
        scale = new Border { Child = scaleText, CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(230, 35, 35, 35)), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -5, 0, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        plot.Children.Add(scale);
        var stack = new StackPanel { Margin = new Thickness(0, 3, 0, 5) };
        stack.Children.Add(label);
        stack.Children.Add(plot);
        Element = stack;
    }

    internal FrameworkElement Element { get; }

    internal void Set(string text, IEnumerable<double?> history, double limit, string? scaleLabel = null)
    {
        label.Text = text;
        var values = history.TakeLast(45).ToArray();
        if (lastLimit != limit || !values.SequenceEqual(samples))
        {
            bool advanced = samples.Length > 0 && values.Length > 0;
            samples = values;
            lastLimit = limit;
            line.Data = BuildGeometry(values, limit);
            area.Data = BuildGeometry(values, limit, filled: true);
            int high = -1;
            for (int i = 0; i < values.Length; i++)
                if (values[i] is { } value && double.IsFinite(value) && (high < 0 || value > values[high])) high = i;
            peak.Visibility = high < 0 ? Visibility.Collapsed : Visibility.Visible;
            if (high >= 0)
            {
                Canvas.SetLeft(peak, (45 - values.Length + high) * 300 / 44d - 2);
                Canvas.SetTop(peak, 34 - Math.Clamp(values[high]!.Value / Math.Max(1, limit), 0, 1) * 34);
            }
            if (advanced && Element.IsVisible && Element.IsLoaded && Theme.Environment.Motion == MotionLevel.Full &&
                !Theme.Environment.ContrastActive && hoverIndex < 0)
            {
                double speed = scroll.Velocity;
                scroll.SnapTo(scroll.Value + 300 / 44d);
                scroll.To(0, velocity: speed);
            }
            else scroll.SnapTo(0);
        }
        scaleText.Text = scaleLabel ?? "";
        scale.Visibility = scaleLine.Visibility = scaleLabel is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Scrub(double x)
    {
        if (samples.Length == 0) return;
        int index = Math.Clamp((int)Math.Round(x * 44 / 300) - (45 - samples.Length), 0, samples.Length - 1);
        if (index == hoverIndex) return;
        hoverIndex = index;
        scroll.SnapTo(0);
        double track = (45 - samples.Length + index) * 300 / 44d;
        crosshair.X1 = crosshair.X2 = track;
        crosshair.Visibility = bubble.Visibility = Visibility.Visible;
        reading.Update(samples[index]?.ToString("N1", System.Globalization.CultureInfo.CurrentCulture) ?? "—", false);
        Canvas.SetLeft(bubble, Math.Clamp(track + 5, 0, 242));
    }

    internal static StreamGeometry BuildGeometry(IEnumerable<double?> history, double limit, bool filled = false)
    {
        var readings = history.TakeLast(45).ToArray();
        var start = 45 - readings.Length;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var points = 0;
            var previous = new Point();
            var scale = double.IsFinite(limit) ? Math.Max(1, limit) : 1;
            for (var index = 0; index < readings.Length; index++)
            {
                if (readings[index] is not { } value || !double.IsFinite(value))
                {
                    FinishSegment();
                    continue;
                }
                var point = new Point((start + index) * 300 / 44d, 36 - Math.Clamp(value / scale, 0, 1) * 34);
                if (points == 0)
                {
                    if (filled)
                    {
                        context.BeginFigure(new Point(point.X, 38), true, true);
                        context.LineTo(point, true, false);
                    }
                    else context.BeginFigure(point, false, false);
                }
                else
                    context.LineTo(point, true, false);
                previous = point;
                points++;
            }
            FinishSegment();

            void FinishSegment()
            {
                if (points == 1)
                    context.LineTo(new Point(previous.X > 1 ? previous.X - 1 : previous.X + 1, previous.Y), true, false);
                if (filled && points > 0) context.LineTo(new Point(previous.X, 38), true, false);
                points = 0;
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
