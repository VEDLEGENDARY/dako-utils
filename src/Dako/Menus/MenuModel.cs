using System;
using System.Collections.Generic;

namespace Dako.Menus;

internal enum MenuKind { Item, Separator, Header, Check, Radio }

internal sealed record MenuEntry(
    string? Title,
    MenuKind Kind = MenuKind.Item,
    string? Icon = null,
    string? Shortcut = null,
    bool Enabled = true,
    bool Checked = false,
    IReadOnlyList<MenuEntry>? Submenu = null,
    Action? Invoke = null,
    Func<bool>? StillValid = null,
    char? Mnemonic = null,
    Func<IReadOnlyList<MenuEntry>>? OpenSubmenu = null)
{
    internal static readonly MenuEntry Separator = new(null, MenuKind.Separator);
    internal bool HasSubmenu => OpenSubmenu is not null || Submenu is { Count: > 0 };
    internal bool CanSelect => Enabled && Kind is not (MenuKind.Separator or MenuKind.Header);
}
