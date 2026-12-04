using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Dako.Controls;
using Dako.Icons;
using Dako.Material;
using Dako.Motion;

namespace Dako;

internal enum LevelKind { Volume, Brightness }

internal sealed class LevelHudView : StackPanel
{
    private readonly IconMorph glyph = new() { Width = 18, Height = 18 };
    private readonly RollingText value = new(fontSize: 13, lineHeight: 16, announceChanges: false);
    private readonly PeakMeter bar = new() { Width = 46, Height = 4, VerticalAlignment = VerticalAlignment.Center };
    private IDisposable? announcement;

    internal LevelHudView()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        glyph.SetResourceReference(IconMorph.InkProperty, "Label.Primary");
        bar.Margin = new Thickness(7, 0, 7, 0);
        Children.Add(glyph);
        Children.Add(bar);
        Children.Add(value);
        AutomationProperties.SetLiveSetting(value, AutomationLiveSetting.Polite);
        IsVisibleChanged += (_, _) => { if (!IsVisible) { announcement?.Dispose(); announcement = null; } };
    }

    internal void Update(LevelKind kind, int amount)
    {
        var level = Math.Clamp(amount, 0, 100);
        glyph.Symbol = GlyphFor(kind, level);
        bar.Set(level / 100d);
        var text = level.ToString(System.Globalization.CultureInfo.CurrentCulture) + "%";
        value.Update(text, countsDown: false);
        var label = ShellStrings.Text(kind == LevelKind.Brightness ? "DisplayMapBrightness" : "IslandOutputVolume");
        AutomationProperties.SetName(this, label);
        announcement?.Dispose();
        announcement = UiScheduler.Current.After(Dispatcher, Tokens.PanelFade.TimeSpan, () =>
        {
            announcement = null;
            if (!IsVisible) return;
            AutomationProperties.SetName(value, label + " " + text);
            UIElementAutomationPeer.CreatePeerForElement(value)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }

    internal static Icon GlyphFor(LevelKind kind, int level) => (kind, level) switch
    {
        (LevelKind.Brightness, <= 0) => Icon.Moon,
        (LevelKind.Brightness, < 45) => Icon.BrightnessLow,
        (LevelKind.Brightness, _) => Icon.Sun,
        (_, <= 0) => Icon.Mute,
        (_, < 45) => Icon.SoundLow,
        _ => Icon.Sound
    };
}

internal static class LevelHud
{
    internal static Func<LevelKind, int, bool>? TryIsland { get; set; }
    private static Window? window;
    private static LevelHudView? view;
    private static IDisposable? hide;

    internal static void Show(LevelKind kind, int amount)
    {
        if (Application.Current is not { } app || !app.Dispatcher.CheckAccess() ||
            WindowService.IsFullscreen(WindowService.Foreground)) return;
        if (TryIsland?.Invoke(kind, amount) == true)
        {
            window?.Close();
            return;
        }
        if (window is null)
        {
            var surface = new GlassSurface();
            surface.SetResourceReference(Border.CornerRadiusProperty, "Radius.Pill");
            view = new LevelHudView();
            surface.Child = view;
            var popup = OverlayHost.Create(ShellStrings.Text("LevelHudTitle"), false, 160, 39);
            window = popup;
            popup.WindowStartupLocation = WindowStartupLocation.Manual;
            GlassHost.Apply(popup, GlassKind.Acrylic, CornerTier.Region);
            OverlayHost.ExcludeFromCapture(popup);
            OverlayHost.SetClickThrough(popup, true);
            popup.Content = surface;
            var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            popup.Loaded += (_, _) => { OverlayHost.Position(popup, area, true, gap: 48); MotionEffects.Enter(surface); };
            popup.Closed += (_, _) => { hide?.Dispose(); hide = null; window = null; view = null; };
            popup.Show();
        }
        view!.Update(kind, amount);
        hide?.Dispose();
        hide = UiScheduler.Current.After(app.Dispatcher, Tokens.LevelHudHold, () => window?.Close());
    }
}
