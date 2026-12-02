using System;
using System.Globalization;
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
    private const double CameraPadding = 6;

    private readonly Button leading;
    private readonly IconMorph timerIcon;
    private readonly ColorSpring calendarInk;
    private FrameworkElement? currentMark;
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
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(centerWidth) });
        ColumnDefinitions.Add(new ColumnDefinition());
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
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(inset(9, 0), 0, CameraPadding, 0) };
        marks.Children.Add(calendarReading);
        agentMark = IslandCompactAgent.CreateMark(inset);
        marks.Children.Add(agentMark);
        calendarInk = new ColorSpring(calendarDot, Colors.Transparent);
        calendarDot.Fill = calendarInk.Brush;
        SetResourceReference(TextBlock.ForegroundProperty, "Island.TimerInk");
        if (TryFindResource("Island.TimerInk") is Brush timerInk) digits.Ink = timerInk;
        foreach (FrameworkElement mark in marks.Children) mark.Opacity = 0;
        IsVisibleChanged += (_, _) => { if (!IsVisible) ResetMarks(); };
        leading = Wing(marks, () => openLeading(companion == IslandCompactActivity.None ? IslandCompactActivity.Timer : companion));
        Children.Add(leading);
        readingInset = inset(16 * .72, 0);
        var reading = new Viewbox
        {
            Child = digits, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Reading = Wing(new Border { Padding = new Thickness(CameraPadding, 0, readingInset, 0), Child = reading }, openTimer);
        SetColumn(Reading, 2);
        Children.Add(Reading);
    }

    private static Button Wing(FrameworkElement content, Action open)
    {
        var button = new Button { Content = content, ClipToBounds = true,
            Style = OverlayHost.ShellStyle("IslandDownloadFileButton") };
        button.Click += (_, _) => open();
        return button;
    }

    internal void Update(IslandTimer timer, IslandCompactActivity partner, string phase, MediaSnapshot? music,
        IslandCalendarCountdown? calendar, DateTime now, int calendarLeadMinutes)
    {
        companion = partner;
        ShowMark(partner switch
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
            var face = new Typeface(leading.FontFamily, leading.FontStyle, FontWeights.Medium, leading.FontStretch);
            var shape = IslandCompactCalendar.ClockShape(calendar, calendarLeadMinutes);
            double shapeWidth = new FormattedText(shape, CultureInfo.CurrentUICulture, FlowDirection, face, 13, Dako.ThemeInk.Island,
                VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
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
        return Math.Clamp(Math.Ceiling(Math.Max(digits.DesiredSize.Width + readingInset, markWidth) + CameraPadding), 44, 64);
    }


    private void ShowMark(FrameworkElement next)
    {
        if (currentMark == next) return;
        var previous = currentMark;
        currentMark = next;
        if (!IsVisible || !IsLoaded || Theme.Environment.Motion == MotionLevel.Off || Theme.Environment.ContrastActive)
        {
            ResetMarks();
            return;
        }
        if (previous is not null) MotionEffects.Opacity(previous, 0);
        MotionEffects.Opacity(next, 1);
        if (Theme.Environment.Motion != MotionLevel.Full) return;
        var shift = next.RenderTransform as TranslateTransform ?? new TranslateTransform();
        next.RenderTransform = shift;
        double from = shift.X;
        MotionEffects.Apply(shift, TranslateTransform.XProperty,
            SpringAnimation.Bake(Tokens.Settle, Math.Abs(from) < .05 ? -4 : from, 0));
    }

    private void ResetMarks()
    {
        if (leading?.Content is not Grid marks) return;
        foreach (FrameworkElement mark in marks.Children)
        {
            MotionEffects.Apply(mark, OpacityProperty, null);
            mark.Opacity = mark == currentMark ? 1 : 0;
            if (mark.RenderTransform is TranslateTransform shift)
                MotionEffects.Apply(shift, TranslateTransform.XProperty, null);
        }
    }
}