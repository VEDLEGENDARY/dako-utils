using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCompactAgent : Button
{
    internal const double MinimumRoom = 44;
    private const double GlyphSize = 14;
    private readonly TextBlock reading = new() { FontSize = 15, FontWeight = FontWeights.Medium, Foreground = Brushes.White };
    private readonly double readingInset;
    private readonly double markWidth;
    private (int Length, string Culture, double Dpi)? measured;
    private double preferredWidth;
    private const double CameraPadding = 6;

    internal IslandCompactAgent(double cameraWidth, double height, Func<double, double, double> inset, Action open)
    {
        Height = height;
        Visibility = Visibility.Collapsed;
        Style = OverlayHost.ShellStyle("IslandDownloadFileButton");
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cameraWidth) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var mark = CreateMark(inset);
        markWidth = mark.Margin.Left + mark.Width;
        body.Children.Add(mark);
        Typography.SetNumeralAlignment(reading, FontNumeralAlignment.Tabular);
        readingInset = inset(15 * .72, 0);
        var fit = new Viewbox { Child = reading, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(CameraPadding, 0, readingInset, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(fit, 2);
        body.Children.Add(fit);
        Content = body;
        Click += (_, _) => open();
        AutomationProperties.SetName(this, Text("IslandAgents"));
    }

    internal static Path CreateMark(Func<double, double, double> inset) => new()
    {
        Width = GlyphSize, Height = GlyphSize, Stretch = Stretch.Uniform, Stroke = Brushes.White,
        StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round, Data = Geometry.Parse("M2,4 L6,7 2,10 M8,10 H12"),
        Margin = new Thickness(inset(GlyphSize + 4, (GlyphSize + 4) / 2), 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left
    };

    internal double Update(IslandAgentTurn oldest, DateTime now)
    {
        string value = Clock(now.ToUniversalTime() - oldest.StartedUtc);
        reading.Text = value;
        AutomationProperties.SetItemStatus(this, oldest.Provider + ", " + value);
        ToolTip = oldest.Provider + ", " + value;
        var culture = CultureInfo.CurrentUICulture;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var layout = (value.Length, culture.Name, dpi);
        if (measured == layout) return preferredWidth;
        measured = layout;
        string sample = string.Concat(value.Select(character => char.IsDigit(character) ? '0' : character));
        var face = new Typeface(FontFamily, FontStyle, FontWeights.Medium, FontStretch);
        double width = new FormattedText(sample, culture, FlowDirection, face, 15,
            Brushes.White, dpi).WidthIncludingTrailingWhitespace;
        preferredWidth = Math.Clamp(Math.Ceiling(Math.Max(width + readingInset, markWidth) + CameraPadding), MinimumRoom, 80);
        return preferredWidth;
    }

    internal static string Clock(TimeSpan elapsed)
    {
        long seconds = (long)Math.Max(0, elapsed.TotalSeconds);
        return seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
    }
}
