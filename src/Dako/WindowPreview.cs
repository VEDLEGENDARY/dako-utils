using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Dako.Motion;

namespace Dako;

internal sealed class WindowPreview : Border, IDisposable
{
    private readonly IntPtr source;
    private readonly byte thumbnailOpacity;
    private readonly Thickness thumbnailInset;
    private IntPtr thumbnail;
    private Window? destination;
    private ScrollContentPresenter? viewport;
    private NativeSize size;
    private NativeRect lastDestination;
    private NativeRect lastSource;
    private long retryAt;
    private long animateUntil;
    private readonly Action<TimeSpan>? syncFrame;

    internal WindowPreview() { }

    internal bool StartTile(IntPtr destination, IntPtr source, System.Drawing.Size pixels)
    {
        Dispose();
        return destination != IntPtr.Zero && DwmRegisterThumbnail(destination, source, out thumbnail) >= 0 && UpdateTile(pixels);
    }

    internal bool UpdateTile(System.Drawing.Size pixels, System.Drawing.Size? preserve = null)
    {
        if (thumbnail == IntPtr.Zero || pixels.Width < 1 || pixels.Height < 1) return false;
        var rectangle = new NativeRect(0, 0, pixels.Width, pixels.Height);
        if (preserve is { Width: > 0, Height: > 0 } sourceSize)
        {
            double fit = Math.Min(pixels.Width / (double)sourceSize.Width, pixels.Height / (double)sourceSize.Height);
            int width = Math.Max(1, (int)Math.Round(sourceSize.Width * fit));
            int height = Math.Max(1, (int)Math.Round(sourceSize.Height * fit));
            int left = (pixels.Width - width) / 2, top = (pixels.Height - height) / 2;
            rectangle = new(left, top, left + width, top + height);
        }
        var properties = new ThumbnailProperties
        {
            Flags = 1 | 4 | 8, Destination = rectangle, Opacity = 255, Visible = true
        };
        return DwmUpdateThumbnailProperties(thumbnail, ref properties) >= 0;
    }

    internal bool Show(Window destination, FrameworkElement area, IntPtr handle)
    {
        Dispose();
        var hwnd = new WindowInteropHelper(destination).Handle;
        var dpi = VisualTreeHelper.GetDpi(area);
        var origin = area.TranslatePoint(new Point(), destination);
        double width = area.ActualWidth * dpi.DpiScaleX;
        double height = area.ActualHeight * dpi.DpiScaleY;
        if (hwnd == IntPtr.Zero || width < 1 || height < 1 || DwmRegisterThumbnail(hwnd, handle, out thumbnail) < 0)
            return false;

        double left = origin.X * dpi.DpiScaleX;
        double top = origin.Y * dpi.DpiScaleY;
        if (DwmQueryThumbnailSourceSize(thumbnail, out var dimensions) >= 0 && dimensions.Width > 0 && dimensions.Height > 0)
        {
            double scale = Math.Min(width / dimensions.Width, height / dimensions.Height);
            left += (width - dimensions.Width * scale) / 2;
            top += (height - dimensions.Height * scale) / 2;
            width = Math.Max(1, dimensions.Width * scale);
            height = Math.Max(1, dimensions.Height * scale);
        }

        var properties = new ThumbnailProperties
        {
            Flags = 1 | 4 | 8, Destination = new(left, top, left + width, top + height), Opacity = 255, Visible = true
        };
        if (DwmUpdateThumbnailProperties(thumbnail, ref properties) >= 0) return true;
        Dispose();
        return false;
    }

    internal WindowPreview(IntPtr source, byte thumbnailOpacity = 255, Thickness thumbnailInset = default)
    {
        syncFrame = MotionFrame;
        this.source = source;
        this.thumbnailOpacity = thumbnailOpacity;
        this.thumbnailInset = thumbnailInset;
        Loaded += (_, _) =>
        {
            destination = Window.GetWindow(this);
            for (DependencyObject? node = this; node != null; node = VisualTreeHelper.GetParent(node))
                if (node is ScrollContentPresenter presenter) { viewport = presenter; break; }
            LayoutUpdated += Render;
            Render(null, EventArgs.Empty);
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= Render;
            if (syncFrame is not null) MotionClock.Current.Stop(syncFrame);
            Release();
            destination = null;
            viewport = null;
        };
    }

