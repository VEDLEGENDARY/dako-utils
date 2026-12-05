using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dako.Icons;
using Dako.Motion;

namespace Dako.Controls;

internal static class FeaturePreview
{
    internal static FrameworkElement Make(string id)
    {
        FrameworkElement visual = id switch
        {
            DynamicIslandFeature.Id => Island(compact: true, attached: false, rounded: false),
            AppSwitcherFeature.Id => new Viewbox
            {
                Child = new SwitcherTile(new DesktopWindow(IntPtr.Zero, 0, ShellStrings.Text("FirstRunSwitcher")),
                    null, null, simple: true, _ => { }) { Width = SwitcherTile.IconWidth },
                Width = 100, Height = 50, StretchDirection = StretchDirection.DownOnly
            },
            "command-bar" => new Border
            {
                Style = (Style)Application.Current.FindResource("Surface.Card"),
                Child = IconRegistry.Create(Icon.Search, 20), Width = 120
            },
            _ => IconRegistry.Create(id == ClipboardFeature.Id ? Icon.Clipboard : Icon.Capture, 20)
        };
        visual.HorizontalAlignment = HorizontalAlignment.Left;
        visual.IsHitTestVisible = false;
        visual.Focusable = false;
        KeyboardNavigation.SetTabNavigation(visual, KeyboardNavigationMode.None);
        return visual;
    }

    internal static FrameworkElement TrayGauge(TrayMetric metric, string label, int sample)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (metric != TrayMetric.Off)
        {
            var image = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 8, 0) };
            (Color Plate, Color Fill)? rendered = null;
            row.Children.Add(image);
            RefreshIcon();
            row.Loaded += (_, _) => { Theme.ThemeService.PaletteChanged += RefreshWhenVisible; RefreshWhenVisible(); };
            row.Unloaded += (_, _) => Theme.ThemeService.PaletteChanged -= RefreshWhenVisible;
            row.IsVisibleChanged += (_, _) => RefreshWhenVisible();

            void RefreshWhenVisible()
            {
                if (row.IsLoaded && row.IsVisible) RefreshIcon();
            }

            void RefreshIcon()
            {
                var colors = SystemMonitorFeature.TrayGaugeColors();
                if (rendered == colors) return;
                using var icon = SystemMonitorFeature.CreateTrayGauge(sample, colors);
                var preview = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                preview.Freeze();
                image.Source = preview;
                rendered = colors;
            }
        }
        row.Children.Add(UtilityUi.Text(label));
        return new Card { Child = row };
    }

    internal static FrameworkElement Island(bool compact, bool attached, bool rounded)
    {
        var bounds = new Size(compact ? 84 : 132, attached ? 28 : 32);
        var island = new IslandBody(bounds, attached, 2)
        {
            Width = bounds.Width,
            Height = bounds.Height,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
            Child = IconRegistry.Create(Icon.Music, 16, "Island.Label")
        };
        island.SetResourceReference(Panel.BackgroundProperty, "Island.Body");
        var plate = new Border { Child = island, Padding = new Thickness(9), BorderThickness = new Thickness(1) };
        plate.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        plate.SetResourceReference(Border.BorderBrushProperty, "Glass.Outline");
        plate.SetResourceReference(Border.CornerRadiusProperty, rounded ? "Radius.Pill" : "Radius.Control");
        return plate;
    }

    internal static void Replay(FrameworkElement visual, MotionLevel mode)
    {
        if (!visual.IsLoaded || !visual.IsVisible || mode == MotionLevel.Off) return;
        MotionEffects.Apply(visual, UIElement.OpacityProperty, Tokens.Fade(.45, 1));
        if (mode != MotionLevel.Full) return;
        var travel = new TranslateTransform();
        visual.RenderTransform = travel;
        MotionEffects.Apply(travel, TranslateTransform.XProperty, SpringAnimation.Bake(Tokens.Glide, -10, 0));
    }
}
