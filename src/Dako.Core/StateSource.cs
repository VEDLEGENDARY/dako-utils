namespace Dako;

internal interface IStateSource<T>
{
    T Current { get; }
    IDisposable Watch(Action<T> changed);
}

// The owning context serializes subscriptions, publication and adapter lifetime.
internal sealed class StateSource<T>(T initial, Func<Action<T>, IDisposable> start,
    Action<Exception>? reportError = null) : IStateSource<T>
{
    private readonly List<Subscription> watchers = [];
    private IDisposable? adapter;
    private long generation;

    public T Current { get; private set; } = initial;

    public IDisposable Watch(Action<T> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var subscription = new Subscription(this, changed);
        watchers.Add(subscription);
        if (watchers.Count == 1)
        {
            var revision = ++generation;
            try
            {
                var opened = start(value =>
                {
                    if (generation != revision || EqualityComparer<T>.Default.Equals(Current, value))
                        return;
                    Current = value;
                    foreach (var watcher in watchers.ToArray())
                    {
                        if (watcher.Disposed)
                            continue;
                        try { watcher.Changed(value); }
                        catch (Exception error) when (reportError is not null) { reportError(error); }
                    }
                });
                if (generation == revision && watchers.Count > 0)
                    adapter = opened;
                else
                    opened.Dispose();
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }
        return subscription;
    }

    private void Remove(Subscription subscription)
    {
        if (!watchers.Remove(subscription) || watchers.Count != 0)
            return;
        generation++;
        var previous = adapter;
        adapter = null;
        previous?.Dispose();
    }

    private sealed class Subscription(StateSource<T> owner, Action<T> changed) : IDisposable
    {
        internal Action<T> Changed { get; } = changed;
        internal bool Disposed { get; private set; }
        public void Dispose()
        {
            Disposed = true;
            owner.Remove(this);
        }
    }
}
