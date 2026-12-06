using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed record ScreenSelectionResult(BitmapSource Image, Drawing.Rectangle Pixels);

internal static class ScreenSelection
{
    internal static async Task<ScreenSelectionResult?> Select(Forms.Screen display, bool pointOnly, CancellationToken cancellation,
        bool confirm = false)
    {
        var bounds = display.Bounds;
        var screenshot = pointOnly ? ScreenCapture.Grab(bounds) : await GraphicsCapture.GrabDisplayAsync(display, cancellation);
        cancellation.ThrowIfCancellationRequested();
        return await Show(screenshot, bounds, pointOnly, confirm, cancellation);
    }

    internal static async Task<ScreenSelectionResult?> Show(BitmapSource screenshot, Drawing.Rectangle bounds, bool pointOnly,
        bool confirm, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var completed = new TaskCompletionSource<ScreenSelectionResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = OverlayHost.Create(ShellStrings.Text(pointOnly ? "CapturePickColorTitle" : "CaptureSelectAreaTitle"), true, 600, 350);
        OverlayHost.ExcludeFromCapture(window);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Cursor = Cursors.Cross;
        var root = new Grid { ClipToBounds = true };
        root.Children.Add(new Image { Source = screenshot, Stretch = Stretch.Fill });
        var guide = new Canvas { IsHitTestVisible = false };
        root.Children.Add(guide);
        var box = new Rectangle { StrokeThickness = 2 };
        box.SetResourceReference(Shape.StrokeProperty, "Focus.Stroke");
        box.SetResourceReference(Shape.FillProperty, "ShellSelection");
        guide.Children.Add(box);
        var label = new TextBlock
        {
            Text = ShellStrings.Text(pointOnly ? "CapturePickColorHint" : "CaptureSelectAreaHint"),
            Foreground = Dako.ThemeInk.Primary, Background = Dako.ThemeInk.Plate, Padding = new Thickness(8),
            Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap
        };
        root.Children.Add(label);
        var loupe = pointOnly || confirm ? MakeMagnifier(guide, screenshot) : null;
        WindowStateHelper.PlacePhysical(window, bounds);
        window.Content = root;
        void Done(Rect area)
        {
            var pixels = ToPixels(area, root.RenderSize, bounds.Size, pointOnly);
            if (!pixels.IsEmpty && (pointOnly || pixels.Width >= 6 && pixels.Height >= 6))
            {
                completed.TrySetResult(Crop(screenshot, pixels, bounds.Location));
                window.Close();
            }
        }
        if (confirm && !pointOnly)
        {
            label.Text = ShellStrings.Text("CaptureRegionConfirmHint");
            new CaptureRegion(root, guide, box, bounds, Done, loupe);
        }
        else
        {
            Point? start = null;
            root.MouseLeftButtonDown += (_, args) =>
            {
                var point = args.GetPosition(root);
                if (pointOnly)
                    Done(new Rect(point, new Size()));
                else
                {
                    start = point;
                    root.CaptureMouse();
                }
            };
            root.MouseMove += (_, args) =>
            {
                var point = args.GetPosition(root);
                loupe?.Invoke(point, root.ActualWidth, root.ActualHeight);
                if (start is { } origin)
                {
                    Canvas.SetLeft(box, Math.Min(point.X, origin.X));
                    Canvas.SetTop(box, Math.Min(point.Y, origin.Y));
                    box.Width = Math.Abs(point.X - origin.X);
                    box.Height = Math.Abs(point.Y - origin.Y);
                }
            };
            root.MouseLeftButtonUp += (_, args) =>
            {
                if (start is not { } origin) return;
                start = null;
                root.ReleaseMouseCapture();
                Done(new Rect(origin, args.GetPosition(root)));
            };
        }
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                window.Close();
            }
        };
        window.Closed += (_, _) => completed.TrySetResult(null);
        using var close = cancellation.Register(() => window.Dispatcher.BeginInvoke(() =>
        {
            if (!completed.Task.IsCompleted)
                window.Close();
        }));
        window.Show();
        WindowStateHelper.PlacePhysical(window, bounds);
        window.Activate();
        return await completed.Task;
    }

    internal static Int32Rect ToPixels(Rect area, Size viewport, Drawing.Size pixels, bool pointOnly = false)
    {
        if (area.IsEmpty || viewport.Width <= 0 || viewport.Height <= 0 || pixels.Width <= 0 || pixels.Height <= 0)
            return Int32Rect.Empty;

        double sx = pixels.Width / viewport.Width, sy = pixels.Height / viewport.Height;
        int left = Math.Clamp((int)Math.Floor(Aligned(area.Left * sx)), 0, pixels.Width - 1);
        int top = Math.Clamp((int)Math.Floor(Aligned(area.Top * sy)), 0, pixels.Height - 1);
        if (pointOnly) return new Int32Rect(left, top, 1, 1);
        int right = Math.Clamp((int)Math.Ceiling(Aligned(area.Right * sx)), left + 1, pixels.Width);
        int bottom = Math.Clamp((int)Math.Ceiling(Aligned(area.Bottom * sy)), top + 1, pixels.Height);
        return new Int32Rect(left, top, right - left, bottom - top);

        // A pixel edge round-tripped through DIPs can pick up a tiny floating-point error.
        static double Aligned(double edge)
        {
            double nearest = Math.Round(edge);
            return Math.Abs(edge - nearest) < 1e-7 ? nearest : edge;
        }
    }

    internal static ScreenSelectionResult Crop(BitmapSource screenshot, Int32Rect pixels, Drawing.Point origin)
    {
        var result = new CroppedBitmap(screenshot, pixels);
        result.Freeze();
        return new(result, new(origin.X + pixels.X, origin.Y + pixels.Y, pixels.Width, pixels.Height));
    }

    internal static Action<Point, double, double> MakeMagnifier(Canvas parent, BitmapSource screenshot)
    {
        const int radius = 5;
        const int zoom = 10;
        const int side = radius * 2 + 1;
        const int stride = side * 4;
        const int gridSize = side * zoom;
        var panel = new StackPanel { Background = Dako.ThemeInk.Plate, Visibility = Visibility.Hidden };
        var grid = new Canvas { Width = gridSize, Height = gridSize, ClipToBounds = true };
        var sample = new WriteableBitmap(side, side, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new Image { Source = sample, Width = gridSize, Height = gridSize, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(pixels, BitmapScalingMode.NearestNeighbor);
        grid.Children.Add(pixels);
        for (int i = zoom; i < gridSize; i += zoom)
        {
            grid.Children.Add(new Line { X1 = i, X2 = i, Y2 = gridSize, Stroke = Dako.ThemeInk.Primary, Opacity = .24 });
            grid.Children.Add(new Line { Y1 = i, Y2 = i, X2 = gridSize, Stroke = Dako.ThemeInk.Primary, Opacity = .24 });
        }
        var center = new Rectangle { Width = zoom, Height = zoom, Stroke = Dako.ThemeInk.Primary, StrokeThickness = 1.5 };
        Canvas.SetLeft(center, radius * zoom);
        Canvas.SetTop(center, radius * zoom);
        grid.Children.Add(center);
        panel.Children.Add(grid);
        var value = new TextBlock { Foreground = Dako.ThemeInk.Primary, TextAlignment = TextAlignment.Center };
        panel.Children.Add(value);
        parent.Children.Add(panel);
        var source = new FormatConvertedBitmap(screenshot, PixelFormats.Bgr32, null, 0);
        var buffer = new byte[side * stride];
        var sampleBounds = new Int32Rect(0, 0, side, side);
        int lastX = -1, lastY = -1;

        return (point, width, height) =>
        {
            if (width < 1 || height < 1)
                return;
            var x = Math.Clamp((int)(point.X * source.PixelWidth / width), 0, source.PixelWidth - 1);
            var y = Math.Clamp((int)(point.Y * source.PixelHeight / height), 0, source.PixelHeight - 1);
            if (x == lastX && y == lastY) return;
            lastX = x; lastY = y;
            var left = Math.Max(0, x - radius);
            var top = Math.Max(0, y - radius);
            var crop = new Int32Rect(left, top, Math.Min(source.PixelWidth - 1, x + radius) - left + 1,
                Math.Min(source.PixelHeight - 1, y + radius) - top + 1);
            int destination = (radius + top - y) * stride + (radius + left - x) * 4;
            buffer.AsSpan().Clear();
            source.CopyPixels(crop, buffer, stride, destination);
            for (int row = 0; row < crop.Height; row++)
                for (int column = 0; column < crop.Width; column++)
                    buffer[destination + row * stride + column * 4 + 3] = 255;
            sample.WritePixels(sampleBounds, buffer, stride, 0);
            int middle = radius * stride + radius * 4;
            value.Text = $"#{buffer[middle + 2]:X2}{buffer[middle + 1]:X2}{buffer[middle]:X2}";
            Canvas.SetLeft(panel, Math.Clamp(point.X + 18 > width - gridSize ? point.X - gridSize - 18 : point.X + 18,
                0, Math.Max(0, width - gridSize)));
            Canvas.SetTop(panel, Math.Clamp(point.Y + 18 > height - gridSize - 20 ? point.Y - gridSize - 38 : point.Y + 18,
                0, Math.Max(0, height - gridSize - 20)));
            panel.Visibility = Visibility.Visible;
        };
    }
}

internal static class WindowStateHelper
{
    internal static void PlacePhysical(Window window, Drawing.Rectangle pixels)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        Windows.Win32.PInvoke.SetWindowPos(new Windows.Win32.Foundation.HWND(handle),
            new Windows.Win32.Foundation.HWND(new IntPtr(-1)), pixels.X, pixels.Y, pixels.Width, pixels.Height,
            Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }
}
