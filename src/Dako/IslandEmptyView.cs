using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako;

internal sealed class IslandEmptyView : Panel
{
    private readonly Border glyph;
    private readonly TextBlock copy;
    private readonly bool setup;
    private FrameworkElement? actions;
    private bool horizontal;
    private double groupWidth;
    private double textWidth;
    private double contentHeight;
    private double columnHeight;

    internal IslandEmptyView(Image symbol, string message, double height, bool setup = false, bool warning = false)
    {
        Height = height;
        this.setup = setup;
        symbol.Width = symbol.Height = 26;
        symbol.Margin = new Thickness(0);
        symbol.Opacity = .65;
        glyph = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(13, 255, 255, 255)), Child = symbol };
        copy = new TextBlock { Text = message, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = warning ? new SolidColorBrush(Color.FromRgb(255, 159, 10)) :
                new SolidColorBrush(Color.FromArgb(166, 255, 255, 255)) };
        Children.Add(glyph);
        Children.Add(copy);
    }

    internal FrameworkElement? Actions
    {
        get => actions;
        set
        {
            if (actions is not null)
                Children.Remove(actions);
            actions = value;
            if (actions is not null)
                Children.Add(actions);
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double width = double.IsInfinity(constraint.Width) ? 384 : constraint.Width;
        double available = Math.Max(0, width - 24);
        groupWidth = setup ? Math.Min(360, available) : available;
        glyph.Measure(new Size(56, 56));
        textWidth = Math.Min(setup ? 360 : 250, groupWidth);
        copy.Measure(new Size(textWidth, double.PositiveInfinity));
        actions?.Measure(new Size(groupWidth, double.PositiveInfinity));
        contentHeight = 56 + 12 + copy.DesiredSize.Height + (actions is null ? 0 : 12 + actions.DesiredSize.Height);
        double availableHeight = Math.Max(0, Math.Min(Height, constraint.Height) - 24);
        horizontal = contentHeight > availableHeight;
        if (horizontal)
        {
            double gap = setup ? 16 : 14;
            textWidth = Math.Min(setup ? 360 : 260, Math.Max(0, groupWidth - 56 - gap));
            copy.Measure(new Size(textWidth, double.PositiveInfinity));
            actions?.Measure(new Size(textWidth, double.PositiveInfinity));
            columnHeight = copy.DesiredSize.Height + (actions is null ? 0 : 10 + actions.DesiredSize.Height);
            groupWidth = 56 + gap + textWidth;
            contentHeight = Math.Max(56, columnHeight);
        }
        copy.TextAlignment = horizontal ? TextAlignment.Left : TextAlignment.Center;
        if (actions is not null)
            actions.HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        return new Size(width, contentHeight + 24);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 12 + Math.Max(0, (finalSize.Height - 24 - contentHeight) / 2);
        if (horizontal)
        {
            double left = (finalSize.Width - groupWidth) / 2;
            glyph.Arrange(new Rect(left, top + (contentHeight - 56) / 2, 56, 56));
            double x = left + 56 + (setup ? 16 : 14);
            double y = top + (contentHeight - columnHeight) / 2;
            copy.Arrange(new Rect(x, y, textWidth, copy.DesiredSize.Height));
            actions?.Arrange(new Rect(x, y + copy.DesiredSize.Height + 10, textWidth, actions.DesiredSize.Height));
        }
        else
        {
            glyph.Arrange(new Rect((finalSize.Width - 56) / 2, top, 56, 56));
            copy.Arrange(new Rect((finalSize.Width - textWidth) / 2, top + 68, textWidth, copy.DesiredSize.Height));
            actions?.Arrange(new Rect((finalSize.Width - groupWidth) / 2, top + 80 + copy.DesiredSize.Height,
                groupWidth, actions.DesiredSize.Height));
        }
        return finalSize;
    }
}
