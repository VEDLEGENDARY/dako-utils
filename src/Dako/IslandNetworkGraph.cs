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
    internal Color PrimaryColor { get; init; } = Color.FromRgb(10, 132, 255);
    internal Color SecondaryColor { get; init; } = Color.FromRgb(50, 215, 75);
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
        context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(43, 255, 255, 255)), 1), new Point(0, baseline), new Point(ActualWidth, baseline));
        Draw(download, PrimaryColor, .16);
        Draw(upload, SecondaryColor, .08);
        if (!showScale) return;
        var scale = new Pen(new SolidColorBrush(Color.FromArgb(61, 255, 255, 255)), 1) { DashStyle = new DashStyle([2, 3], 0) };
        context.DrawLine(scale, new Point(0, .5), new Point(ActualWidth, .5));
        var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontFamilyName), 9,
            new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(230, 35, 35, 35)), null, new Rect(0, -text.Height / 2, text.Width + 6, text.Height), 3, 3);
        context.DrawText(text, new Point(3, -text.Height / 2));

        void Draw(double?[] values, Color color, double fillOpacity)
        {
            if (values.Length < 2) return;
            var line = new StreamGeometry();
            var fill = new StreamGeometry();
            using (var stroke = line.Open())
            using (var area = fill.Open())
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
            context.DrawGeometry(new LinearGradientBrush(Color.FromArgb((byte)(255 * fillOpacity), color.R, color.G, color.B), Colors.Transparent, 90), null, fill);
            context.DrawGeometry(null, new Pen(new SolidColorBrush(color), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, line);
        }
    }

    private const string FontFamilyName = "Segoe UI";
}
