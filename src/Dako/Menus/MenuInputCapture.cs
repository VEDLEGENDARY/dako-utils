using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace Dako.Menus;

internal readonly record struct MenuKeystroke(int Code, char Character, bool Alt, bool Shift)
{
    internal bool Repeats => Code is not (0x0D or 0x1B or 0x20) && !Alt;
}

internal sealed class MenuInputCapture : IDisposable
{
    private static readonly object heldGate = new();
    private static readonly Dictionary<int, Press> held = [];
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly InputHookService? owned;
    private readonly IDisposable subscription;
    private readonly Func<InputHookService.InputEvent, MenuKeystroke?> classify;
    private readonly Action<MenuKeystroke> navigate;
    private readonly Action<MenuInputCapture> released;
    private bool active = true;
    private bool disposed;
    private int heldCount;

    private sealed record Press(MenuInputCapture Capture, MenuKeystroke Key);

    internal MenuInputCapture(InputHookService? input,
        Func<InputHookService.InputEvent, MenuKeystroke?> classify,
        Action<MenuKeystroke> navigate, Func<InputHookService.InputEvent, bool> mouse,
        Action<MenuInputCapture> released)
    {
        this.classify = classify;
        this.navigate = navigate;
        this.released = released;
        if (input is null) input = owned = new InputHookService();
        subscription = input.Subscribe(Filter, key => Volatile.Read(ref active) && mouse(key), priority: true);
    }

    private bool Filter(InputHookService.InputEvent input)
    {
        const int extended = 0x01;
        const int injected = 0x10;
        const int releasedFlag = 0x80;
        if ((input.Flags & injected) != 0) return false;
        int identity = input.Code | ((input.Flags & extended) << 8);
        bool up = (input.Flags & releasedFlag) != 0;
        Press? existing;
        bool finish = false;
        lock (heldGate)
        {
            if (held.TryGetValue(identity, out existing) && up)
            {
                held.Remove(identity);
                existing.Capture.heldCount--;
                finish = !existing.Capture.active && existing.Capture.heldCount == 0;
            }
        }
        if (existing is not null)
        {
            if (finish)
                existing.Capture.dispatcher.BeginInvoke((Action)existing.Capture.ReleaseIfIdle, DispatcherPriority.Input);
            else if (!up && existing.Key.Repeats && Volatile.Read(ref existing.Capture.active) &&
                existing.Capture.classify(input) == existing.Key)
                existing.Capture.navigate(existing.Key);
            return true;
        }

        // At this point the OS state is from before this event. Leave repeats of an already-passed key paired.
        if (up || !Volatile.Read(ref active) || InputInjection.Held(input.Code) || classify(input) is not { } key)
            return false;
        lock (heldGate)
        {
            if (!active) return false;
            if (!held.TryAdd(identity, new Press(this, key))) return true;
            heldCount++;
        }
        navigate(key);
        return true;
    }

    internal void Close()
    {
        lock (heldGate)
            Volatile.Write(ref active, false);
        ReleaseIfIdle();
    }

    private void ReleaseIfIdle()
    {
        lock (heldGate)
            if (active || heldCount != 0) return;
        Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lock (heldGate)
        {
            Volatile.Write(ref active, false);
            if (heldCount > 0)
            {
                foreach (int key in held.Where(pair => pair.Value.Capture == this).Select(pair => pair.Key).ToArray())
                    held.Remove(key);
                heldCount = 0;
            }
        }
        subscription.Dispose();
        owned?.Dispose();
        released(this);
    }
}
