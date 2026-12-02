using System;
using System.Linq;
using Dako.Motion;
using Dako.Material;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandControlsEditor : Expander
{
    private readonly Func<AppSettings> read;
    private readonly Action<AppSettings> save;
    private readonly Func<string, bool> available;
    private readonly Action<string>? setup;
    private readonly StackPanel body = new();

    internal IslandControlsEditor(Func<AppSettings> read, Action<AppSettings> save, Func<string, bool> available, Action<string>? setup = null)
    {
        this.read = read;
        this.save = save;
        this.available = available;
        this.setup = setup;
        Header = Text("Controls");
        Foreground = Dako.ThemeInk.Island;
        Margin = new Thickness(0, 8, 0, 8);
        Content = body;
        Expanded += (_, _) => Render();
        Render();
    }

    private void Render(string? focus = null)
    {
        body.Children.Clear();
        var primary = new[] { "music", "volume", "brightness" };
        var shortcuts = IslandControls.Ordered(read()).Where(id => IslandControls.Supported.Contains(id) && !IslandControls.IsPrimary(id)).ToArray();
        var primaryGrid = new CardGrid(primary.Length);
        foreach (var id in primary) primaryGrid.Children.Add(Card(id, primary.Any(item => !available(item)), reorder: false, focus));
        body.Children.Add(primaryGrid);
        body.Children.Add(new TextBlock { Text = Text("IslandControlShortcuts"), FontSize = 13, FontWeight = FontWeights.Medium,
            Foreground = Dako.ThemeInk.Island, Margin = new Thickness(0, 12, 0, 8) });
        var shortcutGrid = new CardGrid();
        foreach (var id in shortcuts) shortcutGrid.Children.Add(Card(id, shortcuts.Any(item => !available(item)), reorder: true, focus));
        body.Children.Add(shortcutGrid);
    }

    private FrameworkElement Card(string id, bool reservesReason, bool reorder, string? focus)
    {
        var title = IslandControls.Title(id);
        bool enabled = available(id);
        var root = new Grid { Tag = id, ToolTip = enabled ? title : Text("IslandControlUnavailable") };
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var icon = IslandControlTile.Icon(id switch { "keepAwake" => "awake", "commandBar" => "command", "scratchpad" => "note", _ => id }, Dako.ThemeInk.Island);
        icon.Width = icon.Height = 20;
        labels.Children.Add(icon);
        labels.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            Height = 28, LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(0, 8, 0, 0) });
        if (reservesReason)
            labels.Children.Add(new TextBlock { Text = enabled ? " " : Text("IslandControlUnavailable"), FontSize = 10,
                Foreground = !enabled && setup is not null ? new SolidColorBrush(Color.FromRgb(10, 132, 255))
                    : new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)), TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                Height = 39, LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(0, 8, 0, 0) });
        var frame = new Grid { MinHeight = 76 };
        frame.Children.Add(labels);
        var select = new Button { Content = frame, IsEnabled = enabled || setup is not null, Padding = new Thickness(10),
            Style = OverlayHost.ShellStyle("IslandControlEditorBody"), Foreground = Dako.ThemeInk.Island, Tag = id };
        AutomationProperties.SetName(select, title);
        AutomationProperties.SetHelpText(select, enabled ? title : Text("IslandControlUnavailable"));
        root.Children.Add(select);
        ButtonBase included = enabled ? new ToggleButton { Style = OverlayHost.ShellStyle("IslandControlEditorToggle") }
            : new Button { Style = OverlayHost.ShellStyle("IslandControlEditorSetup") };
        included.Width = included.Height = 28;
        included.HorizontalAlignment = HorizontalAlignment.Right;
        included.VerticalAlignment = VerticalAlignment.Top;
        included.IsEnabled = enabled || setup is not null;
        AutomationProperties.SetName(included, enabled ? title : title + " · " + Text("IslandControlUnavailable"));
        AutomationProperties.SetHelpText(included, enabled ? title : Text("IslandControlUnavailable"));
        root.Children.Add(included);
        bool refreshing = false;
        void Refresh()
        {
            bool shown = IslandControls.Shown(read(), id);
            refreshing = true;
            try { if (included is ToggleButton toggle) toggle.IsChecked = shown; }
            finally { refreshing = false; }
            var ink = shown && enabled ? new SolidColorBrush(Color.FromRgb(10, 132, 255))
                : new SolidColorBrush(Color.FromArgb(153, 255, 255, 255));
            icon.Source = IslandControlTile.Icon(id switch { "keepAwake" => "awake", "commandBar" => "command", "scratchpad" => "note", _ => id }, ink).Source;
            included.Content = InclusionMark(shown, enabled, ink, setup is not null);
        }
        bool dragging = false;
        select.Click += (_, _) =>
        {
            if (dragging) return;
            if (!enabled) { setup?.Invoke(id); return; }
            save(IslandControls.Show(read(), id, !IslandControls.Shown(read(), id)));
            Refresh();
        };
        void InclusionChanged(object sender, RoutedEventArgs args)
        {
            if (refreshing) return;
            save(IslandControls.Show(read(), id, ((ToggleButton)included).IsChecked == true));
            Refresh();
        }
        if (included is ToggleButton toggle)
        {
            toggle.Checked += InclusionChanged;
            toggle.Unchecked += InclusionChanged;
        }
        else included.Click += (_, _) => setup?.Invoke(id);
        Refresh();
        if (reorder)
        {
            var menu = new SurfaceContextMenu();
            foreach (var direction in new[] { -1, 1 })
            {
                var item = new MenuItem { Header = Text(direction < 0 ? "IslandControlMoveUp" : "IslandControlMoveDown") };
                item.Click += (_, _) => { Reorder(root, id, () => IslandControls.Move(read(), id, direction)); };
                menu.Items.Add(item);
            }
            root.ContextMenu = menu;
            Point? press = null;
            PaletteDrag? drag = null;
            root.PreviewMouseLeftButtonDown += (_, args) =>
            {
                press = included.IsMouseOver ? null : args.GetPosition(root);
            };
            root.PreviewMouseLeftButtonUp += (_, _) => press = null;
            root.PreviewMouseMove += (_, args) =>
            {
                if (press is not { } origin || args.LeftButton != MouseButtonState.Pressed || root.Parent is not CardGrid grid) return;
                var point = args.GetPosition(root);
                if ((point - origin).Length < SystemParameters.MinimumHorizontalDragDistance) return;
                press = null;
                dragging = true;
                drag = new PaletteDrag(grid, root, args.GetPosition(grid), target =>
                {
                    if (target?.Tag is string destination && destination != id)
                        Reorder(root, id, () => IslandControls.Place(read(), id, destination));
                    Dispatcher.InvokeAsync(() => dragging = false, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    drag = null;
                });
                args.Handled = true;
            };
        }
        if (id == focus) select.Dispatcher.InvokeAsync(() => { if (select.IsLoaded && select.IsVisible) select.Focus(); },
            System.Windows.Threading.DispatcherPriority.Input);
        return root;
    }

    private void Reorder(FrameworkElement from, string id, Func<AppSettings> update)
    {
        if (from.Parent is not Panel previous) return;
        var old = previous.Children.OfType<FrameworkElement>().ToDictionary(child => (string)child.Tag,
            child => child.TranslatePoint(new Point(), body));
        save(update());
        Render(id);
        if (Theme.Environment.Motion == MotionLevel.Off) return;
        body.UpdateLayout();
        if (body.Children[^1] is not Panel next) return;
        foreach (var child in next.Children.OfType<FrameworkElement>())
        {
            if (!old.TryGetValue((string)child.Tag, out var start)) continue;
            var displacement = start - child.TranslatePoint(new Point(), body);
            if (displacement.LengthSquared < 1) continue;
            Move(child, displacement, new Vector(), Tokens.Settle);
            if (Theme.Environment.Motion == MotionLevel.Calm) MotionEffects.Enter(child);
        }
    }

    private static void Move(FrameworkElement child, Vector from, Vector to, Dako.Core.SpringSpec spring)
    {
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive) return;
        var shift = child.RenderTransform as TranslateTransform ?? new TranslateTransform();
        child.RenderTransform = shift;
        shift.X = to.X;
        shift.Y = to.Y;
        MotionEffects.Apply(shift, TranslateTransform.XProperty, SpringAnimation.Bake(spring, from.X, to.X));
        MotionEffects.Apply(shift, TranslateTransform.YProperty, SpringAnimation.Bake(spring, from.Y, to.Y));
    }

    private sealed class PaletteDrag
    {
        private readonly CardGrid parent;
        private readonly FrameworkElement lifted;
        private readonly Point origin;
        private readonly Action<FrameworkElement?> finish;
        private readonly FrameworkElement[] children;
        private readonly Rect[] slot;
        private readonly TranslateTransform position = new();
        private readonly ScaleTransform scale = new(1, 1);
        private readonly int source;
        private int target;
        private bool ended;

        internal PaletteDrag(CardGrid parent, FrameworkElement lifted, Point origin, Action<FrameworkElement?> finish)
        {
            this.parent = parent; this.lifted = lifted; this.origin = origin; this.finish = finish;
            children = parent.Children.OfType<FrameworkElement>().ToArray();
            slot = children.Select(child => new Rect(child.TranslatePoint(new Point(), parent), child.RenderSize)).ToArray();
            source = target = Array.IndexOf(children, lifted);
            var transforms = new TransformGroup();
            transforms.Children.Add(scale);
            transforms.Children.Add(position);
            lifted.RenderTransform = transforms;
            lifted.RenderTransformOrigin = new Point(.5, .5);
            Panel.SetZIndex(lifted, 2);
            if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
            {
                scale.ScaleX = scale.ScaleY = 1.05;
                var raise = SpringAnimation.Bake(Tokens.Glide, 1, 1.05);
                MotionEffects.Apply(scale, ScaleTransform.ScaleXProperty, raise);
                MotionEffects.Apply(scale, ScaleTransform.ScaleYProperty, raise);
            }
            parent.PreviewMouseMove += Follow;
            parent.PreviewMouseLeftButtonUp += Release;
            parent.LostMouseCapture += Lost;
            if (!Mouse.Capture(parent)) End(false);
        }

        private void Follow(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(parent);
            if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
            {
                position.X = p.X - origin.X;
                position.Y = p.Y - origin.Y;
            }
            int next = Array.FindIndex(slot, cell => cell.Contains(p));
            if (next < 0 || next == target) return;
            target = next;
            for (int i = 0; i < children.Length; i++)
            {
                if (i == source) continue;
                int destination = i > source && i <= target ? i - 1 : i < source && i >= target ? i + 1 : i;
                var from = children[i].RenderTransform is TranslateTransform shift ? new Vector(shift.X, shift.Y) : default;
                Move(children[i], from, slot[destination].TopLeft - slot[i].TopLeft, Tokens.Glide);
            }
            e.Handled = true;
        }

        private void Lost(object sender, MouseEventArgs e) { if (ReferenceEquals(e.OriginalSource, parent)) End(false); }
        private void Release(object sender, MouseButtonEventArgs e) { e.Handled = true; End(true); }

        private void End(bool commit)
        {
            if (ended) return;
            ended = true;
            parent.PreviewMouseMove -= Follow;
            parent.PreviewMouseLeftButtonUp -= Release;
            parent.LostMouseCapture -= Lost;
            if (Mouse.Captured == parent) Mouse.Capture(null);
            Panel.SetZIndex(lifted, 0);
            if (!commit || source == target)
                foreach (var child in children) child.RenderTransform = Transform.Identity;
            finish(commit ? children[target] : null);
        }
    }

    private static Image InclusionMark(bool included, bool available, Brush ink, bool setup)
    {
        var pen = new Pen(ink, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(included && available ? ink : null, pen, new EllipseGeometry(new Point(7.5, 7.5), 6, 6)));
        var mark = included && available ? new Pen(Dako.ThemeInk.Island, 1.25) : pen;
        drawing.Children.Add(new GeometryDrawing(null, mark, included && available ? Dako.Icons.IconRegistry.EditorCheckedMark
            : available ? Dako.Icons.IconRegistry.EditorPlusMark : setup ? Dako.Icons.IconRegistry.EditorExternalMark : Dako.Icons.IconRegistry.EditorMinusMark));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 15, Height = 15, IsHitTestVisible = false };
    }

    private sealed class CardGrid(int primaryColumns = 0) : Panel
    {
        private double rowHeight;
        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsFinite(available.Width) ? available.Width : 488;
            int columns = primaryColumns > 0 ? primaryColumns : Math.Max(1, (int)Math.Floor((width + 8) / 124));
            double cell = Math.Max(1, (width - (columns - 1) * 8) / columns);
            rowHeight = 0;
            foreach (UIElement child in Children)
            {
                child.Measure(new Size(cell, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }
            int rows = (int)Math.Ceiling(Children.Count / (double)columns);
            return new Size(width, rows == 0 ? 0 : rows * rowHeight + (rows - 1) * 8);
        }
        protected override Size ArrangeOverride(Size final)
        {
            int columns = primaryColumns > 0 ? primaryColumns : Math.Max(1, (int)Math.Floor((final.Width + 8) / 124));
            double cell = Math.Max(1, (final.Width - (columns - 1) * 8) / columns);
            for (int index = 0; index < Children.Count; index++)
                Children[index].Arrange(new Rect(index % columns * (cell + 8), index / columns * (rowHeight + 8), cell, rowHeight));
            return final;
        }
    }
}
