using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Dako.Motion;
using Windows.UI.ViewManagement;

namespace Dako.Theme;

internal static class Environment
{
    private static readonly UISettings? Settings = CreateSettings();
    private static Appearance? published;
    private static int queued;
    private static MotionLevel motionPreference;
    private static MotionLevel? motionPreview;
    private static bool contrastPreview;

    internal readonly record struct ContrastColors(Color Window, Color Text, Color Control, Color Disabled,
        Color Highlight, Color HighlightText);
    internal readonly record struct Palette(bool Dark, Color Accent, ContrastColors? HighContrast);
    private readonly record struct Appearance(Palette Palette, bool Transparency, MotionLevel Motion, double TextScale);

    internal static event Action? Changed;

    internal static bool IsDark
    {
        get
        {
            if (Settings is null) return true;
            var color = Settings.GetColorValue(UIColorType.Background);
            return 5 * color.G + 2 * color.R + color.B < 1024;
        }
    }

    internal static Color Accent
    {
        get
        {
            if (Settings is null) return Color.FromRgb(10, 132, 255);
            var color = Settings.GetColorValue(UIColorType.Accent);
            return Color.FromRgb(color.R, color.G, color.B);
        }
    }

    internal static bool TransparencyOn => Settings?.AdvancedEffectsEnabled ?? false;
    internal static MotionLevel Motion => motionPreview ?? ResolveMotion(motionPreference,
        SystemParameters.ClientAreaAnimation && (Settings?.AnimationsEnabled ?? true));
    internal static bool MotionOn => Motion == MotionLevel.Full;
    internal static bool ContrastActive => HighContrast || contrastPreview;

    internal static MotionLevel ResolveMotion(MotionLevel preference, bool windowsAnimation) =>
        !windowsAnimation || !Enum.IsDefined(preference) ? MotionLevel.Off : preference;

    internal static void SetMotion(MotionLevel value) { motionPreference = value; Publish(); }
    internal static void PreviewMotion(MotionLevel? value) { motionPreview = value; Publish(); }
    internal static void SetContrastPreview(bool value)
    {
        if (contrastPreview == value) return;
        contrastPreview = value;
        Changed?.Invoke();
    }
    internal static bool HighContrast => SystemParameters.HighContrast;
    internal static double TextScale => Settings?.TextScaleFactor ?? 1;

    internal static Palette ReadPalette() => new(IsDark, Accent, HighContrast
        ? new ContrastColors(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.ControlColor,
            SystemColors.GrayTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor)
        : null);

    private static Appearance ReadAppearance() => new(ReadPalette(), TransparencyOn, Motion, TextScale);

    internal static void Start()
    {
        published = ReadAppearance();
        if (Settings is not null)
        {
            Settings.ColorValuesChanged += OnColorChanged;
            Settings.AdvancedEffectsEnabledChanged += OnEffectsChanged;
            Settings.AnimationsEnabledChanged += OnAnimationsChanged;
            Settings.TextScaleFactorChanged += OnTextScaleChanged;
        }
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    internal static void Stop()
    {
        published = null;
        if (Settings is not null)
        {
            Settings.ColorValuesChanged -= OnColorChanged;
            Settings.AdvancedEffectsEnabledChanged -= OnEffectsChanged;
            Settings.AnimationsEnabledChanged -= OnAnimationsChanged;
            Settings.TextScaleFactorChanged -= OnTextScaleChanged;
        }
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }

    private static UISettings? CreateSettings()
    {
        try { return new UISettings(); }
        catch (COMException) { return null; }
    }

    private static void OnColorChanged(UISettings sender, object args) => Raise();
    private static void OnEffectsChanged(UISettings sender, object args) => Raise();
    private static void OnAnimationsChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) => Raise();
    private static void OnTextScaleChanged(UISettings sender, object args) => Raise();
    private static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs args) => Raise();

    private static void Raise()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            Interlocked.Exchange(ref queued, 0);
            Publish();
        }));
    }
    private static void Publish()
    {
        if (published is null) return;
        var appearance = ReadAppearance();
        if (published == appearance) return;
        published = appearance;
        Changed?.Invoke();
    }
}
