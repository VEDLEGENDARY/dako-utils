using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Dako.Motion;

namespace Dako;

internal sealed class IslandCalendarWeekStrip : Grid
{
    private readonly Action<DateTime> select;
    private readonly TranslateTransform timeOffset = new();
    private readonly SpringDriver timeLine;
    private (DateTime First, DateTime? Selected, DateTime Today, IReadOnlyList<IslandAppointment> Items)? rendered;

    internal IslandCalendarWeekStrip(Action<DateTime> select)
    {
        this.select = select;
        timeLine = new SpringDriver(0, Tokens.Glide, value => timeOffset.X = value, .05);
        Unloaded += (_, _) => timeLine.Dispose();
        IsVisibleChanged += (_, _) => { if (!IsVisible) timeLine.Dispose(); };
        PreviewKeyDown += (_, args) => IslandCalendarDayNavigation.Handle(this, args);
    }

    internal void Update(DateTime focus, DateTime? selected, DateTime now, IReadOnlyList<IslandAppointment> events)
    {
        var first = IslandCalendar.WeekStart(focus);
        var display = (first, selected?.Date, now.Date, events);
        double marker = 24 * now.TimeOfDay.TotalDays;
        if (IsVisible && IsLoaded && Theme.Environment.Motion == MotionLevel.Full) timeLine.To(marker);
        else timeLine.SnapTo(marker);
        if (rendered == display)
            return;
        rendered = display;

        DateTime? focused = IsKeyboardFocusWithin && Keyboard.FocusedElement is Button { Tag: DateTime day } ? day : null;
        Button? replacement = null;
        Height = 52;
        Children.Clear();
        ColumnDefinitions.Clear();
        var agenda = CalendarIndex.For(events);
        for (int index = 0; index < 7; index++)
        {
            if (index > 0)
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            ColumnDefinitions.Add(new ColumnDefinition());
            var date = first.AddDays(index);
            bool today = date.Date == now.Date;
            bool chosen = selected?.Date == date.Date;
            var dayEvents = agenda.On(date);
            var colors = dayEvents.Select(item => item.CalendarColor).Distinct().Take(3).ToArray();
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock { Text = StringInfo.GetNextTextElement(CultureInfo.CurrentUICulture.DateTimeFormat.GetAbbreviatedDayName(date.DayOfWeek)),
                FontSize = 9, FontWeight = FontWeights.Medium, TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)), Margin = new Thickness(0, 0, 0, 2) });
            content.Children.Add(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
                Background = today ? new SolidColorBrush(Color.FromRgb(255, 92, 99)) : chosen ? Dako.ThemeInk.Island : Brushes.Transparent,
                BorderBrush = chosen && today ? new SolidColorBrush(Color.FromArgb(204, 255, 255, 255)) : Brushes.Transparent,
                BorderThickness = new Thickness(chosen && today ? 1.5 : 0), Margin = new Thickness(0, 0, 0, 2),
                Child = new TextBlock { Text = date.Day.ToString(CultureInfo.CurrentCulture), FontSize = 12,
                    FontWeight = today || chosen ? FontWeights.Bold : FontWeights.Medium,
                    Foreground = chosen && !today ? Dako.ThemeInk.Selected : Dako.ThemeInk.Island,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Height = 3, HorizontalAlignment = HorizontalAlignment.Center };
            for (int color = 0; color < colors.Length; color++)
                dots.Children.Add(new Ellipse { Width = 3, Height = 3, Fill = new SolidColorBrush(colors[color]),
                    Margin = new Thickness(color == 0 ? 0 : 2, 0, 0, 0), IsHitTestVisible = false });
            content.Children.Add(dots);
            if (today)
            {
                var timeline = new Canvas { Width = 26, Height = 2, IsHitTestVisible = false };
                var tick = new Border { Width = 2, Height = 2, RenderTransform = timeOffset };
                tick.SetResourceReference(Border.BackgroundProperty, "Island.Label");
                timeline.Children.Add(tick);
                content.Children.Add(timeline);
            }
            var button = new Button { Content = content, Height = 52, Padding = new Thickness(0), Tag = date,
                Style = OverlayHost.ShellStyle("CalendarDayButton"), Background = Brushes.Transparent };
            AutomationProperties.SetName(button, date.ToString("D", CultureInfo.CurrentUICulture));
            AutomationProperties.SetItemStatus(button, string.Join(", ", new[] { today ? ShellStrings.Text("IslandCalendarToday") : string.Empty,
                dayEvents.Count > 0 ? ShellStrings.Text("IslandCalendarHasEvents") : string.Empty,
                chosen ? ShellStrings.Text("IslandCalendarSelectedDay") : string.Empty }.Where(value => value.Length > 0)));
            button.ToolTip = date.ToString("D", CultureInfo.CurrentUICulture);
            button.Click += (_, _) => select(date);
            SetColumn(button, index * 2);
            Children.Add(button);
            if (focused == date)
                replacement = button;
        }
        replacement?.Focus();
    }
}
