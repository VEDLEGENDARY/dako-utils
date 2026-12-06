using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit.Abstractions;

namespace Dako.Tests;

public sealed class DesignAuditTests(ITestOutputHelper output)
{
    private static readonly Regex Literals = new(
        """\bColor\.From(?:Rgb|Argb|ScRgb)\s*\(|["']#[0-9a-fA-F]{6,8}["']|\bnew\s+CornerRadius\(\s*\d|\b(?:CornerRadius|FontSize)\s*=\s*["']?\d|\bProperty="FontSize"\s+Value="\d""",
        RegexOptions.CultureInvariant);

    private static readonly Regex MotionLiterals = new(
        """\bTimeSpan\.FromMilliseconds\s*\(|\bnew\s+Spring(?:Spec)?\s*\(|\bBeginAnimation\s*\(|\bBeginStoryboard\b|\bDuration\s*=\s*"\d""",
        RegexOptions.CultureInvariant);

    [Fact]
    public void SharedThemeAuditsExistingLiteralsAndRejectsNewOnes()
        => Audit(Literals, "LegacyUiLiterals.txt", false);

    [Fact]
    public void MotionLiteralsOnlyGrowThroughSharedTokensAndEffects()
        => Audit(MotionLiterals, "LegacyMotionLiterals.txt", true);

    private void Audit(Regex rule, string allowlist, bool motion, bool exact = false, string? excluded = null) =>
        Audit((_, content) => rule.Count(content), allowlist, motion, exact, excluded);

