using System;
using Dako.Icons;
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
            Child = Glyph(symbol) });
        var label = new TextBlock { Text = title, Foreground = Dako.ThemeInk.Island, FontSize = 11,
            FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Width = 68, Height = 28, Margin = new Thickness(0, 6, 0, 0) };
        var typeface = new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch);
        var longestWord = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word =>
            new FormattedText(word, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, 11, Dako.ThemeInk.Island, 1).WidthIncludingTrailingWhitespace).DefaultIfEmpty(0).Max();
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
                new FormattedText(word, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, Dako.ThemeInk.Island,
                    VisualTreeHelper.GetDpi(button).PixelsPerDip).WidthIncludingTrailingWhitespace).DefaultIfEmpty(0).Max();
            if (longest > 64) font = 11 * Math.Max(.85, 64 / longest);
            while (font > 9.35)
            {
                var formatted = new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface,
                    font, Dako.ThemeInk.Island, VisualTreeHelper.GetDpi(button).PixelsPerDip)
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

    private static IconMorph Glyph(string symbol)
    {
        var glyph = new IconMorph { Symbol = IconRegistry.ForIsland(symbol), Width = 19, Height = 19 };
        glyph.SetResourceReference(IconMorph.InkProperty, "Island.Label");
        return glyph;
    }

    internal static Image Icon(string symbol, Brush ink) => Dako.Icons.IconRegistry.IslandImage(symbol, ink);
}
