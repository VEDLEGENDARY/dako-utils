using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Dako.Icons;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCompactAwake : Button
{
    private readonly TextBlock reading = new() { FontSize = 16, FontWeight = FontWeights.Medium };
    private readonly double cupWidth;
    private readonly double readingInset;
    private (string Value, bool Conditional, string Culture, double Dpi)? displayed;
    private double preferredWing;

    internal IslandCompactAwake(double cameraWidth, double height, Func<double, double, double> inset, Action open)
    {
        Height = height;
        Visibility = Visibility.Collapsed;
        var body = new Grid();
        IslandCompactLayout.Columns(body, cameraWidth);

        var cup = IconRegistry.Create(Icon.Coffee, 20, "Status.Warning");
        cup.HorizontalAlignment = HorizontalAlignment.Left;
        cup.Margin = new Thickness(inset(20, 10), 0, 0, 0);
        cupWidth = cup.Width + cup.Margin.Left;
        body.Children.Add(cup);

        Typography.SetNumeralAlignment(reading, FontNumeralAlignment.Tabular);
        reading.SetResourceReference(TextBlock.ForegroundProperty, "Status.Warning");
        readingInset = inset(16 * .72, 0);
        IslandCompactLayout.Reading(body, reading, readingInset);
        IslandCompactLayout.SetContent(this, body, open);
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
        double width = IslandCompactLayout.Measure(this, this, IslandCompactLayout.DigitShape(value),
            reading.FontSize, FontWeights.Medium);
        preferredWing = Math.Clamp(Math.Ceiling(Math.Max(width + readingInset, cupWidth) + IslandCompactLayout.CameraPadding), 44, 64);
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
