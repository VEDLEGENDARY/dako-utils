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
    private void ScheduleActivity()
    {
        if (window?.IsVisible != true || suppressed)
            return;
        var settings = readSettings();
        bool seconds = clock.Running || CurrentCalendarCountdown(settings, DateTime.Now) is not null ||
            liveAgentTurns.Count > 0 ||
            expanded && !showingSections && embeddedFeature is null && media?.Playing == true &&
                activeSection is IslandSection.Music or IslandSection.Controls;
        bool dates = calendarCountdownFeed.Events.Count > 0 ||
            expanded && !showingSections && activeSection == IslandSection.Calendar;
        bool completion = !clock.Active && Interlocked.Read(ref downloadCompleted) is > 0 and var completedAt &&
            Environment.TickCount64 - completedAt < 6500;
        var now = Environment.TickCount64 * TimeSpan.TicksPerMillisecond;
        long? delay = null;
        if (seconds || dates || completion)
        {
            var boundary = seconds || completion ? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute;
            delay = boundary - DateTimeOffset.UtcNow.Ticks % boundary;
        }
        if (compactAwake?.Visibility == Visibility.Visible && CurrentCompactAwake(settings)?.Remaining is { Ticks: > 0 } remaining)
        {
            var offset = (remaining.Ticks - 1) % TimeSpan.TicksPerMinute + 1;
            var awakeDelay = Math.Max(offset, 25 * TimeSpan.TicksPerMillisecond);
            delay = Math.Min(delay ?? awakeDelay, awakeDelay);
        }
        if (delay is null)
        {
            activityJob?.Dispose();
            activityJob = null;
            return;
        }
        var due = now + delay.Value;
        if (activityJob is not null && activityDue <= due)
            return;
        activityJob?.Dispose();
        activityDue = due;
        activityJob = UiScheduler.Current.After(window.Dispatcher, TimeSpan.FromTicks(delay.Value), () =>
        {
            activityJob = null;
            var completed = clock.Finished;
            clock.Tick();
            if (calendarDate != DateTime.Today) CalendarChanged();
            if (expanded) timerPage?.Render();
            if (expanded && !showingSections && activeSection == IslandSection.Music && embeddedFeature is null)
                RenderMusic();
            calendarPage?.Tick(DateTime.Now);
            RenderActivity();
            if (clock.Finished && !completed)
            {
                mascot?.React(Dako.Core.MascotCue.Celebrate);
                System.Media.SystemSounds.Asterisk.Play();
                AnnounceStrip();
            }
        });
    }

    private void UpdatePageSchedule()
    {
        RefreshCalendarCountdown();
        if (window is null || !expanded || showingSections || embeddedFeature is not null)
        {
            mountedPage?.Deactivate();
            return;
        }
        mountedPage?.Activate();
        ScheduleActivity();
    }

    private void QueueMediaRead()
    {
        if (window is not { } host ||
            Interlocked.Exchange(ref mediaReadQueued, 1) != 0)
            return;
        host.Dispatcher.InvokeAsync(async () =>
        {
            Interlocked.Exchange(ref mediaReadQueued, 0);
            if (window != host || !host.IsVisible || suppressed || mediaCommandPending)
                return;
            try
            {
                var revision = lifecycle;
                if (mediaRead is { IsCompleted: false } current)
                {
                    try { await current; }
                    catch (Exception error) { SettingsStore.Log(error); }
                }
                if (revision == lifecycle && !suppressed && !mediaCommandPending && mediaRead is not { IsCompleted: false })
                    await (mediaRead = RefreshMediaAsync(revision));
            }
            catch (Exception error) { SettingsStore.Log(error); }
        }, DispatcherPriority.Background);
    }

    private int mediaReadQueued;

    // The shell can stay busy after focus returns to a regular desktop window.
}
