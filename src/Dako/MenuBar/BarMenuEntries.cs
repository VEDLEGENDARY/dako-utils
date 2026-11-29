using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Dako.Menus;

namespace Dako;

internal static class BarMenuEntries
{
    private const uint InitializePopup = 0x0117;
    private const uint AbortHungOrReentrant = 0x0003;
    private const uint RadioCheck = 0x0200;

    internal static IReadOnlyList<MenuEntry> Native(IntPtr owner, NativeAppMenuItem group, bool initialize = false)
    {
        uint process = WindowService.ProcessId(owner);
        int remaining = 160;
        return ReadLevel(group, GroupCurrent, 0);

        bool GroupCurrent() => process != 0 && WindowService.Foreground == owner &&
            WindowService.IsApplicationWindow(owner) && WindowService.ProcessId(owner) == process &&
            NativeAppMenu.ForWindow(owner) == group.Parent && NativeAppMenu.IsCurrent(group);

        IReadOnlyList<MenuEntry> ReadLevel(NativeAppMenuItem parent, Func<bool> parentCurrent, int depth)
        {
            if (!parentCurrent())
                return [];
            if (initialize)
            {
                SendMessageTimeout(owner, InitializePopup, parent.Submenu, (IntPtr)parent.Position,
                    AbortHungOrReentrant, 40, out _);
                if (!parentCurrent())
                    return [];
            }

            List<MenuEntry> items = [];
            bool separator = false;
            foreach (var entry in NativeAppMenu.Items(parent.Submenu))
            {
                if (!initialize && remaining <= 0) break;
                if (entry.Separator)
                {
                    separator = items.Count > 0;
                    continue;
                }

                string caption = entry.Caption;
                if (string.IsNullOrWhiteSpace(caption) || (!entry.CanInvoke && entry.Submenu == IntPtr.Zero))
                    continue;

                if (!initialize) remaining--;
                bool EntryCurrent() => parentCurrent() && NativeAppMenu.IsCurrent(entry);
                bool hasChildren = entry.Submenu != IntPtr.Zero && depth < 5;
                IReadOnlyList<MenuEntry>? children = !initialize && hasChildren && entry.Enabled
                    ? ReadLevel(entry, EntryCurrent, depth + 1)
                    : null;
                Func<IReadOnlyList<MenuEntry>>? open = initialize && hasChildren
                    ? () => ReadLevel(entry, EntryCurrent, depth + 1)
                    : null;
                var kind = (entry.Type & RadioCheck) != 0 ? MenuKind.Radio : entry.Checked ? MenuKind.Check : MenuKind.Item;
                if (separator) items.Add(MenuEntry.Separator);
                separator = false;
                items.Add(new(caption, kind, Shortcut: entry.Shortcut,
                    Enabled: entry.Enabled && (entry.CanInvoke || open is not null || children is { Count: > 0 }), Checked: entry.Checked,
                    Submenu: children, Invoke: entry.CanInvoke ? () => NativeAppMenu.Invoke(owner, entry) : null,
                    StillValid: EntryCurrent, Mnemonic: ReadMnemonic(entry.Text), OpenSubmenu: open));
            }
            return items;
        }
    }

    private static char? ReadMnemonic(string text)
    {
        for (int i = 0; i + 1 < text.Length && text[i] != '\t'; i++)
        {
            if (text[i] != '&') continue;
            if (text[i + 1] != '&') return text[i + 1];
            i++;
        }
        return null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);
}
