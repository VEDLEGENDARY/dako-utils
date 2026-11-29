using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako.Material;

internal sealed class GlassSurface : Border
{
    private static readonly DependencyProperty EdgeBrushProperty = DependencyProperty.Register(
        "EdgeBrush", typeof(Brush), typeof(GlassSurface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly Style SurfaceStyle;

    static GlassSurface()
    {
        CornerRadiusProperty.OverrideMetadata(typeof(GlassSurface),
            new FrameworkPropertyMetadata(new CornerRadius(20), null, (element, value) =>
            {
                var radius = (double)element.GetValue(GlassHost.EffectiveRadiusProperty);
                return double.IsNaN(radius) ? value : new CornerRadius(radius);
            }));
        SurfaceStyle = CreateStyle();
    }

    internal GlassSurface()
    {
        Style = SurfaceStyle;
        SnapsToDevicePixels = true;
    }

    private static Style CreateStyle()
    {
        var style = new Style(typeof(GlassSurface));
        style.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Glass.PlateSolid")));
        style.Setters.Add(new Setter(BorderBrushProperty, new DynamicResourceExtension("Glass.Outline")));
        style.Setters.Add(new Setter(BorderThicknessProperty, new DynamicResourceExtension("Glass.BorderThickness")));
        style.Setters.Add(new Setter(EdgeBrushProperty, new DynamicResourceExtension("Glass.Edge")));
        var active = new Trigger { Property = GlassHost.ActiveProperty, Value = true };
        active.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Glass.Plate")));
        style.Triggers.Add(active);
        style.Seal();
        return style;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (BorderThickness.Top > 1 || GetValue(EdgeBrushProperty) is not Brush brush)
            return;

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double thickness = 1 / scale;
        double inset = (Math.Round(BorderThickness.Top * scale) + .5) / scale;
        if (ActualWidth <= 2 * inset || ActualHeight <= 2 * inset) return;
        var bounds = new Rect(inset, inset, ActualWidth - thickness, ActualHeight - thickness);
        var radius = Math.Max(0, CornerRadius.TopLeft - inset);
        var pen = new Pen(brush, thickness);
        if (pen.CanFreeze) pen.Freeze();
        drawingContext.DrawRoundedRectangle(null, pen, bounds, radius, radius);
    }
}
