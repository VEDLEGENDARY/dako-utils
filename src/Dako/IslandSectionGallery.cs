using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Dako.Motion;

namespace Dako;

internal sealed class IslandSectionGallery : Grid
{
    private const double TileHeight = 86;
    private const double TileWidth = 92;
    private const double Spacing = 8;
    private const double IndicatorWidth = 12;
    private const double PageBudget = 320;
    private const double Pitch = TileHeight + Spacing;
    private readonly UniformGrid tiles;
    private readonly TranslateTransform offset = new();
    private readonly TranslateTransform parallax = new();
    private readonly SpringDriver travel;
    private readonly SpringDriver backdropTravel;
    private readonly System.Collections.Generic.List<SpringDriver> dots = [];
    private readonly StackPanel indicators = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly int visibleRows;
    private readonly int columns;
    private readonly int positions;
    private int firstRow;
    private bool rowInitialized;
    private int highlightedIndex;
    internal bool Compact { get; }
    internal Button? HighlightedResult => tiles.Children.Count > 0 ? tiles.Children[highlightedIndex] as Button : null;
    internal event Action<Button?>? HighlightChanged;

    internal IslandSectionGallery(UniformGrid tiles, bool compact, double contentWidth, bool highlightCurrent = true,
        string? preferredAccelerator = null, bool filtering = false)
    {
        this.tiles = tiles;
        travel = new SpringDriver(0, Tokens.Glide, value => offset.Y = value, .05);
        backdropTravel = new SpringDriver(0, Tokens.Settle, value => parallax.Y = value, .05);
        Unloaded += (_, _) => StopMotion();
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopMotion(); };
        Compact = compact;
        columns = Math.Max(1, (int)Math.Floor((contentWidth - IndicatorWidth + Spacing) / (TileWidth + Spacing)));
        tiles.Columns = columns;
        int rows = Math.Max(1, (tiles.Children.Count + columns - 1) / columns);
        int fittingRows = (int)Math.Floor((PageBudget + Spacing) / Pitch);
        visibleRows = Math.Min(fittingRows, rows);
        positions = Math.Max(1, rows - visibleRows + 1);
        Height = visibleRows * Pitch - Spacing;
        ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new() { Width = new GridLength(IndicatorWidth) });
        var viewport = new Grid { ClipToBounds = true };
        tiles.VerticalAlignment = VerticalAlignment.Top;
        tiles.Height = rows * Pitch;
        tiles.RenderTransform = offset;
        foreach (UIElement tile in tiles.Children)
            AutomationProperties.SetIsOffscreenBehavior(tile, IsOffscreenBehavior.FromClip);
        var backing = new Border { Height = PageBudget, Width = IndicatorWidth, HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false, Opacity = .06, RenderTransform = parallax };
        backing.SetResourceReference(Border.BackgroundProperty, "Accent");
        viewport.Children.Add(backing);
        var track = new Canvas();
        track.Children.Add(tiles);
        viewport.Children.Add(track);
        viewport.SizeChanged += (_, size) => tiles.Width = Math.Max(0, size.NewSize.Width + Spacing);
        Children.Add(viewport);
        SetColumn(indicators, 1);
        Children.Add(indicators);
        if (positions > 1)
            for (int page = 0; page < positions; page++)
            {
                int destination = page;
                var dot = new PageDot { Style = OverlayHost.ShellStyle("IslandPlainIconButton"),
                    Margin = new Thickness(0, page == 0 ? 0 : 5, 0, 0),
                    Content = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Dako.ThemeInk.Island } };
                var shape = (FrameworkElement)dot.Content;
                var stretch = new ScaleTransform(1, 1);
                shape.RenderTransform = stretch;
                shape.RenderTransformOrigin = new Point(.5, .5);
                dots.Add(new SpringDriver(1, Tokens.Glide, value => stretch.ScaleY = value, .01));
                dot.Click += (_, _) => ShowRow(destination);
                indicators.Children.Add(dot);
            }
        PreviewMouseWheel += (_, args) =>
        {
            if (args.Delta != 0)
                ShowRow(firstRow + (args.Delta < 0 ? 1 : -1));
            args.Handled = true;
        };
        tiles.PreviewGotKeyboardFocus += (_, args) =>
        {
            var focused = args.NewFocus as DependencyObject;
            while (focused is not null && focused is not Button)
                focused = VisualTreeHelper.GetParent(focused);
            int index = focused is UIElement element ? tiles.Children.IndexOf(element) : -1;
            if (index < 0)
                return;
            Highlight(index);
        };
        tiles.PreviewKeyDown += (_, args) =>
        {
            var modifiers = Keyboard.Modifiers;
            if (Keyboard.FocusedElement is not UIElement focused)
                return;
            int index = tiles.Children.IndexOf(focused);
            if (index < 0)
                return;
            if (args.Key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift)
                Navigate(args.Key, filtering, modifiers);
            else if (modifiers != ModifierKeys.None)
                return;
            else if (args.Key == Key.Home)
                Highlight(0);
            else if (args.Key == Key.End)
                Highlight(tiles.Children.Count - 1);
            else if (args.Key is Key.Up or Key.Down || !filtering && args.Key is Key.Left or Key.Right)
                Navigate(args.Key, filtering);
            else
                return;
            args.Handled = true;
            HighlightedResult?.Focus();
        };
        ShowRow(0, animate: false);
        var buttons = tiles.Children.OfType<Button>().ToList();
        int current = string.IsNullOrEmpty(preferredAccelerator) ? -1 :
            buttons.FindIndex(tile => AutomationProperties.GetAcceleratorKey(tile) == preferredAccelerator);
        if (current < 0 && highlightCurrent)
            current = buttons.FindIndex(tile => AutomationProperties.GetItemStatus(tile).Length > 0);
        Highlight(Math.Max(0, current));
    }

    internal void Navigate(Key key, bool filtering, ModifierKeys modifiers = ModifierKeys.None)
    {
        int count = tiles.Children.Count;
        if (count == 0)
            return;
        int next = highlightedIndex;
        if (key == Key.Tab || filtering && key is Key.Up or Key.Down)
        {
            bool backwards = key == Key.Up || key == Key.Tab && modifiers == ModifierKeys.Shift;
            next = (highlightedIndex + (backwards ? count - 1 : 1)) % count;
        }
        else if (!filtering)
        {
            int candidate = key switch { Key.Left => next - 1, Key.Right => next + 1,
                Key.Up => next - columns, Key.Down => next + columns, _ => next };
            bool crossesRow = key == Key.Left && next % columns == 0 || key == Key.Right && next % columns == columns - 1;
            if (!crossesRow && candidate >= 0 && candidate < count)
                next = candidate;
        }
        Highlight(next);
    }

    private void Highlight(int index)
    {
        highlightedIndex = Math.Clamp(index, 0, Math.Max(0, tiles.Children.Count - 1));
        for (int item = 0; item < tiles.Children.Count; item++)
        {
            if (tiles.Children[item] is not Button tile)
                continue;
            bool highlighted = item == highlightedIndex;
            tile.Background = new SolidColorBrush(Color.FromArgb(highlighted ? (byte)31 : (byte)11, 255, 255, 255));
            tile.BorderBrush = highlighted && !SystemParameters.HighContrast
                ? OverlayHost.ShellBrush("ShellAccent")
                : new SolidColorBrush(Color.FromArgb(highlighted ? (byte)140 : SystemParameters.HighContrast ? (byte)102 : (byte)10,
                    255, 255, 255));
        }
        int row = highlightedIndex / columns;
        ShowRow(row < firstRow ? row : row >= firstRow + visibleRows ? row - visibleRows + 1 : firstRow);
        HighlightChanged?.Invoke(HighlightedResult);
    }

    private void ShowRow(int row, bool animate = true)
    {
        int nextRow = Math.Clamp(row, 0, positions - 1);
        if (rowInitialized && nextRow == firstRow) return;
        int priorRow = firstRow;
        rowInitialized = true;
        firstRow = nextRow;
        double target = -firstRow * Pitch;
        bool full = animate && IsVisible && IsLoaded && Theme.Environment.Motion == MotionLevel.Full &&
            !Theme.Environment.ContrastActive;
        if (full)
        {
            travel.To(target);
            backdropTravel.To(-target * .12);
        }
        else
        {
            travel.SnapTo(target);
            backdropTravel.SnapTo(0);
        }
        for (int index = 0; index < tiles.Children.Count; index++)
        {
            var tile = tiles.Children[index];
            bool visible = index / columns >= firstRow && index / columns < firstRow + visibleRows;
            tile.IsHitTestVisible = visible;
            AutomationProperties.SetIsOffscreenBehavior(tile, visible ? IsOffscreenBehavior.FromClip : IsOffscreenBehavior.Offscreen);
            UIElementAutomationPeer.FromElement(tile)?.InvalidatePeer();
        }
        foreach (var (button, index) in indicators.Children.OfType<PageDot>().Select((button, index) => (button, index)))
        {
            var dot = (UIElement)button.Content;
            double nextOpacity = index == firstRow ? .9 : SystemParameters.HighContrast ? .5 : .28;
            if (animate && IsLoaded && IsVisible) MotionEffects.Opacity(dot, nextOpacity);
            else dot.Opacity = nextOpacity;
            if (full) dots[index].To(index == firstRow ? 1.8 : 1);
            else dots[index].SnapTo(1);
        }
        if (priorRow != firstRow && UIElementAutomationPeer.FromElement(this) is GalleryPeer peer)
            peer.RaisePropertyChangedEvent(ScrollPatternIdentifiers.VerticalScrollPercentProperty,
                peer.PercentAt(priorRow), peer.VerticalScrollPercent);
    }

    private void StopMotion()
    {
        travel.SnapTo(-firstRow * Pitch);
        backdropTravel.SnapTo(0);
        foreach (var dot in dots) dot.SnapTo(1);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new GalleryPeer(this);

    private sealed class GalleryPeer(IslandSectionGallery owner) : FrameworkElementAutomationPeer(owner), IScrollProvider
    {
        protected override string GetClassNameCore() => nameof(IslandSectionGallery);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override bool IsControlElementCore() => true;
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Scroll && VerticallyScrollable ? this : base.GetPattern(patternInterface);

        public bool HorizontallyScrollable => false;
        public bool VerticallyScrollable => owner.positions > 1;
        public double HorizontalScrollPercent => ScrollPatternIdentifiers.NoScroll;
        public double HorizontalViewSize => 100;
        public double VerticalScrollPercent => PercentAt(owner.firstRow);
        public double VerticalViewSize => 100d * owner.visibleRows / (owner.visibleRows + owner.positions - 1);
        internal double PercentAt(int row) => VerticallyScrollable ? 100d * row / (owner.positions - 1) : ScrollPatternIdentifiers.NoScroll;

        public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
        {
            if (horizontalAmount != ScrollAmount.NoAmount || !VerticallyScrollable && verticalAmount != ScrollAmount.NoAmount)
                throw new InvalidOperationException();
            int delta = verticalAmount switch
            {
                ScrollAmount.SmallDecrement => -1,
                ScrollAmount.LargeDecrement => -owner.visibleRows,
                ScrollAmount.SmallIncrement => 1,
                ScrollAmount.LargeIncrement => owner.visibleRows,
                ScrollAmount.NoAmount => 0,
                _ => throw new ArgumentOutOfRangeException(nameof(verticalAmount))
            };
            owner.ShowRow(owner.firstRow + delta);
        }

        public void SetScrollPercent(double horizontalPercent, double verticalPercent)
        {
            if (horizontalPercent != ScrollPatternIdentifiers.NoScroll ||
                !VerticallyScrollable && verticalPercent != ScrollPatternIdentifiers.NoScroll)
                throw new InvalidOperationException();
            if (verticalPercent == ScrollPatternIdentifiers.NoScroll) return;
            if (!double.IsFinite(verticalPercent) || verticalPercent is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(verticalPercent));
            owner.ShowRow((int)Math.Round(verticalPercent * (owner.positions - 1) / 100, MidpointRounding.AwayFromZero));
        }
    }

    private sealed class PageDot : Button
    {
    protected override AutomationPeer OnCreateAutomationPeer() => new PageDotPeer(this);
        private sealed class PageDotPeer(PageDot owner) : ButtonAutomationPeer(owner)
        {
            protected override bool IsControlElementCore() => false;
            protected override bool IsContentElementCore() => false;
        }
    }
}
