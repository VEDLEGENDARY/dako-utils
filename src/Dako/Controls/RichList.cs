using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Dako.Icons;
using Dako.Motion;

namespace Dako.Controls;

internal sealed record RichRow(string Label, Icon Symbol, Brush? Swatch = null, ImageSource? Thumbnail = null);

internal sealed class RichList<T, TKey> : ListBox where T : class where TKey : notnull
{
    private readonly ObservableCollection<T> rows = [];
    private readonly Func<T, TKey> key;
    private SelectionAdorner? outline;
    private AdornerLayer? layer;

    internal RichList(Func<T, TKey> key, Func<T, RichRow>? render = null)
    {
        this.key = key;
        SetResourceReference(StyleProperty, "ShellList");
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(this, true);
        ItemsSource = rows;
        if (render is not null)
        {
            var visual = new FrameworkElementFactory(typeof(ContentPresenter));
            visual.SetBinding(ContentPresenter.ContentProperty, new Binding { Converter = new Presenter(render) });
            ItemTemplate = new DataTemplate { VisualTree = visual };
        }
        Loaded += (_, _) =>
        {
            layer = AdornerLayer.GetAdornerLayer(this);
            if (layer is null) return;
            outline = new SelectionAdorner(this);
            layer.Add(outline);
            LayoutUpdated += Reposition;
            Reposition(null, EventArgs.Empty);
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= Reposition;
            if (outline is not null) layer?.Remove(outline);
            outline = null;
            layer = null;
        };
        SelectionChanged += (_, _) => Reposition(null, EventArgs.Empty);
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Position(snap: true)));
    }

    internal void Reconcile(IReadOnlyList<T> desired)
    {
        var selected = SelectedItem as T;
        var keys = desired.Select(key).ToHashSet();
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!keys.Contains(key(rows[i]))) rows.RemoveAt(i);
        for (int i = 0; i < desired.Count; i++)
        {
            var next = desired[i];
            var nextKey = key(next);
            int before = i;
            while (before < rows.Count && !EqualityComparer<TKey>.Default.Equals(key(rows[before]), nextKey)) before++;
            if (before == rows.Count) rows.Insert(i, next);
            else
            {
                if (before != i) rows.Move(before, i);
                if (!EqualityComparer<T>.Default.Equals(rows[i], next)) rows[i] = next;
            }
        }
        if (selected is not null)
        {
            var selectedKey = key(selected);
            SelectedItem = rows.FirstOrDefault(row => EqualityComparer<TKey>.Default.Equals(key(row), selectedKey));
        }
    }

    private void Reposition(object? sender, EventArgs args) => Position(false);

    private void Position(bool snap)
    {
        if (outline is null) return;
        if (SelectedItem is not { } selected || ItemContainerGenerator.ContainerFromItem(selected) is not ListBoxItem item ||
            item.ActualWidth <= 0 || !IsAncestorOf(item))
        {
            outline.Indicator.Move(Rect.Empty);
            return;
        }
        var bounds = item.TransformToAncestor(this).TransformBounds(new Rect(item.RenderSize));
        var clipped = Rect.Intersect(bounds, new Rect(RenderSize));
        outline.Indicator.Move(clipped, snap);
    }

    private sealed class Presenter(Func<T, RichRow> build) : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not T item) return null;
            var data = build(item);
            var icon = data.Thumbnail is { } bitmap
                ? (FrameworkElement)new Image { Source = bitmap, Width = 24, Height = 24, Stretch = Stretch.Uniform }
                : data.Swatch is { } color
                    ? new Border { Width = 16, Height = 16, Background = color }
                    : IconRegistry.Create(data.Symbol, 16, "Label.Secondary");
            var row = new DockPanel();
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = data.Label, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }

}

internal sealed class SelectionAdorner : Adorner
    {
        private readonly Canvas canvas = new() { ClipToBounds = true };
        internal SelectionPill Indicator { get; } = new() { BorderThickness = new Thickness(1) };

        internal SelectionAdorner(UIElement owner) : base(owner)
        {
            IsHitTestVisible = false;
            Indicator.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
            Indicator.SetResourceReference(Border.BorderBrushProperty, "Selection.Stroke");
            canvas.Children.Add(Indicator);
            AddVisualChild(canvas);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => canvas;
        protected override Size MeasureOverride(Size constraint) { canvas.Measure(constraint); return canvas.DesiredSize; }
        protected override Size ArrangeOverride(Size finalSize) { canvas.Arrange(new Rect(finalSize)); return finalSize; }
    }
