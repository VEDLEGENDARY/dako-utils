using System.Collections.Generic;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;

namespace Dako;

internal sealed class TopBarControlRow : Panel
{
    private UIElement[] priority = [];
    private readonly HashSet<UIElement> shown = [];
    private readonly HashSet<UIElement> hiddenForSpace = [];

    private readonly bool alignRight;
    private readonly UIElement? flexible;
    private readonly double minimumFlexibleWidth;
    private readonly (UIElement Full, UIElement Compact)? alternatives;
    internal double RecoverySpace => 4 / VisualTreeHelper.GetDpi(this).DpiScaleX;
    internal double PreferredWidth { get; private set; }

    internal TopBarControlRow(UIElement[] displayOrder, UIElement[] priority, bool alignRight,
        UIElement? flexible = null, double minimumFlexibleWidth = 0,
        (UIElement Full, UIElement Compact)? alternatives = null)
    {
        this.alignRight = alignRight;
        this.flexible = flexible;
        this.minimumFlexibleWidth = minimumFlexibleWidth;
        this.alternatives = alternatives;
        SetItems(displayOrder, priority);
    }

    internal void SetItems(UIElement[] displayOrder, UIElement[] priority)
    {
        shown.Clear();
        hiddenForSpace.IntersectWith(displayOrder);
        this.priority = priority;
        Children.Clear();
        foreach (var item in displayOrder) Children.Add(item);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = 0, preferredWidth = 0, height = 0, remaining = available.Width;
        bool fullFits = false;
        foreach (var child in priority)
        {
            child.Measure(new Size(double.PositiveInfinity, available.Height));
            if (child.Visibility == Visibility.Collapsed) continue;
            if (alternatives is not { } option || child != option.Compact || option.Full.Visibility == Visibility.Collapsed)
                preferredWidth += child.DesiredSize.Width;
            if (alternatives is { } pair && child == pair.Compact && fullFits) continue;
            double recovery = hiddenForSpace.Contains(child) ? RecoverySpace : 0;
            double fittingWidth = remaining - recovery;
            if (child == flexible && fittingWidth >= minimumFlexibleWidth && child.DesiredSize.Width > fittingWidth)
                child.Measure(new Size(fittingWidth, available.Height));
            if (child.DesiredSize.Width <= fittingWidth)
            {
                if (child == alternatives?.Full) fullFits = true;
                remaining -= child.DesiredSize.Width;
            }
            width += child.DesiredSize.Width;
            height = System.Math.Max(height, child.DesiredSize.Height);
        }
        PreferredWidth = preferredWidth;
        return new Size(System.Math.Min(available.Width, width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        shown.Clear();
        double recoverySpace = RecoverySpace;
        double remaining = final.Width;
        foreach (var item in priority)
        {
            if (item.Visibility == Visibility.Collapsed)
            {
                hiddenForSpace.Remove(item);
                continue;
            }
            if (alternatives is { } pair && item == pair.Compact && shown.Contains(pair.Full))
            {
                hiddenForSpace.Remove(item);
                continue;
            }
            double width = item.DesiredSize.Width;
            double threshold = width + (hiddenForSpace.Contains(item) ? recoverySpace : 0);
            if (threshold > remaining)
            {
                hiddenForSpace.Add(item);
                continue;
            }
            hiddenForSpace.Remove(item);
            shown.Add(item);
            remaining -= width;
        }

        double x = alignRight ? remaining : 0;
        foreach (UIElement child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            bool visible = shown.Contains(child);
            child.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            double width = child.DesiredSize.Width;
            child.Arrange(new Rect(visible ? x : 0, 0, width, final.Height));
            if (visible) x += width;
        }
        return final;
    }
}
