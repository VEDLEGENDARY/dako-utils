using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dako;

internal sealed class IslandCompactTimer : Grid
{
    internal const double MinimumRoom = 64;
    private const double CameraPadding = 6;
    private static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(255, 149, 0));
    private static readonly ImageSource TimerMark = Mark("M10,6 V11 L13,13 M8,1 H12");
    private static readonly ImageSource StopwatchMark = Mark("M10,6 V11 M8,1 H12 M15,4 L17,2");
    private static readonly ImageSource PausedMark = Mark("M8,7 V13 M12,7 V13");
    private static readonly ImageSource CompleteMark = Mark("M6,10 L9,13 14,7");

    private readonly Button leading;
    private readonly Image timerIcon;
    private readonly Image downloadIcon;
    private readonly IslandCompactArtwork musicArtwork = new();
    private readonly StackPanel calendarMark = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Viewbox calendarReading;
    private readonly Ellipse calendarDot = IslandCompactCalendar.CreateDot(4);
    private readonly Path agentMark;
    private readonly IslandRollingDigits calendarClock = new(fontSize: 13, lineHeight: 17, weight: FontWeights.Medium);
    private readonly IslandRollingDigits digits = new(fontSize: 16, lineHeight: 20,
        weight: FontWeights.Medium, foreground: Orange);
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
        timerIcon = new Image { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(inset(20, 10), 0, 0, 0), IsHitTestVisible = false };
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
        leading = Wing(marks, () => openLeading(companion == IslandCompactActivity.None ? IslandCompactActivity.Timer : companion));
        Children.Add(leading);
        readingInset = inset(16 * .72, 0);
        var reading = new Viewbox
        {
            Child = digits, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Reading = Wing(new Border { Padding = new Thickness(CameraPadding, 0, readingInset, 0), Child = reading }, openTimer);
        AutomationProperties.SetLiveSetting(Reading, AutomationLiveSetting.Polite);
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
        timerIcon.Visibility = partner == IslandCompactActivity.None ? Visibility.Visible : Visibility.Collapsed;
        downloadIcon.Visibility = partner == IslandCompactActivity.Downloads ? Visibility.Visible : Visibility.Collapsed;
        musicArtwork.Visibility = partner == IslandCompactActivity.Music ? Visibility.Visible : Visibility.Collapsed;
        calendarReading.Visibility = partner == IslandCompactActivity.Calendar ? Visibility.Visible : Visibility.Collapsed;
        agentMark.Visibility = partner == IslandCompactActivity.Agents ? Visibility.Visible : Visibility.Collapsed;
        if (partner == IslandCompactActivity.Music)
            musicArtwork.Show(music?.Artwork);
        if (calendar is not null)
        {
            if (calendarDot.Fill is not SolidColorBrush color || color.Color != calendar.Event.CalendarColor)
                calendarDot.Fill = new SolidColorBrush(calendar.Event.CalendarColor);
            calendarClock.Ink = IslandCompactCalendar.ClockInk(calendar.Ongoing);
            calendarClock.Update(IslandCompactCalendar.ClockValue(calendar, now), countsDown: true, staticSuffixLength: 2);
            var face = new Typeface(leading.FontFamily, leading.FontStyle, FontWeights.Medium, leading.FontStretch);
            var shape = IslandCompactCalendar.ClockShape(calendar, calendarLeadMinutes);
            double shapeWidth = new FormattedText(shape, CultureInfo.CurrentUICulture, FlowDirection, face, 13, Brushes.White,
                VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;
            calendarPreferredWidth = calendarReading.Margin.Left + 10 + shapeWidth;
        }
        timerIcon.Source = timer.Finished ? CompleteMark : !timer.Running ? PausedMark :
            timer.Mode == TimerMode.Stopwatch ? StopwatchMark : TimerMark;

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

    private static ImageSource Mark(string details)
    {
        var pen = new Pen(Orange, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round };
        var image = new DrawingImage(new DrawingGroup
        {
            Children = new DrawingCollection
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 20, 20))),
                new GeometryDrawing(null, pen, new EllipseGeometry(new Point(10, 11), 7, 7)),
                new GeometryDrawing(null, pen, Geometry.Parse(details))
            }
        });
        image.Freeze();
        return image;
    }
}
