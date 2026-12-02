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
    private readonly bool shellTheme;
    private (DateTime Month, DateTime? Selected, DateTime Today, double Height, IReadOnlyList<IslandAppointment> Items)? rendered;

    internal IslandCalendarMonthGrid(Action<DateTime> select, bool shellTheme = false)
    {
        this.select = select;
        this.shellTheme = shellTheme;
        PreviewKeyDown += (_, args) => IslandCalendarDayNavigation.Handle(this, args);
    }

    internal void Update(DateTime month, DateTime? selected, DateTime now, IReadOnlyList<IslandAppointment> events, double height)
    {
        var first = IslandCalendar.WeekStart(new DateTime(month.Year, month.Month, 1));
        var display = (new DateTime(month.Year, month.Month, 1), selected?.Date, now.Date, height, events);
        if (rendered == display)
            return;
        rendered = display;

        DateTime? focused = IsKeyboardFocusWithin && Keyboard.FocusedElement is Button { Tag: DateTime focusedDate } ? focusedDate : null;
        Button? replacement = null;
        Height = height;
        double rowHeight = Math.Min(30, Math.Max(16, Math.Floor((height - 14) / 6)));
        double circle = Math.Min(24, rowHeight - 3);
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
                FontSize = 9, FontWeight = FontWeights.Medium, TextAlignment = TextAlignment.Center };
            if (shellTheme)
                label.SetResourceReference(TextBlock.ForegroundProperty, "Label.Secondary");
            else
                label.Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255));
            SetColumn(label, column);
            Children.Add(label);
        }
        var agenda = CalendarIndex.For(events);
        for (int index = 0; index < 42; index++)
        {
            var date = first.AddDays(index);
            bool today = date.Date == now.Date;
            bool chosen = selected?.Date == date.Date;
            bool inMonth = date.Month == month.Month && date.Year == month.Year;
            var colors = agenda.On(date).Select(item => item.CalendarColor).Distinct().Take(3).ToArray();
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var number = new TextBlock { Text = date.Day.ToString(CultureInfo.CurrentCulture), FontSize = Math.Min(11, circle * .62),
                FontWeight = today || chosen ? FontWeights.Bold : FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var dateBadge = new Border { Width = circle, Height = circle, CornerRadius = new CornerRadius(circle / 2), Child = number };
            if (shellTheme)
            {
                number.SetResourceReference(TextBlock.ForegroundProperty, chosen ? "Accent.Text" :
                    today ? "Selection.Text" : inMonth ? "Label.Primary" : "Label.Secondary");
                if (chosen || today)
                    dateBadge.SetResourceReference(Border.BackgroundProperty, chosen ? "Accent" : "ShellSelection");
                if (today && !chosen)
                {
                    dateBadge.BorderThickness = new Thickness(1);
                    dateBadge.SetResourceReference(Border.BorderBrushProperty, "Selection.Stroke");
                }
            }
            else
            {
                dateBadge.Background = today ? new SolidColorBrush(Color.FromRgb(255, 92, 99)) : chosen ? Dako.ThemeInk.Island : Brushes.Transparent;
                dateBadge.BorderBrush = chosen && today ? new SolidColorBrush(Color.FromArgb(204, 255, 255, 255)) : Brushes.Transparent;
                dateBadge.BorderThickness = new Thickness(chosen && today ? 1.5 : 0);
                number.Foreground = chosen && !today ? Dako.ThemeInk.Selected :
                    new SolidColorBrush(Color.FromArgb(today || inMonth ? (byte)255 : (byte)102, 255, 255, 255));
            }
            content.Children.Add(dateBadge);
            var dots = new StackPanel { Height = 3, Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            for (int color = 0; color < colors.Length; color++)
            {
                var dot = new Ellipse { Width = 3, Height = 3, Margin = new Thickness(color == 0 ? 0 : 2, 0, 0, 0),
                    IsHitTestVisible = false };
                if (shellTheme)
                    dot.SetResourceReference(Shape.FillProperty, "Label.Primary");
                else
                    dot.Fill = new SolidColorBrush(colors[color]);
                dots.Children.Add(dot);
            }
            content.Children.Add(dots);
            var button = new Button { Content = content, Tag = date, Height = rowHeight,
                Style = OverlayHost.ShellStyle(shellTheme ? "ShellButton" : "CalendarMonthDayButton"), Padding = new Thickness(0) };
            if (shellTheme)
                button.Background = button.BorderBrush = Brushes.Transparent;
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
