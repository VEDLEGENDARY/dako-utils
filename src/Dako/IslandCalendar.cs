using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using static Dako.ShellStrings;

namespace Dako;

internal sealed record IslandAppointment(DateTime Start, DateTime? End, bool AllDay, string Title, DateTime DisplayDay)
{
    internal string CalendarName { get; init; } = string.Empty;
    internal string Location { get; init; } = string.Empty;
    internal string CountdownKey { get; init; } = string.Empty;
    internal Color CalendarColor { get; init; } = Dako.ThemeInk.Color("Accent");
    internal bool OccursOn(DateTime day) => Start < day.Date.AddDays(1) &&
        (End is { } end && end > Start ? end : Start.AddTicks(1)) > day.Date;
    internal string TimeLabel
    {
        get
        {
            if (AllDay)
                return Text("IslandCalendarAllDay");
            var start = Label(Start);
            if (End is not { } end || end <= Start)
                return start;
            return Start.Date == DisplayDay && end.AddSeconds(-1).Date == DisplayDay
                ? $"{start} · {Label(end)}" : $"{start} → {Label(end)}";

            string Label(DateTime time) => time.Date == DisplayDay ? $"{time:t}" : $"{time:M}, {time:t}";
        }
    }
}

internal sealed class IslandCalendarTooLargeException() : IOException("The calendar file exceeds 8 MiB.");

internal readonly record struct CalendarStamp(DateTime Day, DateTime LastWrite, long Length, long Version);

internal static class IslandCalendar
{
    internal static CalendarStamp Stamp(string path)
    {
        var day = DateTime.Today;
        try
        {
            var file = new FileInfo(path);
            var version = CalendarStore.Version(file.FullName);
            return file.Exists ? new CalendarStamp(day, file.LastWriteTimeUtc, file.Length, version)
                : new CalendarStamp(day, default, -1, version);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        return new CalendarStamp(day, default, -1, 0);
    }

    internal static DateTime WeekStart(DateTime day) => day.Date.AddDays(-((7 + (int)day.DayOfWeek -
        (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek) % 7));

    internal static IReadOnlyList<IslandAppointment> ReadRange(string path, DateTime localToday, int days)
    {
        const int occurrenceLimit = 512;
        if (days is < 1 or > 62)
            throw new ArgumentOutOfRangeException(nameof(days));
        var calendarIdentity = Path.GetFullPath(path).ToUpperInvariant();
        var today = localToday.Date;
        var first = new CalDateTime(today, TimeZoneInfo.Local.Id);
        var last = new CalDateTime(today.AddDays(days), TimeZoneInfo.Local.Id);
        return CalendarStore.Read(path, calendars => calendars.SelectMany(calendar =>
        {
            string name = calendar.Properties.Get<string>("X-WR-CALNAME")?.Trim() ?? string.Empty;
            if (name.Length == 0)
                name = Path.GetFileNameWithoutExtension(path);
            var color = CalendarColor(calendar.Properties.Get<string>("X-APPLE-CALENDAR-COLOR"));
            return calendar.GetOccurrences(first).TakeWhileBefore(last)
            .Where(occurrence => occurrence.Source is CalendarEvent item &&
                !string.Equals(item.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            .Take(occurrenceLimit).Select(occurrence => (Occurrence: occurrence, Name: name, Color: color));
        })
            .Select(entry =>
            {
                var occurrence = entry.Occurrence;
                var time = occurrence.Period.StartTime;
                var start = LocalTime(time);
                var end = occurrence.Period.EffectiveEndTime is { } until ? LocalTime(until) : (DateTime?)null;
                var appointment = (CalendarEvent)occurrence.Source;
                var title = appointment.Summary;
                return new IslandAppointment(start, end, !time.HasTime,
                    string.IsNullOrWhiteSpace(title) ? Text("IslandCalendarUntitled") : title.Trim(),
                    start.Date < today ? today : start.Date)
                    { CalendarName = entry.Name, CalendarColor = entry.Color,
                        Location = appointment.Location?.Trim() ?? string.Empty,
                        CountdownKey = CountdownIdentity(calendarIdentity, appointment, time) };
            })
            .Where(item => item.Start >= today || item.End > today)
            .OrderBy(item => item.Start)
            .Take(occurrenceLimit)
            .ToArray());
    }

    private static string CountdownIdentity(string calendar, CalendarEvent appointment, CalDateTime start)
    {
        if (string.IsNullOrWhiteSpace(appointment.Uid))
            return string.Empty;
        var occurrence = appointment.RecurrenceIdentifier?.StartTime ??
            (appointment.RecurrenceRule is not null || appointment.RecurrenceDates.GetAllPeriods().Any() ? start : null);
        string original = occurrence is null ? string.Empty : occurrence.IsFloating
            ? "local:" + occurrence.Value.Ticks.ToString(CultureInfo.InvariantCulture)
            : "utc:" + occurrence.AsUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(calendar + "\0" + appointment.Uid + "\0" + original)));
    }

    private static Color CalendarColor(string? value)
    {
        var hex = value?.Trim().TrimStart('#');
        if (hex is { Length: 6 or 8 } &&
            byte.TryParse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte red) &&
            byte.TryParse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte green) &&
            byte.TryParse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte blue))
        {
            byte alpha = 255;
            if (hex.Length == 8 && !byte.TryParse(hex.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out alpha))
                return Dako.ThemeInk.Color("Accent");
            return Color.FromArgb(alpha, red, green, blue);
        }
        return Dako.ThemeInk.Color("Accent");
    }

    private static DateTime LocalTime(CalDateTime value) =>
        !value.HasTime || value.IsFloating ? value.Value : value.AsUtc.ToLocalTime();
}