    internal void FollowMotion(TimeSpan duration)
    {
        if (syncFrame is not null) MotionClock.Current.Stop(syncFrame);
        if (!IsLoaded) return;
        animateUntil = Math.Max(animateUntil, Environment.TickCount64 + (long)Math.Ceiling(duration.TotalMilliseconds));
        if (syncFrame is not null) MotionClock.Current.Start(syncFrame);
    }

    internal void SyncMotion() => Render(null, EventArgs.Empty);

    private void MotionFrame(TimeSpan _)
    {
        SyncMotion();
        if (Environment.TickCount64 >= animateUntil && syncFrame is not null) MotionClock.Current.Stop(syncFrame);
    }

    private void Render(object? sender, EventArgs args)
    {
        if (destination is null || !destination.IsVisible || viewport is null || !IsVisible ||
            ActualWidth <= 0 || ActualHeight <= 0 || !destination.IsAncestorOf(this))
        {
            Release();
            return;
        }
        // DWM thumbnails use native rectangles. Leave a gutter for the badge and rounded border.
        var content = new Rect(thumbnailInset.Left, thumbnailInset.Top,
            Math.Max(0, RenderSize.Width - thumbnailInset.Left - thumbnailInset.Right),
            Math.Max(0, RenderSize.Height - thumbnailInset.Top - thumbnailInset.Bottom));
        var box = TransformToAncestor(destination).TransformBounds(content);
        var clip = viewport.TransformToAncestor(destination).TransformBounds(new Rect(viewport.RenderSize));
        if (!box.IntersectsWith(clip))
        {
            Release();
            return;
        }
        if (thumbnail == IntPtr.Zero)
        {
            long now = Environment.TickCount64;
            if (now < retryAt) return;
            if (DwmRegisterThumbnail(new WindowInteropHelper(destination).Handle, source, out thumbnail) < 0 ||
                DwmQueryThumbnailSourceSize(thumbnail, out size) < 0 || size.Width <= 0 || size.Height <= 0)
            {
                Release();
                retryAt = now + 1000;
                return;
            }
        }
        var dpi = VisualTreeHelper.GetDpi(destination);
        double fit = Math.Min(box.Width / size.Width, box.Height / size.Height);
        if (fit <= 0) { Release(); return; }
        var image = new Rect(box.X + (box.Width - size.Width * fit) / 2, box.Y + (box.Height - size.Height * fit) / 2,
            size.Width * fit, size.Height * fit);
        var visible = Rect.Intersect(image, clip);
        if (visible.IsEmpty || visible.Width * dpi.DpiScaleX < 1 || visible.Height * dpi.DpiScaleY < 1)
        {
            Release();
            return;
        }
        var target = new NativeRect(visible.Left * dpi.DpiScaleX, visible.Top * dpi.DpiScaleY,
            visible.Right * dpi.DpiScaleX, visible.Bottom * dpi.DpiScaleY);
        var crop = new NativeRect((visible.Left - image.Left) / fit, (visible.Top - image.Top) / fit,
            (visible.Right - image.Left) / fit, (visible.Bottom - image.Top) / fit);
        if (target == lastDestination && crop == lastSource) return;
        var properties = new ThumbnailProperties
        {
            Flags = 1 | 2 | 4 | 8,
            Destination = target,
            Source = crop,
            Opacity = thumbnailOpacity,
            Visible = true
        };
        if (DwmUpdateThumbnailProperties(thumbnail, ref properties) < 0)
        {
            Release();
            retryAt = Environment.TickCount64 + 1000;
            return;
        }
        lastDestination = target;
        lastSource = crop;
        if (Child != null) Child.Opacity = 0;
    }

    private void Release()
    {
        if (thumbnail == IntPtr.Zero) return;
        DwmUnregisterThumbnail(thumbnail);
        thumbnail = IntPtr.Zero;
        lastDestination = lastSource = default;
        if (Child != null) Child.Opacity = 1;
    }

    public void Dispose()
    {
        LayoutUpdated -= Render;
        if (syncFrame is not null) MotionClock.Current.Stop(syncFrame);
        Release();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom)
    {
        internal NativeRect(double left, double top, double right, double bottom)
            : this((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(right), (int)Math.Round(bottom)) { }
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativeSize { internal int Width, Height; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        internal uint Flags;
        internal NativeRect Destination;
        internal NativeRect Source;
        internal byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] internal bool Visible;
        [MarshalAs(UnmanagedType.Bool)] private bool sourceClientOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out NativeSize size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
}
