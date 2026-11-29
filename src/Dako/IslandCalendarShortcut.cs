using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCalendarShortcut : IslandReadingTile
{
    private readonly Func<string?> path;
    private readonly Func<string, DateTime, Task<IReadOnlyList<IslandAppointment>>> read;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(5) };
    private IReadOnlyList<IslandAppointment> events = [];
    private string? requestedFile;
    private (DateTime Day, DateTime LastWrite, long Length)? requestedStamp;
    private int generation;
    private bool errorLogged;

    internal IslandCalendarShortcut(Func<string?> path, Action open,
        Func<string, DateTime, Task<IReadOnlyList<IslandAppointment>>>? read = null)
        : base("calendar", Text("IslandCalendar"), open)
    {
        this.path = path;
        this.read = read ?? ((file, today) => Task.Run<IReadOnlyList<IslandAppointment>>(() => IslandCalendar.ReadRange(file, today, 7)));
        refresh.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { if (IsVisible) { refresh.Start(); await RefreshAsync(); } };
        IsVisibleChanged += async (_, _) =>
        {
            if (!IsLoaded) return;
            if (IsVisible) { refresh.Start(); await RefreshAsync(); }
            else Stop();
        };
        Unloaded += (_, _) => Stop();
    }

    private void Stop() { refresh.Stop(); generation++; requestedStamp = null; events = []; }

    internal async Task RefreshAsync()
    {
        if (!IsLoaded || !IsVisible) return;
        var file = path();
        var stamp = string.IsNullOrWhiteSpace(file) ? (DateTime.Today, default(DateTime), -1L) : IslandCalendar.Stamp(file);
        if (file == requestedFile && requestedStamp == stamp)
        {
            RenderEvent(DateTime.Now);
            return;
        }
        var revision = ++generation;
        if (file != requestedFile) errorLogged = false;
        requestedFile = file;
        requestedStamp = stamp;
        events = [];
        RenderEvent(DateTime.Now);
        if (string.IsNullOrWhiteSpace(file) || stamp.Item3 < 0) return;
        try
        {
            var items = await read(file, stamp.Item1);
            if (revision != generation || !IsLoaded || !IsVisible) return;
            events = items;
            errorLogged = false;
            RenderEvent(DateTime.Now);
        }
        catch (Exception error)
        {
            if (revision != generation || !IsLoaded || !IsVisible) return;
            // Retry transient locks without writing the same failure every five seconds.
            requestedStamp = null;
            if (!errorLogged) SettingsStore.Log(error);
            errorLogged = true;
        }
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
