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

internal sealed partial class DynamicIslandFeature(HotkeyService hotkeys, Func<AppSettings> readSettings, Action<AppSettings> save,
    Func<ScratchpadFeature?>? scratchpad = null, Func<ShelfFeature?>? shelf = null, Action? showSettings = null,
    Func<FrameworkElement?>? volumeMixer = null, Func<FrameworkElement?>? systemMonitor = null,
    Func<CaptureFeature?>? capture = null, Func<KeepAwakeFeature?>? keepAwake = null,
    Action? showAppPanel = null, Func<QuickToolsFeature?>? commandBar = null,
    Func<DisplaysFeature?>? displays = null, Action<string>? showControlSetup = null, Func<SoundFeature?>? sound = null,
    Func<FrameworkElement?>? networkMonitor = null, Func<IslandMetricKind, FrameworkElement?>? metricDetail = null,
    InputHookService? menuInput = null,
    Func<FrameworkElement?>? notificationMonitor = null) : IFeature
{
    internal const string Id = "dynamic-island";
    private const string OpenShortcut = "island.open";
    private const double CollapsedWidth = 166;
    internal const double CollapsedHeight = 32;
    private const double CapsuleBarHeight = 20;
    private const double CapsuleMargin = 2;
    private const double IdleCapsuleHeight = CapsuleBarHeight + 2 * CapsuleMargin;
    private const double DownloadShortWing = 56;
    private const double DownloadMinimumWing = 44;
    private const double DownloadNameMinimumWing = 64;
    private const double DownloadNameMaximumWing = 160;
    private const double DownloadNameRoomThreshold = 94;
    private const double DownloadArrowSize = 17;
    private const double DownloadArrowGap = 6;
    private const double DownloadNameTrailingInset = 4;
    private const double ExpandedWidth = 560;
    private const double HorizontalInset = 28;
    private const double HeaderHeight = 36;
    private const double PageGap = 12;
    private const double BottomInset = 16;
    private const double HeaderChrome = HeaderHeight + PageGap + BottomInset;
    private const double SectionSearchEmptyHeight = 140;
    private double OpenWidth => readSettings().IslandCompact ? 480 : ExpandedWidth;
    private double PageBudget => readSettings().IslandCompact ? 180 : 264;
    private double HeaderLeadingRoom => Math.Max(0, (OpenWidth - 2 * HorizontalInset - CollapsedWidth - 16) / 2);

    private readonly IslandStateMachine state = new();
    private IDisposable? hoverJob;
    private IDisposable? activityJob;
    private long activityDue;
    private IIslandPage? mountedPage;
    private IDisposable? downloadExpiry;
    private bool hoverQueued;
    private int resizeGeneration;
    private bool resizeInProgress;
    private IslandWindow? placement;
    private readonly IslandResizeMotion resizeMotion = new();
    private double resizeWidthLimit = double.PositiveInfinity;
    private double notchReservationWidth = CollapsedWidth;
    private IslandTransition hoverTransition;
    private int hoverDelay;
    private readonly Dictionary<Key, Action> sectionShortcuts = new();
    private IslandTopBar? topBar;
    private double standaloneDisplayWidth;
    private bool placementQueued;
    private readonly IslandTimer clock = new();
    private readonly IslandMedia mediaBridge = new();
    private string downloadsFolder = IslandDownloads.Folder();
    private Window? window;
    internal Window? NoticeAnchor => window is { IsVisible: true } ? window : null;
    internal bool ShowsRecordingPresence => recordingPresence?.IsVisible == true;
    private HwndSource? islandSource;
    private static readonly int TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
    private IDisposable? shortcut;
    private IntPtr keyboardReturnWindow;
    private bool keyboardMode;
    private IslandBody? capsule;
    private IslandMascot? mascot;
    private bool compactActivityOn;
    private RecordingPresence? recordingPresence;
    private LevelHudView? levelHud;
    private IDisposable? levelHudHide;
    private CaptureFeature? recordingSource;
    private DesktopRecording? shownRecording;
    private IslandExpandedView? details;
    private IslandArrival? arrival;
    private TextBlock? strip;
    private Button? downloadActivityButton;
    private MiddleEllipsisText? downloadActivityName;
    private IslandCompactTimer? compactTimer;
    private IslandCompactMusic? compactMusic;
    private IslandMusicPage? expandedMusic;
    private Window? lyricsWindow;
    private Button? lyricsButton;
    private readonly IslandTrackMotion expandedTrackMotion = new();
    private IslandCompactCalendar? compactCalendar;
    private IslandCompactAwake? compactAwake;
    private IslandCompactAgent? compactAgent;
    private IReadOnlyList<IslandAgentTurn> liveAgentTurns = [];
    private (bool Codex, bool Copilot, bool Claude, bool OpenCode) liveAgentProviders;
    private int liveAgentRevision;
    private bool liveAgentReading;
    private bool pendingLiveAgentRefresh;
    private IDisposable? liveAgentRetry;
    private long nextLiveAgentRead;
    private long nextWatcherAgentRead;
    private readonly IslandCalendarCountdownFeed calendarCountdownFeed = new();
    private IDisposable? calendarWatch;
    private IDisposable? calendarRetry;
    private IDisposable? dateBoundary;
    private KeepAwakeFeature? watchedAwake;
    private string? watchedCalendar;
    private DateTime calendarDate;
    private readonly DownloadIndex downloadIndex = new();
    private readonly ConcurrentDictionary<string, byte> downloadChanges = new(StringComparer.OrdinalIgnoreCase);
    private bool rebuildDownloads = true;
    private IslandAgentTurn? completedAgent;
    private long agentCompletionUntil;
    private IDisposable? agentCompletionJob;
    private IDisposable? liveAgentWatch;
    private IslandAppointment? calendarReveal;
    private MediaSnapshot? heldCompactTrack;
    private IslandActivityPicker? activityPicker;
    private FrameworkElement? activityPickerHeaderSpace;
    private IslandCompactActivity preferredCompactActivity;
    private bool activityPickerHovered;
    private bool activityCombinationMenuOpen;
    private IslandCompactActivity preferredCompactCompanion;
    private ContentControl? page;
    private ScrollViewer? pageScroller;
    private TextBlock? pageTitle;
    private IslandSectionSearch? sectionSearch;
    private Button? calendarHeading;
    private ContentControl? controlsBand;
    private ContentControl? brightnessBand;
    private IslandMusicCard? controlsMusic;
    private IslandControlToggleTile? awakeTile;
    private IslandReadingTile? timerTile;
    private IslandCalendarShortcut? calendarTile;
    private KeepAwakeFeature? AvailableKeepAwake => readSettings().InstalledFeatures.Contains(KeepAwakeFeature.Id) ? keepAwake?.Invoke() : null;
    private string displayedControlsKey = string.Empty;
    private IslandControlsPage? controlsPage;
    private string ControlsKey => readSettings().IslandControlOrder + "|" + readSettings().IslandHiddenControls + "|" +
        readSettings().IslandCompact + "|" + readSettings().IslandBrightnessEnabled + "|" + readSettings().IslandShowMascot + "|" +
        string.Join(',', IslandControls.Supported.Where(ControlAvailable));
    private bool ControlsToolsChanged => displayedControlTools != SectionTools || displayedControlsKey != ControlsKey;
    private (bool Mixer, bool Capture, bool Shelf, bool Monitor, bool Scratchpad) displayedControlTools;
    private StackPanel? calendarNavigation;
    private DateTime calendarFocus = DateTime.Today;
    private bool calendarBrowsing;
    private DateTime? calendarSelectedDay;
    private IslandCalendarPage? calendarPage;
    private bool calendarShowingMonth;
    private string sectionQuery = string.Empty;
    private Button? downloadsHeading;
    private bool downloadsMenuOpen;
    private bool islandMenuOpen;
    private bool downloadsFolderUnavailable;
    private int downloadsFolderGeneration;
    private Button? sectionsButton;
    private Button? pinButton;
    private StackPanel? leftRail;
    private StackPanel? rightRail;
    private bool showingSections;
    private (bool Mixer, bool Capture, bool Shelf, bool Monitor, bool Scratchpad) displayedSectionTools;
    private string? embeddedFeature;
    private string? selectedEmbeddedFeature;
    private IslandSection activeSection;
    private bool expanded { get => state.Expanded; set => state.Expanded = value; }
    private bool pinned { get => state.Pinned; set => state.Pinned = value; }
    private bool suppressed { get => state.Suppressed; set => state.Suppressed = value; }
    private int lifecycle;
    private Task? mediaRead;
    private bool mediaCommandPending;
    private bool mediaCommandFailed;
    private bool downloadsBusy;
    private int downloadsDirty = 1;
    private IDisposable? downloadEventScan;
    private long downloadCompleted;
    private long announcedDownload;
    private FileSystemWatcher? downloadsWatcher;
    private IReadOnlyList<IslandDownload>? recentDownloads;
    private MediaSnapshot? media;
    private TextBlock? mediaTitle;
    private TextBlock? artist;
    private Dako.Controls.ArtworkTransition? artwork;
    private TextBlock? artworkFallback;
    private Button? mediaPrevious;
    private Button? mediaNext;
    private FrameworkElement? musicControls;
    private TextBlock? musicHint;
    private Button? mediaToggle;
    private IslandTimerPage? timerPage;
    private IslandDownloadsPage? downloadsPage;
    public void Start(FeatureContext context)
    {
        lifecycle++;
        SyncDownloadsFolder();
        double restingHeight = readSettings().IslandAttachedNotch ? CollapsedHeight : IdleCapsuleHeight;
        window = OverlayHost.Create("Dynamic Island", false, CollapsedWidth, restingHeight, layered: true,
            showInTaskbar: Program.IslandPreview);
        placement = new IslandWindow(window);
        if (!Program.IslandPreview)
            OverlayHost.ExcludeFromCapture(window);
        window.SourceInitialized += (_, _) =>
        {
            if (window is null)
                return;
            islandSource = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            islandSource?.AddHook(OnIslandMessage);
        };
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.DpiChanged += (_, _) => QueuePlacement();
        window.Content = BuildSurface();
        KeyboardNavigation.SetTabNavigation(window, KeyboardNavigationMode.Cycle);
        window.PreviewKeyDown += OnIslandKeyDown;
        window.PreviewTextInput += (_, args) =>
        {
            if (keyboardMode && showingSections && sectionSearch is not null && !sectionSearch.IsKeyboardFocusWithin &&
                args.Text.Length > 0 && !args.Text.Any(char.IsControl))
            {
                sectionSearch.AppendText(args.Text);
                args.Handled = true;
            }
        };
        window.Deactivated += (_, _) => EndKeyboardMode(restoreFocus: false);
        shortcut = hotkeys.Register(OpenShortcut, Text("IslandFocus"), 7, 0x49, OpenFromKeyboard);
        context.Own(WindowCatalog.WatchForeground(_ => WatchForegroundLocation(), includeOwnProcess: true));
        WatchForegroundLocation();
        StartDownloadsWatcher();
        ScheduleDownloadEventScan();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        var startupRevision = lifecycle;
        window.Dispatcher.BeginInvoke(() =>
        {
            if (startupRevision != lifecycle || window is null)
                return;
            UpdateVisibility(IsFullscreen(WindowService.Foreground));
            RefreshCalendarCountdown();
            RefreshLiveAgents();
            WatchKeepAwake(AvailableKeepAwake);
            WatchRecording();
            RenderActivity();
        });
    }

    private WindowEvents? foregroundLocation;
    private uint foregroundLocationProcess;

    private void WatchForegroundLocation()
    {
        var process = WindowService.ProcessId(WindowService.Foreground);
        if (process == (uint)Environment.ProcessId)
            process = 0;
        if (process != foregroundLocationProcess)
        {
            foregroundLocation?.Dispose();
            foregroundLocation = null;
            foregroundLocationProcess = 0;
            if (process != 0)
            {
                try
                {
                    foregroundLocation = new WindowEvents(0x800B, 0x800B, (_, handle) =>
                    {
                        if (handle == WindowService.Foreground)
                            QueueFullscreenCheck();
                    }, reportError: SettingsStore.Log, processId: process);
                    foregroundLocationProcess = process;
                }
                catch (InvalidOperationException error) { SettingsStore.Log(error); }
            }
        }
        QueueFullscreenCheck();
    }

    public void Dispose()
    {
        lifecycle++;
        shortcut?.Dispose();
        shortcut = null;
        foregroundLocation?.Dispose();
        foregroundLocation = null;
        foregroundLocationProcess = 0;
        EndKeyboardMode(restoreFocus: true, closing: true);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        hoverJob?.Dispose();
        hoverJob = null;
        activityJob?.Dispose();
        activityJob = null;
        mountedPage?.Deactivate();
        mountedPage = null;
        downloadExpiry?.Dispose();
        downloadExpiry = null;
        mediaBridge.StopWatching();
        calendarWatch?.Dispose();
        calendarWatch = null;
        watchedCalendar = null;
        calendarRetry?.Dispose();
        calendarRetry = null;
        dateBoundary?.Dispose();
        dateBoundary = null;
        WatchKeepAwake(null);
        agentCompletionJob?.Dispose();
        agentCompletionJob = null;
        completedAgent = null;
        liveAgentWatch?.Dispose();
        liveAgentWatch = null;
        mediaCommandPending = mediaCommandFailed = false;
        islandSource?.RemoveHook(OnIslandMessage);
        islandSource = null;
        lyricsWindow?.Close();
        lyricsButton = null;
        timerPage = null;
        downloadsWatcher?.Dispose();
        downloadsWatcher = null;
        downloadEventScan?.Dispose();
        downloadEventScan = null;
        if (downloadsHeading?.ContextMenu is { } menu)
            menu.IsOpen = false;
        downloadsMenuOpen = false;
        if (capsule?.ContextMenu is { } islandMenu)
            islandMenu.IsOpen = false;
        islandMenuOpen = false;
        recentDownloads = null;
        downloadsPage = null;
        calendarPage = null;
        controlsPage = null;
        calendarShowingMonth = false;
        Interlocked.Exchange(ref downloadCompleted, 0);
        announcedDownload = 0;
        MarkDownloadsDirty();
        window?.Close();
        window = null;
        placementQueued = false;
        if (recordingSource is not null) recordingSource.StateChanged -= RenderActivity;
        recordingSource = null;
        levelHudHide?.Dispose();
        levelHudHide = null;
        levelHud = null;
        recordingPresence = null;
        shownRecording = null;
        capsule = null;
        mascot = null;
        compactActivityOn = false;
        resizeMotion.Reset();
        resizeInProgress = false;
        resizeWidthLimit = double.PositiveInfinity;
        notchReservationWidth = CollapsedWidth;
        standaloneDisplayWidth = 0;
        sectionShortcuts.Clear();
        topBar?.Dispose();
        topBar = null;
        strip = null;
        downloadActivityButton = null;
        downloadActivityName = null;
        compactTimer = null;
        compactMusic = null;
        expandedMusic = null;
        expandedTrackMotion.Reset();
        compactCalendar = null;
        compactAwake = null;
        compactAgent = null;
        liveAgentProviders = default;
        liveAgentRevision++;
        liveAgentRetry?.Dispose();
        liveAgentRetry = null;
        pendingLiveAgentRefresh = false;
        liveAgentTurns = [];
        nextLiveAgentRead = 0;
        nextWatcherAgentRead = 0;
        calendarCountdownFeed.Clear();
        calendarReveal = null;
        heldCompactTrack = null;
        activityPicker = null;
        activityPickerHeaderSpace = null;
        preferredCompactActivity = preferredCompactCompanion = IslandCompactActivity.None;
        activityPickerHovered = activityCombinationMenuOpen = false;
        details = null;
        arrival = null;
        page = null;
        pageScroller = null;
        pageTitle = null;
        sectionSearch = null;
        calendarHeading = null;
        controlsBand = null;
        brightnessBand = null;
        controlsMusic = null;
        awakeTile = null;
        timerTile = null;
        calendarTile = null;
        calendarNavigation = null;
        sectionQuery = string.Empty;
        downloadsHeading = null;
        sectionsButton = null;
        pinButton = null;
        leftRail = rightRail = null;
        pinned = expanded = false;
        suppressed = true;
        state.PointerInside = false;
        clock.Reset();
        media = null;
    }

    private void OnIslandKeyDown(object sender, KeyEventArgs args)
    {
        if (!keyboardMode || showingSections && sectionSearch?.IsComposing == true)
            return;
        if (args.Key == Key.Escape)
        {
            args.Handled = true;
            if (!BackFromMetric() && !CloseCalendarMonth())
            {
                if (showingSections && sectionSearch?.Query.Length > 0)
                    sectionSearch.Query = string.Empty;
                else
                    EndKeyboardMode(restoreFocus: true);
            }
        }
        else if (args.Key == Key.Tab && Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))
        {
            args.Handled = true;
            StepSection((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) &&
            sectionShortcuts.TryGetValue(args.Key == Key.System ? args.SystemKey : args.Key, out var open))
        {
            args.Handled = true;
            open();
        }
    }
}
