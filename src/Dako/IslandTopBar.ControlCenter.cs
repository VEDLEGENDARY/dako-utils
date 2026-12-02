using System;
using Dako.Motion;
using Dako.Controls;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.ControlCenter;
using Dako.Material;
using Dako.MenuBar;
using Dako.NotificationCenter;
using Dako.Menus;
using Windows.Networking.Connectivity;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Rectangle = System.Drawing.Rectangle;
using Forms = System.Windows.Forms;
using static Dako.ShellStrings;

namespace Dako;

internal sealed partial class IslandTopBar
{
    private void ToggleControlCenter()
    {
        notificationCenter.Close();
        if (controlCenter is { } current)
        {
            current.Close();
            return;
        }
        if (!controlCenterButton.IsVisible)
            return;
        var screen = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle);
        var content = new ControlCenterView(LaunchFromControlCenter, screen.DeviceName, keepAwake, capture);
        var panel = OverlayHost.Create(ShellStrings.Text("ControlCenterTitle"), true, 336, 240);
        GlassHost.Apply(panel, GlassKind.Acrylic, CornerTier.Region, 20);
        panel.Owner = window;
        panel.WindowStartupLocation = WindowStartupLocation.Manual;
        panel.SizeToContent = SizeToContent.Height;
        panel.Content = content.Root;
        KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
        panel.Loaded += (_, _) =>
            panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        panel.SizeChanged += (_, _) => QueueControlCenterPlacement();
        panel.DpiChanged += (_, _) =>
        {
            lastControlCenterPlacement = null;
            QueueControlCenterPlacement();
        };
        panel.SourceInitialized += (_, _) =>
        {
            PositionControlCenter(panel);
        };
        bool closing = false;
        panel.Closing += (_, _) => closing = true;
        panel.Deactivated += (_, _) =>
        {
            if (!closing)
                panel.Close();
        };
        panel.Closed += (_, _) =>
        {
            window.LayoutUpdated -= ControlCenterAnchorChanged;
            content.Dispose();
            if (controlCenter == panel)
            {
                controlCenter = null;
                lastControlCenterPlacement = null;
            }
        };
        panel.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            panel.Close();
        };
        controlCenter = panel;
        window.LayoutUpdated += ControlCenterAnchorChanged;
        panel.Loaded += (_, _) =>
        {
            MotionEffects.Enter(content.Root);
            if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive) return;
            var translation = new TranslateTransform();
            content.Root.RenderTransform = translation;
            MotionEffects.Apply(translation, TranslateTransform.YProperty, SpringAnimation.Bake(Tokens.Settle, 8, 0));
        };
        panel.Show();
    }

    private void ControlCenterAnchorChanged(object? sender, EventArgs args) => QueueControlCenterPlacement();

    private void QueueControlCenterPlacement()
    {
        if (controlCenter is not { } panel || pendingControlCenterPlacement == panel)
            return;
        pendingControlCenterPlacement = panel;
        window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (pendingControlCenterPlacement == panel) pendingControlCenterPlacement = null;
            if (controlCenter != panel) return;
            if (!controlCenterButton.IsVisible) panel.Close();
            else PositionControlCenter(panel);
        }));
    }

    private void PositionControlCenter(Window panel)
    {
        var handle = new WindowInteropHelper(panel).Handle;
        if (handle == IntPtr.Zero || !controlCenterButton.IsVisible)
            return;
        var anchor = window.PointToScreen(new Point(window.ActualWidth - 8, window.ActualHeight));
        var area = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea;
        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        panel.MaxHeight = Math.Max(1, area.Height / scale * .7);
        int width = (int)Math.Round(panel.Width * scale);
        int height = (int)Math.Ceiling((panel.ActualHeight > 0 ? panel.ActualHeight : panel.Height) * scale);
        var position = ControlCenterPosition(anchor, area, width, height, scale);
        if (lastControlCenterPlacement != position &&
            PInvoke.SetWindowPos(new HWND(handle), new HWND(new IntPtr(-1)),
                position.X, position.Y, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE))
            lastControlCenterPlacement = position;
    }

    internal static System.Drawing.Point ControlCenterPosition(Point anchor, Rectangle area, int width, int height, double scale)
    {
        int gap = (int)Math.Round(8 * scale);
        int left = area.Left + gap;
        int top = area.Top + gap;
        return new System.Drawing.Point(
            Math.Clamp((int)Math.Round(anchor.X) - width, left, Math.Max(left, area.Right - width - gap)),
            Math.Clamp((int)Math.Round(anchor.Y) + gap, top, Math.Max(top, area.Bottom - height - gap)));
    }

    private void LaunchFromControlCenter(string uri)
    {
        controlCenter?.Close();
        Open(uri);
    }
}
