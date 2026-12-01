namespace Dako;

internal sealed record DesktopWindow(IntPtr Handle, uint ProcessId, string Title);

internal enum WindowChange { Foreground, Show, Hide, Title, Cloak, Uncloak, Destroy }

internal sealed class WindowCatalogState
{
    private const int HiddenLimit = 1024;
    private readonly Dictionary<IntPtr, LinkedListNode<DesktopWindow>> byHandle = [];
    private readonly Dictionary<IntPtr, DesktopWindow> hidden = [];
    private readonly LinkedList<DesktopWindow> order = new();

    internal IReadOnlyList<DesktopWindow> Snapshot() => order.ToArray();

    internal (bool Changed, DesktopWindow? Destroyed) Apply(WindowChange change, IntPtr handle, DesktopWindow? visible = null)
    {
        switch (change)
        {
            case WindowChange.Destroy:
                hidden.Remove(handle, out var previous);
                bool removed = byHandle.Remove(handle, out var destroyed);
                if (destroyed is not null) order.Remove(destroyed);
                return (removed, destroyed?.Value ?? previous);
            case WindowChange.Cloak:
            case WindowChange.Hide:
                return (Conceal(handle), null);
            default:
                return (visible is null ? Conceal(handle) : Upsert(visible, change == WindowChange.Foreground), null);
        }
    }

    internal bool Reconcile(IReadOnlyList<DesktopWindow> visible)
    {
        var handles = visible.Select(window => window.Handle).ToHashSet();
        bool changed = false;
        foreach (var handle in byHandle.Keys.Where(handle => !handles.Contains(handle)).ToArray())
            changed |= Conceal(handle);
        foreach (var window in visible)
            changed |= Upsert(window, false);
        return changed;
    }

    private bool Upsert(DesktopWindow window, bool promote)
    {
        hidden.Remove(window.Handle);
        if (!byHandle.TryGetValue(window.Handle, out var node))
        {
            byHandle.Add(window.Handle, promote ? order.AddFirst(window) : order.AddLast(window));
            return true;
        }

        bool changed = window != node.Value;
        node.Value = window;
        if (promote && node != order.First)
        {
            order.Remove(node);
            order.AddFirst(node);
            changed = true;
        }
        return changed;
    }

    private bool Conceal(IntPtr handle)
    {
        if (!byHandle.Remove(handle, out var node))
            return false;
        order.Remove(node);
        if (hidden.Count >= HiddenLimit)
            hidden.Remove(hidden.Keys.First());
        hidden[handle] = node.Value;
        return true;
    }
}
