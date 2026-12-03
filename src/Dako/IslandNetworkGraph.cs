using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Dako;

internal sealed class IslandNetworkGraph : FrameworkElement
{
    private double?[] download = [], upload = [];
    private double ceiling = 1;
    private string label = "";
    private bool showScale = true;
    private readonly Trace downloadTrace = new(.16);
    private readonly Trace uploadTrace = new(.08);
    private Pen? guide, topGuide;
    internal string PrimaryInk { get; init; } = "Accent";
    internal string SecondaryInk { get; init; } = "Status.Success";
    internal IslandNetworkGraph() { Height = 38; IsHitTestVisible = false; }
    internal void Set(double?[] download, double?[] upload, Func<double, string> format,
        NetworkSpeedUnit unit = NetworkSpeedUnit.Bytes, bool showScale = true, double? maxValue = null)
    {
        this.download = download;
        this.upload = upload;
        this.showScale = showScale;
        double peak = Math.Max(1, download.Concat(upload).Where(value => value is { } number && double.IsFinite(number))
            .Select(value => value!.Value).DefaultIfEmpty(1).Max());
        ceiling = maxValue ?? NetworkFormat.Ceiling(peak, unit);
        label = format(ceiling);
        Visibility = HasTrace(download) || HasTrace(upload) ? Visibility.Visible : Visibility.Collapsed;
        InvalidateVisual();
    }

    private static bool HasTrace(double?[] samples)
    {
        for (int index = 1; index < samples.Length; index++)
            if (samples[index - 1] is double previous && double.IsFinite(previous) &&
                samples[index] is double current && double.IsFinite(current))
                return true;
        return false;
    }

    protected override void OnRender(DrawingContext context)
    {
        double baseline = Math.Max(.5, ActualHeight - .5);
        var guideInk = ThemeInk.Brush("Island.Wash.Guide");
        if (guide?.Brush != guideInk)
        {
            guide = new Pen(guideInk, 1);
            topGuide = new Pen(guideInk, 1) { DashStyle = new DashStyle([2, 3], 0) };
        }
        context.DrawLine(guide, new Point(0, baseline), new Point(ActualWidth, baseline));
        Draw(download, downloadTrace, ThemeInk.Brush(PrimaryInk));
        Draw(upload, uploadTrace, ThemeInk.Brush(SecondaryInk));
        if (!showScale) return;
        context.DrawLine(topGuide, new Point(0, .5), new Point(ActualWidth, .5));
        var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontFamilyName), 9,
            Dako.ThemeInk.Brush("Island.LabelSecondary"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawRoundedRectangle(Dako.ThemeInk.Brush("Glass.PlateSolid"), null, new Rect(0, -text.Height / 2, text.Width + 6, text.Height), 3, 3);
        context.DrawText(text, new Point(3, -text.Height / 2));

        void Draw(double?[] values, Trace trace, Brush ink)
        {
            if (values.Length < 2) return;
            using (var stroke = trace.Line.Open())
            using (var area = trace.Area.Open())
            {
                bool started = false;
                double lastX = 0;
                for (int index = 0; index < values.Length; index++)
                {
                    if (values[index] is not { } value || !double.IsFinite(value))
                    {
                        if (started) area.LineTo(new Point(lastX, baseline), true, false);
                        started = false;
                        continue;
                    }
                    double x = ActualWidth * index / (values.Length - 1);
                    var point = new Point(x, baseline - Math.Clamp(value / ceiling, 0, 1) * Math.Max(1, baseline - .5));
                    if (!started)
                    {
                        stroke.BeginFigure(point, false, false);
                        area.BeginFigure(new Point(x, baseline), true, true);
                        started = true;
                    }
                    else stroke.LineTo(point, true, false);
                    area.LineTo(point, true, false);
                    lastX = x;
                }
                if (started) area.LineTo(new Point(lastX, baseline), true, false);
            }
            trace.Draw(context, ink);
        }
    }

    private sealed class Trace(double fillOpacity)
    {
        internal readonly StreamGeometry Line = new();
        internal readonly StreamGeometry Area = new();
        private Pen? pen;
        private LinearGradientBrush? gradient;

        internal void Draw(DrawingContext context, Brush ink)
        {
            if (pen?.Brush != ink)
            {
                pen = new Pen(ink, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                if (ink is SolidColorBrush solid)
                {
                    var color = solid.Color;
                    color.A = (byte)(color.A * fillOpacity);
                    gradient = new LinearGradientBrush(color, Colors.Transparent, 90);
                    gradient.Freeze();
                }
                else gradient = null;
            }
            context.DrawGeometry(gradient, null, Area);
            context.DrawGeometry(null, pen, Line);
        }
    }

    private const string FontFamilyName = "Segoe UI";
}
