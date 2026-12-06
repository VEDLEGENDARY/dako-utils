using System;
using System.Linq;
using Dako.Controls;
using Dako.Motion;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako;

internal sealed class CaptureRegion
{
    private const int Draw = -2, Move = -1;
    private readonly Grid root;
    private readonly Canvas guide;
    private readonly Rectangle box;
    private readonly Rectangle outline = new() { StrokeThickness = 4, IsHitTestVisible = false };
    private readonly System.Drawing.Rectangle physical;
    private readonly CaptureSelectionMode mode;
    private readonly Action<Rect> done;
    private readonly RectangleGeometry full = new();
    private readonly RectangleGeometry cutout = new();
    private readonly Rectangle[] handles = new Rectangle[8];
    private readonly RollingText dimensions = new(fontSize: 12, lineHeight: 17, announceChanges: false);
    private readonly Border size = new() { Padding = new Thickness(7, 3, 7, 3) };
    private readonly Action<Point, double, double>? loupe;
    private readonly SpringDriver[] cutoutMotion;
    private readonly SpringDriver bubbleX;
    private readonly SpringDriver bubbleY;
    private readonly TranslateTransform bubble = new();
    private System.Drawing.Rectangle[] windowBounds = [];
    private Point pointer;
    private bool snapped;
    private readonly Button capture;
    private Rect current = Rect.Empty;
    private Rect initial = Rect.Empty;
    private Point? origin;
    private int operation;
    private bool pan;

    internal CaptureRegion(Grid root, Canvas guide, Rectangle box, System.Drawing.Rectangle physical, Action<Rect> done,
        Action<Point, double, double>? loupe = null, CaptureSelectionMode mode = CaptureSelectionMode.Confirm)
    {
        this.root = root;
        this.guide = guide;
        this.box = box;
        this.physical = physical;
        this.mode = mode;
        this.done = done;
        this.loupe = loupe;
        cutoutMotion = Enumerable.Range(0, 4).Select(_ => new SpringDriver(0, Tokens.Tap, _ => DrawCutout(), .15)).ToArray();
        bubbleX = new SpringDriver(0, Tokens.Glide, value => bubble.X = value, .2);
        bubbleY = new SpringDriver(0, Tokens.Glide, value => bubble.Y = value, .2);
        root.Unloaded += (_, _) =>
        {
            foreach (var axis in cutoutMotion) axis.Dispose();
            bubbleX.Dispose(); bubbleY.Dispose();
        };

        box.Fill = Brushes.Transparent;
        box.SetResourceReference(Shape.StrokeProperty, "Focus.Stroke");
        outline.SetResourceReference(Shape.StrokeProperty, "Glass.PlateSolid");
        var dim = new Path
        {
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, cutout)
        };
        dim.SetResourceReference(Shape.FillProperty, "Capture.Dim");
        guide.Children.Insert(0, dim);
        guide.Children.Insert(1, outline);
        for (int i = 0; i < handles.Length; i++)
        {
            var handle = new Rectangle { Width = 10, Height = 10, StrokeThickness = 2, RadiusX = 2, RadiusY = 2 };
            handle.SetResourceReference(Shape.StrokeProperty, "Focus.Stroke");
            handle.SetResourceReference(Shape.FillProperty, "Glass.PlateSolid");
            handles[i] = handle;
            guide.Children.Add(handle);
        }
        size.Child = dimensions;
        size.RenderTransform = bubble;
        size.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        size.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        if (root.TryFindResource("Label.Primary") is Brush ink) dimensions.Ink = ink;
        guide.Children.Add(size);
        capture = new Button
        {
            Content = ShellStrings.Text(mode == CaptureSelectionMode.Point ? "CapturePickColorTitle" : "CaptureAction"),
            Style = OverlayHost.ShellStyle("ShellButton"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(10),
            IsEnabled = false
        };
        capture.IsEnabledChanged += (_, _) => UpdateCapturePalette();
        UpdateCapturePalette();
        capture.Click += (_, _) => Capture();
        root.Children.Add(capture);

        root.Focusable = true;
        root.Loaded += (_, _) => root.Focus();
        root.SizeChanged += (_, _) => DrawGuide();
        root.MouseLeftButtonDown += Start;
        root.MouseMove += Update;
        root.MouseLeftButtonUp += Stop;
        root.LostMouseCapture += (_, _) => origin = null;
        root.PreviewKeyDown += (_, args) =>
        {
            var modifiers = Keyboard.Modifiers;
            if (root.IsKeyboardFocused && (modifiers is ModifierKeys.None or ModifierKeys.Shift) &&
                Nudge(args.Key, modifiers == ModifierKeys.Shift))
            {
                args.Handled = true;
            }
            else if (args.Key == Key.Enter)
            {
                Capture();
                args.Handled = true;
            }
            else if (args.Key == Key.Space && !args.IsRepeat && !capture.IsKeyboardFocused)
            {
                pan = !pan;
                root.Cursor = pan && IsValid ? Cursors.SizeAll : Cursors.Cross;
                args.Handled = true;
            }
        };
        DrawGuide();
    }

