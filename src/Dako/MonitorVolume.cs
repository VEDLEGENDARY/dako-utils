using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed record MonitorAudioTarget(string Device, Rectangle Bounds, int Index, string Description, int Level)
{
    public string Label => string.IsNullOrWhiteSpace(Description) ? Device : Description.Trim();
}

internal static class MonitorVolume
{
    private const byte VolumeCode = 0x62;
    private const int SetParameter = 1;

    internal static IReadOnlyList<MonitorAudioTarget> Read()
    {
        var result = new List<MonitorAudioTarget>();
        foreach (var screen in Forms.Screen.AllScreens)
        {
            DisplayBrightness.WithPhysical(screen, monitors =>
            {
                for (var index = 0; index < monitors.Length; index++)
                {
                    var monitor = monitors[index];
                    if (SupportsVolume(monitor.Handle) && TryRead(monitor.Handle, out var level, out _))
                        result.Add(new(screen.DeviceName, screen.Bounds, index, monitor.Description, level));
                }
            });
        }
        return result;
    }

    internal static int Adjust(MonitorAudioTarget target, int delta, int minimum, int maximum) =>
        Change(target, current => current + delta, minimum, maximum);

    internal static int Set(MonitorAudioTarget target, int percent, int minimum, int maximum) =>
        Change(target, _ => percent, minimum, maximum);

    private static int Change(MonitorAudioTarget target, Func<int, int> value, int minimum, int maximum)
    {
        var selected = Forms.Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == target.Device && screen.Bounds == target.Bounds);
        int? level = null;
        if (selected is not null)
        {
            DisplayBrightness.WithPhysical(selected, monitors =>
            {
                if (target.Index >= monitors.Length)
                    return;
                var monitor = monitors[target.Index];
                if (monitor.Description != target.Description || !SupportsVolume(monitor.Handle)
                    || !TryRead(monitor.Handle, out var current, out var scale))
                    return;

                var percent = Math.Clamp(value(current), minimum, maximum);
                var raw = (uint)Math.Round(percent / 100.0 * scale);
                if (SetVCPFeature(monitor.Handle, VolumeCode, raw) && TryRead(monitor.Handle, out var updated, out _))
                    level = updated;
            });
        }
        return level ?? throw new InvalidOperationException("The display did not confirm the volume change. Refresh and try again.");
    }

    private static bool SupportsVolume(IntPtr monitor)
    {
        if (!GetCapabilitiesStringLength(monitor, out var size) || size is < 1 or > 16_384)
            return false;
        var reply = new StringBuilder((int)size);
        return CapabilitiesRequestAndCapabilitiesReply(monitor, reply, size) && AdvertisesVolume(reply.ToString());
    }

    internal static bool AdvertisesVolume(string reply)
    {
        var start = reply.IndexOf("vcp(", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return false;
        var depth = 0;
        for (int index = start + 4; index < reply.Length;)
        {
            var current = reply[index];
            if (current == '(') { depth++; index++; }
            else if (current == ')')
            {
                if (depth == 0)
                    break;
                depth--;
                index++;
            }
            else if (char.IsWhiteSpace(current)) { index++; }
            else
            {
                var end = index + 1;
                while (end < reply.Length && reply[end] is not '(' and not ')' && !char.IsWhiteSpace(reply[end]))
                    end++;
                if (depth == 0 && reply.AsSpan(index, end - index).SequenceEqual("62"))
                    return true;
                index = end;
            }
        }
        return false;
    }

    private static bool TryRead(IntPtr monitor, out int percent, out uint maximum)
    {
        percent = 0;
        if (!GetVCPFeatureAndVCPFeatureReply(monitor, VolumeCode, out var type, out var current, out maximum)
            || type != SetParameter || maximum == 0 || current > maximum)
            return false;
        percent = (int)Math.Round(current * 100.0 / maximum);
        return true;
    }

    [DllImport("dxva2.dll")] private static extern bool GetCapabilitiesStringLength(IntPtr display, out uint size);
    [DllImport("dxva2.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr display, StringBuilder reply, uint size);
    [DllImport("dxva2.dll")] private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr display, byte code, out int type, out uint current, out uint maximum);
    [DllImport("dxva2.dll")] private static extern bool SetVCPFeature(IntPtr display, byte code, uint newValue);
}
