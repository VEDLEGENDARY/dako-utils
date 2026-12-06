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
    private void WatchKeepAwake(KeepAwakeFeature? feature)
    {
        if (watchedAwake == feature)
            return;
        if (watchedAwake is not null)
            watchedAwake.StateChanged -= KeepAwakeChanged;
        watchedAwake = feature;
        if (watchedAwake is not null)
            watchedAwake.StateChanged += KeepAwakeChanged;
    }

    private void KeepAwakeChanged()
    {
        RefreshControlsState();
        RenderActivity();
    }
    private static (bool Codex, bool Copilot, bool Claude, bool OpenCode) LiveAgentProviders(AppSettings settings) => settings.IslandShowLiveAgents
        ? (settings.IslandShowCodexActivity, settings.IslandShowCopilotActivity, settings.IslandShowClaudeActivity, settings.IslandShowOpenCodeActivity) : default;

    private void RefreshLiveAgents() => RefreshLiveAgents(force: false);

    private void RefreshLiveAgents(bool force)
    {
        var providers = LiveAgentProviders(readSettings());
        bool providersChanged = providers != liveAgentProviders;
        if (providersChanged)
        {
            liveAgentProviders = providers;
            agentCompletionJob?.Dispose();
            agentCompletionJob = null;
            completedAgent = null;
            liveAgentWatch?.Dispose();
            liveAgentWatch = null;
            if (providers != default && window is { } host)
            {
                var (codex, copilot, claude, openCode) = providers;
                liveAgentWatch = new AgentActivityWatch(IslandAgents.WatchPaths(codex, copilot, claude, openCode)
                    .Distinct(StringComparer.OrdinalIgnoreCase), host.Dispatcher, () => RefreshLiveAgents(force: true));
            }
            liveAgentRevision++;
            liveAgentRetry?.Dispose();
            liveAgentRetry = null;
            pendingLiveAgentRefresh = false;
            liveAgentTurns = [];
            nextLiveAgentRead = 0;
            nextWatcherAgentRead = 0;
        }
        if (providers == default || window is not { } island)
            return;
        pendingLiveAgentRefresh |= force || providersChanged;
        if (liveAgentReading)
            return;

        var now = Environment.TickCount64;
        if (pendingLiveAgentRefresh && now < nextWatcherAgentRead)
        {
            liveAgentRetry ??= UiScheduler.Current.After(island.Dispatcher,
                TimeSpan.FromMilliseconds(nextWatcherAgentRead - now), () =>
                {
                    liveAgentRetry = null;
                    RefreshLiveAgents(force: true);
                });
            return;
        }
        if (!pendingLiveAgentRefresh && now < nextLiveAgentRead)
            return;
        liveAgentRetry?.Dispose();
        liveAgentRetry = null;
        pendingLiveAgentRefresh = false;
        nextLiveAgentRead = now + 5000;
        nextWatcherAgentRead = now + 1500;
        liveAgentReading = true;
        _ = ReadLiveAgents(liveAgentRevision, providers);
    }

    private async Task ReadLiveAgents(int revision, (bool Codex, bool Copilot, bool Claude, bool OpenCode) providers)
    {
        IReadOnlyList<IslandAgentTurn> turns = [];
        bool read = false;
        try
        {
            turns = await IslandAgents.ReadLiveAsync(providers.Codex, providers.Copilot, providers.Claude, providers.OpenCode);
            read = true;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        { SettingsStore.Log(error); }
        finally { liveAgentReading = false; }
        if (read && revision == liveAgentRevision)
        {
            ShowFinishedAgent(turns);
            liveAgentTurns = turns;
            RenderActivity();
        }
        if (pendingLiveAgentRefresh)
            RefreshLiveAgents();
    }

    private void ShowFinishedAgent(IReadOnlyList<IslandAgentTurn> turns)
    {
        var now = DateTime.UtcNow;
        var finished = liveAgentTurns.FirstOrDefault(turn => now - turn.LastActivityUtc < IslandAgents.LiveIdle &&
            turns.All(next => next.Provider != turn.Provider || next.StartedUtc != turn.StartedUtc));
        if (finished is null || window?.IsVisible != true) return;
        completedAgent = finished;
        var hold = Dako.Motion.Tokens.PanelFade.TimeSpan * 3;
        agentCompletionUntil = Environment.TickCount64 + (long)hold.TotalMilliseconds;
        agentCompletionJob?.Dispose();
        agentCompletionJob = UiScheduler.Current.After(window.Dispatcher, hold, () =>
        {
            completedAgent = null;
            agentCompletionJob = null;
            RenderActivity();
        });
        mascot?.React(Dako.Core.MascotCue.Celebrate);
    }
    private void OpenCompactCompanion(IslandCompactActivity activity)
    {
        if (activity == IslandCompactActivity.Calendar)
        {
            OpenCalendarCountdown();
            return;
        }
        OpenCompactActivity(activity switch
        {
            IslandCompactActivity.Downloads => IslandSection.Downloads,
            IslandCompactActivity.Music => IslandSection.Music,
            IslandCompactActivity.Agents => IslandSection.Agents,
            _ => IslandSection.Timer
        });
    }

    private static double CompactEdgeInset(double boxHeight, double radius) =>
        IslandShape.CompactEdgeInset(CollapsedWidth, CollapsedHeight, boxHeight, radius);
    private IslandTimerPage TimerView()
    {
        var timer = new IslandTimerPage(clock, readSettings, save, RenderActivity)
        {
            MaxWidth = 344,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ObservePageSize(timer);
        return timer;
    }
    private IslandDownload? ActiveDownload => recentDownloads?.FirstOrDefault(file => file.InProgress && file.Active);

    private MediaSnapshot? CurrentCompactMusic => media is { Playing: true } || heldCompactTrack is not null ? media : null;

    private IslandCalendarCountdown? CurrentCalendarCountdown(AppSettings settings, DateTime now) =>
        IslandCalendarCountdown.Find(calendarCountdownFeed.Events, now, settings.IslandCalendarCountdown,
            settings.IslandCalendarTimeLeft, settings.IslandCalendarLeadMinutes, settings.IslandCalendarCountdownChoices);

    private KeepAwakeFeature? CurrentCompactAwake(AppSettings settings) =>
        settings.IslandShowKeepAwakeActivity && AvailableKeepAwake is { IsActive: true } awake ? awake : null;

    private IslandAgentTurn? CurrentCompactAgent(AppSettings settings, DateTime now)
    {
        var providers = LiveAgentProviders(settings);
        var utc = now.ToUniversalTime();
        return liveAgentTurns.FirstOrDefault(turn => utc - turn.LastActivityUtc < IslandAgents.LiveIdle && turn.Provider switch
        {
            "Codex" => providers.Codex,
            "GitHub Copilot" => providers.Copilot,
            "Claude" => providers.Claude,
            "OpenCode" => providers.OpenCode,
            _ => false
        }) ?? (Environment.TickCount64 < agentCompletionUntil ? completedAgent : null);
    }

    private IslandCompactActivity AvailableCompactActivities(IslandDownload? download, MediaSnapshot? music,
        IslandCalendarCountdown? calendar, KeepAwakeFeature? awake, IslandAgentTurn? agent) =>
        (clock.Active ? IslandCompactActivity.Timer : IslandCompactActivity.None) |
        (download is not null ? IslandCompactActivity.Downloads : IslandCompactActivity.None) |
        (calendar is not null ? IslandCompactActivity.Calendar : IslandCompactActivity.None) |
        (music is not null ? IslandCompactActivity.Music : IslandCompactActivity.None) |
        (awake is not null ? IslandCompactActivity.KeepAwake : IslandCompactActivity.None) |
        (agent is not null ? IslandCompactActivity.Agents : IslandCompactActivity.None);

    private void SelectCompactActivity(IslandCompactActivity activity, IslandCompactActivity companion = IslandCompactActivity.None)
    {
        var settings = readSettings();
        var now = DateTime.Now;
        var available = AvailableCompactActivities(ActiveDownload, CurrentCompactMusic, CurrentCalendarCountdown(settings, now),
            CurrentCompactAwake(settings), CurrentCompactAgent(settings, now));
        var combinations = ActivityArbiter.Companions(activity, available, clock.Running);
        if ((available & activity) == 0 || (companion != IslandCompactActivity.None && (combinations & companion) == 0))
            return;
        preferredCompactActivity = activity;
        preferredCompactCompanion = companion;
        RenderActivity();
    }

    internal bool ShowLevel(LevelKind kind, int value)
    {
        if (window?.IsVisible != true || expanded || levelHud is not { } hud || recordingSource?.LiveRecording is not null) return false;
        hud.Visibility = Visibility.Visible;
        hud.Update(kind, value);
        levelHudHide?.Dispose();
        levelHudHide = UiScheduler.Current.After(hud.Dispatcher, Motion.Tokens.LevelHudHold, () =>
        {
            levelHudHide = null;
            hud.Visibility = Visibility.Collapsed;
            RenderActivity();
        });
        RenderActivity();
        return true;
    }

    private void WatchRecording()
    {
        var next = capture?.Invoke();
        if (ReferenceEquals(next, recordingSource)) return;
        if (recordingSource is not null) recordingSource.StateChanged -= RenderActivity;
        recordingSource = next;
        if (recordingSource is not null) recordingSource.StateChanged += RenderActivity;
    }

    private void RenderActivity()
    {
        if (strip is null)
            return;
        var completion = Interlocked.Read(ref downloadCompleted);
        var activeDownload = ActiveDownload;
        var currentMusic = CurrentCompactMusic;
        var settings = readSettings();
        var now = DateTime.Now;
        var calendar = CurrentCalendarCountdown(settings, now);
        var awake = CurrentCompactAwake(settings);
        var agent = CurrentCompactAgent(settings, now);
        var available = AvailableCompactActivities(activeDownload, currentMusic, calendar, awake, agent);
        var timerCombinations = ActivityArbiter.Companions(IslandCompactActivity.Timer, available, clock.Running);
        var showCompletion = !clock.Active && completion > 0 && Environment.TickCount64 - completion < 6500;
        double sideRoom = topBar?.CompactSideRoom(CollapsedWidth)
            ?? Math.Max(0, Math.Floor((standaloneDisplayWidth - 24 - CollapsedWidth) / 2));
        if (available == IslandCompactActivity.None)
            preferredCompactActivity = preferredCompactCompanion = IslandCompactActivity.None;
        var (selected, companion) = ActivityArbiter.Resolve(available, preferredCompactActivity,
            preferredCompactCompanion, clock.Running);
        WatchRecording();
        var live = recordingSource?.LiveRecording;
        bool showRecording = !expanded && live is not null && recordingPresence is not null;
        if (recordingPresence is { } presence)
        {
            if (live is not null && !ReferenceEquals(live, shownRecording))
            {
                presence.Attach(() => live.Elapsed, live.MicrophoneTrack is { } mic ? () => mic.Peak : null);
                shownRecording = live;
            }
            if (live is null) shownRecording = null;
            presence.Visibility = showRecording ? Visibility.Visible : Visibility.Collapsed;
        }
        bool showHud = !showRecording && !expanded && levelHudHide is not null;
        if (levelHud is { } hud) hud.Visibility = showHud ? Visibility.Visible : Visibility.Collapsed;
        bool showPicker = !showHud && !showRecording && !expanded && !showCompletion && ActivityArbiter.Count(available) > 1 &&
            (activityPickerHovered || activityCombinationMenuOpen) && activityPicker is not null;
        if (showPicker)
            sideRoom = Math.Min(sideRoom, Math.Max(0, Math.Floor((standaloneDisplayWidth - 24 - CollapsedWidth) / 2) - IslandActivityPicker.SideInset));
        bool showDownload = !showHud && !showRecording && !expanded && selected == IslandCompactActivity.Downloads && !showCompletion &&
            sideRoom >= DownloadMinimumWing && downloadActivityButton is not null;
        bool showTimer = !showHud && !showRecording && !expanded && selected == IslandCompactActivity.Timer && sideRoom >= IslandCompactTimer.MinimumRoom && compactTimer is not null;
        bool showCalendar = !showHud && !showRecording && !expanded && selected == IslandCompactActivity.Calendar && !showCompletion && compactCalendar is not null;
        bool showMusic = !showHud && !showRecording && !expanded && selected == IslandCompactActivity.Music && !showCompletion && compactMusic is not null;
        bool showAwake = !showHud && !showRecording && !expanded && selected == IslandCompactActivity.KeepAwake && !showCompletion &&
            sideRoom >= IslandCompactTimer.MinimumRoom && compactAwake is not null;
        bool showAgent = !showHud && !showRecording && !expanded && selected == IslandCompactActivity.Agents && !showCompletion &&
            sideRoom >= IslandCompactAgent.MinimumRoom && compactAgent is not null;
        var title = clock.Active ? (clock.Finished ? Text("IslandTimerFinished") : clock.Display)
            : showCompletion ? "✓  " + Text("IslandDownloadComplete")
            : expanded || !settings.IslandTopBar ? "Dynamic Island" : string.Empty;
        strip.Text = expanded || clock.Active ? string.Empty : title;
        strip.Margin = settings.IslandAttachedNotch ? new Thickness(12, 7, 12, 5) : new Thickness(12, 4, 12, 2);
        bool showActivity = showHud || showRecording || showDownload || showTimer || showMusic || showCalendar || showAwake || showAgent;
        strip.Visibility = expanded || showActivity || showPicker ? Visibility.Collapsed : Visibility.Visible;
        if (activityPickerHeaderSpace is not null)
            activityPickerHeaderSpace.Visibility = showPicker && !showActivity ? Visibility.Visible : Visibility.Collapsed;
        double wing = 0;
        double agentWing = 0;
        if (compactAgent is { } agentStrip)
        {
            if ((showAgent || (showPicker && sideRoom >= IslandCompactAgent.MinimumRoom)) && agent is not null)
            {
                var visibleTurns = liveAgentTurns.Where(turn => now.ToUniversalTime() - turn.LastActivityUtc < IslandAgents.LiveIdle)
                    .DistinctBy(turn => turn.Provider).ToArray();
                bool complete = visibleTurns.Length == 0 && ReferenceEquals(agent, completedAgent);
                agentWing = Math.Min(sideRoom, agentStrip.Update(agent, now, visibleTurns.Length == 0 ? [agent] : visibleTurns, complete));
                if (showAgent)
                    wing = agentWing;
            }
            agentStrip.Visibility = showAgent ? Visibility.Visible : Visibility.Collapsed;
        }
        double awakeWing = 0;
        if (compactAwake is { } awakeStrip)
        {
            if ((showAwake || (showPicker && sideRoom >= IslandCompactTimer.MinimumRoom)) && awake is not null)
            {
                awakeWing = Math.Min(sideRoom, awakeStrip.Update(awake.Remaining, awake.IsConditional));
                if (showAwake)
                    wing = awakeWing;
            }
            awakeStrip.Visibility = showAwake ? Visibility.Visible : Visibility.Collapsed;
        }
        double preferredCalendarWing = 0;
        if (compactCalendar is { } calendarStrip)
        {
            if (showCalendar && calendar is not null)
                wing = calendarStrip.Update(calendar, now, settings.IslandCalendarLeadMinutes, sideRoom, companion, currentMusic);
            if (showPicker && calendar is not null)
            {
                int lead = settings.IslandCalendarLeadMinutes;
                preferredCalendarWing = calendarStrip.PreferredWing(calendar, lead, sideRoom, IslandCompactActivity.None);
                var combinations = ActivityArbiter.Companions(IslandCompactActivity.Calendar, available, clock.Running);
                foreach (var partner in ActivityArbiter.Choices(combinations))
                    preferredCalendarWing = Math.Max(preferredCalendarWing,
                        calendarStrip.PreferredWing(calendar, lead, sideRoom, partner));
            }
            calendarStrip.Visibility = showCalendar ? Visibility.Visible : Visibility.Collapsed;
        }
        if (compactMusic is { } musicStrip)
        {
            if (showMusic && currentMusic is not null)
            {
                wing = IslandCompactMusic.WingWidth(sideRoom);
                musicStrip.Update(currentMusic, wing, settings.IslandLiveSpectrum);
            }
            musicStrip.Visibility = showMusic ? Visibility.Visible : Visibility.Collapsed;
        }
        double preferredTimerWing = 0;
        if (compactTimer is { } timerStrip)
        {
            if (showTimer || (showPicker && clock.Active && sideRoom >= IslandCompactTimer.MinimumRoom))
            {
                string phase = clock.Finished ? Text("IslandTimerFinished") : clock.Mode switch
                {
                    TimerMode.Stopwatch => Text("IslandStopwatch"),
                    TimerMode.Pomodoro => Text(clock.IsBreak ? "IslandPomodoroBreak" : "IslandPomodoroFocus"),
                    _ => Text("IslandTimer")
                };
                var timerCompanion = selected == IslandCompactActivity.Timer ? companion : IslandCompactActivity.None;
                timerStrip.Update(clock, timerCompanion, phase, currentMusic, calendar, now, settings.IslandCalendarLeadMinutes);
                if (showTimer)
                    wing = Math.Min(sideRoom, timerStrip.PreferredWing(companion));
                if (showPicker)
                {
                    double widest = timerStrip.PreferredWing(IslandCompactActivity.None);
                    foreach (var partner in ActivityArbiter.Choices(timerCombinations))
                        widest = Math.Max(widest, timerStrip.PreferredWing(partner));
                    preferredTimerWing = Math.Min(sideRoom, widest);
                }
            }
            timerStrip.Visibility = showTimer ? Visibility.Visible : Visibility.Collapsed;
        }
        double downloadWing = 0;
        if (downloadActivityButton is { } downloadButton && downloadActivityName is { } downloadName)
        {
            downloadButton.Visibility = showDownload ? Visibility.Visible : Visibility.Collapsed;
            if ((showDownload || showPicker) && activeDownload is not null)
            {
                if (downloadName.FullText != activeDownload.DisplayName)
                {
                    downloadName.FullText = activeDownload.DisplayName;
                    AutomationProperties.SetName(downloadButton, activeDownload.DisplayName);
                    downloadButton.ToolTip = activeDownload.DisplayName;
                }
                double preferredWing = sideRoom >= DownloadNameRoomThreshold && !string.IsNullOrWhiteSpace(downloadName.FullText)
                    ? Math.Clamp(Math.Ceiling(CompactEdgeInset(DownloadArrowSize, DownloadArrowSize / 2) + DownloadArrowSize +
                        DownloadArrowGap + Math.Ceiling(downloadName.MeasureFullText()) + DownloadNameTrailingInset),
                        DownloadNameMinimumWing, DownloadNameMaximumWing)
                    : DownloadShortWing;
                downloadWing = sideRoom >= DownloadMinimumWing ? Math.Min(sideRoom, preferredWing) : 0;
                if (showDownload)
                    wing = downloadWing;
                downloadName.Visibility = downloadWing >= DownloadNameMinimumWing ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        if (activityPicker is { } picker)
        {
            picker.Visibility = showPicker ? Visibility.Visible : Visibility.Collapsed;
            if (showPicker)
                picker.Update(available, selected, companion, clock.Running);
            else
                picker.CloseMenu();
        }
        bool nextCompactActivity = !expanded && !showPicker && showActivity;
        bool compactChange = !expanded && !showPicker && compactActivityOn != nextCompactActivity;
        compactActivityOn = nextCompactActivity;
        capsule?.SetActivities(nextCompactActivity && wing >= 32 &&
            ((showTimer || showCalendar) && companion != IslandCompactActivity.None ||
              showAgent && liveAgentTurns.Select(turn => turn.Provider).Distinct().Take(2).Count() == 2),
            compactChange || !expanded && showCompletion && strip.Visibility == Visibility.Visible && completion != announcedDownload);
        if (!expanded && capsule is { } surface)
        {
            double stripWidth = CollapsedWidth + 2 * wing;
            if (compactTimer is not null)
                compactTimer.Width = showPicker ? stripWidth : double.NaN;
            if (compactMusic is not null)
                compactMusic.Width = showPicker ? stripWidth : double.NaN;
            if (compactCalendar is not null)
                compactCalendar.Width = showPicker ? stripWidth : double.NaN;
            if (compactAwake is not null)
                compactAwake.Width = showPicker ? stripWidth : double.NaN;
            if (compactAgent is not null)
                compactAgent.Width = showPicker ? stripWidth : double.NaN;
            if (downloadActivityButton is not null)
                downloadActivityButton.Width = showPicker ? stripWidth : double.NaN;
            double musicWing = currentMusic is not null ? IslandCompactMusic.WingWidth(sideRoom) : 0;
            double widestWing = Math.Max(Math.Max(awakeWing, agentWing),
                Math.Max(Math.Max(preferredTimerWing, preferredCalendarWing), Math.Max(musicWing, downloadWing)));
            double pickerWidth = showPicker && activityPicker is { } choices
                ? Math.Max(choices.PreferredWidth(), CollapsedWidth + 2 * widestWing + 2 * IslandActivityPicker.SideInset)
                : 0;
            // Live activities use their existing 32-DIP row so artwork and two-line labels remain readable.
            double idleHeight = settings.IslandAttachedNotch || showActivity ? CollapsedHeight : IdleCapsuleHeight;
            double maximumWidth = !showPicker && surface.Drawn.Height <= CollapsedHeight ? CollapsedWidth + 2 * sideRoom : double.PositiveInfinity;
            AnimateSize(new Size(showPicker ? Math.Min(pickerWidth, Math.Max(1, standaloneDisplayWidth - 24)) : stripWidth,
                showPicker ? CollapsedHeight + (activityPicker?.BodyHeight ?? 0) : idleHeight),
                animated: surface.Drawn.Width <= maximumWidth, maximumWidth: maximumWidth);
        }
        AutomationProperties.SetName(strip, title);
        if (showCompletion && strip.IsVisible && completion != announcedDownload)
        {
            announcedDownload = completion;
            AnnounceStrip();
        }
        if (pinButton is not null)
        {
            if (!pinned && pinButton.IsKeyboardFocusWithin)
                sectionsButton?.Focus();
            pinButton.Visibility = pinned && (calendarNavigation?.Visibility != Visibility.Visible || HeaderLeadingRoom >= 152)
                ? Visibility.Visible : Visibility.Collapsed;
            SetButtonLabel(pinButton, Text(pinned ? "IslandUnpin" : "IslandPin"));
        }
        UpdateControlsBand();
        ScheduleActivity();
    }
}
