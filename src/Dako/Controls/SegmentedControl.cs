using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class SegmentedControl : ListBox
{
    private readonly TranslateTransform selectionOffset = new();
    private readonly SpringDriver motion;
    private FrameworkElement? selection;
    private FrameworkElement? segments;

    public SegmentedControl()
    {
        Style = ControlTheme.Get("SegmentedStyle");
        motion = new SpringDriver(0, Spring.Select, value => selectionOffset.X = value, .05);
        Loaded += (_, _) => UpdateSelection(snap: true);
        Unloaded += (_, _) => motion.SnapTo(motion.Value);
    }

    public override void OnApplyTemplate()
    {
        if (segments is not null)
            segments.SizeChanged -= SegmentsSizeChanged;
        base.OnApplyTemplate();
        selection = GetTemplateChild("PART_Selection") as FrameworkElement;
        segments = GetTemplateChild("PART_Segments") as FrameworkElement;
        if (selection is not null)
            selection.RenderTransform = selectionOffset;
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
            motion.SnapTo(0);
            return;
        }
        selection.Width = segments.ActualWidth / Items.Count;
        var offset = selection.Width * SelectedIndex;
        if (snap || Theme.Environment.HighContrast)
            motion.SnapTo(offset);
        else
            motion.To(offset);
    }
}
