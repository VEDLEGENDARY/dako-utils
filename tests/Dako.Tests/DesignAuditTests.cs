using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace Dako.Tests;

public sealed class DesignAuditTests(ITestOutputHelper output)
{
    private static readonly Regex Literals = new(
        """\bColor\.From(?:Rgb|Argb|ScRgb)\s*\(|["']#[0-9a-fA-F]{6,8}["']|\bnew\s+CornerRadius\(\s*\d|\b(?:CornerRadius|FontSize)\s*=\s*["']?\d|\bProperty="FontSize"\s+Value="\d""",
        RegexOptions.CultureInvariant);

    [Fact]
    public void SharedThemeAuditsExistingLiteralsAndRejectsNewOnes()
    {
        var root = Repository();
        var approved = File.ReadLines(Path.Combine(root, "tests", "Dako.Tests", "LegacyUiLiterals.txt"))
            .Where(line => !line.StartsWith('#') && line.Length > 0)
            .Select(line => line.Split(' ', 2))
            .ToDictionary(row => row[1], row => int.Parse(row[0]), StringComparer.Ordinal);
        var source = Path.Combine(root, "src", "Dako");
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if ((!relative.EndsWith(".cs", StringComparison.Ordinal) && !relative.EndsWith(".xaml", StringComparison.Ordinal)) ||
                relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("bin/", StringComparison.Ordinal) ||
                relative.StartsWith("Theme/", StringComparison.Ordinal))
                continue;
            var count = Literals.Count(File.ReadAllText(file));
            var legacy = approved.GetValueOrDefault(relative);
            if (count > 0)
                output.WriteLine($"{relative}: {count} literals ({legacy} recorded)");
            if (count > legacy)
                violations.Add($"{relative}: {count} literals exceed the recorded {legacy}");
        }
        Assert.Empty(violations);
    }

    [Theory]
    [InlineData("Dark", "#FFFFFFFF")]
    [InlineData("Dark", "#FF000000")]
    [InlineData("Light", "#FFFFFFFF")]
    [InlineData("Light", "#FF000000")]
    public void ReadableRolesMeetContrastTarget(string theme, string wallpaper)
    {
        var file = XDocument.Load(Path.Combine(Repository(), "src", "Dako", "Theme", $"Tokens.{theme}.xaml"));
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace keys = "http://schemas.microsoft.com/winfx/2006/xaml";
        var brushes = file.Root!.Elements(ns + "SolidColorBrush")
            .ToDictionary(element => (string)element.Attribute(keys + "Key")!, element => (string)element.Attribute("Color")!);
        var backing = Composite(Parse(brushes["Glass.Plate"]), Parse(wallpaper));
        foreach (var role in new[] { "Label.Primary", "Label.Secondary", "Label.Tertiary" })
        {
            var text = Composite(Parse(brushes[role]), backing);
            double a = Luminance(text), b = Luminance(backing);
            Assert.True((Math.Max(a, b) + .05) / (Math.Min(a, b) + .05) >= 4.5, role);
        }
    }

    private static (double A, double R, double G, double B) Parse(string hex)
    {
        uint packed = Convert.ToUInt32(hex[1..], 16);
        return (hex.Length == 7 ? 1 : (packed >> 24) / 255d,
            ((packed >> 16) & 255) / 255d, ((packed >> 8) & 255) / 255d, (packed & 255) / 255d);
    }

    private static (double A, double R, double G, double B) Composite(
        (double A, double R, double G, double B) above, (double A, double R, double G, double B) below) =>
        (1, above.R * above.A + below.R * (1 - above.A), above.G * above.A + below.G * (1 - above.A),
            above.B * above.A + below.B * (1 - above.A));

    private static double Luminance((double A, double R, double G, double B) color) =>
        .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);

    private static double Linear(double x) => x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);

    private static string Repository()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "Dako.sln")))
                return current.FullName;
        throw new InvalidOperationException("Run this audit from a Dako checkout.");
    }
}
