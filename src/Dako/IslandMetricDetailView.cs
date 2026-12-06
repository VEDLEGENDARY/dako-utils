using System.Windows.Documents;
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
            IslandMetricKind.Gpu => "Data.Gpu",
            IslandMetricKind.Memory => "Data.Memory",
            IslandMetricKind.Disk or IslandMetricKind.Power => "Status.Warning",
            IslandMetricKind.Battery => "Status.Success",
            _ => "Accent"
        };
        graph = new IslandNetworkGraph
        {
            Margin = new Thickness(0, 9, 0, 0),
            PrimaryInk = accent,
            SecondaryInk = "Recording.Signal"
        };
        value.FontWeight = FontWeights.SemiBold;
        Children.Add(IslandMetricLayout.Summary(IslandSystemView.Symbol(kind), accent, value, detail, graph));
        Children.Add(IslandMetricLayout.Card(rows));
        if (kind == IslandMetricKind.Cpu) Children.Add(IslandMetricLayout.Card(processes));
    }

    internal void Render(SystemReading reading, IEnumerable<SystemReading> history)
    {
        var current = IslandSystemView.ReadMetric(kind, reading, read().NetworkSpeedUnit);
        value.Text = current?.Value ?? "—";
        if (kind == IslandMetricKind.Disk && reading.DiskAvailable is not null)
            value.Text = Math.Round(reading.DiskUsed * 100d / reading.DiskCapacity, MidpointRounding.AwayFromZero).ToString("F0") + "%";
        detail.Text = IslandSystemView.Title(kind);
        if (kind == IslandMetricKind.Memory && reading.TotalMemory > 0)
            detail.Text = $"{NetworkFormat.Bytes(reading.UsedMemory)} / {NetworkFormat.Bytes(reading.TotalMemory)}";
        else if (kind == IslandMetricKind.Disk && reading.DiskAvailable is { } free)
            detail.Text = IslandSystemView.DiskBytes(free) + " " + Text("SystemDiskAvailable").ToLower(System.Globalization.CultureInfo.CurrentUICulture);
        else if (kind == IslandMetricKind.Battery && reading.Battery is { } power) detail.Text = BatteryState(power.State);
        string unavailable = Text("SystemReadingUnavailable");
        string Rate(double? number) => number is { } sample ? NetworkFormat.Rate(sample, NetworkSpeedUnit.Bytes) : unavailable;
        string Percent(int? number) => number is { } sample ? $"{sample}%" : unavailable;
        (string Label, string Value)[] next = kind switch
        {
            IslandMetricKind.Cpu => [(Text("SystemUsage"), current?.Value ?? unavailable),
                (Text("SystemUptime"), TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss"))],
            IslandMetricKind.Gpu => [(Text("SystemUsage"), current?.Value ?? unavailable)],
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
            IslandMetricKind.Memory => item.MemoryPercent,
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
        var value = Label(reading, 11);
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        IslandMetricLayout.AddRow(panel, name, value, wrap: true);
    }

    private static string BatteryState(string state) => Text(state switch
    {
        "Charging" => "SystemCharging", "On battery" => "SystemOnBattery", "Plugged in" => "SystemPluggedIn", _ => "SystemReadingUnavailable"
    });

    private static TextBlock Label(string text, double size) => IslandMetricLayout.Label(text, size, wrap: true);
}
