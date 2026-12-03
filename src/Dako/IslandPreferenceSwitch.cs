using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dako;

internal sealed class IslandPreferenceSwitch : CheckBox
{
    private readonly TranslateTransform offset = new();
    private readonly Dako.Motion.ColorSpring color;
    private readonly Func<bool> motion;
    internal IslandPreferenceSwitch(Func<bool>? motion = null)
    {
        this.motion = motion ?? (() => Theme.Environment.Motion == Dako.Motion.MotionLevel.Full);
        Style = OverlayHost.ShellStyle("IslandPreferenceSwitch");
        color = new Dako.Motion.ColorSpring(this, Dako.ThemeInk.Color("Island.NeutralMuted"), this.motion);
        Background = color.Brush;
        Checked += (_, _) => Refresh(true);
        Unchecked += (_, _) => Refresh(true);
        Loaded += (_, _) => { SystemParameters.StaticPropertyChanged += PreferenceChanged; Refresh(false); };
        Unloaded += (_, _) => { SystemParameters.StaticPropertyChanged -= PreferenceChanged; Refresh(false); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Refresh(false); };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("Thumb") is FrameworkElement thumb) thumb.RenderTransform = offset;
        Refresh(false);
    }

    private void Refresh(bool animate)
    {
        double target = IsChecked == true ? 16 : 0;
        double current = offset.X;
        offset.BeginAnimation(TranslateTransform.XProperty, null);
        offset.X = target;
        var ink = IsChecked == true ? Dako.ThemeInk.Color("Accent") : Dako.ThemeInk.Color("Island.NeutralMuted");
        if (animate && IsLoaded && IsVisible && motion())
        {
            color.Retarget(ink);
            if (current != target)
            {
                var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(.18), FillBehavior = FillBehavior.Stop };
                animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(current, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                animation.KeyFrames.Add(new SplineDoubleKeyFrame(target, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(.18)), new KeySpline(0, 0, .58, 1)));
                offset.BeginAnimation(TranslateTransform.XProperty, animation);
            }
        }
        else { color.Stop(); color.Brush.Color = ink; }
    }

    private void PreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            Dispatcher.InvokeAsync(() => { if (IsLoaded && !motion()) Refresh(false); });
    }
}
