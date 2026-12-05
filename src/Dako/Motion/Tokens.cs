using System;
using System.Windows;
using System.Windows.Media.Animation;
using Dako.Core;

namespace Dako.Motion;

public enum MotionLevel { Full, Calm, Off }

public static class Tokens
{
    public static SpringSpec Tap { get; } = new(.18, .68);
    public static SpringSpec Glide { get; } = new(.30, .80);
    public static SpringSpec Settle { get; } = new(.38, .88);
    public static SpringSpec Expand { get; } = new(.50, .72);
    public static SpringSpec Collapse { get; } = new(.34, .95);
    public static SpringSpec Wobble { get; } = new(.26, .45);

    public static Duration SmallFade { get; } = new(TimeSpan.FromMilliseconds(100));
    public static Duration MediumFade { get; } = new(TimeSpan.FromMilliseconds(180));
    public static Duration PanelFade { get; } = new(TimeSpan.FromMilliseconds(260));
    public static TimeSpan Stagger(int index) => TimeSpan.FromMilliseconds(16 * Math.Clamp(index, 0, 7));

    internal static readonly TimeSpan LevelHudHold = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan MeterSampleInterval = TimeSpan.FromSeconds(1d / 30);
    internal static readonly TimeSpan ToastHold = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan AgentBreath = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan MascotBlink = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan MascotRest = TimeSpan.FromSeconds(32);
    internal static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(420);
    internal static readonly TimeSpan CloseHold = TimeSpan.FromMilliseconds(650);
    internal static readonly TimeSpan CloseConfirmation = TimeSpan.FromMilliseconds(600);
    internal static TimeSpan MenuIntent => MediumFade.TimeSpan;

    internal static DoubleAnimation Fade(double from, double to, Duration? duration = null) =>
        new(from, to, duration ?? SmallFade) { FillBehavior = FillBehavior.Stop };
}
