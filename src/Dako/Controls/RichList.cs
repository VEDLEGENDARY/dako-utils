using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Dako.Icons;
using Dako.Motion;

namespace Dako.Controls;

internal sealed record RichRow(string Label, Icon Symbol, Brush? Swatch = null, ImageSource? Thumbnail = null,
    string? Detail = null, string? Badge = null, double? Fraction = null, bool Pulse = false, FrameworkElement? Custom = null);

internal sealed class RichList<T, TKey> : ListBox where T : class where TKey : notnull
{
    private readonly ObservableCollection<T> rows = [];
    private readonly Func<T, TKey> key;
    private readonly IEqualityComparer<TKey> comparer;

    internal RichList(Func<T, TKey> key, Func<T, RichRow>? render = null) : this(key, render, null) { }

    internal RichList(Func<T, TKey> key, Func<T, RichRow>? render, IEqualityComparer<TKey>? comparer)
    {
        this.key = key;
        this.comparer = comparer ?? EqualityComparer<TKey>.Default;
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
        SelectionAdorner.Track(this, () => SelectedItem is { } item
            ? ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem : null, clip: true);
    }

    internal void Reconcile(IReadOnlyList<T> desired)
    {
        var selected = SelectedItem as T;
        var selections = SelectionMode == SelectionMode.Single ? null : SelectedItems.OfType<T>().Select(key).ToHashSet(comparer);
        KeyedRows.Update(rows, desired, key, comparer);
        if (selections is { Count: > 0 })
        {
            var current = SelectedItems.OfType<T>().ToHashSet();
            foreach (var row in rows)
                if (selections.Contains(key(row)) && current.Add(row)) SelectedItems.Add(row);
        }
        else if (selected is not null && SelectionMode == SelectionMode.Single)
        {
            var selectedKey = key(selected);
            SelectedItem = rows.FirstOrDefault(row => comparer.Equals(key(row), selectedKey));
        }
    }

    private sealed class Presenter(Func<T, RichRow> build) : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not T item) return null;
            var data = build(item);
            if (data.Custom is not null) return data.Custom;
            var icon = data.Thumbnail is { } bitmap
                ? (FrameworkElement)new Image { Source = bitmap, Width = 24, Height = 24, Stretch = Stretch.Uniform }
                : data.Swatch is { } color
                    ? new Border { Width = 16, Height = 16, Background = color }
                    : IconRegistry.Create(data.Symbol, 16, "Label.Secondary");
            var row = new DockPanel();
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            if (data.Badge is { } badge)
            {
                var pill = new Border { Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center, Child = Label(badge) };
                pill.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
                pill.SetResourceReference(Border.BackgroundProperty, "Fill.Control");
                DockPanel.SetDock(pill, Dock.Right);
                row.Children.Add(pill);
            }
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(Label(data.Label));
            if (data.Detail is { } detail)
            {
                var secondary = Label(detail);
                secondary.SetResourceReference(FrameworkElement.StyleProperty, "Type.Caption");
                secondary.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
                lines.Children.Add(secondary);
            }
            if (data.Fraction is { } fraction)
            {
                var size = new ProgressBar { Minimum = 0, Maximum = 1, Value = Math.Clamp(fraction, 0, 1), Height = 3,
                    IsHitTestVisible = false, Focusable = false };
                size.SetResourceReference(FrameworkElement.StyleProperty, "Surface.Progress");
                lines.Children.Add(size);
            }
            row.Children.Add(lines);
            if (data.Pulse) row.Loaded += Pulse;
            return row;

            static TextBlock Label(string text) => new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };

            void Pulse(object sender, RoutedEventArgs args)
            {
                row.Loaded -= Pulse;
                if (row.IsVisible) MotionEffects.Pulse(row);
            }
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

        internal static void Track(Selector owner, Func<FrameworkElement?> selected, bool clip = false)
        {
            SelectionAdorner? outline = null;
            AdornerLayer? layer = null;
            owner.Loaded += (_, _) =>
            {
                layer = AdornerLayer.GetAdornerLayer(owner);
                if (layer is null) return;
                outline = new SelectionAdorner(owner);
                layer.Add(outline);
                owner.LayoutUpdated += Layout;
                Reposition();
            };
            owner.Unloaded += (_, _) =>
            {
                owner.LayoutUpdated -= Layout;
                if (outline is not null) layer?.Remove(outline);
                outline = null;
                layer = null;
            };
            owner.SelectionChanged += (_, args) => { if (args.OriginalSource == owner) Reposition(); };
            if (clip)
                owner.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Reposition(snap: true)));

            void Layout(object? sender, EventArgs args) => Reposition();
            void Reposition(bool snap = false)
            {
                if (outline is null) return;
                var bounds = selected() is { ActualWidth: > 0, ActualHeight: > 0 } item && owner.IsAncestorOf(item)
                    ? item.TransformToAncestor(owner).TransformBounds(new Rect(item.RenderSize))
                    : Rect.Empty;
                if (clip && !bounds.IsEmpty) bounds.Intersect(new Rect(owner.RenderSize));
                outline.Indicator.Move(bounds, snap);
            }
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => canvas;
        protected override Size MeasureOverride(Size constraint) { canvas.Measure(constraint); return canvas.DesiredSize; }
        protected override Size ArrangeOverride(Size finalSize) { canvas.Arrange(new Rect(finalSize)); return finalSize; }
    }
