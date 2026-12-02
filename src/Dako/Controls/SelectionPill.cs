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
    private readonly SpringDriver width;
    private readonly SpringDriver height;
    private readonly ScaleTransform scale = new(1, 1);
    private readonly TranslateTransform position = new();
    private Rect target = Rect.Empty;
    private double scrollOffset;

    public SelectionPill()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        var transform = new TransformGroup();
        transform.Children.Add(scale);
        transform.Children.Add(position);
        RenderTransform = transform;
        horizontal = new SpringDriver(0, Tokens.Glide, value => position.X = value, .05);
        vertical = new SpringDriver(0, Tokens.Glide, value => position.Y = value - scrollOffset, .05);
        width = new SpringDriver(0, Tokens.Glide, value => scale.ScaleX = Ratio(value, target.Width), .05);
        height = new SpringDriver(0, Tokens.Glide, value => scale.ScaleY = Ratio(value, target.Height), .05);
        IsVisibleChanged += (_, _) => { if (!IsVisible && !target.IsEmpty) SnapSize(); };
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
        scale.ScaleX = Ratio(width.Value, bounds.Width);
        scale.ScaleY = Ratio(height.Value, bounds.Height);
        Visibility = Visibility.Visible;
        if (first || snap || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
        {
            horizontal.SnapTo(bounds.X);
            vertical.SnapTo(bounds.Y);
            SnapSize();
            if (!first && !snap && Theme.Environment.Motion == MotionLevel.Calm) MotionEffects.Enter(this);
        }
        else
        {
            horizontal.To(bounds.X);
            vertical.To(bounds.Y);
            width.To(bounds.Width);
            height.To(bounds.Height);
        }
    }

    internal void Scroll(double offset)
    {
        scrollOffset = offset;
        position.Y = vertical.Value - offset;
    }

    private static double Ratio(double value, double size) => size > 0 ? Math.Max(0, value / size) : 1;

    private void SnapSize()
    {
        width.SnapTo(target.Width);
        height.SnapTo(target.Height);
    }

    private void Hide()
    {
        Visibility = Visibility.Collapsed;
        horizontal.Dispose();
        vertical.Dispose();
        width.Dispose();
        height.Dispose();
        target = Rect.Empty;
    }
}
