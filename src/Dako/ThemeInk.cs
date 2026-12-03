using System.Windows;
using System.Windows.Media;

namespace Dako;

internal static class ThemeInk
{
    internal static Brush Primary => Find("Label.Primary", SystemColors.WindowTextBrush);
    internal static Brush Secondary => Find("Label.Secondary", SystemColors.GrayTextBrush);
    internal static Brush Island => Find("Island.Label", SystemColors.WindowTextBrush);
    internal static Brush Selected => Find("Accent.Text", SystemColors.HighlightTextBrush);
    internal static Brush Accent => Find("Accent", SystemColors.HighlightBrush);
    internal static Brush Plate => Find("Glass.PlateSolid", SystemColors.WindowBrush);
    internal static Brush Warning => Find("Status.Warning", SystemColors.HighlightBrush);
    internal static Brush Alert => Find("Recording.Signal", SystemColors.HighlightBrush);

    internal static Brush Brush(string token) => Find(token,
        token == "Accent" || token.StartsWith("Data.", System.StringComparison.Ordinal) || token.StartsWith("Status.", System.StringComparison.Ordinal)
            ? SystemColors.HighlightBrush : SystemColors.WindowTextBrush);
    internal static Color Color(string token) => (Brush(token) as SolidColorBrush)?.Color ?? SystemColors.WindowTextColor;

    private static Brush Find(string token, Brush fallback)
    {
        var application = Application.Current;
        return application?.Dispatcher.CheckAccess() == true
            ? application.TryFindResource(token) as Brush ?? fallback
            : fallback;
    }
}
