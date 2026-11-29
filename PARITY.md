# Vorssaint feature coverage on Windows

This matrix accounts for all 80 IDs in the pinned Swift catalog. **Partial** means a Dako entry point implements some of the workflow. **Open** identifies a missing workflow, **Platform** calls for an OS or hardware equivalent, and **Excluded** applies only to the two floating Dock features. There are 62 partial, 10 open, 6 platform-specific and 2 excluded IDs. Adjacent code links in open rows identify where the present Windows behavior ends. [Swift catalog at 0f0fdd91eb80](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Core/FeatureCatalog.swift) · [Windows registration](src/Dako/TrayApp.cs)

The matrix records source coverage. Hosted checks and release checks appear in the [roadmap](ROADMAP.md). Physical input, sensor behavior and exact macOS rendering need their own evidence.

The desktop system menu uses a non-activating menu host with keyboard navigation. Recent Items groups Windows shortcuts and stores its own clear cutoff. The App, Window, and Help menus use native menu entries or exposed accessibility menus when available. Physical foreground retention and mixed-DPI placement still need checking. [Menu bar](src/Dako/IslandTopBar.cs)

The tray panel preserves focus and scroll by section, supports saved Controls card ordering, and includes live monitor graphs and per-display wallpaper previews. [Tray panel](src/Dako/MenuPanel/TrayPanelView.cs)

Settings uses a searchable sidebar, grouped controls, Mica, and a shared light, dark, and high-contrast palette. [Settings](src/Dako/Settings/SettingsFrame.cs)

Quit releases the top-bar reservation and disposes feature hooks before WPF shutdown. The extracted x64 release restored the primary work area and loaded a legacy Dock-era settings overlay. Installed upgrade, uninstall and ARM64 runtime need separate testing. [Roadmap](ROADMAP.md)

## Windows and workspaces

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `switcher` | Partial | Search, balanced preview cards, display filters and icon-only mode. Windows-initiated close releases the picker before deactivation. Verify physical Alt release, close-on-card and previews across desktops. [AppSwitcherFeature](src/Dako/AppSwitcherFeature.cs) |
| `dockPreview`, `dockClick` | Excluded | The floating app Dock and its hover/click routes were retired. Window previews live in the switcher. [SwitcherCard](src/Dako/SwitcherCard.cs) |
| `windowMaximizer`, `windowLayout` | Partial | Maximize, edge tiling, display moves and placement restore are available. Compare fullscreen, drag transitions and title-bar controls. [WindowLayoutFeature](src/Dako/WindowLayoutFeature.cs) |
| `autoQuit` | Open | Quit Apps requests closes on demand. Automatic quit after the last eligible window closes needs a separate lifecycle. [QuitAppsFeature](src/Dako/QuitAppsFeature.cs) |
| `spacesOrder` | Platform | Enumeration filters to the current desktop. Investigate desktop ordering and cross-desktop transitions. [VirtualDesktopService](src/Dako/VirtualDesktopService.cs) |

## Mouse and keyboard

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `scrollInverter`, `scrollHorizontal`, `smoothScroll`, `linearScroll`, `scrollSpeed` | Partial | Hooks invert axes, translate Shift+wheel, split deltas, linearize and accelerate with Alt. Measure real wheel and touchpad curves. [InputFilters](src/Dako/InputFilters.cs) |
| `scrollZoom` | Open | Add upstream wheel-to-pinch zoom and application exclusions. Capture and recorder zoom have different triggers. [InputPreferences](src/Dako/InputPreferences.cs) |
| `focusFollowsMouse`, `mouseAcceleration` | Partial | System settings handle focus, delays and acceleration. Check restoration and raise behavior. [PointerModes](src/Dako/PointerModes.cs) |
| `mouseNavigation`, `mouseButtonShortcuts` | Partial | X buttons support passthrough, Back, Forward, middle click and mute. Compare custom chords, side-wheel directions and drag gestures. [InputFilters](src/Dako/InputFilters.cs) |
| `middleClick` | Open | An X button can emit middle click. The three-finger trackpad press needs a device input path. [InputFilters](src/Dako/InputFilters.cs) |
| `mouseClickDebounce`, `keyboardDebounce`, `superKey` | Partial | Input filters implement debounce and Caps Lock tap/hold. Test physical key-up pairing, overlap, exclusions and modifier release. [InputFilters](src/Dako/InputFilters.cs) |
| `textSnippets` | Partial | The searchable library expands variables and supports opt-in typed triggers. Compare layouts, selection restoration and insertion. [SnippetsFeature](src/Dako/SnippetsFeature.cs) |
| `quitWindowProtection` | Partial | Per-app Alt+F4 and Ctrl+W protection supports hold, double press and extra Shift. Measure progress and cancellation. [QuitProtectionFeature](src/Dako/QuitProtectionFeature.cs) |

