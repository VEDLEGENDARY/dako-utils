using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Dako.Motion;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class IslandCompactCalendar : Grid
{
    private static readonly Brush Mint = Dako.ThemeInk.Brush("Status.Success");
    private readonly ColumnDefinition center = new();
    private readonly ColumnDefinition trailing = new();
    private readonly double centerWidth;
    private readonly double inset;
    private readonly Button left;
    private readonly Button right;
    private readonly DockPanel eventName;
    private readonly StackPanel readings;
    private readonly Ellipse dot = CreateDot(5);
    private readonly Ellipse readingDot = CreateDot(4);
    private readonly Image download;
    private readonly Path agentMark;
    private readonly IslandCompactArtwork music = new();
    private readonly ColorSpring eventInk;
    private FrameworkElement? activeMark;
    private readonly TextBlock title = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Dako.ThemeInk.Island,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dako.Controls.RollingText clock = new(fontSize: 13, lineHeight: 17, weight: FontWeights.Medium);
    private readonly TextBlock eventTime = new() { FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Dako.ThemeInk.Island,
        Opacity = .55, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private IslandCompactActivity shownCompanion;
    internal IslandCalendarCountdown? Countdown { get; private set; }

    internal IslandCompactCalendar(double width, double height, Func<double, double, double> edgeInset,
        Image downloadIcon, Action openEvent, Action<IslandCompactActivity> openCompanion)
    {
        eventInk = new ColorSpring(this, ThemeInk.Color("Accent"));
        dot.Fill = readingDot.Fill = eventInk.Brush;
        centerWidth = width;
        inset = edgeInset(9, 0);
        Height = height;
        Visibility = Visibility.Collapsed;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(center);
        ColumnDefinitions.Add(trailing);
        eventName = new DockPanel { ClipToBounds = true, Margin = new Thickness(inset, 0, 0, 0) };
        eventName.Children.Add(dot);
        eventName.Children.Add(title);
        download = downloadIcon;
        download.Width = download.Height = 13;
        download.HorizontalAlignment = HorizontalAlignment.Left;
        download.Margin = new Thickness(edgeInset(13, 6.5), 0, 0, 0);
        music.Margin = new Thickness(edgeInset(IslandCompactArtwork.Side, IslandCompactArtwork.Radius), 0, 0, 0);
        var marks = new Grid();
        marks.Children.Add(eventName);
        marks.Children.Add(download);
        marks.Children.Add(music);
        agentMark = IslandCompactAgent.CreateMark(edgeInset);
        marks.Children.Add(agentMark);
        foreach (FrameworkElement mark in marks.Children) mark.Opacity = 0;
        left = Wing(marks, () =>
        {
            if (shownCompanion == IslandCompactActivity.None) openEvent();
            else openCompanion(shownCompanion);
        });
        Children.Add(left);

        readings = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
        readings.Children.Add(readingDot);
        readings.Children.Add(clock);
        readings.Children.Add(eventTime);
        right = Wing(readings, openEvent);
        SetColumn(right, 2);
        Children.Add(right);
    }

    internal static Ellipse CreateDot(double gap) => new()
    {
        Width = 6, Height = 6, Stroke = Dako.ThemeInk.Brush("Island.LabelSecondary"),
        StrokeThickness = .5, Margin = new Thickness(0, 0, gap, 0)
    };

    internal static Brush ClockInk(bool ongoing) => ongoing ? Mint : Dako.ThemeInk.Island;

    internal static string ClockValue(IslandCalendarCountdown countdown, DateTime now)
    {
        int remaining = countdown.RemainingSeconds(now);
        return $"{remaining / 60}:{remaining % 60:00}";
    }

    internal static string EventLabel(IslandCalendarCountdown countdown) =>
        Text(countdown.Ongoing ? "IslandCalendarOngoing" : "IslandCalendarNext") + ": " + countdown.Event.Title;

    internal static string ClockShape(IslandCalendarCountdown countdown, int leadMinutes) =>
        leadMinutes >= 100 && !countdown.Ongoing ? "000:00" : "00:00";

    internal double PreferredWing(IslandCalendarCountdown countdown, int leadMinutes, double room, IslandCompactActivity companion)
    {
        double width = Measure(ClockShape(countdown, leadMinutes), 13, FontWeights.Medium) + inset + 4;
        if (companion == IslandCompactActivity.None)
        {
            double timeWidth = Measure(TargetTime(countdown), 11, FontWeights.Medium) + 4;
            double titleWidth = Measure(countdown.Event.Title, 11, FontWeights.SemiBold) + inset + 11;
            width = Math.Max(titleWidth, width + timeWidth);
        }
        else
        {
            double markWidth = companion switch
            {
                IslandCompactActivity.Music => music.Margin.Left + IslandCompactArtwork.Side,
                IslandCompactActivity.Agents => agentMark.Margin.Left + agentMark.Width,
                _ => download.Margin.Left + 13
            };
            width = Math.Max(width + 10, markWidth);
        }
        double desired = Math.Clamp(Math.Ceiling(width), companion == IslandCompactActivity.None ? 72 : 44, 120);
        return room >= Math.Min(desired, 72) ? Math.Min(room, desired) : 0;
    }

    internal double Update(IslandCalendarCountdown countdown, DateTime now, int leadMinutes, double sideRoom,
        IslandCompactActivity companion, MediaSnapshot? track)
    {
        eventInk.Retarget(Theme.Environment.ContrastActive ? ThemeInk.Color("Label.Primary") : countdown.Event.CalendarColor);
        Countdown = countdown;
        title.Text = countdown.Event.Title;
        string clockValue = ClockValue(countdown, now);
        clock.Ink = ClockInk(countdown.Ongoing);
        clock.Update(clockValue, countsDown: true, staticSuffixLength: 2);
        eventTime.Text = TargetTime(countdown);

        double wing = PreferredWing(countdown, leadMinutes, sideRoom, companion);
        shownCompanion = wing > 0 ? companion : IslandCompactActivity.None;
        bool paired = shownCompanion != IslandCompactActivity.None;
        center.Width = new GridLength(wing > 0 ? centerWidth : 0);
        trailing.Width = wing > 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        eventName.HorizontalAlignment = wing > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        ShowMark(shownCompanion switch
        {
            IslandCompactActivity.Downloads => download,
            IslandCompactActivity.Music => music,
            IslandCompactActivity.Agents => agentMark,
            _ => eventName
        });
        if (shownCompanion == IslandCompactActivity.Music) music.Show(track?.Artwork);
        readingDot.Opacity = paired ? 1 : 0;
        readingDot.Width = paired ? 6 : 0;
        readingDot.Margin = paired ? new Thickness(0, 0, 4, 0) : new Thickness(0);
        readings.HorizontalAlignment = paired ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        readings.Margin = new Thickness(wing > 0 ? 4 : 6, 0, inset, 0);
        double readingWidth = Measure(ClockShape(countdown, leadMinutes), 13, FontWeights.Medium) + inset + 4;
        double timeWidth = Measure(eventTime.Text, 11, FontWeights.Medium) + 4;
        if (paired || wing < readingWidth + timeWidth) eventTime.Text = string.Empty;

        var label = EventLabel(countdown) + ", " + clockValue;
        AutomationProperties.SetName(right, label);
        AutomationProperties.SetName(left, paired ? IslandActivityPicker.Title(shownCompanion) : label);
        right.ToolTip = countdown.Event.Title;
        left.ToolTip = paired ? IslandActivityPicker.Title(shownCompanion) : countdown.Event.Title;
        return wing;
    }

    private void ShowMark(FrameworkElement next)
    {
        if (activeMark == next) return;
        if (IsVisible && IsLoaded)
        {
            if (activeMark is not null) MotionEffects.Opacity(activeMark, 0);
            MotionEffects.Opacity(next, 1);
        }
        else
        {
            if (activeMark is not null) activeMark.Opacity = 0;
            next.Opacity = 1;
        }
        activeMark = next;
    }

    private static string TargetTime(IslandCalendarCountdown countdown) =>
        (countdown.Ongoing ? "→ " : "· ") + countdown.Target.ToString("t", CultureInfo.CurrentCulture);

    private static Button Wing(FrameworkElement content, Action open)
    {
        var button = new Button { Content = content, ClipToBounds = true, Style = OverlayHost.ShellStyle("IslandDownloadFileButton") };
        button.Click += (_, _) => open();
        return button;
    }

    private double Measure(string text, double size, FontWeight weight) => new FormattedText(text, CultureInfo.CurrentUICulture,
        FlowDirection, new Typeface(right.FontFamily, right.FontStyle, weight, right.FontStretch), size, Dako.ThemeInk.Island,
        VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
}
