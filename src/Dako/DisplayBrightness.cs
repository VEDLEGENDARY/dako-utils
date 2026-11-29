using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Dako;

internal sealed record BrightnessTarget(string Id, string Label, int Level, Forms.Screen? Screen = null, int PhysicalIndex = 0);

internal static class DisplayBrightness
{
    internal static IReadOnlyList<BrightnessTarget> Read()
    {
        var result = new List<BrightnessTarget>();
        try
        {
            using var command = new ManagementObjectSearcher(@"root\WMI", "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active = True");
            using var rows = command.Get();
            foreach (ManagementObject row in rows)
            {
                using (row)
                    if (row["InstanceName"] is string name && row["CurrentBrightness"] is byte value)
                        result.Add(new(name, "Built-in display", value));
            }
        }
        catch (Exception error) when (error is ManagementException or UnauthorizedAccessException) { }

        foreach (var screen in Forms.Screen.AllScreens)
        {
            WithPhysical(screen, monitors =>
            {
                for (var index = 0; index < monitors.Length; index++)
                {
                    var monitor = monitors[index];
                    if (GetMonitorBrightness(monitor.Handle, out var minimum, out var current, out var maximum) && maximum > minimum)
                    {
                        var percent = (int)Math.Clamp(Math.Round((current - (double)minimum) * 100 / (maximum - minimum)), 0, 100);
                        var label = string.IsNullOrWhiteSpace(monitor.Description) ? screen.DeviceName : monitor.Description.Trim();
                        result.Add(new(screen.DeviceName + ":" + index, label, percent, screen, index));
                    }
                }
            });
        }
        return result;
    }

    internal static void Set(BrightnessTarget target, int brightness)
    {
        brightness = Math.Clamp(brightness, 0, 100);
        if (target.Screen is null)
        {
            using var command = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            using var rows = command.Get();
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    if (!string.Equals(row["InstanceName"] as string, target.Id, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var result = row.InvokeMethod("WmiSetBrightness", [(uint)0, (byte)brightness]);
                    if (result is uint status && status != 0)
                        throw new InvalidOperationException("Windows declined the brightness adjustment.");
                    return;
                }
            }
        }
        else
        {
            var updated = false;
            var screen = Forms.Screen.AllScreens.FirstOrDefault(item =>
                item.DeviceName == target.Screen.DeviceName && item.Bounds == target.Screen.Bounds);
            if (screen is null)
                throw new InvalidOperationException("The display changed. Refresh brightness controls.");
            WithPhysical(screen, monitors =>
            {
                if (target.PhysicalIndex >= monitors.Length)
                    return;
                var monitor = monitors[target.PhysicalIndex];
                var label = string.IsNullOrWhiteSpace(monitor.Description) ? screen.DeviceName : monitor.Description.Trim();
                if (!string.Equals(label, target.Label, StringComparison.Ordinal))
                    return;
                if (GetMonitorBrightness(monitor.Handle, out var minimum, out _, out var maximum) && maximum > minimum)
                    updated = SetMonitorBrightness(monitor.Handle, (uint)Math.Round(minimum + (maximum - minimum) * (brightness / 100d)));
            });
            if (updated)
                return;
        }

        throw new InvalidOperationException("Brightness control is unavailable for this display.");
    }

    internal static void WithPhysical(Forms.Screen screen, Action<PhysicalMonitor[]> action)
    {
        var bounds = screen.Bounds;
        var handle = MonitorFromPoint(new Drawing.Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), 0);
        if (handle == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out var count) || count is 0 or > 16)
            return;
        var monitors = new PhysicalMonitor[count];
        if (!GetPhysicalMonitorsFromHMONITOR(handle, count, monitors))
            return;
        try { action(monitors); }
        finally { DestroyPhysicalMonitors(count, monitors); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct PhysicalMonitor
    {
        internal IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        internal string Description;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Drawing.Point point, uint flags);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr handle, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr handle, uint count, [Out] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr handle, out uint minimum, out uint current, out uint maximum);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr handle, uint brightness);
}
