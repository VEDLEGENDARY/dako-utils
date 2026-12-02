using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class MonitorPreferences : StackPanel
{
    private readonly Func<AppSettings> read;
    private readonly RadioButton bytes;
    private readonly RadioButton bits;
    private readonly CheckBox scale;
    private bool refreshing;

    internal MonitorPreferences(Func<AppSettings> read, Action<AppSettings> save)
    {
        this.read = read;
        Margin = new Thickness(0, 8, 0, 8);
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock { Text = Text("NetworkSpeedUnit"), Foreground = Dako.ThemeInk.Primary, FontSize = 12,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        row.Children.Add(title);
        var segments = new UniformGrid { Rows = 1 };
        bytes = Segment("MB/s"); bits = Segment("Mbps");
        segments.Children.Add(bytes); segments.Children.Add(bits);
        var frame = new Border { Background = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = segments };
        Grid.SetColumn(frame, 1); row.Children.Add(frame);
        Children.Add(row);
        scale = new IslandPreferenceSwitch();
        AutomationProperties.SetName(scale, Text("MonitorGraphScale"));
        var scaleRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        scaleRow.ColumnDefinitions.Add(new ColumnDefinition());
        scaleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        scaleRow.Children.Add(new TextBlock { Text = Text("MonitorGraphScale"), FontSize = 12, Foreground = Dako.ThemeInk.Primary,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        Grid.SetColumn(scale, 1); scaleRow.Children.Add(scale); Children.Add(scaleRow);
        void Choose(NetworkSpeedUnit unit)
        {
            if (!refreshing) save(read() with { NetworkSpeedUnit = unit });
        }
        bytes.Checked += (_, _) => Choose(NetworkSpeedUnit.Bytes);
        bits.Checked += (_, _) => Choose(NetworkSpeedUnit.Bits);
        void ToggleScale(object sender, RoutedEventArgs args)
        {
            if (!refreshing) save(read() with { MonitorGraphScale = scale.IsChecked == true });
        }
        scale.Checked += ToggleScale; scale.Unchecked += ToggleScale;
        Refresh();
    }

    internal void Refresh()
    {
        var settings = read();
        refreshing = true;
        try
        {
            bytes.IsChecked = settings.NetworkSpeedUnit == NetworkSpeedUnit.Bytes;
            bits.IsChecked = settings.NetworkSpeedUnit == NetworkSpeedUnit.Bits;
            scale.IsChecked = settings.MonitorGraphScale;
        }
        finally { refreshing = false; }
    }

    private static RadioButton Segment(string title)
    {
        var button = new RadioButton { Content = title, FontSize = 11, Padding = new Thickness(10, 4, 10, 4),
            Style = OverlayHost.ShellStyle("IslandUnitSegment") };
        AutomationProperties.SetName(button, Text("NetworkSpeedUnit") + " · " + title);
        return button;
    }
}
