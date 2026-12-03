using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Controls;
using Dako.Material;
using Dako.Motion;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class CommandBarChrome
{
    internal static (double ShowMs, double ActivateMs) Present(Window window, FrameworkElement content, Forms.Screen screen, Rect? summonOrigin)
    {
        // Paint the solid plate first so compositor setup doesn't delay input on a cold summon.
        window.SetResourceReference(Window.BackgroundProperty, "Glass.PlateSolid");
        window.ContentRendered += AttachBackdrop;
        void AttachBackdrop(object? sender, EventArgs args)
        {
            window.ContentRendered -= AttachBackdrop;
            _ = window.Dispatcher.InvokeAsync(() =>
            {
                if (window.IsVisible) GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 20);
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
        var surface = new GlassSurface { Child = content };
        window.Content = surface;
        window.Width = 560;
        window.SizeToContent = SizeToContent.Height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        bool placing = false;
        (double Scale, double Width, int Gap)? placement = null;

        void Place()
        {
            if (placing) return;
            placing = true;
            try
            {
                var work = screen.WorkingArea;
                var dpi = VisualTreeHelper.GetDpi(window);
                window.MaxHeight = Math.Max(50, work.Height / dpi.DpiScaleY - 32);
                window.Width = Math.Min(560, Math.Max(1, work.Width / dpi.DpiScaleX - 32));
                int inset = (int)Math.Round(16 * dpi.DpiScaleY);
                int height = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);
                int gap = Math.Max(inset, Math.Min((int)Math.Round(work.Height * .22), work.Height - height - inset));
                var next = (dpi.DpiScaleX, window.Width, gap);
                if (placement == next) return;
                placement = next;
                OverlayHost.Position(window, work, true, gap: gap);
            }
            finally { placing = false; }
        }

        window.SourceInitialized += (_, _) => Place();
        window.SizeChanged += (_, _) => Place();
        window.DpiChanged += (_, _) => Place();
        window.Loaded += (_, _) =>
        {
            Place();
            if (Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive) return;
            MotionEffects.Enter(content);
            if (Theme.Environment.Motion != MotionLevel.Full || surface.ActualWidth <= 0 || surface.ActualHeight <= 0) return;
            // The content is arranged at its destination. A render clip reveals it from the Island's projected bounds.
            var end = new Rect(surface.RenderSize);
            var origin = summonOrigin is { } anchor && screen.Bounds.Contains((int)anchor.Left, (int)anchor.Top)
                ? new Rect(surface.PointFromScreen(anchor.TopLeft), surface.PointFromScreen(anchor.BottomRight))
                : new Rect(end.Width * .2, 0, end.Width * .6, Math.Min(end.Height, 24));
            var mask = new RectangleGeometry(end, 20, 20);
            surface.Clip = mask;
            var reveal = new SpringDriver(0, Tokens.Expand, value =>
            {
                double t = Math.Clamp(value, 0, 1);
                if (t == 1) { surface.Clip = null; return; }
                mask.Rect = new Rect(
                    Math.Clamp(origin.X, 0, Math.Max(0, end.Width - origin.Width)) * (1 - t),
                    Math.Clamp(origin.Y, 0, Math.Max(0, end.Height - origin.Height)) * (1 - t),
                    Math.Max(0, Math.Min(origin.Width, end.Width) * (1 - t) + end.Width * t),
                    Math.Max(0, Math.Min(origin.Height, end.Height) * (1 - t) + end.Height * t));
            }, .003);
            window.Closed += (_, _) => reveal.Dispose();
            reveal.SnapTo(0);
            reveal.To(1);
        };
        window.Deactivated += (_, _) => { if (window.IsVisible) window.Close(); };
        long show = System.Diagnostics.Stopwatch.GetTimestamp();
        window.Show();
        long activate = System.Diagnostics.Stopwatch.GetTimestamp();
        window.Activate();
        return (System.Diagnostics.Stopwatch.GetElapsedTime(show, activate).TotalMilliseconds,
            System.Diagnostics.Stopwatch.GetElapsedTime(activate).TotalMilliseconds);
    }

    internal static StackPanel Hints()
    {
        var hints = new StackPanel { Orientation = Orientation.Horizontal };
        Add("↑↓", ShellStrings.Text("CommandSelectHint"));
        Add("Enter", ShellStrings.Text("CommandRunHint"));
        Add("Esc", ShellStrings.Text("CommandBackHint"));
        return hints;

        void Add(string key, string action)
        {
            hints.Children.Add(new KeyCap(key) { Margin = new Thickness(8, 0, 3, 0) });
            var text = new TextBlock { Text = action, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(FrameworkElement.StyleProperty, "Type.Caption");
            hints.Children.Add(text);
        }
    }
}
