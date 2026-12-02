using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dako.Motion;
using Dako.Material;

namespace Dako;

internal sealed class SwitcherTile : ListBoxItem
{
    internal const double PreviewWidth = 288;
    internal const double PreviewHeight = 214;
    internal const double IconWidth = 100;
    internal const double IconHeight = 105;
    internal const double Gap = 12;

    private readonly Grid layout;
    private readonly Border card;
    private readonly TextBlock title;
    private readonly TextBlock? subtitle;
    private readonly bool minimized;
    private bool highContrast;
    private readonly TranslateTransform lift = new();
    private readonly TranslateTransform reflow = new();
    private readonly SpringDriver hover;
    private readonly WindowPreview? preview;
    internal bool Departing { get; private set; }

    internal DesktopWindow Entry { get; private set; }
    private readonly Button close;
    internal string? ApplicationKey { get; }

    internal SwitcherTile(DesktopWindow window, string? executable, ImageSource? icon, bool simple,
        Action<DesktopWindow> requestClose)
    {
        Entry = window;
        ApplicationKey = executable;
        Height = simple ? IconHeight : PreviewHeight;
        Margin = new Thickness(Gap / 2);
        IsTabStop = false;
        ToolTip = window.Title;
        AutomationProperties.SetName(this, window.Title);
        Template = new ControlTemplate(typeof(ListBoxItem))
        {
            VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
        };

        minimized = WindowService.TryGetPlacement(window.Handle, out var placement) &&
            placement.ShowCommand is 2 or 6 or 7 or 11;
        layout = new Grid();
        var glow = new ArtworkGlow();
        glow.SetTint(IslandMedia.ReadArtworkTint(icon as BitmapSource));
        layout.Children.Add(glow);
        var parts = new DockPanel { Margin = new Thickness(simple ? 6 : 8) };
        layout.Children.Add(parts);
        var labels = new StackPanel { Margin = new Thickness(0, simple ? 4 : 10, 0, 0), Height = simple ? 18 : 32 };
        title = Label(window.Title, 13);
        labels.Children.Add(title);
        var app = System.IO.Path.GetFileNameWithoutExtension(executable);
        if (!simple && !string.IsNullOrWhiteSpace(app))
        {
            subtitle = Label(app, 11);
            labels.Children.Add(subtitle);
        }
        DockPanel.SetDock(labels, Dock.Bottom);
        parts.Children.Add(labels);

        if (simple)
        {
            var plate = IconPlate(icon, 64, 18);
            plate.HorizontalAlignment = HorizontalAlignment.Center;
            plate.VerticalAlignment = VerticalAlignment.Center;
            parts.Children.Add(plate);
        }
        else
        {
            var media = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            preview = new WindowPreview(window.Handle, minimized ? (byte)179 : (byte)255, new Thickness(3, 3, 3, 24))
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Child = new Image { Source = icon, MaxWidth = 68, MaxHeight = 68 }
            };
            preview.SetResourceReference(Border.BackgroundProperty, "Fill.Control");
            preview.SetResourceReference(Border.BorderBrushProperty, "Separator");
            media.Children.Add(preview);
            var badge = IconPlate(icon, 32, 8);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.VerticalAlignment = VerticalAlignment.Bottom;
            badge.Margin = new Thickness(19, 0, 0, -8);
            media.Children.Add(badge);
            parts.Children.Add(media);
        }

        close = new Button
        {
            Content = "×",
            Width = 18,
            Height = 18,
            MinWidth = 0,
            MinHeight = 0,
            FontSize = 14,
            Focusable = false,
            IsHitTestVisible = false,
            Padding = new Thickness(0),
            Margin = new Thickness(simple ? 4 : 9, simple ? 4 : 7, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Opacity = 0,
            Style = OverlayHost.ShellStyle("ShellButton")
        };
        AutomationProperties.SetName(close, string.Format(ShellStrings.Text("SwitcherCloseWindow"), window.Title));
        close.Click += (_, _) => requestClose(Entry);
        layout.Children.Add(close);
        MouseEnter += (_, _) => ShowClose(true);
        MouseLeave += (_, _) => ShowClose(false);
        IsVisibleChanged += (_, _) => { if (!IsVisible) hover?.SnapTo(0); };

        card = new Border { CornerRadius = new CornerRadius(16), Child = layout };
        var transforms = new TransformGroup();
        transforms.Children.Add(lift);
        transforms.Children.Add(reflow);
        card.RenderTransform = transforms;
        hover = new SpringDriver(0, Tokens.Glide, value => { lift.Y = value; preview?.SyncMotion(); });
        Content = card;
        ApplyContrast(Theme.Environment.HighContrast);

        void ShowClose(bool show)
        {
            close.IsHitTestVisible = show;
            MotionEffects.Opacity(close, show ? 1 : 0);
            if (highContrast) hover?.SnapTo(0);
            else hover?.To(show ? -4 : 0);
        }
    }