    private void Audit(Func<string, string, int> rule, string allowlist, bool motion = false, bool exact = false,
        string? excluded = null, bool includeTheme = false)
    {
        var root = Repository();
        var approved = File.ReadLines(Path.Combine(root, "tests", "Dako.Tests", allowlist))
            .Where(line => !line.StartsWith('#') && line.Length > 0)
            .Select(line => line.Split(' ', 2))
            .ToDictionary(row => row[1], row => int.Parse(row[0]), StringComparer.Ordinal);
        var source = Path.Combine(root, "src", "Dako");
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if ((!relative.EndsWith(".cs", StringComparison.Ordinal) && !relative.EndsWith(".xaml", StringComparison.Ordinal)) ||
                relative == excluded || relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("bin/", StringComparison.Ordinal) ||
                (!motion && !includeTheme && relative.StartsWith("Theme/", StringComparison.Ordinal)) ||
                (motion && (relative is "Motion/Tokens.cs" or "Motion/MotionEffects.cs")))
                continue;
            var count = rule(relative, File.ReadAllText(file));
            var legacy = approved.GetValueOrDefault(relative);
            approved.Remove(relative);
            if ((motion || exact) && count < legacy)
                violations.Add($"{relative}: reduce the recorded count from {legacy} to {count}");
            if (count > 0)
                output.WriteLine($"{relative}: {count} literals ({legacy} recorded)");
            if (count > legacy)
                violations.Add($"{relative}: {count} literals exceed the recorded {legacy}");
        }
        if (motion || exact)
            violations.AddRange(approved.Keys.Select(path => $"{path}: remove the stale allowance"));
        Assert.Empty(violations);
    }

    private static readonly Regex UtilityLiterals = new(
        """\bUtilityUi\.(?:(?:Text|Button|Toggle|ShowDocument)\(\s*|Show\(\s*(?:\w+|this\.\w+)\s*,\s*)(?:[\w.]+\s*\?\?\s*)?\$?\x22""",
        RegexOptions.CultureInvariant);

    [Fact]
    public void PaletteBrushesStayInTheThemeAndPixelCompositing()
        => Audit(new Regex(@"\bBrushes\.(White|Black|Gray|Red|Orange)\b"), "LegacyInkLiterals.txt", false);

    [Fact]
    public void ColorsOnlyShrinkOutsidePaletteAndPixelWork()
        => Audit(new Regex(@"\bColor\.From(?:Rgb|Argb|ScRgb)\s*\("), "LegacyColorLiterals.txt", false,
            exact: true, excluded: "ScreenshotEditor.cs");

    [Fact]
    public void OnlyStartupMayUseNativeMessageBox()
        => Audit(new Regex(@"\bMessageBox\.Show\s*\("), "LegacyMessageBoxes.txt", false, exact: true);

    [Fact]
    public void UtilityLabelsUseResources()
        => Audit(UtilityLiterals, "LegacyUtilityLiterals.txt", false);

    private static readonly HashSet<string> UiProperties = new(StringComparer.Ordinal)
        { "Content", "Text", "ToolTip", "Header", "Title", "Placeholder" };

    [Fact]
    public void VisiblePropertyStringsUseResources() => Audit(UiStringCount, "LegacyVisibleStrings.txt", exact: true, includeTheme: true);

    [Fact]
    public void NamedBrushesUseResources() => Audit(NamedBrushCount, "LegacyNamedBrushes.txt", exact: true, includeTheme: true);

    [Fact]
    public void InlineUtilityBuildersOnlyShrink() => Audit(InlineBuilderCount, "LegacyInlineBuilders.txt", exact: true,
        excluded: "Settings/SettingsSchema.cs", includeTheme: true);

    private static int UiStringCount(string path, string source)
    {
        bool IsVisible(string? value) => value is not null && UiProperties.Contains(value.Split('.')[^1]);
        static bool IsLiteralAttribute(string value) => !string.IsNullOrWhiteSpace(value) &&
            (!value.StartsWith('{') || value.StartsWith("{}", StringComparison.Ordinal));
        if (path.EndsWith(".xaml", StringComparison.Ordinal))
            return XDocument.Parse(source).Descendants().Sum(element =>
                element.Attributes().Count(attribute => IsVisible(attribute.Name.LocalName) && IsLiteralAttribute(attribute.Value)) +
                (element.Name.LocalName == "Setter" && IsVisible(element.Attribute("Property")?.Value) &&
                    element.Attribute("Value") is { } value && IsLiteralAttribute(value.Value) ? 1 : 0) +
                (element.Name.LocalName.Contains('.') && IsVisible(element.Name.LocalName) &&
                    element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)) ? 1 : 0));

        return ParseSource(source).DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Count(assignment => IsVisible(Name(assignment.Left)) && HasLiteralText(assignment.Right));
    }

    private static bool HasLiteralText(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) =>
            !string.IsNullOrWhiteSpace(literal.Token.ValueText),
        InterpolatedStringExpressionSyntax interpolation => interpolation.Contents.OfType<InterpolatedStringTextSyntax>()
            .Any(text => !string.IsNullOrWhiteSpace(text.TextToken.ValueText)),
        ParenthesizedExpressionSyntax parenthesized => HasLiteralText(parenthesized.Expression),
        ConditionalExpressionSyntax conditional => HasLiteralText(conditional.WhenTrue) || HasLiteralText(conditional.WhenFalse),
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) || binary.IsKind(SyntaxKind.CoalesceExpression) =>
            HasLiteralText(binary.Left) || HasLiteralText(binary.Right),
        SwitchExpressionSyntax selection => selection.Arms.Any(arm => HasLiteralText(arm.Expression)),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax format } call
            when format.Name.Identifier.ValueText == "Format" && Name(format.Expression) is "string" or "String" =>
            call.ArgumentList.Arguments.Any(argument => HasLiteralText(argument.Expression)),
        _ => false
    };

    private static int NamedBrushCount(string path, string source) => path.EndsWith(".xaml", StringComparison.Ordinal)
        ? XDocument.Parse(source).Descendants().SelectMany(element => element.Attributes()).Sum(attribute =>
            Regex.Count(attribute.Value, @"\bBrushes\s*\.\s*(?!Transparent\b)\w+"))
        : ParseSource(source).DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Count(member => Name(member.Expression) == "Brushes" && member.Name.Identifier.ValueText != "Transparent");

    private static int InlineBuilderCount(string path, string source) => path.EndsWith(".cs", StringComparison.Ordinal) &&
        ParseSource(source).DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
            call.Expression is MemberAccessExpressionSyntax member && Name(member.Expression) == "UtilityUi" &&
            member.Name.Identifier.ValueText is "Toggle" or "Button" or "Check") ? 1 : 0;

    private static SyntaxNode ParseSource(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static string? Name(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        PredefinedTypeSyntax predefined => predefined.Keyword.ValueText,
        _ => null
    };

    [Fact]
    public void TriggerBrushAssignmentsUseStateSurface()
    {
        var root = Repository();
        var limits = File.ReadLines(Path.Combine(root, "tests", "Dako.Tests", "LegacyBrushTriggers.txt"))
            .Where(line => line.Length > 0 && !line.StartsWith('#')).Select(line => line.Split(' ', 2))
            .ToDictionary(row => row[1], row => int.Parse(row[0]), StringComparer.Ordinal);
        string source = Path.Combine(root, "src", "Dako");
        foreach (var file in Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (relative.StartsWith("obj/") || relative.StartsWith("bin/")) continue;
            var document = XDocument.Load(file);
            int actual = document.Descendants().Count(setter => setter.Name.LocalName == "Setter" &&
                setter.Parent?.Name.LocalName is "Trigger" or "DataTrigger" or "MultiTrigger" or "MultiDataTrigger" &&
                setter.Attribute("Property") is { } property && !property.Value.Contains(':') &&
                property.Value.Split('.')[^1] is "Background" or "BorderBrush" or "Foreground" or "Fill" or "Stroke");
            Assert.True(actual <= limits.GetValueOrDefault(relative), $"{relative} has {actual} plain brush setters in triggers.");
        }
    }

    [Theory]
    [InlineData("Dark", "#FFFFFFFF")]
    [InlineData("Dark", "#FF000000")]
    [InlineData("Light", "#FFFFFFFF")]
    [InlineData("Light", "#FF000000")]
    [InlineData("Dark", "#FFF29924")]
    [InlineData("Light", "#FF35266F")]
    public void ReadableRolesMeetContrastTarget(string theme, string wallpaper)
    {
        var file = XDocument.Load(Path.Combine(Repository(), "src", "Dako", "Theme", $"Tokens.{theme}.xaml"));
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace keys = "http://schemas.microsoft.com/winfx/2006/xaml";
        var brushes = file.Root!.Elements(ns + "SolidColorBrush")
            .ToDictionary(element => (string)element.Attribute(keys + "Key")!, element => (string)element.Attribute("Color")!);
        var material = Composite(Parse(brushes["Glass.Plate"]), Parse(wallpaper));
        foreach (var grain in new[] { (12 / 255d, 0d, 0d, 0d), (12 / 255d, 1d, 1d, 1d) })
        {
            var backing = Composite((12 / 255d, 1, 1, 1), Composite(grain, material));
            foreach (var role in new[] { "Label.Primary", "Label.Secondary", "Label.Tertiary" })
            {
                var text = Composite(Parse(brushes[role]), backing);
                double a = Luminance(text), b = Luminance(backing);
                Assert.True((Math.Max(a, b) + .05) / (Math.Min(a, b) + .05) >= 4.5, role);
            }
        }
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void GraphPaletteIsReadable(string theme)
    {
        var file = XDocument.Load(Path.Combine(Repository(), "src", "Dako", "Theme", $"Tokens.{theme}.xaml"));
        var colors = file.Root!.Elements().Where(node => node.Attribute("Color") is not null)
            .ToDictionary(node => node.Attributes().Single(attribute => attribute.Name.LocalName == "Key").Value,
                node => Parse(node.Attribute("Color")!.Value));
        var background = Luminance(colors["Glass.PlateSolid"]);
        foreach (var key in new[] { "Data.Cpu", "Data.Gpu", "Data.Memory", "Data.Network", "Data.Disk" })
        {
            double foreground = Luminance(colors[key]);
            Assert.True((Math.Max(foreground, background) + .05) / (Math.Min(foreground, background) + .05) >= 3, key);
        }
    }

    [Fact]
    public void IconMarkupIsOwnedByTheRegistry()
    {
        string source = Path.Combine(Repository(), "src", "Dako");
        Assert.All(Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith("IconRegistry.cs", StringComparison.Ordinal)),
            file => Assert.DoesNotContain("Geometry.Parse(", File.ReadAllText(file)));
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
