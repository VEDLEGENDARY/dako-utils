using System;
using System.Collections.Generic;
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
using Windows.UI.Notifications.Management;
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
    private const double ExpandedHeight = 328;
    private const double HorizontalInset = 28;
    private const double HeaderHeight = 36;
    private const double PageGap = 12;
    private const double BottomInset = 16;
    private const double HeaderChrome = HeaderHeight + PageGap + BottomInset;
    private const double SectionSearchEmptyHeight = 140;
    private double OpenWidth => readSettings().IslandCompact ? 480 : ExpandedWidth;
    private double PageBudget => readSettings().IslandCompact ? 180 : 264;
    private double HeaderLeadingRoom => Math.Max(0, (OpenWidth - 2 * HorizontalInset - CollapsedWidth - 16) / 2);

    private readonly DispatcherTimer input = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly IslandResizeMotion resizeMotion = new();
    private double resizeWidthLimit = double.PositiveInfinity;
    private readonly Dictionary<Key, Action> sectionShortcuts = new();
    private IslandTopBar? topBar;
    private double standaloneDisplayWidth;
    private bool placementQueued;
    private readonly DispatcherTimer updates = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly IslandTimer clock = new();
    private readonly IslandMedia mediaBridge = new();
    private string downloadsFolder = IslandDownloads.Folder();
    private Window? window;
    private HwndSource? islandSource;
    private static readonly int TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
    private IDisposable? shortcut;
    private IntPtr keyboardReturnWindow;
    private bool keyboardMode;
    private WindowEvents? foregroundEvents;
    private Border? capsule;
    private StackPanel? details;
    private IslandArrival? arrival;
    private TextBlock? strip;
    private Button? downloadActivityButton;
    private MiddleEllipsisText? downloadActivityName;
    private IslandCompactTimer? compactTimer;
    private IslandCompactMusic? compactMusic;
    private StackPanel? expandedMusic;
    private readonly IslandTrackMotion expandedTrackMotion = new();
    private IslandCompactCalendar? compactCalendar;
    private IslandCompactAwake? compactAwake;
    private IslandCompactAgent? compactAgent;
    private IReadOnlyList<IslandAgentTurn> liveAgentTurns = [];
    private (bool Codex, bool Copilot, bool Claude, bool OpenCode) liveAgentProviders;
    private int liveAgentRevision;
    private Task? liveAgentRead;
    private long nextLiveAgentRead;
    private readonly IslandCalendarCountdownFeed calendarCountdownFeed = new();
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
    private KeepAwakeFeature? AvailableKeepAwake => readSettings().InstalledFeatures.Contains(KeepAwakeFeature.Id) ? keepAwake?.Invoke() : null;
    private string displayedControlsKey = string.Empty;
    private double controlsBodyHeight = 164;
    private string ControlsKey => readSettings().IslandControlOrder + "|" + readSettings().IslandHiddenControls + "|" +
        readSettings().IslandCompact + "|" + readSettings().IslandBrightnessEnabled + "|" +
        string.Join(',', IslandControls.Supported.Where(ControlAvailable));
    private bool ControlsToolsChanged => displayedControlTools != SectionTools || displayedControlsKey != ControlsKey;
    private (bool Mixer, bool Capture, bool Shelf, bool Monitor, bool Scratchpad) displayedControlTools;
    private StackPanel? calendarNavigation;
    private DateTime calendarFocus = DateTime.Today;
    private bool calendarBrowsing;
    private DateTime? calendarSelectedDay;
    private IslandCalendarWeekStrip? calendarWeekStrip;
    private IslandCalendarMonthGrid? calendarMonthGrid;
    private bool calendarShowingMonth;
    private ScrollViewer? calendarAgendaScroller;
    private double CalendarAgendaBudget => PageBudget - 62;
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
    private bool expanded;
    private bool pinned;
    private bool suppressed = true;
    private long lastHover;
    private long nextPlacementCheck;
    private long hoverStarted;
    private int lifecycle;
    private Task? mediaRead;
    private bool mediaCommandPending;
    private bool mediaCommandFailed;
    private bool downloadsBusy;
    private int downloadsDirty = 1;
    private DispatcherTimer? downloadEventScan;
    private long lastDownloadScan;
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
    private TextBlock? clockText;
    private Button? clockToggle;
    private TimerMode selectedTimerMode;
    private Button[]? timerModeButtons;
    private IslandTimerRuler? timerRuler;
    private bool updatingTimerRuler;
    private FrameworkElement? pomodoroOptions;
    private readonly List<Action> refreshPomodoroOptions = new();
    private FrameworkElement? timerModes;
    private TextBlock? timerPhase;
    private Button? timerRunToggle;
    private Viewbox? timerClockBox;
    private StackPanel? downloadRows;
    private readonly Dictionary<string, DownloadCard> downloadCards = new(StringComparer.Ordinal);
    private IslandCamera? camera;
    private DispatcherTimer? cameraFrames;
    private Image? cameraImage;
    private bool notificationsBusy;
    private int notificationRefresh;
    private StackPanel? notificationRows;
    private Func<bool, Task>? reloadCalendar;
    private string? displayedCalendarFile;
    private IReadOnlyList<IslandAppointment>? calendarAppointments;
    private StackPanel? calendarEntries;
    private long calendarRenderMinute;
    private long nextCalendarCheck;
    private string? notificationStatusKey;
    private StackPanel? agentRows;
    private bool agentsBusy;
    private (bool Codex, bool Claude, bool Copilot, bool OpenCode) agentActivityEnabled;
    private (bool Codex, bool Claude, bool Copilot, bool OpenCode) AgentActivityOptions
    {
        get
        {
            var settings = readSettings();
            return (settings.IslandShowCodexActivity, settings.IslandShowClaudeActivity,
                settings.IslandShowCopilotActivity, settings.IslandShowOpenCodeActivity);
        }
    }
    private long lastAgentRefresh;

    public void Start()
    {
        lifecycle++;
        SyncDownloadsFolder();
        window = OverlayHost.Create("Dynamic Island", false, ExpandedWidth + 108, ExpandedHeight + 64, layered: true);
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
        try { foregroundEvents = new(3, 3, (_, _) => UpdateVisibility(IsFullscreen(WindowService.Foreground))); }
        catch (InvalidOperationException error) { SettingsStore.Log(error); }
        StartDownloadsWatcher();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        input.Tick += CheckPointer;
        updates.Tick += Refresh;
        updates.Start();
        var startupRevision = lifecycle;
        window.Dispatcher.BeginInvoke(() =>
        {
            if (startupRevision == lifecycle && window is not null)
                Refresh(null, EventArgs.Empty);
        });
    }

    public void Dispose()
    {
        lifecycle++;
        shortcut?.Dispose();
        shortcut = null;
        EndKeyboardMode(restoreFocus: true, closing: true);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        input.Stop();
        updates.Stop();
        mediaCommandPending = mediaCommandFailed = false;
        input.Tick -= CheckPointer;
        updates.Tick -= Refresh;
        islandSource?.RemoveHook(OnIslandMessage);
        islandSource = null;
        foregroundEvents?.Dispose();
        foregroundEvents = null;
        StopCamera();
        downloadsWatcher?.Dispose();
        downloadsWatcher = null;
        downloadEventScan?.Stop();
        downloadEventScan = null;
        if (downloadsHeading?.ContextMenu is { } menu)
            menu.IsOpen = false;
        downloadsMenuOpen = false;
        if (capsule?.ContextMenu is { } islandMenu)
            islandMenu.IsOpen = false;
        islandMenuOpen = false;
        recentDownloads = null;
        downloadRows = null;
        downloadCards.Clear();
        notificationRows = null;
        reloadCalendar = null;
        calendarAppointments = null;
        calendarEntries = null;
        calendarWeekStrip = null;
        calendarMonthGrid = null;
        calendarShowingMonth = false;
        calendarAgendaScroller = null;
        notificationsBusy = false;
        agentRows = null;
        lastAgentRefresh = 0;
        lastDownloadScan = 0;
        Interlocked.Exchange(ref downloadCompleted, 0);
        announcedDownload = 0;
        MarkDownloadsDirty();
        window?.Close();
        window = null;
        placementQueued = false;
        capsule = null;
        resizeMotion.Reset();
        resizeWidthLimit = double.PositiveInfinity;
        standaloneDisplayWidth = 0;
        sectionShortcuts.Clear();
        refreshPomodoroOptions.Clear();
        pomodoroOptions = null;
        timerRuler = null;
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
        liveAgentRead = null;
        liveAgentTurns = [];
        nextLiveAgentRead = 0;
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
        calendarNavigation = null;
        sectionQuery = string.Empty;
        downloadsHeading = null;
        sectionsButton = null;
        pinButton = null;
        leftRail = rightRail = null;
        pinned = expanded = false;
        suppressed = true;
        hoverStarted = lastHover = 0;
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
        RefreshLiveAgents();
        if (!showingSections && activeSection == IslandSection.Downloads)
            RenderDownloads();
        Reposition();
        UpdateStrip();
        if (capsule is { } island && island.ActualWidth > 0 && island.ActualHeight > 0)
            island.Clip = IslandOutline(island.ActualWidth, island.ActualHeight);
        if (showingSections && (page?.Content is not IslandSectionGallery gallery ||
            gallery.Compact != readSettings().IslandCompact))
            ShowSections();
        if (details is not null)
            details.Width = OpenWidth - 2 * HorizontalInset;
        if (sectionSearch is not null)
            sectionSearch.AvailableWidth = Math.Max(1, HeaderLeadingRoom - 34);
        UpdateCalendarHeading();
        UpdateControlsBand();
        if (pageScroller is not null)
            pageScroller.MaxHeight = PageViewportHeight;
        if (calendarAgendaScroller is not null)
            calendarAgendaScroller.Height = CalendarAgendaBudget;
        UpdateCalendarSurface();
        if (calendarAppointments is { } calendarItems && calendarEntries is { } calendarRows)
            RenderAppointments(calendarItems, calendarRows, DateTime.Now);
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
            !string.Equals(displayedCalendarFile, readSettings().IslandCalendarFile, StringComparison.Ordinal))
            ShowSection(IslandSection.Calendar);
        else if (!showingSections && activeSection == IslandSection.Agents && expanded && embeddedFeature is null &&
            agentActivityEnabled != AgentActivityOptions)
            ShowSection(IslandSection.Agents);
        else if (!showingSections && activeSection == IslandSection.Controls && embeddedFeature is null &&
            ControlsToolsChanged)
            ShowSection(IslandSection.Controls);
    }

    public FrameworkElement SettingsView
    {
        get
        {
            var block = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            block.Children.Add(new TextBlock { Text = "Dynamic Island", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold });
            var focus = UtilityUi.Button(Text("IslandFocus"), OpenFromKeyboard);
            focus.ToolTip = hotkeys.Describe(OpenShortcut);
            block.Children.Add(focus);
            var displayLabel = new TextBlock { Text = Text("IslandDisplay"), Foreground = Brushes.White, Margin = new Thickness(0, 5, 0, 4) };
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
            block.Children.Add(UtilityUi.Toggle("Compact island", current.IslandCompact,
                value => save(readSettings() with { IslandCompact = value })));
            block.Children.Add(UtilityUi.Toggle("Show top bar", current.IslandTopBar,
                value => save(readSettings() with { IslandTopBar = value })));
            block.Children.Add(IslandControls.Settings(readSettings, save, ControlAvailable, SetupControl));
            block.Children.Add(UtilityUi.Toggle("Show recent Codex session activity", current.IslandShowCodexActivity,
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
        return surface;
    }

    private StackPanel Rail(HorizontalAlignment side) => new()
    {
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top,
        Margin = RailMargin(side), Visibility = Visibility.Collapsed
    };

    private Thickness RailMargin(HorizontalAlignment side)
    {
        var gutter = 5 + (ExpandedWidth - OpenWidth) / 2;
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

    private Border BuildPill()
    {
        double height = readSettings().IslandAttachedNotch ? CollapsedHeight : IdleCapsuleHeight;
        capsule = new Border
        {
            Width = CollapsedWidth, Height = height, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Clip = IslandOutline(CollapsedWidth, height)
        };
        capsule.SetResourceReference(Border.BackgroundProperty, "Island.Body");
        AutomationProperties.SetName(capsule, "Dynamic Island");
        capsule.SizeChanged += (sender, size) =>
        {
            ((Border)sender).Clip = IslandOutline(size.NewSize.Width, size.NewSize.Height);
            topBar?.SetNotchWidth(size.NewSize.Width);
        };
        var body = new StackPanel();
        strip = new TextBlock
        {
            Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, MinHeight = 15,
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
            lastHover = Environment.TickCount64;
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
                UpdateStrip();
            });
        body.Children.Add(activityPicker);
        details = new StackPanel { Width = OpenWidth - 2 * HorizontalInset, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, BottomInset), Visibility = Visibility.Hidden };
        arrival = new IslandArrival(details);
        var band = new Grid { Height = HeaderHeight, Margin = new Thickness(0, 0, 0, PageGap) };
        band.ColumnDefinitions.Add(new ColumnDefinition());
        band.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CollapsedWidth + 16) });
        band.ColumnDefinitions.Add(new ColumnDefinition());
        var navigation = new DockPanel { VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        band.Children.Add(navigation);
        sectionsButton = Chip(string.Empty, () =>
        {
            if (showingSections) ReturnToSection();
            else if (!BackFromMetric()) ShowSections();
        });
        sectionsButton.Style = OverlayHost.ShellStyle("IslandIconButton");
        sectionsButton.Background = Brushes.Transparent;
        sectionsButton.Foreground = Tint(140);
        sectionsButton.Padding = new Thickness(0);
        sectionsButton.Content = IslandNavigationIcon("sections");
        sectionsButton.Margin = new Thickness(0, 0, 6, 0);
        AutomationProperties.SetHelpText(sectionsButton, Text("IslandSectionKeyboardHelp"));
        DockPanel.SetDock(sectionsButton, Dock.Left);
        navigation.Children.Add(sectionsButton);
        var pin = pinButton = Chip(string.Empty, TogglePin);
        pin.Style = OverlayHost.ShellStyle("IslandIconButton");
        pin.Padding = new Thickness(0);
        pin.Content = IslandNavigationIcon("pin");
        pin.Background = new SolidColorBrush(Color.FromArgb(31, 255, 255, 255));
        pin.Margin = new Thickness(6, 0, 0, 0);
        pin.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
        SetButtonLabel(pin, Text("IslandPin"));
        pin.HorizontalAlignment = HorizontalAlignment.Right;
        pin.VerticalAlignment = VerticalAlignment.Center;
        var trailing = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        brightnessBand = new ContentControl { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        trailing.Children.Add(brightnessBand);
        calendarNavigation = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
        void CalendarAction(string symbol, string title, Action action, bool separated = false)
        {
            var button = Chip(string.Empty, action);
            button.Style = OverlayHost.ShellStyle("IslandIconButton");
            button.Background = Brushes.Transparent;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(separated ? 6 : 0, 0, 0, 0);
            button.Content = IslandNavigationIcon(symbol);
            SetButtonLabel(button, Text(title));
            calendarNavigation.Children.Add(button);
        }
        CalendarAction("back", "IslandCalendarPreviousWeek", () => MoveCalendar(-1));
        CalendarAction("today", "IslandCalendarToday", () => MoveCalendar(0));
        CalendarAction("forward", "IslandCalendarNextWeek", () => MoveCalendar(1));
        CalendarAction("external", "IslandCalendarOpen", () => { if (displayedCalendarFile is { } file) Open(file); }, separated: true);
        trailing.Children.Add(calendarNavigation);
        trailing.Children.Add(pin);
        Grid.SetColumn(trailing, 2);
        band.Children.Add(trailing);
        pageTitle = Label(Text("IslandSections"), 15, true);
        AutomationProperties.SetHeadingLevel(pageTitle, AutomationHeadingLevel.Level1);
        pageTitle.Margin = new Thickness(7, 0, 0, 0);
        pageTitle.VerticalAlignment = VerticalAlignment.Center;
        var heading = new Grid();
        heading.Children.Add(pageTitle);
        sectionSearch = new IslandSectionSearch { AvailableWidth = Math.Max(1, HeaderLeadingRoom - 34) };
        sectionSearch.QueryChanged += query => { sectionQuery = query; if (showingSections) ShowSections(resetHighlight: true); };
        sectionSearch.FocusRequested += () => { if (!keyboardMode) OpenFromKeyboard(); };
        sectionSearch.OpenResultRequested += () => (page?.Content as IslandSectionGallery)?.HighlightedResult?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        sectionSearch.NavigateResultsRequested += (key, modifiers) => (page?.Content as IslandSectionGallery)?.Navigate(key, sectionQuery.Length > 0, modifiers);
        heading.Children.Add(sectionSearch);
        calendarHeading = new Button { FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, Height = 28, Padding = new Thickness(7, 0, 7, 0),
            Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left,
            Style = OverlayHost.ShellStyle("IslandBandButton"), Visibility = Visibility.Collapsed };
        calendarHeading.SizeChanged += (_, _) => UpdateCalendarMonthLabel();
        calendarHeading.Click += (_, _) => SetCalendarMonth(!calendarShowingMonth);
        calendarHeading.ContextMenu = BuildCalendarMenu();
        heading.Children.Add(calendarHeading);
        controlsBand = new ContentControl { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Stretch };
        heading.Children.Add(controlsBand);
        downloadsHeading = new Button
        {
            Height = 28, FontSize = 12, FontWeight = FontWeights.Medium,
            Foreground = Tint(217), Padding = new Thickness(7, 0, 7, 0),
            HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 300,
            Style = OverlayHost.ShellStyle("IslandBandButton"), Visibility = Visibility.Collapsed
        };
        downloadsHeading.Click += (_, _) => ShowDownloadsFolderMenu();
        heading.Children.Add(downloadsHeading);
        navigation.Children.Add(heading);
        details.Children.Add(band);
        strip.PreviewMouseWheel += (_, args) =>
        {
            StepSection(args.Delta < 0 ? 1 : -1);
            args.Handled = true;
        };
        page = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        pageScroller = new ScrollViewer { Content = page, MaxHeight = PageBudget, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Style = OverlayHost.ShellStyle("IslandScrollViewer") };
        details.Children.Add(pageScroller);
        body.Children.Add(details);
        capsule.Child = body;
        capsule.ContextMenu = BuildIslandMenu();
        ShowSections();
        return capsule;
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
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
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
                lastHover = Environment.TickCount64;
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
        lastHover = Environment.TickCount64;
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

    private void RefreshCalendarCountdown()
    {
        var settings = readSettings();
        calendarCountdownFeed.Refresh(settings.IslandCalendarCountdown || settings.IslandCalendarTimeLeft ||
            settings.IslandCalendarCountdownChoices.Count > 0 ? settings.IslandCalendarFile : null, RefreshCountdownChoices);
    }

    private static (bool Codex, bool Copilot, bool Claude, bool OpenCode) LiveAgentProviders(AppSettings settings) => settings.IslandShowLiveAgents
        ? (settings.IslandShowCodexActivity, settings.IslandShowCopilotActivity, settings.IslandShowClaudeActivity, settings.IslandShowOpenCodeActivity) : default;

    private void RefreshLiveAgents()
    {
        var providers = LiveAgentProviders(readSettings());
        if (providers != liveAgentProviders)
        {
            liveAgentProviders = providers;
            liveAgentRevision++;
            liveAgentRead = null;
            liveAgentTurns = [];
            nextLiveAgentRead = 0;
        }
        if (providers == default || liveAgentRead is { IsCompleted: false } || Environment.TickCount64 < nextLiveAgentRead)
            return;
        nextLiveAgentRead = Environment.TickCount64 + 5000;
        liveAgentRead = ReadLiveAgents(liveAgentRevision, providers);
    }

    private async Task ReadLiveAgents(int revision, (bool Codex, bool Copilot, bool Claude, bool OpenCode) providers)
    {
        IReadOnlyList<IslandAgentTurn> turns = [];
        try { turns = await IslandAgents.ReadLiveAsync(providers.Codex, providers.Copilot, providers.Claude, providers.OpenCode); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        { SettingsStore.Log(error); }
        if (revision != liveAgentRevision)
            return;
        liveAgentTurns = turns;
        UpdateStrip();
    }

    private void RefreshCountdownChoices()
    {
        var settings = readSettings();
        var choices = IslandCalendarCountdown.Reconcile(settings.IslandCalendarCountdownChoices, calendarCountdownFeed.Events, DateTime.Now);
        if (choices is not null)
            save(settings with { IslandCalendarCountdownChoices = choices });
        UpdateStrip();
    }

    private void ChooseCalendarCountdown(IslandAppointment appointment, bool chosen)
    {
        var settings = readSettings();
        if (settings.IslandCalendarCountdown || appointment.AllDay || appointment.Start <= DateTime.Now ||
            appointment.CountdownKey.Length == 0 || !string.Equals(settings.IslandCalendarFile, displayedCalendarFile, StringComparison.Ordinal))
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

    private static double CompactEdgeInset(double boxHeight, double radius)
    {
        var (shoulder, corner) = NotchCorners(CollapsedWidth, CollapsedHeight);
        const double gap = 5;
        double reach = corner - radius - gap;
        double drop = corner - radius - (CollapsedHeight - boxHeight) / 2;
        if (reach <= 0 || drop <= 0)
            return shoulder + gap;
        double span = reach > drop ? Math.Sqrt(reach * reach - drop * drop) : 0;
        return Math.Max(shoulder + gap, shoulder + corner - radius - span);
    }

    private static (double Shoulder, double Bottom) NotchCorners(double width, double height)
    {
        double shoulder = Math.Min(Math.Min(14, height * 0.19), width / 2);
        return (shoulder, Math.Min(Math.Min(28, height * 0.34), (width - 2 * shoulder) / 2));
    }

    private Geometry IslandOutline(double width, double height)
    {
        if (readSettings().IslandAttachedNotch)
            return AttachedNotchOutline(width, height);
        double bodyWidth = Math.Max(0, width - 2 * CapsuleMargin);
        double bodyHeight = Math.Max(0, height - 2 * CapsuleMargin);
        double radius = Math.Min(28, Math.Min(bodyWidth, bodyHeight) / 2);
        var geometry = new RectangleGeometry(new Rect(CapsuleMargin, CapsuleMargin, bodyWidth, bodyHeight), radius, radius);
        geometry.Freeze();
        return geometry;
    }

    internal static Geometry AttachedNotchOutline(double width, double height)
    {
        const double tangent = 0.55228475;
        var (shoulder, bottom) = NotchCorners(width, height);
        double shoulderControl = shoulder * (1 - tangent);
        double bottomControl = bottom * (1 - tangent);
        var shape = new StreamGeometry();
        using (var outline = shape.Open())
        {
            outline.BeginFigure(new Point(0, 0), isFilled: true, isClosed: true);
            outline.LineTo(new Point(width, 0), true, false);
            outline.BezierTo(new Point(width - shoulder * tangent, 0), new Point(width - shoulder, shoulderControl),
                new Point(width - shoulder, shoulder), true, false);
            outline.LineTo(new Point(width - shoulder, height - bottom), true, false);
            outline.BezierTo(new Point(width - shoulder, height - bottomControl),
                new Point(width - shoulder - bottomControl, height), new Point(width - shoulder - bottom, height), true, false);
            outline.LineTo(new Point(shoulder + bottom, height), true, false);
            outline.BezierTo(new Point(shoulder + bottomControl, height), new Point(shoulder, height - bottomControl),
                new Point(shoulder, height - bottom), true, false);
            outline.LineTo(new Point(shoulder, shoulder), true, false);
            outline.BezierTo(new Point(shoulder, shoulderControl), new Point(shoulder * tangent, 0),
                new Point(0, 0), true, false);
        }
        shape.Freeze();
        return shape;
    }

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
        UpdateStrip();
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
        StopCamera();
        reloadCalendar = null;
        calendarAppointments = null;
        calendarEntries = null;
        calendarWeekStrip = null;
        calendarMonthGrid = null;
        calendarShowingMonth = false;
        calendarAgendaScroller = null;
        bool opening = !showingSections;
        var previous = resetHighlight || opening ? null : page.Content as IslandSectionGallery;
        var preferred = previous?.HighlightedResult is { } highlighted ? AutomationProperties.GetAcceleratorKey(highlighted) : null;
        bool restoreTileFocus = keyboardMode && previous?.IsKeyboardFocusWithin == true;
        if (!showingSections && sectionSearch is not null)
            sectionSearch.Query = string.Empty;
        showingSections = true;
        embeddedFeature = null;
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
                    FontSize = 10, Foreground = Brushes.White, Opacity = .7,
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
                typeface, 11, Brushes.White, pixelsPerDip).WidthIncludingTrailingWhitespace)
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
            IslandSection.Timer => selectedTimerMode == TimerMode.Pomodoro &&
                !(clock.Active && clock.Mode == TimerMode.Pomodoro) ? HeaderChrome + 166 : HeaderChrome + 130,
            IslandSection.Music => HeaderChrome + 144,
            IslandSection.Controls => HeaderChrome + controlsBodyHeight,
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
        nextPlacementCheck = Environment.TickCount64 + 5000;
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
            topBar ??= new IslandTopBar(showSettings, Reposition, UpdateStrip, commandBar);
            topBar.Configure(settings, save, keepAwake, capture, NotificationWidgets);
            topBar.SetNotchWidth(capsule?.ActualWidth is > 0 and var drawnWidth ? drawnWidth : CollapsedWidth);
            topBar.Refresh(WindowService.Foreground);
            placement = topBar.ShowAt(selected.Bounds, placement);
            topBar.SetMenuInput(settings.WindowsKeySystemMenu ? menuInput : null);
        }
        OverlayHost.Position(window, placement, true, gap: 0, reassertTopmost: true, allowHorizontalOverflow: true);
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
            if (expanded && timerRuler is { IsVisible: true } ruler && window is { } host &&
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

    private void CheckPointer(object? sender, EventArgs args)
    {
        if (window?.IsVisible != true || capsule is null || suppressed)
            return;

        var mouse = Forms.Cursor.Position;
        var origin = capsule.PointToScreen(new System.Windows.Point());
        var dpi = VisualTreeHelper.GetDpi(capsule);
        var width = capsule.ActualWidth * dpi.DpiScaleX;
        var height = capsule.ActualHeight * dpi.DpiScaleY;
        var hover = mouse.X >= origin.X - 3 && mouse.X <= origin.X + width + 3
            && mouse.Y >= origin.Y - 3 && mouse.Y <= origin.Y + height + 3;
        if (expanded && !hover)
            hover = HitsRail(leftRail, mouse) || HitsRail(rightRail, mouse);
        var now = Environment.TickCount64;
        if (hover)
        {
            lastHover = now;
            if (hoverStarted == 0)
                hoverStarted = now;
        }
        else
            hoverStarted = 0;
        bool releasedMusic = !hover && heldCompactTrack is not null;
        if (releasedMusic)
            heldCompactTrack = null;
        if (activityPickerHovered != (!expanded && hover))
        {
            activityPickerHovered = !expanded && hover;
            UpdateStrip();
        }
        else if (releasedMusic)
            UpdateStrip();
        var settings = readSettings();
        if (!expanded && hover && activityPicker?.Visibility != Visibility.Visible &&
            compactMusic?.Visibility != Visibility.Visible && compactCalendar?.Visibility != Visibility.Visible &&
            compactAwake?.Visibility != Visibility.Visible && compactAgent?.Visibility != Visibility.Visible && !islandMenuOpen &&
            Mouse.LeftButton != MouseButtonState.Pressed &&
            now - hoverStarted >= settings.IslandHoverMilliseconds)
            SetExpanded(true);
        else if (expanded && !pinned && !keyboardMode && !downloadsMenuOpen && !islandMenuOpen && strip?.AreAnyTouchesCaptured != true &&
            now - lastHover >= settings.IslandCloseMilliseconds)
            SetExpanded(false);
    }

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

    private static bool HitsRail(FrameworkElement? rail, System.Drawing.Point mouse)
    {
        if (rail?.IsVisible != true || rail.ActualWidth <= 0 || rail.ActualHeight <= 0)
            return false;
        var start = rail.PointToScreen(new System.Windows.Point());
        var end = rail.PointToScreen(new System.Windows.Point(rail.ActualWidth, rail.ActualHeight));
        return mouse.X >= start.X - 10 && mouse.X < end.X + 10 && mouse.Y >= start.Y && mouse.Y < end.Y;
    }

    private void SetExpanded(bool value)
    {
        if (window is null || capsule is null || details is null || expanded == value)
            return;
        expanded = value;
        if (value)
        {
            activityPickerHovered = false;
            heldCompactTrack = null;
            activityPicker?.CloseMenu();
        }
        UpdateStrip();
        UpdateIslandClickThrough(window);
        if (leftRail is not null)
            leftRail.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (rightRail is not null)
            rightRail.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        arrival?.SetExpanded(value);
        if (value && showingSections && displayedSectionTools != SectionTools)
            ShowSections();
        else if (!showingSections && activeSection == IslandSection.Camera && value)
            ShowSection(IslandSection.Camera);
        else if (!showingSections && activeSection == IslandSection.Agents && value &&
            agentActivityEnabled != AgentActivityOptions)
            ShowSection(IslandSection.Agents);
        else if (!value)
            StopCamera();
        if (value)
            AnimateSize(new Size(OpenWidth, SectionHeight));
    }

    private void AnimateSize(Size target, bool animated = true, double maximumWidth = double.PositiveInfinity)
    {
        if (capsule is null)
            return;
        if (animated && maximumWidth >= resizeWidthLimit &&
            (double)capsule.GetAnimationBaseValue(FrameworkElement.WidthProperty) == target.Width &&
            (double)capsule.GetAnimationBaseValue(FrameworkElement.HeightProperty) == target.Height)
            return;
        var drawn = capsule.RenderSize;
        resizeWidthLimit = maximumWidth;
        capsule.Width = target.Width;
        capsule.Height = target.Height;
        if (!animated || !SystemParameters.ClientAreaAnimation || drawn.Width <= 0 || drawn.Height <= 0 || drawn == target)
        {
            resizeMotion.Reset();
            capsule.ApplyAnimationClock(FrameworkElement.WidthProperty, null);
            capsule.ApplyAnimationClock(FrameworkElement.HeightProperty, null);
            return;
        }
        var resize = resizeMotion.Retarget(drawn, target, maximumWidth);
        capsule.ApplyAnimationClock(FrameworkElement.WidthProperty, (AnimationClock)resize.Children[0]);
        capsule.ApplyAnimationClock(FrameworkElement.HeightProperty, (AnimationClock)resize.Children[1]);
    }

    private async void Refresh(object? sender, EventArgs args)
    {
        var revision = lifecycle;
        if (window is null)
            return;
        try
        {
            var foreground = WindowService.Foreground;
            var fullscreen = IsFullscreen(foreground);
            UpdateVisibility(fullscreen);
            if (!fullscreen)
                topBar?.Refresh(foreground);
            if (!fullscreen && Environment.TickCount64 >= nextPlacementCheck)
                Reposition();
            if (expanded && showingSections && displayedSectionTools != SectionTools)
                ShowSections();
            if (expanded && !showingSections && activeSection == IslandSection.Controls && embeddedFeature is null &&
                ControlsToolsChanged)
                ShowSection(IslandSection.Controls);

            var completed = clock.Finished;
            clock.Tick();
            RefreshCalendarCountdown();
            RefreshLiveAgents();
            RenderTimer();
            if (expanded && !showingSections && activeSection == IslandSection.Controls && embeddedFeature is null)
                RefreshControlsState();
            if (expanded && !showingSections && activeSection == IslandSection.Calendar &&
                calendarAppointments is { } appointments && calendarEntries is { } entries &&
                DateTime.Now.Ticks / TimeSpan.TicksPerMinute != calendarRenderMinute)
                RenderAppointments(appointments, entries, DateTime.Now);
            UpdateStrip();
            if (clock.Finished && !completed)
            {
                System.Media.SystemSounds.Asterisk.Play();
                AnnounceStrip();
            }

            if (!downloadsBusy && downloadEventScan?.IsEnabled != true && (Interlocked.Exchange(ref downloadsDirty, 0) != 0 ||
                Environment.TickCount64 - lastDownloadScan >= (downloadsWatcher is null ? 5000 : 30000)))
                await RefreshDownloadsAsync(revision);
            if (revision == lifecycle && !mediaCommandPending && mediaRead is not { IsCompleted: false } && !fullscreen && !suppressed)
                await (mediaRead = RefreshMediaAsync(revision));
            if (revision == lifecycle && expanded && !showingSections && activeSection == IslandSection.Notifications
                && notificationRows is not null && !notificationsBusy && ++notificationRefresh % 5 == 0)
                await UpdateNotifications(request: false);
            if (revision == lifecycle && expanded && !showingSections && activeSection == IslandSection.Agents &&
                !agentsBusy && agentRows is not null && Environment.TickCount64 - lastAgentRefresh >= 5000)
                await ShowRunningAgents();
            if (revision == lifecycle && expanded && !showingSections && activeSection == IslandSection.Calendar &&
                reloadCalendar is { } reload && Environment.TickCount64 >= nextCalendarCheck)
            {
                nextCalendarCheck = Environment.TickCount64 + 5000;
                await reload(false);
            }
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
        }
    }

    // The shell can stay busy after focus returns to a regular desktop window.
    private static bool IsFullscreen(IntPtr foreground) => WindowService.IsFullscreen(foreground, includeShellBusy: false);

    private void UpdateVisibility(bool fullscreen)
    {
        if (window is null || suppressed == fullscreen)
            return;
        suppressed = fullscreen;
        if (fullscreen)
        {
            input.Stop();
            activityPickerHovered = false;
            heldCompactTrack = null;
            activityPicker?.CloseMenu();
            EndKeyboardMode(restoreFocus: false);
            hoverStarted = lastHover = 0;
            SetExpanded(false);
            window.Hide();
            topBar?.Hide();
            return;
        }
        UpdateIslandClickThrough(window);
        Reposition();
        window.Show();
        input.Start();
        if (pinned)
            SetExpanded(true);
    }

    private async Task RefreshMediaAsync(int revision)
    {
        var snapshot = await mediaBridge.ReadAsync(media?.Session, media?.Artwork, media?.Title, media?.Artist);
        if (revision != lifecycle)
            return;
        if (media?.Session != snapshot?.Session || media?.Title != snapshot?.Title || media?.Artist != snapshot?.Artist)
        {
            mediaCommandFailed = false;
            heldCompactTrack = null;
        }
        media = snapshot;
        RenderMusic();
        UpdateStrip();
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
        SetPageContent(page, section switch
        {
            IslandSection.Music => MusicView(),
            IslandSection.Timer => TimerView(),
            IslandSection.Downloads => DownloadsView(),
            IslandSection.Calendar => CalendarView(),
            IslandSection.Notifications => NotificationView(),
            IslandSection.Camera => CameraView(),
            IslandSection.Agents => AgentsView(),
            _ => ControlsView()
        });
        FinishSection();
    }

    private void PrepareSection(IslandSection section)
    {
        if (section != IslandSection.Calendar)
            calendarReveal = null;
        if (activeSection == IslandSection.Camera)
            StopCamera();
        if (activeSection == IslandSection.Calendar && section != IslandSection.Calendar)
        {
            reloadCalendar = null;
            calendarAppointments = null;
            calendarEntries = null;
            calendarWeekStrip = null;
            calendarMonthGrid = null;
            calendarShowingMonth = false;
            calendarAgendaScroller = null;
        }
        activeSection = section;
        controlsMusic = null;
        awakeTile = null;
        timerTile = null;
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
        UpdateCalendarHeading();
        UpdateControlsBand();
        ResizeSection();
    }

    private void SetPageContent(ContentControl target, FrameworkElement content)
    {
        // Move focus before removing the element that currently owns it.
        if (keyboardMode && target.IsKeyboardFocusWithin)
            sectionsButton?.Focus();
        if (content != expandedMusic)
            expandedMusic = null;
        target.Content = content;
        if (pageScroller is not null)
            pageScroller.MaxHeight = PageViewportHeight;
        pageScroller?.ScrollToTop();
    }

    private StackPanel MusicView()
    {
        scrubTrack = null;
        var stack = new StackPanel { Width = 344, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8), RenderTransform = expandedTrackMotion.Translation };
        expandedMusic = stack;
        stack.IsVisibleChanged += (_, _) =>
        {
            if (!stack.IsVisible)
                expandedTrackMotion.Reset();
        };
        var header = new DockPanel { Height = 56 };
        artwork = new Image { Stretch = Stretch.UniformToFill };
        artworkFallback = Label("♫", 23, true);
        artworkFallback.HorizontalAlignment = HorizontalAlignment.Center;
        artworkFallback.VerticalAlignment = VerticalAlignment.Center;
        var coverLayers = new Grid();
        coverLayers.Children.Add(artworkFallback);
        coverLayers.Children.Add(artwork);
        coverLayers.Clip = new RectangleGeometry(new Rect(0, 0, 56, 56), 10.64, 10.64);
        var cover = new Border { Width = 56, Height = 56, Margin = new Thickness(0, 0, 14, 0),
            Background = Tint(31), CornerRadius = new CornerRadius(10.64), Child = coverLayers };
        DockPanel.SetDock(cover, Dock.Left);
        header.Children.Add(cover);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Height = 38 };
        mediaTitle = Label(Text("IslandNoMedia"), 14, true);
        artist = Label(string.Empty, 13);
        artist.Foreground = Tint(153);
        artist.Margin = new Thickness(0, 2, 0, 0);
        labels.Children.Add(mediaTitle);
        labels.Children.Add(artist);
        header.Children.Add(labels);
        stack.Children.Add(header);
        playbackProgress = new StackPanel { Margin = new Thickness(0, 14, 0, 8) };
        playbackBar = new Slider { Height = 14, Minimum = 0, SmallChange = 5, LargeChange = 15,
            Style = OverlayHost.ShellStyle("MusicTimelineSlider"), IsMoveToPointEnabled = true,
            Background = Tint(43), Foreground = Tint(207) };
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
        AutomationProperties.SetName(playbackBar, Text("IslandPlaybackProgress"));
        playbackBar.VerticalAlignment = VerticalAlignment.Center;
        playbackBar.Margin = new Thickness(8, 0, 8, 0);
        var time = new DockPanel { Height = 14 };
        totalPlayback = Label("", 10);
        totalPlayback.TextAlignment = TextAlignment.Right;
        Typography.SetNumeralAlignment(totalPlayback, FontNumeralAlignment.Tabular);
        totalPlayback.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(totalPlayback, Dock.Right);
        time.Children.Add(totalPlayback);
        elapsedPlayback = Label("", 10);
        Typography.SetNumeralAlignment(elapsedPlayback, FontNumeralAlignment.Tabular);
        elapsedPlayback.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(elapsedPlayback, Dock.Left);
        time.Children.Add(elapsedPlayback);
        time.Children.Add(playbackBar);
        playbackProgress.Children.Add(time);
        stack.Children.Add(playbackProgress);
        var controls = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = 5, Height = 44 };
        musicControls = controls;
        controls.Children.Add(new Border());
        mediaPrevious = Chip(Text("IslandPreviousTrack"), () => SendMedia("previous"));
        StyleTransport(mediaPrevious, "previous");
        controls.Children.Add(mediaPrevious);
        mediaToggle = Chip(Text("IslandPlay"), () => SendMedia("toggle"));
        StyleTransport(mediaToggle, "play");
        controls.Children.Add(mediaToggle);
        mediaNext = Chip(Text("IslandNextTrack"), () => SendMedia("next"));
        StyleTransport(mediaNext, "next");
        controls.Children.Add(mediaNext);
        controls.Children.Add(new Border());
        stack.Children.Add(controls);
        musicHint = Label(Text("IslandMusicHint"), 12);
        musicHint.TextAlignment = TextAlignment.Center;
        musicHint.TextWrapping = TextWrapping.Wrap;
        musicHint.Height = 44;
        musicHint.Margin = new Thickness(0, 14, 0, 0);
        stack.Children.Add(musicHint);
        RenderMusic();
        return stack;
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
        if (activeSection != IslandSection.Music || mediaTitle is null || artist is null || artwork is null || mediaToggle is null)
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
            FlowDirection.LeftToRight, typeface, 10, Brushes.White, VisualTreeHelper.GetDpi(elapsedPlayback).PixelsPerDip)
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

    private StackPanel TimerView()
    {
        var stack = new StackPanel { Width = 344, HorizontalAlignment = HorizontalAlignment.Center };
        selectedTimerMode = clock.Mode;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        timerModes = modes;
        timerModeButtons = Enum.GetValues<TimerMode>().Select(mode =>
        {
            var title = mode switch
            {
                TimerMode.Timer => Text("IslandTimer"),
                TimerMode.Stopwatch => Text("IslandStopwatch"),
                _ => "Pomodoro"
            };
            var button = Chip(title, () => { selectedTimerMode = mode; RenderTimer(); });
            button.Style = OverlayHost.ShellStyle("TimerModeButton");
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
            button.Padding = new Thickness(4, 0, 4, 0);
            button.Margin = new Thickness(0, 0, 14, 0);
            button.Height = 24;
            button.FontSize = 12;
            button.FontWeight = FontWeights.Medium;
            var underline = new Border { Height = 2, Background = new SolidColorBrush(Color.FromRgb(255, 159, 10)),
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 4, 0) };
            var label = new Grid();
            label.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            label.Children.Add(underline);
            button.Tag = underline;
            button.Content = label;
            modes.Children.Add(button);
            return button;
        }).ToArray();
        clockToggle = Chip(Text("IslandTimerStart"), () =>
        {
            if (!clock.Active || selectedTimerMode != clock.Mode)
            {
                var settings = readSettings();
                clock.Start(selectedTimerMode, settings.IslandTimerMinutes,
                    new PomodoroConfiguration(settings.IslandPomodoroFocusMinutes,
                        settings.IslandPomodoroShortBreakMinutes, settings.IslandPomodoroLongBreakMinutes,
                        settings.IslandPomodoroLongBreakInterval, settings.IslandPomodoroTotalSessions));
            }
            else
                clock.Reset();
            RenderTimer();
            UpdateStrip();
        });
        clockToggle.Style = OverlayHost.ShellStyle("TimerStartButton");
        clockToggle.Height = 28;
        clockToggle.FontSize = 12;
        clockToggle.Padding = new Thickness(10, 0, 10, 0);
        clockToggle.Margin = new Thickness(0);
        DockPanel.SetDock(clockToggle, Dock.Right);
        header.Children.Add(clockToggle);
        timerPhase = Label("", 13, true);
        timerPhase.VerticalAlignment = VerticalAlignment.Center;
        timerPhase.Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10));
        header.Children.Add(timerPhase);
        header.Children.Add(modes);
        stack.Children.Add(header);
        var reading = new DockPanel { Height = 82, Margin = new Thickness(0, 0, 0, 8) };
        clockText = Label(clock.Display, 26);
        Typography.SetNumeralAlignment(clockText, FontNumeralAlignment.Tabular);
        clockText.Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10));
        clockText.Margin = new Thickness(14, 0, 0, 0);
        clockText.MinWidth = 84;
        clockText.VerticalAlignment = VerticalAlignment.Center;
        clockText.TextAlignment = TextAlignment.Right;
        timerRunToggle = new Button { Width = 52, Height = 52, Margin = new Thickness(0, 0, 16, 0),
            VerticalAlignment = VerticalAlignment.Center, Style = OverlayHost.ShellStyle("TimerRoundButton") };
        timerRunToggle.Click += (_, _) => { clock.Toggle(); RenderTimer(); UpdateStrip(); };
        DockPanel.SetDock(timerRunToggle, Dock.Left);
        reading.Children.Add(timerRunToggle);
        timerClockBox = new Viewbox { Child = clockText, Width = 84, Height = 82,
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        DockPanel.SetDock(timerClockBox, Dock.Right);
        reading.Children.Add(timerClockBox);
        var scale = timerRuler = new IslandTimerRuler();
        AutomationProperties.SetName(scale, Text("IslandTimer"));
        AutomationProperties.SetHelpText(scale, Text("IslandTimerKeyboardHelp"));
        scale.ValueChanged += (_, _) =>
        {
            if (updatingTimerRuler || !CanEditTimerPreset)
                return;
            ChangeMinutes((int)scale.Value - TimerPreset);
        };
        reading.Children.Add(scale);
        stack.Children.Add(reading);
        refreshPomodoroOptions.Clear();
        var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Height = 28,
            Margin = new Thickness(0, 0, 0, 8) };
        pomodoroOptions = options;
        AddOption("IslandPomodoroShortBreak", 60, s => s.IslandPomodoroShortBreakMinutes,
            (s, value) => s with { IslandPomodoroShortBreakMinutes = value }, minutes: true);
        AddOption("IslandPomodoroLongBreak", 60, s => s.IslandPomodoroLongBreakMinutes,
            (s, value) => s with { IslandPomodoroLongBreakMinutes = value }, minutes: true);
        AddOption("IslandPomodoroInterval", 24, s => s.IslandPomodoroLongBreakInterval,
            (s, value) => s with { IslandPomodoroLongBreakInterval = value });
        AddOption("IslandPomodoroSessions", 24, s => s.IslandPomodoroTotalSessions,
            (s, value) => s with { IslandPomodoroTotalSessions = value });
        stack.Children.Add(options);
        RenderTimer();
        return stack;

        void AddOption(string resource, int maximum, Func<AppSettings, int> read, Func<AppSettings, int, AppSettings> update, bool minutes = false)
        {
            string title = Text(resource);
            var label = Label(title, 9.5);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var valueLabel = Label("", 12, true);
            valueLabel.Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10));
            var labels = new StackPanel();
            labels.Children.Add(label);
            labels.Children.Add(valueLabel);
            var button = new Button { Content = labels, Style = OverlayHost.ShellStyle("TimerModeButton"),
                Padding = new Thickness(4, 0, 4, 0), Height = 28, ToolTip = title };
            void Refresh()
            {
                string value = read(readSettings()).ToString(CultureInfo.CurrentCulture);
                valueLabel.Text = (minutes ? string.Format(Text("IslandTimerMinutes"), value) : value) + " ⌄";
                AutomationProperties.SetName(button, title + " " + valueLabel.Text);
            }
            refreshPomodoroOptions.Add(Refresh);
            button.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = button };
                for (int candidate = 1; candidate <= maximum; candidate++)
                {
                    int value = candidate;
                    var item = new MenuItem { Header = minutes ? string.Format(Text("IslandTimerMinutes"), value) : value.ToString(CultureInfo.CurrentCulture),
                        IsCheckable = true, IsChecked = read(readSettings()) == value };
                    item.Click += (_, _) => { save(update(readSettings(), value)); RenderTimer(); };
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };
            options.Children.Add(button);
        }
    }

    private void ChangeMinutes(int change)
    {
        if (!CanEditTimerPreset)
            return;
        var current = readSettings();
        var minutes = Math.Clamp(TimerPreset + change, 1, 180);
        if (minutes == TimerPreset)
            return;
        save(selectedTimerMode == TimerMode.Pomodoro
            ? current with { IslandPomodoroFocusMinutes = minutes }
            : current with { IslandTimerMinutes = minutes });
        RenderTimer();
    }

    private int TimerPreset => selectedTimerMode == TimerMode.Pomodoro
        ? readSettings().IslandPomodoroFocusMinutes : readSettings().IslandTimerMinutes;

    private bool CanEditTimerPreset => selectedTimerMode != TimerMode.Stopwatch && (!clock.Active || clock.Mode != selectedTimerMode);

    private void RenderTimer()
    {
        if (showingSections || activeSection != IslandSection.Timer || clockText is null || clockToggle is null)
            return;
        var mode = selectedTimerMode;
        var sameMode = clock.Active && mode == clock.Mode;
        if (timerModes is not null)
            timerModes.Visibility = sameMode ? Visibility.Collapsed : Visibility.Visible;
        if (timerPhase is not null)
        {
            timerPhase.Visibility = sameMode ? Visibility.Visible : Visibility.Collapsed;
            timerPhase.Text = clock.Completed ? Text("IslandPomodoroDone") : clock.Finished ? Text("IslandTimerFinished") :
                mode == TimerMode.Pomodoro ? Text(clock.IsBreak ? "IslandPomodoroBreak" : "IslandPomodoroFocus") :
                Text(mode == TimerMode.Stopwatch ? "IslandStopwatch" : "IslandTimer");
            if (sameMode && mode == TimerMode.Pomodoro)
                timerPhase.Text += "  " + clock.SessionNumber + "/" + clock.TotalSessions;
        }
        clockText.FontSize = sameMode ? 62 : 26;
        clockText.FontWeight = FontWeights.Thin;
        clockText.Margin = new Thickness(0);
        if (timerClockBox is not null)
            timerClockBox.Width = sameMode ? 276 : 84;
        if (pomodoroOptions is not null)
        {
            pomodoroOptions.Visibility = mode == TimerMode.Pomodoro && !sameMode ? Visibility.Visible : Visibility.Collapsed;
            foreach (var refresh in refreshPomodoroOptions)
                refresh();
        }
        var preset = TimerPreset;
        clockText.Text = sameMode ? clock.Display : mode == TimerMode.Stopwatch ? "00:00" :
            preset >= 60 ? $"{preset / 60}:{preset % 60:00}:00" : $"{preset:00}:00";
        clockToggle.Content = Text((sameMode, clock.Finished, mode, clock.IsBreak, clock.Running) switch
        {
            (false, _, _, _, _) => "IslandTimerStart",
            (_, true, TimerMode.Pomodoro, false, _) when clock.Completed => "IslandPomodoroDone",
            (_, true, TimerMode.Pomodoro, true, _) => "IslandTimerStartFocus",
            (_, true, TimerMode.Pomodoro, false, _) => "IslandTimerStartBreak",
            (_, true, _, _, _) => "IslandTimerRestart",
            (_, _, _, _, true) => "IslandPause",
            _ => "IslandTimerResume"
        });
        SetButtonLabel(clockToggle, clockToggle.Content?.ToString() ?? string.Empty);
        if (timerRunToggle is not null)
        {
            timerRunToggle.Visibility = sameMode && !clock.Completed ? Visibility.Visible : Visibility.Collapsed;
            var icon = MediaTransportIcon(clock.Running ? "pause" : "play");
            if (icon is System.Windows.Shapes.Path path)
                path.Fill = new SolidColorBrush(Color.FromRgb(255, 159, 10));
            timerRunToggle.Content = icon;
            SetButtonLabel(timerRunToggle, clockToggle.Content?.ToString() ?? string.Empty);
        }
        if (sameMode)
        {
            clockToggle.Content = "×";
            SetButtonLabel(clockToggle, Text("IslandTimerReset"));
        }
        if (timerModeButtons is not null)
            for (int index = 0; index < timerModeButtons.Length; index++)
            {
                var selected = index == (int)mode;
                timerModeButtons[index].Foreground = selected ? Brushes.White : Tint(128);
                if (timerModeButtons[index].Tag is Border underline)
                    underline.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetItemStatus(timerModeButtons[index], selected ? Text("IslandTimerModeSelected") : string.Empty);
            }
        if (timerRuler is not null)
        {
            timerRuler.Visibility = sameMode ? Visibility.Collapsed :
                mode == TimerMode.Stopwatch ? Visibility.Hidden : Visibility.Visible;
            timerRuler.IsEnabled = CanEditTimerPreset;
            updatingTimerRuler = true;
            try { timerRuler.Value = preset; }
            finally { updatingTimerRuler = false; }
        }
        ResizeSection();
    }

    private StackPanel DownloadsView()
    {
        var stack = new StackPanel();
        downloadRows = new StackPanel();
        stack.Children.Add(downloadRows);
        RenderDownloads();
        return stack;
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
        var menu = new ContextMenu { PlacementTarget = downloadsHeading };
        var choose = new MenuItem { Header = Text("IslandDownloadChooseFolder") };
        choose.Click += (_, _) => ChooseDownloadsFolder();
        menu.Items.Add(choose);
        var clear = new MenuItem { Header = Text("IslandDownloadClearFolder") };
        clear.Click += (_, _) => SetDownloadsFolder(string.Empty);
        menu.Items.Add(clear);
        menu.Opened += (_, _) => downloadsMenuOpen = true;
        menu.Closed += (_, _) => { downloadsMenuOpen = false; lastHover = Environment.TickCount64; };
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
            lastHover = Environment.TickCount64;
            UpdateStrip();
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
        downloadEventScan?.Stop();
        downloadsFolder = desired;
        downloadsFolderGeneration++;
        downloadsFolderUnavailable = false;
        recentDownloads = null;
        Interlocked.Exchange(ref downloadCompleted, 0);
        announcedDownload = 0;
        MarkDownloadsDirty();
        UpdateDownloadsHeading();
        if (!showingSections && activeSection == IslandSection.Downloads)
            RenderDownloads();
    }

    private IslandEmptyView DownloadsEmptyView(string message, bool warning = false, bool setup = false) =>
        new(warning ? DownloadsWarningIcon() : DownloadStatusIcon(true), message, PageBudget, setup, warning);

    private static Image DownloadsWarningIcon()
    {
        var drawing = new DrawingGroup();
        var pen = new Pen(Brushes.White, 1.15) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 8,1 L 15,14 L 1,14 Z M 8,5 L 8,9")));
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(new Point(8, 11.5), 0.65, 0.65)));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), IsHitTestVisible = false };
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
                watcher.Created += (_, _) => Schedule();
                watcher.Deleted += (_, _) => Schedule();
                watcher.Changed += (_, _) => Schedule();
                watcher.Renamed += (_, renamed) =>
                {
                    if (IslandDownloads.IsCompletionRename(renamed.OldFullPath, renamed.FullPath) && File.Exists(renamed.FullPath))
                        _ = dispatcher.InvokeAsync(() =>
                        {
                            if (downloadsWatcher == watcher)
                                Interlocked.Exchange(ref downloadCompleted, Environment.TickCount64);
                        });
                    Schedule();
                };
                watcher.Error += (_, _) => _ = dispatcher.InvokeAsync(() =>
                {
                    if (downloadsWatcher != watcher)
                        return;
                    downloadsWatcher = null;
                    watcher.Dispose();
                    MarkDownloadsDirty();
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

    private void ScheduleDownloadEventScan()
    {
        if (downloadEventScan is null)
        {
            downloadEventScan = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            downloadEventScan.Tick += OnDownloadEventScan;
        }
        downloadEventScan.Start();
    }

    private async void OnDownloadEventScan(object? sender, EventArgs args)
    {
        if (sender is not DispatcherTimer timer || timer != downloadEventScan)
            return;
        if (downloadsBusy) return;
        timer.Stop();
        if (window is null || Interlocked.Exchange(ref downloadsDirty, 0) == 0)
            return;
        try { await RefreshDownloadsAsync(lifecycle); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    private async Task RefreshDownloadsAsync(int revision)
    {
        downloadsBusy = true;
        lastDownloadScan = Environment.TickCount64;
        try
        {
            SyncDownloadsFolder();
            var folder = downloadsFolder;
            var generation = downloadsFolderGeneration;
            var scan = await Task.Run(() => IslandDownloads.Scan(folder));
            if (revision != lifecycle || generation != downloadsFolderGeneration)
                return;
            var previous = recentDownloads;
            bool folderStateChanged = downloadsFolderUnavailable != scan.FolderUnavailable;
            var visibleRowsChanged = folderStateChanged || !IslandDownloads.SameVisibleRows(previous, scan.Items);
            downloadsFolderUnavailable = scan.FolderUnavailable;
            recentDownloads = scan.Items;
            if (downloadsFolderUnavailable)
            {
                downloadsWatcher?.Dispose();
                downloadsWatcher = null;
            }
            if (visibleRowsChanged)
                UpdateDownloadsHeading();
            if (visibleRowsChanged && !showingSections && activeSection == IslandSection.Downloads)
                RenderDownloads(reuseCards: !folderStateChanged);
            if (downloadsWatcher is null)
                StartDownloadsWatcher();
            UpdateStrip();
        }
        finally { downloadsBusy = false; }
    }

    private sealed record DownloadCard(Border Surface, DockPanel Actions, DownloadProgressRow? Progress, string DisplayName);
    private sealed record DownloadProgressRow(IslandProgressSpinner Spinner, TextBlock Size, TextBlock Activity)
    {
        internal void Update(IslandDownload file)
        {
            Spinner.Visibility = file.Active ? Visibility.Visible : Visibility.Collapsed;
            Size.Text = file.ReceivedBytes is > 0
                ? IslandDownloads.FormatBytes(file.ReceivedBytes.Value) : Text("IslandDownloadTotalUnknown");
            Activity.Text = file.Active ? Text("IslandDownloading") : string.Empty;
        }
    }

    private void RenderDownloads(bool reuseCards = false)
    {
        if (downloadRows is null)
            return;
        var focusedFile = downloadRows.IsKeyboardFocusWithin && Keyboard.FocusedElement is Button focused
            ? focused.Tag as string : null;
        if (!reuseCards || downloadCards.Count == 0 || downloadsFolder.Length == 0 ||
            downloadsFolderUnavailable || recentDownloads is null or { Count: 0 })
        {
            downloadRows.Children.Clear();
            downloadCards.Clear();
        }
        if (downloadsFolder.Length == 0 || downloadsFolderUnavailable)
        {
            var setup = DownloadsEmptyView(Text(downloadsFolderUnavailable ? "IslandDownloadFolderUnavailable" : "IslandDownloadChooseHint"), downloadsFolderUnavailable, setup: true);
            var choose = Chip(Text("IslandDownloadChooseFolder"), ChooseDownloadsFolder);
            choose.Style = OverlayHost.ShellStyle("IslandPillButton");
            choose.FontSize = 12;
            choose.FontWeight = FontWeights.SemiBold;
            choose.Height = 28;
            choose.Padding = new Thickness(14, 0, 14, 0);
            choose.Margin = new Thickness(0);
            choose.HorizontalAlignment = HorizontalAlignment.Center;
            var actions = new StackPanel { Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center };
            actions.Children.Add(choose);
            if (downloadsFolderUnavailable)
            {
                var clear = Chip(Text("IslandDownloadClearFolder"), () => SetDownloadsFolder(string.Empty));
                clear.Style = OverlayHost.ShellStyle("IslandPillButton");
                clear.Background = Brushes.Transparent;
                clear.Foreground = Tint(179);
                clear.FontSize = 12;
                clear.FontWeight = FontWeights.Medium;
                clear.Height = 28;
                clear.Padding = new Thickness(10, 0, 10, 0);
                clear.Margin = new Thickness(8, 0, 0, 0);
                actions.Children.Add(clear);
            }
            setup.Actions = actions;
            downloadRows.Children.Add(setup);
            if (focusedFile is not null)
                choose.Focus();
            return;
        }
        if (recentDownloads is null or { Count: 0 })
        {
            downloadRows.Children.Add(DownloadsEmptyView(Text(recentDownloads is null ? "IslandDownloadChecking" : "IslandDownloadEmpty")));
            if (focusedFile is not null)
                sectionsButton?.Focus();
            return;
        }
        var desired = recentDownloads.ToDictionary(file => file.Name, StringComparer.Ordinal);
        foreach (var (name, card) in downloadCards.ToArray())
        {
            if (desired.TryGetValue(name, out var file) && file.InProgress == (card.Progress is not null) &&
                file.DisplayName == card.DisplayName)
                continue;
            downloadRows.Children.Remove(card.Surface);
            downloadCards.Remove(name);
        }
        Button? replacement = null;
        for (int index = 0; index < recentDownloads.Count; index++)
        {
            var file = recentDownloads[index];
            if (!downloadCards.TryGetValue(file.Name, out var card))
                downloadCards[file.Name] = card = BuildDownloadCard(file);
            card.Progress?.Update(file);
            card.Surface.Margin = new Thickness(0, 0, 0, index + 1 < recentDownloads.Count ? 8 : 0);
            if (downloadRows.Children.IndexOf(card.Surface) != index)
            {
                downloadRows.Children.Remove(card.Surface);
                downloadRows.Children.Insert(index, card.Surface);
            }
            if (focusedFile is not null && replacement is null)
                replacement = card.Actions.Children.OfType<Button>().FirstOrDefault(button =>
                    string.Equals(focusedFile, button.Tag as string, StringComparison.Ordinal));
        }
        if (focusedFile is not null && replacement?.IsKeyboardFocused != true)
            (replacement ?? sectionsButton)?.Focus();
    }

    private DownloadCard BuildDownloadCard(IslandDownload file)
    {
        string folder = downloadsFolder;
        int generation = downloadsFolderGeneration;
        string path = Path.Combine(folder, file.Name);
        DownloadProgressRow? progress = null;
        var row = new DockPanel { MinHeight = 28 };
        var icon = DownloadStatusIcon(file.InProgress);
        if (!file.InProgress)
        {
            if (shelf?.Invoke() is not null)
            {
                var add = DownloadRowAction(DownloadShelfIcon(), () =>
                {
                    try { if (downloadsFolderGeneration == generation) shelf?.Invoke()?.AddFiles([path]); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    { SettingsStore.Log(error); }
                });
                add.Tag = "shelf:" + file.Name;
                SetButtonLabel(add, string.Format(Text("IslandDownloadAddToShelf"), file.DisplayName));
                DockPanel.SetDock(add, Dock.Right);
                row.Children.Add(add);
            }
            var reveal = DownloadRowAction("\uE838", () =>
            {
                if (downloadsFolderGeneration == generation && !IslandDownloads.TryReveal(path))
                    Open(folder);
            });
            reveal.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            reveal.Tag = "reveal:" + file.Name;
            SetButtonLabel(reveal, Text("IslandDownloadReveal"));
            AutomationProperties.SetName(reveal, string.Format(Text("IslandDownloadRevealName"), file.Name));
            DockPanel.SetDock(reveal, Dock.Right);
            row.Children.Add(reveal);
        }
        var filename = new MiddleEllipsisText(file.DisplayName) { FontSize = 12, FontWeight = FontWeights.Medium,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var fileLabel = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        fileLabel.Children.Add(icon);
        fileLabel.Children.Add(filename);
        if (file.InProgress)
            row.Children.Add(fileLabel);
        else
        {
            var open = new Button { Content = fileLabel, MinHeight = 28, Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Style = OverlayHost.ShellStyle("IslandDownloadFileButton"),
                Tag = "open:" + file.Name, ToolTip = file.Name };
            AutomationProperties.SetName(open, string.Format(Text("IslandDownloadOpenName"), file.Name));
            open.Click += (_, _) =>
            {
                if (downloadsFolderGeneration != generation) return;
                if (File.Exists(path))
                    Open(path);
                else
                    Open(folder);
            };
            row.Children.Add(open);
        }
        var card = new StackPanel();
        card.Children.Add(row);
        if (file.InProgress)
        {
            var spinner = new IslandProgressSpinner { HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 6, 0, 0) };
            card.Children.Add(spinner);
            var status = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var size = Label(string.Empty, 10);
            size.Foreground = Tint(153);
            DockPanel.SetDock(size, Dock.Right);
            status.Children.Add(size);
            var activity = Label(string.Empty, 10);
            activity.Foreground = Tint(153);
            status.Children.Add(activity);
            card.Children.Add(status);
            progress = new DownloadProgressRow(spinner, size, activity);
        }
        else
        {
            var status = Label(Text("IslandDownloadSaved"), 11);
            status.Margin = new Thickness(0, 6, 0, 0);
            status.Foreground = Tint(153);
            card.Children.Add(status);
        }
        return new DownloadCard(new Border { Child = card, ToolTip = file.Name,
            Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(12) },
            row, progress, file.DisplayName);
    }

    private static Button DownloadRowAction(object icon, Action action)
    {
        var button = new Button { Content = icon, Style = OverlayHost.ShellStyle("IslandIconButton"),
            Margin = new Thickness(8, 0, 0, 0) };
        button.Click += (_, _) => action();
        return button;
    }

    private static Image DownloadStatusIcon(bool active, bool filled = false)
    {
        var color = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(48, 209, 88));
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(active && !filled ? null : color,
            active && !filled ? new Pen(color, 1.3) : null,
            new EllipseGeometry(new Point(8, 8), 7, 7)));
        var path = Geometry.Parse(active ? "M 8,3 L 8,12 M 4,8 L 8,12 12,8" : "M 4,8 L 7,11 12,5");
        drawing.Children.Add(new GeometryDrawing(null, new Pen(active && !filled ? color : Brushes.Black, 1.5)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, path));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 16, Height = 16,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), IsHitTestVisible = false };
    }

    private static Image DownloadShelfIcon()
    {
        var drawing = new GeometryDrawing(null, new Pen(Brushes.White, 1.2)
            { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            Geometry.Parse("M 2,10 L 5,10 6,12 10,12 11,10 14,10 14,14 2,14 Z M 8,1 L 8,8 M 5,5 L 8,8 11,5"));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = 12, Height = 12, Opacity = .55, IsHitTestVisible = false };
    }

    private StackPanel CalendarView()
    {
        reloadCalendar = null;
        calendarAppointments = null;
        calendarEntries = null;
        calendarWeekStrip = null;
        calendarMonthGrid = null;
        calendarShowingMonth = false;
        calendarAgendaScroller = null;
        displayedCalendarFile = readSettings().IslandCalendarFile;
        if (!calendarBrowsing)
            calendarFocus = DateTime.Today;
        nextCalendarCheck = Environment.TickCount64 + 5000;
        var stack = new StackPanel();
        if (displayedCalendarFile is { } path)
        {
            var entries = new StackPanel();
            calendarEntries = entries;
            calendarWeekStrip = new IslandCalendarWeekStrip(SelectCalendarDay);
            calendarWeekStrip.Update(calendarFocus, calendarSelectedDay, DateTime.Now, []);
            stack.Children.Add(calendarWeekStrip);
            calendarAgendaScroller = new ScrollViewer { Content = entries, Height = CalendarAgendaBudget,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0),
                Style = OverlayHost.ShellStyle("IslandScrollViewer") };
            stack.Children.Add(calendarAgendaScroller);
            calendarMonthGrid = new IslandCalendarMonthGrid(SelectCalendarMonthDay) { Visibility = Visibility.Collapsed };
            calendarMonthGrid.Update(calendarFocus, calendarSelectedDay, DateTime.Now, [], PageBudget);
            stack.Children.Add(calendarMonthGrid);
            ((DateTime Day, DateTime LastWrite, long Length) Stamp, DateTime Focus, DateTime? Selected)? lastRead = null;
            bool reading = false;
            bool pending = false;
            reloadCalendar = Reload;
            _ = Reload(true);

            async Task Reload(bool manual)
            {
                if (reading)
                {
                    pending |= manual;
                    return;
                }
                reading = true;
                try
                {
                    do
                    {
                        pending = false;
                        if (!calendarBrowsing)
                            calendarFocus = DateTime.Today;
                        var focus = calendarFocus.Date;
                        var selection = calendarSelectedDay;
                        var stamp = await Task.Run(() => IslandCalendar.Stamp(path));
                        if (reloadCalendar != Reload || (!manual && lastRead == (stamp, focus, selection)))
                            return;
                        UpdateCalendarHeading();
                        if (manual)
                        {
                            entries.Children.Clear();
                            var spinner = new IslandProgressSpinner { HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center };
                            AutomationProperties.SetName(spinner, Text("IslandCalendarLoading"));
                            entries.Children.Add(new Border { Height = 72, Child = spinner });
                        }
                        bool Current() => reloadCalendar == Reload && calendarFocus.Date == focus && calendarSelectedDay == selection;
                        lastRead = await ShowAppointments(path, entries, focus, Current) ? (stamp, focus, selection) : null;
                        pending |= calendarFocus.Date != focus || calendarSelectedDay != selection;
                        manual = true;
                    } while (pending && reloadCalendar == Reload);
                }
                finally { reading = false; }
            }
        }
        else
        {
            var empty = new IslandEmptyView(CalendarIcon(), Text("IslandCalendarHint"), PageBudget, setup: true);
            var choose = Chip(Text("IslandCalendarChoose"), ChooseCalendar);
            choose.Style = OverlayHost.ShellStyle("IslandPillButton");
            choose.FontSize = 12;
            choose.Height = 28;
            choose.Padding = new Thickness(14, 0, 14, 0);
            choose.Margin = new Thickness(0);
            empty.Actions = choose;
            stack.Children.Add(empty);
        }
        return stack;
    }

    private void UpdateCalendarHeading()
    {
        bool visible = !showingSections && activeSection == IslandSection.Calendar && displayedCalendarFile is not null;
        if (calendarNavigation is not null)
            calendarNavigation.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (calendarHeading is not null)
        {
            calendarHeading.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            calendarHeading.MaxWidth = Math.Max(1, HeaderLeadingRoom - 34);
            UpdateCalendarMonthLabel();
            calendarHeading.Background = calendarShowingMonth ? new SolidColorBrush(Color.FromArgb(31, 255, 255, 255)) : Brushes.Transparent;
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
            13, Brushes.White, VisualTreeHelper.GetDpi(calendarHeading).PixelsPerDip);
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
            calendarAppointments = null;
            calendarBrowsing = true;
            calendarWeekStrip?.Update(calendarFocus, calendarSelectedDay, DateTime.Now, []);
            UpdateCalendarSurface();
            UpdateCalendarHeading();
            if (reloadCalendar is { } reload)
                await reload(true);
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
        calendarWeekStrip?.Update(calendarFocus, calendarSelectedDay, DateTime.Now, calendarAppointments ?? []);
        if (calendarAppointments is { } items && calendarEntries is { } entries)
            RenderAppointments(items, entries, DateTime.Now);
        if (reloadCalendar is { } reload)
            await reload(true);
    }

    private ContextMenu BuildCalendarMenu()
    {
        var menu = new ContextMenu { PlacementTarget = calendarHeading };
        var choose = new MenuItem { Header = Text("IslandCalendarChoose") };
        choose.Click += (_, _) => ChooseCalendar();
        menu.Items.Add(choose);
        var remove = new MenuItem { Header = Text("IslandCalendarRemove") };
        remove.Click += (_, _) => save(readSettings() with { IslandCalendarFile = null });
        menu.Items.Add(remove);
        var refresh = new MenuItem { Header = Text("IslandCalendarRefresh") };
        refresh.Click += async (_, _) => { if (reloadCalendar is { } reload) await reload(true); };
        menu.Items.Add(refresh);
        menu.Opened += (_, _) => islandMenuOpen = true;
        menu.Closed += (_, _) => { islandMenuOpen = false; lastHover = Environment.TickCount64; };
        return menu;
    }

    private void SetCalendarMonth(bool showing)
    {
        if (calendarMonthGrid is null)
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
            calendarWeekStrip?.Children.OfType<Button>().FirstOrDefault(button => button.Tag is DateTime date && date.Date == day.Date)?.Focus();
    }

    private void UpdateCalendarSurface()
    {
        if (calendarWeekStrip is not null)
            calendarWeekStrip.Visibility = calendarShowingMonth ? Visibility.Collapsed : Visibility.Visible;
        if (calendarAgendaScroller is not null)
            calendarAgendaScroller.Visibility = calendarShowingMonth ? Visibility.Collapsed : Visibility.Visible;
        if (calendarMonthGrid is not null)
        {
            calendarMonthGrid.Visibility = calendarShowingMonth ? Visibility.Visible : Visibility.Collapsed;
            calendarMonthGrid.Update(calendarFocus, calendarSelectedDay, DateTime.Now, calendarAppointments ?? [], PageBudget);
        }
    }

    private static Image CalendarIcon()
    {
        var drawing = new DrawingGroup();
        var pen = new Pen(Brushes.White, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(1, 3, 14, 12), 2, 2)));
        drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 1,6 L 15,6 M 5,1 L 5,4 M 11,1 L 11,4")));
        foreach (var point in new[] { new Point(5, 9), new Point(8, 9), new Point(11, 9), new Point(5, 12), new Point(8, 12) })
            drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(point, .65, .65)));
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), IsHitTestVisible = false };
    }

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
            lastHover = Environment.TickCount64;
            UpdateStrip();
        }
    }

    private async Task<bool> ShowAppointments(string file, StackPanel entries, DateTime focus, Func<bool> current)
    {
        try
        {
            var first = IslandCalendar.WeekStart(new DateTime(focus.Year, focus.Month, 1));
            var last = first.AddDays(42);
            if (focus.Year == DateTime.Today.Year && focus.Month == DateTime.Today.Month && DateTime.Today.AddDays(7) > last)
                last = DateTime.Today.AddDays(7);
            var items = await Task.Run(() => IslandCalendar.ReadRange(file, first, (last - first).Days));
            if (!current())
                return false;
            calendarAppointments = items;
            RenderAppointments(items, entries, DateTime.Now);
            return true;
        }
        catch (Exception error)
        {
            if (!current())
                return false;
            calendarAppointments = null;
            const int sharingViolation = unchecked((int)0x80070020);
            const int lockViolation = unchecked((int)0x80070021);
            var retry = error is IOException && error.HResult is sharingViolation or lockViolation;
            if (!retry)
                SettingsStore.Log(error);
            entries.Children.Clear();
            var message = Label(Text(error switch
            {
                FileNotFoundException or DirectoryNotFoundException => "IslandCalendarMissing",
                UnauthorizedAccessException => "IslandCalendarDenied",
                IslandCalendarTooLargeException => "IslandCalendarTooLarge",
                _ when retry => "IslandCalendarBusy",
                _ => "IslandCalendarError"
            }), 12);
            message.TextWrapping = TextWrapping.Wrap;
            entries.Children.Add(message);
            return !retry;
        }
    }

    private void RenderAppointments(IReadOnlyList<IslandAppointment> items, StackPanel entries, DateTime now)
    {
        var focused = entries.IsKeyboardFocusWithin && Keyboard.FocusedElement is IslandCalendarCard cardWithFocus
            ? cardWithFocus.Tag as IslandAppointment : null;
        IslandCalendarCard? replacement = null;
        if (focused is not null)
            sectionsButton?.Focus();
        entries.Children.Clear();
        calendarRenderMinute = now.Ticks / TimeSpan.TicksPerMinute;
        calendarWeekStrip?.Update(calendarFocus, calendarSelectedDay, now, items);
        calendarMonthGrid?.Update(calendarFocus, calendarSelectedDay, now, items, PageBudget);
        var next = items.FirstOrDefault(item => !item.AllDay && (item.End ?? item.Start) > now);
        var settings = readSettings();
        var days = calendarSelectedDay is { } selection ? new[] { selection.Date } :
            Enumerable.Range(0, 7).Select(offset => now.Date.AddDays(offset)).ToArray();
        var groups = days.Select(day => new { Day = day, Events = items.Where(item => item.OccursOn(day) &&
            (calendarSelectedDay is not null || (item.End ?? item.Start) > now))
            .OrderByDescending(item => item.AllDay).ThenBy(item => item.Start).ToArray() })
            .Where(group => group.Events.Length > 0).ToArray();
        for (int index = 0; index < groups.Length; index++)
        {
            var group = groups[index];
            var day = new StackPanel { Margin = new Thickness(0, 0, 0, index < groups.Length - 1 ? 14 : 2) };
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 7) };
            var weekday = Label(group.Day.Date == now.Date ? Text("IslandCalendarToday") : group.Day.ToString("ddd", CultureInfo.CurrentUICulture), 11);
            weekday.FontWeight = FontWeights.Medium;
            weekday.Foreground = group.Day.Date == now.Date ? Brushes.White : new SolidColorBrush(Color.FromArgb(128, 255, 255, 255));
            heading.Children.Add(weekday);
            var date = Label(group.Day.ToString(CultureInfo.CurrentUICulture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM"), CultureInfo.CurrentUICulture), 11);
            date.FontWeight = FontWeights.Medium;
            date.Foreground = new SolidColorBrush(Color.FromArgb(128, 255, 255, 255));
            date.Margin = new Thickness(5, 0, 0, 0);
            heading.Children.Add(date);
            if (calendarSelectedDay is null)
                day.Children.Add(heading);
            int count = 0;
            foreach (var original in group.Events)
            {
                var item = original with { DisplayDay = group.Day };
                bool? countdown = !settings.IslandCalendarCountdown && !item.AllDay && item.Start > now && item.CountdownKey.Length > 0
                    ? settings.IslandCalendarCountdownChoices.ContainsKey(item.CountdownKey) : null;
                var card = new IslandCalendarCard(item, now, ReferenceEquals(original, next), () =>
                {
                    if (displayedCalendarFile is { } file)
                        Open(file);
                }, countdown, chosen => ChooseCalendarCountdown(item, chosen), open =>
                {
                    islandMenuOpen = open;
                    if (!open) lastHover = Environment.TickCount64;
                }) { Margin = new Thickness(0, count++ > 0 ? 7 : 0, 0, 0), Tag = item };
                if (item == focused)
                    replacement = card;
                if (calendarReveal is { } reveal && (reveal.CountdownKey.Length > 0 ? original.CountdownKey == reveal.CountdownKey :
                    original.Start == reveal.Start && original.End == reveal.End && original.Title == reveal.Title && original.CalendarName == reveal.CalendarName))
                {
                    calendarReveal = null;
                    card.Dispatcher.BeginInvoke(() => { if (calendarEntries == entries && card.IsVisible) card.BringIntoView(); },
                        DispatcherPriority.Loaded);
                }
                day.Children.Add(card);
            }
            entries.Children.Add(day);
        }
        if (groups.Length == 0)
            entries.Children.Add(new IslandEmptyView(CalendarIcon(), Text("IslandCalendarEmpty"), CalendarAgendaBudget));
        replacement?.Focus();
    }

    private StackPanel NotificationView()
    {
        var stack = new StackPanel();
        if (!IslandNotifications.SupportsAccess())
        {
            stack.Children.Add(Label(Text("IslandNotificationPackageRequired"), 12));
            return stack;
        }

        notificationRows = new StackPanel();
        notificationStatusKey = null;
        notificationRefresh = 0;
        var rows = notificationRows;
        var allow = Chip(Text("IslandNotificationAllow"), () => _ = UpdateNotifications(request: true));
        stack.Children.Add(allow);
        stack.Children.Add(rows);
        _ = UpdateNotifications(request: false);
        return stack;
    }

    private async Task UpdateNotifications(bool request)
    {
        if (notificationsBusy)
            return;
        var revision = lifecycle;
        notificationsBusy = true;
        try
        {
            var (access, items) = await IslandNotifications.ReadAsync(request);
            if (revision != lifecycle)
                return;
            if (activeSection != IslandSection.Notifications || showingSections || notificationRows is not { } rows)
                return;
            if (items.Length == 0)
            {
                var message = access switch
                {
                    UserNotificationListenerAccessStatus.Allowed => "IslandNotificationEmpty",
                    UserNotificationListenerAccessStatus.Denied => "IslandNotificationDenied",
                    _ => "IslandNotificationPrompt"
                };
                ShowNotificationStatus(rows, message, access == UserNotificationListenerAccessStatus.Denied);
                return;
            }
            notificationStatusKey = null;
            rows.Children.Clear();
            foreach (var item in items)
            {
                var text = string.IsNullOrWhiteSpace(item.Title) ? item.App : item.App + " · " + item.Title;
                rows.Children.Add(Label(text, 12));
            }
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            if (revision == lifecycle && activeSection == IslandSection.Notifications && !showingSections && notificationRows is { } current)
                ShowNotificationStatus(current, "IslandNotificationUnavailable");
        }
        finally
        {
            if (revision == lifecycle)
                notificationsBusy = false;
        }
    }

    private void ShowNotificationStatus(StackPanel rows, string key, bool linkToPrivacySettings = false)
    {
        if (notificationStatusKey == key)
            return;
        notificationStatusKey = key;
        rows.Children.Clear();
        rows.Children.Add(Label(Text(key), 12));
        if (linkToPrivacySettings)
            rows.Children.Add(Chip(Text("OpenSettings"), () => Open("ms-settings:privacy-notifications")));
    }

    private StackPanel CameraView()
    {
        var stack = new StackPanel();
        var preview = new Image { Width = 214, Height = 120, Stretch = Stretch.Uniform,
            RenderTransformOrigin = new System.Windows.Point(.5, .5), RenderTransform = new ScaleTransform(-1, 1) };
        var status = Label(Text("IslandCameraOff"), 12);
        status.TextWrapping = TextWrapping.Wrap;
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        var devices = new ComboBox { DisplayMemberPath = nameof(IslandCameraDevice.Name), MinWidth = 140, MaxWidth = 210 };
        AutomationProperties.SetName(devices, Text("IslandCameraDevice"));
        devices.Items.Add(new IslandCameraDevice(Text("IslandCameraDefault"), null));
        devices.SelectedIndex = 0;
        var privacy = Chip(Text("IslandCameraPrivacy"), () => Open("ms-settings:privacy-webcam"));
        privacy.Visibility = Visibility.Collapsed;
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var toggle = Chip(Text("IslandCameraStart"));
        var refresh = Chip(Text("IslandCalendarRefresh"));
        bool scanning = false;
        toggle.IsEnabled = false;
        refresh.Click += async (_, _) => await PopulateDevices();
        devices.SelectionChanged += (_, _) =>
        {
            if (!scanning && devices.SelectedItem is IslandCameraDevice selected)
            {
                save(readSettings() with { IslandCameraDevice = selected.Id });
                status.Text = Text("IslandCameraOff");
            }
        };
        toggle.Click += async (_, _) =>
        {
            if (camera is not null)
            {
                ClosePreview(Text("IslandCameraOff"));
                return;
            }

            var next = new IslandCamera();
            camera = next;
            cameraImage = preview;
            devices.IsEnabled = false;
            refresh.IsEnabled = false;
            privacy.Visibility = Visibility.Collapsed;
            toggle.Content = Text("IslandCameraStop");
            status.Text = Text("IslandCameraOpening");
            next.Failed += code => _ = stack.Dispatcher.InvokeAsync(() =>
            {
                if (camera != next)
                    return;
                ReportFailure(new COMException("Windows reported a camera capture failure.", code));
            });
            try
            {
                await next.StartAsync((devices.SelectedItem as IslandCameraDevice)?.Id);
                if (camera != next)
                    return;
                var lastFrame = Environment.TickCount64;
                cameraFrames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                cameraFrames.Tick += (_, _) =>
                {
                    try
                    {
                        if (next.LatestFrame() is { } frame)
                        {
                            preview.Source = frame;
                            status.Text = string.Empty;
                            lastFrame = Environment.TickCount64;
                        }
                        else if (Environment.TickCount64 - lastFrame >= 8000)
                            ClosePreview(Text("IslandCameraNoFrames"));
                    }
                    catch (Exception error)
                    {
                        ReportFailure(error);
                    }
                };
                cameraFrames.Start();
            }
            catch (Exception error)
            {
                if (camera != next)
                    return;
                ReportFailure(error);
            }
        };
        controls.Children.Add(devices);
        controls.Children.Add(toggle);
        controls.Children.Add(refresh);
        stack.Children.Add(controls);
        stack.Children.Add(status);
        stack.Children.Add(privacy);
        stack.Children.Add(preview);
        _ = PopulateDevices();
        return stack;

        void ReportFailure(Exception error)
        {
            const int AccessDenied = unchecked((int)0x80070005);
            SettingsStore.Log(error);
            var denied = error is UnauthorizedAccessException || error.HResult == AccessDenied;
            ClosePreview(Text(denied ? "IslandCameraDenied" : "IslandCameraUnavailable"));
            privacy.Visibility = denied ? Visibility.Visible : Visibility.Collapsed;
        }

        void ClosePreview(string message)
        {
            StopCamera();
            preview.Source = null;
            devices.IsEnabled = true;
            refresh.IsEnabled = true;
            toggle.Content = Text("IslandCameraStart");
            status.Text = message;
        }

        async Task PopulateDevices()
        {
            if (scanning || camera is not null)
                return;
            scanning = true;
            refresh.IsEnabled = false;
            devices.IsEnabled = false;
            toggle.IsEnabled = false;
            bool canStart = false;
            try
            {
                var available = await IslandCamera.DevicesAsync();
                while (devices.Items.Count > 1)
                    devices.Items.RemoveAt(devices.Items.Count - 1);
                devices.SelectedIndex = 0;
                if (available.Length == 0)
                {
                    status.Text = Text("IslandCameraNoDevices");
                    return;
                }
                canStart = true;
                status.Text = Text("IslandCameraOff");
                foreach (var device in available)
                    devices.Items.Add(device);
                if (readSettings().IslandCameraDevice is { Length: > 0 } saved)
                {
                    var preferred = available.FirstOrDefault(device => string.Equals(device.Id, saved, StringComparison.OrdinalIgnoreCase));
                    if (preferred is not null)
                        devices.SelectedItem = preferred;
                    else
                        status.Text = Text("IslandCameraPreferredMissing");
                }
            }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                status.Text = Text("IslandCameraUnavailable");
                canStart = true;
            }
            finally
            {
                scanning = false;
                refresh.IsEnabled = true;
                devices.IsEnabled = canStart;
                toggle.IsEnabled = canStart;
            }
        }
    }

    private void StopCamera()
    {
        cameraFrames?.Stop();
        cameraFrames = null;
        if (cameraImage is not null)
            cameraImage.Source = null;
        cameraImage = null;
        var stop = camera;
        camera = null;
        try { stop?.Dispose(); }
        catch (Exception error) { SettingsStore.Log(error); }
    }

    private StackPanel AgentsView()
    {
        var stack = new StackPanel();
        agentRows = new StackPanel();
        agentActivityEnabled = AgentActivityOptions;
        agentRows.Children.Add(Label(Text("IslandAgentsChecking"), 12));
        stack.Children.Add(Chip(Text("IslandCalendarRefresh"), () => _ = ShowRunningAgents()));
        stack.Children.Add(agentRows);
        if (!agentsBusy)
            _ = ShowRunningAgents();
        else
            lastAgentRefresh = 0;
        return stack;
    }

    private async Task ShowRunningAgents()
    {
        if (agentsBusy || agentRows is not { } list)
            return;
        agentsBusy = true;
        lastAgentRefresh = Environment.TickCount64;
        var includeActivity = agentActivityEnabled;
        try
        {
            var current = await IslandAgents.ReadAsync(includeActivity.Codex, includeActivity.Claude, includeActivity.Copilot, includeActivity.OpenCode);
            if (agentRows != list || includeActivity != AgentActivityOptions)
                return;
            list.Children.Clear();
            foreach (var agent in current)
            {
                list.Children.Add(Label(agent.Running ? string.Format(Text("IslandAgentRunning"), agent.Name) : agent.Name, 12, true));
                if (agent.LastSessionUpdate is { } last)
                    list.Children.Add(Label(string.Format(Text("IslandAgentUpdated"), last.ToLocalTime()), 11));
            }
            if (current.Count == 0)
                list.Children.Add(Label(Text(includeActivity is (false, false, false, false) ? "IslandAgentsEmpty" : "IslandAgentsNoActivity"), 12));
        }
        catch (Exception error)
        {
            SettingsStore.Log(error);
            list.Children.Clear();
            list.Children.Add(Label(Text("IslandAgentsError"), 12));
        }
        finally
        {
            agentsBusy = false;
        }
    }

    private StackPanel ControlsView()
    {
        var stack = new StackPanel();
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
            stack.Children.Add(controlsMusic);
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
                case "calendar": tile = new IslandCalendarShortcut(() => readSettings().IslandCalendarFile, () => ShowSection(IslandSection.Calendar)); break;
                case "microphone": tile = new IslandMicrophoneShortcut(() => sound?.Invoke()?.MicrophonesMuted,
                    () => sound?.Invoke()?.ToggleMicrophones()); break;
                case "screenshot": tile = new IslandScreenshotShortcut(() => RunIslandCapture(feature => feature.CaptureScreenshotAsync())); break;
                case "recording": tile = new IslandRecordingShortcut(() => capture?.Invoke() is { } feature
                    ? new IslandCaptureState(feature.IsRecording, feature.CaptureBusy) : null,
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
        controlsBodyHeight = music ? 80 : 0;
        if (tiles.Count > 0)
        {
            var rail = new IslandShortcutRail(tiles, OpenWidth - 2 * HorizontalInset, PageBudget - (music ? 90 : 0))
            { Margin = new Thickness(0, music ? 10 : 0, 0, 0) };
            stack.Children.Add(rail);
            controlsBodyHeight += rail.Height + (music ? 10 : 0);
        }
        if (controlsBodyHeight == 0)
        {
            controlsBodyHeight = visible.Any(id => id is "volume" or "brightness") ? 0 : PageBudget;
            if (controlsBodyHeight > 0)
                stack.Children.Add(new IslandEmptyView(IslandControlTile.Icon("mixer", Brushes.White), Text("IslandControlsEmpty"), PageBudget));
        }
        // Windows-only launchers remain available without displacing the source control tiles.
        stack.ContextMenu = new ContextMenu();
        stack.ContextMenu.Opened += (_, _) => TrackControlsMenu(true);
        stack.ContextMenu.Closed += (_, _) => TrackControlsMenu(false);
        void Add(string title, Action action)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => action();
            stack.ContextMenu.Items.Add(item);
        }
        Add("Open File Explorer", () => Open("explorer.exe"));
        Add("Display settings", () => Open("ms-settings:display"));
        Add("Sound settings", () => Open("ms-settings:sound"));
        if (scratchpad?.Invoke() is not null)
            Add("Open Scratchpad", () => scratchpad()?.Open());
        if (shelf?.Invoke() is not null)
            Add("Open Shelf", () => shelf()?.Open());
        return stack;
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
        if (!open) lastHover = Environment.TickCount64;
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

    private void UpdateIslandClickThrough(Window overlay) => OverlayHost.SetClickThrough(overlay,
        !expanded && !CompactActivityVisible);

    private bool CompactActivityVisible => downloadActivityButton?.Visibility == Visibility.Visible ||
        compactTimer?.Visibility == Visibility.Visible || compactMusic?.Visibility == Visibility.Visible ||
        compactCalendar?.Visibility == Visibility.Visible || compactAwake?.Visibility == Visibility.Visible ||
        compactAgent?.Visibility == Visibility.Visible || activityPicker?.Visibility == Visibility.Visible;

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
        });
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
        var combinations = IslandActivityPicker.Companions(activity, available, clock.Running);
        if ((available & activity) == 0 || (companion != IslandCompactActivity.None && (combinations & companion) == 0))
            return;
        preferredCompactActivity = activity;
        preferredCompactCompanion = companion;
        UpdateStrip();
    }

    private void UpdateStrip()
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
        var timerCombinations = IslandActivityPicker.Companions(IslandCompactActivity.Timer, available, clock.Running);
        var showCompletion = !clock.Active && completion > 0 && Environment.TickCount64 - completion < 6500;
        double sideRoom = topBar?.CompactSideRoom(CollapsedWidth)
            ?? Math.Max(0, Math.Floor((standaloneDisplayWidth - 24 - CollapsedWidth) / 2));
        if (available == IslandCompactActivity.None)
            preferredCompactActivity = preferredCompactCompanion = IslandCompactActivity.None;
        var selected = (available & preferredCompactActivity) != 0 ? preferredCompactActivity : IslandActivityPicker.First(available);
        var companion = selected == preferredCompactActivity
            ? IslandActivityPicker.Companions(selected, available, clock.Running) & preferredCompactCompanion : IslandCompactActivity.None;
        bool showPicker = !expanded && !showCompletion && IslandActivityPicker.Count(available) > 1 &&
            (activityPickerHovered || activityCombinationMenuOpen) && activityPicker is not null;
        if (showPicker)
            sideRoom = Math.Min(sideRoom, Math.Max(0, Math.Floor((standaloneDisplayWidth - 24 - CollapsedWidth) / 2) - IslandActivityPicker.SideInset));
        bool showDownload = !expanded && selected == IslandCompactActivity.Downloads && !showCompletion &&
            sideRoom >= DownloadMinimumWing && downloadActivityButton is not null;
        bool showTimer = !expanded && selected == IslandCompactActivity.Timer && sideRoom >= IslandCompactTimer.MinimumRoom && compactTimer is not null;
        bool showCalendar = !expanded && selected == IslandCompactActivity.Calendar && !showCompletion && compactCalendar is not null;
        bool showMusic = !expanded && selected == IslandCompactActivity.Music && !showCompletion && compactMusic is not null;
        bool showAwake = !expanded && selected == IslandCompactActivity.KeepAwake && !showCompletion &&
            sideRoom >= IslandCompactTimer.MinimumRoom && compactAwake is not null;
        bool showAgent = !expanded && selected == IslandCompactActivity.Agents && !showCompletion &&
            sideRoom >= IslandCompactAgent.MinimumRoom && compactAgent is not null;
        bool wasInteractive = CompactActivityVisible;
        var title = clock.Active ? (clock.Finished ? Text("IslandTimerFinished") : clock.Display)
            : showCompletion ? "✓  " + Text("IslandDownloadComplete")
            : expanded || !settings.IslandTopBar ? "Dynamic Island" : string.Empty;
        strip.Text = expanded || clock.Active ? string.Empty : title;
        strip.Margin = settings.IslandAttachedNotch ? new Thickness(12, 7, 12, 5) : new Thickness(12, 4, 12, 2);
        bool showActivity = showDownload || showTimer || showMusic || showCalendar || showAwake || showAgent;
        strip.Visibility = expanded || showActivity || showPicker ? Visibility.Collapsed : Visibility.Visible;
        if (activityPickerHeaderSpace is not null)
            activityPickerHeaderSpace.Visibility = showPicker && !showActivity ? Visibility.Visible : Visibility.Collapsed;
        double wing = 0;
        double agentWing = 0;
        if (compactAgent is { } agentStrip)
        {
            if ((showAgent || (showPicker && sideRoom >= IslandCompactAgent.MinimumRoom)) && agent is not null)
            {
                agentWing = Math.Min(sideRoom, agentStrip.Update(agent, now));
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
                var combinations = IslandActivityPicker.Companions(IslandCompactActivity.Calendar, available, clock.Running);
                foreach (var partner in IslandActivityPicker.Choices(combinations))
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
                musicStrip.Update(currentMusic, wing);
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
                    foreach (var partner in IslandActivityPicker.Choices(timerCombinations))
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
        if (!expanded && wasInteractive != CompactActivityVisible && window is { IsVisible: true } overlay)
            UpdateIslandClickThrough(overlay);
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
            double maximumWidth = !showPicker && surface.ActualHeight <= CollapsedHeight ? CollapsedWidth + 2 * sideRoom : double.PositiveInfinity;
            AnimateSize(new Size(showPicker ? Math.Min(pickerWidth, Math.Max(1, standaloneDisplayWidth - 24)) : stripWidth,
                showPicker ? CollapsedHeight + (activityPicker?.BodyHeight ?? 0) : idleHeight),
                animated: surface.ActualWidth <= maximumWidth, maximumWidth: maximumWidth);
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
    }

    private ContextMenu BuildIslandMenu()
    {
        var menu = new ContextMenu();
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
        collapse.Click += (_, _) => { pinned = false; UpdateStrip(); EndKeyboardMode(restoreFocus: true); SetExpanded(false); };
        menu.Items.Add(collapse);
        menu.Opened += (_, _) =>
        {
            islandMenuOpen = true;
            sections.Header = Text(showingSections ? "IslandBackToSection" : "IslandShowSections");
            pin.Header = Text(pinned ? "IslandUnpin" : "IslandPin");
            pin.IsChecked = pinned;
        };
        menu.Closed += (_, _) => { islandMenuOpen = false; lastHover = Environment.TickCount64; };
        return menu;
    }

    private static Image IslandNavigationIcon(string symbol)
    {
        var drawing = new DrawingGroup();
        var ink = symbol == "pin" ? Brushes.White : new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
        var pen = new Pen(ink, 1.25) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (symbol == "sections")
        {
            foreach (double x in new[] { 1d, 7d })
                foreach (double y in new[] { 1d, 7d })
                    drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(x, y, 4, 4), 0.8, 0.8)));
        }
        else if (symbol == "back")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 8,1 L 3,6 8,11")));
        else if (symbol == "forward")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 4,1 L 9,6 4,11")));
        else if (symbol == "today")
        {
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(6, 6), 5, 5)));
            drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(6, 6), 2, 2)));
        }
        else if (symbol == "external")
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 4,3 L 1,3 1,11 9,11 9,8 M 6,1 L 11,1 11,6 M 11,1 L 5,7")));
        else
        {
            drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse("M 4,1 L 9,1 8,2 8,5 10,7 10,8 3,8 3,7 5,5 5,2 Z")));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M 6.5,8 L 6.5,12")));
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
        Text = title, Foreground = strong ? Brushes.White : Tint(194), FontSize = size,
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
            Background = Tint(33), Foreground = Brushes.White, BorderBrush = Tint(65), Cursor = Cursors.Hand,
            Style = OverlayHost.ShellStyle("ShellButton")
        };
        if (action is not null)
            button.Click += (_, _) => action();
        return button;
    }

    private static SolidColorBrush Tint(byte gray) => new(Color.FromRgb(gray, gray, gray));

    private enum IslandSection { Music, Timer, Downloads, Controls, Calendar, Notifications, Camera, Agents }
}
