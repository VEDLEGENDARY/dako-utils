using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCompactAwake : Button
{
    private const double CameraPadding = 6;
    private static readonly Brush Yellow = new SolidColorBrush(Color.FromRgb(255, 214, 10));
    private readonly TextBlock reading = new() { FontSize = 16, FontWeight = FontWeights.Medium, Foreground = Yellow };
    private readonly double cupWidth;
    private readonly double readingInset;
    private (string Value, bool Conditional, string Culture, double Dpi)? displayed;
    private double preferredWing;

    internal IslandCompactAwake(double cameraWidth, double height, Func<double, double, double> inset, Action open)
    {
        Height = height;
        Visibility = Visibility.Collapsed;
        Style = OverlayHost.ShellStyle("IslandDownloadFileButton");
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cameraWidth) });
        body.ColumnDefinitions.Add(new ColumnDefinition());

        var cup = IslandControlTile.Icon("awake", Yellow);
        if (cup.Source is DrawingImage source)
        {
            var drawing = (DrawingGroup)source.Drawing.Clone();
            ((GeometryDrawing)drawing.Children[0]).Brush = Yellow;
            drawing.Freeze();
            cup.Source = new DrawingImage(drawing);
        }
        cup.Width = cup.Height = 20;
        cup.HorizontalAlignment = HorizontalAlignment.Left;
        cup.Margin = new Thickness(inset(20, 10), 0, 0, 0);
        cupWidth = cup.Width + cup.Margin.Left;
        body.Children.Add(cup);

        Typography.SetNumeralAlignment(reading, FontNumeralAlignment.Tabular);
        readingInset = inset(16 * .72, 0);
        var fit = new Viewbox
        {
            Child = reading, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(CameraPadding, 0, readingInset, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(fit, 2);
        body.Children.Add(fit);
        Content = body;
        Click += (_, _) => open();
        AutomationProperties.SetName(this, Text("IslandKeepAwake"));
    }

    internal double Update(TimeSpan? remaining, bool conditional)
    {
        string value = CompactText(remaining);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var state = (value, conditional, CultureInfo.CurrentUICulture.Name, dpi);
        if (displayed == state)
            return preferredWing;
        displayed = state;
        reading.Text = value;
        string status = remaining is { } time
            ? string.Format(Text("IslandKeepAwakeEndsIn"), string.Format(Text("IslandTimerMinutes"), MinutesLeft(time)))
            : Text(conditional ? "IslandKeepAwakeWhileCondition" : "IslandKeepAwakeUntilStopped");
        AutomationProperties.SetItemStatus(this, status);
        ToolTip = status;
        var face = new Typeface(FontFamily, FontStyle, FontWeights.Medium, FontStretch);
        string shape = string.Concat(value.Select(character => char.IsDigit(character) ? '0' : character));
        double width = new FormattedText(shape, CultureInfo.CurrentUICulture, FlowDirection, face,
            reading.FontSize, Yellow, dpi).WidthIncludingTrailingWhitespace;
        preferredWing = Math.Clamp(Math.Ceiling(Math.Max(width + readingInset, cupWidth) + CameraPadding), 44, 64);
        return preferredWing;
    }

    internal static string CompactText(TimeSpan? remaining)
    {
        if (remaining is not { } time)
            return "∞";
        int minutes = MinutesLeft(time);
        return minutes >= 60 ? $"{minutes / 60}h{minutes % 60:00}"
            : string.Format(Text("IslandCompactTimerMinutes"), minutes);
    }

    private static int MinutesLeft(TimeSpan time) => Math.Max(1, (int)Math.Ceiling(time.TotalMinutes));
}
