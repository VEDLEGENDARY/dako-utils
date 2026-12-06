using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako;

internal static class IslandCompactLayout
{
    internal const double CameraPadding = 6;

    internal static void Columns(Grid grid, double width) =>
        Columns(grid, new ColumnDefinition { Width = new GridLength(width) }, new ColumnDefinition());

    internal static void Columns(Grid grid, ColumnDefinition center, ColumnDefinition trailing)
    {
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(center);
        grid.ColumnDefinitions.Add(trailing);
    }

    internal static Button Wing(FrameworkElement content, Action open)
    {
        var button = new Button { ClipToBounds = true };
        SetContent(button, content, open);
        return button;
    }

    internal static void SetContent(Button button, FrameworkElement content, Action open)
    {
        button.Style = OverlayHost.ShellStyle("IslandDownloadFileButton");
        button.Content = content;
        button.Click += (_, _) => open();
    }

    internal static void Reading(Grid body, FrameworkElement content, double rightInset)
    {
        var view = new Viewbox { Child = content, StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(CameraPadding, 0, rightInset, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(view, 2);
        body.Children.Add(view);
    }

    internal static string DigitShape(string text) => string.Concat(text.Select(character => char.IsDigit(character) ? '0' : character));

    internal static double Measure(FrameworkElement owner, Control font, string text, double size, FontWeight weight) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, owner.FlowDirection,
            new Typeface(font.FontFamily, font.FontStyle, weight, font.FontStretch), size, ThemeInk.Island,
            VisualTreeHelper.GetDpi(owner).PixelsPerDip).WidthIncludingTrailingWhitespace;
}
