using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.NotificationCenter;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed partial class DynamicIslandFeature
{
    private void Reposition()
    {
        if (window is null)
            return;
        var settings = readSettings();
        var preferred = settings.IslandDisplay;
        var selected = Forms.Screen.AllScreens.FirstOrDefault(screen =>
                string.Equals(screen.DeviceName, preferred, StringComparison.OrdinalIgnoreCase))
            ?? Forms.Screen.PrimaryScreen;
        if (selected is null)
            return;
        var placement = selected.WorkingArea;
        if (!settings.IslandTopBar)
        {
            topBar?.Dispose();
            topBar = null;
        }
        else if (!suppressed)
        {
            topBar ??= new IslandTopBar(showSettings, Reposition, RenderActivity, commandBar);
            topBar.Configure(settings, save, keepAwake, capture, NotificationWidgets);
            topBar.SetNotchWidth(notchReservationWidth);
            placement = topBar.ShowAt(selected.Bounds, placement);
            topBar.SetMenuInput(settings.WindowsKeySystemMenu ? menuInput : null);
        }
        this.placement?.PlaceAt(placement);
        standaloneDisplayWidth = selected.Bounds.Width / VisualTreeHelper.GetDpi(window).DpiScaleX;
    }

    private void DisplayChanged(object? sender, EventArgs args)
    {
        var overlay = window;
        if (overlay is not null)
            overlay.Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(window, overlay)) QueuePlacement();
            });
    }

    private void QueuePlacement()
    {
        if (placementQueued || window is not { } overlay)
            return;
        placementQueued = true;
        overlay.Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(window, overlay)) return;
            placementQueued = false;
            if (!suppressed) Reposition();
        });
    }

    private IntPtr OnIslandMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int settingChange = 0x1A;
        const int setWorkArea = 0x2F;
        const int horizontalWheel = 0x020E;
        if (message == horizontalWheel && !suppressed && Keyboard.Modifiers == ModifierKeys.None && (wParam.ToInt64() & 0xffff) == 0)
        {
            long point = lParam.ToInt64();
            var screen = new Point(unchecked((short)point), unchecked((short)(point >> 16)));
            int delta = unchecked((short)(wParam.ToInt64() >> 16));
            long now = Environment.TickCount64;
            if (expanded && timerPage?.Ruler is { IsVisible: true } ruler && window is { } host &&
                host.InputHitTest(host.PointFromScreen(screen)) is DependencyObject hit &&
                (hit == ruler || ruler.IsAncestorOf(hit)))
                handled = ruler.Scroll(delta, now);
            else
                handled = expanded ? HandleExpandedMusicWheel(screen, delta, now)
                    : compactMusic?.HandleHorizontalWheel(screen, delta, now) == true;
        }
        if (window is { IsVisible: true } && !suppressed &&
            ((TaskbarCreatedMessage != 0 && message == TaskbarCreatedMessage) ||
             (message == settingChange && wParam == (IntPtr)setWorkArea)))
            QueuePlacement();
        return IntPtr.Zero;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    private void QueuePointer()
    {
        if (hoverQueued || window is not { } host)
            return;
        hoverQueued = true;
        host.Dispatcher.InvokeAsync(() =>
        {
            hoverQueued = false;
            if (window != host || !host.IsVisible || suppressed || resizeInProgress)
                return;
            RefreshPointer();
            ScheduleHover();
        }, DispatcherPriority.Input);
    }

    private bool RefreshPointer()
    {
        var cursor = Forms.Cursor.Position;
        var point = new Point(cursor.X, cursor.Y);
        bool inside = Contains(capsule) || expanded && (Contains(leftRail) || Contains(rightRail));
        if (inside == state.PointerInside) return false;
        state.PointerInside = inside;
        if (!inside) heldCompactTrack = null;
        activityPickerHovered = !expanded && inside;
        RenderActivity();
        return true;

        bool Contains(FrameworkElement? element)
        {
            if (element is not { IsVisible: true } || PresentationSource.FromVisual(element) is null)
                return false;
            var local = element.PointFromScreen(point);
            return new Rect(element.RenderSize).Contains(local) && (element.Clip?.FillContains(local) ?? true);
        }
    }

    private void ScheduleHover()
    {
        var next = window?.IsVisible == true && !suppressed && !resizeInProgress ? HoverTransition() : IslandTransition.None;
        var settings = readSettings();
        int delay = next == IslandTransition.Expand ? settings.IslandHoverMilliseconds : settings.IslandCloseMilliseconds;
        if (hoverJob is not null && next == hoverTransition && delay == hoverDelay) return;
        hoverJob?.Dispose();
        hoverJob = null;
        if (next == IslandTransition.None || window is null) return;
        hoverTransition = next;
        hoverDelay = delay;
        hoverJob = UiScheduler.Current.After(window.Dispatcher, TimeSpan.FromMilliseconds(delay), () =>
        {
            hoverJob = null;
            if (window?.IsVisible != true || suppressed || resizeInProgress) return;
            if (RefreshPointer())
            {
                ScheduleHover();
                return;
            }
            if (HoverTransition() != next) return;
            switch (next)
            {
                case IslandTransition.Expand: SetExpanded(true); break;
                case IslandTransition.Collapse: SetExpanded(false); break;
            }
        });
    }

    private IslandTransition HoverTransition() => state.HoverTransition(
        activityPicker?.Visibility == Visibility.Visible || compactMusic?.Visibility == Visibility.Visible ||
        compactCalendar?.Visibility == Visibility.Visible || compactAwake?.Visibility == Visibility.Visible ||
        compactAgent?.Visibility == Visibility.Visible || islandMenuOpen || Mouse.LeftButton == MouseButtonState.Pressed,
        keyboardMode || downloadsMenuOpen || islandMenuOpen || capsule?.AreAnyTouchesCapturedWithin == true ||
        capsule?.IsMouseCaptureWithin == true || leftRail?.IsMouseCaptureWithin == true || rightRail?.IsMouseCaptureWithin == true);

    private void OpenFromKeyboard()
    {
        if (window?.IsVisible != true || suppressed)
            return;
        if (keyboardMode)
        {
            EndKeyboardMode(restoreFocus: true);
            return;
        }

        keyboardReturnWindow = WindowService.Foreground;
        keyboardMode = true;
        SetExpanded(true);
        OverlayHost.SetActivatable(window, true);
        if (window.IsActive || window.Activate())
        {
            if (showingSections) sectionSearch?.FocusEditor();
            else sectionsButton?.Focus();
        }
        else
            EndKeyboardMode(restoreFocus: false);
    }

    private void EndKeyboardMode(bool restoreFocus, bool closing = false)
    {
        if (!keyboardMode || window is null)
            return;
        keyboardMode = false;
        var previous = keyboardReturnWindow;
        keyboardReturnWindow = IntPtr.Zero;
        OverlayHost.SetActivatable(window, false);
        if (!pinned)
            SetExpanded(false);
        if (restoreFocus && window.IsActive && !WindowService.RestoreForeground(previous) && !closing)
        {
            window.Hide();
            if (!suppressed)
                window.Show();
        }
    }

    private void SetExpanded(bool value)
    {
        if (window is null || capsule is null || details is null || expanded == value)
            return;
        if (!value) state.WaitForPointerReentry();
        expanded = value;
        if (value)
        {
            activityPickerHovered = false;
            heldCompactTrack = null;
            activityPicker?.CloseMenu();
            timerPage?.Render();
        }
        RenderActivity();
        if (leftRail is not null)
            leftRail.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (rightRail is not null)
            rightRail.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        arrival?.SetExpanded(value);
        if (value && showingSections && displayedSectionTools != SectionTools)
            ShowSections();
        if (value)
            AnimateSize(new Size(OpenWidth, SectionHeight));
        UpdatePageSchedule();
        ScheduleHover();
    }

    private void AnimateSize(Size target, bool animated = true, double maximumWidth = double.PositiveInfinity)
    {
        if (capsule is null)
            return;
        var dpi = VisualTreeHelper.GetDpi(capsule);
        target = new Size(Math.Min(maximumWidth, Math.Round(target.Width * dpi.DpiScaleX) / dpi.DpiScaleX),
            Math.Round(target.Height * dpi.DpiScaleY) / dpi.DpiScaleY);
        var drawn = capsule.Drawn;
        animated &= (Theme.Environment.Motion == Dako.Motion.MotionLevel.Full);
        bool sameTarget = capsule.Target == target;
        if (sameTarget && (!resizeInProgress || animated && maximumWidth >= resizeWidthLimit))
            return;
        int generation = ++resizeGeneration;
        resizeWidthLimit = maximumWidth;
        capsule.SetTarget(target);
        if (!animated || drawn.Width <= 0 || drawn.Height <= 0 || drawn == target)
        {
            resizeMotion.Reset();
            capsule.ApplyAnimationClock(IslandBody.DrawnWidthProperty, null);
            capsule.ApplyAnimationClock(IslandBody.DrawnHeightProperty, null);
            SettleResize(target);
            return;
        }
        resizeInProgress = true;
        hoverJob?.Dispose();
        hoverJob = null;
        ReserveNotch(Math.Min(maximumWidth, Math.Max(drawn.Width, target.Width) + (target.Width > drawn.Width ? IslandResizeMotion.ExpansionRoom : 0)));
        FitIslandWindow(new Size(Math.Max(drawn.Width, target.Width) + IslandResizeMotion.ExpansionRoom, Math.Max(drawn.Height, target.Height) + IslandResizeMotion.ExpansionRoom));
        var resize = resizeMotion.Retarget(drawn, target, maximumWidth);
        resize.Children[0].Completed += (_, _) =>
        {
            if (resizeGeneration == generation)
                SettleResize(target);
        };
        capsule.ApplyAnimationClock(IslandBody.DrawnWidthProperty, (AnimationClock)resize.Children[0]);
        capsule.ApplyAnimationClock(IslandBody.DrawnHeightProperty, (AnimationClock)resize.Children[1]);
    }

    private void SettleResize(Size target)
    {
        resizeInProgress = false;
        ReserveNotch(target.Width);
        FitIslandWindow(target);
        QueuePointer();
    }

    private void ReserveNotch(double width)
    {
        notchReservationWidth = width;
        topBar?.SetNotchWidth(width);
    }

    private void FitIslandWindow(Size size) => placement?.Fit(size, expanded);

    private bool fullscreenCheckQueued;

    private void QueueFullscreenCheck()
    {
        if (window is null || fullscreenCheckQueued)
            return;
        fullscreenCheckQueued = true;
        window.Dispatcher.InvokeAsync(() =>
        {
            fullscreenCheckQueued = false;
            UpdateVisibility(IsFullscreen(WindowService.Foreground));
        }, DispatcherPriority.Background);
    }
    private static bool IsFullscreen(IntPtr foreground) => WindowService.IsFullscreen(foreground, includeShellBusy: false);

    private void UpdateVisibility(bool fullscreen)
    {
        if (window is null || suppressed == fullscreen)
            return;
        suppressed = fullscreen;
        if (fullscreen)
        {
            hoverJob?.Dispose();
            hoverJob = null;
            activityJob?.Dispose();
            activityJob = null;
            mediaBridge.StopWatching();
            activityPickerHovered = false;
            heldCompactTrack = null;
            activityPicker?.CloseMenu();
            EndKeyboardMode(restoreFocus: false);
            state.PointerInside = false;
            SetExpanded(false);
            window.Hide();
            topBar?.Hide();
            return;
        }
        Reposition();
        window.Show();
        var revision = lifecycle;
        _ = mediaBridge.WatchAsync(QueueMediaRead, () => revision == lifecycle && !suppressed);
        ScheduleActivity();
        if (pinned)
            SetExpanded(true);
    }
}
