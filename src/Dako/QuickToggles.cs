using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dako;

internal static class QuickToggles
{
    internal static void ToggleTheme()
    {
        using var theme = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var light = theme.GetValue("AppsUseLightTheme") is not int value || value != 0;
        theme.SetValue("AppsUseLightTheme", light ? 0 : 1, RegistryValueKind.DWord);
        SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 100, out _);
    }

    internal static void EmptyRecycleBin()
    {
        var result = SHEmptyRecycleBin(IntPtr.Zero, null, 0);
        if (result < 0 && result != unchecked((int)0x800704C7))
            Marshal.ThrowExceptionForHR(result);
    }

    internal static void Lock() => LockWorkStation();

    internal static void ToggleDesktopIcons()
    {
        var icons = FindDesktopIcons();
        if (icons == IntPtr.Zero)
            throw new InvalidOperationException("Explorer's desktop icon view is unavailable.");
        var visible = (GetWindowLong(icons, -16) & 0x10000000) != 0;
        if (!ShowWindowAsync(icons, visible ? 0 : 4))
            throw new InvalidOperationException("Explorer did not accept the desktop icon change.");
    }

    internal static IntPtr FindDesktopIcons()
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero)
            return IntPtr.Zero;
        var process = WindowService.ProcessId(shell);
        var icons = IntPtr.Zero;
        foreach (var kind in new[] { "Progman", "WorkerW" })
        {
            var window = IntPtr.Zero;
            while ((window = FindWindowEx(IntPtr.Zero, window, kind, null)) != IntPtr.Zero)
            {
                if (WindowService.ProcessId(window) != process)
                    continue;
                var view = FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view == IntPtr.Zero)
                    continue;
                var list = FindWindowEx(view, IntPtr.Zero, "SysListView32", "FolderView");
                if (list == IntPtr.Zero || WindowService.ProcessId(list) != process)
                    continue;
                if (icons != IntPtr.Zero && icons != list)
                    return IntPtr.Zero;
                icons = list;
            }
        }
        return icons;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr modifier, string name, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent,
        IntPtr after, string? className, string? title);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);
}
