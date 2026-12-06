using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Dako.Controls;

internal static class KeyedRows
{
    internal static void Update<T, TKey>(ObservableCollection<T> rows, IReadOnlyList<T> next, Func<T, TKey> key,
        IEqualityComparer<TKey>? comparer = null, Action<T>? removing = null, Action<T>? inserted = null) where TKey : notnull
    {
        comparer ??= EqualityComparer<TKey>.Default;
        var wanted = next.Select(key).ToHashSet(comparer);
        var retained = new HashSet<TKey>(comparer);
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            var row = rows[i];
            var id = key(row);
            if (wanted.Contains(id)) retained.Add(id);
            else Remove(i);
        }

        for (int i = 0; i < next.Count; i++)
        {
            var row = next[i];
            var id = key(row);
            int found = rows.Count;
            if (retained.Contains(id))
            {
                found = i;
                while (found < rows.Count && !comparer.Equals(key(rows[found]), id)) found++;
            }
            if (found == rows.Count)
            {
                rows.Insert(i, row);
                inserted?.Invoke(row);
            }
            else
            {
                if (found != i) rows.Move(found, i);
                if (!EqualityComparer<T>.Default.Equals(rows[i], row)) rows[i] = row;
            }
        }

        for (int i = rows.Count - 1; i >= next.Count; i--) Remove(i);

        void Remove(int index)
        {
            removing?.Invoke(rows[index]);
            rows.RemoveAt(index);
        }
    }
}
