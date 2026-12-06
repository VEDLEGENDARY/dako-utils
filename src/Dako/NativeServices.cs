using System.Runtime.InteropServices;
using System.Windows.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class MonitorService
{
    internal static void AnchorToTray(Window window, System.Drawing.Point anchor, bool compact)
    {
        var work = Forms.Screen.FromPoint(anchor).WorkingArea;
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        var handle = new HWND(hwnd);
        var dpi = PInvoke.GetDpiForWindow(handle);
        var scale = dpi == 0 ? 1 : dpi / 96d;
        var width = (int)Math.Ceiling(window.Width * scale);
        window.MaxHeight = Math.Max(window.MinHeight, Math.Min(compact ? 300 : double.PositiveInfinity, work.Height / scale - 28));
        var height = (int)Math.Ceiling(Math.Clamp(window.ActualHeight, window.MinHeight, window.MaxHeight) * scale);
        var x = Math.Clamp(anchor.X - width / 2, work.Left, Math.Max(work.Left, work.Right - width));
        var y = anchor.Y < work.Top ? work.Top : Math.Max(work.Top, Math.Min(anchor.Y - height, work.Bottom - height));
        PInvoke.SetWindowPos(handle, HWND.Null, x, y, 0, 0,
            Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOZORDER |
            Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }
}

internal static class Gdi
{
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr handle);
}
