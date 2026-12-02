using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.Material;
using Forms = System.Windows.Forms;

namespace Dako.NotificationCenter;

internal sealed class NotificationCenterHost : IDisposable
{
    private Window? current;

    internal bool IsOpen => current is not null;

    internal void Show(Window anchor, string title, Func<NotificationCenterView> build)
    {
        if (current is not null || !anchor.IsVisible)
            return;

        var work = Forms.Screen.FromHandle(new WindowInteropHelper(anchor).Handle).WorkingArea;
        var scale = VisualTreeHelper.GetDpi(anchor);
        const double margin = 8;
        double width = Math.Max(1, Math.Min(360, work.Width / scale.DpiScaleX - margin * 2));
        double height = Math.Max(1, work.Height / scale.DpiScaleY - margin * 2);
        var panel = OverlayHost.Create(title, true, width, height);
        var view = build();
        panel.Owner = anchor;
        panel.WindowStartupLocation = WindowStartupLocation.Manual;
        panel.Content = new GlassSurface { CornerRadius = new CornerRadius(20), Padding = new Thickness(12), Child = view };
        GlassHost.Apply(panel, GlassKind.Acrylic, CornerTier.Region, 20);
        OverlayHost.ExcludeFromCapture(panel);

        panel.SourceInitialized += (_, _) =>
        {
            int center = work.Right - (int)Math.Round((width / 2 + margin) * scale.DpiScaleX);
            int gap = (int)Math.Round(margin * scale.DpiScaleY);
            OverlayHost.Position(panel, work, top: true, center: center, gap: gap);
        };
        panel.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            panel.Close();
        };
        panel.Deactivated += (_, _) => panel.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (current == panel && !panel.IsActive && !view.IsRequestingAccess) panel.Close();
        });
        panel.Closed += (_, _) =>
        {
            if (current == panel) current = null;
            view.Dispose();
        };

        if ((Theme.Environment.Motion == Dako.Motion.MotionLevel.Full) && panel.Content is UIElement surface)
        {
            var slide = new TranslateTransform(24, 0);
            surface.RenderTransform = slide;
            panel.Loaded += (_, _) =>
            {
                var settle = new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                };
                slide.X = 0;
                slide.BeginAnimation(TranslateTransform.XProperty, settle);
                surface.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(90)) { FillBehavior = FillBehavior.Stop });
            };
        }
        current = panel;
        panel.Show();
    }

    internal void Close() => current?.Close();

    public void Dispose() => Close();
}
