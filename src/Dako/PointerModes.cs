using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed class PointerModes : IDisposable
{
    private static readonly int[] DisabledMouse = [0, 0, 0];
    private int[]? originalMouse;
    private bool? originalTracking;
    private (int Original, int Applied)? delay;
    private (int Original, int Applied)? raise;

    internal void Apply(bool linearPointer, bool focusFollowsMouse, int? delayMilliseconds = null, bool? raiseWindow = null)
    {
        ApplyAcceleration(linearPointer);
        ApplyTracking(focusFollowsMouse);
        UpdateTrackingValue(0x2002, 0x2003, focusFollowsMouse ? delayMilliseconds : null, ref delay);
        UpdateTrackingValue(0x100C, 0x100D, focusFollowsMouse && raiseWindow is { } enabled ? enabled ? 1 : 0 : null, ref raise);
    }

    private void ApplyAcceleration(bool linearPointer)
    {
        if (linearPointer && originalMouse is null)
        {
            var original = ReadMouse();
            WriteMouse(DisabledMouse);
            originalMouse = original;
        }
        else if (!linearPointer && originalMouse is not null)
        {
            if (ReadMouse().SequenceEqual(DisabledMouse))
                WriteMouse(originalMouse);
            originalMouse = null;
        }
    }

    private void ApplyTracking(bool focusFollowsMouse)
    {
        if (focusFollowsMouse && originalTracking is null)
        {
            var original = ReadTracking();
            WriteTracking(true);
            originalTracking = original;
        }
        else if (!focusFollowsMouse && originalTracking is { } restore)
        {
            if (ReadTracking())
                WriteTracking(restore);
            originalTracking = null;
        }

    }

    private static void UpdateTrackingValue(uint read, uint write, int? requested, ref (int Original, int Applied)? owned)
    {
        if (requested is null && owned is null)
            return;
        Ensure(GetTracking(read, 0, out var actual, 0));
        if (requested is { } desired)
        {
            var baseline = owned is { } prior && prior.Applied == actual ? prior.Original : actual;
            if (desired != actual)
                Ensure(SetTracking(write, 0, new IntPtr(desired), 2));
            owned = (baseline, desired);
        }
        else
        {
            if (owned is { } prior && actual == prior.Applied && actual != prior.Original)
                Ensure(SetTracking(write, 0, new IntPtr(prior.Original), 2));
            owned = null;
        }
    }

    private static int[] ReadMouse()
    {
        var values = new int[3];
        Ensure(MouseInfo(3, 0, values, 0));
        return values;
    }

    private static void WriteMouse(int[] values) => Ensure(MouseInfo(4, 0, values, 2));

    private static bool ReadTracking()
    {
        Ensure(GetTracking(0x1000, 0, out var value, 0));
        return value != 0;
    }

    private static void WriteTracking(bool enabled) =>
        Ensure(SetTracking(0x1001, 0, enabled ? new IntPtr(1) : IntPtr.Zero, 2));

    private static void Ensure(bool success)
    {
        if (!success)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        Restore(() => ApplyAcceleration(false));
        Restore(() => ApplyTracking(false));
        Restore(() => UpdateTrackingValue(0x2002, 0x2003, null, ref delay));
        Restore(() => UpdateTrackingValue(0x100C, 0x100D, null, ref raise));

        static void Restore(Action action)
        {
            try { action(); }
            catch (Win32Exception error) { SettingsStore.Log(error); }
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool MouseInfo(uint action, uint parameter, [In, Out] int[] values, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool GetTracking(uint action, uint parameter, out int value, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SetTracking(uint action, uint parameter, IntPtr value, uint flags);
}
