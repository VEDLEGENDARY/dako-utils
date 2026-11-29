using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako;

internal static class IslandControlTile
{
    internal static Button Create(string symbol, string title, Action action)
    {
        var button = new Button();
        Configure(button, symbol, title, action);
        return button;
    }

    internal static IslandControlToggleTile CreateToggle(string symbol, string title, Action action)
    {
        var button = new IslandControlToggleTile();
        Configure(button, symbol, title, action);
        return button;
    }

    internal static void Configure(Button button, string symbol, string title, Action action)
    {
        var content = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        content.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(19, 255, 255, 255)),
            Child = Icon(symbol, new SolidColorBrush(Color.FromArgb(217, 255, 255, 255))) });
        var label = new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 11,
            FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Width = 68, Height = 28, Margin = new Thickness(0, 6, 0, 0) };
        var typeface = new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch);
        var longestWord = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word =>
            new FormattedText(word, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, 11, Brushes.White, 1).WidthIncludingTrailingWhitespace).DefaultIfEmpty(0).Max();
        // Leave room for WPF's pixel rounding at the wrapped-line boundary.
        if (longestWord > 64) label.FontSize = 11 * Math.Max(.85, 64 / longestWord);
        content.Children.Add(label);
        button.Width = 76;
        button.Height = 74;
        button.Margin = new Thickness(4, 0, 4, 0);
        button.Content = content;
        button.ToolTip = title;
        button.Style = OverlayHost.ShellStyle("IslandControlTile");
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => action();
    }

    internal static void SetTitle(Button button, string title)
    {
        if (button.Content is StackPanel content && content.Children[1] is TextBlock label)
        {
            label.Text = title;
            var typeface = new Typeface(label.FontFamily, label.FontStyle, FontWeights.Medium, label.FontStretch);
            double font = 11;
            var longest = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word =>
                new FormattedText(word, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, Brushes.White,
                    VisualTreeHelper.GetDpi(button).PixelsPerDip).WidthIncludingTrailingWhitespace).DefaultIfEmpty(0).Max();
            if (longest > 64) font = 11 * Math.Max(.85, 64 / longest);
            while (font > 9.35)
            {
                var formatted = new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface,
                    font, Brushes.White, VisualTreeHelper.GetDpi(button).PixelsPerDip)
                    { MaxTextWidth = 68, LineHeight = 13 * font / 11 };
                if (formatted.Height <= 28) break;
                font = Math.Max(9.35, font - .25);
            }
            label.FontSize = font;
            label.LineHeight = 13 * font / 11;
            label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            label.MaxHeight = Math.Min(28, label.LineHeight * 2);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        AutomationProperties.SetName(button, title);
        button.ToolTip = title;
    }

    internal static Image Icon(string symbol, Brush ink)
    {
        var pen = new Pen(ink, 1.4)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var drawing = new DrawingGroup();
        if (symbol == "awake")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 2,4 L 11,4 11,9 Q 11,12 7,12 L 6,12 Q 2,12 2,9 Z M 11,5 L 13,5 C 16,5 16,9 11,9 M 1,14 L 14,14")));
        }
        else if (symbol is "microphone" or "microphoneMuted")
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 5,3 C 5,0 11,0 11,3 L 11,8 C 11,12 5,12 5,8 Z")));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 3,7 L 3,8 C 3,15 13,15 13,8 L 13,7 M 8,13 L 8,16 M 5,16 L 11,16")));
            if (symbol == "microphoneMuted")
                drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,1 L 15,15")));
        }
        else if (symbol == "screenshot")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,5 L 1,1 5,1 M 11,1 L 15,1 15,5 M 15,11 L 15,15 11,15 M 5,15 L 1,15 1,11 M 4,5 L 6,5 7,4 10,4 11,5 13,5 13,12 3,12 3,5 Z")));
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(8, 8.5), 2, 2)));
        }
        else if (symbol == "recording")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(8, 8), 6.5, 6.5)));
            drawing.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(8, 8), 3.5, 3.5)));
        }
        else if (symbol == "stopRecording")
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Combine(new EllipseGeometry(new Point(8, 8), 6.5, 6.5),
                new RectangleGeometry(new Rect(5, 5, 6, 6), .5, .5), GeometryCombineMode.Exclude, null)));
        else if (symbol == "music")
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 6,3 L 14,1 14,11 C 14,15 8,15 8,12 C 8,10 10,9 12,10 L 12,5 8,6 8,13 C 8,17 2,17 2,14 C 2,12 4,11 6,12 Z")));
        else if (symbol == "brightness")
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(8, 8), 3, 3)));
            for (int index = 0; index < 8; index++)
            {
                double angle = index * Math.PI / 4;
                var ray = new LineGeometry(new Point(8 + Math.Cos(angle) * 5, 8 + Math.Sin(angle) * 5),
                    new Point(8 + Math.Cos(angle) * 7, 8 + Math.Sin(angle) * 7));
                drawing.Children.Add(new GeometryDrawing(null, pen, ray));
            }
        }
        else if (symbol == "volume")
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 1,6 L 4,6 8,2 8,14 4,10 1,10 Z")));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 10,5 Q 13,8 10,11 M 12,2 Q 17,8 12,14")));
        }
        else if (symbol == "pause")
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 4,2 L 7,2 7,14 4,14 Z M 10,2 L 13,2 13,14 10,14 Z")));
        else if (symbol == "check")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 2,8 L 6,12 14,3")));
        else if (symbol is "timer" or "stopwatch")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(8, 9), 6, 6)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 6,1 L 10,1 M 8,1 L 8,3 M 8,6 L 8,9 5,11 M 12,3 L 14,1")));
        }
        else if (symbol == "speedTest")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 2,13 A 7,7 0 1 1 14,13 M 8,2 L 8,3 M 2,8 L 3,8 M 13,8 L 14,8 M 3.5,3.5 L 4.5,4.5 M 11.5,4.5 L 12.5,3.5 M 8,10 L 12,6")));
            drawing.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(8, 10), 1.5, 1.5)));
        }
        else if (symbol is "cpu" or "memory")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(3, 3, 10, 10), 1, 1)));
            drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(6, 6, 4, 4), .5, .5)));
            for (int index = 4; index <= 12; index += 4)
                drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse($"M {index},0 L {index},3 M {index},13 L {index},16 M 0,{index} L 3,{index} M 13,{index} L 16,{index}")));
        }
        else if (symbol == "gpu")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,2 L 15,2 15,11 1,11 Z M 5,14 L 11,14 M 8,11 L 8,14 M 3,5 L 6,5 6,8 3,8 Z M 9,5 L 13,5 M 9,8 L 13,8")));
        else if (symbol is "battery" or "batteryExternal")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(1, 4, 12, 8), 1.5, 1.5)));
            drawing.Children.Add(symbol == "batteryExternal"
                ? new GeometryDrawing(ink, null, Geometry.Parse("M 7.5,4.7 L 5,8.6 7,8.6 6.5,11.3 9.5,7.4 7.5,7.4 Z"))
                : new GeometryDrawing(ink, null, new RectangleGeometry(new Rect(3, 6, 8, 4), .5, .5)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 15,6 L 15,10")));
        }
        else if (symbol == "network")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(8, 8), 7, 7)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,8 L 15,8 M 8,1 C 2,5 2,11 8,15 C 14,11 14,5 8,1")));
        }
        else if (symbol == "disk")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 3,2 L 13,2 15,12 15,14 1,14 1,12 Z M 1,11 L 15,11 M 11,12.5 L 12,12.5")));
        else if (symbol == "power")
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 4,1 L 6,1 6,5 10,5 10,1 12,1 12,5 14,5 14,7 Q 14,11 9,12 L 9,16 7,16 7,12 Q 2,11 2,7 L 2,5 4,5 Z")));
        else if (symbol == "panel")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 2,4 L 6,4 8,1 10,4 14,4 Q 15,4 15,6 L 15,13 Q 15,15 13,15 L 3,15 Q 1,15 1,13 L 1,6 Q 1,4 2,4 Z")));
        else if (symbol == "note")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 3,1 L 13,1 Q 15,1 15,3 L 15,13 Q 15,15 13,15 L 3,15 Q 1,15 1,13 L 1,3 Q 1,1 3,1 Z M 4,5 L 12,5 M 4,8 L 12,8 M 4,11 L 9,11")));
        else if (symbol == "command")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 5,5 L 11,5 11,11 5,11 Z M 5,5 L 3,5 C 0,5 0,1 3,1 C 5,1 5,3 5,5 M 11,5 L 11,3 C 11,0 15,0 15,3 C 15,5 13,5 11,5 M 11,11 L 13,11 C 16,11 16,15 13,15 C 11,15 11,13 11,11 M 5,11 L 5,13 C 5,16 1,16 1,13 C 1,11 3,11 5,11")));
        else if (symbol == "calendar")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(1, 3, 14, 12), 2, 2)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,7 L 15,7 M 5,1 L 5,5 M 11,1 L 11,5 M 5,10 L 6,10 M 10,10 L 11,10 M 5,12 L 6,12")));
        }
        else
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 3,1 L 3,15 M 8,1 L 8,15 M 13,1 L 13,15")));
            foreach (var point in new[] { new Point(3, 5), new Point(8, 11), new Point(13, 7) })
                drawing.Children.Add(new GeometryDrawing(Brushes.Black, pen, new EllipseGeometry(point, 1.7, 1.7)));
        }
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 17, Height = 17, IsHitTestVisible = false };
    }
}
