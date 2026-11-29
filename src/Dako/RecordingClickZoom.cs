using System;
using System.Collections.Generic;
using System.Drawing;

namespace Dako;

internal sealed class RecordingClickZoom(Rectangle area)
{
    private const int DurationMilliseconds = 1200;
    private readonly List<(long Time, Point Point)> clicks = [];

    internal void Add(long time, Point point)
    {
        if (!area.Contains(point) || time < 0)
            return;
        lock (clicks)
        {
            if (clicks.Count < 48 && (clicks.Count == 0 || time - clicks[^1].Time >= DurationMilliseconds))
                clicks.Add((time, point));
        }
    }

    internal string? Filter()
    {
        (long Time, Point Point)[] frames;
        lock (clicks)
            frames = clicks.ToArray();
        if (frames.Length == 0)
            return null;

        var width = area.Width + area.Width % 2;
        var height = area.Height + area.Height % 2;
        var pulses = new List<string>();
        var horizontal = new List<string>();
        var vertical = new List<string>();
        foreach (var (time, point) in frames)
        {
            var start = time / 1000d;
            var end = start + DurationMilliseconds / 1000d;
            var interval = FormattableString.Invariant($"gte(it,{start:0.000})*lt(it,{end:0.000})");
            pulses.Add(FormattableString.Invariant($"clip(min((it-{start:0.000})/0.2,({end:0.000}-it)/0.25),0,1)"));
            horizontal.Add(FormattableString.Invariant($"{(point.X - area.Left) / (double)width:0.000000}*{interval}"));
            vertical.Add(FormattableString.Invariant($"{(point.Y - area.Top) / (double)height:0.000000}*{interval}"));
        }
        var zoom = $"1+0.45*({string.Join('+', pulses)})";
        var x = $"iw*({string.Join('+', horizontal)})-iw/zoom/2";
        var y = $"ih*({string.Join('+', vertical)})-ih/zoom/2";
        return FormattableString.Invariant($"fps=30,zoompan=z='{zoom}':x='{x}':y='{y}':d=1:fps=30:s={width}x{height}");
    }
}
