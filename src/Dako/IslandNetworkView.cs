using static Dako.IslandMetricLayout;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandNetworkView : StackPanel
{
    private readonly TextBlock primary = Label("—", 28, FontWeights.SemiBold);
    private readonly TextBlock secondary = Label("", 10.5, FontWeights.Medium);
    private readonly TextBlock download = Label("", 11);
    private readonly TextBlock upload = Label("", 11);
    private readonly TextBlock session = Label("", 11);
    private readonly IslandNetworkGraph chart;
    private readonly Func<AppSettings> readSettings;

    internal IslandNetworkView(NetworkSpeedTest speed, Func<AppSettings>? readSettings = null)
    {
        var defaults = new AppSettings();
        this.readSettings = readSettings ?? (() => defaults);
        chart = new IslandNetworkGraph { Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed };
        Children.Add(Summary("speedTest", "Accent", primary, secondary, chart));
        var rows = new StackPanel();
        AddRow(rows, Text("NetworkDownload"), download);
        AddRow(rows, Text("NetworkUpload"), upload);
        AddRow(rows, Text("NetworkSession"), session);
        Children.Add(Card(rows));
        Children.Add(new IslandSpeedTestCard(speed));
        secondary.Text = Text("NetworkUpload") + " —";
        download.Text = upload.Text = session.Text = Text("NetworkMeasuring");
    }

    internal void Render(SystemReading reading, IEnumerable<SystemReading> history)
    {
        var settings = readSettings();
        var unit = settings.NetworkSpeedUnit;
        primary.Text = reading.Receive is { } receive ? NetworkFormat.Compact(receive, unit) : "—";
        secondary.Text = Text("NetworkUpload") + " " + (reading.Send is { } send ? NetworkFormat.Compact(send, unit) : "—");
        download.Text = reading.Receive is { } downloadRate ? NetworkFormat.Rate(downloadRate, unit) : Text("NetworkMeasuring");
        upload.Text = reading.Send is { } uploadRate ? NetworkFormat.Rate(uploadRate, unit) : Text("NetworkMeasuring");
        session.Text = $"↓{NetworkFormat.Bytes(reading.Received)}  ↑{NetworkFormat.Bytes(reading.Sent)}";
        var samples = history.ToArray();
        chart.Set(samples.Select(value => value.Receive).ToArray(), samples.Select(value => value.Send).ToArray(),
            value => NetworkFormat.Rate(value, unit), unit, settings.MonitorGraphScale);
    }
}
