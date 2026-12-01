# Dako Utils: Architecture and UI Upscale Plan

Nov 29, 2026 · @Vp

[Implementation status, measurements and verification](docs/Architecture%20rollout%20verification.md)

## Verdict

**Fix how Dako schedules work before polishing its surfaces.** The source shows timers and rebuilds that run even when nothing has changed. These findings come from reading the code, so their real cost still needs measuring.

| Finding | Why it matters | First move |
| --- | --- | --- |
| The Island runs a 33 ms pointer poll and a 1 s catch-all refresh | The app wakes constantly on a default install | Replace polls with events and one shared scheduler |
| The default setup installs both global input hooks | Every mouse move passes through managed code | Install each hook only when something subscribes to it |
| Copying and changing settings do heavy work on the UI thread | Likely source of stutter | Write in the background and redraw only what changed |
| Switcher, audio, monitor and agent code poll and rebuild | CPU and memory churn while open or enabled | Use event-fed models and on-demand sampling |
| Very large classes and no test project | Every refactor is risky | Add seams and tests before moving behaviour |
| Design tokens exist but many surfaces bypass them | The interface looks inconsistent | One smaller token set and one control library |

Do these first, in order:

1. Record a baseline on your Windows PC, so each later change can be judged.
2. Add a test project and pull pure logic into a library that has no WPF references.
3. Build one scheduler and one window-event service, then move the Island onto them.
4. Split the input hooks, then move clipboard and settings writes off the UI thread.
5. Start the visual rebuild on the new view models, one surface at a time.

## How Dako works today

Dako is a single .NET 8 WPF and WinForms project of 257 files, with about 34,400 lines of C#. I reviewed commit [bfc51a7](https://github.com/VEDLEGENDARY/dako-utils/tree/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0) against Vorssaint at [0f0fdd9](https://github.com/vorssaint/vorssaint-utils/tree/0f0fdd91eb80e509f737f2c4c1f8630b707f6537), reading the main code paths rather than every line.

