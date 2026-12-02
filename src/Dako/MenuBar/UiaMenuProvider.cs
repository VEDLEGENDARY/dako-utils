using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Dako.Menus;

namespace Dako.MenuBar;

internal sealed class UiaMenuProvider : IDisposable
{
    private const int MaxEntries = 80;
    private const int MaxDepth = 5;
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(150);
    private static int workerBusy;

    private readonly object gate = new();
    private Owner? active;
    private IReadOnlyList<MenuEntry>? cache;
    private bool disposed;

    private sealed record Owner(IntPtr Handle, uint Process);

    internal async Task<IReadOnlyList<MenuEntry>> ReadAsync(IntPtr handle)
    {
        uint process = WindowService.ProcessId(handle);
        if (!IsForegroundApp(handle, process))
        {
            Invalidate();
            return [];
        }

        Owner target;
        lock (gate)
        {
            if (disposed)
                return [];
            if (active is not { } previous || previous.Handle != handle || previous.Process != process)
            {
                Volatile.Write(ref active, new Owner(handle, process));
                cache = null;
            }
            if (cache is { } ready)
                return ready;
            target = active!;
        }

        var waitForWorker = Stopwatch.StartNew();
        IReadOnlyList<MenuEntry> Read() => ReadMenuBar(target, Stopwatch.StartNew());
        Task<IReadOnlyList<MenuEntry>>? work;
        while ((work = TryStart(target, Read, Array.Empty<MenuEntry>())) is null)
        {
            if (!IsCurrent(target) || waitForWorker.Elapsed >= Budget)
                return [];
            await Task.Delay(20).ConfigureAwait(false);
        }

        IReadOnlyList<MenuEntry> result;
        try { result = await work.WaitAsync(Budget).ConfigureAwait(false); }
        catch (TimeoutException) { result = []; }

        lock (gate)
        {
            if (!IsCurrent(target))
                return [];
            return cache ??= result;
        }
    }

    internal void Invalidate()
    {
        lock (gate)
        {
            Volatile.Write(ref active, null);
            cache = null;
        }
    }

