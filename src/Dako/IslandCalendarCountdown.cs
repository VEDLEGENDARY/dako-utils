using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Dako;

internal sealed record IslandCalendarCountdown(IslandAppointment Event, DateTime Target, bool Ongoing)
{
    internal const int DefaultLeadMinutes = 60;
    internal const int MinLeadMinutes = 5;
    internal const int MaxLeadMinutes = 240;

    internal int RemainingSeconds(DateTime now) =>
        (int)Math.Max(0, Math.Ceiling((Target.ToUniversalTime() - now.ToUniversalTime()).TotalSeconds));

    internal static IslandCalendarCountdown? Find(IReadOnlyList<IslandAppointment> events, DateTime now,
        bool starts, bool ends, int leadMinutes, IReadOnlyDictionary<string, DateTime>? choices = null)
    {
        if (!starts && !ends && choices is not { Count: > 0 })
            return null;
        var instant = now.ToUniversalTime();
        var lead = TimeSpan.FromMinutes(Math.Clamp(leadMinutes, MinLeadMinutes, MaxLeadMinutes));
        IslandCalendarCountdown? next = null;
        DateTime nearest = DateTime.MaxValue;
        var index = CalendarIndex.For(events);
        if (starts || choices is { Count: > 0 })
            foreach (var item in index.Starting(instant, instant + lead))
                if (starts || item.CountdownKey.Length > 0 && choices?.ContainsKey(item.CountdownKey) == true)
                {
                    Consider(item, item.Start, item.Start.ToUniversalTime(), ongoing: false);
                    break;
                }
        if (ends)
            foreach (var item in index.Ending(instant, instant.AddHours(1)))
                if (item.Start.ToUniversalTime() <= instant && item.End is { } end)
                {
                    Consider(item, end, end.ToUniversalTime(), ongoing: true);
                    break;
                }
        return next;

        void Consider(IslandAppointment item, DateTime localTarget, DateTime target, bool ongoing)
        {
            if (target < nearest || (target == nearest && ongoing && next?.Ongoing != true))
            {
                nearest = target;
                next = new IslandCalendarCountdown(item, localTarget, ongoing);
            }
        }
    }

    internal static Dictionary<string, DateTime>? Reconcile(IReadOnlyDictionary<string, DateTime> choices,
        IReadOnlyList<IslandAppointment> events, DateTime now)
    {
        if (choices.Count == 0)
            return null;
        var updated = new Dictionary<string, DateTime>(choices, StringComparer.Ordinal);
        foreach (var item in events)
            if (updated.ContainsKey(item.CountdownKey))
                updated[item.CountdownKey] = item.End ?? item.Start;
        foreach (var (key, end) in updated)
            if (end <= now)
                updated.Remove(key);
        if (updated.Count != choices.Count)
            return updated;
        foreach (var (key, end) in updated)
            if (choices[key] != end)
                return updated;
        return null;
    }
}

internal sealed class IslandCalendarCountdownFeed
{
    private string? path;
    private CalendarStamp? stamp;
    private int generation;
    private bool queued;
    private Task? pending;
    private bool errorLogged;
    internal IReadOnlyList<IslandAppointment> Events { get; private set; } = [];

    internal void Clear() => ChangePath(null);

    internal void Refresh(string? requestedPath, Action changed)
    {
        if (!string.Equals(requestedPath, path, StringComparison.Ordinal))
            ChangePath(requestedPath);
        if (string.IsNullOrWhiteSpace(path))
            return;
        if (pending is { IsCompleted: false })
        {
            queued = true;
            return;
        }
        pending = DrainAsync(path, generation, changed);
    }

    private async Task DrainAsync(string file, int revision, Action changed)
    {
        do
        {
            queued = false;
            await ReadAsync(file, stamp, revision, changed);
        } while (queued && revision == generation);
    }

    private void ChangePath(string? value)
    {
        path = value;
        generation++;
        queued = false;
        stamp = null;
        pending = null;
        errorLogged = false;
        Events = [];
    }

    private async Task ReadAsync(string file, CalendarStamp? previous,
        int revision, Action changed)
    {
        CalendarStamp current;
        IReadOnlyList<IslandAppointment>? items;
        try
        {
            (current, items) = await Task.Run(() =>
            {
                var observed = IslandCalendar.Stamp(file);
                if (observed == previous)
                    return (observed, (IReadOnlyList<IslandAppointment>?)null);
                return (observed, observed.Length < 0 ? [] : IslandCalendar.ReadRange(file, observed.Day.AddDays(-1), 8));
            });
        }
        catch (Exception error)
        {
            if (revision != generation)
                return;
            stamp = null;
            if (!errorLogged)
                SettingsStore.Log(error);
            errorLogged = true;
            if (Events.Count > 0)
            {
                Events = [];
                changed();
            }
            return;
        }
        if (revision != generation)
            return;
        if (items is null)
        {
            if (current.Length >= 0)
                changed();
            return;
        }
        errorLogged = false;
        stamp = current;
        Events = items;
        changed();
    }
}
