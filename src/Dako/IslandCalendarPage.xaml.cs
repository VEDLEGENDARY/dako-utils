using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dako.Icons;
using Dako.Motion;
using System.Windows.Media;
using static Dako.ShellStrings;

namespace Dako;

internal partial class IslandCalendarPage : UserControl, IIslandPage
{
    private readonly Action chooseFile;
    private readonly Action openFile;
    private readonly Action restoreFocus;
    private readonly Action<IslandAppointment, bool> setCountdown;
    private readonly Action<bool> menuChanged;
    private readonly Func<AppSettings> read;
    private readonly IslandCalendarWeekStrip week;
    private readonly IslandCalendarMonthGrid month;
    private IReadOnlyList<IslandAppointment>? appointments;
    private (CalendarStamp Stamp, DateTime Focus)? loaded;
    private DateTime focus;
    private DateTime? selected;
    private IslandAppointment? reveal;
    private double bodyHeight;
    private int activation;
    private bool showingMonth;
    private bool active;
    private Task? refreshTask;
    private bool reading;
    private bool refreshQueued;
    private bool forced;
    private long renderedMinute;
    private AgendaRender? renderedAgenda;
    private readonly List<IslandCalendarCard> countdownRows = [];
    private readonly TranslateTransform dayShift = new();
    private readonly SpringDriver daySlide;

    private sealed record AgendaRender(IReadOnlyList<IslandAppointment> Items, DateTime? Selection, DateTime RenderedAt,
        DateTime NextBoundary, bool AllCountdowns, IReadOnlyDictionary<string, DateTime> CountdownChoices);

