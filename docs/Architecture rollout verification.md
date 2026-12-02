# Dako architecture and UI verification

The solution now lists Dako.App, Dako.Core, Dako.Platform and Dako.Tests. The desktop executable and project path retain the existing packaging identity.

```mermaid
flowchart LR
    Win["Windows events and file watchers"] --> Adapters["Platform adapters"]
    Adapters --> Models["Window, media, audio, calendar and metrics models"]
    Clock["Scheduler · one timer"] --> Models
    Models --> Views["WPF Island, top bar, switcher and settings"]
    Views --> Writer["Debounced workers"]
    Writer --> Local["Preferences, user content and encrypted clips"]
    Tests[".NET tests"] -.-> Clock
    Tests -.-> Local
```

## Implementation status

| Plan item | Implemented | Remaining acceptance work |
| --- | --- | --- |
| 0.1 License | Added MIT for original Dako code, dependency notices and the Unicode data license. Reviewed the x64 publish output and added the transitive Noda Time dependency to the notices. | Review the provenance of older repository code and assets. |
| 0.2 Baseline | Recorded two 10-minute default-feature idle runs on the same Windows PC and power plan. Windows refused the WPR Power trace with error `0xc5585011` in the current non-elevated session. [WPR power measurement](https://learn.microsoft.com/en-us/windows/apps/performance/power) | Capture wakeups in an elevated session and run the interactive, hardware and eight-hour scenarios below. |
| 0.3 Core and tests | Added plain .NET core and Windows platform projects. Windows CI builds the solution and runs both test targets. | Hosted CI requires a repository push. |
| 0.4 Logging | Limits the active log and its single archive to 512 KiB each when it writes. A fixture verifies rotation of an oversized older log and archive reuse. | Verified by automated test. |
| 1.1 Scheduler | Uses one timer and groups jobs inside their tolerance. Fake-clock tests cover cancellation, overlap prevention and resuming after an eight-hour clock jump without replaying missed intervals. | Record a wakeup trace during default idle. |
| 1.2 Lifetimes | Added owned feature subscriptions, cancellation and reference-counted state sources. The Island and window catalog use them. Clipboard, Capture and Keep Awake register their shortcuts through the feature context. Clipboard and Keep Awake scope power and session subscriptions to their enabled modes. | Convert features that still manage their own subscriptions. |
| 1.3 Window and process catalogs | Shares the foreground hook and caches executable paths by process ID and start time. The handle-keyed catalog preserves window identity when a window is cloaked and restored. Tests cover the native event IDs, handle reuse, state reconciliation and resolving one path per process identity. [Microsoft WinEvent constants](https://learn.microsoft.com/en-us/windows/win32/winauto/event-constants) | Exercise actual virtual desktop changes under load. |
| 1.4 Input | Installs keyboard and mouse hooks independently and filters mouse moves before calling handlers that only need buttons or wheels. A Windows fixture records registration, forwarding and teardown through injected Win32 calls. Inline snippets translate the native scan code through the foreground layout, including mapped AltGr combinations. The trigger fixture verifies that dead-key and multi-character results cancel the prefix. [Windows keyboard translation](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-tounicodeex) | Inspect native hook registration on a keyboard-only profile and try snippets on physical international layouts. |
| 2.1 Island state and activity | Extracted Island states, hover transitions and compact activity priority with unit tests. | Exercise fullscreen and touch-capture transitions on a desktop. |
| 2.2 Island footprint | Changes the native bounds in one operation when fitting the capsule and rails. Hover checks sample the pointer against the settled geometry and require a fresh entry after the user closes the Island under the pointer. A hidden HWND fixture verifies a single bounds change and no change for duplicate requests. It also checks centering calculations at four scales. | Reproduce the reported twitch during normal use and check clicks beside the outline and across mixed-DPI displays. |
| 2.3 Island event sources | Replaced the catch-all refresh with foreground, location, media, download and calendar events. Download scans coalesce filesystem events and schedule a follow-up if files change during a scan. The microphone and recording tiles subscribe to state while visible. The calendar tile schedules its next appointment or midnight and retries if the location is unavailable. Timed Keep Awake uses one expiration job, and the Island updates its compact timer at minute boundaries. A fixture verifies expiration and request release. | Check shell transitions, Keep Awake conditions across suspend and resume, and network or removable calendar locations. |
| 2.4 Top bar | Uses its own foreground, menu, network, power and time subscriptions, plus clock boundaries. Keeps the Island's center reservation stable between animation start and finish. A layout fixture checks overflow, date compaction and control bounds at four logical widths. | Exercise real DPI changes, including across two displays. |
| 3.1 Settings and content | Uses typed change routing, a debounced writer, and separate files for preferences and user libraries. Desktop preferences, input options, the headphone volume cap and monitor alerts update their existing views. A headless test checks that consecutive clock changes preserve one another. | Verify keyboard focus during editing in a live Settings window. |
| 3.2 History | Captures clipboard content on an STA worker. DPAPI protects each clip independently. Lists retain thumbnails and load originals on demand. Clipboard retention schedules the oldest unpinned item and stops scheduling when retention is off. Auto-clear retries retain the original clipboard sequence. Fixtures verify retention at its deadline and the image bytes recovered from 20 synthetic clips. | Time real clipboard copies and verify keyboard workflows, pinning, export and session-lock auto-clear. |
| 3.3 Metrics and audio | Samples requested metrics at their own rates. WASAPI endpoint and session callbacks feed a shared model from an MTA worker. | Validate subscription teardown and device changes on several endpoints. |
| 3.4 Switcher | Watches window changes and reuses tiles across search and updates. Headless timing covers layout of 30 fixture tiles. | Measure first usable frame with 30 actual windows and thumbnails. |
| 3.5 File-backed models | Tracks appended agent records, download paths, parsed calendars, calendar days and command index changes. A Windows file watcher fixture verifies calendar updates after a same-size, same-timestamp replacement and after removal and restoration. The command index invalidates its packaged-app snapshot when Windows reports a package change and reloads an open Command Bar. A fixture verifies that results from a read in flight cannot replace the refreshed snapshot. [Windows package catalog](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.packagecatalog) | Verify custom OpenCode databases and live package installation and removal. |
| 3.6 Camera and recording | Reuses camera frame buffers and bitmap. Probes desktop duplication and hardware encoding with the GDI and CPU route as fallback. Display and area screenshots and fully visible windows can use Windows Graphics Capture via FFmpeg. Window captures preserve clipping and pointer options through the screen-copy route and verify the target before falling back. Screenshot previews pause while hovered or while their menu is open. [FFmpeg graphics-capture filter](https://ffmpeg.org/doxygen/trunk/vsrc__gfxcapture_8c_source.html) | Check frame drops, fallback, HDR and permissions with supported hardware and FFmpeg. The color picker uses GDI. |
| A.1 Design tokens | Added typography, spacing, radii and motion resources. The shared shell and Settings now resolve colors and radii through resource dictionaries. The audit rejects increases outside the theme dictionaries. Contrast tests cover white and black behind both palettes. | Migrate the remaining files listed by the audit. |
| A.2 Controls and gallery | Added a standalone gallery and shared styles for actions, cards, banners, empty states, progress, native context menus and scrollbars. The menu fixture checks the dark, light and high-contrast palettes and the checked indicator. | Complete live keyboard and screen-reader checks in each theme. |
| B.1 Menu panel and Control Center | Creates the tray panel lazily and uses shared tiles, status controls and audio snapshots. Control Center refreshes its appearance, network, power and display controls on change, with a 10-second fallback while open for devices and settings that miss notifications. WPF fixtures verify saved section ordering, UI Automation expansion and brightness writes during rapid edits. Reorder actions and quick toggles support English, German, French and Spanish. | Exercise the reorder menu and validate keyboard focus and announcements with a screen reader. |
| B.2 Island and top bar | Added overflow, a fitted window, a shared XAML header, and XAML layouts for all eight primary pages. Timer behavior lives with its view and shared clock. Downloads reuse cards by filename. The Calendar page owns agenda loading and reuses its results and controls until their state changes. Top-bar menus and status descriptions use localized resources. Agent reads, notification subscriptions and camera preview follow the page lifetime. Desktop checks at 125% verified hover opening, Timer start and reset, stable centering and the dark context menu with its Collapse action. | Exercise the same movement across mixed-DPI displays and verify native screen-reader announcements. |
| B.3 Switcher, command bar and clipboard | Reuses switcher tiles, groups command results with keyboard actions, and virtualizes clipboard results with filters and thumbnails. Clipboard controls, switcher controls and Command Bar labels support English, German, French and Spanish. The Command Bar queues native window enumeration after it opens. | Measure the live speed targets and verify keyboard-only use. |
| B.4 Settings, utilities and first run | Consolidated the theme files and moved Desktop settings to XAML. Feature cards show permissions and background behavior and label their local options directly. Text Snippets uses the themed settings scroll surface, refreshes its list in place after edits and supports English, German, French and Spanish. A detached editor fixture verifies creating, editing and deleting a snippet. The first-run window exposes descriptive text for its controls and saves only the choices the user makes. | Localize older feature strings and verify first-run announcements with a screen reader. |
| 4.1 Devices and audio priority | Added ordered output preferences and opt-in USB and Bluetooth accessory monitoring and notices. | Check plug, unplug, sleep and battery telemetry with physical devices. |
| 4.2 Live tools | Added an opt-in WASAPI spectrum, change-triggered region OCR, Left Alt scroll zoom and application-specific graceful Auto Quit. | Verify latency, modifier behavior and apps with a supported background window. |
| 4.3 Media and mascot | Added opt-in LRCLIB lyrics, a locally rendered mascot and queue research. | Try lyrics with supported tracks and verify the mascot with reduced motion. |

## Idle measurements

Measured on November 29, 2026 on Windows 11 build 26300, with 22 logical processors and the Balanced power plan. The baseline executable came from the working tree before the changes. The comparison executable was built after the initial runtime and persistence refactor, before the later UI and parity work. Both used the default Island, top bar and keyboard menu profile.

| Metric | Baseline | Runtime refactor |
| --- | ---: | ---: |
| CPU time after startup | 38.52 s | 18.19 s |
| Average CPU, percent of the whole PC | 0.322% | 0.152% |
| Median private memory | 179.93 MiB | 121.46 MiB |
| Handles at end | 963 | 753 |
| GDI objects at end | 38 | 30 |

CPU uses the interval from the first sample at or after 60 seconds through the final sample at roughly 605 seconds. The memory median uses the first sample in each occupied four-second interval between 60 and 600 seconds to remove duplicate samples near the original script's end. The updated script emits one record per interval. These are single-machine, single-run measurements.

A newer idle run using a temporary profile ended when work shifted to the reported Island twitch. The partial capture is excluded from the table.

### December 1, 2026 Release check

`packaging/Measure-Dako.ps1` ran the patched Release build in a temporary profile with the default Island, top bar and keyboard menu. The host ran Windows 11 build 26300 with 22 logical processors and the Balanced power plan. The script sampled every five seconds during a two-minute idle run. The table uses the 13 samples from 60.800 to 121.491 seconds after launch.

| Metric | Measured value |
| --- | ---: |
| Additional CPU time reported during the sample window | 0.000 s |
| Average CPU, percent of the whole PC | 0.000% |
| Median private memory | 136.75 MiB |
| Handles at end | 673 |
| GDI objects at end | 24 |

The process CPU counter read 4.671875 seconds at both ends of the 60.691-second sample window. The displayed CPU figure reflects that counter's resolution in this single idle run.

### Moving-pointer follow-up

`packaging/Measure-Dako.ps1` ran the Release build with clipboard deletion recovery and backup restoration in a temporary default Island profile. The pointer moved below the Island at an observed average of 59.56 moves per second. The run used the Balanced power plan on a host with 22 logical processors. The 13 samples below span 15.262 to 75.880 seconds after launch.

| Metric | Measured value |
| --- | ---: |
| Additional process CPU time over 60.618 seconds | 0.734375 s |
| Average CPU, percent of the whole PC | 0.0551% |
| Median private memory | 110.59 MiB |
| Handles at end | 674 |
| GDI objects at end | 24 |

This moving-pointer run used its own startup exclusion. It provides a single measurement for that input pattern.


## Headless utility measurements

| Fixture | Median |
| --- | ---: |
| Measure and arrange 30 grouped command results | 32.86 ms |
| Measure and arrange 30 switcher tiles | 29.69 ms |
| Encrypt and persist a generated text clip | 3.89 ms |
| Encrypt and persist a generated 512 × 512 PNG clip | 67.71 ms |

Each layout result is the median of seven Release samples after one warmup. Each storage transaction writes one encrypted clip and updates the index on a worker. The storage medians cover 17 generated text clips and three generated PNGs. The layout fixtures use synthetic data and detached WPF controls. Their timings cover layout and exclude shell enumeration, native thumbnails, compositor rendering and the first visible frame. Storage timing measures encrypted disk writes. The UI-thread cost of a real clipboard event requires the live scenario below.

## Repeatable checks

The Release build with clipboard deletion recovery and backup restoration reported zero warnings and zero errors on Windows x64. A Release test run at `8a7279e` passed 20 test cases on the portable target and 58 on the Windows target. The rollout previously published framework-dependent Release builds for x64 and ARM64.

### Scheduler and view-lifetime changes

- Command Bar uses one debounce per file search, cancels superseded requests, and applies results only to the current query and category. A Windows Search call already in progress may run until the provider returns. The window closes without accepting its result.
- The Island's arrival uses a cancelable one-shot job and skips the effect when reduced motion is active. Brightness refreshes on display changes with a five-second fallback while the enabled control is visible. Notification widget refreshes stop when their view is hidden.
- Shelf uses a one-shot drop-zone timeout and stores owned screenshots under the active profile. The drop zone and notification panel use existing theme resources.
- Top-bar app actions, notification group controls and Shelf drop-zone labels use English, German, French and Spanish resources.

```powershell
dotnet build Dako.sln -c Release
dotnet test Dako.sln -c Release --no-build
dotnet publish src/Dako/Dako.csproj -c Release -r win-x64 --self-contained false
dotnet publish src/Dako/Dako.csproj -c Release -r win-arm64 --self-contained false
./packaging/Measure-Dako.ps1 -Executable <release-executable> -Output <new-csv-path>
```

Use the `--gallery` flag to preview system, dark, light and high-contrast palettes without starting tray features. The live gallery exposed accessible names and states for controls. The light preview exposed a stale background, which the shared window shell now resolves from the active palette. An isolated Settings window also reached its normal entry point. Desktop automation ended before the remaining interactive checks.

### Live desktop checks

On November 30, 2026, the isolated Settings window exposed its Desktop tab and named Island controls. A separate Island preview opened on hover, switched from Now Playing to Timer, counted down without changing bounds, reset and returned to its compact footprint. The native context menu matched the dark palette and its Collapse action worked.

The live first-run window fit all five choices at 125% scaling. Review displayed the empty selection, Enter completed setup, and the isolated profile saved with zero enabled features. The gallery switched between the system, light and high-contrast palettes through the desktop controls.

In a separate temporary profile, Computer Use opened the Snippets editor from the localized feature options, saved a sample snippet, and observed it selected in the same editor. The preview rendered the ISO date variable. The live check did not change the Windows keyboard layout or enable inline expansion in another application.

`--island-preview` requires a temporary `DAKO_TEST_PROFILE` with Dynamic Island enabled. The flag makes the Island visible to window inspection and capture while it exercises the normal layout, animation and input code. Regular sessions keep their usual window and capture behavior.


Headless WPF checks cover palette changes, live Settings bindings, constrained layout, page activation and deactivation, the inactive camera preview, Music with Lyrics enabled, timer controls, download-card reuse and action routing, and Calendar loading from a temporary iCalendar fixture. Revisiting the same date retains the agenda controls and changes to the source file refresh them. The current machine exposes one monitor, so dual-display scaling still needs a physical check. Tests also verify top-bar labels and status formatting in English, German, French and Spanish. The existing idle comparison measures the earlier runtime build. Desktop, peripheral and soak measurements remain pending.

| Scenario | Procedure and evidence to collect |
| --- | --- |
| Default idle | Run a fresh 600-second Release capture on each build. Use WPR and WPA to record wakeups, CPU and private memory. |
| Active music | Play a track with the compact capsule visible. Compare CPU, GPU and compositor frames before and after enabling the spectrum. |
| Switcher and command bar | Open 30 test windows. Record first usable frame with PerfView. Type and clear a search and check stable selection and tile reuse. |
| Clipboard | Copy 20 synthetic text, file and image clips. Compare UI-thread time and disk writes. Verify excluded items, search, pinning, image export and migration. |
| Mixer and monitor | Open both and record CPU, allocation rate and collections with `dotnet-counters`. Close both with alerts and gauges off and confirm sampling stops. |
| Recording | Record five minutes and inspect frame counts. Repeat with an unsupported encoder and confirm the CPU path records usable video and audio. |
| Soak | Run eight hours and include sleep and resume. Check private bytes, handles and GDI objects at each hour. |
| Displays and fullscreen | On two displays, exercise 100%, 125%, 150% and 200% scaling, fullscreen transitions, display changes, clicks beside the capsule and menu overflow. |
| Accessibility and first run | Start with an empty test profile. Review feature choices, privacy links, accessible names, focus, shortcuts, disabled states and larger text with a keyboard and screen reader. |
| Physical peripherals | Connect and disconnect USB and Bluetooth hardware, sleep and resume, change the default audio device and check the volume cap. Test camera with permission allowed and denied. |

## Windows compatibility decisions

- The Windows media session exposes metadata, timeline and transport controls. A cross-player queue requires player-specific connectors. Dako provides no queue view. [Windows media session API](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssession)
- Windows session volume accepts values from zero to one. Per-app amplification would require a separate audio processing path. There is no gain-above-100% control. [Windows audio session volume](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-isimpleaudiovolume-setmastervolume)
- Hardware recording probes a single display to avoid guessing the DXGI output. Multi-display, unsupported and odd-sized regions use GDI. [FFmpeg capture filters](https://www.ffmpeg.org/ffmpeg-filters.html#ddagrab)
- Auto Quit sends a close request to a supported remaining window belonging to the selected application. Applications without such a window can continue running.
- Keep Awake checks its user-defined battery threshold every 15 seconds while that rule is active. The general Windows power-status notification can skip individual battery percentage changes. [Windows power status notification](https://learn.microsoft.com/en-us/windows/win32/power/pbt-apmpowerstatuschange)
- Windows supplies touchpad tap configuration. Fan control, desktop ordering, unwanted music launches and retired dock features remain outside this rollout.
