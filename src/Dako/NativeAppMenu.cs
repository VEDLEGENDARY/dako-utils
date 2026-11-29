using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed record NativeAppMenuItem(IntPtr Parent, int Position, uint Id, IntPtr Submenu, string Text, uint Type, uint State)
{
    internal bool Enabled => (State & 3) == 0;
    internal bool Checked => (State & 8) != 0;
    internal bool Separator => (Type & 0x800) != 0;
    internal string Caption => Text.Split('\t', 2)[0].Replace("&&", "\u0001").Replace("&", "").Replace('\u0001', '&');
    internal string Shortcut => Text.IndexOf('\t') is >= 0 and var split ? Text[(split + 1)..] : "";
    internal bool CanInvoke => Submenu == IntPtr.Zero && !Separator && Id is > 0 and <= ushort.MaxValue;
}

internal static class NativeAppMenu
{
    private const uint NotifyByPosition = 0x08000000;
    private const uint CommandMessage = 0x0111;
    private const uint MenuCommandMessage = 0x0126;

    internal static IntPtr ForWindow(IntPtr window) => GetMenu(window);

    internal static IEnumerable<NativeAppMenuItem> Items(IntPtr menu)
    {
        int count = Math.Min(GetMenuItemCount(menu), 128);
        for (int position = 0; position < count; position++)
            if (Read(menu, position) is { } item)
                yield return item;
    }

    internal static bool IsCurrent(NativeAppMenuItem expected) =>
        Read(expected.Parent, expected.Position) is { Enabled: true } current &&
        current.Id == expected.Id && current.Submenu == expected.Submenu && current.Text == expected.Text && current.Type == expected.Type;

    internal static bool Invoke(IntPtr owner, NativeAppMenuItem item)
    {
        var info = new MenuInfo { Size = (uint)Marshal.SizeOf<MenuInfo>(), Mask = 0x10 };
        if (!item.CanInvoke || !GetMenuInfo(item.Parent, ref info) || !IsCurrent(item))
            return false;
        return (info.Style & NotifyByPosition) != 0
            ? PostMessage(owner, MenuCommandMessage, (IntPtr)item.Position, item.Parent)
            : PostMessage(owner, CommandMessage, (IntPtr)item.Id, IntPtr.Zero);
    }

    private static unsafe NativeAppMenuItem? Read(IntPtr menu, int position)
    {
        const int capacity = 1024;
        char* buffer = stackalloc char[capacity];
        var info = new ItemInfo
        {
            Size = (uint)sizeof(ItemInfo), Mask = 0x147, Text = buffer, TextLength = capacity
        };
        if (!GetMenuItemInfo(menu, (uint)position, true, ref info) || (info.Type & 0x104) != 0 || info.TextLength >= capacity - 1)
            return null;
        return new(menu, position, info.Id, info.Submenu, new string(buffer, 0, (int)info.TextLength), info.Type, info.State);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuInfo
    {
        internal uint Size, Mask, Style, MaxHeight;
        internal IntPtr Background;
        internal uint HelpId;
        internal UIntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ItemInfo
    {
        internal uint Size, Mask, Type, State, Id;
        internal IntPtr Submenu, CheckedBitmap, UncheckedBitmap;
        internal UIntPtr Data;
        internal char* Text;
        internal uint TextLength;
        internal IntPtr Bitmap;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetMenu(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool GetMenuInfo(IntPtr menu, ref MenuInfo info);

    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW")]
    private static extern bool GetMenuItemInfo(IntPtr menu, uint position, bool byPosition, ref ItemInfo info);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
