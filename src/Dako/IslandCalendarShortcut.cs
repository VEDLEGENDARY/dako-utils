using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCalendarShortcut : IslandReadingTile
{
    private readonly Func<string?> path;
    private readonly Func<string, DateTime, Task<IReadOnlyList<IslandAppointment>>> read;
    private IDisposable? watch;
    private IDisposable? boundary;
    private IReadOnlyList<IslandAppointment> events = [];
    private string? requestedFile;
    private CalendarStamp? requestedStamp;
    private bool refreshing;
    private bool queued;
    private int generation;
    private bool errorLogged;

    internal IslandCalendarShortcut(Func<string?> path, Action open,
        Func<string, DateTime, Task<IReadOnlyList<IslandAppointment>>>? read = null)
        : base("calendar", Text("IslandCalendar"), open)
    {
        this.path = path;
        this.read = read ?? ((file, today) => Task.Run<IReadOnlyList<IslandAppointment>>(() => IslandCalendar.ReadRange(file, today, 7)));
        Loaded += (_, _) => SyncVisibility();
        IsVisibleChanged += (_, _) => SyncVisibility();
        Unloaded += (_, _) => Stop();
    }

    private void SyncVisibility()
    {
        if (IsLoaded && IsVisible)
            _ = RefreshAsync();
        else
            Stop();
    }

    private void Stop()
    {
        watch?.Dispose();
        boundary?.Dispose();
        watch = boundary = null;
        generation++;
        queued = false;
        requestedFile = null;
        requestedStamp = null;
        events = [];
        errorLogged = false;
    }

    internal async Task RefreshAsync()
    {
        if (!IsLoaded || !IsVisible) return;
        queued = true;
        if (refreshing) return;

        refreshing = true;
        try
        {
            while (queued && IsLoaded && IsVisible)
            {
                queued = false;
                await RefreshOnceAsync();
            }
        }
        finally { refreshing = false; }
    }

    private async Task RefreshOnceAsync()
    {
        var file = path();
        if (file != requestedFile)
        {
            watch?.Dispose();
            watch = null;
            requestedFile = file;
            requestedStamp = null;
            events = [];
            errorLogged = false;
        }
        var revision = generation;
        if (string.IsNullOrWhiteSpace(file))
        {
            RenderEvent(DateTime.Now);
            ScheduleBoundary(DateTime.Now);
            return;
        }

        watch ??= CalendarStore.Watch(file, Dispatcher, () => _ = RefreshAsync());
        try
        {
            var stamp = await Task.Run(() => IslandCalendar.Stamp(file));
            if (!Current(revision, file)) return;
            if (requestedStamp != stamp)
            {
                var next = stamp.Length >= 0 ? await read(file, stamp.Day) : [];
                if (!Current(revision, file)) return;
                events = next;
                requestedStamp = stamp;
                errorLogged = false;
            }
        }
        catch (Exception error)
        {
            if (!Current(revision, file)) return;
            events = [];
            requestedStamp = null;
            if (!errorLogged) SettingsStore.Log(error);
            errorLogged = true;
        }

        var now = DateTime.Now;
        RenderEvent(now);
        ScheduleBoundary(now);
    }

    private bool Current(int revision, string file) => revision == generation && IsLoaded && IsVisible && path() == file;

    private void ScheduleBoundary(DateTime now)
    {
        boundary?.Dispose();
        boundary = null;
        if (string.IsNullOrWhiteSpace(requestedFile))
            return;

        var due = now.Date.AddDays(1);
        if (Next(events, now) is { } item && item.Start < due)
            due = item.Start;
        if ((watch is null || errorLogged) && now.AddSeconds(30) < due)
            due = now.AddSeconds(30);
        boundary = UiScheduler.Current.At(Dispatcher, new DateTimeOffset(due), () =>
        {
            boundary = null;
            _ = RefreshAsync();
        });
    }

    private void RenderEvent(DateTime now)
    {
        var appointment = Next(events, now);
        var title = appointment is null ? Text("IslandCalendar") : string.IsNullOrWhiteSpace(appointment.Title)
            ? Text("IslandCalendarUntitled") : appointment.Title.Trim();
        Render("calendar", title, appointment is null ? null : StartText(appointment.Start, now, CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture));
    }

    internal static IslandAppointment? Next(IEnumerable<IslandAppointment> events, DateTime now) => events
        .Where(item => !item.AllDay && item.Start > now && item.Start < now.Date.AddDays(7))
        .OrderBy(item => item.Start).ThenBy(item => item.End).ThenBy(item => item.Title, StringComparer.CurrentCulture)
        .FirstOrDefault();

    internal static string StartText(DateTime start, DateTime now, CultureInfo language, CultureInfo? region = null)
    {
        var culture = (CultureInfo)language.Clone();
        if (region is not null) culture.DateTimeFormat.ShortTimePattern = region.DateTimeFormat.ShortTimePattern;
        return start.Date == now.Date ? start.ToString("t", culture)
            : start.ToString("ddd", culture) + ", " + start.ToString("t", culture);
    }
}
