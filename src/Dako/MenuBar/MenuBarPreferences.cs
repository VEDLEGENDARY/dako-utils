using System;
using System.Globalization;
using System.Linq;

namespace Dako;

internal enum MenuBarClock { System, TwelveHour, TwentyFourHour }

internal sealed record MenuBarPreferences
{
    internal static readonly string[] DefaultOrder = ["battery", "network", "volume", "search", "controls", "clock"];

    public bool Solid { get; init; }
    public bool Compact { get; init; }
    public MenuBarClock Clock { get; init; }
    public bool ClockSeconds { get; init; }
    public bool ClockDay { get; init; } = true;
    public string[] Order { get; init; } = [];
    public string[] Hidden { get; init; } = [];

    internal string[] OrderedItems() => (Order ?? [])
        .Where(id => DefaultOrder.Contains(id, StringComparer.Ordinal))
        .Concat(DefaultOrder).Distinct(StringComparer.Ordinal).ToArray();

    internal bool IsVisible(string item) => !(Hidden ?? []).Contains(item, StringComparer.Ordinal);

    internal string FormatClock(DateTime value, bool includeDate)
    {
        var culture = CultureInfo.CurrentCulture;
        var patterns = culture.DateTimeFormat;
        string format = Clock switch
        {
            MenuBarClock.TwelveHour => ClockSeconds ? "h:mm:ss tt" : "h:mm tt",
            MenuBarClock.TwentyFourHour => ClockSeconds ? "HH:mm:ss" : "HH:mm",
            _ => ClockSeconds ? patterns.LongTimePattern : patterns.ShortTimePattern
        };
        string time = value.ToString(format, culture);
        return includeDate && ClockDay ? value.ToString("ddd MMM d", culture) + "  " + time : time;
    }
}
