using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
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
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = IslandControlTile.Icon("speedTest", new SolidColorBrush(Color.FromRgb(10, 132, 255)));
        icon.Width = icon.Height = 18;
        icon.Margin = new Thickness(0, 8, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        heading.Children.Add(icon);
        var values = new StackPanel();
        Typography.SetNumeralAlignment(primary, FontNumeralAlignment.Tabular);
        values.Children.Add(primary);
        secondary.Opacity = .6;
        secondary.Margin = new Thickness(0, 1, 0, 0);
        values.Children.Add(secondary);
        heading.Children.Add(values);
        var summary = new StackPanel();
        summary.Children.Add(heading);
        chart = new IslandNetworkGraph { Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed };
        summary.Children.Add(chart);
        Children.Add(Card(summary));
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

    private static void AddRow(Panel rows, string title, TextBlock value)
    {
        var row = new Grid { Margin = new Thickness(0, rows.Children.Count == 0 ? 0 : 7, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Label(title, 11);
        label.Opacity = .6;
        label.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(label);
        Grid.SetColumn(value, 1);
        rows.Children.Add(row);
        row.Children.Add(value);
    }

    private static Border Card(UIElement child) => new() { Child = child, Padding = new Thickness(12), CornerRadius = new CornerRadius(18),
        Background = new SolidColorBrush(Color.FromArgb(19, 255, 255, 255)), Margin = new Thickness(0, 0, 0, 10) };
    private static TextBlock Label(string text, double size, FontWeight? weight = null) => new()
        { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = Dako.ThemeInk.Island };
}
