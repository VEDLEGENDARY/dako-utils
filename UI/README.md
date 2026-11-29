# Dako UI reference

Dako is a Windows tray app built with C# on .NET 8. WPF and XAML define the UI, and Windows Forms provides the tray icon. The feature registry manages modules, and the shell theme defines shared styles. [Program.cs](../src/Dako/Program.cs), [TrayApp.cs](../src/Dako/TrayApp.cs), [FeatureRegistry.cs](../src/Dako/FeatureRegistry.cs), [ShellTheme.xaml](../src/Dako/ShellTheme.xaml)

The PNGs and silent MP4s show the Release UI used as the baseline for the overhaul, with sample data. Full-display PNGs are 2560 × 1600. See the [roadmap](../ROADMAP.md) for the current implementation and verification status.

| Capture | Source in `src/Dako/` |
| --- | --- |
| [App Switcher selection and wraparound (3.4 s)](app-switcher-card-selection-and-wraparound.mp4) | [AppSwitcherFeature.cs](../src/Dako/AppSwitcherFeature.cs), [SwitcherCard.cs](../src/Dako/SwitcherCard.cs) |
| [App Switcher icon cards and display filter (close-up)](app-switcher-icon-only-cards-and-display-filter-close-up.png) | [AppSwitcherFeature.cs](../src/Dako/AppSwitcherFeature.cs), [SwitcherCard.cs](../src/Dako/SwitcherCard.cs) |
| [App Switcher live previews (full display)](app-switcher-live-window-previews-full-display.png) | [AppSwitcherFeature.cs](../src/Dako/AppSwitcherFeature.cs), [WindowPreview.cs](../src/Dako/WindowPreview.cs) |
| [Command Bar calculation and keyboard hints (close-up)](command-bar-calculation-and-keyboard-hints-close-up.png) | [CommandBarView.xaml](../src/Dako/CommandBarView.xaml), [QuickToolsFeature.cs](../src/Dako/QuickToolsFeature.cs) |
| [Command Bar calculation result (full display)](command-bar-calculation-result-full-display.png) | [CommandBarView.xaml](../src/Dako/CommandBarView.xaml), [QuickToolsFeature.cs](../src/Dako/QuickToolsFeature.cs) |
| [Command Bar expansion, category scroll, and Escape (3.8 s)](command-bar-expansion-category-scroll-and-escape.mp4) | [CommandBarView.xaml.cs](../src/Dako/CommandBarView.xaml.cs), [QuickToolsFeature.cs](../src/Dako/QuickToolsFeature.cs) |
| [Control Center network and audio (full display)](control-center-network-and-audio-full-display.png) | [IslandTopBar.cs](../src/Dako/IslandTopBar.cs) |
| [Desktop top bar and collapsed Island (full display)](desktop-top-bar-and-collapsed-island-full-display.png) | [IslandTopBar.cs](../src/Dako/IslandTopBar.cs), [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs) |
| [Island Calendar event markers and agenda (close-up)](island-calendar-event-markers-and-agenda-close-up.png) | [IslandCalendarWeekStrip.cs](../src/Dako/IslandCalendarWeekStrip.cs), [IslandCalendarCard.cs](../src/Dako/IslandCalendarCard.cs) |
| [Island Calendar week and agenda (full display)](island-calendar-week-and-agenda-full-display.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandCalendarWeekStrip.cs](../src/Dako/IslandCalendarWeekStrip.cs) |
| [Island Calendar week, month, and return to today (3.8 s)](island-calendar-week-month-and-return-to-today.mp4) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandCalendarWeekStrip.cs](../src/Dako/IslandCalendarWeekStrip.cs), [IslandCalendarMonthGrid.cs](../src/Dako/IslandCalendarMonthGrid.cs) |
| [Island compact countdown rolling digits (4.1 s)](island-compact-countdown-rolling-digits.mp4) | [IslandCompactTimer.cs](../src/Dako/IslandCompactTimer.cs), [IslandRollingDigits.cs](../src/Dako/IslandRollingDigits.cs) |
| [Island Controls media and activity tiles (close-up)](island-controls-media-and-activity-tiles-close-up.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandControlTile.cs](../src/Dako/IslandControlTile.cs) |
| [Island Controls media and quick tiles (full display)](island-controls-media-and-quick-tiles-full-display.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandControls.cs](../src/Dako/IslandControls.cs) |
| [Island Downloads progress and completed files (full display)](island-downloads-progress-and-completed-full-display.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandDownloads.cs](../src/Dako/IslandDownloads.cs) |
| [Island Downloads progress and file cards (close-up)](island-downloads-progress-and-file-cards-close-up.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandDownloads.cs](../src/Dako/IslandDownloads.cs) |
| [Island notch reveal and reversal (3.8 s)](island-notch-expand-collapse-and-reversal.mp4) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandResizeMotion.cs](../src/Dako/IslandResizeMotion.cs), [IslandTiming.cs](../src/Dako/IslandTiming.cs) |
| [Island Now Playing scrubber and controls (close-up)](island-now-playing-scrubber-and-playback-controls-close-up.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandMusicCard.cs](../src/Dako/IslandMusicCard.cs) |
| [Island Now Playing transport (full display)](island-now-playing-transport-full-display.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandMusicCard.cs](../src/Dako/IslandMusicCard.cs) |
| [Island section focus, search, and empty state (3.7 s)](island-section-focus-search-and-empty-state.mp4) | [IslandSectionGallery.cs](../src/Dako/IslandSectionGallery.cs), [IslandSectionSearch.cs](../src/Dako/IslandSectionSearch.cs) |
| [Island section grid and side rails (full display)](island-section-grid-and-side-rails-full-display.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandSectionGallery.cs](../src/Dako/IslandSectionGallery.cs) |
| [Island section tiles and shortcuts (close-up)](island-section-tiles-and-keyboard-shortcuts-close-up.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandSectionGallery.cs](../src/Dako/IslandSectionGallery.cs) |
| [Island Timer ruler and modes (full display)](island-timer-ruler-and-modes-full-display.png) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandTimerRuler.cs](../src/Dako/IslandTimerRuler.cs) |
| [Island Timer ruler scroll and mode switching (3.7 s)](island-timer-ruler-scroll-and-mode-switching.mp4) | [DynamicIslandFeature.cs](../src/Dako/DynamicIslandFeature.cs), [IslandTimerRuler.cs](../src/Dako/IslandTimerRuler.cs) |
| [Quick Panel search and favorites (full window)](quick-panel-search-and-favorites-full-window.png) | [QuickToolsFeature.cs](../src/Dako/QuickToolsFeature.cs), [UtilityUi.cs](../src/Dako/UtilityUi.cs) |
| [Radial Menu tool buttons and pagination (close-up)](radial-menu-tool-buttons-and-pagination-close-up.png) | [QuickToolsFeature.cs](../src/Dako/QuickToolsFeature.cs), [RadialProfiles.cs](../src/Dako/RadialProfiles.cs) |
| [Radial Menu tools wheel (full display)](radial-menu-tools-wheel-full-display.png) | [QuickToolsFeature.cs](../src/Dako/QuickToolsFeature.cs), [RadialProfiles.cs](../src/Dako/RadialProfiles.cs) |
| [Screen Capture and recording tools (full window)](screen-capture-tools-and-recording-full-window.png) | [CaptureFeature.cs](../src/Dako/CaptureFeature.cs), [UtilityUi.cs](../src/Dako/UtilityUi.cs) |
| [Screenshot Editor toolbar and canvas (full window)](screenshot-editor-annotation-toolbar-and-canvas-full-window.png) | [ScreenshotEditor.cs](../src/Dako/ScreenshotEditor.cs), [UtilityUi.cs](../src/Dako/UtilityUi.cs) |
| [Screenshot Editor caption controls and toolbar (close-up)](screenshot-editor-caption-controls-and-toolbar-close-up.png) | [ScreenshotEditor.cs](../src/Dako/ScreenshotEditor.cs), [UtilityUi.cs](../src/Dako/UtilityUi.cs) |
| [Floating Screenshot Editor (full display)](screenshot-editor-floating-over-workspace-full-display.png) | [CaptureFeature.cs](../src/Dako/CaptureFeature.cs), [ScreenshotEditor.cs](../src/Dako/ScreenshotEditor.cs) |
| [Maximized Screenshot Editor (full display)](screenshot-editor-maximized-canvas-full-display.png) | [ScreenshotEditor.cs](../src/Dako/ScreenshotEditor.cs), [UtilityUi.cs](../src/Dako/UtilityUi.cs) |
| [Settings feature catalog (full display)](settings-feature-catalog-full-display.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [FeatureRegistry.cs](../src/Dako/FeatureRegistry.cs) |
| [Settings catalog presets and rows (close-up)](settings-feature-catalog-presets-and-rows-close-up.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [FeatureRegistry.cs](../src/Dako/FeatureRegistry.cs) |
| [Settings catalog search and filters (full window)](settings-feature-catalog-search-and-filters-full-window.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [FeatureRegistry.cs](../src/Dako/FeatureRegistry.cs) |
| [Settings General preferences (full window)](settings-general-desktop-preferences-full-window.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [SettingsStore.cs](../src/Dako/SettingsStore.cs) |
| [Settings General page (full display)](settings-general-page-full-display.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [ShellTheme.xaml](../src/Dako/ShellTheme.xaml) |
| [Settings General sidebar and cards (close-up)](settings-general-sidebar-and-cards-close-up.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [ShellTheme.xaml](../src/Dako/ShellTheme.xaml) |
| [Settings keyboard shortcuts (full window)](settings-keyboard-shortcuts-and-reset-full-window.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [ShortcutSettings.cs](../src/Dako/ShortcutSettings.cs) |
| [Settings Permissions (full window)](settings-permissions-and-system-links-full-window.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [FeatureRegistry.cs](../src/Dako/FeatureRegistry.cs) |
| [System Menu command groups (close-up)](system-menu-command-groups-close-up.png) | [IslandTopBar.cs](../src/Dako/IslandTopBar.cs), [ShellTheme.xaml](../src/Dako/ShellTheme.xaml) |
| [System Menu placement (full display)](system-menu-top-left-placement-full-display.png) | [IslandTopBar.cs](../src/Dako/IslandTopBar.cs), [ShellTheme.xaml](../src/Dako/ShellTheme.xaml) |
| [Tray Panel utilities and footer (close-up)](tray-panel-utilities-and-footer-close-up.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [UtilityUi.cs](../src/Dako/UtilityUi.cs) |
| [Tray Panel utilities placement (full display)](tray-panel-utilities-placement-full-display.png) | [TrayApp.cs](../src/Dako/TrayApp.cs), [NativeServices.cs](../src/Dako/NativeServices.cs) |
