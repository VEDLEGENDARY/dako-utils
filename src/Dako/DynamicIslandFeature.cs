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

internal sealed class DynamicIslandFeature(HotkeyService hotkeys, Func<AppSettings> readSettings, Action<AppSettings> save,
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
    private HwndSource? islandSource;
    private static readonly int TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
    private IDisposable? shortcut;
    private IntPtr keyboardReturnWindow;
    private bool keyboardMode;
    private IslandBody? capsule;
    private IslandMascot? mascot;
    private bool compactActivityOn;
    private RecordingPresence? recordingPresence;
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
    private Image? artwork;
    private TextBlock? artworkFallback;
    private Button? mediaPrevious;
    private Button? mediaNext;
    private FrameworkElement? musicControls;
    private TextBlock? musicHint;
    private Button? mediaToggle;
    private StackPanel? playbackProgress;
    private Slider? playbackBar;
    private bool updatingPlayback;
    private MediaSnapshot? scrubTrack;
    private TextBlock? elapsedPlayback;
    private TextBlock? totalPlayback;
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
    public void SettingsChanged()
    {
        SyncDownloadsFolder();
        RefreshCalendarCountdown();
        if (calendarTile is { } calendarShortcut) _ = calendarShortcut.RefreshAsync();
        RefreshLiveAgents();
        WatchKeepAwake(AvailableKeepAwake);
        if (mountedPage is IslandAgentsPage agents)
            agents.Refresh();
        if (!readSettings().IslandLyricsEnabled)
            lyricsWindow?.Close();
        UpdateLyricsButton();
        timerPage?.Render();
        if (expanded && !showingSections && activeSection == IslandSection.Controls && embeddedFeature is null && ControlsToolsChanged)
            ShowSection(IslandSection.Controls);
        if (!showingSections && activeSection == IslandSection.Downloads)
            RenderDownloads();
        Reposition();
        RenderActivity();
        ScheduleHover();
        if (capsule is { } island)
            island.ShapeAttached = readSettings().IslandAttachedNotch;
        RefreshMascot();
        if (showingSections && (page?.Content is not IslandSectionGallery gallery ||
            gallery.Compact != readSettings().IslandCompact))
            ShowSections();
        if (details is not null)
            details.Width = OpenWidth - 2 * HorizontalInset;
        if (sectionSearch is not null)
            sectionSearch.AvailableWidth = Math.Max(1, HeaderLeadingRoom - 34);
        UpdateCalendarHeading();
        UpdateControlsBand();
        if (brightnessBand?.Content is IslandBrightnessControls brightnessControls)
            brightnessControls.SyncRefresh();
        if (pageScroller is not null)
            pageScroller.MaxHeight = PageViewportHeight;
        UpdateCalendarSurface();
        if (leftRail is not null)
            leftRail.Margin = RailMargin(HorizontalAlignment.Left);
        if (rightRail is not null)
            rightRail.Margin = RailMargin(HorizontalAlignment.Right);
        ResizeSection();
        if (selectedEmbeddedFeature is { } destination && !EmbeddedDestinationAvailable(destination))
        {
            selectedEmbeddedFeature = null;
            ShowSections();
        }
        else if (!showingSections && activeSection == IslandSection.Calendar && embeddedFeature is null &&
            !string.Equals(calendarPage?.FilePath, readSettings().IslandCalendarFile, StringComparison.Ordinal))
            ShowSection(IslandSection.Calendar);
        else if (!showingSections && activeSection == IslandSection.Controls && embeddedFeature is null &&
            ControlsToolsChanged)
            ShowSection(IslandSection.Controls);
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var block = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            block.Children.Add(new TextBlock { Text = "Dynamic Island", Foreground = Dako.ThemeInk.Island, FontWeight = FontWeights.SemiBold });
            var focus = UtilityUi.Button(Text("IslandFocus"), OpenFromKeyboard);
            focus.ToolTip = hotkeys.Describe(OpenShortcut);
            block.Children.Add(focus);
            var displayLabel = new TextBlock { Text = Text("IslandDisplay"), Foreground = Dako.ThemeInk.Island, Margin = new Thickness(0, 5, 0, 4) };
            block.Children.Add(displayLabel);
            var displays = new ComboBox();
            AutomationProperties.SetLabeledBy(displays, displayLabel);
            var primary = new ComboBoxItem { Content = Text("IslandPrimaryDisplay") };
            displays.Items.Add(primary);
            var preferred = readSettings().IslandDisplay;
            ComboBoxItem? selectedDisplay = null;
            foreach (var screen in Forms.Screen.AllScreens)
            {
                var choice = new ComboBoxItem { Content = screen.DeviceName, Tag = screen.DeviceName };
                displays.Items.Add(choice);
                if (string.Equals(preferred, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
                    selectedDisplay = choice;
            }
            if (!string.IsNullOrWhiteSpace(preferred) && selectedDisplay is null)
            {
                selectedDisplay = new ComboBoxItem
                {
                    Content = string.Format(Text("IslandDisplayDisconnected"), preferred),
                    IsEnabled = false
                };
                displays.Items.Add(selectedDisplay);
            }
            displays.SelectedItem = selectedDisplay ?? primary;
            displays.SelectionChanged += (_, _) =>
            {
                if (displays.SelectedItem is ComboBoxItem { IsEnabled: true } choice)
                    save(readSettings() with { IslandDisplay = choice.Tag as string });
            };
            block.Children.Add(displays);
            var current = readSettings();
            block.Children.Add(UtilityUi.Toggle(Text("IslandCompactSetting"), current.IslandCompact,
                value => save(readSettings() with { IslandCompact = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandTopBarSetting"), current.IslandTopBar,
                value => save(readSettings() with { IslandTopBar = value })));
            block.Children.Add(IslandControls.Settings(readSettings, save, ControlAvailable, SetupControl));
            block.Children.Add(UtilityUi.Toggle(Text("IslandCodexSetting"), current.IslandShowCodexActivity,
                value => save(readSettings() with { IslandShowCodexActivity = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandShowLiveAgents"), current.IslandShowLiveAgents,
                value => save(readSettings() with { IslandShowLiveAgents = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandClaudeActivity"), current.IslandShowClaudeActivity,
                value => save(readSettings() with { IslandShowClaudeActivity = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandCopilotActivity"), current.IslandShowCopilotActivity,
                value => save(readSettings() with { IslandShowCopilotActivity = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandOpenCodeActivity"), current.IslandShowOpenCodeActivity,
                value => save(readSettings() with { IslandShowOpenCodeActivity = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandShowKeepAwakeActivity"), current.IslandShowKeepAwakeActivity,
                value => save(readSettings() with { IslandShowKeepAwakeActivity = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandSpectrumSetting"), current.IslandLiveSpectrum,
                value => save(readSettings() with { IslandLiveSpectrum = value })));
            block.Children.Add(UtilityUi.Toggle(Text("LyricsSetting"), current.IslandLyricsEnabled,
                value => save(readSettings() with { IslandLyricsEnabled = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandMascotSetting"), current.IslandShowMascot,
                value => save(readSettings() with { IslandShowMascot = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandCalendarShowCountdown"), current.IslandCalendarCountdown,
                value => save(readSettings() with { IslandCalendarCountdown = value })));
            block.Children.Add(UtilityUi.Toggle(Text("IslandCalendarShowTimeLeft"), current.IslandCalendarTimeLeft,
                value => save(readSettings() with { IslandCalendarTimeLeft = value })));
            AddNumberChoice(Text("IslandCalendarCountdownLead"), [15, 30, 60, 120], current.IslandCalendarLeadMinutes,
                value => save(readSettings() with { IslandCalendarLeadMinutes = value }),
                value => string.Format(Text("IslandTimerMinutes"), value));
            AddNumberChoice("Open after hover", [100, 250, 500, 750, 1000], current.IslandHoverMilliseconds,
                value => save(readSettings() with { IslandHoverMilliseconds = value }));
            AddNumberChoice("Close after pointer leaves", [100, 180, 300, 500, 1000, 2000], current.IslandCloseMilliseconds,
                value => save(readSettings() with { IslandCloseMilliseconds = value }));
            return block;

            void AddNumberChoice(string label, int[] presets, int selected, Action<int> change, Func<int, string>? format = null)
            {
                block.Children.Add(Label(label, 12));
                var values = presets.Append(selected).Distinct().Order().ToArray();
                var choice = new ComboBox { ItemsSource = values.Select(value => format?.Invoke(value) ?? $"{value} ms").ToArray(),
                    SelectedIndex = Array.IndexOf(values, selected), Margin = new Thickness(0, 2, 0, 6) };
                System.Windows.Automation.AutomationProperties.SetName(choice, label);
                choice.SelectionChanged += (_, _) =>
                {
                    if (choice.SelectedIndex >= 0)
                        change(values[choice.SelectedIndex]);
                };
                block.Children.Add(choice);
            }
        }
    }

    private Grid BuildSurface()
    {
        var surface = new Grid();
        surface.Children.Add(BuildPill());
        leftRail = Rail(HorizontalAlignment.Left);
        rightRail = Rail(HorizontalAlignment.Right);
        AddRailButton(leftRail, "☷", Text("IslandSections"), () => ShowSections());
        AddRailButton(leftRail, "◷", SectionTitle(IslandSection.Timer), () => ShowSection(IslandSection.Timer));
        AddRailButton(rightRail, "⚙", Text("Settings"), showSettings);
        AddRailButton(rightRail, "♫", SectionTitle(IslandSection.Music), () => ShowSection(IslandSection.Music));
        surface.Children.Add(leftRail);
        surface.Children.Add(rightRail);
        RefreshMascot();
        foreach (var target in new FrameworkElement[] { capsule!, leftRail, rightRail })
        {
            target.MouseEnter += (_, _) => QueuePointer();
            target.MouseLeave += (_, _) => QueuePointer();
            target.PreviewMouseLeftButtonUp += (_, _) => QueuePointer();
            target.LostMouseCapture += (_, _) => QueuePointer();
            target.LostTouchCapture += (_, _) => QueuePointer();
        }
        return surface;
    }

    internal Rect? SummonOrigin()
    {
        if (capsule is not { IsVisible: true } body || PresentationSource.FromVisual(body) is null) return null;
        var size = body.Drawn;
        double left = (body.ActualWidth - size.Width) / 2;
        return new Rect(body.PointToScreen(new Point(left, 0)), body.PointToScreen(new Point(left + size.Width, size.Height)));
    }

    internal void CommandOpened() => mascot?.React(Dako.Core.MascotCue.Surprise);

    private void RefreshMascot()
    {
        if (rightRail is null || capsule is null) return;
        bool show = readSettings().IslandShowMascot;
        capsule.AllowDrop = show;
        if (show && mascot is null)
        {
            mascot = new IslandMascot();
            rightRail.Children.Add(mascot);
        }
        else if (!show && mascot is not null)
        {
            rightRail.Children.Remove(mascot);
            mascot = null;
        }
    }

    private StackPanel Rail(HorizontalAlignment side) => new()
    {
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top,
        Margin = RailMargin(side), Visibility = Visibility.Collapsed
    };

    private Thickness RailMargin(HorizontalAlignment side)
    {
        const double gutter = 5;
        return new Thickness(side == HorizontalAlignment.Left ? gutter : 5, 42,
            side == HorizontalAlignment.Right ? gutter : 5, 0);
    }

    private static void AddRailButton(StackPanel rail, string glyph, string label, Action? action)
    {
        if (action is null)
            return;
        var button = Chip(glyph, action);
        button.Style = OverlayHost.ShellStyle("IslandRailButton");
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        rail.Children.Add(button);
    }

    private IslandBody BuildPill()
    {
        double height = readSettings().IslandAttachedNotch ? CollapsedHeight : IdleCapsuleHeight;
        capsule = new IslandBody(new Size(CollapsedWidth, height), readSettings().IslandAttachedNotch, CapsuleMargin);
        capsule.SetResourceReference(Panel.BackgroundProperty, "Island.Body");
        capsule.PreviewMouseMove += (_, e) => mascot?.Look(e);
        capsule.MouseLeave += (_, _) => mascot?.React(Dako.Core.MascotCue.Leave);
        capsule.PreviewDragEnter += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) mascot?.React(Dako.Core.MascotCue.Surprise);
        };
        AutomationProperties.SetName(capsule, "Dynamic Island");
        var body = new StackPanel();
        strip = new TextBlock
        {
            Foreground = Dako.ThemeInk.Island, FontSize = 12, FontWeight = FontWeights.SemiBold, MinHeight = 15,
            Background = Brushes.Transparent,
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(12, 7, 12, 5), Cursor = Cursors.Hand, ToolTip = Text("IslandPinHint"),
            IsManipulationEnabled = true
        };
        strip.MouseLeftButtonUp += (_, args) =>
        {
            if (args.StylusDevice?.TabletDevice.Type != TabletDeviceType.Touch)
                TogglePin();
        };
        strip.ManipulationStarting += (_, args) =>
        {
            args.Mode = ManipulationModes.Translate;
            args.ManipulationContainer = capsule;
        };
        strip.ManipulationCompleted += (_, args) =>
        {
            if (!expanded || suppressed)
                return;
            ScheduleHover();
            CompleteStripGesture(args.TotalManipulation.Translation);
        };
        AutomationProperties.SetLiveSetting(strip, AutomationLiveSetting.Polite);
        if (shelf is not null)
        {
            var header = strip;
            var dropHighlight = new SolidColorBrush(Color.FromRgb(35, 53, 72));
            dropHighlight.Freeze();
            ShelfFeature.BindDropTarget(header, shelf, active =>
                header.Background = active ? dropHighlight : Brushes.Transparent);
        }
        body.Children.Add(strip);
        body.Children.Add(BuildDownloadActivity());
        recordingPresence = new RecordingPresence(() => { if (recordingSource is { } source) _ = source.ToggleRecordingAsync(); })
            { Visibility = Visibility.Collapsed, MinHeight = CollapsedHeight };
        body.Children.Add(recordingPresence);
        compactTimer = new IslandCompactTimer(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            DownloadStatusIcon(true, filled: true), () => OpenCompactActivity(IslandSection.Timer), OpenCompactCompanion);
        body.Children.Add(compactTimer);
        compactMusic = new IslandCompactMusic(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            () => OpenCompactActivity(IslandSection.Music), ToggleCompactMusic, SkipCompactTrack);
        body.Children.Add(compactMusic);
        compactCalendar = new IslandCompactCalendar(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            DownloadStatusIcon(true, filled: true), OpenCalendarCountdown, OpenCompactCompanion);
        body.Children.Add(compactCalendar);
        compactAwake = new IslandCompactAwake(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            () => OpenCompactActivity(IslandSection.Controls));
        body.Children.Add(compactAwake);
        compactAgent = new IslandCompactAgent(CollapsedWidth, CollapsedHeight, CompactEdgeInset,
            () => OpenCompactActivity(IslandSection.Agents));
        body.Children.Add(compactAgent);
        activityPickerHeaderSpace = new Border { Height = CollapsedHeight, Visibility = Visibility.Collapsed };
        body.Children.Add(activityPickerHeaderSpace);
        activityPicker = new IslandActivityPicker(activity => SelectCompactActivity(activity),
            SelectCompactActivity,
            open =>
            {
                activityCombinationMenuOpen = open;
                RenderActivity();
            });
        body.Children.Add(activityPicker);
        var chrome = details = new IslandExpandedView
        {
            Width = OpenWidth - 2 * HorizontalInset,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, BottomInset),
            Visibility = Visibility.Hidden
        };
        chrome.Header.Height = HeaderHeight;
        chrome.CenterSpace.Width = new GridLength(CollapsedWidth + 16);
        arrival = new IslandArrival(chrome);
        sectionsButton = chrome.Sections;
        sectionsButton.Content = IslandNavigationIcon("sections");
        sectionsButton.Click += (_, _) =>
        {
            if (showingSections) ReturnToSection();
            else if (!BackFromMetric()) ShowSections();
        };
        pinButton = chrome.Pin;
        pinButton.Content = IslandNavigationIcon("pin");
        pinButton.Click += (_, _) => TogglePin();
        SetButtonLabel(pinButton, Text("IslandPin"));

        brightnessBand = chrome.BrightnessBand;
        controlsBand = chrome.ControlsBand;
        calendarNavigation = chrome.CalendarNavigation;
        BindCalendarAction(chrome.CalendarBack, "back", "IslandCalendarPreviousWeek", () => MoveCalendar(-1));
        BindCalendarAction(chrome.CalendarToday, "today", "IslandCalendarToday", () => MoveCalendar(0));
        BindCalendarAction(chrome.CalendarForward, "forward", "IslandCalendarNextWeek", () => MoveCalendar(1));
        BindCalendarAction(chrome.CalendarFile, "external", "IslandCalendarOpen",
            () => { if (calendarPage?.FilePath is { } file) Open(file); });

        pageTitle = chrome.PageTitle;
        sectionSearch = new IslandSectionSearch { AvailableWidth = Math.Max(1, HeaderLeadingRoom - 34) };
        sectionSearch.QueryChanged += query => { sectionQuery = query; if (showingSections) ShowSections(resetHighlight: true); };
        sectionSearch.FocusRequested += () => { if (!keyboardMode) OpenFromKeyboard(); };
        sectionSearch.OpenResultRequested += () => (page?.Content as IslandSectionGallery)?.HighlightedResult?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        sectionSearch.NavigateResultsRequested += (key, modifiers) => (page?.Content as IslandSectionGallery)?.Navigate(key, sectionQuery.Length > 0, modifiers);
        chrome.SearchSlot.Content = sectionSearch;

        calendarHeading = chrome.CalendarHeading;
        calendarHeading.SizeChanged += (_, _) => UpdateCalendarMonthLabel();
        calendarHeading.Click += (_, _) => SetCalendarMonth(!calendarShowingMonth);
        calendarHeading.ContextMenu = BuildCalendarMenu();
        downloadsHeading = chrome.DownloadsHeading;
        downloadsHeading.Click += (_, _) => ShowDownloadsFolderMenu();
        strip.PreviewMouseWheel += (_, args) =>
        {
            StepSection(args.Delta < 0 ? 1 : -1);
            args.Handled = true;
        };
        page = chrome.Page;
        pageScroller = chrome.PageScroller;
        pageScroller.MaxHeight = PageBudget;
        body.Children.Add(details);
        capsule.Child = body;
        capsule.ContextMenu = BuildIslandMenu();
        ShowSections();
        return capsule;
    }

    private static void BindCalendarAction(Button button, string symbol, string title, Action action)
    {
        button.Content = IslandNavigationIcon(symbol);
        button.Click += (_, _) => action();
        SetButtonLabel(button, Text(title));
    }

    private Button BuildDownloadActivity()
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition());
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CollapsedWidth) });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        var leading = new DockPanel { ClipToBounds = true,
            Margin = new Thickness(CompactEdgeInset(DownloadArrowSize, DownloadArrowSize / 2), 0, DownloadNameTrailingInset, 0) };
        var arrow = DownloadStatusIcon(true, filled: true);
        arrow.Width = arrow.Height = DownloadArrowSize;
        arrow.Margin = new Thickness(0, 0, DownloadArrowGap, 0);
        DockPanel.SetDock(arrow, Dock.Left);
        leading.Children.Add(arrow);
        downloadActivityName = new MiddleEllipsisText(string.Empty)
        {
            FontSize = 11, FontWeight = FontWeights.Medium,
            Foreground = Dako.ThemeInk.Island, VerticalAlignment = VerticalAlignment.Center
        };
        leading.Children.Add(downloadActivityName);
        content.Children.Add(leading);
        var trailing = new Border { ClipToBounds = true, Padding = new Thickness(0, 0, CompactEdgeInset(12, 6), 0) };
        trailing.Child = new Viewbox
        {
            Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Right,
            Child = new IslandProgressSpinner()
        };
        Grid.SetColumn(trailing, 2);
        content.Children.Add(trailing);
        var button = new Button
        {
            Height = CollapsedHeight, Content = content, Visibility = Visibility.Collapsed,
            Style = OverlayHost.ShellStyle("IslandDownloadFileButton")
        };
        AutomationProperties.SetHelpText(button, Text("IslandDownloadOpenFolder"));
        button.Click += (_, _) => OpenCompactActivity(IslandSection.Downloads);
        return downloadActivityButton = button;
    }

    private IReadOnlyList<NotificationWidget> NotificationWidgets()
    {
        List<NotificationWidget> widgets =
        [
            new(Text("IslandTimer"), () => OpenCompactActivity(IslandSection.Timer),
                () => clock.Active ? clock.Display : null),
            new(Text("IslandNowPlaying"), () => OpenCompactActivity(IslandSection.Music),
                () => media?.Title)
        ];
        if (systemMonitor is not null && readSettings().InstalledFeatures.Contains(SystemMonitorFeature.Id))
            widgets.Add(new(Text("System"), () =>
            {
                ScheduleHover();
                ShowEmbedded(SystemMonitorFeature.Id, Text("System"), systemMonitor);
                SetExpanded(true);
            }, Preview: notificationMonitor));
        if (keepAwake?.Invoke() is { } awake)
            widgets.Add(new(Text("IslandKeepAwake"), awake.Open,
                () => awake.IsActive ? awake.Remaining?.ToString(@"hh\:mm\:ss") ?? Text("IslandKeepAwake") : null));
        return widgets;
    }

    private void OpenCompactActivity(IslandSection section)
    {
        ScheduleHover();
        ShowSection(section);
        SetExpanded(true);
    }

    private void ToggleCompactMusic()
    {
        if (mediaCommandPending || media is not { } track)
            return;
        heldCompactTrack = track;
        SendMedia("toggle");
    }

    private void SkipCompactTrack(bool forward) => SkipTrack(forward, direction => compactMusic?.ShowSkipFeedback(direction));

    private void SkipTrack(bool forward, Action<bool> feedback)
    {
        if (mediaCommandPending || media is not { } track || (forward ? !track.CanNext : !track.CanPrevious))
            return;
        feedback(forward);
        SendMedia(forward ? "next" : "previous");
    }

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

    private void CompleteStripGesture(Vector movement)
    {
        if (Math.Abs(movement.X) >= 40 && Math.Abs(movement.X) > Math.Abs(movement.Y))
            StepSection(movement.X < 0 ? 1 : -1);
        else if (movement.Length < 12)
            TogglePin();
    }

    private void StepSection(int offset)
    {
        var count = Enum.GetValues<IslandSection>().Length;
        ShowSection((IslandSection)(((int)activeSection + offset + count) % count));
    }

    private void TogglePin()
    {
        pinned = !pinned;
        RenderActivity();
    }

    private (bool Mixer, bool Capture, bool Shelf, bool Monitor, bool Scratchpad) SectionTools
    {
        get
        {
            var installed = readSettings().InstalledFeatures;
            return (volumeMixer is not null && installed.Contains(SoundFeature.Id),
                capture?.Invoke() is not null, shelf?.Invoke() is not null,
                systemMonitor is not null && installed.Contains(SystemMonitorFeature.Id),
                scratchpad?.Invoke() is not null);
        }
    }

    private void ShowSections(bool resetHighlight = false)
    {
        if (page is null || pageTitle is null || sectionsButton is null)
            return;
        calendarShowingMonth = false;
        bool opening = !showingSections;
        var previous = resetHighlight || opening ? null : page.Content as IslandSectionGallery;
        var preferred = previous?.HighlightedResult is { } highlighted ? AutomationProperties.GetAcceleratorKey(highlighted) : null;
        bool restoreTileFocus = keyboardMode && previous?.IsKeyboardFocusWithin == true;
        if (!showingSections && sectionSearch is not null)
            sectionSearch.Query = string.Empty;
        showingSections = true;
        embeddedFeature = null;
        UpdatePageSchedule();
        displayedSectionTools = SectionTools;
        pageTitle.Text = Text("IslandSections");
        pageTitle.Visibility = Visibility.Collapsed;
        if (sectionSearch is not null)
            sectionSearch.Visibility = Visibility.Visible;
        if (downloadsHeading is not null)
            downloadsHeading.Visibility = Visibility.Collapsed;
        UpdateCalendarHeading();
        UpdateControlsBand();
        sectionsButton.Content = IslandNavigationIcon("back");
        SetButtonLabel(sectionsButton, Text("IslandBackToSection"));
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Margin = new Thickness(-4) };
        var matchesSection = IslandSectionSearch.CreateMatcher(sectionQuery);
        sectionShortcuts.Clear();
        Button? Add(string title, string symbol, Color accent, Key key, Action open, bool selected = false, string? searchTerms = null)
        {
            var shortcut = "Ctrl+Alt+" + key;
            sectionShortcuts[key] = open;
            if (!matchesSection(title + " " + searchTerms))
                return null;
            var content = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
            content.Children.Add(new TextBlock { Text = symbol, FontSize = 22, FontWeight = FontWeights.Medium,
                Height = 25, Width = 25, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = new SolidColorBrush(accent), FontFamily = new FontFamily("Segoe UI Symbol") });
            var titleText = new TextBlock { Text = title, FontSize = 11, TextAlignment = TextAlignment.Center,
                Height = 27, LineHeight = 13.5, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };
            titleText.SizeChanged += (_, _) => FitSectionTitle(titleText);
            content.Children.Add(titleText);
            content.Children.Add(new TextBlock { Text = shortcut, FontSize = 10, FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255)),
                TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
            var layers = new Grid();
            layers.Children.Add(content);
            if (selected)
            {
                var marker = new TextBlock { Text = "\uE930", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 10, Foreground = Dako.ThemeInk.Island, Opacity = .7,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(7), IsHitTestVisible = false };
                layers.Children.Add(marker);
            }
            var tile = new Button { Content = layers, Height = 86, Margin = new Thickness(4),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Style = OverlayHost.ShellStyle("SectionTile"), ToolTip = title + " · " + shortcut };
            System.Windows.Automation.AutomationProperties.SetName(tile, title);
            AutomationProperties.SetAcceleratorKey(tile, shortcut);
            AutomationProperties.SetItemStatus(tile, selected ? Text("IslandTimerModeSelected") : string.Empty);
            tile.Click += (_, _) => open();
            tiles.Children.Add(tile);
            return tile;
        }
        var neutral = Color.FromRgb(224, 224, 228);
        void AddSection(IslandSection section, string symbol, Color accent) =>
            Add(SectionTitle(section), symbol, accent, section switch
            {
                IslandSection.Controls => Key.C,
                IslandSection.Music => Key.M,
                IslandSection.Calendar => Key.A,
                IslandSection.Notifications => Key.N,
                IslandSection.Timer => Key.R,
                IslandSection.Camera => Key.W,
                IslandSection.Downloads => Key.D,
                _ => Key.G
            }, () => ShowSection(section), selectedEmbeddedFeature is null && activeSection == section,
                section == IslandSection.Music ? section + " " + Text("IslandControlMusic") : section.ToString());

        AddSection(IslandSection.Controls, "☷", neutral);
        if (displayedSectionTools.Mixer && volumeMixer is not null)
            Add(Text("IslandMixer"), "≋", neutral, Key.V, () => ShowEmbedded(SoundFeature.Id, Text("IslandMixer"), volumeMixer),
                selectedEmbeddedFeature == SoundFeature.Id);
        AddSection(IslandSection.Music, "♫", Color.FromRgb(255, 91, 127));
        if (displayedSectionTools.Capture)
            Add(Text("ScreenCapture"), "▣", neutral, Key.S, () => capture?.Invoke()?.Open());
        if (displayedSectionTools.Shelf && shelf is not null)
        {
            var files = Add(Text("IslandFiles"), "▱", neutral, Key.F, () => shelf()?.Open());
            if (files is not null)
            {
                files.ToolTip = Text("IslandShelfDrop");
                AutomationProperties.SetHelpText(files, Text("IslandShelfDrop"));
                var dropHighlight = new SolidColorBrush(Color.FromRgb(91, 159, 219));
                dropHighlight.Freeze();
                var border = files.BorderBrush;
                ShelfFeature.BindDropTarget(files, shelf, active => files.BorderBrush = active ? dropHighlight : border);
            }
        }
        if (displayedSectionTools.Monitor && systemMonitor is not null)
            Add(Text("System"), "▦", neutral, Key.I, () => ShowEmbedded(SystemMonitorFeature.Id, Text("System"), systemMonitor),
                SystemPageSelected);
        AddSection(IslandSection.Calendar, "▦", Color.FromRgb(255, 106, 97));
        AddSection(IslandSection.Notifications, "♧", neutral);
        AddSection(IslandSection.Timer, "◷", Color.FromRgb(252, 162, 72));
        AddSection(IslandSection.Camera, "◎", neutral);
        AddSection(IslandSection.Downloads, "↓", neutral);
        if (displayedSectionTools.Scratchpad)
            Add(Text("IslandScratchpad"), "▤", neutral, Key.P, () => scratchpad?.Invoke()?.Open());
        AddSection(IslandSection.Agents, "✧", neutral);
        if (tiles.Children.Count > 0)
        {
            var gallery = new IslandSectionGallery(tiles, readSettings().IslandCompact, OpenWidth - 2 * HorizontalInset, highlightCurrent: opening,
                preferredAccelerator: preferred, filtering: sectionQuery.Length > 0);
            gallery.HighlightChanged += result => sectionSearch?.SetHighlightedResult(result is null ? null : AutomationProperties.GetName(result));
            sectionSearch?.SetHighlightedResult(gallery.HighlightedResult is { } result ? AutomationProperties.GetName(result) : null);
            SetPageContent(page, gallery);
            if (restoreTileFocus && gallery.HighlightedResult is { } focus)
                focus.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (keyboardMode && page?.Content == gallery) focus.Focus();
                }));
        }
        else
        {
            sectionSearch?.SetHighlightedResult(null);
            SetPageContent(page, SectionSearchEmptyView());
        }
        if (keyboardMode && (!restoreTileFocus || tiles.Children.Count == 0) && sectionQuery.Length == 0)
            sectionSearch?.FocusEditor();
        ResizeSection();
    }

    private FrameworkElement SectionSearchEmptyView() => new IslandEmptyView(IslandSectionSearch.Magnifier(),
        Text("IslandSectionNoResults"), SectionSearchEmptyHeight);

    internal static void FitSectionTitle(TextBlock title)
    {
        if (title.ActualWidth <= 0)
            return;
        var typeface = new Typeface(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch);
        double pixelsPerDip = VisualTreeHelper.GetDpi(title).PixelsPerDip;
        double widestWord = title.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new FormattedText(word, CultureInfo.CurrentUICulture, title.FlowDirection,
                typeface, 11, Dako.ThemeInk.Island, pixelsPerDip).WidthIncludingTrailingWhitespace)
            .DefaultIfEmpty(0).Max();
        title.FontSize = widestWord <= title.ActualWidth ? 11 : Math.Clamp(11 * title.ActualWidth / widestWord, 9.35, 11);
    }

    private void ReturnToSection()
    {
        if (selectedEmbeddedFeature is { } destination && !EmbeddedDestinationAvailable(destination))
            selectedEmbeddedFeature = null;

        if (selectedEmbeddedFeature == SoundFeature.Id && volumeMixer is not null &&
            readSettings().InstalledFeatures.Contains(SoundFeature.Id))
            ShowEmbedded(SoundFeature.Id, Text("IslandMixer"), volumeMixer);
        else if (selectedEmbeddedFeature == SystemMonitorFeature.Id && systemMonitor is not null &&
            readSettings().InstalledFeatures.Contains(SystemMonitorFeature.Id))
            ShowEmbedded(SystemMonitorFeature.Id, Text("System"), systemMonitor);
        else if (selectedEmbeddedFeature == "network" && networkMonitor is not null && ControlAvailable("speedTest"))
            ShowEmbedded("network", Text("IslandNetwork"), networkMonitor);
        else if (selectedEmbeddedFeature?.StartsWith("metric:", StringComparison.Ordinal) == true &&
            Enum.TryParse<IslandMetricKind>(selectedEmbeddedFeature[7..], out var metric))
            ShowMetric(metric);
        else
            ShowSection(activeSection);
    }

    private bool SystemPageSelected => selectedEmbeddedFeature == SystemMonitorFeature.Id || selectedEmbeddedFeature == "network" ||
        selectedEmbeddedFeature?.StartsWith("metric:", StringComparison.Ordinal) == true;

    private void ShowEmbedded(string id, string title, Func<FrameworkElement?> view)
    {
        if (page is null || pageTitle is null || sectionsButton is null || view() is not { } content)
            return;
        PrepareSection(IslandSection.Controls);
        embeddedFeature = id;
        selectedEmbeddedFeature = id;
        pageTitle.Text = title;
        if (IsMetricPage(id))
        {
            sectionsButton.Content = IslandNavigationIcon("back");
            SetButtonLabel(sectionsButton, Text("IslandMetricBack"));
        }
        SetPageContent(page, content);
        if (content is IslandSystemView system)
        {
            void ResizeSystem()
            {
                if (page?.Content != system) return;
                if (pageScroller is not null) pageScroller.MaxHeight = EmbeddedBudget;
                ResizeSection();
            }
            system.StructureChanged += ResizeSystem;
            system.Unloaded += (_, _) => system.StructureChanged -= ResizeSystem;
        }
        FinishSection();
    }

    internal void ShowMetric(IslandMetricKind metric)
    {
        if (!readSettings().InstalledFeatures.Contains(SystemMonitorFeature.Id)) return;
        if (metric == IslandMetricKind.Network && networkMonitor is not null)
            ShowEmbedded("network", Text("IslandNetwork"), networkMonitor);
        else if (metricDetail is not null)
            ShowEmbedded("metric:" + metric, IslandSystemView.Title(metric), () => metricDetail(metric));
    }

    private static bool IsMetricPage(string? id) => id == "network" || id?.StartsWith("metric:", StringComparison.Ordinal) == true;

    private bool EmbeddedDestinationAvailable(string destination) =>
        readSettings().InstalledFeatures.Contains(IsMetricPage(destination) ? SystemMonitorFeature.Id : destination);

    private bool BackFromMetric()
    {
        if (showingSections || !IsMetricPage(embeddedFeature) || systemMonitor is null ||
            !readSettings().InstalledFeatures.Contains(SystemMonitorFeature.Id))
            return false;
        ShowEmbedded(SystemMonitorFeature.Id, Text("System"), systemMonitor);
        return true;
    }

    private double EmbeddedBudget => embeddedFeature == SystemMonitorFeature.Id && page?.Content is IslandSystemView system
        ? Math.Min(PageBudget, system.RequiredHeight(OpenWidth - 2 * HorizontalInset)) : 320;

    private double GalleryHeight => (page?.Content as IslandSectionGallery)?.Height ?? SectionSearchEmptyHeight;

    private double PageViewportHeight => showingSections ? GalleryHeight
        : embeddedFeature is not null ? EmbeddedBudget : PageBudget;

    private double SectionHeight => showingSections
        ? HeaderChrome + GalleryHeight
        : embeddedFeature is not null ? HeaderChrome + EmbeddedBudget : activeSection switch
        {
            IslandSection.Timer => HeaderChrome + Math.Min(PageBudget,
                timerPage is { DesiredSize.Height: > 0 } timer ? timer.DesiredSize.Height : timerPage?.FallbackHeight ?? 130),
            IslandSection.Music => HeaderChrome + Math.Min(PageBudget,
                expandedMusic is { DesiredSize.Height: > 0 } player ? player.DesiredSize.Height : 144),
            IslandSection.Controls => HeaderChrome + Math.Min(PageBudget,
                controlsPage is { IsMeasureValid: true } controls ? controls.DesiredSize.Height : 164),
            _ => HeaderChrome + PageBudget
        };

    private void ResizeSection()
    {
        if (expanded)
            AnimateSize(new Size(OpenWidth, SectionHeight));
    }

    private void Reposition()
    {
        if (window is null)
            return;
        var settings = readSettings();
        var preferred = settings.IslandDisplay;
        var selected = Forms.Screen.AllScreens.FirstOrDefault(screen =>
                string.Equals(screen.DeviceName, preferred, StringComparison.OrdinalIgnoreCase))
            ?? Forms.Screen.PrimaryScreen;
        if (selected is null)
            return;
        var placement = selected.WorkingArea;
        if (!settings.IslandTopBar)
        {
            topBar?.Dispose();
            topBar = null;
        }
        else if (!suppressed)
        {
            topBar ??= new IslandTopBar(showSettings, Reposition, RenderActivity, commandBar);
            topBar.Configure(settings, save, keepAwake, capture, NotificationWidgets);
            topBar.SetNotchWidth(notchReservationWidth);
            placement = topBar.ShowAt(selected.Bounds, placement);
            topBar.SetMenuInput(settings.WindowsKeySystemMenu ? menuInput : null);
        }
        this.placement?.PlaceAt(placement);
        standaloneDisplayWidth = selected.Bounds.Width / VisualTreeHelper.GetDpi(window).DpiScaleX;
    }

    private void DisplayChanged(object? sender, EventArgs args)
    {
        var overlay = window;
        if (overlay is not null)
            overlay.Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(window, overlay)) QueuePlacement();
            });
    }

    private void QueuePlacement()
    {
        if (placementQueued || window is not { } overlay)
            return;
        placementQueued = true;
        overlay.Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(window, overlay)) return;
            placementQueued = false;
            if (!suppressed) Reposition();
        });
    }

    private IntPtr OnIslandMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int settingChange = 0x1A;
        const int setWorkArea = 0x2F;
        const int horizontalWheel = 0x020E;
        if (message == horizontalWheel && !suppressed && Keyboard.Modifiers == ModifierKeys.None && (wParam.ToInt64() & 0xffff) == 0)
        {
            long point = lParam.ToInt64();
            var screen = new Point(unchecked((short)point), unchecked((short)(point >> 16)));
            int delta = unchecked((short)(wParam.ToInt64() >> 16));
            long now = Environment.TickCount64;
            if (expanded && timerPage?.Ruler is { IsVisible: true } ruler && window is { } host &&
                host.InputHitTest(host.PointFromScreen(screen)) is DependencyObject hit &&
                (hit == ruler || ruler.IsAncestorOf(hit)))
                handled = ruler.Scroll(delta, now);
            else
                handled = expanded ? HandleExpandedMusicWheel(screen, delta, now)
                    : compactMusic?.HandleHorizontalWheel(screen, delta, now) == true;
        }
        if (window is { IsVisible: true } && !suppressed &&
            ((TaskbarCreatedMessage != 0 && message == TaskbarCreatedMessage) ||
             (message == settingChange && wParam == (IntPtr)setWorkArea)))
            QueuePlacement();
        return IntPtr.Zero;
    }

    private bool HandleExpandedMusicWheel(Point screen, int delta, long now)
    {
        if (delta == 0 || showingSections || embeddedFeature is not null || activeSection != IslandSection.Music ||
            expandedMusic is not { IsVisible: true } player || PresentationSource.FromVisual(player) is null)
            return false;

        var point = player.PointFromScreen(screen);
        if (!new Rect(player.RenderSize).Contains(point) || pageScroller is not { } viewport ||
            !new Rect(viewport.RenderSize).Contains(viewport.PointFromScreen(screen)))
            return false;

        for (var hit = VisualTreeHelper.HitTest(player, point)?.VisualHit; hit is not null && hit != player;
            hit = VisualTreeHelper.GetParent(hit))
        {
            if (hit is System.Windows.Controls.Primitives.ButtonBase or Slider)
                return false;
        }

        if (expandedTrackMotion.WheelDirection(delta, now) is { } forward)
            SkipTrack(forward, expandedTrackMotion.Play);
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    private void QueuePointer()
    {
        if (hoverQueued || window is not { } host)
            return;
        hoverQueued = true;
        host.Dispatcher.InvokeAsync(() =>
        {
            hoverQueued = false;
            if (window != host || !host.IsVisible || suppressed || resizeInProgress)
                return;
            RefreshPointer();
            ScheduleHover();
        }, DispatcherPriority.Input);
    }

    private bool RefreshPointer()
    {
        var cursor = Forms.Cursor.Position;
        var point = new Point(cursor.X, cursor.Y);
        bool inside = Contains(capsule) || expanded && (Contains(leftRail) || Contains(rightRail));
        if (inside == state.PointerInside) return false;
        state.PointerInside = inside;
        if (!inside) heldCompactTrack = null;
        activityPickerHovered = !expanded && inside;
        RenderActivity();
        return true;

        bool Contains(FrameworkElement? element)
        {
            if (element is not { IsVisible: true } || PresentationSource.FromVisual(element) is null)
                return false;
            var local = element.PointFromScreen(point);
            return new Rect(element.RenderSize).Contains(local) && (element.Clip?.FillContains(local) ?? true);
        }
    }

    private void ScheduleHover()
    {
        var next = window?.IsVisible == true && !suppressed && !resizeInProgress ? HoverTransition() : IslandTransition.None;
        var settings = readSettings();
        int delay = next == IslandTransition.Expand ? settings.IslandHoverMilliseconds : settings.IslandCloseMilliseconds;
        if (hoverJob is not null && next == hoverTransition && delay == hoverDelay) return;
        hoverJob?.Dispose();
        hoverJob = null;
        if (next == IslandTransition.None || window is null) return;
        hoverTransition = next;
        hoverDelay = delay;
        hoverJob = UiScheduler.Current.After(window.Dispatcher, TimeSpan.FromMilliseconds(delay), () =>
        {
            hoverJob = null;
            if (window?.IsVisible != true || suppressed || resizeInProgress) return;
            if (RefreshPointer())
            {
                ScheduleHover();
                return;
            }
            if (HoverTransition() != next) return;
            switch (next)
            {
                case IslandTransition.Expand: SetExpanded(true); break;
                case IslandTransition.Collapse: SetExpanded(false); break;
            }
        });
    }

    private IslandTransition HoverTransition() => state.HoverTransition(
        activityPicker?.Visibility == Visibility.Visible || compactMusic?.Visibility == Visibility.Visible ||
        compactCalendar?.Visibility == Visibility.Visible || compactAwake?.Visibility == Visibility.Visible ||
        compactAgent?.Visibility == Visibility.Visible || islandMenuOpen || Mouse.LeftButton == MouseButtonState.Pressed,
        keyboardMode || downloadsMenuOpen || islandMenuOpen || capsule?.AreAnyTouchesCapturedWithin == true ||
        capsule?.IsMouseCaptureWithin == true || leftRail?.IsMouseCaptureWithin == true || rightRail?.IsMouseCaptureWithin == true);

    private void OpenFromKeyboard()
    {
        if (window?.IsVisible != true || suppressed)
            return;
        if (keyboardMode)
        {
            EndKeyboardMode(restoreFocus: true);
            return;
        }

        keyboardReturnWindow = WindowService.Foreground;
        keyboardMode = true;
        SetExpanded(true);
        OverlayHost.SetActivatable(window, true);
        if (window.IsActive || window.Activate())
        {
            if (showingSections) sectionSearch?.FocusEditor();
            else sectionsButton?.Focus();
        }
        else
            EndKeyboardMode(restoreFocus: false);
    }

    private void EndKeyboardMode(bool restoreFocus, bool closing = false)
    {
        if (!keyboardMode || window is null)
            return;
        keyboardMode = false;
        var previous = keyboardReturnWindow;
        keyboardReturnWindow = IntPtr.Zero;
        OverlayHost.SetActivatable(window, false);
        if (!pinned)
            SetExpanded(false);
        if (restoreFocus && window.IsActive && !WindowService.RestoreForeground(previous) && !closing)
        {
            window.Hide();
            if (!suppressed)
                window.Show();
        }
    }

    private void SetExpanded(bool value)
    {
        if (window is null || capsule is null || details is null || expanded == value)
            return;
        if (!value) state.WaitForPointerReentry();
        expanded = value;
        if (value)
        {
            activityPickerHovered = false;
            heldCompactTrack = null;
            activityPicker?.CloseMenu();
            timerPage?.Render();
        }
        RenderActivity();
        if (leftRail is not null)
            leftRail.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (rightRail is not null)
            rightRail.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        arrival?.SetExpanded(value);
        if (value && showingSections && displayedSectionTools != SectionTools)
            ShowSections();
        if (value)
            AnimateSize(new Size(OpenWidth, SectionHeight));
        UpdatePageSchedule();
        ScheduleHover();
    }

    private void AnimateSize(Size target, bool animated = true, double maximumWidth = double.PositiveInfinity)
    {
        if (capsule is null)
            return;
        var dpi = VisualTreeHelper.GetDpi(capsule);
        target = new Size(Math.Min(maximumWidth, Math.Round(target.Width * dpi.DpiScaleX) / dpi.DpiScaleX),
            Math.Round(target.Height * dpi.DpiScaleY) / dpi.DpiScaleY);
        var drawn = capsule.Drawn;
        animated &= (Theme.Environment.Motion == Dako.Motion.MotionLevel.Full);
        bool sameTarget = capsule.Target == target;
        if (sameTarget && (!resizeInProgress || animated && maximumWidth >= resizeWidthLimit))
            return;
        int generation = ++resizeGeneration;
        resizeWidthLimit = maximumWidth;
        capsule.SetTarget(target);
        if (!animated || drawn.Width <= 0 || drawn.Height <= 0 || drawn == target)
        {
            resizeMotion.Reset();
            capsule.ApplyAnimationClock(IslandBody.DrawnWidthProperty, null);
            capsule.ApplyAnimationClock(IslandBody.DrawnHeightProperty, null);
            SettleResize(target);
            return;
        }
        resizeInProgress = true;
        hoverJob?.Dispose();
        hoverJob = null;
        ReserveNotch(Math.Min(maximumWidth, Math.Max(drawn.Width, target.Width) + (target.Width > drawn.Width ? IslandResizeMotion.ExpansionRoom : 0)));
        FitIslandWindow(new Size(Math.Max(drawn.Width, target.Width) + IslandResizeMotion.ExpansionRoom, Math.Max(drawn.Height, target.Height) + IslandResizeMotion.ExpansionRoom));
        var resize = resizeMotion.Retarget(drawn, target, maximumWidth);
        resize.Children[0].Completed += (_, _) =>
        {
            if (resizeGeneration == generation)
                SettleResize(target);
        };
        capsule.ApplyAnimationClock(IslandBody.DrawnWidthProperty, (AnimationClock)resize.Children[0]);
        capsule.ApplyAnimationClock(IslandBody.DrawnHeightProperty, (AnimationClock)resize.Children[1]);
    }

    private void SettleResize(Size target)
    {
        resizeInProgress = false;
        ReserveNotch(target.Width);
        FitIslandWindow(target);
        QueuePointer();
    }

    private void ReserveNotch(double width)
    {
        notchReservationWidth = width;
        topBar?.SetNotchWidth(width);
    }

    private void FitIslandWindow(Size size) => placement?.Fit(size, expanded);

    private bool fullscreenCheckQueued;

    private void QueueFullscreenCheck()
    {
        if (window is null || fullscreenCheckQueued)
            return;
        fullscreenCheckQueued = true;
        window.Dispatcher.InvokeAsync(() =>
        {
            fullscreenCheckQueued = false;
            UpdateVisibility(IsFullscreen(WindowService.Foreground));
        }, DispatcherPriority.Background);
    }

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
    private static bool IsFullscreen(IntPtr foreground) => WindowService.IsFullscreen(foreground, includeShellBusy: false);

    private void UpdateVisibility(bool fullscreen)
    {
        if (window is null || suppressed == fullscreen)
            return;
        suppressed = fullscreen;
        if (fullscreen)
        {
            hoverJob?.Dispose();
            hoverJob = null;
            activityJob?.Dispose();
            activityJob = null;
            mediaBridge.StopWatching();
            activityPickerHovered = false;
            heldCompactTrack = null;
            activityPicker?.CloseMenu();
            EndKeyboardMode(restoreFocus: false);
            state.PointerInside = false;
            SetExpanded(false);
            window.Hide();
            topBar?.Hide();
            return;
        }
        Reposition();
        window.Show();
        var revision = lifecycle;
        _ = mediaBridge.WatchAsync(QueueMediaRead, () => revision == lifecycle && !suppressed);
        ScheduleActivity();
        if (pinned)
            SetExpanded(true);
    }

    private async Task RefreshMediaAsync(int revision)
    {
        var snapshot = await mediaBridge.ReadAsync(media?.Session, media?.Artwork, media?.Title, media?.Artist);
        if (revision != lifecycle || suppressed)
            return;
        if (media?.Session != snapshot?.Session || media?.Title != snapshot?.Title || media?.Artist != snapshot?.Artist)
        {
            mediaCommandFailed = false;
            heldCompactTrack = null;
        }
        media = snapshot;
        UpdateLyricsButton();
        RenderMusic();
        RenderActivity();
    }

    private static string SectionTitle(IslandSection section) => Text(section switch
    {
        IslandSection.Music => "IslandNowPlaying",
        IslandSection.Timer => "IslandTimer",
        IslandSection.Downloads => "IslandDownloads",
        IslandSection.Calendar => "IslandCalendar",
        IslandSection.Notifications => "IslandNotifications",
        IslandSection.Camera => "IslandCameraMirror",
        IslandSection.Agents => "IslandAgents",
        _ => "Controls"
    });

    private void ShowSection(IslandSection section)
    {
        if (page is null || pageTitle is null || sectionsButton is null)
            return;
        PrepareSection(section);
        IIslandPage? lifecyclePage = section switch
        {
            IslandSection.Notifications => new IslandNotificationsPage(),
            IslandSection.Agents => new IslandAgentsPage(readSettings),
            IslandSection.Camera => new IslandCameraPage(readSettings, save),
            IslandSection.Calendar => CalendarView(),
            _ => null
        };
        var content = lifecyclePage?.View ?? section switch
        {
            IslandSection.Music => MusicView(),
            IslandSection.Timer => TimerView(),
            IslandSection.Downloads => DownloadsView(),
            _ => ControlsView()
        };
        SetPageContent(page, content, lifecyclePage);
        FinishSection();
    }

    private void PrepareSection(IslandSection section)
    {
        if (section != IslandSection.Calendar)
            calendarReveal = null;
        if (activeSection == IslandSection.Calendar && section != IslandSection.Calendar)
            calendarShowingMonth = false;
        activeSection = section;
        controlsMusic = null;
        awakeTile = null;
        timerTile = null;
        calendarTile = null;
        embeddedFeature = null;
        selectedEmbeddedFeature = null;
        showingSections = false;
        pageTitle!.Text = SectionTitle(section);
        pageTitle.Visibility = section == IslandSection.Downloads ? Visibility.Collapsed : Visibility.Visible;
        if (sectionSearch is not null)
            sectionSearch.Visibility = Visibility.Collapsed;
        if (downloadsHeading is not null)
        {
            downloadsHeading.Visibility = section == IslandSection.Downloads ? Visibility.Visible : Visibility.Collapsed;
            UpdateDownloadsHeading();
        }
        sectionsButton!.Content = IslandNavigationIcon("sections");
        SetButtonLabel(sectionsButton, Text("IslandShowSections"));
    }

    private void FinishSection()
    {
        UpdatePageSchedule();
        UpdateCalendarHeading();
        UpdateControlsBand();
        ResizeSection();
    }

    private void SetPageContent(ContentControl target, FrameworkElement content, IIslandPage? nextPage = null)
    {
        mountedPage?.Deactivate();
        mountedPage = nextPage;
        // Move focus before removing the element that currently owns it.
        if (keyboardMode && target.IsKeyboardFocusWithin)
            sectionsButton?.Focus();
        if (content != expandedMusic)
            expandedMusic = null;
        timerPage = content as IslandTimerPage;
        downloadsPage = content as IslandDownloadsPage;
        calendarPage = content as IslandCalendarPage;
        controlsPage = content as IslandControlsPage;
        target.Content = content;
        if (downloadsPage is not null)
            RenderDownloads();
        if (pageScroller is not null)
            pageScroller.MaxHeight = PageViewportHeight;
        pageScroller?.ScrollToTop();
    }

    private void ObservePageSize(FrameworkElement view)
    {
        view.SizeChanged += (_, _) =>
        {
            if (expanded && page?.Content == view)
                view.Dispatcher.InvokeAsync(() =>
                {
                    if (page?.Content == view) ResizeSection();
                }, DispatcherPriority.Loaded);
        };
    }

    private IslandMusicPage MusicView()
    {
        scrubTrack = null;
        var music = new IslandMusicPage
        {
            MaxWidth = 344,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            RenderTransform = expandedTrackMotion.Translation
        };
        expandedMusic = music;
        music.IsVisibleChanged += (_, _) =>
        {
            if (!music.IsVisible)
                expandedTrackMotion.Reset();
        };
        ObservePageSize(music);
        artwork = music.Artwork;
        artworkFallback = music.ArtworkFallback;
        mediaTitle = music.TitleText;
        artist = music.ArtistText;
        playbackProgress = music.Progress;
        playbackBar = music.Timeline;
        elapsedPlayback = music.Elapsed;
        totalPlayback = music.Remaining;
        musicControls = music.Transport;
        musicHint = music.Hint;
        lyricsButton = music.Lyrics;
        mediaPrevious = music.Previous;
        mediaToggle = music.PlayPause;
        mediaNext = music.Next;
        StyleTransport(mediaPrevious, "previous");
        StyleTransport(mediaToggle, "play");
        StyleTransport(mediaNext, "next");
        mediaPrevious.Click += (_, _) => SendMedia("previous");
        mediaToggle.Click += (_, _) => SendMedia("toggle");
        mediaNext.Click += (_, _) => SendMedia("next");
        lyricsButton.Click += (_, _) => OpenLyrics();
        playbackBar.PreviewMouseLeftButtonDown += (_, _) => scrubTrack = media;
        playbackBar.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (scrubTrack is { } track)
                SeekPlayback(track);
            scrubTrack = null;
        };
        playbackBar.LostMouseCapture += (_, _) => scrubTrack = null;
        playbackBar.ValueChanged += (_, _) =>
        {
            if (updatingPlayback || playbackBar is null)
                return;
            if (elapsedPlayback is not null)
                elapsedPlayback.Text = PlaybackTime(playbackBar.Value);
            if (totalPlayback is not null)
                totalPlayback.Text = "−" + PlaybackTime(playbackBar.Maximum - playbackBar.Value);
            if (!playbackBar.IsMouseCaptureWithin && scrubTrack is null && media is { } track)
                SeekPlayback(track);
        };
        UpdateLyricsButton();
        RenderMusic();
        return music;
    }

    private void OpenLyrics()
    {
        if (!readSettings().IslandLyricsEnabled || media is not { } track)
            return;
        lyricsWindow?.Close();
        lyricsWindow = UtilityUi.ShowDocument(Text("LyricsTitle"), 480, 540,
            window => LyricsLookup.View(window, track.Title, track.Artist), value => lyricsWindow = value);
    }

    private void UpdateLyricsButton()
    {
        if (lyricsButton is null) return;
        lyricsButton.Visibility = readSettings().IslandLyricsEnabled ? Visibility.Visible : Visibility.Collapsed;
        lyricsButton.IsEnabled = media is not null;
    }

    private static void StyleTransport(Button button, string action)
    {
        SetButtonLabel(button, button.Content?.ToString() ?? string.Empty);
        button.Style = OverlayHost.ShellStyle("MusicTransportButton");
        button.ClearValue(Control.BackgroundProperty);
        button.ClearValue(Control.BorderBrushProperty);
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(0);
        button.Width = button.Height = 44;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Content = MediaTransportIcon(action);
    }

    private static FrameworkElement MediaTransportIcon(string action) => IslandMusicCard.TransportIcon(action);

    private void RenderMusic()
    {
        if (!showingSections && activeSection == IslandSection.Controls && embeddedFeature is null)
            controlsMusic?.Render(media, mediaCommandPending, mediaCommandFailed);
        if (activeSection != IslandSection.Music || expandedMusic is null || mediaTitle is null || artist is null || artwork is null || mediaToggle is null)
            return;
        mediaTitle.Text = media?.Title ?? Text("IslandNoMedia");
        artist.Text = media?.Artist ?? string.Empty;
        artwork.Source = media?.Artwork;
        if (musicControls is not null)
            musicControls.Visibility = media is null ? Visibility.Collapsed : Visibility.Visible;
        if (musicHint is not null)
            musicHint.Visibility = media is null ? Visibility.Visible : Visibility.Collapsed;
        bool playing = media?.Playing == true;
        SetButtonLabel(mediaToggle, Text(playing ? "IslandPause" : "IslandPlay"));
        if (mediaToggle.Tag is not bool lastPlaying || lastPlaying != playing)
        {
            mediaToggle.Content = MediaTransportIcon(playing ? "pause" : "play");
            mediaToggle.Tag = playing;
        }
        if (artworkFallback is not null)
            artworkFallback.Visibility = artwork.Source is null ? Visibility.Visible : Visibility.Collapsed;
        mediaToggle.IsEnabled = media is { CanToggle: true } || (media?.Playing == true ? media.CanPause : media?.CanPlay == true);
        if (mediaPrevious is not null)
            mediaPrevious.IsEnabled = media?.CanPrevious == true;
        if (mediaNext is not null)
            mediaNext.IsEnabled = media?.CanNext == true;
        if (playbackProgress is null || playbackBar is null || elapsedPlayback is null || totalPlayback is null)
            return;
        if (media is not { Progress: var progress } || progress.Duration <= 0)
        {
            scrubTrack = null;
            playbackProgress.Visibility = Visibility.Collapsed;
            return;
        }
        playbackProgress.Visibility = Visibility.Visible;
        if (scrubTrack is { } dragging &&
            (dragging.Session != media.Session || dragging.Title != media.Title || dragging.Artist != media.Artist))
        {
            scrubTrack = null;
            if (playbackBar.IsMouseCaptureWithin && Mouse.Captured is UIElement captured)
                captured.ReleaseMouseCapture();
        }
        var color = media.Tint ?? Colors.White;
        if (playbackBar.Foreground is not SolidColorBrush foreground || foreground.Color != color)
        {
            var accent = new SolidColorBrush(color);
            accent.Freeze();
            playbackBar.Foreground = accent;
        }
        playbackBar.IsEnabled = media.CanSeek && !mediaCommandPending;
        updatingPlayback = true;
        try
        {
            playbackBar.Maximum = progress.Duration;
            if (!playbackBar.IsMouseCaptureWithin && scrubTrack is null)
                playbackBar.Value = progress.Elapsed(DateTimeOffset.UtcNow);
        }
        finally { updatingPlayback = false; }
        elapsedPlayback.Text = PlaybackTime(playbackBar.Value);
        totalPlayback.Text = "−" + PlaybackTime(progress.Duration - playbackBar.Value);
        var typeface = new Typeface(elapsedPlayback.FontFamily, elapsedPlayback.FontStyle,
            elapsedPlayback.FontWeight, elapsedPlayback.FontStretch);
        double stableWidth = new FormattedText(PlaybackTime(progress.Duration), CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, typeface, elapsedPlayback.FontSize, Dako.ThemeInk.Island, VisualTreeHelper.GetDpi(elapsedPlayback).PixelsPerDip)
            .WidthIncludingTrailingWhitespace;
        elapsedPlayback.MinWidth = Math.Ceiling(stableWidth);
        totalPlayback.MinWidth = Math.Ceiling(stableWidth + 8);
    }

    private static string PlaybackTime(double seconds)
    {
        var whole = (long)seconds;
        return whole >= 3600 ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}" : $"{whole / 60}:{whole % 60:00}";
    }

    private void SeekPlayback(MediaSnapshot track)
    {
        if (playbackBar is null || media is not { CanSeek: true } current || !track.CanSeek ||
            current.Session != track.Session || current.Title != track.Title || current.Artist != track.Artist)
            return;
        if (track.Progress.SeekTicks(playbackBar.Value) is { } ticks)
            SendMedia("seek", ticks);
    }

    private async void SendMedia(string action, long? position = null)
    {
        if (mediaCommandPending || media is not { Session: var session } current)
            return;
        var revision = lifecycle;
        mediaCommandPending = true;
        mediaCommandFailed = false;
        RenderMusic();
        void SetFailure(bool failed)
        {
            if (revision == lifecycle && media is { } shown && shown.Session == current.Session &&
                shown.Title == current.Title && shown.Artist == current.Artist)
                mediaCommandFailed = failed;
        }
        try
        {
            try
            {
                var accepted = action switch
                {
                    "seek" => current.CanSeek && position is { } ticks && await session.TryChangePlaybackPositionAsync(ticks),
                    "previous" => current.CanPrevious && await session.TrySkipPreviousAsync(),
                    "next" => current.CanNext && await session.TrySkipNextAsync(),
                    _ when current.CanToggle => await session.TryTogglePlayPauseAsync(),
                    _ when current.Playing => current.CanPause && await session.TryPauseAsync(),
                    _ => current.CanPlay && await session.TryPlayAsync()
                };
                SetFailure(!accepted);
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException)
            {
                SettingsStore.Log(error);
                SetFailure(true);
            }
            if (mediaRead is { IsCompleted: false } pending)
            {
                try { await pending; }
                catch (Exception error) { SettingsStore.Log(error); }
            }
            if (revision == lifecycle && window is not null)
                await (mediaRead = RefreshMediaAsync(revision));
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            SetFailure(true);
        }
        finally
        {
            if (revision == lifecycle)
            {
                mediaCommandPending = false;
                RenderMusic();
            }
        }
    }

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

    private IslandDownloadsPage DownloadsView()
    {
        if (downloadsWatcher is null)
        {
            rebuildDownloads = true;
            MarkDownloadsDirty();
            ScheduleDownloadEventScan();
        }
        return new IslandDownloadsPage(ChooseDownloadsFolder, () => SetDownloadsFolder(string.Empty),
            () => sectionsButton?.Focus(), RunDownloadAction);
    }

    private void RunDownloadAction(DownloadAction action, string name, int generation)
    {
        if (downloadsPage is null || generation != downloadsFolderGeneration)
            return;

        string folder = downloadsFolder;
        string path = Path.Combine(folder, name);
        switch (action)
        {
            case DownloadAction.Open:
                Open(File.Exists(path) ? path : folder);
                break;
            case DownloadAction.Reveal:
                if (!IslandDownloads.TryReveal(path))
                    Open(folder);
                break;
            case DownloadAction.AddToShelf:
                try { shelf?.Invoke()?.AddFiles([path]); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { SettingsStore.Log(error); }
                break;
        }
    }

    private void UpdateDownloadsHeading()
    {
        if (downloadsHeading is null)
            return;
        downloadsHeading.Visibility = !showingSections && activeSection == IslandSection.Downloads && downloadsFolder.Length > 0 && !downloadsFolderUnavailable
            ? Visibility.Visible : Visibility.Collapsed;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(downloadsFolder));
        if (string.IsNullOrEmpty(name))
            name = downloadsFolder;
        var label = new DockPanel();
        var icon = Label("\uE838", 12);
        icon.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.Foreground = Tint(140);
        icon.Margin = new Thickness(0, 0, 4, 0);
        DockPanel.SetDock(icon, Dock.Left);
        label.Children.Add(icon);
        var chevron = Label("⌄", 9, true);
        chevron.Margin = new Thickness(4, 0, 0, 0);
        DockPanel.SetDock(chevron, Dock.Right);
        label.Children.Add(chevron);
        label.Children.Add(new MiddleEllipsisText(name) { VerticalAlignment = VerticalAlignment.Center });
        downloadsHeading.Content = label;
        downloadsHeading.ToolTip = downloadsFolder;
        AutomationProperties.SetName(downloadsHeading, Text("IslandDownloads") + ": " + name);
    }

    private void ShowDownloadsFolderMenu()
    {
        if (downloadsHeading is null)
            return;
        var menu = BuildDownloadsFolderMenu();
        downloadsHeading.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private ContextMenu BuildDownloadsFolderMenu()
    {
        var menu = new SurfaceContextMenu { PlacementTarget = downloadsHeading };
        var choose = new MenuItem { Header = Text("IslandDownloadChooseFolder") };
        choose.Click += (_, _) => ChooseDownloadsFolder();
        menu.Items.Add(choose);
        var clear = new MenuItem { Header = Text("IslandDownloadClearFolder") };
        clear.Click += (_, _) => SetDownloadsFolder(string.Empty);
        menu.Items.Add(clear);
        menu.Opened += (_, _) => downloadsMenuOpen = true;
        menu.Closed += (_, _) => { downloadsMenuOpen = false; ScheduleHover(); };
        return menu;
    }

    private void ChooseDownloadsFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Text("IslandDownloadChooseFolder") };
        if (Directory.Exists(downloadsFolder))
            dialog.InitialDirectory = downloadsFolder;
        var keepOpen = pinned;
        pinned = true;
        try
        {
            if (dialog.ShowDialog() == true)
                SetDownloadsFolder(dialog.FolderName);
        }
        finally
        {
            pinned = keepOpen;
            ScheduleHover();
            RenderActivity();
        }
    }

    private void SetDownloadsFolder(string folder)
    {
        save(readSettings() with { IslandDownloadsFolder = folder });
        SyncDownloadsFolder();
    }

    private void SyncDownloadsFolder()
    {
        // Null preserves the Windows Downloads folder for existing preferences;
        // an empty value explicitly forgets the chosen folder.
        var desired = readSettings().IslandDownloadsFolder ?? IslandDownloads.Folder();
        if (string.Equals(desired, downloadsFolder, StringComparison.OrdinalIgnoreCase))
            return;
        downloadsWatcher?.Dispose();
        downloadsWatcher = null;
        downloadEventScan?.Dispose();
        downloadEventScan = null;
        downloadExpiry?.Dispose();
        downloadExpiry = null;
        downloadsFolder = desired;
        rebuildDownloads = true;
        downloadChanges.Clear();
        downloadsFolderGeneration++;
        downloadsFolderUnavailable = false;
        recentDownloads = null;
        Interlocked.Exchange(ref downloadCompleted, 0);
        announcedDownload = 0;
        MarkDownloadsDirty();
        StartDownloadsWatcher();
        ScheduleDownloadEventScan();
        UpdateDownloadsHeading();
        if (!showingSections && activeSection == IslandSection.Downloads)
            RenderDownloads();
    }

    private void StartDownloadsWatcher()
    {
        if (window is not null && !downloadsFolderUnavailable && downloadsWatcher is null && Directory.Exists(downloadsFolder))
        {
            try
            {
                var watcher = new FileSystemWatcher(downloadsFolder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                downloadsWatcher = watcher;
                var dispatcher = window!.Dispatcher;
                int scheduled = 0;
                void Schedule()
                {
                    if (Interlocked.Exchange(ref scheduled, 1) != 0) return;
                    _ = dispatcher.InvokeAsync(() =>
                    {
                        Interlocked.Exchange(ref scheduled, 0);
                        if (downloadsWatcher != watcher) return;
                        MarkDownloadsDirty();
                        ScheduleDownloadEventScan();
                    });
                }
                watcher.Created += (_, args) => { downloadChanges[args.FullPath] = 0; Schedule(); };
                watcher.Deleted += (_, args) => { downloadChanges[args.FullPath] = 0; Schedule(); };
                watcher.Changed += (_, args) => { downloadChanges[args.FullPath] = 0; Schedule(); };
                watcher.Renamed += (_, renamed) =>
                {
                    downloadChanges[renamed.OldFullPath] = 0;
                    downloadChanges[renamed.FullPath] = 0;
                    if (IslandDownloads.IsCompletionRename(renamed.OldFullPath, renamed.FullPath) && File.Exists(renamed.FullPath))
                        _ = dispatcher.InvokeAsync(() =>
                        {
                            if (downloadsWatcher != watcher) return;
                            Interlocked.Exchange(ref downloadCompleted, Environment.TickCount64);
                            mascot?.React(Dako.Core.MascotCue.Celebrate);
                            RenderActivity();
                        });
                    Schedule();
                };
                watcher.Error += (_, _) => _ = dispatcher.InvokeAsync(() =>
                {
                    if (downloadsWatcher != watcher)
                        return;
                    downloadsWatcher = null;
                    watcher.Dispose();
                    rebuildDownloads = true;
                    MarkDownloadsDirty();
                    ScheduleDownloadEventScan();
                });
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                downloadsWatcher?.Dispose();
                downloadsWatcher = null;
            }
        }
    }

    private void MarkDownloadsDirty() => Interlocked.Exchange(ref downloadsDirty, 1);

    private void ScheduleDownloadEventScan(bool retry = false)
    {
        if (window is not { } host || downloadEventScan is not null || downloadsBusy || Volatile.Read(ref downloadsDirty) == 0)
            return;
        downloadEventScan = UiScheduler.Current.After(host.Dispatcher, TimeSpan.FromMilliseconds(retry ? 1000 : 300), () =>
        {
            downloadEventScan = null;
            _ = ScanPendingDownloadsAsync(retry);
        });
    }

    private async Task ScanPendingDownloadsAsync(bool retry)
    {
        if (window is null || downloadsBusy || Interlocked.Exchange(ref downloadsDirty, 0) == 0)
            return;
        try { await RefreshDownloadsAsync(lifecycle); }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (!retry)
                ScheduleDownloadEventScan(retry: true);
            return;
        }
        ScheduleDownloadEventScan();
    }

    private async Task RefreshDownloadsAsync(int revision)
    {
        downloadsBusy = true;
        try
        {
            SyncDownloadsFolder();
            var folder = downloadsFolder;
            var generation = downloadsFolderGeneration;
            var rebuild = rebuildDownloads;
            rebuildDownloads = false;
            var changed = downloadChanges.Keys.Where(path => downloadChanges.TryRemove(path, out _)).ToArray();
            IslandDownloadScan scan;
            try { scan = await Task.Run(() => downloadIndex.Update(folder, rebuild, changed, DateTime.UtcNow)); }
            catch
            {
                if (revision != lifecycle || generation != downloadsFolderGeneration)
                    return;
                foreach (var path in changed)
                    downloadChanges.TryAdd(path, 0);
                rebuildDownloads |= rebuild;
                MarkDownloadsDirty();
                throw;
            }
            if (revision != lifecycle || generation != downloadsFolderGeneration)
                return;
            var previous = recentDownloads;
            bool folderStateChanged = downloadsFolderUnavailable != scan.FolderUnavailable;
            var visibleRowsChanged = folderStateChanged || !IslandDownloads.SameVisibleRows(previous, scan.Items);
            downloadsFolderUnavailable = scan.FolderUnavailable;
            recentDownloads = scan.Items;
            ScheduleDownloadExpiry(scan.Items);
            if (downloadsFolderUnavailable)
            {
                downloadsWatcher?.Dispose();
                downloadsWatcher = null;
            }
            if (visibleRowsChanged)
                UpdateDownloadsHeading();
            if (visibleRowsChanged && !showingSections && activeSection == IslandSection.Downloads)
                RenderDownloads();
            if (downloadsWatcher is null)
                StartDownloadsWatcher();
            RenderActivity();
        }
        finally { downloadsBusy = false; }
    }

    private void ScheduleDownloadExpiry(IReadOnlyList<IslandDownload> downloads)
    {
        downloadExpiry?.Dispose();
        downloadExpiry = null;
        if (window is null)
            return;
        var now = DateTimeOffset.UtcNow;
        var due = downloads.Select(item => new DateTimeOffset(item.Updated, TimeSpan.Zero) +
            (item.Active ? TimeSpan.FromMinutes(2) : item.InProgress ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1)))
            .Where(time => time > now).DefaultIfEmpty().Min();
        if (due != default)
            downloadExpiry = UiScheduler.Current.At(window.Dispatcher, due, () =>
            {
                downloadExpiry = null;
                MarkDownloadsDirty();
                ScheduleDownloadEventScan();
            });
    }

    private void RenderDownloads() =>
        downloadsPage?.Render(downloadsFolder, downloadsFolderGeneration, downloadsFolderUnavailable, recentDownloads,
            shelf?.Invoke() is not null);

    private static Image DownloadStatusIcon(bool active, bool filled = false)
    {
        var color = active ? Dako.ThemeInk.Island : new SolidColorBrush(Color.FromRgb(48, 209, 88));
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(active && !filled ? null : color,
            active && !filled ? new Pen(color, 1.3) : null,
            new EllipseGeometry(new Point(8, 8), 7, 7)));
        var path = active ? Dako.Icons.IconRegistry.DownloadArrowMark : Dako.Icons.IconRegistry.DownloadCompleteMark;
        drawing.Children.Add(new GeometryDrawing(null, new Pen(active && !filled ? color : Dako.ThemeInk.Selected, 1.5)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, path));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 16, Height = 16,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), IsHitTestVisible = false };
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

    private IslandControlsPage ControlsView()
    {
        displayedControlTools = SectionTools;
        displayedControlsKey = ControlsKey;
        var visible = IslandControls.Visible(readSettings(), ControlAvailable);
        Action? openMixer = SectionTools.Mixer && volumeMixer is not null
            ? () => ShowEmbedded(SoundFeature.Id, Text("IslandMixer"), volumeMixer) : null;
        bool music = visible.Contains("music");
        if (music)
        {
            controlsMusic = new IslandMusicCard(() => ShowSection(IslandSection.Music), action => SendMedia(action));
            controlsMusic.Render(media, mediaCommandPending, mediaCommandFailed);
        }
        var tiles = new List<FrameworkElement>();
        foreach (var id in visible)
        {
            FrameworkElement? tile = null;
            switch (id)
            {
                case "mixer" when openMixer is not null:
                    tile = IslandControlTile.Create("mixer", Text("IslandMixer"), openMixer); break;
                case "keepAwake":
                    tile = awakeTile = IslandControlTile.CreateToggle("awake", Text("IslandKeepAwake"), () =>
                    {
                        try { AvailableKeepAwake?.Toggle(); }
                        catch (InvalidOperationException error)
                        {
                            SettingsStore.Log(error);
                            if (awakeTile is not null) awakeTile.ToolTip = error.Message;
                        }
                        RefreshControlsState();
                    });
                    awakeTile.Refresh(AvailableKeepAwake?.IsActive == true); break;
                case "timer": tile = timerTile = new IslandReadingTile("timer", Text("IslandTimer"), () => ShowSection(IslandSection.Timer)); break;
                case "calendar": tile = calendarTile = new IslandCalendarShortcut(() => readSettings().IslandCalendarFile, () => ShowSection(IslandSection.Calendar)); break;
                case "microphone": tile = new IslandMicrophoneShortcut(() => sound?.Invoke()?.PanelAudio is not null,
                    () => sound?.Invoke()?.ToggleMicrophones()); break;
                case "screenshot": tile = new IslandScreenshotShortcut(() => RunIslandCapture(feature => feature.CaptureScreenshotAsync())); break;
                case "recording": tile = new IslandRecordingShortcut(() => capture?.Invoke(),
                    () => RunIslandCapture(feature => feature.ToggleRecordingAsync())); break;
                case "speedTest": tile = IslandControlTile.Create("speedTest", IslandControls.Title(id),
                    () => { if (networkMonitor is not null) ShowEmbedded("network", Text("IslandNetwork"), networkMonitor); }); break;
                case "panel": tile = IslandControlTile.Create("panel", IslandControls.Title(id), () => OpenControlWindow(() => showAppPanel?.Invoke())); break;
                case "commandBar": tile = IslandControlTile.Create("command", IslandControls.Title(id), () => OpenControlWindow(() => commandBar?.Invoke()?.Open())); break;
                case "scratchpad": tile = IslandControlTile.Create("note", IslandControls.Title(id), () => OpenControlWindow(() => scratchpad?.Invoke()?.Open())); break;
            }
            if (tile is not null) { tile.Tag = id; tiles.Add(tile); }
        }
        RefreshControlsState();
        var rail = tiles.Count == 0 ? null : new IslandShortcutRail(tiles, OpenWidth - 2 * HorizontalInset,
            Math.Max(0, PageBudget - (music ? 90 : 0)));
        var display = new IslandControlsPage(controlsMusic, rail, null,
            !music && rail is null && !visible.Any(id => id is "volume" or "brightness"));
        ObservePageSize(display);
        var contextMenu = new SurfaceContextMenu();
        display.ContextMenu = contextMenu;
        contextMenu.Opened += (_, _) => TrackControlsMenu(true);
        contextMenu.Closed += (_, _) => TrackControlsMenu(false);
        Add("TopBarOpenFiles", () => Open("explorer.exe"));
        Add("ControlCenterDisplaySettings", () => Open("ms-settings:display"));
        Add("ControlCenterSoundSettings", () => Open("ms-settings:sound"));
        if (scratchpad?.Invoke() is not null)
            Add("IslandOpenScratchpad", () => scratchpad()?.Open());
        if (shelf?.Invoke() is not null)
            Add("IslandOpenShelf", () => shelf()?.Open());
        return display;

        void Add(string key, Action action)
        {
            var item = new MenuItem { Header = Text(key) };
            item.Click += (_, _) => action();
            contextMenu.Items.Add(item);
        }
    }

    private bool ControlAvailable(string id) => id switch
    {
        "volume" or "mixer" => SectionTools.Mixer,
        "microphone" => readSettings().InstalledFeatures.Contains(SoundFeature.Id) && sound?.Invoke() is not null,
        "screenshot" or "recording" => capture?.Invoke() is not null,
        "speedTest" => networkMonitor is not null && readSettings().InstalledFeatures.Contains(SystemMonitorFeature.Id),
        "brightness" => readSettings().InstalledFeatures.Contains(DisplaysFeature.Id) && displays?.Invoke() is not null,
        "music" or "timer" or "calendar" => true,
        "keepAwake" => AvailableKeepAwake is not null,
        "panel" => showAppPanel is not null,
        "commandBar" => commandBar?.Invoke() is not null,
        "scratchpad" => scratchpad?.Invoke() is not null,
        _ => false
    };

    private void OpenControlWindow(Action open)
    {
        EndKeyboardMode(restoreFocus: true);
        SetExpanded(false);
        open();
    }

    private void SetupControl(string id) => OpenControlWindow(() =>
    {
        if (id == "brightness" && displays?.Invoke() is { } feature) feature.Open();
        else if (showControlSetup is not null) showControlSetup(id);
        else showSettings?.Invoke();
    });

    private async Task RunIslandCapture(Func<CaptureFeature, Task> run)
    {
        if (capture?.Invoke() is not { } feature) return;
        OpenControlWindow(() => { });
        await run(feature);
    }

    private void TrackControlsMenu(bool open)
    {
        islandMenuOpen = open;
        if (!open) ScheduleHover();
    }

    private void RefreshControlsState()
    {
        awakeTile?.Refresh(AvailableKeepAwake?.IsActive == true);
        var title = Text(!clock.Active ? "IslandTimer" : clock.Mode == TimerMode.Stopwatch ? "IslandStopwatch" :
            clock.Mode != TimerMode.Pomodoro ? "IslandTimer" : !clock.IsBreak ? "IslandPomodoroFocus" :
            clock.IsLongBreak ? "IslandPomodoroLongBreak" : "IslandPomodoroShortBreak");
        var symbol = !clock.Active ? "timer" : clock.Finished ? "check" : !clock.Running ? "pause" :
            clock.Mode == TimerMode.Stopwatch ? "stopwatch" : "timer";
        timerTile?.Render(symbol, title, clock.Active ? clock.Display : null, clock.Active, Text("IslandTimer"),
            clock.Mode != TimerMode.Stopwatch);
    }

    private void UpdateControlsBand()
    {
        if (controlsBand is null) return;
        bool controls = !showingSections && activeSection == IslandSection.Controls;
        bool visible = controls && embeddedFeature is null && ControlAvailable("volume") && IslandControls.Shown(readSettings(), "volume");
        if (controls && pageTitle is not null)
            pageTitle.Visibility = embeddedFeature is null ? Visibility.Collapsed : Visibility.Visible;
        controlsBand.MaxWidth = Math.Max(1, HeaderLeadingRoom - 34);
        controlsBand.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible && controlsBand.Content is null)
        {
            var audio = new IslandVolumeControls(volumeMixer is not null
                ? () => ShowEmbedded(SoundFeature.Id, Text("IslandMixer"), volumeMixer) : null);
            audio.MenuOpenChanged += TrackControlsMenu;
            controlsBand.Content = audio;
        }
        else if (!visible)
            controlsBand.Content = null;
        if (brightnessBand is not null)
        {
            bool brightness = controls && embeddedFeature is null && ControlAvailable("brightness") && IslandControls.Shown(readSettings(), "brightness");
            brightnessBand.Visibility = brightness ? Visibility.Visible : Visibility.Collapsed;
            brightnessBand.Width = Math.Max(1, HeaderLeadingRoom - (pinned ? 34 : 0));
            if (brightness && brightnessBand.Content is null)
            {
                var level = new IslandBrightnessControls(readSettings, save, () => SetupControl("brightness"));
                level.MenuOpenChanged += TrackControlsMenu;
                brightnessBand.Content = level;
            }
            else if (!brightness) brightnessBand.Content = null;
        }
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
        bool showPicker = !showRecording && !expanded && !showCompletion && ActivityArbiter.Count(available) > 1 &&
            (activityPickerHovered || activityCombinationMenuOpen) && activityPicker is not null;
        if (showPicker)
            sideRoom = Math.Min(sideRoom, Math.Max(0, Math.Floor((standaloneDisplayWidth - 24 - CollapsedWidth) / 2) - IslandActivityPicker.SideInset));
        bool showDownload = !showRecording && !expanded && selected == IslandCompactActivity.Downloads && !showCompletion &&
            sideRoom >= DownloadMinimumWing && downloadActivityButton is not null;
        bool showTimer = !showRecording && !expanded && selected == IslandCompactActivity.Timer && sideRoom >= IslandCompactTimer.MinimumRoom && compactTimer is not null;
        bool showCalendar = !showRecording && !expanded && selected == IslandCompactActivity.Calendar && !showCompletion && compactCalendar is not null;
        bool showMusic = !showRecording && !expanded && selected == IslandCompactActivity.Music && !showCompletion && compactMusic is not null;
        bool showAwake = !showRecording && !expanded && selected == IslandCompactActivity.KeepAwake && !showCompletion &&
            sideRoom >= IslandCompactTimer.MinimumRoom && compactAwake is not null;
        bool showAgent = !showRecording && !expanded && selected == IslandCompactActivity.Agents && !showCompletion &&
            sideRoom >= IslandCompactAgent.MinimumRoom && compactAgent is not null;
        var title = clock.Active ? (clock.Finished ? Text("IslandTimerFinished") : clock.Display)
            : showCompletion ? "✓  " + Text("IslandDownloadComplete")
            : expanded || !settings.IslandTopBar ? "Dynamic Island" : string.Empty;
        strip.Text = expanded || clock.Active ? string.Empty : title;
        strip.Margin = settings.IslandAttachedNotch ? new Thickness(12, 7, 12, 5) : new Thickness(12, 4, 12, 2);
        bool showActivity = showRecording || showDownload || showTimer || showMusic || showCalendar || showAwake || showAgent;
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

    private ContextMenu BuildIslandMenu()
    {
        var menu = new SurfaceContextMenu();
        var sections = new MenuItem { Header = Text(showingSections ? "IslandBackToSection" : "IslandShowSections") };
        sections.Click += (_, _) => { if (showingSections) ReturnToSection(); else ShowSections(); };
        menu.Items.Add(sections);
        var pin = new MenuItem { Header = Text(pinned ? "IslandUnpin" : "IslandPin"), IsCheckable = true, IsChecked = pinned };
        pin.Click += (_, _) => TogglePin();
        menu.Items.Add(pin);
        if (showSettings is not null)
        {
            var settings = new MenuItem { Header = Text("Settings") };
            settings.Click += (_, _) => showSettings();
            menu.Items.Add(settings);
        }
        var collapse = new MenuItem { Header = Text("IslandCollapse") };
        collapse.Click += (_, _) => { pinned = false; RenderActivity(); EndKeyboardMode(restoreFocus: true); SetExpanded(false); };
        menu.Items.Add(collapse);
        menu.Opened += (_, _) =>
        {
            islandMenuOpen = true;
            sections.Header = Text(showingSections ? "IslandBackToSection" : "IslandShowSections");
            pin.Header = Text(pinned ? "IslandUnpin" : "IslandPin");
            pin.IsChecked = pinned;
        };
        menu.Closed += (_, _) => { islandMenuOpen = false; ScheduleHover(); };
        return menu;
    }

    private static Image IslandNavigationIcon(string symbol)
    {
        var drawing = new DrawingGroup();
        var ink = symbol == "pin" ? Dako.ThemeInk.Island : new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
        var pen = new Pen(ink, 1.25) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (symbol == "sections")
        {
            foreach (double x in new[] { 1d, 7d })
                foreach (double y in new[] { 1d, 7d })
                    drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(x, y, 4, 4), 0.8, 0.8)));
        }
        else if (symbol == "back")
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.CalendarBackMark));
        else if (symbol == "forward")
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.CalendarForwardMark));
        else if (symbol == "today")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(6, 6), 5, 5)));
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(6, 6), 2, 2)));
        }
        else if (symbol == "external")
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.CalendarExternalMark));
        else
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, Dako.Icons.IconRegistry.PinFillMark));
            drawing.Children.Add(new GeometryDrawing(null, pen, Dako.Icons.IconRegistry.PinStemMark));
        }
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 12, Height = 12, IsHitTestVisible = false };
    }

    private void AnnounceStrip()
    {
        UIElement? notice = compactTimer?.Reading is { IsVisible: true } reading ? reading : strip;
        if (notice is { IsVisible: true } && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(notice)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    private static TextBlock Label(string title, double size, bool strong = false) => new()
    {
        Text = title, Foreground = strong ? Dako.ThemeInk.Island : Tint(194), FontSize = size,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static void SetButtonLabel(Button button, string label)
    {
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }

    private static Button Chip(string name, Action? action = null)
    {
        var button = new Button
        {
            Content = name, Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(2, 0, 2, 3),
            Background = Tint(33), Foreground = Dako.ThemeInk.Island, BorderBrush = Tint(65), Cursor = Cursors.Hand,
            Style = OverlayHost.ShellStyle("ShellButton")
        };
        if (action is not null)
            button.Click += (_, _) => action();
        return button;
    }

    private static SolidColorBrush Tint(byte gray) => new(Color.FromRgb(gray, gray, gray));

    private enum IslandSection { Music, Timer, Downloads, Controls, Calendar, Notifications, Camera, Agents }
}
