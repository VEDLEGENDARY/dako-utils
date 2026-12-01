using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dako.Controls;
using Dako.Material;
using Forms = System.Windows.Forms;

namespace Dako;

internal static class CommandBarChrome
{
    internal static void Present(Window window, FrameworkElement content, Forms.Screen screen)
    {
        GlassHost.Apply(window, GlassKind.Acrylic, CornerTier.Region, 20);
        window.Content = new GlassSurface { Child = content };
        window.Width = 560;
        window.SizeToContent = SizeToContent.Height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        bool placing = false;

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
            if (!Theme.Environment.MotionOn) return;
            var scale = new ScaleTransform(1, 1);
            content.RenderTransform = scale;
            content.RenderTransformOrigin = new Point(.5, 0);
            var duration = TimeSpan.FromMilliseconds(90);
            var motion = new DoubleAnimation(.985, 1, duration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
            content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.Stop });
        };
        window.Deactivated += (_, _) => { if (window.IsVisible) window.Close(); };
        window.Show();
        window.Activate();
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
