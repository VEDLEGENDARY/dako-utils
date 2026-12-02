using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dako.Motion;
using PixelRect = System.Drawing.Rectangle;

namespace Dako;

internal static class CaptureFlight
{
    internal static bool Play(BitmapSource image, PixelRect source, Window thumbnail, FrameworkElement surface)
    {
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive ||
            source.IsEmpty || surface.ActualWidth < 1 || surface.ActualHeight < 1) return false;
        var start = surface.PointToScreen(new Point());
        var end = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
        var destination = PixelRect.FromLTRB((int)Math.Floor(start.X), (int)Math.Floor(start.Y),
            (int)Math.Ceiling(end.X), (int)Math.Ceiling(end.Y));
        var envelope = PixelRect.Union(source, destination);
        if (envelope.IsEmpty) return false;

        var flight = OverlayHost.Create(ShellStrings.Text("CapturePreviewTitle"), false, 1, 1, layered: true);
        flight.WindowStartupLocation = WindowStartupLocation.Manual;
        flight.Owner = thumbnail;
        OverlayHost.ExcludeFromCapture(flight);
        OverlayHost.SetClickThrough(flight, true);
        var dpi = VisualTreeHelper.GetDpi(surface);
        var layer = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        var ghost = new Image { Source = image, Stretch = Stretch.Fill, Width = source.Width / dpi.DpiScaleX,
            Height = source.Height / dpi.DpiScaleY };
        Canvas.SetLeft(ghost, (source.X - envelope.X) / dpi.DpiScaleX);
        Canvas.SetTop(ghost, (source.Y - envelope.Y) / dpi.DpiScaleY);
        var scale = new ScaleTransform(1, 1);
        var translation = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translation);
        ghost.RenderTransform = group;
        layer.Children.Add(ghost);
        flight.Content = layer;
        WindowStateHelper.PlacePhysical(flight, envelope);

        var clock = new SpringDriver(0, Tokens.Collapse, value =>
        {
            double t = Math.Clamp(value, 0, 1);
            if (t == 1) { flight.Close(); return; }
            scale.ScaleX = 1 + (destination.Width / (double)source.Width - 1) * t;
            scale.ScaleY = 1 + (destination.Height / (double)source.Height - 1) * t;
            translation.X = (destination.X - source.X) / dpi.DpiScaleX * t;
            translation.Y = (destination.Y - source.Y) / dpi.DpiScaleY * t;
            ghost.Opacity = 1 - t * .3;
        }, .004);
        double opacity = surface.Opacity;
        surface.Opacity = 0;
        flight.Closed += (_, _) =>
        {
            clock.Dispose();
            surface.Opacity = opacity;
            if (thumbnail.IsVisible) MotionEffects.Enter(surface);
        };
        flight.Show();
        WindowStateHelper.PlacePhysical(flight, envelope);
        clock.To(1);
        return true;
    }
}
