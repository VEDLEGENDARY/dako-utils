using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class SegmentedControl : ListBox
{
    private readonly TranslateTransform selectionOffset = new();
    private readonly SpringDriver leading;
    private readonly SpringDriver trailing;
    private readonly ScaleTransform stretch = new(1, 1);
    private double width;
    private FrameworkElement? selection;
    private FrameworkElement? segments;

    public SegmentedControl()
    {
        Style = ControlTheme.Get("SegmentedStyle");
        leading = new SpringDriver(0, Tokens.Glide, _ => Position(), .05);
        trailing = new SpringDriver(0, Tokens.Settle, _ => Position(), .05);
        IsVisibleChanged += (_, _) => { if (!IsVisible) UpdateSelection(snap: true); };
        Loaded += (_, _) => UpdateSelection(snap: true);
        Unloaded += (_, _) => UpdateSelection(snap: true);
    }

    public override void OnApplyTemplate()
    {
        if (segments is not null)
            segments.SizeChanged -= SegmentsSizeChanged;
        base.OnApplyTemplate();
        selection = GetTemplateChild("PART_Selection") as FrameworkElement;
        segments = GetTemplateChild("PART_Segments") as FrameworkElement;
        if (selection is not null)
        {
            var transform = new TransformGroup();
            transform.Children.Add(stretch);
            transform.Children.Add(selectionOffset);
            selection.RenderTransform = transform;
        }
        if (segments is not null)
            segments.SizeChanged += SegmentsSizeChanged;
        UpdateSelection(snap: true);
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        UpdateSelection(snap: !IsLoaded);
        base.OnSelectionChanged(e);
    }

    protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(e);
        UpdateSelection(snap: true);
    }

    private void SegmentsSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSelection(snap: true);

    private void UpdateSelection(bool snap)
    {
        if (selection is null || segments is null)
            return;
        bool visible = SelectedIndex >= 0 && Items.Count > 0 && segments.ActualWidth > 0;
        selection.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            leading.SnapTo(0);
            trailing.SnapTo(0);
            return;
        }
        selection.Width = width = segments.ActualWidth / Items.Count;
        double offset = width * SelectedIndex;
        if (snap || Theme.Environment.ContrastActive || Theme.Environment.Motion != MotionLevel.Full)
        {
            leading.SnapTo(offset);
            trailing.SnapTo(offset);
        }
        else
        {
            leading.To(offset);
            trailing.To(offset);
        }
    }
    private void Position()
    {
        if (width <= 0) return;
        double front = leading.Value, back = trailing.Value;
        selectionOffset.X = Math.Min(front, back);
        stretch.ScaleX = 1 + Math.Abs(front - back) / width;
    }
}
