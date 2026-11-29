using System;
using System.Collections.Generic;
using System.Windows.Automation;

namespace Dako;

internal sealed record WindowMenuCommand(string Name, string Shortcut, AutomationElement Element)
{
    internal void Run()
    {
        if (!Element.Current.IsEnabled || !WindowMenuCommands.IsLeaf(Element))
            throw new InvalidOperationException("This menu command is no longer available.");

        if (Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
            ((InvokePattern)invoke).Invoke();
        else if (Element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
            ((TogglePattern)toggle).Toggle();
        else if (Element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select))
            ((SelectionItemPattern)select).Select();
        else
            throw new InvalidOperationException("This menu command is no longer available.");
    }
}

internal static class WindowMenuCommands
{
    internal static IReadOnlyList<WindowMenuCommand> Read(IntPtr handle, uint processId)
    {
        if (!WindowService.IsApplicationWindow(handle) || WindowService.ProcessId(handle) != processId)
            return [];
        var root = AutomationElement.FromHandle(handle);
        var items = root.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem));
        var commands = new List<WindowMenuCommand>();
        foreach (AutomationElement item in items)
        {
            try
            {
                var current = item.Current;
                if (current.ProcessId != processId || !current.IsEnabled || string.IsNullOrWhiteSpace(current.Name) ||
                    !IsLeaf(item) || !HasAction(item))
                    continue;
                commands.Add(new(current.Name, current.AcceleratorKey, item));
                if (commands.Count >= 80)
                    break;
            }
            catch (ElementNotAvailableException) { }
        }
        return commands;
    }

    internal static bool IsLeaf(AutomationElement item) =>
        !item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var pattern) ||
        ((ExpandCollapsePattern)pattern).Current.ExpandCollapseState == ExpandCollapseState.LeafNode;

    private static bool HasAction(AutomationElement item) =>
        item.TryGetCurrentPattern(InvokePattern.Pattern, out _) ||
        item.TryGetCurrentPattern(TogglePattern.Pattern, out _) ||
        item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _);
}
