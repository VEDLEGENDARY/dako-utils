using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class SelectionPill : Border
{
    private readonly SpringDriver horizontal;
    private readonly SpringDriver vertical;
    private readonly TranslateTransform position = new();
    private Rect target = Rect.Empty;
    private double scrollOffset;

    public SelectionPill()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        RenderTransform = position;
        horizontal = new SpringDriver(0, Tokens.Glide, value => position.X = value, .05);
        vertical = new SpringDriver(0, Tokens.Glide, value => position.Y = value - scrollOffset, .05);
        Unloaded += (_, _) => Hide();
    }

    internal void Move(Rect bounds, bool snap = false)
    {
        if (bounds.IsEmpty) { Hide(); return; }
        if (target == bounds && !snap) return;
        bool first = target.IsEmpty;
        target = bounds;
        Width = bounds.Width;
        Height = bounds.Height;
        Visibility = Visibility.Visible;
        if (first || snap || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
        {
            horizontal.SnapTo(bounds.X);
            vertical.SnapTo(bounds.Y);
            if (!first && !snap && Theme.Environment.Motion == MotionLevel.Calm) MotionEffects.Enter(this);
        }
        else
        {
            horizontal.To(bounds.X);
            vertical.To(bounds.Y);
        }
    }

    internal void Scroll(double offset)
    {
        scrollOffset = offset;
        position.Y = vertical.Value - offset;
    }

    private void Hide()
    {
        Visibility = Visibility.Collapsed;
        horizontal.Dispose();
        vertical.Dispose();
        target = Rect.Empty;
    }
}
