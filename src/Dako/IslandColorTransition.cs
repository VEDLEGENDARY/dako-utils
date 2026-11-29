using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace Dako;

// Shared tile fill motion. The base color is always the final state, so disabling
// animation or removing the view leaves a settled surface rather than a stale frame.
internal sealed class IslandColorTransition
{
    private readonly FrameworkElement owner;
    private readonly Func<bool> motion;
    private bool connected;
    internal SolidColorBrush Brush { get; }

    internal IslandColorTransition(FrameworkElement owner, Color initial, Func<bool>? motion = null)
    {
        this.owner = owner;
        this.motion = motion ?? (() => SystemParameters.ClientAreaAnimation);
        Brush = new SolidColorBrush(initial);
        owner.Loaded += (_, _) => Connect();
        owner.Unloaded += (_, _) =>
        {
            if (connected) SystemParameters.StaticPropertyChanged -= PreferenceChanged;
            connected = false;
            Stop();
        };
        if (owner.IsLoaded) Connect();
    }

    private void Connect()
    {
        if (connected) return;
        connected = true;
        SystemParameters.StaticPropertyChanged += PreferenceChanged;
    }

    internal void Retarget(Color color)
    {
        if ((Color)Brush.GetAnimationBaseValue(SolidColorBrush.ColorProperty) == color)
            return;
        var current = Brush.Color;
        Stop();
        Brush.Color = color;
        if (owner.IsLoaded && owner.IsVisible && motion() && current != color)
            Brush.BeginAnimation(SolidColorBrush.ColorProperty, IslandTiming.Smooth(current, color, .26));
    }

    internal void RefreshMotionPreference() { if (!motion()) Stop(); }
    internal void Stop() => Brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
    private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            owner.Dispatcher.InvokeAsync(() => { if (connected) RefreshMotionPreference(); });
    }
}
