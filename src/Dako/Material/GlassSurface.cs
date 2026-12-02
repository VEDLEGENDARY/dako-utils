using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Material;

internal sealed class GlassSurface : Border
{
    private static readonly DependencyProperty EdgeBrushProperty = DependencyProperty.Register(
        "EdgeBrush", typeof(Brush), typeof(GlassSurface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly Style SurfaceStyle;
    private bool sheenActive;
    private readonly RadialGradientBrush sheen = GlassLighting.Glow(GlassLighting.SheenColor);
    internal Elevation Elevation { get; set; } = Elevation.Floating;
    internal bool PointerSheen { get; set; } = true;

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
        MouseEnter += (_, e) => { SetSheenActive(true); MoveSheen(e.GetPosition(this)); };
        MouseLeave += (_, _) => SetSheenActive(false);
        Loaded += (_, _) => Theme.Environment.Changed += InvalidateVisual;
        Unloaded += (_, _) => Theme.Environment.Changed -= InvalidateVisual;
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

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        MoveSheen(e.GetPosition(this));
    }

    private void SetSheenActive(bool active)
    {
        if (sheenActive == active) return;
        sheenActive = active;
        if (PointerSheen) InvalidateVisual();
    }

    private void MoveSheen(Point point)
    {
        if (!sheenActive || !PointerSheen || Theme.Environment.Motion != MotionLevel.Full ||
            Theme.Environment.ContrastActive || ActualWidth <= 0 || ActualHeight <= 0) return;
        sheen.Center = sheen.GradientOrigin = new Point(point.X / ActualWidth, point.Y / ActualHeight);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        bool decorative = !Theme.Environment.ContrastActive && BorderThickness.Top <= 1 && ActualWidth > 0 && ActualHeight > 0;
        var plate = new Rect(RenderSize);
        if (decorative) GlassLighting.DrawShadow(drawingContext, plate, Elevation);
        base.OnRender(drawingContext);
        if (!decorative || GetValue(EdgeBrushProperty) is not Brush brush) return;
        double radiusOuter = CornerRadius.TopLeft;
        if ((bool)GetValue(GlassHost.ActiveProperty)) drawingContext.DrawRoundedRectangle(GlassLighting.Grain, null, plate, radiusOuter, radiusOuter);
        if (PointerSheen && sheenActive && Theme.Environment.Motion == MotionLevel.Full)
            drawingContext.DrawRoundedRectangle(sheen, null, plate, radiusOuter, radiusOuter);

        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double thickness = 1 / scale;
        double inset = (Math.Round(BorderThickness.Top * scale) + .5) / scale;
        if (ActualWidth <= 2 * inset || ActualHeight <= 2 * inset) return;
        var bounds = new Rect(inset, inset, ActualWidth - thickness, ActualHeight - thickness);
        var radius = Math.Max(0, CornerRadius.TopLeft - inset);
        var pen = new Pen(brush, thickness);
        if (pen.CanFreeze) pen.Freeze();
        drawingContext.DrawRoundedRectangle(null, pen, bounds, radius, radius);
        drawingContext.DrawRoundedRectangle(null, new Pen(GlassLighting.Rim, thickness), bounds, radius, radius);
    }
}
