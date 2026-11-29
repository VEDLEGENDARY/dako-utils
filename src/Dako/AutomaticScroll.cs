using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using Rectangle = System.Drawing.Rectangle;

namespace Dako;

internal enum ScrollAdvance { Moved, End, Unavailable }

internal static class AutomaticScroll
{
    internal static ScrollAdvance Advance(IntPtr window, Rectangle area, Func<bool> targetStillActive, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var hit = AutomationElement.FromPoint(new Point(area.Left + area.Width / 2d, area.Top + area.Height / 2d));
        var root = AutomationElement.FromHandle(window);
        ScrollPattern? scroll = null;
        var rooted = false;
        double viewportHeight = 0;
        for (var candidate = hit; candidate is not null; candidate = TreeWalker.RawViewWalker.GetParent(candidate))
        {
            if (scroll is null && candidate.TryGetCurrentPattern(ScrollPattern.Pattern, out var value) &&
                value is ScrollPattern pattern && pattern.Current.VerticallyScrollable)
            {
                scroll = pattern;
                viewportHeight = candidate.Current.BoundingRectangle.Height;
            }
            if (Automation.Compare(candidate, root))
            {
                rooted = true;
                break;
            }
            if (Automation.Compare(candidate, AutomationElement.RootElement))
                return ScrollAdvance.Unavailable;
        }

        if (!rooted || scroll is null || !double.IsFinite(viewportHeight) || viewportHeight <= 0)
            return ScrollAdvance.Unavailable;
        var state = scroll.Current;
        if (state.VerticalScrollPercent >= 99.99)
            return ScrollAdvance.End;
        if (state.VerticalScrollPercent < 0 || state.VerticalViewSize is <= 0 or >= 100)
            return ScrollAdvance.Unavailable;
        var selectedFraction = Math.Min(1, area.Height / viewportHeight);
        var increment = 48 * selectedFraction * state.VerticalViewSize / (100 - state.VerticalViewSize);
        var position = Math.Min(100, state.VerticalScrollPercent + increment);
        cancellation.ThrowIfCancellationRequested();
        if (!targetStillActive())
            return ScrollAdvance.Unavailable;

        scroll.SetScrollPercent(ScrollPattern.NoScroll, position);
        return ScrollAdvance.Moved;
    }
}
