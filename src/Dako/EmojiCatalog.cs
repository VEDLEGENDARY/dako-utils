using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace Dako;

internal static class EmojiCatalog
{
    private static readonly Lazy<QuickAction[]> Entries = new(Read);
    internal static IReadOnlyList<QuickAction> Actions => Entries.Value;

    private static QuickAction[] Read()
    {
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dako.EmojiData")
            ?? throw new InvalidDataException("The Unicode emoji catalog is unavailable.");
        using var text = new StreamReader(source);
        var entries = new List<QuickAction>();
        string synonyms = string.Empty;
        string category = string.Empty;
        while (text.ReadLine() is { } line)
        {
            if (line.StartsWith("# group: ", StringComparison.Ordinal)) category = line[9..];
            if (line.StartsWith("# subgroup: ", StringComparison.Ordinal)) synonyms = line[12..].Replace('-', ' ');
            var marker = line.IndexOf('#');
            if (marker < 0 || !line[..marker].Contains("fully-qualified", StringComparison.Ordinal))
                continue;
            var columns = line[(marker + 1)..].Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 3) continue;
            var glyph = columns[0];
            var title = string.Join(" ", columns.Skip(2));
            string alias = glyph switch
            {
                "😀" => "smile happy grin",
                "😂" => "laugh lol",
                "❤️" => "love heart",
                "🙏" => "thank you thanks prayer",
                "👍" => "yes like thumbs up",
                "✅" => "check done success",
                "🎉" => "party celebrate congratulations",
                _ => string.Empty
            };
            entries.Add(new QuickAction(glyph + "  " + title, () => Clipboard.SetText(glyph), $"{category} {synonyms} {alias}",
                QuickCategory.Emoji));
        }
        return entries.ToArray();
    }
}
