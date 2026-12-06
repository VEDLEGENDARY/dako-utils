using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dako.NotificationCenter;
using static Dako.ShellStrings;
using Forms = System.Windows.Forms;

namespace Dako;

internal sealed partial class DynamicIslandFeature
{
    private void RefreshCalendarCountdown()
    {
        var settings = readSettings();
        var stripFile = settings.IslandCalendarCountdown || settings.IslandCalendarTimeLeft ||
            settings.IslandCalendarCountdownChoices.Count > 0 ? settings.IslandCalendarFile : null;
        var visibleFile = expanded && !showingSections && activeSection == IslandSection.Calendar && embeddedFeature is null
            ? settings.IslandCalendarFile : null;
        var requested = stripFile ?? visibleFile;
        if (!string.Equals(watchedCalendar, requested, StringComparison.Ordinal))
        {
            calendarWatch?.Dispose();
            calendarWatch = null;
            calendarRetry?.Dispose();
            calendarRetry = null;
            watchedCalendar = requested;
        }
        if (requested is not null && calendarWatch is null && calendarRetry is null && window is { } calendarHost)
        {
            calendarWatch = CalendarStore.Watch(requested, calendarHost.Dispatcher, CalendarChanged);
            if (calendarWatch is null)
                calendarRetry = UiScheduler.Current.After(calendarHost.Dispatcher, TimeSpan.FromSeconds(30), () =>
                {
                    calendarRetry = null;
                    CalendarChanged();
                });
        }
        if (requested is null)
        {
            dateBoundary?.Dispose();
            dateBoundary = null;
        }
        else if (dateBoundary is null && window is { } host)
            dateBoundary = UiScheduler.Current.At(host.Dispatcher, DateTime.Today.AddDays(1), () =>
            {
                dateBoundary = null;
                CalendarChanged();
            });
        calendarDate = DateTime.Today;
        calendarCountdownFeed.Refresh(stripFile, RefreshCountdownChoices);
    }

    private void CalendarChanged()
    {
        RefreshCalendarCountdown();
        if (expanded && !showingSections && calendarPage is { } calendar)
        {
            if (!calendarBrowsing && calendarFocus != DateTime.Today)
            {
                calendarFocus = DateTime.Today;
                UpdateCalendarSurface();
                UpdateCalendarHeading();
            }
            _ = calendar.RefreshAsync();
        }
    }
    private void RefreshCountdownChoices()
    {
        var settings = readSettings();
        var choices = IslandCalendarCountdown.Reconcile(settings.IslandCalendarCountdownChoices, calendarCountdownFeed.Events, DateTime.Now);
        if (choices is not null)
            save(settings with { IslandCalendarCountdownChoices = choices });
        RenderActivity();
    }

    private void ChooseCalendarCountdown(IslandAppointment appointment, bool chosen)
    {
        var settings = readSettings();
        if (settings.IslandCalendarCountdown || appointment.AllDay || appointment.Start <= DateTime.Now ||
            appointment.CountdownKey.Length == 0 || !string.Equals(settings.IslandCalendarFile, calendarPage?.FilePath, StringComparison.Ordinal))
            return;
        var choices = new Dictionary<string, DateTime>(settings.IslandCalendarCountdownChoices, StringComparer.Ordinal);
        if (chosen)
            choices[appointment.CountdownKey] = appointment.End ?? appointment.Start;
        else
            choices.Remove(appointment.CountdownKey);
        save(settings with { IslandCalendarCountdownChoices = choices });
    }

    private void OpenCalendarCountdown()
    {
        if (CurrentCalendarCountdown(readSettings(), DateTime.Now) is { Event: var appointment })
        {
            calendarReveal = appointment;
            calendarFocus = appointment.Start.Date;
            calendarSelectedDay = calendarFocus;
            calendarBrowsing = true;
        }
        OpenCompactActivity(IslandSection.Calendar);
    }
    private IslandCalendarPage CalendarView()
    {
        calendarShowingMonth = false;
        if (!calendarBrowsing)
            calendarFocus = DateTime.Today;
        var file = readSettings().IslandCalendarFile;
        var calendar = new IslandCalendarPage(file, readSettings, ChooseCalendar,
            () => { if (file is not null && file == calendarPage?.FilePath) Open(file); },
            SelectCalendarDay, SelectCalendarMonthDay, () => sectionsButton?.Focus(),
            ChooseCalendarCountdown, TrackControlsMenu);
        calendar.UpdatePosition(calendarFocus, calendarSelectedDay, calendarShowingMonth, PageBudget, calendarReveal);
        calendarReveal = null;
        return calendar;
    }

