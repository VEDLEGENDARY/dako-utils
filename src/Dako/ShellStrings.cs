using System.Globalization;
using System.Resources;

namespace Dako;

internal static class ShellStrings
{
    private static readonly ResourceManager Resources = new("Dako.Strings", typeof(ShellStrings).Assembly);

    internal static string Text(string key) => Resources.GetString(key) ?? key;
    internal static string Text(string key, CultureInfo culture) => Resources.GetString(key, culture) ?? key;
}
