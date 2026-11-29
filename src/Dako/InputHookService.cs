using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dako;

internal sealed class InputHookService : IDisposable
{
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private Dispatcher? worker;
    private readonly System.Collections.Generic.List<Subscription> subscriptions = [];
    private Subscription[] filters = [];
    private Thread? thread;
    private IntPtr keyboard;
    private IntPtr mouse;
    private Hook? keyboardCallback;
    private Hook? mouseCallback;

    internal readonly record struct InputEvent(int Message, int Code, int Flags);

    internal IDisposable Subscribe(Func<InputEvent, bool>? keyboardFilter, Func<InputEvent, bool>? mouseFilter = null, bool priority = false)
    {
        ui.VerifyAccess();
        var subscription = new Subscription(this, keyboardFilter, mouseFilter);
        if (priority)
            subscriptions.Insert(0, subscription);
        else
            subscriptions.Add(subscription);
        Volatile.Write(ref filters, subscriptions.ToArray());
        try
        {
            if (thread is null)
                Start(input => Filter(input, true), input => Filter(input, false));
            return subscription;
        }
        catch
        {
            Remove(subscription);
            throw;
        }
    }

    internal void OnHookThread(Action action)
    {
        ui.VerifyAccess();
        if (worker is { HasShutdownStarted: false } dispatcher)
            dispatcher.Invoke(action);
    }

    private bool Filter(InputEvent input, bool isKeyboard)
    {
        foreach (var subscription in Volatile.Read(ref filters))
            if ((isKeyboard ? subscription.Keyboard : subscription.Mouse)?.Invoke(input) == true)
                return true;
        return false;
    }

    private void Remove(Subscription subscription)
    {
        ui.VerifyAccess();
        subscriptions.Remove(subscription);
        Volatile.Write(ref filters, subscriptions.ToArray());
        if (subscriptions.Count == 0)
            Stop();
    }

    private sealed class Subscription(InputHookService owner, Func<InputEvent, bool>? keyboard,
        Func<InputEvent, bool>? mouse) : IDisposable
    {
        internal Func<InputEvent, bool>? Keyboard { get; } = keyboard;
        internal Func<InputEvent, bool>? Mouse { get; } = mouse;
        public void Dispose() => owner.Remove(this);
    }

    private void Start(Func<InputEvent, bool> keyboardFilter, Func<InputEvent, bool> mouseFilter)
    {
        ui.VerifyAccess();
        if (thread is not null)
            throw new InvalidOperationException("Input hooks are already running.");

        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            try
            {
                keyboardCallback = (code, message, data) => Dispatch(
                    code, message, data, 0, 8, keyboardFilter);
                mouseCallback = (code, message, data) => Dispatch(
                    code, message, data, 8, 12, mouseFilter);
                keyboard = Install(13, keyboardCallback);
                mouse = Install(14, mouseCallback);
                ready.SetResult(dispatcher);
                Dispatcher.Run();
            }
            catch (Exception error)
            {
                ready.TrySetException(error);
            }
            finally
            {
                if (mouse != IntPtr.Zero)
                    UnhookWindowsHookEx(mouse);
                if (keyboard != IntPtr.Zero)
                    UnhookWindowsHookEx(keyboard);
                mouse = keyboard = IntPtr.Zero;
                mouseCallback = keyboardCallback = null;
            }
        }) { IsBackground = true, Name = Program.AppName + " Input" };

        thread.Start();
        try { worker = ready.Task.GetAwaiter().GetResult(); }
        catch
        {
            thread.Join();
            thread = null;
            throw;
        }
    }

    private static IntPtr Install(int type, Hook callback)
    {
        var handle = SetWindowsHookEx(type, callback, GetModuleHandle(null), 0);
        return handle != IntPtr.Zero ? handle : throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static IntPtr Dispatch(int code, IntPtr message, IntPtr data, int valueOffset, int flagsOffset,
        Func<InputEvent, bool> filter)
    {
        if (code == 0)
        {
            try
            {
                if (filter(new(message.ToInt32(), Marshal.ReadInt32(data, valueOffset),
                    Marshal.ReadInt32(data, flagsOffset))))
                    return new IntPtr(1);
            }
            catch (Exception) { }
        }

        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    public void Dispose()
    {
        ui.VerifyAccess();
        subscriptions.Clear();
        Volatile.Write(ref filters, []);
        Stop();
    }

    private void Stop()
    {
        worker?.BeginInvokeShutdown(DispatcherPriority.Send);
        thread?.Join();
        thread = null;
        worker = null;
    }

    private delegate IntPtr Hook(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int type, Hook callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
