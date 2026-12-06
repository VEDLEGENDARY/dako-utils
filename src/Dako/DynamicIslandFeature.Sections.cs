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
                Foreground = Dako.ThemeInk.Brush("Island.LabelSecondary"),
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
        var neutral = Dako.ThemeInk.Color("Island.Neutral");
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
        AddSection(IslandSection.Music, "♫", Dako.ThemeInk.Color("Island.MusicAccent"));
        if (displayedSectionTools.Capture)
            Add(Text("ScreenCapture"), "▣", neutral, Key.S, () => capture?.Invoke()?.Open());
        if (displayedSectionTools.Shelf && shelf is not null)
        {
            var files = Add(Text("IslandFiles"), "▱", neutral, Key.F, () => shelf()?.Open());
            if (files is not null)
            {
                files.ToolTip = Text("IslandShelfDrop");
                AutomationProperties.SetHelpText(files, Text("IslandShelfDrop"));
                var dropHighlight = Dako.ThemeInk.Brush("Island.DropAccent");
                dropHighlight.Freeze();
                var border = files.BorderBrush;
                ShelfFeature.BindDropTarget(files, shelf, active => files.BorderBrush = active ? dropHighlight : border);
            }
        }
        if (displayedSectionTools.Monitor && systemMonitor is not null)
            Add(Text("System"), "▦", neutral, Key.I, () => ShowEmbedded(SystemMonitorFeature.Id, Text("System"), systemMonitor),
                SystemPageSelected);
        AddSection(IslandSection.Calendar, "▦", Dako.ThemeInk.Color("Recording.Signal"));
        AddSection(IslandSection.Notifications, "♧", neutral);
        AddSection(IslandSection.Timer, "◷", Dako.ThemeInk.Color("Status.Warning"));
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
            controlsMusic = new IslandMusicCard(() => ShowSection(IslandSection.Music), action => SendMedia(action), SeekTrack);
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
    private enum IslandSection { Music, Timer, Downloads, Controls, Calendar, Notifications, Camera, Agents }
}