    internal IslandCalendarPage(string? file, Func<AppSettings> read, Action chooseFile, Action openFile,
        Action<DateTime> selectDay, Action<DateTime> selectMonthDay, Action restoreFocus,
        Action<IslandAppointment, bool> setCountdown, Action<bool> menuChanged)
    {
        FilePath = file;
        this.read = read;
        this.chooseFile = chooseFile;
        this.openFile = openFile;
        this.restoreFocus = restoreFocus;
        this.setCountdown = setCountdown;
        this.menuChanged = menuChanged;
        InitializeComponent();
        Entries.RenderTransform = dayShift;
        daySlide = new SpringDriver(0, Tokens.Settle, value => dayShift.X = value, .05);
        IsVisibleChanged += (_, _) => { if (!IsVisible) daySlide.SnapTo(0); };
        SetupIcon.Content = IconRegistry.Create(Icon.Clock, 26, "Island.LabelSecondary");
        week = new IslandCalendarWeekStrip(selectDay);
        month = new IslandCalendarMonthGrid(selectMonthDay);
        WeekStrip.Content = week;
        MonthView.Content = month;
        SetupCard.Visibility = file is null ? Visibility.Visible : Visibility.Collapsed;
        WeekView.Visibility = file is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal string? FilePath { get; }
    FrameworkElement IIslandPage.View => this;

    public void Activate()
    {
        if (active) return;
        active = true;
        _ = RefreshAsync();
    }

    public void Deactivate()
    {
        if (!active) return;
        active = false;
        activation++;
        daySlide.SnapTo(0);
        refreshQueued = forced = false;
    }

    internal void UpdatePosition(DateTime day, DateTime? selection, bool showMonth, double height,
        IslandAppointment? revealAppointment = null)
    {
        var before = selected ?? focus;
        var after = selection ?? day.Date;
        bool changedDay = focus != default && before != after && active && IsLoaded && IsVisible;
        bool sameMonth = focus.Year == day.Year && focus.Month == day.Month;
        focus = day.Date;
        selected = selection;
        showingMonth = showMonth;
        reveal ??= revealAppointment;
        bodyHeight = height;
        AgendaScroller.Height = Math.Max(0, height - 60);
        if (FilePath is null) return;
        WeekView.Visibility = showingMonth ? Visibility.Collapsed : Visibility.Visible;
        MonthView.Visibility = showingMonth ? Visibility.Visible : Visibility.Collapsed;
        if (!sameMonth)
            appointments = null;
        RenderDays(DateTime.Now);
        if (!changedDay || showMonth) return;
        MotionEffects.Enter(Entries);
        if (Theme.Environment.Motion == MotionLevel.Full && !Theme.Environment.ContrastActive)
        {
            double velocity = daySlide.Velocity;
            if (Math.Abs(daySlide.Value) < .05) daySlide.SnapTo(after < before ? -16 : 16);
            daySlide.To(0, velocity: velocity);
        }
    }

    internal void FocusWeekDay(DateTime date) =>
        week.Children.OfType<Button>().FirstOrDefault(button => Equals(button.Tag, date.Date))?.Focus();

    internal void Tick(DateTime now)
    {
        if (!active || appointments is null) return;
        if (renderedMinute != now.Ticks / TimeSpan.TicksPerMinute) RenderDays(now);
        foreach (var card in countdownRows) card.UpdateCountdown(now);
    }

    internal Task RefreshAsync(bool force = false)
    {
        if (!active || FilePath is not { } path) return Task.CompletedTask;
        refreshQueued = true;
        forced |= force;
        return reading ? refreshTask ?? Task.CompletedTask : refreshTask = DrainRefreshAsync(path);
    }

    private async Task DrainRefreshAsync(string path)
    {
        reading = true;
        try
        {
            while (refreshQueued && active)
            {
                var current = activation;
                var requested = new DateTime(focus.Year, focus.Month, 1);
                bool force = forced;
                refreshQueued = forced = false;
                try
                {
                    var stamp = await Task.Run(() => IslandCalendar.Stamp(path));
                    if (!IsCurrent(current, requested)) continue;
                    if (!force && appointments is not null && loaded == (stamp, requested))
                        continue;
                    if (force || appointments is null)
                        ShowStatus("IslandCalendarLoading", loading: true);
                    var items = await Task.Run(() => ReadRange(path, requested));
                    if (!IsCurrent(current, requested)) continue;
                    appointments = items;
                    loaded = (stamp, requested);
                    RenderDays(DateTime.Now);
                }
                catch (Exception error)
                {
                    if (!IsCurrent(current, requested)) continue;
                    appointments = null;
                    loaded = null;
                    const int sharingViolation = unchecked((int)0x80070020);
                    const int lockViolation = unchecked((int)0x80070021);
                    var busy = error is IOException && error.HResult is sharingViolation or lockViolation;
                    if (!busy) SettingsStore.Log(error);
                    ShowStatus(error switch
                    {
                        FileNotFoundException or DirectoryNotFoundException => "IslandCalendarMissing",
                        UnauthorizedAccessException => "IslandCalendarDenied",
                        IslandCalendarTooLargeException => "IslandCalendarTooLarge",
                        _ when busy => "IslandCalendarBusy",
                        _ => "IslandCalendarError"
                    });
                }
            }
        }
        finally { reading = false; }
    }

    private bool IsCurrent(int current, DateTime requested) =>
        active && activation == current && focus.Year == requested.Year && focus.Month == requested.Month;

    private static IReadOnlyList<IslandAppointment> ReadRange(string file, DateTime focus)
    {
        var first = IslandCalendar.WeekStart(new DateTime(focus.Year, focus.Month, 1));
        var last = first.AddDays(42);
        if (focus.Year == DateTime.Today.Year && focus.Month == DateTime.Today.Month && DateTime.Today.AddDays(7) > last)
            last = DateTime.Today.AddDays(7);
        return IslandCalendar.ReadRange(file, first, (last - first).Days);
    }

    private void RenderDays(DateTime now)
    {
        renderedMinute = now.Ticks / TimeSpan.TicksPerMinute;
        if (showingMonth)
            month.Update(focus, selected, now, appointments ?? [], bodyHeight);
        else
        {
            week.Update(focus, selected, now, appointments ?? []);
            if (appointments is { } items)
                RenderAgenda(items, now);
        }
    }

    private void RenderAgenda(IReadOnlyList<IslandAppointment> items, DateTime now)
    {
        var preferences = read();
        if (reveal is null && renderedAgenda is { } previous && ReferenceEquals(previous.Items, items) &&
            previous.Selection == selected && now >= previous.RenderedAt && now < previous.NextBoundary &&
            previous.AllCountdowns == preferences.IslandCalendarCountdown &&
            ReferenceEquals(previous.CountdownChoices, preferences.IslandCalendarCountdownChoices))
            return;

        var focused = Entries.IsKeyboardFocusWithin && Keyboard.FocusedElement is IslandCalendarCard activeCard
            ? activeCard.Tag as IslandAppointment : null;
        if (focused is not null) restoreFocus();
        Entries.Children.Clear();
        countdownRows.Clear();
        int entering = 0;
        bool animateRows = active && IsLoaded && IsVisible && renderedAgenda?.Selection != selected;

        var upcoming = items.FirstOrDefault(item => !item.AllDay && (item.End ?? item.Start) > now);
        var dates = selected is { } day ? new[] { day.Date } : Enumerable.Range(0, 7).Select(offset => now.Date.AddDays(offset));
        var agenda = CalendarIndex.For(items);
        IslandCalendarCard? replacement = null;
        foreach (var date in dates)
        {
            var events = agenda.On(date).Where(item => selected is not null || (item.End ?? item.Start) > now).ToArray();
            if (events.Length == 0) continue;
            var group = new StackPanel();
            group.SetResourceReference(MarginProperty, "Spacing.After12");
            if (selected is null)
            {
                var locale = CultureInfo.CurrentUICulture;
                var dayText = date == now.Date ? Text("IslandCalendarToday") : date.ToString("ddd", locale);
                var header = new TextBlock { Text = dayText + " · " +
                    date.ToString(locale.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), locale) };
                header.SetResourceReference(StyleProperty, "Type.Caption");
                header.SetResourceReference(TextBlock.ForegroundProperty, "Island.LabelSecondary");
                header.SetResourceReference(MarginProperty, "Spacing.After8");
                group.Children.Add(header);
            }

            foreach (var original in events)
            {
                var item = original with { DisplayDay = date };
                bool? countdown = !preferences.IslandCalendarCountdown && !item.AllDay && item.Start > now && item.CountdownKey.Length > 0
                    ? preferences.IslandCalendarCountdownChoices.ContainsKey(item.CountdownKey) : null;
                var card = new IslandCalendarCard(item, now, ReferenceEquals(original, upcoming), openFile,
                    countdown, chosen => setCountdown(item, chosen), menuChanged) { Tag = item };
                card.SetResourceReference(MarginProperty, "Spacing.After8");
                group.Children.Add(card);
                if (countdown == true) countdownRows.Add(card);
                if (animateRows) MotionEffects.Enter(card, entering++);
                if (item == focused) replacement = card;
                if (reveal is { } target && MatchesReveal(original, target))
                {
                    reveal = null;
                    card.Dispatcher.InvokeAsync(() => { if (active && card.IsVisible) card.BringIntoView(); }, DispatcherPriority.Loaded);
                }
            }
            Entries.Children.Add(group);
        }

        if (Entries.Children.Count == 0) ShowStatus("IslandCalendarEmpty");
        else
        {
            AgendaStatus.Visibility = Visibility.Collapsed;
            Loading.Visibility = Visibility.Collapsed;
            Entries.Visibility = Visibility.Visible;
            replacement?.Focus();
        }

        var nextBoundary = items.SelectMany(item => new[] { item.Start, item.End ?? item.Start })
            .Where(time => time > now).DefaultIfEmpty(now.Date.AddDays(1)).Min();
        renderedAgenda = new(items, selected, now, nextBoundary < now.Date.AddDays(1) ? nextBoundary : now.Date.AddDays(1),
            preferences.IslandCalendarCountdown, preferences.IslandCalendarCountdownChoices);
    }

    private static bool MatchesReveal(IslandAppointment item, IslandAppointment target) => target.CountdownKey.Length > 0
        ? item.CountdownKey == target.CountdownKey
        : item.Start == target.Start && item.End == target.End && item.Title == target.Title && item.CalendarName == target.CalendarName;

    private void ShowStatus(string key, bool loading = false)
    {
        renderedAgenda = null;
        countdownRows.Clear();
        Entries.Children.Clear();
        Entries.Visibility = Visibility.Collapsed;
        AgendaStatus.Visibility = Visibility.Visible;
        Loading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        StatusMessage.Text = Text(key);
    }

    private void ChooseFile(object sender, RoutedEventArgs args) => chooseFile();
}
