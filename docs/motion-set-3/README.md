# Dako Set 3 verification

December 2, 2026.

## C1 and C5 — Graphics and hardware

Windows Performance Recorder returned `0x80070005` when starting DesktopComposition. Displayed frame percentiles, composition cost and switcher thumbnail lag remain unavailable. The Island stays on WPF. The session exposes one display below 4K and no camera device, so the multi-monitor capture and camera throughput gates remain unmeasured. The capture toolbar, countdown, recording presence and thumbnail windows use the existing capture exclusion path. A hardware recording check is still needed. [Composition decision](../motion-set-1/Composition.md)

## C2 — Command bar

| Sample set | Summons | Keyboard focus p95 | Show duration p95 | Loaded p95 from command | ContentRendered p95 from command | Activate duration p95 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| First summons in fresh processes | 20 | 112.75 ms | 69.08 ms | 68.30 ms | 132.76 ms | 0.23 ms |
| Later summons in one process | 20 | 33.25 ms | 25.01 ms | 21.89 ms | 49.25 ms | 0.19 ms |

The measured gap is concentrated in first-show, layout and rendering. Activation stayed below 0.3 ms at p95 for both groups. The measurements cover Show including backdrop initialization and do not isolate the backdrop cost. Warm focus meets the 100 ms target. The cold regression budget is 125 ms for this fixture. These runs did not need a pre-created window.

Run `packaging/Measure-CommandSummons.ps1 -Gate` with the built benchmark, Dako DLL and an empty output path. [Samples](command-samples.csv)

## C3 and C4 — Templates and utilities

The regression fixture drives WPF's read-only control state properties through a test-only helper. Nine PNGs cover dark, light and high contrast across Full, Calm and Off, and the first three springs have a frame CSV. The snapshot includes real toggle, button, slider, selection, list, search and popup templates, a progress bar, and the Island body. Use `packaging/Update-MotionGoldens.ps1` to update the files. The fixture captures settled visual states. Changing the toggle's hover resource failed the pixel comparison, and restoring it passed.

The utility path uses the shared XAML frame. All 151 prior utility keys have drafts in de, es and fr. Seven actual utility windows were compared with Set 2. Six preserved the keyboard-focusable tree. Displays added one keyboard-focusable monitor plate (`\\.\DISPLAY1 · 2560 × 1600`). The other utility dialogs still need full comparisons. [UI Automation summary](utility-automation-summary.csv) · [Translation status](../Utility%20string%20translation%20coverage.md)

## T1 through T9 — Implementation checks

- **Window tiling** The cross-process cloak probe returned `0x80070005`, and the fixture remained uncloaked. Full uses a DWM thumbnail cover and an origin mask. Calm shows the target outline. Off, elevated apps and unsupported thumbnail cases keep the immediate placement path. The visible hand-off still needs a live flicker check. [DWM thumbnail API](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmregisterthumbnail)
- **Mixer and tray** The mixer keeps controls keyed by app and retains its existing grouped app volume and mute behavior. Reserved session meters are refreshed when the session topology changes and sampled from the visible panel. The loudest-app reorder glides in Full. Tray tile styles share XAML, and brightness rows reconcile by display. Live mixer allocation and CPU budgets were not profiled.
- **Recording** The toolbar uses a segmented mode selector. Recording shows a countdown, elapsed-time pill, stop glyph, and a peak reading from the recorded microphone track. The compact Island offers a Stop action during recording. Click feedback is excluded by default and the toolbar can opt it into capture. Actual recording overhead and exclusion across capture backends remain unmeasured.
- **Graphs and displays** Graphs scroll cached geometry and show a peak and scrub value. The five data inks use palette tokens. Tests cover rotated, left-of-primary and above-primary layouts. The map retains the keyboard list and uses the existing brightness and volume calls.
- **Compact marks and reorder** Partner marks crossfade with a Full-only spring offset. Calendar color uses ColorSpring. The editor moves cards during a captured pointer drag and retains menu reordering. The activity picker uses the shared spring driver and is out of the motion literal list.
- **Theme ink** The literal brush audit leaves the two screenshot editor brushes used over arbitrary image pixels. Graph ink has dark and light contrast checks, and high contrast uses the system foreground.
