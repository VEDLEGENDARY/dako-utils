using System.Drawing;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed class AppBarReservation(string callbackName)
{
    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly int callback = RegisterWindowMessage(callbackName);
    private IntPtr window;
    private Rectangle reserved;

    internal Rectangle? ReserveTop(IntPtr handle, Rectangle display, int height)
    {
        var data = new AppBarData(handle);
        if (window == IntPtr.Zero)
        {
            data.Callback = (uint)callback;
            if (callback == 0 || SHAppBarMessage(0, ref data) == 0)
                return null;
            window = handle;
        }

        data.Edge = 1; // ABE_TOP
        data.Bounds = new NativeRect(display.Left, display.Top, display.Right, display.Bottom);
        if (SHAppBarMessage(2, ref data) == 0)
            return null;
        data.Bounds.Bottom = data.Bounds.Top + height;
        if (data.Bounds.Rectangle == reserved)
            return reserved;
        if (SHAppBarMessage(3, ref data) == 0)
            return null;
        reserved = data.Bounds.Rectangle;
        return reserved;
    }

    internal bool HandleMessage(int message, IntPtr parameter)
    {
        if (TaskbarCreated != 0 && message == TaskbarCreated)
        {
            ForgetReservation();
            return true;
        }
        if (window == IntPtr.Zero)
            return false;
        if (message == callback && parameter == (IntPtr)1)
            return true;
        if (message is 0x0006 or 0x0047)
        {
            var data = new AppBarData(window);
            SHAppBarMessage(message == 0x0006 ? 6u : 9u, ref data);
        }
        return false;
    }

    internal void Release()
    {
        if (window == IntPtr.Zero)
            return;
        var data = new AppBarData(window);
        ForgetReservation();
        SHAppBarMessage(1, ref data);
    }

    private void ForgetReservation()
    {
        window = IntPtr.Zero;
        reserved = Rectangle.Empty;
    }

    internal static bool TryGetWindowBounds(IntPtr handle, out Rectangle bounds)
    {
        bool found = GetWindowRect(handle, out var native);
        bounds = native.Rectangle;
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData(IntPtr handle)
    {
        internal uint Size = (uint)Marshal.SizeOf<AppBarData>();
        internal IntPtr Window = handle;
        internal uint Callback;
        internal uint Edge;
        internal NativeRect Bounds;
        internal IntPtr Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct NativeRect(int Left, int Top, int Right, int Bottom)
    {
        internal readonly Rectangle Rectangle => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("shell32.dll")]
    private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect bounds);
}
