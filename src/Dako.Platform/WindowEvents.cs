using System;
using System.Runtime.InteropServices;

namespace Dako;

internal sealed class WindowEvents : IDisposable
{
    private readonly Callback callback;
    private IntPtr hook;

    internal WindowEvents(uint first, uint last, Action<uint, IntPtr> notify, bool windowObjectsOnly = true,
        Action<Exception>? reportError = null, uint processId = 0, bool skipOwnProcess = true)
    {
        callback = (_, type, window, objectId, childId, _, _) =>
        {
            if (!windowObjectsOnly || window != IntPtr.Zero && objectId == 0 && childId == 0)
            {
                try { notify(type, window); }
                catch (Exception error) { reportError?.Invoke(error); }
            }
        };
        hook = SetWinEventHook(first, last, IntPtr.Zero, callback, processId, 0, skipOwnProcess ? 2u : 0u);
        if (hook == IntPtr.Zero)
            throw new InvalidOperationException("Windows did not install the window event hook.");
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero)
            UnhookWinEvent(hook);
        hook = IntPtr.Zero;
        GC.KeepAlive(callback);
    }

    private delegate void Callback(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, Callback callback,
        uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