    private void UpdateCalendarHeading()
    {
        bool visible = !showingSections && activeSection == IslandSection.Calendar && calendarPage?.FilePath is not null;
        if (calendarNavigation is not null)
            calendarNavigation.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (calendarHeading is not null)
        {
            calendarHeading.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            calendarHeading.MaxWidth = Math.Max(1, HeaderLeadingRoom - 34);
            UpdateCalendarMonthLabel();
            if (calendarShowingMonth) calendarHeading.SetResourceReference(Control.BackgroundProperty, "Island.StateHover");
            else calendarHeading.Background = Brushes.Transparent;
            AutomationProperties.SetItemStatus(calendarHeading, calendarShowingMonth ? Text("IslandCalendarSelectedDay") : string.Empty);
        }
        if (activeSection == IslandSection.Calendar && pageTitle is not null)
            pageTitle.Visibility = Visibility.Collapsed;
        if (pinButton is not null)
            pinButton.Visibility = pinned && (!visible || HeaderLeadingRoom >= 152) ? Visibility.Visible : Visibility.Collapsed;
        if (calendarNavigation is { Children.Count: >= 3 })
        {
            SetButtonLabel((Button)calendarNavigation.Children[0], Text(calendarShowingMonth ? "IslandCalendarPreviousMonth" : "IslandCalendarPreviousWeek"));
            SetButtonLabel((Button)calendarNavigation.Children[2], Text(calendarShowingMonth ? "IslandCalendarNextMonth" : "IslandCalendarNextWeek"));
        }
    }

    private void UpdateCalendarMonthLabel()
    {
        if (calendarHeading is null)
            return;
        string full = calendarFocus.ToString("Y", CultureInfo.CurrentUICulture);
        double width = calendarHeading.MaxWidth;
        var measure = new FormattedText(full, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(calendarHeading.FontFamily, calendarHeading.FontStyle, calendarHeading.FontWeight, calendarHeading.FontStretch),
            calendarHeading.FontSize, Dako.ThemeInk.Island, VisualTreeHelper.GetDpi(calendarHeading).PixelsPerDip);
        calendarHeading.Content = measure.Width + 14 <= width ? full : calendarFocus.ToString("MMM yyyy", CultureInfo.CurrentUICulture);
        SetButtonLabel(calendarHeading, Text("IslandCalendarMonth") + ": " + full);
    }

    private async void MoveCalendar(int weeks)
    {
        try
        {
            calendarFocus = weeks == 0 ? DateTime.Today : calendarShowingMonth
                ? new DateTime(calendarFocus.Year, calendarFocus.Month, 1).AddMonths(weeks) : calendarFocus.AddDays(weeks * 7);
            if (weeks == 0)
                calendarShowingMonth = false;
            calendarSelectedDay = calendarFocus.Date;
            calendarBrowsing = true;
            UpdateCalendarSurface();
            UpdateCalendarHeading();
            if (calendarPage is { } calendar)
                await calendar.RefreshAsync();
        }
        catch (ArgumentOutOfRangeException) { }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    private async void SelectCalendarDay(DateTime day)
    {
        if (calendarSelectedDay?.Date == day.Date)
        {
            calendarSelectedDay = null;
            calendarBrowsing = false;
            calendarFocus = DateTime.Today;
        }
        else
        {
            calendarSelectedDay = day.Date;
            calendarFocus = day.Date;
            calendarBrowsing = true;
        }
        UpdateCalendarHeading();
        UpdateCalendarSurface();
        if (calendarPage is { } calendar)
            await calendar.RefreshAsync();
    }

    private ContextMenu BuildCalendarMenu()
    {
        var menu = new SurfaceContextMenu { PlacementTarget = calendarHeading };
        var choose = new MenuItem { Header = Text("IslandCalendarChoose") };
        choose.Click += (_, _) => ChooseCalendar();
        menu.Items.Add(choose);
        var remove = new MenuItem { Header = Text("IslandCalendarRemove") };
        remove.Click += (_, _) => save(readSettings() with { IslandCalendarFile = null });
        menu.Items.Add(remove);
        var refresh = new MenuItem { Header = Text("IslandCalendarRefresh") };
        refresh.Click += async (_, _) => { if (calendarPage is { } calendar) await calendar.RefreshAsync(force: true); };
        menu.Items.Add(refresh);
        menu.Opened += (_, _) => islandMenuOpen = true;
        menu.Closed += (_, _) => { islandMenuOpen = false; ScheduleHover(); };
        return menu;
    }

    private void SetCalendarMonth(bool showing)
    {
        if (calendarPage?.FilePath is null)
            return;
        if (showing && !keyboardMode)
            OpenFromKeyboard();
        calendarShowingMonth = showing;
        UpdateCalendarSurface();
        UpdateCalendarHeading();
        if (keyboardMode)
            calendarHeading?.Focus();
    }

    private bool CloseCalendarMonth()
    {
        if (!calendarShowingMonth || showingSections || activeSection != IslandSection.Calendar)
            return false;
        SetCalendarMonth(false);
        return true;
    }

    private void SelectCalendarMonthDay(DateTime day)
    {
        calendarShowingMonth = false;
        calendarSelectedDay = null;
        SelectCalendarDay(day);
        UpdateCalendarSurface();
        if (keyboardMode)
            calendarPage?.FocusWeekDay(day);
    }

    private void UpdateCalendarSurface() =>
        calendarPage?.UpdatePosition(calendarFocus, calendarSelectedDay, calendarShowingMonth, PageBudget);

    private void ChooseCalendar()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "iCalendar (*.ics)|*.ics" };
        var keepOpen = pinned;
        pinned = true;
        try
        {
            if (dialog.ShowDialog() == true)
                save(readSettings() with { IslandCalendarFile = dialog.FileName });
        }
        finally
        {
            pinned = keepOpen;
            ScheduleHover();
            RenderActivity();
        }
    }
}
