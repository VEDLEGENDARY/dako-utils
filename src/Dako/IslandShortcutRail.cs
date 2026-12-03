using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandShortcutRail : ScrollViewer
{
    private readonly LinearGradientBrush edgeMask = new();
    private readonly GradientStop leading = new(Colors.White, 0);
    private readonly GradientStop leadingInner = new(Colors.White, 0);
    private readonly GradientStop trailingInner = new(Colors.White, 1);
    private readonly GradientStop trailing = new(Colors.White, 1);
    private bool beyondStart;
    private bool beyondEnd;
    private bool connected;

    internal IslandShortcutRail(IReadOnlyList<FrameworkElement> tiles, double width, double height)
    {
        Width = width;
        HorizontalAlignment = HorizontalAlignment.Center;
        int capacity = Math.Max(1, (int)Math.Floor((width + 8) / 84));
        int neededRows = Math.Max(1, (int)Math.Ceiling(tiles.Count / (double)capacity));
        int rows = Math.Min(neededRows, Math.Max(1, (int)Math.Floor((height + 8) / 82)));
        Height = rows * 74 + (rows - 1) * 8;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        PanningMode = PanningMode.HorizontalOnly;
        PreviewMouseWheel += (_, args) =>
        {
            if (ScrollableWidth <= 0) return;
            ScrollToHorizontalOffset(HorizontalOffset - args.Delta);
            args.Handled = true;
        };
        Padding = new Thickness(0);
        edgeMask.StartPoint = new Point(0, 0);
        edgeMask.EndPoint = new Point(1, 0);
        edgeMask.GradientStops.Add(leading);
        edgeMask.GradientStops.Add(leadingInner);
        edgeMask.GradientStops.Add(trailingInner);
        edgeMask.GradientStops.Add(trailing);
        OpacityMask = edgeMask;
        ScrollChanged += (_, _) => UpdateFade();
        SizeChanged += (_, _) => UpdateFade(animate: false);
        Loaded += (_, _) =>
        {
            if (!connected) SystemParameters.StaticPropertyChanged += PreferenceChanged;
            connected = true;
            UpdateFade(animate: false);
        };
        Unloaded += (_, _) =>
        {
            if (connected) SystemParameters.StaticPropertyChanged -= PreferenceChanged;
            connected = false;
            StopFade();
        };
        if (tiles.Count <= capacity * rows)
        {
            var stack = new StackPanel { Width = width };
            for (int row = 0, index = 0; row < rows; row++)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, row == 0 ? 0 : 8, 0, 0) };
                int count = Math.Min(capacity, tiles.Count - index);
                for (int column = 0; column < count; column++, index++)
                {
                    tiles[index].Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0);
                    line.Children.Add(tiles[index]);
                }
                stack.Children.Add(line);
            }
            Content = stack;
        }
        else
        {
            var grid = new Grid();
            for (int row = 0; row < rows; row++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(row == rows - 1 ? 74 : 82) });
            int columns = (int)Math.Ceiling(tiles.Count / (double)rows);
            for (int column = 0; column < columns; column++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(column == columns - 1 ? 76 : 84) });
            for (int index = 0; index < tiles.Count; index++)
            {
                tiles[index].Margin = new Thickness(0);
                tiles[index].HorizontalAlignment = HorizontalAlignment.Left;
                tiles[index].VerticalAlignment = VerticalAlignment.Top;
                Grid.SetRow(tiles[index], index % rows);
                Grid.SetColumn(tiles[index], index / rows);
                grid.Children.Add(tiles[index]);
            }
            Content = grid;
        }
    }

    private void UpdateFade(bool animate = true)
    {
        double length = Math.Min(.5, 16 / Math.Max(1, ActualWidth));
        leadingInner.Offset = length;
        trailingInner.Offset = 1 - length;
        bool start = HorizontalOffset > 1;
        bool end = HorizontalOffset + ViewportWidth < ExtentWidth - 1;
        if (start != beyondStart || !animate) Retarget(leading, start, animate);
        if (end != beyondEnd || !animate) Retarget(trailing, end, animate);
        beyondStart = start;
        beyondEnd = end;
    }

    private void Retarget(GradientStop stop, bool fade, bool animate)
    {
        var current = stop.Color;
        // Only alpha matters in an opacity mask.
        var target = fade ? Colors.Transparent : Colors.White;
        stop.BeginAnimation(GradientStop.ColorProperty, null);
        stop.Color = target;
        if (!animate || !IsLoaded || Theme.Environment.Motion != Dako.Motion.MotionLevel.Full || current == target) return;
        var frames = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(.18), FillBehavior = FillBehavior.Stop };
        frames.KeyFrames.Add(new DiscreteColorKeyFrame(current, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        frames.KeyFrames.Add(new SplineColorKeyFrame(target, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(.18)), new KeySpline(0, 0, .58, 1)));
        stop.BeginAnimation(GradientStop.ColorProperty, frames);
    }

    private void StopFade()
    {
        leading.BeginAnimation(GradientStop.ColorProperty, null);
        trailing.BeginAnimation(GradientStop.ColorProperty, null);
    }

    private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(() => { if (connected && Theme.Environment.Motion != Dako.Motion.MotionLevel.Full) StopFade(); });
    }
}