    private const int MinimumPixels = 6;
    private bool PointOnly => mode == CaptureSelectionMode.Point;
    private Int32Rect SelectionPixels => CaptureSelection.ToPixels(current, root.RenderSize, physical.Size, PointOnly);
    private bool IsValid => PointOnly ? !SelectionPixels.IsEmpty : IsLargeEnough(SelectionPixels);

    private static bool IsLargeEnough(Int32Rect pixels) => pixels.Width >= MinimumPixels && pixels.Height >= MinimumPixels;

    internal bool Nudge(Key key, bool resize)
    {
        var (dx, dy) = key switch
        {
            Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0)
        };
        if ((dx == 0 && dy == 0) || origin is not null || root.ActualWidth <= 0 || root.ActualHeight <= 0 ||
            physical.Width < (PointOnly ? 1 : MinimumPixels) || physical.Height < (PointOnly ? 1 : MinimumPixels)) return false;

        var pixels = SelectionPixels;
        if (PointOnly ? pixels.IsEmpty : !IsLargeEnough(pixels))
        {
            int w = PointOnly ? 1 : Math.Max(MinimumPixels, physical.Width / 4);
            int h = PointOnly ? 1 : Math.Max(MinimumPixels, physical.Height / 4);
            pixels = new Int32Rect((physical.Width - w) / 2, (physical.Height - h) / 2, w, h);
        }
        if (resize && !PointOnly)
        {
            pixels.Width = Math.Clamp(pixels.Width + dx, MinimumPixels, physical.Width - pixels.X);
            pixels.Height = Math.Clamp(pixels.Height + dy, MinimumPixels, physical.Height - pixels.Y);
        }
        else
        {
            pixels.X = Math.Clamp(pixels.X + dx, 0, physical.Width - pixels.Width);
            pixels.Y = Math.Clamp(pixels.Y + dy, 0, physical.Height - pixels.Height);
        }

