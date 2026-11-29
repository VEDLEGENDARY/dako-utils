using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace Dako.Theme;

internal static class Environment
{
    private static readonly UISettings? Settings = CreateSettings();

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
    internal static bool MotionOn => SystemParameters.ClientAreaAnimation && (Settings?.AnimationsEnabled ?? true);
    internal static bool HighContrast => SystemParameters.HighContrast;
    internal static double TextScale => Settings?.TextScaleFactor ?? 1;

    internal static void Start()
    {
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
        dispatcher.BeginInvoke(() => Changed?.Invoke());
    }
}
