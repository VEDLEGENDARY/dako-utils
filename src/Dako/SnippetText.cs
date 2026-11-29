using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Dako;

internal sealed record TextSnippet(string Trigger, string Text)
{
    internal const int MaxTriggerLength = 30;

    internal static bool ValidTrigger(string? trigger) =>
        !string.IsNullOrWhiteSpace(trigger) && trigger.Length <= MaxTriggerLength &&
        Regex.IsMatch(trigger, @"\A[a-zA-Z0-9]+\z", RegexOptions.CultureInvariant);
}

internal static partial class SnippetText
{
    internal static string Expand(string source, DateTime now, Func<string> clipboard) => Variables().Replace(source, match =>
        match.Groups[1].Value.ToLowerInvariant() switch
        {
            "date" => now.ToString("d"),
            "time" => now.ToString("t"),
            "datetime" => now.ToString("g"),
            "clipboard" => clipboard(),
            "iso-date" => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "iso-time" => now.ToString("HH:mm", CultureInfo.InvariantCulture),
            _ => match.Value
        });

    [GeneratedRegex(@"\{\{(date|time|datetime|clipboard|iso-date|iso-time)\}\}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Variables();
}
