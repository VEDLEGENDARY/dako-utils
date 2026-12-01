using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Dako;

internal sealed class InputHookService : IDisposable
{
    private readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    private readonly Func<int, Hook, IntPtr> install;
    private readonly Action<IntPtr> uninstall;
    private readonly Hook callNext;
    private Dispatcher? worker;
    private readonly System.Collections.Generic.List<Subscription> subscriptions = [];
    private Func<InputEvent, bool>[] keyboardFilters = [];
    private MouseFilter[] mouseFilters = [];
    private Thread? thread;
    private IntPtr keyboard;
    private IntPtr mouse;
    private Hook? keyboardCallback;
    private Hook? mouseCallback;

    internal InputHookService() : this(Install, handle => _ = UnhookWindowsHookEx(handle),
        (code, message, data) => CallNextHookEx(IntPtr.Zero, code, message, data)) { }

    internal InputHookService(Func<int, Hook, IntPtr> install, Action<IntPtr> uninstall, Hook callNext)
    {
        this.install = install;
        this.uninstall = uninstall;
        this.callNext = callNext;
    }

    internal readonly record struct InputEvent(int Message, int Code, int Flags, uint ScanCode = 0);

    internal IDisposable Subscribe(Func<InputEvent, bool>? keyboardFilter, Func<InputEvent, bool>? mouseFilter = null,
        bool priority = false, bool mouseMoves = true)
    {
        ui.VerifyAccess();
        if (keyboardFilter is null && mouseFilter is null)
            return EmptySubscription.Instance;

        var subscription = new Subscription(this, keyboardFilter, mouseFilter, mouseMoves);
        if (priority)
            subscriptions.Insert(0, subscription);
        else
            subscriptions.Add(subscription);
        PublishFilters();
        try
        {
            if (thread is null)
                Start();
            ConfigureHooks();
            return subscription;
        }
        catch
        {
            Remove(subscription);
            throw;
        }
    }

    private void PublishFilters()
    {
        Volatile.Write(ref keyboardFilters, subscriptions.Where(item => item.Keyboard is not null)
            .Select(item => item.Keyboard!).ToArray());
        Volatile.Write(ref mouseFilters, subscriptions.Where(item => item.Mouse is not null)
            .Select(item => new MouseFilter(item.Mouse!, item.MouseMoves)).ToArray());
    }

    internal void OnHookThread(Action action)
    {
        ui.VerifyAccess();
        if (worker is { HasShutdownStarted: false } dispatcher)
            dispatcher.Invoke(action);
    }

    private bool FilterKeyboard(InputEvent input)
    {
        foreach (var filter in Volatile.Read(ref keyboardFilters))
            if (filter(input))
                return true;
        return false;
    }

    private bool FilterMouse(InputEvent input)
    {
        foreach (var filter in Volatile.Read(ref mouseFilters))
            if ((input.Message != 0x0200 || filter.Moves) && filter.Action(input))
                return true;
        return false;
    }

    private void Remove(Subscription subscription)
    {
        ui.VerifyAccess();
        if (!subscriptions.Remove(subscription))
            return;
        PublishFilters();
        if (subscriptions.Count == 0)
            Stop();
        else
            ConfigureHooks();
    }

    private sealed class EmptySubscription : IDisposable
    {
        internal static readonly EmptySubscription Instance = new();
        public void Dispose() { }
    }

    private sealed record MouseFilter(Func<InputEvent, bool> Action, bool Moves);

    private sealed class Subscription(InputHookService owner, Func<InputEvent, bool>? keyboard,
        Func<InputEvent, bool>? mouse, bool mouseMoves) : IDisposable
    {
        internal Func<InputEvent, bool>? Keyboard { get; } = keyboard;
        internal Func<InputEvent, bool>? Mouse { get; } = mouse;
        internal bool MouseMoves { get; } = mouseMoves;
        public void Dispose() => owner.Remove(this);
    }

    private void ConfigureHooks()
    {
        var keysNeeded = keyboardFilters.Length > 0;
        var mouseNeeded = mouseFilters.Length > 0;
        worker?.Invoke(() =>
        {
            if (keysNeeded && keyboard == IntPtr.Zero)
                keyboard = install(13, keyboardCallback!);
            if (mouseNeeded && mouse == IntPtr.Zero)
                mouse = install(14, mouseCallback!);
            if (!keysNeeded)
                Uninstall(ref keyboard);
            if (!mouseNeeded)
                Uninstall(ref mouse);
        });
    }

    private void Uninstall(ref IntPtr hook)
    {
        if (hook == IntPtr.Zero)
            return;
        uninstall(hook);
        hook = IntPtr.Zero;
    }

    private void Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            try
            {
                keyboardCallback = (code, message, data) => Dispatch(
                    code, message, data, 0, 8, FilterKeyboard, scanOffset: 4);
                mouseCallback = (code, message, data) => Dispatch(
                    code, message, data, 8, 12, FilterMouse);
                ready.SetResult(dispatcher);
                Dispatcher.Run();
            }
            catch (Exception error)
            {
                ready.TrySetException(error);
            }
            finally
            {
                Uninstall(ref mouse);
                Uninstall(ref keyboard);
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

    private IntPtr Dispatch(int code, IntPtr message, IntPtr data, int valueOffset, int flagsOffset,
        Func<InputEvent, bool> filter, int scanOffset = -1)
    {
        if (code == 0)
        {
            try
            {
                if (filter(new(message.ToInt32(), Marshal.ReadInt32(data, valueOffset),
                    Marshal.ReadInt32(data, flagsOffset), scanOffset < 0 ? 0 : unchecked((uint)Marshal.ReadInt32(data, scanOffset)))))
                    return new IntPtr(1);
            }
            catch (Exception) { }
        }

        return callNext(code, message, data);
    }

    public void Dispose()
    {
        ui.VerifyAccess();
        subscriptions.Clear();
        PublishFilters();
        Stop();
    }

    private void Stop()
    {
        worker?.BeginInvokeShutdown(DispatcherPriority.Send);
        thread?.Join();
        thread = null;
        worker = null;
    }

    internal delegate IntPtr Hook(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int type, Hook callback, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
