using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako.Motion;

// Templates resolve the state using normal WPF trigger precedence. These properties
// own the displayed brushes, including changes caused by a dynamic theme resource.
public static class StateSurface
{
    public static readonly DependencyProperty FillProperty = Register("Fill");
    public static readonly DependencyProperty StrokeProperty = Register("Stroke");
    public static readonly DependencyProperty InkProperty = Register("Ink");
    public static readonly DependencyProperty AlphaProperty = DependencyProperty.RegisterAttached("Alpha", typeof(double),
        typeof(StateSurface), new PropertyMetadata(1d, AlphaChanged));

    private static readonly DependencyProperty FillMotion = Cache();
    private static readonly DependencyProperty StrokeMotion = Cache();
    private static readonly DependencyProperty InkMotion = Cache();
    private static readonly DependencyProperty AlphaMotion = DependencyProperty.RegisterAttached("AlphaMotion", typeof(SpringDriver), typeof(StateSurface));

    public static void SetFill(DependencyObject element, Brush? value) => element.SetValue(FillProperty, value);
    public static Brush? GetFill(DependencyObject element) => (Brush?)element.GetValue(FillProperty);
    public static void SetStroke(DependencyObject element, Brush? value) => element.SetValue(StrokeProperty, value);
    public static Brush? GetStroke(DependencyObject element) => (Brush?)element.GetValue(StrokeProperty);
    public static void SetInk(DependencyObject element, Brush? value) => element.SetValue(InkProperty, value);
    public static Brush? GetInk(DependencyObject element) => (Brush?)element.GetValue(InkProperty);
    public static void SetAlpha(DependencyObject element, double value) => element.SetValue(AlphaProperty, value);
    public static double GetAlpha(DependencyObject element) => (double)element.GetValue(AlphaProperty);

    private static DependencyProperty Register(string name) => DependencyProperty.RegisterAttached(name, typeof(Brush),
        typeof(StateSurface), new PropertyMetadata(null, BrushChanged));

    private static DependencyProperty Cache([System.Runtime.CompilerServices.CallerMemberName] string name = "") =>
        DependencyProperty.RegisterAttached(name, typeof(ColorSpring), typeof(StateSurface));

    private static void BrushChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element) return;
        DependencyProperty target;
        DependencyProperty cache;
        if (args.Property == FillProperty)
        {
            target = element is Shape ? Shape.FillProperty : element is Border ? Border.BackgroundProperty : Control.BackgroundProperty;
            cache = FillMotion;
        }
        else if (args.Property == StrokeProperty)
        {
            target = element is Shape ? Shape.StrokeProperty : element is Border ? Border.BorderBrushProperty : Control.BorderBrushProperty;
            cache = StrokeMotion;
        }
        else
        {
            target = TextElement.ForegroundProperty;
            cache = InkMotion;
        }

        var motion = (ColorSpring?)element.GetValue(cache);
        if (args.NewValue is not SolidColorBrush brush)
        {
            motion?.Stop();
            element.ClearValue(target);
            if (args.NewValue is Brush value) element.SetCurrentValue(target, value);
            return;
        }

        if (motion is null)
        {
            var initial = (element.GetValue(target) as SolidColorBrush)?.Color ?? brush.Color;
            motion = new ColorSpring(element, initial);
            element.SetValue(cache, motion);
        }
        motion.Retarget(brush.Color);
        element.SetCurrentValue(target, motion.Brush);
    }

    private static void AlphaChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element) return;
        var progress = (SpringDriver?)element.GetValue(AlphaMotion);
        if (progress is null)
        {
            progress = new SpringDriver(element.Opacity, Tokens.Glide, value => element.Opacity = Math.Clamp(value, 0, 1),
                calmFade: true);
            element.SetValue(AlphaMotion, progress);
            element.IsVisibleChanged += (_, _) => { if (!element.IsVisible) progress.SnapTo(GetAlpha(element)); };
            element.Unloaded += (_, _) => progress.SnapTo(GetAlpha(element));
        }
        if (element.IsLoaded && element.IsVisible && !Theme.Environment.ContrastActive) progress.To((double)args.NewValue);
        else progress.SnapTo((double)args.NewValue);
    }
}
