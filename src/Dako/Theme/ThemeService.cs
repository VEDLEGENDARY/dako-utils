using System;
using System.Windows;
using System.Windows.Media;

namespace Dako.Theme;

internal sealed class ThemeService : IDisposable
{
    private static bool useBlueAccent;
    private static event Action? AccentPreferenceChanged;
    private readonly Application app;
    private readonly ResourceDictionary dark = Load("Theme/Tokens.Dark.xaml");
    private readonly ResourceDictionary light = Load("Theme/Tokens.Light.xaml");
    private ResourceDictionary? active;
    private Environment.Palette? applied;

    internal static bool UseBlueAccent
    {
        set
        {
            if (useBlueAccent == value) return;
            useBlueAccent = value;
            AccentPreferenceChanged?.Invoke();
        }
    }

    internal ThemeService(Application app)
    {
        this.app = app;
        app.Resources.MergedDictionaries.Add(Load("ShellTheme.xaml"));
        Rebuild();
        Environment.Changed += Rebuild;
        AccentPreferenceChanged += Rebuild;
        Environment.Start();
    }

    private static ResourceDictionary Load(string path) =>
        new() { Source = new Uri($"/Dako;component/{path}", UriKind.Relative) };

    private void Rebuild()
    {
        var appearance = Environment.ReadPalette();
        bool isDark = appearance.Dark;
        bool highContrast = appearance.HighContrast.HasValue;
        var accent = appearance.HighContrast?.Highlight ?? (useBlueAccent
            ? isDark ? Color.FromRgb(10, 132, 255) : Color.FromRgb(0, 122, 255)
            : appearance.Accent);
        var effective = appearance with { Accent = accent };
        if (applied == effective) return;
        applied = effective;
        var palette = isDark ? dark : light;
        var resources = app.Resources;
        if (palette != active)
        {
            if (active is not null) resources.MergedDictionaries.Remove(active);
            resources.MergedDictionaries.Add(palette);
            active = palette;
        }

        var surface = ((SolidColorBrush)palette["Glass.PlateSolid"]).Color;
        var strong = ((SolidColorBrush)palette["Label.Primary"]).Color;
        var focus = Contrast(accent, surface) >= 3 ? accent : Color.FromRgb(strong.R, strong.G, strong.B);
        var onAccent = Contrast(accent, Colors.White) >= Contrast(accent, Colors.Black) ? Brushes.White : Brushes.Black;
        resources["Accent"] = resources["ShellAccent"] = resources["Selection.Menu"] = Frozen(accent);
        resources["Accent.Text"] = highContrast ? SystemColors.HighlightTextBrush : onAccent;
        resources["Icon.OnColor"] = highContrast ? SystemColors.WindowTextBrush : Brushes.White;
        resources["ShellSelection"] = highContrast ? SystemColors.HighlightBrush : Frozen(Color.FromArgb(56, accent.R, accent.G, accent.B));
        resources["Selection.Text"] = highContrast ? SystemColors.HighlightTextBrush : palette["Label.Primary"];
        resources["Selection.Stroke"] = highContrast ? SystemColors.HighlightBrush : Frozen(Color.FromArgb(153, focus.R, focus.G, focus.B));
        resources["Focus.Stroke"] = highContrast ? SystemColors.WindowTextBrush : Frozen(focus);
        resources["Focus.Thickness"] = resources["Glass.BorderThickness"] = new Thickness(highContrast ? 2 : 1);
        resources["Caption.Close"] = highContrast ? SystemColors.HighlightBrush : Frozen(Color.FromRgb(196, 43, 28));
        resources["Caption.CloseText"] = highContrast ? SystemColors.HighlightTextBrush : Brushes.White;

        Override(SystemColors.WindowBrush, "Glass.PlateSolid", "ShellWindow", "ShellSurface", "ShellOverlay", "ShellRaised", "ShellInput", "SystemMenuSurface");
        Override(SystemColors.WindowTextBrush, "Label.Primary", "Label.Secondary", "Label.Tertiary", "ShellForeground", "ShellMuted");
        Override(SystemColors.GrayTextBrush, "Label.Disabled");
        Override(SystemColors.WindowTextBrush, "ShellBorder", "ShellRule", "Separator", "Glass.Edge", "Glass.Outline");
        Override(SystemColors.ControlBrush, "Fill.Hover", "Fill.Pressed", "Fill.Control", "ShellHover");

        void Override(Brush brush, params string[] keys)
        {
            foreach (var key in keys)
                if (highContrast) resources[key] = brush;
                else resources.Remove(key);
        }
    }

    private static double Contrast(Color first, Color second)
    {
        double a = Luminance(first), b = Luminance(second);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);

        static double Luminance(Color color) => .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        static double Linear(byte value)
        {
            double channel = value / 255d;
            return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        Environment.Stop();
        Environment.Changed -= Rebuild;
        AccentPreferenceChanged -= Rebuild;
    }
}
