namespace Dako;

internal static class GraphTrace
{
    internal static void Write(ReadOnlySpan<double?> samples, double ceiling, Rect plot, double baseline,
        StreamGeometry? line, StreamGeometry? fill, bool markIsolated = false)
    {
        using var stroke = line?.Open();
        using var area = fill?.Open();
        int points = 0;
        Point previous = default;
        double spacing = plot.Width / Math.Max(1, samples.Length - 1);
        for (int index = 0; index < samples.Length; index++)
        {
            if (samples[index] is not { } value || !double.IsFinite(value))
            {
                Finish();
                continue;
            }
            double x = plot.Left + spacing * index;
            var point = new Point(x, plot.Bottom - Math.Clamp(value / ceiling, 0, 1) * plot.Height);
            if (points == 0)
            {
                stroke?.BeginFigure(point, false, false);
                area?.BeginFigure(new Point(x, baseline), true, true);
            }
            else stroke?.LineTo(point, true, false);
            area?.LineTo(point, true, false);
            previous = point;
            points++;
        }
        Finish();

        void Finish()
        {
            if (points == 1 && markIsolated)
            {
                var end = new Point(previous.X > 1 ? previous.X - 1 : previous.X + 1, previous.Y);
                stroke?.LineTo(end, true, false);
                area?.LineTo(end, true, false);
            }
            if (points > 0) area?.LineTo(new Point(previous.X, baseline), true, false);
            points = 0;
        }
    }
}
