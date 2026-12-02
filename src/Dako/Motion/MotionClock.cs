using System;
using System.Windows.Media;
using Dako.Core;

namespace Dako.Motion;

internal static class MotionClock
{
    // WPF raises Rendering on the subscribing dispatcher.
    [ThreadStatic] private static FrameClock? clock;
    internal static FrameClock Current => clock ??= Create();

    private static FrameClock Create()
    {
        Action<TimeSpan>? callback = null;
        EventHandler render = (_, args) => callback?.Invoke(((RenderingEventArgs)args).RenderingTime);
        return new FrameClock(
            tick => { callback = tick; CompositionTarget.Rendering += render; },
            _ => { CompositionTarget.Rendering -= render; callback = null; });
    }
}
