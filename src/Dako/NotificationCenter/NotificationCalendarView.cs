using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dako.Controls;
using static Dako.NotificationCenter.NotificationCenterView;
using static Dako.ShellStrings;

namespace Dako.NotificationCenter;

internal sealed class NotificationCalendarView : Border, IDisposable
{
    private readonly Func<AppSettings> settings;
    private readonly IslandCalendarMonthGrid grid;
    private readonly StackPanel agenda = new();
    private readonly TextBlock heading = Label("");
    private DateTime month;
    private DateTime selected = DateTime.Today;
    private IReadOnlyList<IslandAppointment> events = [];
    private string? message;
    private int revision;

    internal NotificationCalendarView(Func<AppSettings> settings, Action dateTimeSettings)
    {
        this.settings = settings;
        month = First(selected);
        Style = ControlTheme.Get("InsetCardStyle");
        Padding = new Thickness(10);
        var body = new StackPanel();
        Child = body;
        var header = new DockPanel();
        heading.FontWeight = FontWeights.SemiBold;
        heading.VerticalAlignment = VerticalAlignment.Center;
        var previous = Button("‹", () => Move(-1));
        var next = Button("›", () => Move(1));
        AutomationProperties.SetName(previous, Text("IslandCalendarPreviousMonth"));
        AutomationProperties.SetName(next, Text("IslandCalendarNextMonth"));
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(previous);
        controls.Children.Add(next);
        DockPanel.SetDock(controls, Dock.Right);
        header.Children.Add(controls);
        header.Children.Add(heading);
        body.Children.Add(header);

        grid = new IslandCalendarMonthGrid(Select, shellTheme: true);
        var calendarPlate = new Border { Child = grid, Padding = new Thickness(6), CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 5, 0, 7) };
        calendarPlate.SetResourceReference(Border.BackgroundProperty, "Fill.Control");
        body.Children.Add(calendarPlate);
        body.Children.Add(agenda);
        var settingsButton = Button("Date and time settings", dateTimeSettings);
        settingsButton.HorizontalAlignment = HorizontalAlignment.Left;
        settingsButton.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(settingsButton);
        Render();
    }

    internal async Task LoadAsync()
    {
        int current = ++revision;
        var path = settings().IslandCalendarFile;
        events = [];
        message = string.IsNullOrWhiteSpace(path) ? "No local calendar file is configured." : Text("IslandCalendarLoading");
        Render();
        if (string.IsNullOrWhiteSpace(path)) return;
        var first = IslandCalendar.WeekStart(month);
        try
        {
            var result = await Task.Run(() => IslandCalendar.ReadRange(path, first, 42));
            if (current != revision) return;
            message = null;
            events = result;
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (current != revision) return;
            message = "Calendar could not be loaded.";
        }
        Render();
    }

    private void Move(int delta)
    {
        month = month.AddMonths(delta);
        selected = month;
        _ = LoadAsync();
    }

    private void Select(DateTime date)
    {
        selected = date;
        if (First(date) != month)
        {
            month = First(date);
            _ = LoadAsync();
        }
        else
            Render();
    }

    private void Render()
    {
        heading.Text = month.ToString("Y", CultureInfo.CurrentCulture);
        grid.Update(month, selected, DateTime.Now, events, 170);
        agenda.Children.Clear();
        var day = Label(selected.ToString("D", CultureInfo.CurrentCulture));
        day.FontWeight = FontWeights.SemiBold;
        day.Margin = new Thickness(0, 0, 0, 3);
        agenda.Children.Add(day);
        var entries = events.Where(item => item.OccursOn(selected)).DistinctBy(item => (item.Start, item.End, item.Title))
            .OrderByDescending(item => item.AllDay).ThenBy(item => item.Start).ToArray();
        if (message is not null || entries.Length == 0)
            agenda.Children.Add(Label(message ?? Text("IslandCalendarEmpty"), secondary: true));
        foreach (var item in entries)
        {
            var row = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(Label(item.Title));
            row.Children.Add(Label((item with { DisplayDay = selected }).TimeLabel, secondary: true));
            agenda.Children.Add(row);
        }
    }

    private static DateTime First(DateTime date) => new(date.Year, date.Month, 1);

    public void Dispose() => revision++;
}