## Clipboard and files

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `clipboardHistory`, `pastePlain`, `urlCleaner` | Partial | History, previews, pins, retention and plain-text paste share the clipboard module. Manual and history-time URL cleanup are available. Verify paste delivery. [ClipboardFeature](src/Dako/ClipboardFeature.cs) |
| `finderCutPaste`, `finderRename` | Platform | Explorer provides file cut/paste and F2. Dako adds image paste. Compare selection, move, rename and undo in Explorer. [ExplorerImageFeature](src/Dako/ExplorerImageFeature.cs) |
| `shelf` | Partial | Persistent drag-in/out shelf for files, text and links. Verify dwell, pointer placement and transfer into other processes. [ShelfFeature](src/Dako/ShelfFeature.cs) |
| `diskImageInstaller` | Partial | Inspect, mount and eject ISO/VHD/VHDX files and offer confirmed setup execution. Verify mount types and cleanup. [DiskImageFeature](src/Dako/DiskImageFeature.cs) |

## Sound

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `mixer`, `soundOutputSwitcher`, `micMute` | Partial | WASAPI sessions, endpoint switching, per-app routes and microphone controls exist. Check stream migration, mute confirmation and gain above 100%. [SoundFeature](src/Dako/SoundFeature.cs) |
| `audioPriority` | Open | Device selection and disconnect volume capping exist. Ordered input/output priority and automatic reselection remain open. [AudioService](src/Dako/AudioService.cs) |
| `musicBlock` | Platform | Investigate unwanted media-app launch on Windows. Current SMTC integration handles playback and metadata. [IslandMedia](src/Dako/IslandMedia.cs) |

## Energy and displays

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `keepAwake` | Partial | Timed/indefinite power requests and conditional rules feed the panel and Island. Check real sleep/wake, battery thresholds and lid behavior. [KeepAwakeFeature](src/Dako/KeepAwakeFeature.cs) |
| `brightness` | Partial | WMI, DDC/CI and configurable shortcuts cover supported panels. Verify screen changes, monitor speaker writes and native brightness keys. [DisplaysFeature](src/Dako/DisplaysFeature.cs) |
| `extraBrightness` | Platform | macOS XDR headroom requires a Windows HDR/hardware investigation. The existing path provides ordinary brightness control. [DisplayBrightness](src/Dako/DisplayBrightness.cs) |
| `bluetoothSleep` | Partial | WinRT radios disabled by Dako on sleep are candidates for restoration. Test with a connected accessory. [BluetoothSleepFeature](src/Dako/BluetoothSleepFeature.cs) |

## Everyday tools

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `quickLauncher`, `quickToggles`, `radialMenu` | Partial | Quick Panel pins, radial profiles, ordered slots and toggles are reachable. Compare wheel placement, gesture selection and release. [QuickToolsFeature](src/Dako/QuickToolsFeature.cs) |
| `quitApps` | Partial | Search windows, request graceful closes and keep the front app. Test multi-window grouping and unsaved work. [QuitAppsFeature](src/Dako/QuitAppsFeature.cs) |
| `colorPicker`, `screenOCR`, `screenshot` | Partial | Capture includes a magnified pixel picker, OCR/QR, scrolling screenshots, editing and optional sharing. The editor supports native drag, resize, minimize and maximize/restore. Compare discard confirmation and mixed-DPI selection and exports. [CaptureFeature](src/Dako/CaptureFeature.cs) |
| `cleaningMode` | Partial | Timed input blocking has an Escape exit. Confirm physical keyboard/mouse recovery after dismissal and sleep. [CleaningModeFeature](src/Dako/CleaningModeFeature.cs) |
| `mediaTools` | Partial | FFmpeg conversion and compression include batch export. Check previews, cancellation and output files. [MediaToolsFeature](src/Dako/MediaToolsFeature.cs) |
| `cleaner`, `uninstaller` | Partial | Preview and recycle eligible files or invoke registered uninstall commands. Compare leftover discovery and Store-app handling. [CleanupFeature](src/Dako/CleanupFeature.cs) |
| `homebrew`, `appUpdates` | Partial | WinGet and Store operations provide Windows equivalents. Compare package ownership, upgrade discovery and failure recovery. [PackagesFeature](src/Dako/PackagesFeature.cs) |
| `cameraPreview` | Partial | The Island opens a mirrored MediaCapture view with device selection. Verify consent, device loss and a separate floating mirror. [IslandCamera](src/Dako/IslandCamera.cs) |
| `scratchpad` | Partial | Persistent notes support search, Markdown preview and import/export. Compare editing, selection and reopening a note. [ScratchpadFeature](src/Dako/ScratchpadFeature.cs) |
| `commandBar` | Partial | Search reaches Start Menu shortcuts, packaged AppsFolder applications, windows, files, clipboard, snippets, calculations and app menu commands. Keyboard selection persists under a stationary pointer. Compare ranking, alias coverage and launch-to-switch motion. [QuickToolsFeature](src/Dako/QuickToolsFeature.cs) |
| `screenRecorder` | Partial | Region recording and optional WASAPI tracks feed the FFmpeg editor/export flow. Verify audio sync, transitions and cancellation. [DesktopRecording](src/Dako/DesktopRecording.cs) |
| `wallpaper` | Partial | Preview local wallpaper images and apply one to a selected attached display. Verify selection on mixed-DPI monitors and Windows slideshow behavior. [TrayWallpaper](src/Dako/MenuPanel/TrayWallpaper.cs) |
| `killProcess`, `portManager` | Partial | Endpoint inspection and confirmed process termination exist for listeners. A standalone process picker remains open. [PortManagerFeature](src/Dako/PortManagerFeature.cs) |

