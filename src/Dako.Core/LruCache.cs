namespace Dako;

internal sealed class LruCache<TKey, TValue>(int capacity, IEqualityComparer<TKey>? comparer = null)
    where TKey : notnull
{
    private readonly LinkedList<(TKey Key, TValue Value)> usage = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> entries = new(comparer);
    private readonly int limit = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    internal TValue GetOrAdd(TKey key, Func<TKey, TValue> create)
    {
        if (entries.TryGetValue(key, out var existing))
        {
            usage.Remove(existing);
            usage.AddFirst(existing);
            return existing.Value.Value;
        }
        var value = create(key);
        entries.Add(key, usage.AddFirst((key, value)));
        if (entries.Count > limit && usage.Last is { } oldest)
        {
            usage.RemoveLast();
            entries.Remove(oldest.Value.Key);
        }
        return value;
    }
}
