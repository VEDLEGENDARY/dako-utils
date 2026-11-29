using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandMetricDetailView : StackPanel
{
    private readonly IslandMetricKind kind;
    private readonly Func<AppSettings> read;
    private readonly TextBlock value = Label("…", 28);
    private readonly TextBlock detail = Label("", 10.5);
    private readonly StackPanel rows = new();
    private readonly StackPanel processes = new();
    private (string Label, string Value)[] lastRows = [];
    private ProcessReading[] lastProcesses = [];
    private readonly IslandNetworkGraph graph;
    internal IslandMetricDetailView(IslandMetricKind kind, Func<AppSettings> read)
    {
        this.kind = kind;
        this.read = read;
        var accent = kind switch
        {
            IslandMetricKind.Gpu => Color.FromRgb(90, 200, 245),
            IslandMetricKind.Memory => Color.FromRgb(102, 212, 207),
            IslandMetricKind.Disk => Color.FromRgb(255, 214, 10),
            IslandMetricKind.Battery => Color.FromRgb(50, 215, 75),
            IslandMetricKind.Power => Color.FromRgb(255, 159, 10),
            _ => Color.FromRgb(10, 132, 255)
        };
        graph = new IslandNetworkGraph
        {
            Margin = new Thickness(0, 9, 0, 0),
            PrimaryColor = accent,
            SecondaryColor = Color.FromRgb(255, 55, 95)
        };
        var summary = new StackPanel();
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = IslandControlTile.Icon(IslandSystemView.Symbol(kind), new SolidColorBrush(accent));
        icon.Width = icon.Height = 18; icon.Margin = new Thickness(0, 8, 8, 0); icon.VerticalAlignment = VerticalAlignment.Top;
        heading.Children.Add(icon);
        var labels = new StackPanel();
        value.FontWeight = FontWeights.SemiBold; Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        labels.Children.Add(value); detail.Opacity = .6; detail.Margin = new Thickness(0, 1, 0, 0); labels.Children.Add(detail);
        heading.Children.Add(labels); summary.Children.Add(heading); summary.Children.Add(graph);
        Children.Add(Card(summary)); Children.Add(Card(rows));
        if (kind == IslandMetricKind.Cpu) Children.Add(Card(processes));
    }

    internal void Render(SystemReading reading, IEnumerable<SystemReading> history)
    {
        var current = IslandSystemView.Readings(reading, read().NetworkSpeedUnit).FirstOrDefault(item => item.Kind == kind);
        value.Text = current?.Value ?? "—";
        if (kind == IslandMetricKind.Disk && reading.DiskCapacity > 0 && reading.DiskUsed >= 0 && reading.DiskUsed <= reading.DiskCapacity)
            value.Text = Math.Round(reading.DiskUsed * 100d / reading.DiskCapacity, MidpointRounding.AwayFromZero).ToString("F0") + "%";
        detail.Text = IslandSystemView.Title(kind);
        if (kind == IslandMetricKind.Memory && reading.TotalMemory > 0)
            detail.Text = $"{NetworkFormat.Bytes(reading.UsedMemory)} / {NetworkFormat.Bytes(reading.TotalMemory)}";
        else if (kind == IslandMetricKind.Disk && reading.DiskCapacity > 0 && reading.DiskUsed >= 0 && reading.DiskUsed <= reading.DiskCapacity)
            detail.Text = IslandSystemView.DiskBytes(reading.DiskCapacity - reading.DiskUsed) + " " + Text("SystemDiskAvailable").ToLower(System.Globalization.CultureInfo.CurrentUICulture);
        else if (kind == IslandMetricKind.Battery && reading.Battery is { } power) detail.Text = BatteryState(power.State);
        string unavailable = Text("SystemReadingUnavailable");
        string Rate(double? number) => number is { } sample ? NetworkFormat.Rate(sample, NetworkSpeedUnit.Bytes) : unavailable;
        string Percent(int? number) => number is { } sample ? $"{sample}%" : unavailable;
        (string Label, string Value)[] next = kind switch
        {
            IslandMetricKind.Cpu => [(Text("SystemUsage"), current?.Value ?? unavailable),
                (Text("SystemTemperature"), unavailable),
                (Text("SystemUptime"), TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss"))],
            IslandMetricKind.Gpu => [(Text("SystemUsage"), current?.Value ?? unavailable), (Text("SystemTemperature"), unavailable)],
            IslandMetricKind.Memory => [(Text("SystemUsed"), reading.TotalMemory > 0 ? detail.Text : unavailable)],
            IslandMetricKind.Disk => [(Text("SystemDiskAvailable"), current?.Value ?? unavailable),
                (Text("SystemUsed"), reading.DiskCapacity > 0 ? value.Text : unavailable),
                (Text("SystemDiskRead"), Rate(reading.DiskRead)), (Text("SystemDiskWrite"), Rate(reading.DiskWrite))],
            IslandMetricKind.Battery => [(Text("SystemCharge"), Percent(reading.Battery?.Charge)),
                (Text("SystemPower"), reading.Battery is { } battery ? BatteryState(battery.State) : unavailable),
                (Text("SystemBatteryHealth"), Percent(reading.Battery?.Health))],
            _ => [(Text("SystemPower"), unavailable)]
        };
        if (!lastRows.SequenceEqual(next))
        {
            rows.Children.Clear();
            foreach (var row in next) AddRow(rows, row.Label, row.Value);
            lastRows = next;
        }
        if (kind == IslandMetricKind.Cpu && (processes.Children.Count == 0 || !lastProcesses.SequenceEqual(reading.Processes)))
        {
            processes.Children.Clear();
            var heading = Label(Text("SystemCpuApps"), 10);
            heading.Opacity = .6;
            processes.Children.Add(heading);
            if (reading.Processes.Count == 0)
                processes.Children.Add(Label(Text("NetworkMeasuring"), 10.5));
            foreach (var process in reading.Processes) AddRow(processes, process.Name, $"{process.Cpu:F1}%");
            lastProcesses = reading.Processes.ToArray();
        }
        double? Sample(SystemReading item) => kind switch
        {
            IslandMetricKind.Cpu => item.Cpu, IslandMetricKind.Gpu => item.Gpu,
            IslandMetricKind.Memory => item.TotalMemory > 0 ? item.UsedMemory * 100d / item.TotalMemory : null,
            IslandMetricKind.Battery => item.Battery?.Charge, IslandMetricKind.Disk => item.DiskRead, _ => null
        };
        var snapshots = history.ToArray();
        var samples = snapshots.Select(Sample).ToArray();
        var writes = kind == IslandMetricKind.Disk ? snapshots.Select(item => item.DiskWrite).ToArray() : [];
        bool percent = kind is IslandMetricKind.Cpu or IslandMetricKind.Gpu or IslandMetricKind.Memory or IslandMetricKind.Battery;
        graph.Set(samples, writes, number => percent ? number.ToString("F0") + "%" : NetworkFormat.Rate(number, NetworkSpeedUnit.Bytes),
            showScale: read().MonitorGraphScale, maxValue: percent ? 100 : null);
    }

    private static void AddRow(Panel panel, string name, string reading)
    {
        var row = new Grid { Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 7, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Label(name, 11);
        label.Opacity = .6;
        label.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(label);
        var value = Label(reading, 11);
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        panel.Children.Add(row);
    }

    private static string BatteryState(string state) => Text(state switch
    {
        "Charging" => "SystemCharging", "On battery" => "SystemOnBattery", "Plugged in" => "SystemPluggedIn", _ => "SystemReadingUnavailable"
    });

    private static Border Card(UIElement child) => new() { Child = child, Padding = new Thickness(12), CornerRadius = new CornerRadius(18),
        Background = new SolidColorBrush(Color.FromArgb(17, 255, 255, 255)), Margin = new Thickness(0, 0, 0, 10) };
    private static TextBlock Label(string text, double size) => new() { Text = text, FontSize = size, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
}
