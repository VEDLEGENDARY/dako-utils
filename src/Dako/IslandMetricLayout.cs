using System.Windows.Documents;

namespace Dako;

internal static class IslandMetricLayout
{
    internal static Border Card(UIElement child)
    {
        var card = new Border { Child = child, Padding = new Thickness(12),
            Background = ThemeInk.Brush("Island.Wash.Subtle"), Margin = new Thickness(0, 0, 0, 10) };
        card.SetResourceReference(Border.CornerRadiusProperty, "Radius.MetricCard");
        return card;
    }

    internal static TextBlock Label(string text, double size, FontWeight? weight = null, bool wrap = false) =>
        new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = ThemeInk.Island,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };

    internal static Border Summary(string symbol, string accent, TextBlock primary, TextBlock secondary, IslandNetworkGraph graph)
    {
        var icon = IslandControlTile.Icon(symbol, ThemeInk.Brush(accent));
        icon.Width = icon.Height = 18;
        icon.Margin = new Thickness(0, 8, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        Typography.SetNumeralAlignment(primary, FontNumeralAlignment.Tabular);
        secondary.Opacity = .6;
        secondary.Margin = new Thickness(0, 1, 0, 0);
        var values = new StackPanel { Children = { primary, secondary } };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, values } };
        return Card(new StackPanel { Children = { heading, graph } });
    }

    internal static void AddRow(Panel panel, string title, TextBlock reading, bool wrap = false)
    {
        var label = Label(title, 11, wrap: wrap);
        label.Opacity = .6;
        label.Margin = new Thickness(0, 0, 10, 0);
        var row = new Grid { Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 7, 0, 0),
            Children = { label } };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.AddToColumn(reading, 1);
        panel.Children.Add(row);
    }
}
