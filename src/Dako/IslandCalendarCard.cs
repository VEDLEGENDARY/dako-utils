using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Dako.Icons;
using Dako.Controls;
using static Dako.ShellStrings;

namespace Dako;

internal sealed partial class IslandCalendarCard : Button
{
    private readonly RollingText? countdownReading;
    private readonly DateTime countdownStart;
    internal IslandCalendarCard(IslandAppointment item, DateTime now, bool next, Action open,
        bool? countdown = null, Action<bool>? chooseCountdown = null, Action<bool>? menuChanged = null)
    {
        InitializeComponent();
        bool ongoing = !item.AllDay && item.Start <= now && item.End > now;
        bool ended = (item.End ?? item.Start) <= now;
        var color = item.CalendarColor;
        var eventInk = Frozen(color);
        var eventPlate = Frozen(color with { A = (byte)Math.Round(color.A * (ongoing ? .2 : .1)) });
        UpdatePalette();
        Loaded += (_, _) => { Theme.ThemeService.PaletteChanged += UpdatePalette; UpdatePalette(); };
        Unloaded += (_, _) => Theme.ThemeService.PaletteChanged -= UpdatePalette;

        void UpdatePalette()
        {
            if (Theme.Environment.ContrastActive)
            {
                SetResourceReference(BackgroundProperty, "Island.Body");
                SetResourceReference(BorderBrushProperty, "Focus.Stroke");
                CalendarColor.SetResourceReference(Border.BackgroundProperty, "Focus.Stroke");
            }
            else
            {
                Background = eventPlate;
                SetResourceReference(BorderBrushProperty, ongoing ? "Island.StateHover" : "Island.TileStroke");
                CalendarColor.Background = eventInk;
            }
        }

        var state = ongoing ? Text("IslandCalendarOngoing") : next ? Text("IslandCalendarNext") : string.Empty;
        StateText.Text = state;
        StateText.Visibility = state.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (ongoing) StateText.SetResourceReference(ForegroundProperty, "Island.CalendarOngoing");
        TitleText.Text = item.Title;
        if (ended) TitleText.SetResourceReference(ForegroundProperty, "Island.LabelSecondary");
        TimeText.Text = item.TimeLabel;
        CalendarNameText.Text = item.CalendarName;
        CalendarNameText.Visibility = item.CalendarName.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (item.Location.Length > 0)
        {
            LocationText.Text = item.Location;
            LocationIcon.Content = IconRegistry.Create(Icon.Location, 12, "Island.LabelSecondary");
            LocationRow.Visibility = Visibility.Visible;
        }
        if (countdown == true)
        {
            countdownStart = item.Start;
            countdownReading = new RollingText(fontSize: 11, lineHeight: 14, announceChanges: false);
            if (TryFindResource("Island.TimerInk") is Brush ink) countdownReading.Ink = ink;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(IconRegistry.Create(Icon.Clock, 12, "Island.TimerInk"));
            row.Children.Add(countdownReading);
            CountdownIcon.Content = row;
            UpdateCountdown(now);
            CountdownIcon.Visibility = Visibility.Visible;
            AutomationProperties.SetItemStatus(this, Text("IslandCalendarCountdownSelected"));
        }
        ToolTip = Text("IslandCalendarOpen");
        AutomationProperties.SetName(this, string.Join(" · ",
            new[] { state, item.Title, item.TimeLabel, item.CalendarName, item.Location }.Where(value => value.Length > 0)));
        Click += (_, _) => open();
        if (countdown is { } chosen && chooseCountdown is not null)
        {
            var menu = new SurfaceContextMenu();
            var action = new MenuItem { Header = Text(chosen ? "IslandCalendarRemoveCountdown" : "IslandCalendarAddCountdown") };
            action.Click += (_, _) => chooseCountdown(!chosen);
            menu.Items.Add(action);
            menu.Opened += (_, _) => menuChanged?.Invoke(true);
            menu.Closed += (_, _) => menuChanged?.Invoke(false);
            ContextMenu = menu;
        }
    }

    internal void UpdateCountdown(DateTime now)
    {
        if (countdownReading is null) return;
        var remaining = countdownStart > now ? countdownStart - now : TimeSpan.Zero;
        countdownReading.Update(remaining.TotalHours >= 1 ? ((long)remaining.TotalHours).ToString(System.Globalization.CultureInfo.CurrentCulture) + remaining.ToString(@"\:mm") : remaining.ToString(@"m\:ss"), true);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
