using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Dako.Menus;
using Screen = System.Windows.Forms.Screen;

namespace Dako.MenuBar;

internal static class WindowMenu
{
    internal static IReadOnlyList<MenuEntry> Build(IntPtr target, WindowTilingMotion motion)
    {
        uint process = WindowService.ProcessId(target);
        if (process == 0 || !WindowService.IsApplicationWindow(target)) return [];
        bool Current() => WindowService.Foreground == target && WindowService.ProcessId(target) == process;

        var windows = WindowService.Enumerate().Where(window => window.ProcessId == process).ToArray();
        var displays = Screen.AllScreens.OrderBy(screen => screen.Bounds.Left).ThenBy(screen => screen.Bounds.Top).ToArray();
        var current = Screen.FromHandle(target);
        var destinations = displays.Select((screen, index) => new MenuEntry($"Display {index + 1}",
            Enabled: screen.DeviceName != current.DeviceName,
            StillValid: Current, Invoke: () => WindowLayoutFeature.MoveWindow(target, screen, motion))).ToArray();
        List<MenuEntry> entries =
        [
            Action("Minimize", WindowService.Minimize),
            Action("Zoom", window => IsZoomed(window) ? WindowService.RestoreWindow(window) : WindowService.Maximize(window)),
            new("Move to Display", Enabled: destinations.Length > 1, Submenu: destinations),
            MenuEntry.Separator,
            Action("Tile Left", window => WindowLayoutFeature.TileWindow(window, 0, motion)),
            Action("Tile Right", window => WindowLayoutFeature.TileWindow(window, 1, motion)),
            Action("Tile Top", window => WindowLayoutFeature.TileWindow(window, 2, motion)),
            Action("Tile Bottom", window => WindowLayoutFeature.TileWindow(window, 3, motion)),
            Action("Center", WindowLayoutFeature.CenterWindow),
            new("Bring All to Front", Enabled: windows.Length > 0, StillValid: Current, Invoke: BringAll)
        ];
        if (windows.Length != 0) entries.Add(MenuEntry.Separator);
        foreach (var window in windows)
            entries.Add(new(window.Title, MenuKind.Check, Checked: window.Handle == target,
                StillValid: () => WindowService.ProcessId(window.Handle) == window.ProcessId,
                Invoke: () => WindowService.Activate(window.Handle)));
        return entries;

        MenuEntry Action(string title, Func<IntPtr, bool> action) =>
            new(title, StillValid: Current, Invoke: () => action(target));

        void BringAll()
        {
            foreach (var window in windows.Reverse())
                if (window.Handle != target && WindowService.ProcessId(window.Handle) == process &&
                    WindowService.TryGetPlacement(window.Handle, out var placement) && placement.ShowCommand != 2)
                    SetWindowPos(window.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0213);
            WindowService.Activate(target);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
