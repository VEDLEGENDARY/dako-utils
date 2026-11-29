using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ThemeEnvironment = Dako.Theme.Environment;

namespace Dako.Material;

internal enum GlassKind { None, Acrylic, Mica }
internal enum CornerTier { Dwm8, DwmSmall, Region }

internal static class GlassHost
{
    private const int DarkMode = 20;
    private const int CornerPreference = 33;
    private const int BorderColor = 34;
    private const int SystemBackdrop = 38;

    private static event Action? RoundedGlassChanged;
    private static bool roundedGlass;

    internal static bool RoundedGlass
    {
        get => roundedGlass;
        set
        {
            if (value == roundedGlass) return;
            roundedGlass = value;
            RoundedGlassChanged?.Invoke();
        }
    }

    internal static readonly DependencyProperty ActiveProperty = DependencyProperty.RegisterAttached(
        "Active", typeof(bool), typeof(GlassHost), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    internal static void Apply(Window window, GlassKind kind, CornerTier tier = CornerTier.Dwm8, double radiusDip = 20)
    {
        var interop = new WindowInteropHelper(window);
        if (interop.Handle == IntPtr.Zero)
        {
            window.AllowsTransparency = false;
            window.SourceInitialized += Initialize;
        }
        else
            Attach(interop.Handle);

        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        window.UseLayoutRounding = true;

        void Initialize(object? sender, EventArgs args)
        {
            window.SourceInitialized -= Initialize;
            Attach(interop.Handle);
        }

        void Attach(IntPtr hwnd)
        {
            var source = HwndSource.FromHwnd(hwnd);
            if (source?.CompositionTarget is null || window.AllowsTransparency) return;
            var target = source.CompositionTarget;
            bool clipped = false;
            Refresh();
            ThemeEnvironment.Changed += Refresh;
            if (tier == CornerTier.Region)
            {
                RoundedGlassChanged += Refresh;
                window.SizeChanged += Resize;
                window.DpiChanged += Rescale;
            }
            window.Closed += Closed;

            void Refresh()
            {
                if (source.IsDisposed) return;
                SetAttribute(hwnd, DarkMode, ThemeEnvironment.IsDark ? 1 : 0);
                bool requested = kind != GlassKind.None && ThemeEnvironment.TransparencyOn &&
                    !ThemeEnvironment.HighContrast && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
                var frame = requested ? new Margins(-1) : new Margins(0);
                bool active = requested && DwmExtendFrameIntoClientArea(hwnd, in frame) >= 0 &&
                    SetAttribute(hwnd, SystemBackdrop, kind == GlassKind.Mica ? 2 : 3);
                if (!active)
                {
                    SetAttribute(hwnd, SystemBackdrop, 1);
                    frame = new Margins(0);
                    DwmExtendFrameIntoClientArea(hwnd, in frame);
                    window.SetResourceReference(Window.BackgroundProperty, "Glass.PlateSolid");
                }
                else
                    window.Background = Brushes.Transparent;

                target.BackgroundColor = active ? Colors.Transparent : SystemColors.WindowColor;
                window.SetValue(ActiveProperty, active);
                SetAttribute(hwnd, BorderColor, unchecked((int)0xFFFFFFFE));
                UpdateCorners();
            }

            void UpdateCorners()
            {
                bool clip = tier == CornerTier.Region && RoundedGlass && !ThemeEnvironment.HighContrast &&
                    radiusDip > 0 && ApplyRegion(window, hwnd, radiusDip);
                if (!clip && clipped) SetWindowRgn(hwnd, IntPtr.Zero, true);
                clipped = clip;
                SetAttribute(hwnd, CornerPreference, clip ? 1 : tier == CornerTier.DwmSmall ? 3 : 2);
            }

            void Resize(object sender, SizeChangedEventArgs args) => UpdateCorners();
            void Rescale(object sender, DpiChangedEventArgs args) => UpdateCorners();
            void Closed(object? sender, EventArgs args)
            {
                ThemeEnvironment.Changed -= Refresh;
                if (tier == CornerTier.Region)
                {
                    RoundedGlassChanged -= Refresh;
                    window.SizeChanged -= Resize;
                    window.DpiChanged -= Rescale;
                }
                window.Closed -= Closed;
            }
        }
    }

    private static bool ApplyRegion(Window window, IntPtr hwnd, double radius)
    {
        if (!GetWindowRect(hwnd, out var bounds)) return false;
        var dpi = VisualTreeHelper.GetDpi(window);
        int width = bounds.Right - bounds.Left;
        int height = bounds.Bottom - bounds.Top;
        int diameter = Math.Clamp((int)Math.Round(radius * 2 * dpi.DpiScaleX), 0, Math.Min(width, height));
        if (diameter < 2) return false;
        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return false;
        if (SetWindowRgn(hwnd, region, true) != 0) return true;
        DeleteObject(region);
        return false;
    }

    private static bool SetAttribute(IntPtr hwnd, int attribute, int value) =>
        DwmSetWindowAttribute(hwnd, attribute, in value, sizeof(int)) >= 0;

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Margins(int value)
    {
        private readonly int left = value, right = value, top = value, bottom = value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { internal int Left, Top, Right, Bottom; }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, in int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, in Margins margins);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Bounds bounds);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