| Part | What it does | Architectural note |
| --- | --- | --- |
| [TrayApp.cs](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/TrayApp.cs#L63), 927 lines | Builds every feature and owns the tray and settings UI | Wiring uses many constructor callbacks |
| [FeatureRegistry.cs](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/FeatureRegistry.cs#L29) | Creates, updates and disposes features | Every settings change notifies every running feature |
| [SettingsStore.cs](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SettingsStore.cs#L289) | One record of about 90 properties saved as one JSON file | Preferences and user content share a file |
| [DynamicIslandFeature.cs](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L270), 3,871 lines | Window, state, timers, media, calendar, camera and pages | More than 150 fields and a long manual teardown |
| [IslandTopBar.cs](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandTopBar.cs#L325), 1,014 lines | Menu bar, status icons, app menus | Refreshed by the Island's timer |
| Services such as window events, audio, sampler and input hooks | Wrap Windows APIs | Most consumers create their own instance or poll it |

### Keep these

- [UiaMenuProvider](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/MenuBar/UiaMenuProvider.cs) reads other apps' menus on a worker with a time budget and a cache.
- The [spring driver](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/Motion/SpringDriver.cs) stops listening for frames once motion settles.
- The [system sampler](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SystemMonitorFeature.cs#L81) runs off the UI thread and never overlaps itself.
- [Scrolling screenshot stitching](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/ScrollingScreenshot.cs) already matches row hashes in linear time and keeps only new rows.
- Tile timers mostly stop when their tile is hidden, and album art is decoded at 128 pixels.

### Where the documents and code disagree

| Document says | Code shows | What to trust |
| --- | --- | --- |
| The UI blueprint says no Mica or acrylic exists | [GlassHost](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/Material/GlassHost.cs#L88) applies both on Windows build 22621 and later | The audit section is out of date |
| The blueprint moves rectangular surfaces off layered windows | [Utility windows](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/UtilityUi.cs#L47) are still layered by default | Not finished |
| The blueprint says the Island window area shrinks after settling | The [window size is set once](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L230); only the shape inside resizes | Incorrect |
| The parity matrix asks to verify temperatures | CPU and GPU temperature are [always shown as unavailable](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandMetricDetailView.cs#L72) | No reader exists |
| The roadmap cites hosted checks | The repository has no test project and CI only builds | Treat those checks as unrepeatable for now |
| The parity matrix counts 80 features: 62 partial, 10 open, 6 platform, 2 excluded | My count against the Swift catalog matches | Correct |

The screenshots in `UI/` are labelled as the pre-overhaul baseline, so I used them for layout problems only.

## Resource problems, ranked

**The first five cost resources on a default install or on every copy and toggle.** The order is my judgement of likely impact, because nothing has been profiled. Line links point to the reviewed commit.

### Always on or very frequent

| # | Problem and evidence | When it runs | Fix |
| --- | --- | --- | --- |
| 1 | [33 ms pointer timer](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L64) that [reads cursor and layout](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L1393), up to 30 times a second | Island visible | Mouse enter and leave messages plus one-shot delays |
| 2 | [1 s refresh](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L1543) checks fullscreen, redraws the bar and activity strip, and [reads media](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandMedia.cs#L36) | Island enabled | Media and foreground events; clock ticks only on boundaries |
| 3 | The same tick [re-reads native app menus](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandTopBar.cs#L592) and builds a new list to compare | Top bar on, by default | Read on foreground and menu-change events |
| 4 | [Keyboard and mouse hooks install together](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/InputHookService.cs#L94), even for the keyboard-only [Windows-key menu](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandTopBar.cs#L689) | Default setup | Count subscribers per hook type |
| 5 | [One settings save](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/TrayApp.cs#L745) notifies all features, writes the file and rebuilds the tray panel and settings | Every toggle | Typed change sets, data binding, debounced writes |
| 6 | Clipboard [capture](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/ClipboardFeature.cs#L70) runs on the UI thread, then [the whole history is serialized, encrypted and rewritten](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/ClipboardVault.cs#L107) there | Each copy | One encrypted blob per item, written by a worker |
| 7 | The Island is a [layered window](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L230) of up to 668 × 392 units; the [music bars redraw every 33 ms](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandCompactMusic.cs#L210) | Animations and playback | Size the window to the visible shape; composition animation |

### While a feature is open or enabled

| # | Problem and evidence | When it runs | Fix |
| --- | --- | --- | --- |
| 8 | Switcher [lists all windows every 500 ms](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/AppSwitcherFeature.cs#L329) and [recreates every tile](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/AppSwitcherFeature.cs#L340) on change or search | Switcher open | Keyed updates from window events |
| 9 | Monitor [samples every metric every 2 s](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SystemMonitorFeature.cs#L81) with or without a viewer; [network details allocate afresh](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SystemSampler.cs#L94) | Monitor installed | Sample only requested metrics at their own rate |
| 10 | Audio state is polled at [800 ms to 1 s](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SoundFeature.cs#L178), listing devices and sessions again | Mixer, Control Center, volume cap | WASAPI notifications into one model |
| 11 | Agent activity [snapshots processes per name](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandAgents.cs#L288) and [re-reads log tails of up to 256 KB](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandAgents.cs#L359) | Every 5 s when enabled; off by default | File watcher, remembered offsets, one process snapshot |
| 12 | Quit protection [lists windows and resolves paths every second](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/QuitProtectionFeature.cs#L58) | Apps added to protection | Resolve once per new process on window events |
| 13 | Downloads [sort every file to keep six](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandDownloads.cs#L34) | Folder changes and every 30 s | Apply watcher changes to a cached top six |
| 14 | Command bar [rebuilds its app and file index on open](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/QuickToolsFeature.cs#L255) | Each opening | Keep an index and update it from watchers |
| 15 | Camera mirror [creates a new frame bitmap ten times a second](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DynamicIslandFeature.cs#L3177), about 230 KB each | Mirror open | Reuse one writeable bitmap and buffer |

## Target architecture

**One rule drives the design: nothing runs unless someone is watching its result.** Windows adapters raise events, shared models turn them into state, and views subscribe to that state.

&#91;embedded content: Proposed layers. Shaded boxes are the new shared services.\]

Split the project into `Dako.Core`, `Dako.Platform`, `Dako.App` and `Dako.Tests`. `Core` targets plain .NET with no WPF or Win32, so its logic can run in tests on any machine.

### Core classes

| New class | Responsibility | Replaces |
| --- | --- | --- |
| `Scheduler` | Priority queue of due jobs, one timer, grouped wakeups | Dozens of separate `DispatcherTimer` loops |
| `StateSource<T>` | Starts its adapter for the first watcher and stops after the last | Hand-written start and stop logic |
| `WindowCatalog` | Live map of window handle to window record, updated by one event hook | Separate foreground hooks and repeated enumeration |
| `ProcessCatalog` | Cached path, name and icon by process ID and start time | Repeated `MainModule` lookups |
| `AudioModel`, `MediaModel` | Devices, sessions and track state from Windows callbacks | Mixer, Control Center and tile polling |
| `MetricsHub` | One sampler per metric, each with its own subscribers and rate | The sample-everything monitor tick |
| `CalendarStore` | Parses a calendar once per file change and indexes it by day | Three independent calendar readers |
| `SettingsService`, `ContentStore` | Preferences apart from notes, shelf and snippets; background writes | One synchronous settings file |
| `HistoryStore` | Encrypted clipboard items stored separately | Whole-vault rewrite |
| `ActivityArbiter` | Ranks compact activities and publishes one result on change | The long `UpdateStrip` method |
| `InputRouter` | Reference-counted hooks that read immutable rules | Both hooks for any subscriber |

### Contracts

```csharp
public interface IScheduler {
    IDisposable Every(TimeSpan period, TimeSpan tolerance,
                      Func<CancellationToken, ValueTask> job);
    IDisposable At(DateTimeOffset due, Action job);
}
public interface IStateSource<T> {
    T Current { get; }
    IDisposable Watch(Action<T> changed);   // reference counted
}
public interface IFeature : IDisposable {
    void Start(FeatureContext context);     // context owns every subscription
    void Apply(AppSettings before, AppSettings after);
}
```

`FeatureContext` holds a disposable list and a cancellation token. This replaces long manual teardown methods and most revision counters.

### Splitting the Island

| Class | Owns |
| --- | --- |
| `IslandWindow` | Window handle, placement, display changes, shape and hit testing |
| `IslandStateMachine` | Hidden, collapsed, peeking, expanded and pinned states, with testable transitions |
| `ActivityArbiter` | Which compact activity wins, and for how long |
| `IIslandPage` | One class per page, with `Activate` and `Deactivate`; timers live only while active |
| `IslandMotion` | Springs and arrival effects |

### Threading rules

- The UI thread does layout and drawing only.
- A hook callback reads a prepared snapshot, decides, queues work and returns. Quit protection already follows this pattern.
- Disk, audio COM, accessibility and indexing each use a worker with a bounded queue.
- Models publish immutable records, and view models marshal them to the UI thread once.

### What to borrow from Vorssaint

Borrow the gating ideas and write them fresh in C#. Its [sampling policy](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Services/Metrics/MonitorSamplingPolicy.swift) gives each metric its own rate and wakes only as often as needed. Its [monitor](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Services/SystemMonitor/SystemMonitor.swift#L706) stops the timer when idle and allows 15% timing tolerance.

Its [feature runtime](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/App/FeatureRuntime.swift) never creates a switched-off feature, which Dako's registry already mostly matches. Vorssaint still polls in places, such as [fullscreen checks](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Services/Notch/NotchService.swift#L3771), but only while a setting needs them.

## Algorithm and memory changes

**The big wins come from doing less work, less often, and from allocating less.** Most collections here are small, so better big-O alone will not matter much. Costs per call to Windows, bytes copied and UI objects created matter more.

Symbols: W windows, F files, E calendar events, D days shown, n clipboard items (80 at most), B history bytes, b new item bytes, k results kept.

| Operation | Today | Target | Structure |
| --- | --- | --- | --- |
| Switcher window change | O(W) enumeration and O(W) new tiles | O(1) model update, one tile changed | `Dictionary<HWND, WindowRecord>` plus most-recently-used linked list |
| Switcher keystroke | O(W) new tiles and path lookups | O(W) filter, no new tiles | Cached search key and collection filter |
| Process path or icon | Process lookup on each request | O(1) after the first | Cache keyed by process ID and start time |
| Icon cache overflow | Clears all 128 entries | O(1) eviction of the oldest | Bounded least-recently-used cache |
| Clipboard duplicate check | Compares text or image bytes against up to n items | O(b) hash plus O(1) lookup | `Dictionary<ContentHash, ItemId>` |
| Clipboard save | O(B) serialize and encrypt on the UI thread | O(b) for the new item, in the background | Item blobs plus a small index |
| Clipboard search | Scans full text on each key, then sorts | Same bound, cancellable and debounced | Pinned and recent lists kept in order |
| Clipboard images | All full images held in memory | Thumbnails in memory, originals on demand | Byte-budget cache |
| Downloads scan | O(F log F) to show six | O(F log 6) first scan, then per-event updates | Top-k heap and path dictionary |
| Command bar query | O(F) filter and O(F log F) rank | O(F) filter and O(F log k) rank | `PriorityQueue` of the best k, prebuilt keys |
| Calendar views | Several readers re-check the file; day views scan all events | Parse once per change; O(D + shown events) render | `Dictionary<DateOnly, Event[]>` and sorted start times |
| Next-event countdown | O(E) scan on each strip update | O(log E) | Binary search on sorted starts |
| Agent logs | Re-reads and re-parses file tails | O(new bytes) | Offset per file, pooled buffer |
| GPU counters | New dictionary and strings each sample | Reused buffers | Cached instance names, `ArrayPool<byte>` |
| Top processes | Full sort to take five | O(P log 5) for P processes | Fixed-size heap |
| Pointer filtering | Every mouse event walks all filters | Skip move events no filter wants | Message mask per subscription |

### Allocation and rendering rules

- Reuse camera and preview bitmaps with `WriteableBitmap`.
- Parse each vector icon once, freeze it and share it. Download icons are currently rebuilt per use.
- Update existing controls through binding instead of clearing panels. This applies to settings, the switcher, calendar cards and search results.
- Virtualize long lists. Only the command bar [turns it on explicitly](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/CommandBarView.xaml#L162).
- Create hidden surfaces on first use. The tray panel is currently [built at startup](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/TrayApp.cs#L136).
- Rotate the [log file](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SettingsStore.cs#L325), which now grows without limit.

### The scheduler in short

Keep jobs in a .NET `PriorityQueue` ordered by due time, giving O(log j) insert and removal for j jobs. When the timer fires, also run jobs due within their tolerance. Cancel a job by marking it, and discard it when it reaches the front.

Build-time options such as ReadyToRun can be tried for startup time, with before and after measurements. Skip trimming, because the [.NET SDK disables it for WPF and Windows Forms](https://learn.microsoft.com/dotnet/core/deploying/trimming/incompatibilities).

## Vorssaint and macOS parity

**The main parity gap is depth and polish, because most features already exist in some form.** The [parity matrix](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/PARITY.md) covers all 80 IDs in the [Swift catalog](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Core/FeatureCatalog.swift): 62 partial, 10 open, 6 platform and 2 excluded. Partial means reachable, and I did not test how well any feature behaves.

### The 10 open features

Sizes are rough: S is days, M is one to two weeks, L is longer or uncertain.

| Feature | Windows route | Builds on | Size |
| --- | --- | --- | --- |
| Audio device priority | Apply your ordered list when devices change | `AudioModel` | S |
| Connected devices | Watch USB and Bluetooth device changes | `MetricsHub` | S |
| Accessory notices | Same watcher, with battery level where a device reports it | Connected devices, `ActivityArbiter` | M |
| Auto quit | After the last window closes, ask opted-in apps to exit; never force by default | `WindowCatalog` | M |
| Middle click | Link to the [Windows 11 touchpad tap option](https://www.windowscentral.com/software-apps/windows-11/how-to-customize-touchpad-settings-on-windows-11); a physical press needs raw touchpad input | `InputRouter` | S to L |
| Scroll zoom | Turn modifier plus wheel into Ctrl plus wheel; try injected pinch later | `InputRouter` | M |
| Screen region watch | Capture a region on a slow schedule, compare hashes, run OCR only on change | `Scheduler`, capture | M |
| Lyrics | Opt-in lookup, as Vorssaint does with [online providers](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Services/Notch/NotchLyricsService.swift); say that track details leave the PC | `MediaModel` | M |
| Playback queue | The current media integration has no queue; each player needs its own connector | `MediaModel` | L |
| Mascot | Composition animation, off by default | Island motion | S |

### Partial features with a gap visible in code

| Feature | What the code does | Better Windows route |
| --- | --- | --- |
| Live equalizer | Bar heights are [synthetic](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/IslandCompactMusic.cs#L210) | Loopback capture and a small FFT, only while visible |
| Volume mixer boost | Uses [session volume](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/AudioService.cs#L85), which stops at 100% | Prototype first: [process loopback](https://learn.microsoft.com/en-us/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params) needs build 20348, and capture-and-replay may fail; a driver-level effect is the other route |
| Screen recording | FFmpeg [`gdigrab` with CPU `libx264`](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/DesktopRecording.cs#L98) at 30 fps | [`ddagrab`](https://ayosec.github.io/ffmpeg-filters-docs/7.1/Sources/Video/ddagrab.html) frames into a hardware encoder, with today's path as fallback |
| Screenshots | [GDI screen copy](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/ScreenCapture.cs#L25) | Windows Graphics Capture, checked on HDR and mixed-scale displays |
| Typed snippets | Work [only on the US layout](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/SnippetsFeature.cs#L171) | Translate keys with the active layout and test dead keys |
| Command bar | Has [12 emoji](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/QuickToolsFeature.cs#L352) | Full emoji data, aliases and [query-based ranking](https://github.com/vorssaint/vorssaint-utils/blob/0f0fdd91eb80e509f737f2c4c1f8630b707f6537/Sources/Vorssaint/Services/CommandBar/CommandBarQueryMemory.swift) |
| CPU and GPU temperature | Always unavailable | Hide the row, or add an opt-in sensor provider after checking its driver and license |

### Platform and excluded items

| Item | Recommendation |
| --- | --- |
| File cut, paste and rename | Count Explorer's built-in behaviour as the equivalent |
| Desktop (Spaces) ordering | Low value; Windows virtual desktops do not behave like macOS Spaces |
| Fan control and extra brightness | Investigate only on hardware you own, and avoid shipping a kernel driver |
| Block unwanted music app launch | Low priority until you can reproduce the problem on Windows |
| Dock preview and click | Excluded since this app retired its dock; keep switcher previews |

Build parity in that table's order after the shared services exist. A new feature must subscribe to a model or the scheduler and may not add its own polling loop.

## UI upscale plan

**Build one design system in XAML, then rebuild each surface on it.** The look is currently spread across C# builders and several theme files, so polishing one screen does not carry to the others.

### What the code shows

| Area | Today | Target |
| --- | --- | --- |
| Color | Hard-coded color patterns appear in 57 C# files, including theme code; [two token families](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/Theme/Tokens.Dark.xaml) overlap | One role-based set, with no literals outside theme files |
| Type | 14 font sizes from 9 to 24 | Six styles, 11 minimum |
| Corners | 26 different literal radii | Five values |
| Contrast | Tertiary text is about 2.5:1 on the solid dark plate | At least 4.5:1 for readable text |
| Text scaling | Windows text size is [read](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/Theme/Environment.cs#L48), but I found nothing that applies it | All type styles scale |
| Language | English literals remain, such as ["Show top bar"](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/TrayApp.cs#L413) | Every visible string comes from resources |
| Icons | Own strokes, system glyphs, text symbols and inline paths mix | One original icon set at 16, 20 and 24 |

### Design tokens

| Token | Values |
| --- | --- |
| Font | Segoe UI Variable |
| Type styles | Caption 11, Body 13, Body strong 13, Title 15, Header 20, Display 28 |
| Spacing | 4, 8, 12, 16, 24, 32 |
| Radius | 6 control, 10 tile, 16 panel, 24 Island, full pill; inner radius = outer minus padding |
| Control height | 28 compact, 32 standard, 40 touch |
| Dark surfaces | Very dark plate about 90% opaque, raised layer as a faint white fill, solid fallback |
| Dark text | White at 90%, 65% and 50% |
| Accent and status | System accent, plus success, warning and danger roles |
| Springs | Keep today's [hover, press and select](https://github.com/VEDLEGENDARY/dako-utils/blob/bfc51a70f4ef6a9524fd091d8c22c01527d6eda0/src/Dako/Motion/Spring.cs) presets; add expand and collapse |
| Fades | 120 ms in and out for small items, 200 ms for panels |

Contrast over a translucent plate depends on what is behind it, so test over white, black and busy wallpapers. Light and high contrast themes use the same role names.

### Layout direction

&#91;embedded content: Wireframe with sample labels. It shows structure, not final styling.\]

### Surfaces, in build order

| Surface | Changes | Done when |
| --- | --- | --- |
| Component gallery | A debug window showing every control in every state and theme | New screens use only gallery controls |
| Menu panel and Control Center | Icon, label and state tiles; sliders; collapsible sections; user-defined order | Common actions need one click, with no form-like checkbox lists |
| Island | One header and tab row, a media hero, tile grid, designed empty and permission states | Pages share one layout and keep timers only while shown |
| Top bar | Fixed status order, consistent icon size, overflow for long menus | No clipping at 125% to 200% scaling |
| Switcher | Reused thumbnail tiles, clear selection ring, search and display filter | Selection moves without rebuilding tiles |
| Command bar | Grouped results, icons, shortcut hints and a row action menu | Fully usable by keyboard |
| Settings | Sidebar navigation, search, feature cards showing permissions and cost, dark title bar | Changing a value updates only its control |
| Clipboard | Card list with thumbnails, filter chips and a preview pane | Long histories scroll smoothly |
| Capture, editor and utilities | Shared window shell and toolbar | No separate theme files |
| First run | Choose features and grant access step by step; I found no such flow | Nothing intrusive turns on without a choice |

### Controls and structure

- Provide button, toggle, segmented control, slider, search field, pop-up button, list row, tile, card, section header, banner, empty state, progress and menu.
- Extend the existing `Controls/` classes and replace raw checkbox, combo box and button styling.
- Move layouts into XAML with view models and data templates. `CommunityToolkit.Mvvm` is an optional dependency for this.
- Split resources into color, type, metric, motion and control dictionaries.
- Add a test that fails when a color, size or radius literal appears outside them.

### Material, motion and accessibility

- Use non-layered windows with the Windows 11 backdrop for rectangular surfaces. Keep layered windows only where a custom outline requires them.
- Windows 11 native corners are smooth but offer little radius choice. Region clipping gives larger corners with rough edges, so compare both on screen.
- Animate position, scale and opacity. Avoid animating layout size every frame where a clip or transform will do.
- Honor reduced motion, reduced transparency and high contrast live.
- Give every control a name, a visible focus ring and a hit area of at least 32.
- Draw your own icons or use a set whose license allows it. Do not copy Apple or Vorssaint artwork.

## Phased execution plan

**Ship in small steps that each leave the app working.** Each row below is sized to be one task with its own check.

&#91;embedded content: Phases run in order. The UI track starts after the baseline.\]

### Phase 0: baseline and safety net

| ID | Task | Done when |
| --- | --- | --- |
| 0.1 | Decide the license and attribution | A license file exists and notices match where code came from |
| 0.2 | Record the baseline | Every scenario in the last section has saved numbers |
| 0.3 | Create `Dako.Core` and `Dako.Tests`; move pure logic | Continuous integration runs tests on every push |
| 0.4 | Cap and rotate the log | The log cannot exceed a set size |

### Phase 1: core services

| ID | Task | Done when |
| --- | --- | --- |
| 1.1 | `Scheduler` | Fake-clock tests prove grouping, cancellation and no overlapping runs |
| 1.2 | `FeatureContext` and `StateSource<T>` | A disposed feature leaves no jobs or subscriptions |
| 1.3 | `WindowCatalog` and `ProcessCatalog` | One foreground hook serves all consumers; each process path resolves once |
| 1.4 | `InputRouter` | Keyboard-only use installs no mouse hook |

### Phase 2: idle cost

| ID | Task | Done when |
| --- | --- | --- |
| 2.1 | Extract the Island state machine and `ActivityArbiter` | Transition tests pass and `UpdateStrip` is gone |
| 2.2 | Fit the Island window to its visible shape, then use pointer events | No 33 ms timer; hover delays behave as before; clicks beside the shape reach apps |
| 2.3 | Move media, fullscreen, downloads, calendar and menu reads to events | The 1 s catch-all refresh is gone; clocks wake only while shown |
| 2.4 | Change the top bar to subscribe to models | The bar no longer depends on the Island timer |

### Phase 3: data and memory

| ID | Task | Done when |
| --- | --- | --- |
| 3.1 | `SettingsService` and `ContentStore` with migration | One change writes once and redraws one control; an old file loads intact |
| 3.2 | `HistoryStore` with migration | No clipboard disk or encryption work on the UI thread; a damaged blob loses one item |
| 3.3 | `MetricsHub` and `AudioModel` | No sampling without a subscriber and no audio polling |
| 3.4 | Keyed switcher with pooled tiles | Only changed windows create or update tiles |
| 3.5 | Incremental agents, downloads, calendar and search index | Unchanged files are not read again |
| 3.6 | Reused camera frames and hardware recording path | One bitmap per camera session; recording falls back cleanly |

### UI track

| ID | Task | Done when |
| --- | --- | --- |
| A.1 | Tokens, type styles and literal-value test | The test passes for new code and lists remaining old files |
| A.2 | Control library and gallery | Each control is checked in dark, light and high contrast |
| B.1 | Menu panel and Control Center | Meets the surface table; keyboard and screen reader pass |
| B.2 | Island and top bar | Checked at 100%, 150% and 200% scaling on two displays |
| B.3 | Switcher, command bar and clipboard | Meets the speed targets below |
| B.4 | Settings, utility windows and first run | Old theme files are removed |

### Phase 4: parity

| ID | Task | Done when |
| --- | --- | --- |
| 4.1 | Audio priority, connected devices, accessory notices | Plug, unplug and sleep cases pass |
| 4.2 | Live equalizer, region watch, scroll zoom, auto quit | Each costs nothing measurable when off |
| 4.3 | Lyrics, queue research, mascot | Network use is disclosed and optional |

### Starting targets

These are goals to confirm after the baseline, not measurements.

| Measure | Target |
| --- | --- |
| Idle with default features | No app timer faster than once a second; average CPU under 0.5% of the machine over 10 minutes |
| Memory over 8 hours | No steady growth; set the ceiling from the baseline |
| Switcher and command bar | First usable frame within 100 ms |
| Copy handling | Under 10 ms of UI-thread time |
| Disabled feature | No timers, hooks, watchers or objects kept |

## Measurement, tests and limits

**Measure on your Windows PC before changing anything, then repeat the same runs after each phase.** Use a Release build, the same machine and the same power mode.

### Scenarios

| Scenario | Record | Tool |
| --- | --- | --- |
| Idle, default features, 10 minutes | CPU, wakeups, private memory | Windows Performance Recorder and Analyzer |
| Music playing with the Island visible | CPU, GPU, frames | Windows Performance Analyzer, Task Manager |
| Switcher with 30 windows | Time to first frame, allocations | PerfView |
| Copy 20 items, including large images | UI-thread stall, bytes written | PerfView |
| Mixer and system monitor open | CPU, allocation rate, garbage collections | `dotnet-counters` |
| Screen recording for 5 minutes | CPU, GPU, dropped frames | Task Manager and FFmpeg output |
| 8-hour soak with sleep and wake | Memory, handles, GDI objects | Task Manager, VMMap |

### Tests to add first

- Scheduler timing with a fake clock.
- Island state transitions and activity priority.
- Settings and clipboard migration, including damaged files.
- Calendar recurrence and time zones, download ranking and the process cache.
- A manual checklist for mixed scaling, fullscreen apps, sleep, high contrast and keyboard-only use.
