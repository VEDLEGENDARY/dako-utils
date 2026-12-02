using System;
using Dako.Motion;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dako;

internal sealed class SwitcherCard : ListBoxItem
{
    internal const double WidthWithPreview = 288;
    internal const double HeightWithPreview = 214;
    internal const double SimpleWidth = 110;
    internal const double SimpleHeight = 105;
    internal const double Gap = 12;
    private readonly Border surface;
    private readonly TextBlock caption;
    private readonly ScaleTransform scale = new(.97, .97);
    internal DesktopWindow Entry { get; }
    internal WindowPreview? Preview { get; }

    internal SwitcherCard(DesktopWindow window, string? app, ImageSource? icon, bool simple)
    {
        Entry = window;
        ToolTip = window.Title;
        AutomationProperties.SetName(this, window.Title);
        IsTabStop = false;
        Margin = new Thickness(Gap / 2);
        Height = simple ? SimpleHeight : HeightWithPreview;
        Template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        caption = new TextBlock { Text = window.Title, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13, Foreground = OverlayHost.ShellBrush("ShellForeground") };
        var labels = new StackPanel { Height = simple ? 18 : 31, Margin = new Thickness(0, simple ? 5 : 7, 0, 0) };
        labels.Children.Add(caption);
        if (!simple && !string.IsNullOrWhiteSpace(app))
            labels.Children.Add(new TextBlock { Text = app, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = OverlayHost.ShellBrush("ShellMuted"), TextAlignment = TextAlignment.Center });
        DockPanel.SetDock(labels, Dock.Bottom);
        var body = new DockPanel();
        body.Children.Add(labels);
        var fallback = new Image { Source = icon, MaxWidth = simple ? 68 : 80, MaxHeight = simple ? 68 : 80 };
        if (simple) body.Children.Add(fallback);
        else
        {
            Preview = new WindowPreview(window.Handle) { Background = OverlayHost.ShellBrush("ShellRaised"),
                CornerRadius = new CornerRadius(8), Child = fallback };
            body.Children.Add(Preview);
        }
        surface = new Border { Padding = new Thickness(simple ? 4 : 8), BorderThickness = new Thickness(2),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(14),
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = scale, Child = body };
        StateSurface.SetFill(surface, Brushes.Transparent);
        StateSurface.SetStroke(surface, Brushes.Transparent);
        Content = surface;
    }

    protected override void OnSelected(RoutedEventArgs args)
    {
        base.OnSelected(args);
        SetHighlight(true);
    }

    protected override void OnUnselected(RoutedEventArgs args)
    {
        base.OnUnselected(args);
        SetHighlight(false);
    }

    private void SetHighlight(bool selected)
    {
        if (selected)
        {
            surface.SetResourceReference(StateSurface.StrokeProperty, "Selection.Stroke");
            surface.SetResourceReference(StateSurface.FillProperty, "ShellSelection");
        }
        else
        {
            StateSurface.SetStroke(surface, Brushes.Transparent);
            StateSurface.SetFill(surface, Brushes.Transparent);
        }
        caption.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        double target = selected ? 1 : .97;
        double from = scale.ScaleX;
        scale.ScaleX = scale.ScaleY = target;
        var animation = Theme.Environment.Motion == MotionLevel.Full && IsVisible
            ? SpringAnimation.Bake(Tokens.Glide, from, target, tolerance: .0003) : null;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        if (animation != null) Preview?.FollowMotion(animation.Duration.TimeSpan);
    }

}
