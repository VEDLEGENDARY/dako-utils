using System;
using System.Windows.Media;
using Dako.Core;

namespace Dako.Motion;

internal static class MotionClock
{
    // WPF raises Rendering on the subscribing dispatcher.
    [ThreadStatic] private static FrameClock? clock;
    internal static FrameClock Current => clock ??= Create();
    [ThreadStatic] private static bool deterministic;
    internal static bool IsDeterministic => deterministic;

    internal static IDisposable UseDeterministicClock(FrameClock replacement)
    {
        var original = clock;
        bool previous = deterministic;
        clock = replacement;
        deterministic = true;
        return new Restore(() => { clock = original; deterministic = previous; });
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private static FrameClock Create()
    {
        Action<TimeSpan>? callback = null;
        EventHandler render = (_, args) => callback?.Invoke(((RenderingEventArgs)args).RenderingTime);
        return new FrameClock(
            tick => { callback = tick; CompositionTarget.Rendering += render; },
            _ => { CompositionTarget.Rendering -= render; callback = null; });
    }
}
