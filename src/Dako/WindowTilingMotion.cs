using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Dako.Motion;
using Microsoft.Win32.SafeHandles;
using PixelRect = System.Drawing.Rectangle;
using PixelPoint = System.Drawing.Point;

namespace Dako;

internal sealed class WindowTilingMotion : IDisposable
{
    private Window? zone;
    private Window? flight;
    private Window? sourceMask;
    private WindowPreview? thumbnail;
    private SpringDriver? move;
    private SpringDriver? outline;
    private PixelRect zoneTarget;
    private PixelRect zoneDrawn;

    internal void Outline(PixelRect target, PixelPoint cursor)
    {
        if (target.IsEmpty || Theme.Environment.Motion == MotionLevel.Off)
        {
            HideOutline();
            return;
        }
        if (target == zoneTarget && zone is not null) return;
        if (zone is null)
        {
            var panel = new Border { BorderThickness = new Thickness(2) };
            panel.SetResourceReference(Border.BorderBrushProperty, "Focus.Stroke");
            panel.SetResourceReference(Border.CornerRadiusProperty, "Radius.Tile");
            if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
                panel.SetResourceReference(Border.BackgroundProperty, "ShellSelection");
            zone = Overlay(panel, layered: true);
            zoneDrawn = new PixelRect(cursor.X, cursor.Y, 1, 1);
            WindowStateHelper.PlacePhysical(zone, zoneDrawn);
            zone.Show();
        }
        var origin = zoneDrawn;
        zoneTarget = target;
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive)
        {
            WindowStateHelper.PlacePhysical(zone, zoneDrawn = target);
            return;
        }
        outline?.Dispose();
        outline = new SpringDriver(0, Tokens.Glide, value =>
        {
            if (zone is { } window) WindowStateHelper.PlacePhysical(window, zoneDrawn = Between(origin, target, value));
        }, .003);
        outline.To(1);
    }

    internal bool Place(IntPtr source, PixelRect target)
    {
        CloseFlight();
        if (!WindowService.IsApplicationWindow(source) || WindowService.IsFullscreen(source)) return false;
        var initial = WindowService.Bounds(source);
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive ||
            initial.IsEmpty || target.IsEmpty || initial == target || !WindowService.CanResize(source) || !CanPreview(source) ||
            System.Windows.Forms.Screen.FromRectangle(initial).DeviceName != System.Windows.Forms.Screen.FromRectangle(target).DeviceName)
            return WindowService.Place(source, target, true);

        var panel = new Border();
        panel.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        var cover = Overlay(panel, layered: false);
        WindowStateHelper.PlacePhysical(cover, initial);
        cover.Show();
        WindowStateHelper.PlacePhysical(cover, initial);
        var preview = new WindowPreview();
        if (!preview.StartTile(new WindowInteropHelper(cover).Handle, source, initial.Size))
        {
            cover.Close();
            preview.Dispose();
            return WindowService.Place(source, target, true);
        }

        uint owner = WindowService.ProcessId(source);
        var maskPlate = new Border { IsHitTestVisible = false };
        maskPlate.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        sourceMask = Overlay(maskPlate, layered: true);
        WindowStateHelper.PlacePhysical(sourceMask, initial);
        sourceMask.Show();
        WindowStateHelper.PlacePhysical(cover, initial);
        flight = cover;
        thumbnail = preview;
        cover.Closed += (_, _) =>
        {
            if (flight == cover) CloseFlight(alreadyClosed: true);
        };
        var lastCoverBounds = initial;
        move = new SpringDriver(0, Tokens.Glide, progress =>
        {
            if (WindowService.ProcessId(source) != owner)
            {
                CloseFlight();
                return;
            }
            var current = Between(initial, target, progress);
            bool repaint = current != lastCoverBounds;
            if (repaint)
            {
                WindowStateHelper.PlacePhysical(cover, current);
                lastCoverBounds = current;
            }
            if (progress >= 1 || (repaint && !preview.UpdateTile(current.Size, initial.Size)))
            {
                if (!WindowService.Place(source, target, true))
                {
                    CloseFlight();
                    return;
                }
                cover.Dispatcher.InvokeAsync(() =>
                {
                    if (flight != cover) return;
                    DwmFlush();
                    CloseFlight();
                }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                move?.Dispose();
            }
        }, .003);
        move.To(1);
        return true;
    }

    private static Window Overlay(FrameworkElement child, bool layered)
    {
        var window = OverlayHost.Create(ShellStrings.Text("FeatureWindowLayout"), false, 1, 1, layered);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Content = child;
        OverlayHost.ExcludeFromCapture(window);
        OverlayHost.SetClickThrough(window, true);
        return window;
    }

    internal static PixelRect Between(PixelRect from, PixelRect to, double progress)
    {
        double amount = Math.Clamp(progress, 0, 1);
        int Lerp(int a, int b) => (int)Math.Round(a + (b - (double)a) * amount);
        return new PixelRect(Lerp(from.X, to.X), Lerp(from.Y, to.Y),
            Math.Max(1, Lerp(from.Width, to.Width)), Math.Max(1, Lerp(from.Height, to.Height)));
    }

    private static bool CanPreview(IntPtr window)
    {
        using var process = OpenProcess(0x1000, false, WindowService.ProcessId(window));
        if (process.IsInvalid || !OpenProcessToken(process, 0x0008, out var token)) return false;
        using (token) return GetTokenInformation(token, 20, out int elevated, sizeof(int), out _) && elevated == 0;
    }

    internal void HideOutline()
    {
        outline?.Dispose();
        outline = null;
        var current = zone;
        zone = null;
        zoneTarget = PixelRect.Empty;
        current?.Close();
    }

    private void CloseFlight(bool alreadyClosed = false)
    {
        move?.Dispose();
        move = null;
        thumbnail?.Dispose();
        thumbnail = null;
        var current = flight;
        flight = null;
        var mask = sourceMask;
        sourceMask = null;
        if (!alreadyClosed) current?.Close();
        mask?.Close();
    }

    public void Dispose()
    {
        HideOutline();
        CloseFlight();
    }

    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, uint id);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int value, int length, out int written);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