    internal void ApplyContrast(bool value)
    {
        highContrast = value;
        layout.Opacity = minimized && !value ? .7 : 1;
        UpdateSelectionColors();
    }

    protected override void OnSelected(RoutedEventArgs args)
    {
        base.OnSelected(args);
        UpdateSelectionColors();
    }

    protected override void OnUnselected(RoutedEventArgs args)
    {
        base.OnUnselected(args);
        UpdateSelectionColors();
    }

    private void UpdateSelectionColors()
    {
        card.SetResourceReference(StateSurface.FillProperty, IsSelected && highContrast ? "ShellSelection" : "Fill.Control");
        title.SetResourceReference(StateSurface.InkProperty, IsSelected ? "Selection.Text" : "Label.Primary");
        subtitle?.SetResourceReference(StateSurface.InkProperty, IsSelected ? "Selection.Text" : "Label.Secondary");
    }

    internal void Enter(int index)
    {
        MotionEffects.Enter(card, index);
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive) return;
        var motion = SpringAnimation.Bake(Tokens.Settle.Retarget(9, 0, 0), .08,
            double.NegativeInfinity, double.PositiveInfinity, delay: Tokens.Stagger(index));
        MotionEffects.Apply(reflow, TranslateTransform.YProperty, motion);
        preview?.FollowMotion(motion.Duration.TimeSpan);
    }

    internal void MoveFrom(Vector shift)
    {
        if (Theme.Environment.Motion != MotionLevel.Full || !IsVisible || shift.LengthSquared < .25) return;
        var x = SpringAnimation.Bake(Tokens.Settle, shift.X + reflow.X, 0, tolerance: .08);
        var y = SpringAnimation.Bake(Tokens.Settle, shift.Y + reflow.Y, 0, tolerance: .08);
        MotionEffects.Apply(reflow, TranslateTransform.XProperty, x);
        MotionEffects.Apply(reflow, TranslateTransform.YProperty, y);
        preview?.FollowMotion(x.Duration.TimeSpan > y.Duration.TimeSpan ? x.Duration.TimeSpan : y.Duration.TimeSpan);
    }

    internal void Exit(Action complete)
    {
        Departing = true;
        IsHitTestVisible = false;
        hover.Dispose();
        preview?.Dispose();
        var fade = Tokens.Fade(card.Opacity, 0);
        fade.Completed += (_, _) => complete();
        MotionEffects.Apply(card, OpacityProperty, fade);
    }

    internal static bool IsCloseButton(DependencyObject source, SwitcherTile tile)
    {
        for (DependencyObject? ancestor = source; ancestor is Visual && ancestor != tile; ancestor = VisualTreeHelper.GetParent(ancestor))
            if (ancestor is ButtonBase) return true;
        return source is ButtonBase;
    }

    internal void Update(DesktopWindow window)
    {
        if (Entry == window)
            return;
        Entry = window;
        title.Text = window.Title;
        ToolTip = window.Title;
        AutomationProperties.SetName(this, window.Title);
        AutomationProperties.SetName(close, string.Format(ShellStrings.Text("SwitcherCloseWindow"), window.Title));
    }

    private static TextBlock Label(string text, double size)
    {
        var label = new TextBlock
        {
            Text = text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            FontSize = size,
            FontWeight = size == 13 ? FontWeights.SemiBold : FontWeights.Normal
        };
        return label;
    }

    private static Border IconPlate(ImageSource? icon, double size, double radius)
    {
        var plate = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(size == 32 ? 3 : 5),
            IsHitTestVisible = false,
            Child = new Image { Source = icon }
        };
        plate.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        plate.SetResourceReference(Border.BorderBrushProperty, "Separator");
        return plate;
    }
}
