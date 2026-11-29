using System;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed class VirtualDesktopService : IDisposable
{
    private readonly IDesktopManager manager;

    private VirtualDesktopService(IDesktopManager manager) => this.manager = manager;

    internal static VirtualDesktopService? TryOpen()
    {
        try { return new((IDesktopManager)new DesktopManager()); }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    internal bool IsCurrentOrUnknown(IntPtr window)
    {
        try { return manager.IsWindowOnCurrentVirtualDesktop(window, out var current) < 0 || current; }
        catch (COMException) { return true; }
    }

    public void Dispose() => Marshal.ReleaseComObject(manager);

    [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
    private class DesktopManager;

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(IntPtr window, [MarshalAs(UnmanagedType.Bool)] out bool current);
    }
}