        double sx = root.ActualWidth / physical.Width, sy = root.ActualHeight / physical.Height;
        current = new Rect(pixels.X * sx, pixels.Y * sy, pixels.Width * sx, pixels.Height * sy);
        pointer = new Point((pixels.X + pixels.Width - .5) * sx, (pixels.Y + pixels.Height - .5) * sy);
        loupe?.Invoke(pointer, root.ActualWidth, root.ActualHeight);
        DrawGuide();
        return true;
    }

    private void UpdateCapturePalette()
    {
        capture.SetResourceReference(Control.BackgroundProperty, capture.IsEnabled ? "Accent" : "Glass.PlateSolid");
        capture.SetResourceReference(Control.ForegroundProperty, capture.IsEnabled ? "Accent.Text" : "Label.Disabled");
    }

    private void Capture()
    {
        if (IsValid) done(current);
    }

    private void Start(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(root);
        if (PointOnly)
        {
            current = new Rect(Clamp(point), new Size());
            Capture();
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2 && IsValid && current.Contains(point))
        {
            Capture();
            return;
        }
        operation = OperationAt(point);
        origin = pointer = point;
        initial = current;
        snapped = false;
        windowBounds = WindowCatalog.Snapshot().Select(window => WindowService.Bounds(window.Handle))
            .Where(bounds => !bounds.IsEmpty && physical.IntersectsWith(bounds)).ToArray();
        root.Focus();
        root.CaptureMouse();
        e.Handled = true;
    }

    private void Update(object sender, MouseEventArgs e)
    {
        var point = pointer = e.GetPosition(root);
        loupe?.Invoke(point, root.ActualWidth, root.ActualHeight);
        if (PointOnly)
        {
            current = new Rect(Clamp(point), new Size());
            DrawGuide();
            return;
        }
        if (origin is not { } from)
        {
            root.Cursor = CursorFor(OperationAt(point));
            return;
        }
        bool square = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        current = operation switch
        {
            Move => new Rect(Math.Clamp(initial.X + point.X - from.X, 0, Math.Max(0, root.ActualWidth - initial.Width)),
                Math.Clamp(initial.Y + point.Y - from.Y, 0, Math.Max(0, root.ActualHeight - initial.Height)),
                initial.Width, initial.Height),
            Draw => Between(from, point, square),
            _ => Resize(point, square)
        };
        if (mode == CaptureSelectionMode.Confirm && !square && operation == Draw && (Keyboard.Modifiers & ModifierKeys.Alt) == 0)
            current = SnapEdges(current);
        DrawGuide();
    }

    private void Stop(object sender, MouseButtonEventArgs e)
    {
        if (origin is null) return;
        Update(sender, e);
        origin = null;
        root.ReleaseMouseCapture();
        root.Cursor = CursorFor(OperationAt(e.GetPosition(root)));
        e.Handled = true;
        if (mode == CaptureSelectionMode.Release) Capture();
    }

    private Rect SnapEdges(Rect bounds)
    {
        double dx = root.ActualWidth / Math.Max(1, physical.Width), dy = root.ActualHeight / Math.Max(1, physical.Height);
        double left = bounds.Left, top = bounds.Top, right = bounds.Right, bottom = bounds.Bottom;
        foreach (var window in windowBounds)
        {
            var frame = new Rect(new Point((window.Left - physical.Left) * dx, (window.Top - physical.Top) * dy),
                new Size(window.Width * dx, window.Height * dy));
            if (!bounds.IntersectsWith(frame)) continue;
            left = Magnet(left, frame.Left); right = Magnet(right, frame.Right);
            top = Magnet(top, frame.Top); bottom = Magnet(bottom, frame.Bottom);
        }
        var adjusted = new Rect(Clamp(new Point(left, top)), Clamp(new Point(right, bottom)));
        bool locked = adjusted != bounds;
        if (locked && !snapped) MotionEffects.Enter(outline);
        snapped = locked;
        return adjusted;

        static double Magnet(double value, double edge) => Math.Abs(value - edge) <= 5 ? edge : value;
    }

    private Rect Resize(Point point, bool square)
    {
        int x = operation switch { 0 or 6 or 7 => -1, 2 or 3 or 4 => 1, _ => 0 };
        int y = operation switch { 0 or 1 or 2 => -1, 4 or 5 or 6 => 1, _ => 0 };
        if (x != 0 && y != 0)
            return Between(new Point(x < 0 ? initial.Right : initial.Left, y < 0 ? initial.Bottom : initial.Top), point, square);
        point = Clamp(point);
        if (square)
        {
            var anchor = x != 0
                ? new Point(x < 0 ? initial.Right : initial.Left, initial.Top)
                : new Point(initial.Left, y < 0 ? initial.Bottom : initial.Top);
            double length = x != 0 ? Math.Abs(point.X - anchor.X) : Math.Abs(point.Y - anchor.Y);
            return Between(anchor, x != 0 ? new Point(point.X, anchor.Y + length) : new Point(anchor.X + length, point.Y), true);
        }
        return new Rect(new Point(x < 0 ? point.X : initial.Left, y < 0 ? point.Y : initial.Top),
            new Point(x > 0 ? point.X : initial.Right, y > 0 ? point.Y : initial.Bottom));
    }

    private Rect Between(Point from, Point to, bool square)
    {
        to = Clamp(to);
        if (square)
        {
            var delta = to - from;
            int x = delta.X < 0 ? -1 : 1, y = delta.Y < 0 ? -1 : 1;
            double length = Math.Min(Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)),
                Math.Min(x > 0 ? root.ActualWidth - from.X : from.X, y > 0 ? root.ActualHeight - from.Y : from.Y));
            to = new Point(from.X + x * length, from.Y + y * length);
        }
        return new Rect(from, to);
    }

    private Point Clamp(Point point) => new(Math.Clamp(point.X, 0, root.ActualWidth), Math.Clamp(point.Y, 0, root.ActualHeight));

    private int OperationAt(Point point)
    {
        if (!IsValid) return Draw;
        if (pan) return Move;
        for (int i = 0; i < handles.Length; i++)
        {
            var hit = Handle(i);
            if (Math.Abs(hit.X - point.X) <= 5 && Math.Abs(hit.Y - point.Y) <= 5) return i;
        }
        return current.Contains(point) ? Move : Draw;
    }

    private static Cursor CursorFor(int operation) => operation switch
    {
        0 or 4 => Cursors.SizeNWSE,
        2 or 6 => Cursors.SizeNESW,
        1 or 5 => Cursors.SizeNS,
        3 or 7 => Cursors.SizeWE,
        Move => Cursors.SizeAll,
        _ => Cursors.Cross
    };

    private Point Handle(int i)
    {
        double midX = current.Left + current.Width / 2, midY = current.Top + current.Height / 2;
        return i switch
        {
            0 => current.TopLeft, 1 => new Point(midX, current.Top), 2 => current.TopRight,
            3 => new Point(current.Right, midY), 4 => current.BottomRight, 5 => new Point(midX, current.Bottom),
            6 => current.BottomLeft, _ => new Point(current.Left, midY)
        };
    }

    private void DrawGuide()
    {
        full.Rect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var area = current.IsEmpty ? new Rect() : current;
        if (PointOnly && !current.IsEmpty)
        {
            area.Inflate(8, 8);
            area.Intersect(full.Rect);
        }
        var values = (area.X, area.Y, area.Width, area.Height);
        bool moving = root.IsLoaded && root.IsVisible && origin is not null && Theme.Environment.Motion == MotionLevel.Full;
        SetAxis(cutoutMotion[0], values.X, moving);
        SetAxis(cutoutMotion[1], values.Y, moving);
        SetAxis(cutoutMotion[2], values.Width, moving);
        SetAxis(cutoutMotion[3], values.Height, moving);
        outline.Visibility = box.Visibility = current.IsEmpty || PointOnly ? Visibility.Collapsed : Visibility.Visible;
        if (!current.IsEmpty)
        {
            Canvas.SetLeft(box, current.Left);
            Canvas.SetTop(box, current.Top);
            box.Width = current.Width;
            box.Height = current.Height;
            Canvas.SetLeft(outline, current.Left);
            Canvas.SetTop(outline, current.Top);
            outline.Width = current.Width;
            outline.Height = current.Height;
        }
        var pixels = SelectionPixels;
        bool valid = PointOnly ? !pixels.IsEmpty : IsLargeEnough(pixels);
        capture.IsEnabled = valid;
        size.Visibility = valid && !PointOnly ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < handles.Length; i++)
        {
            var handle = handles[i];
            handle.Visibility = valid && !PointOnly ? Visibility.Visible : Visibility.Collapsed;
            if (!valid || PointOnly) continue;
            var point = Handle(i);
            Canvas.SetLeft(handle, point.X - 5);
            Canvas.SetTop(handle, point.Y - 5);
        }
        if (!valid || PointOnly) return;
        dimensions.Update($"{pixels.Width} × {pixels.Height}", countsDown: false);
        SetAxis(bubbleX, Math.Clamp(pointer.X + 12, 0, Math.Max(0, root.ActualWidth - 112)), moving);
        SetAxis(bubbleY, Math.Clamp(pointer.Y - 25, 0, Math.Max(0, root.ActualHeight - 25)), moving);
    }
    private void DrawCutout() => cutout.Rect = new Rect(cutoutMotion[0].Value, cutoutMotion[1].Value,
        Math.Max(0, cutoutMotion[2].Value), Math.Max(0, cutoutMotion[3].Value));

    private static void SetAxis(SpringDriver axis, double value, bool animate)
    {
        if (animate) axis.To(value);
        else axis.SnapTo(value);
    }
}
