namespace Dako;

internal static class TopResults
{
    internal static T[] Select<T>(IEnumerable<T> candidates, int limit, IComparer<T> bestFirst)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var worstFirst = Comparer<T>.Create((a, b) => bestFirst.Compare(b, a));
        var heap = new PriorityQueue<T, T>(limit, worstFirst);
        foreach (var item in candidates)
        {
            if (heap.Count < limit)
                heap.Enqueue(item, item);
            else if (bestFirst.Compare(item, heap.Peek()) < 0)
                heap.EnqueueDequeue(item, item);
        }
        var selected = new T[heap.Count];
        for (var index = selected.Length - 1; index >= 0; index--)
            selected[index] = heap.Dequeue();
        return selected;
    }
}
