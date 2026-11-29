using System;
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
    private readonly Action<Rect> done;
    private readonly RectangleGeometry full = new();
    private readonly RectangleGeometry cutout = new();
    private readonly Rectangle[] handles = new Rectangle[8];
    private readonly TextBlock size = new() { FontSize = 12, Padding = new Thickness(7, 3, 7, 3) };
    private readonly Button capture;
    private Rect current = Rect.Empty;
    private Rect initial = Rect.Empty;
    private Point? origin;
    private int operation;
    private bool pan;

    internal CaptureRegion(Grid root, Canvas guide, Rectangle box, System.Drawing.Rectangle physical, Action<Rect> done)
    {
        this.root = root;
        this.guide = guide;
        this.box = box;
        this.physical = physical;
        this.done = done;

        box.Fill = Brushes.Transparent;
        box.SetResourceReference(Shape.StrokeProperty, "Focus.Stroke");
        outline.SetResourceReference(Shape.StrokeProperty, "Glass.PlateSolid");
        var dim = new Path
        {
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, cutout),
            Fill = new SolidColorBrush(Color.FromArgb(89, 0, 0, 0))
        };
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
        size.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
        size.SetResourceReference(TextBlock.BackgroundProperty, "Glass.PlateSolid");
        guide.Children.Add(size);
        capture = new Button
        {
            Content = ShellStrings.Text("CaptureAction"),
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
            if (args.Key == Key.Enter)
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

    private bool IsValid => !current.IsEmpty && current.Width >= 6 && current.Height >= 6;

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
        if (e.ClickCount == 2 && IsValid && current.Contains(point))
        {
            Capture();
            return;
        }
        operation = OperationAt(point);
        origin = point;
        initial = current;
        root.Focus();
        root.CaptureMouse();
        e.Handled = true;
    }

    private void Update(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(root);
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
        cutout.Rect = current.IsEmpty ? new Rect() : current;
        outline.Visibility = box.Visibility = current.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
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
        bool valid = IsValid;
        capture.IsEnabled = valid;
        size.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < handles.Length; i++)
        {
            var handle = handles[i];
            handle.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            if (!valid) continue;
            var point = Handle(i);
            Canvas.SetLeft(handle, point.X - 5);
            Canvas.SetTop(handle, point.Y - 5);
        }
        if (!valid) return;
        int width = (int)Math.Round(current.Width * physical.Width / Math.Max(1, root.ActualWidth));
        int height = (int)Math.Round(current.Height * physical.Height / Math.Max(1, root.ActualHeight));
        size.Text = $"{width} × {height}";
        Canvas.SetLeft(size, Math.Min(current.Left, Math.Max(0, root.ActualWidth - 100)));
        Canvas.SetTop(size, current.Bottom + 30 < root.ActualHeight ? current.Bottom + 6 : Math.Max(0, current.Top - 28));
    }
}
