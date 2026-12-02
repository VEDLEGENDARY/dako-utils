using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako;

internal sealed class MonitorGraph
{
    private readonly Path line;
    private readonly TextBlock label;
    private readonly Border scale;
    private readonly TextBlock scaleText;
    private readonly Path scaleLine;

    internal MonitorGraph(string title, Color color)
    {
        label = new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 12 };
        line = new Path { Stroke = new SolidColorBrush(color), StrokeThickness = 1.7 };
        var surface = new Canvas { Width = 300, Height = 38, ClipToBounds = true };
        surface.Children.Add(line);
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
        line.Data = BuildGeometry(history, limit);
        scaleText.Text = scaleLabel ?? "";
        scale.Visibility = scaleLine.Visibility = scaleLabel is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal static StreamGeometry BuildGeometry(IEnumerable<double?> history, double limit)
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
                    context.BeginFigure(point, false, false);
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
                points = 0;
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
