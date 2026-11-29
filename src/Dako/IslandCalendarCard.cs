using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Dako;

internal sealed class IslandCalendarCard : Button
{
    internal IslandCalendarCard(IslandAppointment item, DateTime now, bool next, Action open,
        bool? countdown = null, Action<bool>? chooseCountdown = null, Action<bool>? menuChanged = null)
    {
        bool ongoing = !item.AllDay && item.Start <= now && item.End > now;
        bool ended = (item.End ?? item.Start) <= now;
        Style = OverlayHost.ShellStyle("CalendarEventButton");
        Padding = new Thickness(10);
        ClipToBounds = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var color = item.CalendarColor;
        Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(color.A * (ongoing ? .2 : .1)), color.R, color.G, color.B));
        BorderBrush = White(SystemParameters.HighContrast ? .5 : ongoing ? .16 : .05);
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.Children.Add(new Border { Width = 3, CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(color) });
        var lines = new StackPanel();
        Grid.SetColumn(lines, 1);
        content.Children.Add(lines);
        void Add(FrameworkElement line)
        {
            line.Margin = new Thickness(0, lines.Children.Count == 0 ? 0 : 4, 0, 0);
            lines.Children.Add(line);
        }
        if (ongoing || next)
            Add(new TextBlock { Text = ShellStrings.Text(ongoing ? "IslandCalendarOngoing" : "IslandCalendarNext"),
                FontSize = 9, FontWeight = FontWeights.SemiBold,
                Foreground = ongoing ? new SolidColorBrush(Color.FromRgb(0, 199, 190)) : White(.7) });
        Add(new TextBlock { Text = item.Title, FontSize = 13, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Foreground = White(ended ? .65 : 1) });
        var time = new TextBlock { Text = item.TimeLabel, FontSize = 11, Foreground = White(.75), TextWrapping = TextWrapping.Wrap };
        Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
        if (countdown == true)
        {
            var timing = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var marker = new TextBlock { Text = "◷", FontSize = 11, Foreground = White(.75), Margin = new Thickness(5, 0, 0, 0) };
            DockPanel.SetDock(marker, Dock.Right);
            timing.Children.Add(marker);
            timing.Children.Add(time);
            Add(timing);
            AutomationProperties.SetItemStatus(this, ShellStrings.Text("IslandCalendarCountdownSelected"));
        }
        else
            Add(time);
        Add(new TextBlock { Text = item.CalendarName, FontSize = 10, Foreground = White(.5),
            TextTrimming = TextTrimming.CharacterEllipsis });
        if (item.Location.Length > 0)
        {
            var location = new DockPanel();
            var drawing = new GeometryDrawing(null, new Pen(White(.6), 1),
                Geometry.Parse("M 4,10 C 3,8 0,5 0,3 C 0,-1 8,-1 8,3 C 8,5 5,8 4,10 Z M 5.2,3 A 1.2,1.2 0 1 1 2.8,3 A 1.2,1.2 0 1 1 5.2,3"));
            drawing.Freeze();
            var symbol = new Image { Source = new DrawingImage(drawing), Width = 8, Height = 10,
                Margin = new Thickness(0, 0, 5, 0), IsHitTestVisible = false };
            DockPanel.SetDock(symbol, Dock.Left);
            location.Children.Add(symbol);
            location.Children.Add(new TextBlock { Text = item.Location, FontSize = 10, Foreground = White(.6),
                TextTrimming = TextTrimming.CharacterEllipsis });
            Add(location);
        }
        Content = content;
        ToolTip = ShellStrings.Text("IslandCalendarOpen");
        AutomationProperties.SetName(this, string.Join(" · ", new[] { ongoing ? ShellStrings.Text("IslandCalendarOngoing") :
            next ? ShellStrings.Text("IslandCalendarNext") : string.Empty, item.Title, item.TimeLabel, item.CalendarName, item.Location }.Where(value => value.Length > 0)));
        AutomationProperties.SetHelpText(this, ShellStrings.Text("IslandCalendarOpen"));
        Click += (_, _) => open();
        if (countdown is { } chosen && chooseCountdown is not null)
        {
            var menu = new ContextMenu();
            var action = new MenuItem { Header = ShellStrings.Text(chosen ? "IslandCalendarRemoveCountdown" : "IslandCalendarAddCountdown") };
            action.Click += (_, _) => chooseCountdown(!chosen);
            menu.Items.Add(action);
            menu.Opened += (_, _) => menuChanged?.Invoke(true);
            menu.Closed += (_, _) => menuChanged?.Invoke(false);
            ContextMenu = menu;
        }
    }

    private static Brush White(double opacity) => new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * opacity), 255, 255, 255));
}
