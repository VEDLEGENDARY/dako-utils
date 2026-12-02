using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandSpeedTestCard : Border
{
    private readonly NetworkSpeedTest speed;
    private readonly Button run;
    private readonly StackPanel busy;
    private readonly TextBlock result;
    private readonly TextBlock detail;

    internal IslandSpeedTestCard(NetworkSpeedTest speed)
    {
        this.speed = speed;
        CornerRadius = new CornerRadius(18);
        Background = new SolidColorBrush(Color.FromArgb(19, 255, 255, 255));
        Padding = new Thickness(12);
        var root = new StackPanel();
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        run = new Button { FontSize = 11, Padding = new Thickness(7, 3, 7, 3),
            HorizontalAlignment = HorizontalAlignment.Left, Style = OverlayHost.ShellStyle("IslandSmallBorderedButton") };
        run.Click += (_, _) => _ = speed.StartAsync();
        row.Children.Add(run);
        busy = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var spinner = new IslandProgressSpinner();
        AutomationProperties.SetName(spinner, Text("SpeedTestTesting"));
        busy.Children.Add(new Viewbox { Child = spinner, Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0) });
        busy.Children.Add(new TextBlock { Text = Text("SpeedTestTesting"), FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)) });
        row.Children.Add(busy);
        result = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Dako.ThemeInk.Island,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0) };
        Typography.SetNumeralAlignment(result, FontNumeralAlignment.Tabular);
        Grid.SetColumn(result, 1);
        row.Children.Add(result);
        root.Children.Add(row);
        detail = new TextBlock { FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
        root.Children.Add(detail);
        Child = root;
        Loaded += (_, _) => { speed.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => speed.Changed -= Refresh;
        Refresh();
    }

    private void Refresh()
    {
        var title = Text(speed.Download is null ? "SpeedTestRun" : "SpeedTestAgain");
        var caption = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = IslandControlTile.Icon("speedTest", Dako.ThemeInk.Island);
        icon.Width = icon.Height = 11;
        icon.Margin = new Thickness(0, 0, 4, 0);
        caption.Children.Add(icon);
        caption.Children.Add(new TextBlock { Text = title });
        run.Content = caption;
        AutomationProperties.SetName(run, title);
        run.Visibility = speed.Running ? Visibility.Collapsed : Visibility.Visible;
        busy.Visibility = speed.Running ? Visibility.Visible : Visibility.Collapsed;
        result.Text = speed.Download is { } down && speed.Upload is { } up ? $"↓{Mbps(down)} ↑{Mbps(up)} Mbps" : "";
        detail.Text = speed.Phase == SpeedPhase.Failed ? Text("SpeedTestFailed")
            : speed.Latency is { } latency ? $"{Text("SpeedTestLatency")}: {latency:F0} ms" : "";
        detail.Visibility = detail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        detail.Foreground = new SolidColorBrush(speed.Phase == SpeedPhase.Failed ? Color.FromRgb(255, 159, 10)
            : Color.FromArgb(102, 255, 255, 255));
    }

    private static string Mbps(double value) => value.ToString(value >= 100 ? "F0" : "F1");
}
