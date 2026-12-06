using System;
using System.Windows;
using System.Windows.Media;

namespace Dako.Theme;

internal sealed class ThemeService : IDisposable
{
    private static bool useBlueAccent;
    private static event Action? AccentPreferenceChanged;
    private static readonly Brush WhiteInk = Frozen(Colors.White);
    private static readonly Brush BlackInk = Frozen(Colors.Black);
    internal static event Action? PaletteChanged;
    private readonly Application app;
    private readonly ResourceDictionary dark = Load("Theme/Tokens.Dark.xaml");
    private readonly ResourceDictionary light = Load("Theme/Tokens.Light.xaml");
    private ResourceDictionary? active;
    private Environment.Palette? applied;
    private double textScale;
    private int preview;
    private static readonly string[] TypeSizes = ["Caption", "Body", "Title", "Header", "Display", "TimerReading"];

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
        app.Resources.MergedDictionaries.Add(Load("Theme/Typography.xaml"));
        app.Resources.MergedDictionaries.Add(Load("Theme/Metrics.xaml"));
        app.Resources.MergedDictionaries.Add(Load("Theme/Motion.xaml"));
        app.Resources.MergedDictionaries.Add(Load("Controls/SurfaceControls.xaml"));
        Rebuild();
        Environment.Changed += Rebuild;
        AccentPreferenceChanged += Rebuild;
        Environment.Start();
    }

    private static ResourceDictionary Load(string path) =>
        new() { Source = new Uri($"/Dako;component/{path}", UriKind.Relative) };

    internal void Preview(int appearance)
    {
        preview = appearance;
        Environment.SetContrastPreview(preview == 3);
        Rebuild();
    }

    private void Rebuild()
    {
        var scale = Environment.TextScale;
        if (textScale != scale)
        {
            textScale = scale;
            foreach (var role in TypeSizes)
                app.Resources[$"Font.{role}"] = (double)app.Resources[$"Font.{role}Base"] * scale;
        }
        var appearance = Environment.ReadPalette();
        appearance = preview switch
        {
            1 => appearance with { Dark = true, HighContrast = null },
            2 => appearance with { Dark = false, HighContrast = null },
            3 => new Environment.Palette(true, Colors.Yellow,
                new Environment.ContrastColors(Colors.Black, Colors.White, Colors.Black, Colors.Silver, Colors.Yellow, Colors.Black)),
            _ => appearance
        };
        bool isDark = appearance.Dark;
        bool highContrast = appearance.HighContrast.HasValue;
        var accent = appearance.HighContrast?.Highlight ?? (useBlueAccent
            ? isDark ? Color.FromRgb(10, 132, 255) : Color.FromRgb(0, 122, 255)
            : appearance.Accent);
        var effective = appearance with { Accent = accent };
        if (applied == effective) return;
        bool syncContrast = highContrast || applied is null || applied.Value.HighContrast.HasValue;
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
        var onAccent = Contrast(accent, Colors.White) >= Contrast(accent, Colors.Black) ? WhiteInk : BlackInk;
        resources["Accent"] = resources["ShellAccent"] = resources["Selection.Menu"] = Frozen(accent);
        var contrast = appearance.HighContrast.GetValueOrDefault();
        resources["Accent.Text"] = highContrast ? Frozen(contrast.HighlightText) : onAccent;
        resources["Icon.OnColor"] = highContrast ? Frozen(contrast.Text) : WhiteInk;
        resources["ShellSelection"] = highContrast ? Frozen(contrast.Highlight) : Frozen(Color.FromArgb(56, accent.R, accent.G, accent.B));
        resources["Selection.Text"] = highContrast ? Frozen(contrast.HighlightText) : palette["Label.Primary"];
        resources["Selection.Stroke"] = highContrast ? Frozen(contrast.Highlight) : Frozen(Color.FromArgb(153, focus.R, focus.G, focus.B));
        resources["Focus.Stroke"] = highContrast ? Frozen(contrast.Text) : Frozen(focus);
        resources["Focus.Thickness"] = resources["Glass.BorderThickness"] = new Thickness(highContrast ? 2 : 1);
        resources["Caption.Close"] = highContrast ? Frozen(contrast.Highlight) : Frozen(Color.FromRgb(196, 43, 28));
        resources["Caption.CloseText"] = highContrast ? Frozen(contrast.HighlightText) : WhiteInk;

        if (syncContrast)
        {
            Override(contrast.Window, "Glass.PlateSolid", "ShellWindow", "ShellRaised", "ShellInput",
                "SystemMenuSurface", "Island.Body", "Island.RailSurface", "TrayGauge.Plate");
            Override(contrast.Text, "Label.Primary", "Label.Secondary", "Label.Tertiary", "ShellBorder", "ShellRule",
                "Separator", "Glass.Edge", "Glass.Outline", "Island.Label", "Island.LabelSecondary", "Island.TileStroke",
                "Island.TrackGrip", "Island.TimerInk", "Island.DownloadSuccess", "Island.CalendarOngoing", "Island.Neutral",
                "Island.NeutralMuted", "Status.Success", "Island.MusicAccent", "Data.Cpu", "Data.Gpu", "Data.Memory",
                "Data.Network", "Data.Disk", "TrayGauge.Fill");
            Override(contrast.Control, "Fill.Hover", "Fill.Pressed", "Fill.Control", "ShellHover", "Island.RailHover",
                "Island.StateHover", "Island.StatePressed", "Island.TimerFill", "Island.TimerHover", "Island.TimerRoundFill",
                "Island.TimerRoundHover", "Island.Wash.Subtle", "Island.Wash.Active");
            Override(contrast.Highlight, "Recording.Signal", "Island.PickerPlate", "Status.Warning",
                "Island.DropSurface", "Island.DropAccent", "Island.Wash.Guide");
            Override(contrast.HighlightText, "Island.PickerInk");
            Override(contrast.Disabled, "Label.Disabled");
        }
        resources["ShellSurface"] = resources["Glass.PlateSolid"];
        resources["ShellForeground"] = resources["Label.Primary"];
        resources["ShellMuted"] = resources["Label.Secondary"];
        resources["ShellOverlay"] = resources["SystemMenuSurface"];
        PaletteChanged?.Invoke();

        void Override(Color ink, params string[] keys)
        {
            var brush = highContrast ? Frozen(ink) : null;
            foreach (var key in keys)
                if (brush is not null) resources[key] = brush;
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
