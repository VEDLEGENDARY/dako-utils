using System;
using System.Collections.Generic;
using System.Linq;

namespace Dako;

internal static class CleanUrl
{
    private static readonly HashSet<string> Tracking = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "dclid", "msclkid", "igshid", "mkt_tok", "ttclid", "twclid", "yclid",
        "gbraid", "wbraid", "mc_cid", "mc_eid", "_hsenc", "_hsmi"
    };

    internal static string Clean(string text)
    {
        var original = text.Trim();
        if (original.Any(char.IsWhiteSpace) || !Uri.TryCreate(original, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return text;

        var query = original.IndexOf('?');
        var fragment = original.IndexOf('#');
        if (query < 0 || fragment >= 0 && fragment < query)
            return text;
        var end = fragment < 0 ? original.Length : fragment;
        var parameters = original[(query + 1)..end].Split('&');
        if (parameters.Any(parameter => IsSigningKey(Key(parameter))))
            return text;
        var kept = parameters.Where(parameter =>
        {
            var key = Key(parameter);
            return !key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) && !Tracking.Contains(key);
        }).ToArray();
        if (kept.Length == parameters.Length)
            return text;
        return original[..query] + (kept.Length == 0 ? string.Empty : "?" + string.Join('&', kept)) + original[end..];
    }

    private static string Key(string parameter)
    {
        var separator = parameter.IndexOf('=');
        return Uri.UnescapeDataString(separator < 0 ? parameter : parameter[..separator]);
    }

    private static bool IsSigningKey(string key) =>
        key.Equals("signature", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("sig", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("x-amz-signature", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("x-goog-signature", StringComparison.OrdinalIgnoreCase);
}
