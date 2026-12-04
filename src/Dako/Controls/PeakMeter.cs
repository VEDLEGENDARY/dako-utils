using System;
using System.Windows;
using System.Windows.Media;
using Dako.Motion;

namespace Dako.Controls;

internal sealed class PeakMeter : FrameworkElement
{
    private const int ScaleSteps = 256;
    private static readonly ScaleTransform[] ScaleValues = MakeScales();
    private static readonly DependencyProperty RailProperty = DependencyProperty.Register(
        "Rail", typeof(Brush), typeof(PeakMeter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        "Ink", typeof(Brush), typeof(PeakMeter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly DrawingVisual bar = new();
    private readonly SpringDriver amount;
    private double target;
    private int renderedLevel;

    internal PeakMeter()
    {
        Height = 3;
        IsHitTestVisible = false;
        bar.Transform = ScaleValues[0];
        AddVisualChild(bar);
        SetResourceReference(RailProperty, "Separator");
        SetResourceReference(InkProperty, "Accent");
        amount = new SpringDriver(0, Tokens.Tap, UpdateFill, .006);
        IsVisibleChanged += (_, _) => { if (!IsVisible) Reset(); };
        Unloaded += (_, _) => Reset();
    }

    internal void Set(double value)
    {
        value = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1);
        if (Math.Abs(value - target) < .008 && (value > 0 || target == 0)) return;
        var spec = value > target ? Tokens.Tap : Tokens.Settle;
        target = value;
        if (IsLoaded && IsVisible && !Theme.Environment.ContrastActive) amount.To(value, spec);
        else amount.SnapTo(value);
    }

    private void Reset()
    {
        target = 0;
        if (amount.Value != 0) amount.SnapTo(0);
        else amount.Dispose();
    }

    protected override void OnRender(DrawingContext context)
    {
        using var drawing = bar.RenderOpen();
        if (RenderSize.Width <= 0) return;
        var bounds = new Rect(RenderSize);
        context.DrawRectangle((Brush?)GetValue(RailProperty), null, bounds);
        drawing.DrawRectangle((Brush?)GetValue(InkProperty) ?? SystemColors.HighlightBrush, null, bounds);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => index == 0 ? bar : throw new ArgumentOutOfRangeException(nameof(index));

    private void UpdateFill(double value)
    {
        int level = (int)Math.Round(Math.Clamp(value, 0, 1) * ScaleSteps);
        if (level == renderedLevel) return;
        renderedLevel = level;
        bar.Transform = ScaleValues[level];
    }

    private static ScaleTransform[] MakeScales()
    {
        var values = new ScaleTransform[ScaleSteps + 1];
        for (int i = 0; i < values.Length; i++)
        {
            var scale = new ScaleTransform(i / (double)ScaleSteps, 1);
            scale.Freeze();
            values[i] = scale;
        }
        return values;
    }
}
