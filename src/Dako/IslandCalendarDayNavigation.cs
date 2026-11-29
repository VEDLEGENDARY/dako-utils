using System;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace Dako;

internal static class IslandCalendarDayNavigation
{
    internal static void Handle(Grid grid, KeyEventArgs args)
    {
        var modifiers = Keyboard.Modifiers;
        bool edge = args.Key is Key.Home or Key.End;
        if (modifiers != ModifierKeys.None && !(edge && modifiers == ModifierKeys.Control))
            return;
        var days = grid.Children.OfType<Button>().ToArray();
        int index = Array.FindIndex(days, day => ReferenceEquals(day, Keyboard.FocusedElement));
        if (index < 0)
            return;
        int first = index / 7 * 7;
        int last = Math.Min(first + 6, days.Length - 1);
        int target = args.Key switch
        {
            Key.Left => Math.Max(first, index - 1),
            Key.Right => Math.Min(last, index + 1),
            Key.Up => index >= 7 ? index - 7 : index,
            Key.Down => index + 7 < days.Length ? index + 7 : index,
            Key.Home => modifiers == ModifierKeys.Control ? 0 : first,
            Key.End => modifiers == ModifierKeys.Control ? days.Length - 1 : last,
            _ => -1
        };
        if (target < 0)
            return;
        args.Handled = true;
        days[target].Focus();
    }
}
