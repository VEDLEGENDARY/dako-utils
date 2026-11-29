using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Motion;

namespace Dako;

internal sealed class SwitcherGallery : ListBox
{
    private static readonly DependencyProperty RevealOffsetProperty = DependencyProperty.Register(
        "RevealOffset", typeof(double), typeof(SwitcherGallery), new PropertyMetadata(0d, (owner, change) =>
            ((SwitcherGallery)owner).viewer?.ScrollToVerticalOffset((double)change.NewValue)));

    private readonly SpringDriver horizontal;
    private readonly SpringDriver vertical;
    private readonly TranslateTransform position = new();
    private ScrollViewer? viewer;
    private Border? highlight;
    private Border? highlightTint;
    private Rect target = Rect.Empty;
    private bool teleport;

    internal SwitcherGallery()
    {
        var frame = new FrameworkElementFactory(typeof(Grid));
        frame.SetValue(ClipToBoundsProperty, true);
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.Name = "Viewport";
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, false);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        frame.AppendChild(scroll);
        var overlay = new FrameworkElementFactory(typeof(Canvas));
        overlay.SetValue(IsHitTestVisibleProperty, false);
        var selection = new FrameworkElementFactory(typeof(Border));
        selection.Name = "SelectionFrame";
        selection.SetValue(Border.CornerRadiusProperty, new CornerRadius(18));
        selection.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        selection.SetValue(VisibilityProperty, Visibility.Collapsed);
        selection.SetResourceReference(Border.BorderBrushProperty, "Selection.Stroke");
        var tint = new FrameworkElementFactory(typeof(Border));
        tint.Name = "SelectionTint";
        tint.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        tint.SetValue(OpacityProperty, .16);
        tint.SetResourceReference(Border.BackgroundProperty, "Accent");
        selection.AppendChild(tint);
        overlay.AppendChild(selection);
        frame.AppendChild(overlay);
        Template = new ControlTemplate(typeof(ListBox)) { VisualTree = frame };
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        HorizontalAlignment = HorizontalAlignment.Center;
        PreviewMouseWheel += (_, _) => StopReveal();
        horizontal = new SpringDriver(0, Spring.Select, value => position.X = value, .05);
        vertical = new SpringDriver(0, Spring.Select, MoveVertical, .05);
        Loaded += (_, _) =>
        {
            LayoutUpdated += TrackSelection;
            Theme.Environment.Changed += ApplyContrast;
            ApplyContrast();
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= TrackSelection;
            Theme.Environment.Changed -= ApplyContrast;
            StopReveal();
            horizontal.Dispose();
            vertical.Dispose();
            target = Rect.Empty;
        };
    }

    public override void OnApplyTemplate()
    {
        if (viewer is not null)
            viewer.ScrollChanged -= OnScrollChanged;
        base.OnApplyTemplate();
        viewer = Template.FindName("Viewport", this) as ScrollViewer;
        highlight = Template.FindName("SelectionFrame", this) as Border;
        highlightTint = Template.FindName("SelectionTint", this) as Border;
        if (viewer is not null)
            viewer.ScrollChanged += OnScrollChanged;
        if (highlight is not null)
            highlight.RenderTransform = position;
        target = Rect.Empty;
        ApplyContrast();
    }

    private void ApplyContrast()
    {
        bool highContrast = Theme.Environment.HighContrast;
        if (highlightTint is not null)
            highlightTint.Visibility = highContrast ? Visibility.Collapsed : Visibility.Visible;
        foreach (var item in Items)
            if (item is SwitcherTile tile)
                tile.ApplyContrast(highContrast);
    }

    internal void Select(int index, bool wrap = false)
    {
        teleport = wrap;
        SelectedIndex = index;
        UpdateHighlight();
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs args)
    {
        base.OnSelectionChanged(args);
        UpdateHighlight();
    }

    private void TrackSelection(object? sender, EventArgs args) => UpdateHighlight();
    private void OnScrollChanged(object sender, ScrollChangedEventArgs args) => MoveVertical(vertical.Value);
    private void MoveVertical(double value) => position.Y = value - (viewer?.VerticalOffset ?? 0);

    private void UpdateHighlight()
    {
        if (highlight is null || viewer is null) return;
        if (SelectedItem is not SwitcherTile card)
        {
            highlight.Visibility = Visibility.Collapsed;
            horizontal.Dispose();
            vertical.Dispose();
            target = Rect.Empty;
            return;
        }
        if (!card.IsLoaded || card.ActualWidth <= 0 || !viewer.IsAncestorOf(card)) return;
        var next = card.TransformToAncestor(viewer).TransformBounds(new Rect(card.RenderSize));
        next.Offset(0, viewer.VerticalOffset);
        if (next == target) return;

        bool snap = target.IsEmpty || target.Size != next.Size || teleport;
        bool fade = teleport && !target.IsEmpty && Theme.Environment.MotionOn;
        teleport = false;
        target = next;
        highlight.Width = next.Width;
        highlight.Height = next.Height;
        highlight.Visibility = Visibility.Visible;
        if (snap)
        {
            horizontal.SnapTo(next.X);
            vertical.SnapTo(next.Y);
            highlight.BeginAnimation(OpacityProperty, fade
                ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(60)) { FillBehavior = FillBehavior.Stop }
                : null);
        }
        else
        {
            horizontal.To(next.X);
            vertical.To(next.Y);
        }
    }

    internal void Reveal(bool animate)
    {
        if (SelectedItem is not SwitcherTile card || viewer is null || !IsVisible) return;
        UpdateLayout();
        if (!viewer.IsAncestorOf(card)) return;
        var bounds = card.TransformToAncestor(viewer).TransformBounds(new Rect(card.RenderSize));
        double from = viewer.VerticalOffset;
        double to = Math.Clamp(from + (bounds.Top < 0 ? bounds.Top - SwitcherTile.Gap / 2 :
            Math.Max(0, bounds.Bottom + SwitcherTile.Gap / 2 - viewer.ViewportHeight)), 0, viewer.ScrollableHeight);
        StopReveal();
        if (!animate || !Theme.Environment.MotionOn || Math.Abs(to - from) < 1)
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
