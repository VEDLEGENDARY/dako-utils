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

namespace Dako;

internal sealed class IslandCalendarMonthGrid : Grid
{
    private readonly Action<DateTime> select;

    internal IslandCalendarMonthGrid(Action<DateTime> select)
    {
        this.select = select;
        PreviewKeyDown += (_, args) => IslandCalendarDayNavigation.Handle(this, args);
    }

    internal void Update(DateTime month, DateTime? selected, DateTime now, IReadOnlyList<IslandAppointment> events, double height)
    {
        DateTime? focused = IsKeyboardFocusWithin && Keyboard.FocusedElement is Button { Tag: DateTime focusedDate } ? focusedDate : null;
        Button? replacement = null;
        Height = height;
        double rowHeight = Math.Min(30, Math.Max(16, Math.Floor((height - 14) / 6)));
        double circle = Math.Min(24, rowHeight - 3);
        var first = IslandCalendar.WeekStart(new DateTime(month.Year, month.Month, 1));
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        for (int column = 0; column < 7; column++)
            ColumnDefinitions.Add(new ColumnDefinition());
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        for (int row = 0; row < 6; row++)
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(rowHeight) });
        for (int column = 0; column < 7; column++)
        {
            var label = new TextBlock { Text = StringInfo.GetNextTextElement(CultureInfo.CurrentUICulture.DateTimeFormat.GetAbbreviatedDayName(first.AddDays(column).DayOfWeek)),
                FontSize = 9, FontWeight = FontWeights.Medium, TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)) };
            SetColumn(label, column);
            Children.Add(label);
        }
        for (int index = 0; index < 42; index++)
        {
            var date = first.AddDays(index);
            bool today = date.Date == now.Date;
            bool chosen = selected?.Date == date.Date;
            bool inMonth = date.Month == month.Month && date.Year == month.Year;
            var colors = events.Where(item => item.OccursOn(date)).OrderByDescending(item => item.AllDay)
                .ThenBy(item => item.Start).Select(item => item.CalendarColor).Distinct().Take(3).ToArray();
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new Border { Width = circle, Height = circle, CornerRadius = new CornerRadius(circle / 2),
                Background = today ? new SolidColorBrush(Color.FromRgb(255, 92, 99)) : chosen ? Brushes.White : Brushes.Transparent,
                BorderBrush = chosen && today ? new SolidColorBrush(Color.FromArgb(204, 255, 255, 255)) : Brushes.Transparent,
                BorderThickness = new Thickness(chosen && today ? 1.5 : 0),
                Child = new TextBlock { Text = date.Day.ToString(CultureInfo.CurrentCulture), FontSize = Math.Min(11, circle * .62),
                    FontWeight = today || chosen ? FontWeights.Bold : FontWeights.Medium,
                    Foreground = chosen && !today ? Brushes.Black : new SolidColorBrush(Color.FromArgb(today || inMonth ? (byte)255 : (byte)102, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var dots = new StackPanel { Height = 3, Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            for (int color = 0; color < colors.Length; color++)
                dots.Children.Add(new Ellipse { Width = 3, Height = 3, Fill = new SolidColorBrush(colors[color]),
                    Margin = new Thickness(color == 0 ? 0 : 2, 0, 0, 0), IsHitTestVisible = false });
            content.Children.Add(dots);
            var button = new Button { Content = content, Tag = date, Height = rowHeight,
                Style = OverlayHost.ShellStyle("CalendarMonthDayButton"), Padding = new Thickness(0) };
            AutomationProperties.SetName(button, date.ToString("D", CultureInfo.CurrentUICulture));
            AutomationProperties.SetItemStatus(button, string.Join(", ", new[] { today ? ShellStrings.Text("IslandCalendarToday") : string.Empty,
                colors.Length > 0 ? ShellStrings.Text("IslandCalendarHasEvents") : string.Empty,
                chosen ? ShellStrings.Text("IslandCalendarSelectedDay") : string.Empty }.Where(value => value.Length > 0)));
            button.ToolTip = date.ToString("D", CultureInfo.CurrentUICulture);
            button.Click += (_, _) => select(date);
            SetRow(button, 1 + index / 7);
            SetColumn(button, index % 7);
            Children.Add(button);
            if (focused == date)
                replacement = button;
        }
        replacement?.Focus();
    }
}
