using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako.MenuPanel;

internal sealed class TrayMonitorOverview : UniformGrid
{
    private readonly Tile[] tiles;

    internal TrayMonitorOverview(Action<IslandMetricKind> select)
    {
        Columns = 2;
        tiles =
        [
            new(IslandMetricKind.Cpu, sample => (sample.Cpu, null), select),
            new(IslandMetricKind.Gpu, sample => (sample.Gpu, null), select),
            new(IslandMetricKind.Memory, sample => (sample.TotalMemory > 0 ? 100d * sample.UsedMemory / sample.TotalMemory : null, null), select),
            new(IslandMetricKind.Network, sample => (sample.Receive, sample.Send), select),
            new(IslandMetricKind.Disk, sample => (sample.DiskCapacity > 0 ? 100d * (sample.DiskCapacity - sample.DiskUsed) / sample.DiskCapacity : null, null), select),
            new(IslandMetricKind.Power, sample => (sample.Battery?.RateMilliwatts is { } value ? Math.Abs((double)value) / 1000d : null, null), select)
        ];
        foreach (var tile in tiles) Children.Add(tile);
    }

    internal void Render(SystemReading value, IEnumerable<SystemReading> history, NetworkSpeedUnit unit)
    {
        foreach (var tile in tiles)
            tile.Render(value, history, unit);
    }

    private sealed class Tile : Button
    {
        private readonly Func<SystemReading, (double? Primary, double? Secondary)> read;
        private readonly IslandMetricKind kind;
        private readonly string title;
        private readonly TextBlock value = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Path primary = new() { StrokeThickness = 2.4 };
        private readonly Path secondary = new() { StrokeThickness = 2.4, Opacity = .55 };

        internal Tile(IslandMetricKind kind, Func<SystemReading, (double?, double?)> read, Action<IslandMetricKind> select)
        {
            this.kind = kind;
            this.read = read;
            title = IslandSystemView.Title(kind);
            Style = OverlayHost.ShellStyle("ShellButton");
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Padding = new Thickness(9, 6, 9, 6);
            Margin = new Thickness(2);
            value.SetResourceReference(TextBlock.ForegroundProperty, "Label.Primary");
            primary.SetResourceReference(Shape.StrokeProperty, "Accent");
            secondary.SetResourceReference(Shape.StrokeProperty, "Accent");
            var body = new StackPanel();
            var label = new TextBlock { Text = title, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
            body.Children.Add(label);
            body.Children.Add(value);
            var plot = new Canvas { Width = 300, Height = 38, ClipToBounds = true };
            plot.Children.Add(secondary);
            plot.Children.Add(primary);
            body.Children.Add(new Viewbox { Height = 23, Stretch = Stretch.Fill, Child = plot, IsHitTestVisible = false });
            Content = body;
            ToolTip = title;
            Click += (_, _) => select(kind);
        }

        internal void Render(SystemReading current, IEnumerable<SystemReading> history, NetworkSpeedUnit unit)
        {
            var reading = read(current);
            var series = history.Select(read).ToArray();
            double peak = kind switch
            {
                IslandMetricKind.Network => NetworkFormat.Ceiling(series.Select(pair => Math.Max(pair.Primary ?? 0, pair.Secondary ?? 0)).DefaultIfEmpty().Max(), unit),
                IslandMetricKind.Power => Math.Max(1, series.Select(pair => pair.Primary ?? 0).DefaultIfEmpty().Max()),
                _ => 100
            };
            primary.Data = MonitorGraph.BuildGeometry(series.Select(pair => pair.Primary), peak);
            if (kind == IslandMetricKind.Network)
                secondary.Data = MonitorGraph.BuildGeometry(series.Select(pair => pair.Secondary), peak);

            string formatted = kind switch
            {
                IslandMetricKind.Network when reading.Primary is { } speed => "↓ " + NetworkFormat.Rate(speed, unit),
                IslandMetricKind.Power when reading.Primary is { } watts => $"{watts:N1} W",
                _ when reading.Primary is { } percent && double.IsFinite(percent) => $"{percent:N0}%",
                _ => "—"
            };
            value.Text = formatted;
            AutomationProperties.SetName(this, $"{title} {formatted}");
        }
    }
}
