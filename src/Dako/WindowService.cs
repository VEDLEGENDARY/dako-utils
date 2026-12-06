using System.Drawing;
using Point = System.Drawing.Point;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class WindowService
{
    private const uint ToolWindow = 0x80;
    private const uint AppWindow = 0x40000;
    private const uint ThickFrame = 0x40000;
    private const uint Child = 0x40000000;
    private const uint NoActivate = 0x08000000;

    internal static IntPtr Foreground => GetForegroundWindow();

    internal static uint ProcessId(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var process);
        return process;
    }

    internal static bool IsApplicationWindow(IntPtr window) => ApplicationProcess(window) != 0;

    internal static uint ThreadId(IntPtr window) => GetWindowThreadProcessId(window, out _);
    internal static int Style(IntPtr window) => GetWindowLong(window, -16);
    internal static int ExtendedStyle(IntPtr window) => GetWindowLong(window, -20);

    private static uint ApplicationProcess(IntPtr window)
    {
        if (window == IntPtr.Zero || window == GetShellWindow() || !IsWindowVisible(window)
            || GetWindowThreadProcessId(window, out var process) == 0 || process == Environment.ProcessId)
            return 0;

        var style = (uint)Style(window);
        var extended = (uint)ExtendedStyle(window);
        bool matches = (style & Child) == 0 && (extended & (ToolWindow | NoActivate)) == 0
            && ((extended & AppWindow) != 0 || GetWindow(window, 4) == IntPtr.Zero)
            && (GetCloaked(window, 14, out var cloaked, 4) < 0 || cloaked == 0);
        return matches ? process : 0;
    }

    internal static IReadOnlyList<DesktopWindow> Enumerate()
    {
        using var desktops = VirtualDesktopService.TryOpen();
        var windows = new List<DesktopWindow>();
        var title = new StringBuilder(1024);
        EnumWindows((window, _) =>
        {
            var process = ApplicationProcess(window);
            if (process != 0 && desktops?.IsCurrentOrUnknown(window) != false &&
                GetWindowText(window, title, title.Capacity) > 0)
                windows.Add(new(window, process, title.ToString()));
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    internal static DesktopWindow? Describe(IntPtr handle)
    {
        var process = ApplicationProcess(handle);
        if (process == 0) return null;
        using var desktops = VirtualDesktopService.TryOpen();
        if (desktops?.IsCurrentOrUnknown(handle) == false) return null;
        var title = new StringBuilder(1024);
        return GetWindowText(handle, title, title.Capacity) > 0 ? new(handle, process, title.ToString()) : null;
    }

    internal static bool Activate(IntPtr window)
    {
        if (!IsApplicationWindow(window))
            return false;
        if (IsIconic(window))
            ShowWindowAsync(window, 9);
        return SetForegroundWindow(window);
    }

    internal static bool RestoreForeground(IntPtr window) =>
        window != IntPtr.Zero && IsWindowVisible(window) && SetForegroundWindow(window);

    internal static bool Minimize(IntPtr window) =>
        IsApplicationWindow(window) && ShowWindowAsync(window, 6);

    internal static bool RestoreWindow(IntPtr window) =>
        IsApplicationWindow(window) && (IsZoomed(window) || IsIconic(window)) && ShowWindowAsync(window, 9);

    internal static bool Close(IntPtr window) =>
        IsApplicationWindow(window) && PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);

    internal static void RequestBackgroundClose(uint process)
    {
        IntPtr candidate = IntPtr.Zero;
        bool visible = false;
        EnumWindows((window, _) =>
        {
            if (ProcessId(window) != process)
                return true;
            var extended = (uint)ExtendedStyle(window);
            var style = (uint)Style(window);
            if ((style & Child) != 0 || (extended & ToolWindow) != 0 || GetWindow(window, 4) != IntPtr.Zero)
                return true;
            if (IsWindowVisible(window))
            {
                visible = true;
                return false;
            }
            if (candidate == IntPtr.Zero && (extended & NoActivate) == 0 && (style & 0x00C00000) != 0)
                candidate = window;
            return true;
        }, IntPtr.Zero);
        if (!visible && candidate != IntPtr.Zero && ProcessId(candidate) == process)
            PostMessage(candidate, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }

    internal static bool TryGetPlacement(IntPtr window, out WindowPlacement placement)
    {
        placement = new() { Length = Marshal.SizeOf<WindowPlacement>() };
        return IsApplicationWindow(window) && GetWindowPlacement(window, ref placement);
    }

    internal static bool Restore(IntPtr window, WindowPlacement placement) =>
        IsApplicationWindow(window) && SetWindowPlacement(window, ref placement);

    internal static bool Maximize(IntPtr window) =>
        IsApplicationWindow(window) && (Style(window) & 0x10000) != 0 && ShowWindowAsync(window, 3);

    internal static Rectangle Bounds(IntPtr window)
    {
        if (GetFrame(window, 9, out var rect, Marshal.SizeOf<NativeRect>()) >= 0 || GetWindowRect(window, out rect))
            return ToRectangle(rect);

        return Rectangle.Empty;
    }

    internal static bool CanResize(IntPtr window) => ((uint)Style(window) & ThickFrame) != 0;

    internal static bool Place(IntPtr window, Rectangle target, bool resize)
    {
        if (!IsApplicationWindow(window) || ((uint)Style(window) & ThickFrame) == 0 && resize)
            return false;

        if (IsZoomed(window) || IsIconic(window))
        {
            if (!TryGetPlacement(window, out var placement))
                return false;
            placement.ShowCommand = 4;
            placement.Flags = 0;
            if (!Restore(window, placement))
                return false;
        }

        if (!GetWindowRect(window, out var outer))
            return false;

        var frame = Bounds(window);
        if (frame.IsEmpty)
            return false;

        var flags = SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE |
            SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER;
        if (!resize)
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
        var x = target.Left + outer.left - frame.Left;
        var y = target.Top + outer.top - frame.Top;
        var width = target.Width + outer.right - outer.left - frame.Width;
        var height = target.Height + outer.bottom - outer.top - frame.Height;
        return PInvoke.SetWindowPos(new HWND(window), HWND.Null, x, y, width, height, flags);
    }

    internal static bool IsFullscreen(IntPtr window, bool includeShellBusy = true)
    {
        if (SHQueryUserNotificationState(out var state) >= 0 && (state is 3 or 4 || includeShellBusy && state == 2))
            return true;

        if (!IsApplicationWindow(window))
            return false;
        var display = Forms.Screen.FromHandle(window).Bounds;
        var bounds = Bounds(window);
        return bounds.Left <= display.Left && bounds.Right >= display.Right
            && bounds.Top <= display.Top && bounds.Bottom >= display.Bottom && !IsZoomed(window);
    }

    private static Rectangle ToRectangle(NativeRect rect) => Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom);

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowPlacement
    {
        internal int Length;
        internal int Flags;
        internal int ShowCommand;
        private Point minimized;
        private Point maximized;
        private NativeRect normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int left, top, right, bottom;
    }

    private delegate bool EnumCallback(IntPtr window, IntPtr state);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr state);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr window, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int GetFrame(IntPtr window, int attribute, out NativeRect rect, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int GetCloaked(IntPtr window, int attribute, out int value, int size);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
