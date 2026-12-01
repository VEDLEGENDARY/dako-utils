using System;
using System.Windows;
using System.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Rectangle = System.Drawing.Rectangle;

namespace Dako;

internal sealed class IslandWindow(Window window)
{
    private const double RailWidth = 108;
    private const double RailHeight = 116;
    private Rectangle placement;
    private Size footprint = new(window.Width, window.Height);

    internal void PlaceAt(Rectangle bounds)
    {
        placement = bounds;
        ApplyBounds();
    }

    internal void Fit(Size size, bool railsVisible)
    {
        var width = size.Width + (railsVisible ? RailWidth : 0);
        var height = railsVisible ? Math.Max(size.Height, RailHeight) : size.Height;
        var next = new Size(width, height);
        if (footprint == next)
            return;
        footprint = next;
        ApplyBounds();
    }

    private void ApplyBounds()
    {
        if (placement.IsEmpty) return;
        var hwnd = new HWND(new WindowInteropHelper(window).EnsureHandle());
        uint dpi = PInvoke.GetDpiForWindow(hwnd);
        Position(dpi);
        uint destinationDpi = PInvoke.GetDpiForWindow(hwnd);
        if (destinationDpi != 0 && destinationDpi != dpi)
            Position(destinationDpi);

        void Position(uint monitorDpi)
        {
            var bounds = PixelBounds(placement, footprint, monitorDpi);
            if (PInvoke.GetWindowRect(hwnd, out var current) &&
                current.left == bounds.Left && current.top == bounds.Top &&
                current.right == bounds.Right && current.bottom == bounds.Bottom)
                return;
            PInvoke.SetWindowPos(hwnd, new HWND(new IntPtr(-1)), bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }
    }

    internal static Rectangle PixelBounds(Rectangle placement, Size footprint, uint dpi)
    {
        double scale = dpi == 0 ? 1 : dpi / 96d;
        int width = (int)Math.Ceiling(footprint.Width * scale);
        int height = (int)Math.Ceiling(footprint.Height * scale);
        return new Rectangle(placement.Left + (placement.Width - width) / 2, placement.Top, width, height);
    }
}
