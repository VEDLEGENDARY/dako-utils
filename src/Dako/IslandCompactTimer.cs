using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Dako.Icons;
using Dako.Motion;

namespace Dako;

internal sealed class IslandCompactTimer : Grid
{
    internal const double MinimumRoom = 64;

    private readonly Button leading;
    private readonly IconMorph timerIcon;
    private readonly ColorSpring calendarInk;
    private readonly IslandCompactMarkSwitcher markSwitcher;
    private readonly Image downloadIcon;
    private readonly IslandCompactArtwork musicArtwork = new();
    private readonly StackPanel calendarMark = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Viewbox calendarReading;
    private readonly Ellipse calendarDot = IslandCompactCalendar.CreateDot(4);
    private readonly Path agentMark;
    private readonly Dako.Controls.RollingText calendarClock = new(fontSize: 13, lineHeight: 17, weight: FontWeights.Medium);
    private readonly Dako.Controls.RollingText digits = new(fontSize: 16, lineHeight: 20,
        weight: FontWeights.Medium);
    private readonly double readingInset;
    private double calendarPreferredWidth;
    private IslandCompactActivity companion;
    internal Button Reading { get; }

    internal IslandCompactTimer(double centerWidth, double height, Func<double, double, double> inset,
        Image downloadIcon, Action openTimer, Action<IslandCompactActivity> openLeading)
    {
        this.downloadIcon = downloadIcon;
        Height = height;
        Visibility = Visibility.Collapsed;
        IslandCompactLayout.Columns(this, centerWidth);
        var marks = new Grid();
        timerIcon = new IconMorph { Symbol = Icon.Clock, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(inset(20, 10), 0, 0, 0), IsHitTestVisible = false };
        timerIcon.SetResourceReference(IconMorph.InkProperty, "Island.TimerInk");
        marks.Children.Add(timerIcon);
        downloadIcon.Width = downloadIcon.Height = 13;
        downloadIcon.HorizontalAlignment = HorizontalAlignment.Left;
        downloadIcon.Margin = new Thickness(inset(13, 6.5), 0, 0, 0);
        marks.Children.Add(downloadIcon);
        musicArtwork.Margin = new Thickness(inset(IslandCompactArtwork.Side, IslandCompactArtwork.Radius), 0, 0, 0);
        marks.Children.Add(musicArtwork);
        calendarMark.Children.Add(calendarDot);
        calendarMark.Children.Add(calendarClock);
        calendarReading = new Viewbox { Child = calendarMark, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(inset(9, 0), 0, IslandCompactLayout.CameraPadding, 0) };
        marks.Children.Add(calendarReading);
        agentMark = IslandCompactAgent.CreateMark(inset);
        marks.Children.Add(agentMark);
        calendarInk = new ColorSpring(calendarDot, Colors.Transparent);
        calendarDot.Fill = calendarInk.Brush;
        SetResourceReference(TextBlock.ForegroundProperty, "Island.TimerInk");
        if (TryFindResource("Island.TimerInk") is Brush timerInk) digits.Ink = timerInk;
        markSwitcher = new IslandCompactMarkSwitcher(marks);
        leading = IslandCompactLayout.Wing(marks, () => openLeading(companion == IslandCompactActivity.None ? IslandCompactActivity.Timer : companion));
        Children.Add(leading);
        readingInset = inset(16 * .72, 0);
        var reading = new Viewbox
        {
            Child = digits, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Reading = IslandCompactLayout.Wing(new Border { Padding = new Thickness(IslandCompactLayout.CameraPadding, 0, readingInset, 0), Child = reading }, openTimer);
        this.AddToColumn(Reading, 2);
    }

    internal void Update(IslandTimer timer, IslandCompactActivity partner, string phase, MediaSnapshot? music,
        IslandCalendarCountdown? calendar, DateTime now, int calendarLeadMinutes)
    {
        companion = partner;
        markSwitcher.Show(partner switch
        {
            IslandCompactActivity.Downloads => downloadIcon,
            IslandCompactActivity.Music => musicArtwork,
            IslandCompactActivity.Calendar => calendarReading,
            IslandCompactActivity.Agents => agentMark,
            _ => timerIcon
        });
        if (partner == IslandCompactActivity.Music)
            musicArtwork.Show(music?.Artwork);
        if (calendar is not null)
        {
            calendarInk.Retarget(calendar.Event.CalendarColor);
            calendarClock.Ink = IslandCompactCalendar.ClockInk(calendar.Ongoing);
            calendarClock.Update(IslandCompactCalendar.ClockValue(calendar, now), countsDown: true, staticSuffixLength: 2);
            var shape = IslandCompactCalendar.ClockShape(calendar, calendarLeadMinutes);
            double shapeWidth = IslandCompactLayout.Measure(this, leading, shape, 13, FontWeights.Medium);
            calendarPreferredWidth = calendarReading.Margin.Left + 10 + shapeWidth;
        }
        timerIcon.Symbol = timer.Finished ? Icon.Check : !timer.Running ? Icon.Pause :
            timer.Mode == TimerMode.Stopwatch ? Icon.Stopwatch : Icon.Clock;

        string display = timer.CompactDisplay;
        bool stopwatch = timer.Mode == TimerMode.Stopwatch;
        digits.Update(display, countsDown: !stopwatch, staticSuffixLength: stopwatch && display.Contains(':') ? 2 : 0);
        AutomationProperties.SetName(leading, partner switch
        {
            IslandCompactActivity.Downloads => IslandActivityPicker.Title(partner),
            IslandCompactActivity.Music => string.IsNullOrWhiteSpace(music?.Artist)
                ? music?.Title ?? IslandActivityPicker.Title(partner) : music.Title + ", " + music.Artist,
            IslandCompactActivity.Calendar when calendar is not null => IslandCompactCalendar.EventLabel(calendar) + ", " + calendarClock.Text,
            IslandCompactActivity.Agents => IslandActivityPicker.Title(partner),
            _ => phase
        });
        AutomationProperties.SetName(Reading, phase + ", " + timer.Display);
    }

    internal double PreferredWing(IslandCompactActivity partner)
    {
        if (partner == IslandCompactActivity.Downloads)
            return 80;
        digits.Measure(new Size(double.PositiveInfinity, 20));
        double markWidth = partner switch
        {
            IslandCompactActivity.Music => musicArtwork.Margin.Left + IslandCompactArtwork.Side,
            IslandCompactActivity.Calendar => calendarPreferredWidth,
            IslandCompactActivity.Agents => agentMark.Margin.Left + agentMark.Width,
            _ => 0
        };
        return Math.Clamp(Math.Ceiling(Math.Max(digits.DesiredSize.Width + readingInset, markWidth) + IslandCompactLayout.CameraPadding), 44, 64);
    }


}
