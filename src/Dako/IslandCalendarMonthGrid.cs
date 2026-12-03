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
using Dako.Controls;
using Dako.Motion;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCalendarMonthGrid : Grid
{
    private readonly SelectionPill selection = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock[] weekdays = new TextBlock[7];
    private readonly DayCell[] cells = new DayCell[42];
    private readonly TranslateTransform travel = new();
    private readonly SpringDriver slide;
    private (DateTime Month, DateTime? Selected, DateTime Today, double Height, IReadOnlyList<IslandAppointment> Items)? rendered;

    internal IslandCalendarMonthGrid(Action<DateTime> select, bool shellTheme = false)
    {
        ClipToBounds = true;
        RenderTransform = travel;
        slide = new SpringDriver(0, Tokens.Settle, x => travel.X = x, .05);
        IsVisibleChanged += (_, _) => { if (!IsVisible) slide.SnapTo(0); };
        Unloaded += (_, _) => slide.SnapTo(0);
        PreviewKeyDown += (_, args) => IslandCalendarDayNavigation.Handle(this, args);
        for (int column = 0; column < 7; column++)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
            var heading = weekdays[column] = new TextBlock { TextAlignment = TextAlignment.Center };
            heading.SetResourceReference(FrameworkElement.StyleProperty, "Type.Caption");
            heading.SetResourceReference(TextBlock.ForegroundProperty, shellTheme ? "Label.Secondary" : "Island.LabelSecondary");
            SetColumn(heading, column);
            Children.Add(heading);
        }
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        for (int index = 0; index < 6; index++) RowDefinitions.Add(new RowDefinition());
        selection.SetResourceReference(Border.BackgroundProperty, "ShellSelection");
        selection.SetResourceReference(Border.CornerRadiusProperty, "Radius.Control");
        SetColumnSpan(selection, 7);
        SetRowSpan(selection, 7);
        Children.Add(selection);
        for (int index = 0; index < 42; index++)
        {
            var cell = cells[index] = new DayCell(select, shellTheme);
            SetRow(cell.Button, 1 + index / 7);
            SetColumn(cell.Button, index % 7);
            Children.Add(cell.Button);
        }
        SizeChanged += (_, _) => MoveSelection();
    }

    internal void Update(DateTime month, DateTime? selected, DateTime now, IReadOnlyList<IslandAppointment> events, double height)
    {
        var firstMonth = new DateTime(month.Year, month.Month, 1);
        var first = IslandCalendar.WeekStart(firstMonth);
        var display = (firstMonth, selected?.Date, now.Date, height, events);
        if (rendered == display) return;
        var previousMonth = rendered?.Month;
        var focused = IsKeyboardFocusWithin && Keyboard.FocusedElement is Button { Tag: DateTime date } ? date : (DateTime?)null;
        rendered = display;
        Height = height;
        double rowHeight = Math.Min(30, Math.Max(16, Math.Floor((height - 14) / 6)));
        for (int index = 1; index < RowDefinitions.Count; index++) RowDefinitions[index].Height = new GridLength(rowHeight);
        for (int i = 0; i < weekdays.Length; i++)
            weekdays[i].Text = StringInfo.GetNextTextElement(CultureInfo.CurrentUICulture.DateTimeFormat.GetAbbreviatedDayName(first.AddDays(i).DayOfWeek));
        var agenda = CalendarIndex.For(events);
        Button? replacement = null;
        for (int i = 0; i < cells.Length; i++)
        {
            var day = first.AddDays(i);
            var cell = cells[i];
            cell.Update(day, day == now.Date, day == selected?.Date, day.Month == month.Month, rowHeight, agenda.On(day));
            if (focused == day) replacement = cell.Button;
        }
        if (replacement is not null && !replacement.IsKeyboardFocused) replacement.Focus();
        MoveSelection();
        if (previousMonth is { } prior && prior != firstMonth && IsVisible && IsLoaded)
        {
            if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
            {
                double velocity = slide.Velocity;
                if (Math.Abs(slide.Value) < .05) slide.SnapTo(firstMonth < prior ? -12 : 12);
                slide.To(0, velocity: velocity);
            }
            else MotionEffects.Enter(this);
        }
    }

    private void MoveSelection()
    {
        var selected = rendered?.Selected;
        if (selected is null) { selection.Move(Rect.Empty); return; }
        foreach (var cell in cells)
        {
            if (!Equals(cell.Button.Tag, selected) || cell.Button.ActualWidth <= 0) continue;
            selection.Move(new Rect(cell.Button.TranslatePoint(new Point(), this), cell.Button.RenderSize));
            return;
        }
        selection.Move(Rect.Empty);
    }

    private sealed class DayCell
    {
        private readonly Border badge = new() { BorderThickness = new Thickness(1) };
        private readonly TextBlock digit = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly Ellipse[] dots = new Ellipse[3];
        private readonly ColorSpring[] inks = new ColorSpring[3];
        private readonly bool shellTheme;
        private DateTime? shownToday;
        internal Button Button { get; }

        internal DayCell(Action<DateTime> select, bool shellTheme)
        {
            this.shellTheme = shellTheme;
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            badge.Child = digit;
            content.Children.Add(badge);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 3, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < dots.Length; i++)
            {
                var dot = dots[i] = new Ellipse { Width = 3, Height = 3,
                    Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0), Opacity = 0, IsHitTestVisible = false };
                inks[i] = new ColorSpring(dot, Colors.Transparent);
                dot.Fill = inks[i].Brush;
                row.Children.Add(dot);
            }
            content.Children.Add(row);
            Button = new Button { Content = content, Padding = new Thickness(0),
                Style = OverlayHost.ShellStyle(shellTheme ? "ShellButton" : "CalendarMonthDayButton") };
            Button.Background = Button.BorderBrush = Brushes.Transparent;
            Button.Click += (_, _) => { if (Button.Tag is DateTime day) select(day); };
        }

        internal void Update(DateTime date, bool today, bool chosen, bool inMonth, double rowHeight, IReadOnlyList<IslandAppointment> events)
        {
            Button.Tag = date;
            Button.Height = rowHeight;
            var size = Math.Min(24, rowHeight - 3);
            badge.Width = badge.Height = size;
            badge.CornerRadius = new CornerRadius(size / 2);
            digit.Text = date.Day.ToString(CultureInfo.CurrentCulture);
            digit.FontSize = Math.Min(11, size * .62);
            digit.FontWeight = today || chosen ? FontWeights.Bold : FontWeights.Medium;
            digit.SetResourceReference(TextBlock.ForegroundProperty,
                chosen ? "Selection.Text" : inMonth ? shellTheme ? "Label.Primary" : "Island.Label" : "Label.Secondary");
            if (today) badge.SetResourceReference(Border.BorderBrushProperty, "Focus.Stroke");
            else badge.BorderBrush = Brushes.Transparent;
            if (today && shownToday != date && Button.IsLoaded && Button.IsVisible) MotionEffects.Enter(badge);
            shownToday = today ? date : null;
            var colors = events.Select(entry => entry.CalendarColor).Distinct().Take(3).ToArray();
            for (int i = 0; i < dots.Length; i++)
            {
                bool show = i < colors.Length;
                inks[i].Retarget(show ? Theme.Environment.ContrastActive || shellTheme ? ThemeInk.Color("Label.Primary") : colors[i] : Colors.Transparent);
                if (Button.IsVisible && Button.IsLoaded) MotionEffects.Opacity(dots[i], show ? 1 : 0);
                else dots[i].Opacity = show ? 1 : 0;
            }
            var label = date.ToString("D", CultureInfo.CurrentUICulture);
            AutomationProperties.SetName(Button, label);
            AutomationProperties.SetItemStatus(Button, string.Join(", ", new[] { today ? Text("IslandCalendarToday") : "",
                colors.Length > 0 ? Text("IslandCalendarHasEvents") : "", chosen ? Text("IslandCalendarSelectedDay") : "" }
                .Where(value => value.Length > 0)));
            Button.ToolTip = label;
        }
    }
}
