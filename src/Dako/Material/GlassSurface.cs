using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako.Material;

internal sealed class GlassSurface : Border
{
    private static readonly DependencyProperty OutlineBrushProperty = DependencyProperty.Register(
        "OutlineBrush", typeof(Brush), typeof(GlassSurface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly Style SurfaceStyle = CreateStyle();

    internal GlassSurface()
    {
        Style = SurfaceStyle;
        CornerRadius = new CornerRadius(20);
        SnapsToDevicePixels = true;
    }

    private static Style CreateStyle()
    {
        var style = new Style(typeof(GlassSurface));
        style.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Glass.PlateSolid")));
        style.Setters.Add(new Setter(BorderBrushProperty, new DynamicResourceExtension("Glass.Edge")));
        style.Setters.Add(new Setter(BorderThicknessProperty, new DynamicResourceExtension("Glass.BorderThickness")));
        style.Setters.Add(new Setter(OutlineBrushProperty, new DynamicResourceExtension("Glass.Outline")));
        var active = new Trigger { Property = GlassHost.ActiveProperty, Value = true };
        active.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("Glass.Plate")));
        style.Triggers.Add(active);
        style.Seal();
        return style;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (BorderThickness.Top > 1 || GetValue(OutlineBrushProperty) is not Brush brush || ActualWidth <= 1 || ActualHeight <= 1)
            return;

        var thickness = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
        var inset = thickness / 2;
        var bounds = new Rect(inset, inset, ActualWidth - thickness, ActualHeight - thickness);
        var radius = Math.Max(0, CornerRadius.TopLeft - inset);
        var pen = new Pen(brush, thickness);
        if (pen.CanFreeze) pen.Freeze();
        drawingContext.DrawRoundedRectangle(null, pen, bounds, radius, radius);
    }
}
