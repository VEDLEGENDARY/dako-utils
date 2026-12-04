using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Dako.Core;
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
    private readonly Action<TimeSpan> flightTick;
    private FrameClock? flightClock;
    private FlightPath? path;
    private TimeSpan? flightStart, lastFrame;
    private IntPtr flyingWindow;
    private uint flyingProcess;
    private bool resizeAtHandoff;
    private PixelRect coverBounds;
    private bool coverDpiChanged;
    private System.Drawing.Size previewSize;
    private SpringDriver? outline;
    private PixelRect zoneTarget;
    private PixelRect zoneDrawn;

    internal WindowTilingMotion() => flightTick = RenderFlight;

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

    internal bool Place(IntPtr source, PixelRect target, bool resize = true)
    {
        if (!WindowService.IsApplicationWindow(source) || WindowService.IsFullscreen(source)) return false;
        var initial = WindowService.Bounds(source);
        uint owner = WindowService.ProcessId(source);
        bool continuing = path is not null && source == flyingWindow && owner == flyingProcess;
        var from = continuing ? coverBounds : initial;
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive ||
            initial.IsEmpty || target.IsEmpty || (resize && !WindowService.CanResize(source)) || !CanPreview(source) ||
            !HasFlightCoverage(from, target))
        {
            CloseFlight();
            return WindowService.Place(source, target, resize);
        }

        if (continuing && path is { } active)
        {
            path = active.Retarget(FlightSeconds(lastFrame), target);
            flightStart = lastFrame;
            resizeAtHandoff = resize;
            return true;
        }

        CloseFlight();
        if (initial == target) return WindowService.Place(source, target, resize);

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
            return WindowService.Place(source, target, resize);
        }

        var maskPlate = new Border { IsHitTestVisible = false };
        maskPlate.SetResourceReference(Border.BackgroundProperty, "Glass.PlateSolid");
        sourceMask = Overlay(maskPlate, layered: true);
        WindowStateHelper.PlacePhysical(sourceMask, initial);
        sourceMask.Show();
        WindowStateHelper.PlacePhysical(cover, initial);
        flight = cover;
        thumbnail = preview;
        cover.DpiChanged += (_, _) => { if (flight == cover) coverDpiChanged = true; };
        cover.Closed += (_, _) =>
        {
            if (flight == cover) CloseFlight(alreadyClosed: true);
        };
        flyingWindow = source;
        flyingProcess = owner;
        resizeAtHandoff = resize;
        coverBounds = initial;
        previewSize = initial.Size;
        path = new FlightPath(initial, target);
        flightClock = MotionClock.Current;
        flightClock.Start(flightTick);
        return true;
    }

    private double FlightSeconds(TimeSpan? now) =>
        now is { } time && flightStart is { } start ? (time - start).TotalSeconds : 0;

    private void RenderFlight(TimeSpan now)
    {
        if (flight is not { } cover || path is not { } currentPath || thumbnail is not { } preview) return;
        if (WindowService.ProcessId(flyingWindow) != flyingProcess)
        {
            CloseFlight();
            return;
        }
        flightStart ??= now;
        lastFrame = now;
        double seconds = FlightSeconds(now);
        bool settled = seconds >= currentPath.Duration || Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive;
        var current = settled ? currentPath.Target : currentPath.Bounds(seconds);
        bool previewFailed = false;
        if (current != coverBounds || coverDpiChanged)
        {
            bool resizeThumbnail = current.Size != coverBounds.Size || coverDpiChanged;
            coverDpiChanged = false;
            WindowStateHelper.PlacePhysical(cover, current);
            if (coverDpiChanged)
            {
                // WPF can apply the suggested DPI bounds during SetWindowPos. Restore the flight's physical rectangle.
                coverDpiChanged = false;
                WindowStateHelper.PlacePhysical(cover, current);
                resizeThumbnail = true;
            }
            if (resizeThumbnail) previewFailed = !preview.UpdateTile(current.Size, previewSize);
            coverBounds = current;
        }
        if (!settled && !previewFailed) return;
        StopFlightClock();
        if (!WindowService.Place(flyingWindow, currentPath.Target, resizeAtHandoff))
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
    }

    private static bool HasFlightCoverage(PixelRect from, PixelRect target)
    {
        var origin = System.Windows.Forms.Screen.FromRectangle(from);
        var destination = System.Windows.Forms.Screen.FromRectangle(target);
        return origin.DeviceName == destination.DeviceName || CoversFlight(from, target, origin.Bounds, destination.Bounds);
    }

    internal static bool CoversFlight(PixelRect from, PixelRect target, PixelRect origin, PixelRect destination)
    {
        var envelope = PixelRect.Union(from, target);
        var first = PixelRect.Intersect(envelope, origin);
        var second = PixelRect.Intersect(envelope, destination);
        // A background gap in the enclosing rectangle can hide part of the cover during transit.
        return Area(first) + Area(second) - Area(PixelRect.Intersect(first, second)) == Area(envelope);

        static long Area(PixelRect rect) => (long)rect.Width * rect.Height;
    }

    internal sealed class FlightPath
    {
        private const double PixelTolerance = .75;
        private readonly SpringTrajectory x, y, width, height;
        internal PixelRect Target { get; }
        internal double Duration { get; }

        internal FlightPath(PixelRect from, PixelRect to) : this(to, (from.X, 0), (from.Y, 0), (from.Width, 0), (from.Height, 0)) { }

        private FlightPath(PixelRect to, (double Value, double Velocity) left, (double Value, double Velocity) top,
            (double Value, double Velocity) wide, (double Value, double Velocity) tall)
        {
            Target = to;
            x = Tokens.Glide.Retarget(left.Value, left.Velocity, to.X);
            y = Tokens.Glide.Retarget(top.Value, top.Velocity, to.Y);
            width = Tokens.Glide.Retarget(wide.Value, wide.Velocity, to.Width);
            height = Tokens.Glide.Retarget(tall.Value, tall.Velocity, to.Height);
            Duration = Math.Max(Math.Max(x.SettleTime(PixelTolerance), y.SettleTime(PixelTolerance)),
                Math.Max(width.SettleTime(PixelTolerance), height.SettleTime(PixelTolerance)));
        }

        internal FlightPath Retarget(double seconds, PixelRect to) =>
            new(to, x.Sample(seconds), y.Sample(seconds), width.Sample(seconds), height.Sample(seconds));

        internal PixelRect Bounds(double seconds) => new((int)Math.Round(x.Sample(seconds).Value), (int)Math.Round(y.Sample(seconds).Value),
            Math.Max(1, (int)Math.Round(width.Sample(seconds).Value)), Math.Max(1, (int)Math.Round(height.Sample(seconds).Value)));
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
        StopFlightClock();
        flyingWindow = IntPtr.Zero;
        coverDpiChanged = false;
        thumbnail?.Dispose();
        thumbnail = null;
        var current = flight;
        flight = null;
        var mask = sourceMask;
        sourceMask = null;
        if (!alreadyClosed) current?.Close();
        mask?.Close();
    }

    private void StopFlightClock()
    {
        flightClock?.Stop(flightTick);
        flightClock = null;
        path = null;
        flightStart = lastFrame = null;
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
