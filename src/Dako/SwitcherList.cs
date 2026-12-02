using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class SwitcherList : ListBox
{
    private ScrollViewer? viewer;
    private static readonly DependencyProperty RevealOffsetProperty = DependencyProperty.Register(
        "RevealOffset", typeof(double), typeof(SwitcherList), new PropertyMetadata(0d, (owner, change) =>
            ((SwitcherList)owner).viewer?.ScrollToVerticalOffset((double)change.NewValue)));

    internal SwitcherList()
    {
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.Name = "Viewport";
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, false);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Template = new ControlTemplate(typeof(ListBox)) { VisualTree = scroll };
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(0);
        PreviewMouseWheel += (_, _) => StopReveal();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        viewer = Template.FindName("Viewport", this) as ScrollViewer;
    }

    internal void Reveal(bool animate)
    {
        if (SelectedItem is not SwitcherCard card || viewer is null || !IsVisible) return;
        UpdateLayout();
        if (!viewer.IsAncestorOf(card)) return;
        var bounds = card.TransformToAncestor(viewer).TransformBounds(new Rect(card.RenderSize));
        double from = viewer.VerticalOffset;
        double to = Math.Clamp(from + (bounds.Top < 0 ? bounds.Top - SwitcherCard.Gap / 2 :
            Math.Max(0, bounds.Bottom + SwitcherCard.Gap / 2 - viewer.ViewportHeight)), 0, viewer.ScrollableHeight);
        StopReveal();
        if (!animate || Theme.Environment.Motion != Dako.Motion.MotionLevel.Full || Math.Abs(to - from) < 1)
        {
            viewer.ScrollToVerticalOffset(to);
            return;
        }
        SetValue(RevealOffsetProperty, to);
        var travel = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(150), FillBehavior = FillBehavior.Stop };
        travel.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        travel.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(travel.Duration.TimeSpan), new KeySpline(0, 0, .58, 1)));
        BeginAnimation(RevealOffsetProperty, travel);
    }

    private void StopReveal()
    {
        if (viewer is null || !HasAnimatedProperties) return;
        SetValue(RevealOffsetProperty, viewer.VerticalOffset);
        BeginAnimation(RevealOffsetProperty, null);
    }
}
