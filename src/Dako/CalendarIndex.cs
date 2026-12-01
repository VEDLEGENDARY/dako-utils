using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Dako;

internal sealed class CalendarIndex
{
    private static readonly ConditionalWeakTable<IReadOnlyList<IslandAppointment>, CalendarIndex> Cache = new();
    private readonly Dictionary<DateOnly, IslandAppointment[]> days;
    private readonly (DateTime Time, IslandAppointment Item)[] starts;
    private readonly (DateTime Time, IslandAppointment Item)[] ends;

    private CalendarIndex(IReadOnlyList<IslandAppointment> appointments)
    {
        var groups = new Dictionary<DateOnly, List<IslandAppointment>>();
        foreach (var item in appointments)
        {
            var first = DateOnly.FromDateTime(item.DisplayDay);
            for (int offset = 0; offset < 62 && item.OccursOn(first.AddDays(offset).ToDateTime(TimeOnly.MinValue)); offset++)
            {
                var day = first.AddDays(offset);
                if (!groups.TryGetValue(day, out var group))
                    groups[day] = group = [];
                group.Add(item);
            }
        }
        days = groups.ToDictionary(pair => pair.Key, pair => pair.Value.OrderByDescending(item => item.AllDay)
            .ThenBy(item => item.Start).ToArray());
        starts = appointments.Where(item => !item.AllDay).Select(item => (item.Start.ToUniversalTime(), item))
            .OrderBy(entry => entry.Item1).ToArray();
        ends = appointments.Where(item => !item.AllDay && item.End.HasValue).Select(item => (item.End!.Value.ToUniversalTime(), item))
            .OrderBy(entry => entry.Item1).ToArray();
    }

    internal static CalendarIndex For(IReadOnlyList<IslandAppointment> appointments) =>
        Cache.GetValue(appointments, static entries => new CalendarIndex(entries));

    internal IReadOnlyList<IslandAppointment> On(DateTime day) => days.GetValueOrDefault(DateOnly.FromDateTime(day)) ?? [];

    internal IEnumerable<IslandAppointment> Starting(DateTime now, DateTime until) => InRange(starts, now, until);
    internal IEnumerable<IslandAppointment> Ending(DateTime now, DateTime until) => InRange(ends, now, until);

    private static IEnumerable<IslandAppointment> InRange((DateTime Time, IslandAppointment Item)[] sorted, DateTime now, DateTime end)
    {
        int first = 0;
        int after = sorted.Length;
        while (first < after)
        {
            int middle = first + (after - first) / 2;
            if (sorted[middle].Time <= now) first = middle + 1;
            else after = middle;
        }
        for (int index = first; index < sorted.Length && sorted[index].Time <= end; index++)
            yield return sorted[index].Item;
    }
}