    private IReadOnlyList<MenuEntry> ReadMenuBar(Owner owner, Stopwatch elapsed)
    {
        var window = AutomationElement.FromHandle(owner.Handle);
        if (!CanContinue(owner, elapsed))
            return [];
        var bar = window.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuBar),
            new PropertyCondition(AutomationElement.ProcessIdProperty, unchecked((int)owner.Process))));
        if (bar is null || !CanContinue(owner, elapsed))
            return [];

        var children = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Menu),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Separator));
        var properties = new CacheRequest { TreeScope = TreeScope.Element };
        properties.Add(AutomationElement.NameProperty);
        properties.Add(AutomationElement.ControlTypeProperty);
        properties.Add(AutomationElement.ProcessIdProperty);
        properties.Add(AutomationElement.IsEnabledProperty);
        properties.Add(AutomationElement.AcceleratorKeyProperty);
        properties.Add(AutomationElement.IsInvokePatternAvailableProperty);
        properties.Add(ExpandCollapsePattern.Pattern);
        properties.Add(ExpandCollapsePattern.ExpandCollapseStateProperty);

        // Preserve the foreground by reading only children the provider exposes without opening its popup.
        int remaining = MaxEntries;
        using (properties.Activate())
            return ReadLevel(bar, 0);

        IReadOnlyList<MenuEntry> ReadLevel(AutomationElement container, int depth)
        {
            if (depth > MaxDepth || remaining <= 0 || !CanContinue(owner, elapsed))
                return [];

            var entries = new List<MenuEntry>();
            bool separator = false;
            foreach (AutomationElement child in container.FindAll(TreeScope.Children, children))
            {
                if (remaining <= 0 || !CanContinue(owner, elapsed))
                    break;
                remaining--;
                var info = child.Cached;
                if ((uint)info.ProcessId != owner.Process)
                    continue;
                if (info.ControlType == ControlType.Separator)
                {
                    separator = depth > 0 && entries.Count > 0;
                    continue;
                }

                bool branch = depth == 0 || info.ControlType == ControlType.Menu ||
                    child.TryGetCachedPattern(ExpandCollapsePattern.Pattern, out var expand) &&
                    ((ExpandCollapsePattern)expand).Cached.ExpandCollapseState != ExpandCollapseState.LeafNode;
                var nested = branch && info.IsEnabled ? ReadLevel(child, depth + 1) : [];
                if (nested.Count > 0 && string.IsNullOrWhiteSpace(info.Name))
                {
                    if (separator) entries.Add(MenuEntry.Separator);
                    entries.AddRange(nested);
                    separator = false;
                    continue;
                }
                string title = info.Name;
                if (string.IsNullOrWhiteSpace(title) || branch && nested.Count == 0 ||
                    !branch && child.GetCachedPropertyValue(AutomationElement.IsInvokePatternAvailableProperty, true) is not true)
                    continue;
                if (separator) entries.Add(MenuEntry.Separator);
                separator = false;
                entries.Add(new(title, Shortcut: info.AcceleratorKey, Enabled: info.IsEnabled, Submenu: nested,
                    Invoke: branch ? null : () => QueueInvoke(owner, child, title), StillValid: () => IsCurrent(owner)));
            }
            return entries;
        }
    }

    private void QueueInvoke(Owner owner, AutomationElement command, string title)
    {
        var elapsed = Stopwatch.StartNew();
        _ = TryStart(owner, () =>
        {
            if (!CanContinue(owner, elapsed) || !command.Current.IsEnabled ||
                (uint)command.Current.ProcessId != owner.Process ||
                command.Current.ControlType != ControlType.MenuItem ||
                !string.Equals(command.Current.Name, title, StringComparison.Ordinal) || !BelongsToWindow(owner, command, elapsed))
                return false;

            if (command.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand) &&
                ((ExpandCollapsePattern)expand).Current.ExpandCollapseState != ExpandCollapseState.LeafNode)
                return false;
            if (!CanContinue(owner, elapsed) || !command.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern) ||
                !command.Current.IsEnabled || !CanContinue(owner, elapsed) || !IsCurrent(owner))
                return false;
            ((InvokePattern)pattern).Invoke();
            return true;
        }, false);
    }

    private bool BelongsToWindow(Owner owner, AutomationElement command, Stopwatch elapsed)
    {
        if (!CanContinue(owner, elapsed))
            return false;
        var window = AutomationElement.FromHandle(owner.Handle);
        AutomationElement? current = command;
        for (int depth = 0; depth < 24 && current is not null && CanContinue(owner, elapsed); depth++)
        {
            if (Automation.Compare(window, current))
                return true;
            current = TreeWalker.RawViewWalker.GetParent(current);
        }
        return false;
    }

    private Task<T>? TryStart<T>(Owner target, Func<T> run, T fallback)
    {
        // A stalled UIA call cannot be canceled. Keep one worker occupied until that call returns.
        if (!IsCurrent(target) || Interlocked.CompareExchange(ref workerBusy, 1, 0) != 0)
            return null;
        return Task.Run(() =>
        {
            try { return IsCurrent(target) ? run() : fallback; }
            catch (Exception error) when (error is ElementNotAvailableException or InvalidOperationException or
                COMException or UnauthorizedAccessException or ArgumentException)
            {
                SettingsStore.Log(error);
                return fallback;
            }
            finally { Volatile.Write(ref workerBusy, 0); }
        });
    }

    private bool CanContinue(Owner owner, Stopwatch elapsed) => elapsed.Elapsed < Budget &&
        ReferenceEquals(Volatile.Read(ref active), owner) && WindowService.Foreground == owner.Handle;
    private bool IsCurrent(Owner owner) => ReferenceEquals(Volatile.Read(ref active), owner) &&
        IsForegroundApp(owner.Handle, owner.Process);

    private static bool IsForegroundApp(IntPtr handle, uint process) =>
        process != 0 && WindowService.Foreground == handle && WindowService.IsApplicationWindow(handle) &&
        WindowService.ProcessId(handle) == process && NativeAppMenu.ForWindow(handle) == IntPtr.Zero;

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Volatile.Write(ref active, null);
            cache = null;
        }
    }
}
