using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Dako;

internal static partial class CommandMath
{
    private static readonly Dictionary<string, (string Kind, double Factor)> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mm"] = ("length", .001), ["cm"] = ("length", .01), ["m"] = ("length", 1), ["km"] = ("length", 1000),
        ["in"] = ("length", .0254), ["ft"] = ("length", .3048), ["yd"] = ("length", .9144), ["mi"] = ("length", 1609.344),
        ["g"] = ("mass", .001), ["kg"] = ("mass", 1), ["oz"] = ("mass", .028349523125), ["lb"] = ("mass", .45359237),
        ["s"] = ("time", 1), ["min"] = ("time", 60), ["h"] = ("time", 3600), ["day"] = ("time", 86400),
        ["ml"] = ("volume", .001), ["l"] = ("volume", 1), ["gal"] = ("volume", 3.785411784),
        ["b"] = ("data", 1), ["kb"] = ("data", 1000), ["mb"] = ("data", 1e6), ["gb"] = ("data", 1e9),
        ["tb"] = ("data", 1e12), ["kib"] = ("data", 1024), ["mib"] = ("data", 1048576),
        ["gib"] = ("data", 1073741824), ["tib"] = ("data", 1099511627776)
    };

    internal static string? Solve(string query)
    {
        if (query.Length is 0 or > 120)
            return null;
        var value = query.Trim();
        var percent = Percentage().Match(value);
        if (percent.Success &&
            double.TryParse(percent.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) &&
            double.TryParse(percent.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var whole))
        {
            var part = rate / 100 * whole;
            return double.IsFinite(part) ? part.ToString("G10", CultureInfo.InvariantCulture) : null;
        }
        if (DateExpression().IsMatch(value))
            return CalendarMath(value, DateOnly.FromDateTime(DateTime.Today));
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return null;
        var conversion = Conversion().Match(query.Trim());
        if (conversion.Success && double.TryParse(conversion.Groups[1].Value, NumberStyles.Float,
            CultureInfo.InvariantCulture, out var number))
        {
            var from = conversion.Groups[2].Value.ToLowerInvariant();
            var to = conversion.Groups[3].Value.ToLowerInvariant();
            if (from is "c" or "f" or "k" && to is "c" or "f" or "k")
            {
                var celsius = from == "f" ? (number - 32) * 5 / 9 : from == "k" ? number - 273.15 : number;
                var result = to == "f" ? (celsius * 9 / 5) + 32 : to == "k" ? celsius + 273.15 : celsius;
                return double.IsFinite(result) ? $"{result:G10} °{to.ToUpperInvariant()}" : null;
            }
            if (Units.TryGetValue(from, out var source) && Units.TryGetValue(to, out var destination) && source.Kind == destination.Kind)
            {
                var result = number * source.Factor / destination.Factor;
                var label = to;
                if (destination.Kind == "data")
                    label = to.Length switch
                    {
                        1 => "B",
                        2 when to == "kb" => "kB",
                        2 => to.ToUpperInvariant(),
                        _ => $"{char.ToUpperInvariant(to[0])}iB"
                    };
                return double.IsFinite(result) ? $"{result:G10} {label}" : null;
            }
        }

        if (!Arithmetic().IsMatch(query) || !query.ContainsAnyOperator())
            return null;
        try
        {
            using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
            var result = table.Compute(query, "");
            return result is double calculated && !double.IsFinite(calculated) ? null : Convert.ToString(result, CultureInfo.InvariantCulture);
        }
        catch (Exception error) when (error is InvalidExpressionException or FormatException or ArithmeticException) { return null; }
    }

    internal static string? CalendarMath(string expression, DateOnly today)
    {
        var date = DateExpression().Match(expression);
        if (!date.Success)
            return null;
        var left = date.Groups["left"].Value;
        var right = date.Groups["right"].Value;
        var op = date.Groups["op"].Value;
        var unit = date.Groups["unit"].Value.ToLowerInvariant();
        bool IsDate(string text, out DateOnly result)
        {
            if (text.Equals("today", StringComparison.OrdinalIgnoreCase))
            {
                result = today;
                return true;
            }
            return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
        }

        if (unit.Length == 0)
        {
            if (op != "-")
                return null;
            if (IsDate(left, out var start) && IsDate(right, out var end))
            {
                var days = start.DayNumber - end.DayNumber;
                return $"{days} {(Math.Abs(days) == 1 ? "day" : "days")}";
            }
            if (TimeOnly.TryParseExact(left, "HH:mm", out var first) && TimeOnly.TryParseExact(right, "HH:mm", out var second))
            {
                var difference = first.ToTimeSpan() - second.ToTimeSpan();
                return $"{(difference < TimeSpan.Zero ? "-" : "")}{difference.Duration():hh\\:mm}";
            }
            return null;
        }

        if (!int.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            return null;
        if (op == "-")
            count = -count;
        try
        {
            if (IsDate(left, out var start))
            {
                DateOnly? result = unit switch
                {
                    "day" or "days" => start.AddDays(count),
                    "week" or "weeks" => start.AddDays(checked(count * 7)),
                    "month" or "months" => start.AddMonths(count),
                    "year" or "years" => start.AddYears(count),
                    _ => null
                };
                return result?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            if (TimeOnly.TryParseExact(left, "HH:mm", out var time))
            {
                if (unit is "hour" or "hours")
                    return time.AddHours(count % 24).ToString("HH:mm", CultureInfo.InvariantCulture);
                if (unit is "minute" or "minutes")
                    return time.AddMinutes(count % 1440).ToString("HH:mm", CultureInfo.InvariantCulture);
            }
        }
        catch (Exception error) when (error is ArgumentOutOfRangeException or OverflowException) { }
        return null;
    }

    private static bool ContainsAnyOperator(this string text) => text.IndexOfAny(['+', '-', '*', '/', '%']) >= 0;

    [GeneratedRegex(@"\A([+-]?\d+(?:\.\d+)?)\s*([a-z]+)\s+(?:to|in)\s+([a-z]+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Conversion();

    [GeneratedRegex(@"\A([+-]?\d+(?:\.\d+)?)\s*%\s+of\s+([+-]?\d+(?:\.\d+)?)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Percentage();

    [GeneratedRegex(@"\A[0-9().+\-*/% \t]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Arithmetic();

    [GeneratedRegex(@"\A(?<left>today|\d{4}-\d{2}-\d{2}|\d{2}:\d{2})\s*(?<op>[+-])\s*(?<right>today|\d{4}-\d{2}-\d{2}|\d{2}:\d{2}|\d+)(?:\s+(?<unit>days?|weeks?|months?|years?|hours?|minutes?))?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DateExpression();
}
