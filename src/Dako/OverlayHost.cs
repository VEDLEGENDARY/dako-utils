using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Dako;

internal static class OverlayHost
{
    internal static Style ShellStyle(string key) => (Style)Application.Current.FindResource(key);
    internal static Brush ShellBrush(string key) => (Brush)Application.Current.FindResource(key);

    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x08000000;
    private const int Transparent = 0x20;
    internal static void ExcludeFromCapture(Window overlay)
    {
        void Apply() => SetWindowDisplayAffinity(new WindowInteropHelper(overlay).Handle, 0x11);
        if (new WindowInteropHelper(overlay).Handle != IntPtr.Zero) Apply();
        else overlay.SourceInitialized += (_, _) => Apply();
    }

    internal static Window Create(string title, bool acceptsFocus, double width, double height, bool layered = false,
        bool showInTaskbar = false)
    {
        var window = new Window
        {
            Title = title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = layered, ShowActivated = acceptsFocus, ShowInTaskbar = showInTaskbar, Topmost = true,
            Width = width, Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        if (layered)
            window.Background = Brushes.Transparent;
        else
            window.SetResourceReference(Window.BackgroundProperty, "ShellSurface");
        window.SetResourceReference(Window.ForegroundProperty, "ShellForeground");
        if (!acceptsFocus)
            window.SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(window).Handle;
                SetWindowLong(handle, -20, GetWindowLong(handle, -20) | NoActivate | (showInTaskbar ? 0 : ToolWindow));
            };
        return window;
    }

    internal static void SetClickThrough(Window overlay, bool enabled)
    {
        var handle = new WindowInteropHelper(overlay).EnsureHandle();
        var style = GetWindowLong(handle, -20);
        SetWindowLong(handle, -20, enabled ? style | Transparent : style & ~Transparent);
    }

    internal static void SetActivatable(Window overlay, bool enabled)
    {
        var handle = new WindowInteropHelper(overlay).EnsureHandle();
        var style = GetWindowLong(handle, -20);
        SetWindowLong(handle, -20, enabled ? style & ~NoActivate : style | NoActivate);
    }

    internal static void Position(Window overlay, System.Drawing.Rectangle area, bool top, int? center = null, int gap = 12,
        bool reassertTopmost = false, bool allowHorizontalOverflow = false)
    {
        var handle = new HWND(new WindowInteropHelper(overlay).EnsureHandle());
        var flags = SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        if (!reassertTopmost)
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOZORDER;

        var dpi = PInvoke.GetDpiForWindow(handle);
        Move(dpi);
        // Moving the HWND to another monitor can change its DPI during SetWindowPos.
        var destinationDpi = PInvoke.GetDpiForWindow(handle);
        if (destinationDpi != 0 && destinationDpi != dpi)
            Move(destinationDpi);

        void Move(uint currentDpi)
        {
            double scale = currentDpi == 0 ? 1 : currentDpi / 96d;
            var width = (int)Math.Round(overlay.Width * scale);
            var height = (int)Math.Round(overlay.Height * scale);
            var nominalX = (center ?? area.Left + area.Width / 2) - width / 2;
            var x = allowHorizontalOverflow ? nominalX : Math.Clamp(nominalX, area.Left, Math.Max(area.Left, area.Right - width));
            var y = top ? area.Top + gap : Math.Max(area.Top, area.Bottom - height - gap);
            PInvoke.SetWindowPos(handle, new HWND(new IntPtr(-1)), x, y, 0, 0, flags);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
