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
        var completed = new TaskCompletionSource<ScreenSelectionResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = OverlayHost.Create(pointOnly ? "Pick a Color" : "Select an Area", true, 600, 350);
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
            Text = pointOnly ? "Click a pixel · Esc cancels" : "Drag to select · Esc cancels",
            Foreground = Dako.ThemeInk.Primary, Background = Dako.ThemeInk.Plate, Padding = new Thickness(8),
            Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        root.Children.Add(label);
        var loupe = pointOnly || confirm ? MakeMagnifier(guide, screenshot) : null;
        WindowStateHelper.PlacePhysical(window, bounds);
        window.Content = root;
        void Done(Rect area)
        {
            var width = Math.Max(1, root.ActualWidth);
            var height = Math.Max(1, root.ActualHeight);
            var hitX = Math.Clamp((int)(area.Left * bounds.Width / width), 0, bounds.Width - 1);
            var hitY = Math.Clamp((int)(area.Top * bounds.Height / height), 0, bounds.Height - 1);
            var right = Math.Clamp((int)Math.Ceiling(area.Right * bounds.Width / width), hitX + 1, bounds.Width);
            var bottom = Math.Clamp((int)Math.Ceiling(area.Bottom * bounds.Height / height), hitY + 1, bounds.Height);
            var pixels = new Int32Rect(hitX, hitY, pointOnly ? 1 : right - hitX, pointOnly ? 1 : bottom - hitY);
            if (pointOnly || pixels.Width >= 6 && pixels.Height >= 6)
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
                window.Close();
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

    internal static ScreenSelectionResult Crop(BitmapSource screenshot, Int32Rect pixels, Drawing.Point origin)
    {
        var result = new CroppedBitmap(screenshot, pixels);
        result.Freeze();
        return new(result, new(origin.X + pixels.X, origin.Y + pixels.Y, pixels.Width, pixels.Height));
    }

    private static Action<Point, double, double> MakeMagnifier(Canvas parent, BitmapSource screenshot)
    {
        const int radius = 5;
        const int zoom = 10;
        const int gridSize = (radius * 2 + 1) * zoom;
        var panel = new StackPanel { Background = Dako.ThemeInk.Plate, Visibility = Visibility.Hidden };
        var grid = new Canvas { Width = gridSize, Height = gridSize, ClipToBounds = true };
        var pixels = new Image { Stretch = Stretch.Fill };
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
        var rgb = new byte[4];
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
            pixels.Source = new CroppedBitmap(source, crop);
            pixels.Width = crop.Width * zoom;
            pixels.Height = crop.Height * zoom;
            Canvas.SetLeft(pixels, (radius + left - x) * zoom);
            Canvas.SetTop(pixels, (radius + top - y) * zoom);
            source.CopyPixels(new Int32Rect(x, y, 1, 1), rgb, 4, 0);
            value.Text = $"#{rgb[2]:X2}{rgb[1]:X2}{rgb[0]:X2}";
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
