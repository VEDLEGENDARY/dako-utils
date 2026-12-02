using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Motion;
using Dako.Controls;

namespace Dako;

internal sealed class SwitcherGallery : ListBox
{
    private static readonly DependencyProperty RevealOffsetProperty = DependencyProperty.Register(
        "RevealOffset", typeof(double), typeof(SwitcherGallery), new PropertyMetadata(0d, (owner, change) =>
            ((SwitcherGallery)owner).viewer?.ScrollToVerticalOffset((double)change.NewValue)));

    private ScrollViewer? viewer;
    private SelectionPill? highlight;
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
        var selection = new FrameworkElementFactory(typeof(SelectionPill));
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
            highlight?.Move(Rect.Empty);
            target = Rect.Empty;
        };
    }

    public override void OnApplyTemplate()
    {
        if (viewer is not null)
            viewer.ScrollChanged -= OnScrollChanged;
        base.OnApplyTemplate();
        viewer = Template.FindName("Viewport", this) as ScrollViewer;
        highlight = Template.FindName("SelectionFrame", this) as SelectionPill;
        highlightTint = Template.FindName("SelectionTint", this) as Border;
        if (viewer is not null)
            viewer.ScrollChanged += OnScrollChanged;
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
    private void OnScrollChanged(object sender, ScrollChangedEventArgs args) => highlight?.Scroll(viewer?.VerticalOffset ?? 0);

    private void UpdateHighlight()
    {
        if (highlight is null || viewer is null) return;
        if (SelectedItem is not SwitcherTile card)
        {
            highlight.Move(Rect.Empty);
            target = Rect.Empty;
            return;
        }
        if (!card.IsLoaded || card.ActualWidth <= 0 || !viewer.IsAncestorOf(card)) return;
        var next = card.TransformToAncestor(viewer).TransformBounds(new Rect(card.RenderSize));
        next.Offset(0, viewer.VerticalOffset);
        if (next == target) return;

        bool snap = target.IsEmpty || target.Size != next.Size || teleport;
        bool fade = teleport && !target.IsEmpty;
        teleport = false;
        target = next;
        highlight.Scroll(viewer.VerticalOffset);
        highlight.Move(next, snap);
        if (fade) MotionEffects.Enter(highlight);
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
        if (!animate || (Theme.Environment.Motion != Dako.Motion.MotionLevel.Full) || Math.Abs(to - from) < 1)
        {
            viewer.ScrollToVerticalOffset(to);
            return;
        }
        SetValue(RevealOffsetProperty, to);
        MotionEffects.Apply(this, RevealOffsetProperty, SpringAnimation.Bake(Tokens.Glide, from, to, tolerance: .2));
    }

    private void StopReveal()
    {
        if (viewer is null || !HasAnimatedProperties) return;
        SetValue(RevealOffsetProperty, viewer.VerticalOffset);
        MotionEffects.Apply(this, RevealOffsetProperty, null);
    }
}
