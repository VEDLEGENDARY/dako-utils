using System.Windows.Media.Animation;

namespace Dako;

internal static class IslandTiming
{
    internal static IEasingFunction EaseOut { get; } = new CubicEase { EasingMode = EasingMode.EaseOut };
}
