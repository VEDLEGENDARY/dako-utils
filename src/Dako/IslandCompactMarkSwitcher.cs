using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako;

internal sealed class IslandCompactMarkSwitcher
{
    private readonly Grid marks;
    private FrameworkElement? current;

    internal IslandCompactMarkSwitcher(Grid marks)
    {
        this.marks = marks;
        Reset();
        marks.IsVisibleChanged += (_, _) => { if (!marks.IsVisible) Reset(); };
        marks.Unloaded += (_, _) => Reset();
    }

    internal void Show(FrameworkElement next)
    {
        if (current == next) return;
        var previous = current;
        current = next;
        if (!marks.IsVisible || !marks.IsLoaded || Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive)
        {
            Reset();
            return;
        }
        if (previous is not null) MotionEffects.Opacity(previous, 0);
        MotionEffects.Opacity(next, 1);
        if (Theme.Environment.Motion != MotionLevel.Full) return;

        var shift = next.RenderTransform as TranslateTransform ?? new TranslateTransform();
        next.RenderTransform = shift;
        double from = shift.X;
        MotionEffects.Apply(shift, TranslateTransform.XProperty,
            SpringAnimation.Bake(Tokens.Settle, Math.Abs(from) < .05 ? -4 : from, 0));
    }

    private void Reset()
    {
        foreach (FrameworkElement mark in marks.Children)
        {
            MotionEffects.Apply(mark, UIElement.OpacityProperty, null);
            mark.Opacity = mark == current ? 1 : 0;
            if (mark.RenderTransform is TranslateTransform shift)
                MotionEffects.Apply(shift, TranslateTransform.XProperty, null);
        }
    }
}
