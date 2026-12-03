using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class ArtworkTransition : Grid
{
    private readonly Image previous = new() { Stretch = Stretch.UniformToFill };
    private readonly Image current = new() { Stretch = Stretch.UniformToFill };
    private readonly TranslateTransform travel = new();
    private IDisposable? cleanup;

    public ArtworkTransition()
    {
        current.RenderTransform = travel;
        Children.Add(previous);
        Children.Add(current);
        IsVisibleChanged += (_, _) => { if (!IsVisible) ClearMotion(); };
        Loaded += (_, _) => Theme.Environment.Changed += ClearMotion;
        Unloaded += (_, _) =>
        {
            Theme.Environment.Changed -= ClearMotion;
            ClearMotion();
        };
    }

    internal ImageSource? Source
    {
        get => current.Source;
        set
        {
            if (ReferenceEquals(value, current.Source)) return;
            var outgoing = current.Source;
            ClearMotion();
            current.Source = value;
            if (!IsLoaded || !IsVisible || Theme.Environment.ContrastActive || Theme.Environment.Motion == MotionLevel.Off)
                return;

            previous.Source = outgoing;
            MotionEffects.Apply(previous, OpacityProperty, Tokens.Fade(1, 0, Tokens.MediumFade));
            MotionEffects.Apply(current, OpacityProperty, Tokens.Fade(0, 1, Tokens.MediumFade));
            if (Theme.Environment.Motion == MotionLevel.Full && value is not null)
                MotionEffects.Apply(travel, TranslateTransform.XProperty, SpringAnimation.Bake(Tokens.Glide, 8, 0));
            cleanup = UiScheduler.Current.After(Dispatcher, Tokens.MediumFade.TimeSpan, () =>
            {
                previous.Source = null;
                MotionEffects.Apply(previous, OpacityProperty, null);
                cleanup = null;
            });
        }
    }

    private void ClearMotion()
    {
        cleanup?.Dispose();
        cleanup = null;
        previous.Source = null;
        MotionEffects.Apply(previous, OpacityProperty, null);
        MotionEffects.Apply(current, OpacityProperty, null);
        MotionEffects.Apply(travel, TranslateTransform.XProperty, null);
    }
}