## Dynamic Island

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `notch` | Partial | Compact activities, sections, pinning, source-timed content reveal and fullscreen recovery are reachable. A busy shell alone no longer hides the Island or top bar. Compare silhouette, backdrop, arrival blur and scale, mixed-display suppression and resize interruption. [DynamicIslandFeature](src/Dako/DynamicIslandFeature.cs) |
| `notchCalendar` | Partial | Local iCalendar files supply events, recurrence and countdowns. Test time zones, edits and native calendar integration. [IslandCalendar](src/Dako/IslandCalendar.cs) |
| `notchNotifications` | Partial | The Windows listener reads recent toasts with package identity and consent. Verify signed-package access and live delivery. [IslandNotifications](src/Dako/IslandNotifications.cs) |
| `notchGestures` | Partial | Compact and expanded music views accept track gestures. Compare physical touchpad delivery, thresholds and other page gestures. [IslandTrackMotion](src/Dako/IslandTrackMotion.cs) |
| `notchTimer` | Partial | The timer, stopwatch and Pomodoro share a minute ruler with fractional wheel input, immediate drag and keyboard focus. Compare inertia and expiration handoff. [IslandTimerRuler](src/Dako/IslandTimerRuler.cs) |
| `notchAccessories` | Open | Implement accessory connection, disconnection and battery notices. [DynamicIslandFeature](src/Dako/DynamicIslandFeature.cs) |
| `notchLyrics`, `notchQueue` | Open | SMTC exposes current-track metadata, seek and navigation. Synchronized lyrics and a browsable playback queue need provider integration. [IslandMedia](src/Dako/IslandMedia.cs) |
| `notchLiveEqualizer` | Partial | The seven bars follow playback and reduced-motion state. Their heights are synthetic. Live audio levels need a signal source. [IslandCompactMusic](src/Dako/IslandCompactMusic.cs) |
| `notchDownloads` | Partial | Folder observation and Island cards track downloads. Test browser temporary files, recovery and transfer to Shelf. [IslandDownloads](src/Dako/IslandDownloads.cs) |
| `notchAgents` | Partial | Opt-in providers expose activity and elapsed time. Compare live sessions, usage readings and missing providers. [IslandAgents](src/Dako/IslandAgents.cs) |
| `notchWatch` | Open | Implement screen-region monitoring for changes, settling, text and thresholds. Capture currently provides one-off images and OCR. [CaptureFeature](src/Dako/CaptureFeature.cs) |
| `notchMascot` | Open | Implement the Island companion, including idle, interruption and reduced-motion states. [DynamicIslandFeature](src/Dako/DynamicIslandFeature.cs) |

## System monitor

| Swift feature IDs | Status | Windows behavior and next comparison |
| --- | --- | --- |
| `monitorCPU`, `monitorGPU`, `monitorMemory`, `monitorNetwork`, `monitorDisk`, `monitorPower` | Partial | Sampler readings feed tray, panel and Island graphs. Verify graph cadence, network rates, alerts, temperatures and missing sensors against live counters. [SystemMonitorFeature](src/Dako/SystemMonitorFeature.cs) |
| `connectedDevices` | Open | Implement the monitor’s connected-device inventory. Audio, camera and display pickers enumerate their own device types. [SystemSampler](src/Dako/SystemSampler.cs) |
| `fanControl` | Platform | RPM readings and fan curves require a supported hardware interface. Verify readings and recoverable controls on a supported device. [SystemSampler](src/Dako/SystemSampler.cs) |
