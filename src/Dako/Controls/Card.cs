using System.Windows;
using System.Windows.Controls;

namespace Dako.Controls;

internal sealed class Card : Border
{
    public Card() => Style = ControlTheme.Get("InsetCardStyle");

    internal static Card Group(params UIElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                var rule = new Border { Height = 1, Margin = new Thickness(12, 0, 12, 0) };
                rule.SetResourceReference(BackgroundProperty, "Separator");
                stack.Children.Add(rule);
            }
            stack.Children.Add(new Border { MinHeight = 36, Child = rows[i] });
        }
        return new Card { Child = stack, Padding = new Thickness(12, 0, 12, 0) };
    }
}

internal sealed class KeyCap : Border
{
    internal KeyCap(string label)
    {
        var text = new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(5, 1, 5, 1);
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;
        SetResourceReference(BackgroundProperty, "Fill.Control");
        SetResourceReference(BorderBrushProperty, "Separator");
        Child = text;
    }
}
