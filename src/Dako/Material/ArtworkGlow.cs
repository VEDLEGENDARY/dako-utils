using System;
using System.Windows;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Material;

internal sealed class ArtworkGlow : FrameworkElement
{
    private readonly RadialGradientBrush gradient = GlassLighting.Glow(Colors.Transparent);
    private readonly ColorSpring color;

    internal ArtworkGlow()
    {
        IsHitTestVisible = false;
        color = new ColorSpring(this, Colors.Transparent);
        color.Brush.Changed += (_, _) =>
        {
            var shade = color.Brush.Color;
            gradient.GradientStops[0].Color = shade;
            gradient.GradientStops[1].Color = shade with { A = 0 };
        };
        Loaded += (_, _) => Theme.Environment.Changed += InvalidateVisual;
        Unloaded += (_, _) => Theme.Environment.Changed -= InvalidateVisual;
    }

    internal void SetTint(Color? tint)
    {
        var shade = tint ?? Colors.Transparent;
        shade.A = tint is null ? (byte)0 : GlassLighting.AccentGlowAlpha;
        color.Retarget(shade);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (!Theme.Environment.ContrastActive)
            drawing.DrawRectangle(gradient, null, new Rect(RenderSize));
    }
}
