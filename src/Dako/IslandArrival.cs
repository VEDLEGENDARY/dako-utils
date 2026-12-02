using System.Windows;
using System.Windows.Media;
using Dako.Motion;

namespace Dako;

internal sealed class IslandArrival
{
    private readonly FrameworkElement content;
    private readonly ScaleTransform scale = new(1, 1);
    private bool expanded;

    internal IslandArrival(FrameworkElement content)
    {
        this.content = content;
        content.RenderTransformOrigin = new Point(.5, 0);
        content.RenderTransform = scale;
        content.Unloaded += (_, _) => { Theme.Environment.Changed -= Stop; Stop(); };
        content.Loaded += (_, _) => Theme.Environment.Changed += Stop;
    }

    internal void SetExpanded(bool value)
    {
        double originalScale = expanded ? scale.ScaleX : .97;
        Stop();
        expanded = value;
        content.Visibility = expanded ? Visibility.Visible : Visibility.Hidden;
        content.Opacity = expanded ? 1 : 0;
        if (!expanded || Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive) return;

        MotionEffects.Apply(content, UIElement.OpacityProperty, Tokens.Fade(0, 1, Tokens.MediumFade));
        if (Theme.Environment.Motion != MotionLevel.Full) return;
        var spring = SpringAnimation.Bake(Tokens.Settle, originalScale, 1);
        MotionEffects.Apply(scale, ScaleTransform.ScaleXProperty, spring);
        MotionEffects.Apply(scale, ScaleTransform.ScaleYProperty, spring);
    }

    private void Stop()
    {
        MotionEffects.Apply(content, UIElement.OpacityProperty, null);
        MotionEffects.Apply(scale, ScaleTransform.ScaleXProperty, null);
        MotionEffects.Apply(scale, ScaleTransform.ScaleYProperty, null);
    }
}
