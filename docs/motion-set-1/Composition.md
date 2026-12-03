# R1 Windows Composition decision

**No-go for migrating the Island body in Set 1.** Keep the render-only WPF implementation. The composition probe could create a desktop target and complete 40 compositor scale and offset spring legs on both tested HWNDs. Neither process trace emitted a present during the capture. The result establishes hosting and animation API availability and leaves displayed latency, airspace, hit testing and backdrop appearance unverified.

| Host | Composition target | Host backdrop / system acrylic return | CPU time over capture | Process presents | p50 / p95 / p99 |
| --- | --- | --- | ---: | ---: | --- |
| Dedicated non-layered HWND | Created | 0 / 0 | 0.50 s over 28.61 s | 0 | — |
| WPF layered HWND | Created | 0 / 0 | 0.48 s over 28.68 s | 0 | — |
| WPF Island candidate | WPF render clip | Existing WPF host | 7.67 s over 26.78 s | 0 | — |

The prototype creates a host backdrop brush, asks DWM for acrylic, starts independent scale and offset springs, applies an implicit opacity animation and moves a point light on pointer input. CPU reflects the prototype's simplified visual tree. The production Island also lays out and draws interactive content, so the CPU rows cannot establish an equivalent-work speedup.

A body-only migration would need one composition target per Island window, DPI-aware mask and footprint updates, coordinated Z-order and clipping with WPF content, and a matching hit-test region. The dedicated HWND also needs click-through bounds and explicit placement across monitors. Verify native output with a compositor trace that includes DWM along with an airspace and accessibility pass before changing the production host. [Microsoft WPF Visual Layer interop](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/ui/using-the-visual-layer-with-wpf)

## Set 2 ETW follow-up

The local Windows Performance Recorder exposes both the GPU and DesktopComposition profiles. On December 2, 2026, the GPU profile failed to enable system performance profiling policy (`0xc5585011`) and DesktopComposition returned access denied (`0x80070005`). This session could not collect the system-wide DWM events required to report displayed frame intervals or composition cost. The three displayed-frame percentiles remain unavailable. [Windows Performance Recorder command-line options](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/wpr-command-line-options)

## Set 3 follow-up

A new attempt to start Windows Performance Recorder with DesktopComposition in this session returned access denied, `0x80070005`. The session could not collect the DWM events needed to report displayed-frame percentiles or composition cost for the WPF Island, composition prototype, and switcher. The thumbnail-lag result stays unavailable. Keep the Island on WPF while these metrics are unavailable.

The Sets 1–4 follow-up reproduced `0x80070005` with `Performance Log Users` enabled in the current token. The tiling probe captured window-position message intervals in the same session. Displayed-frame percentiles and thumbnail lag still require a compositor trace.

Run `packaging/Measure-Composition.ps1` with the PresentMon console executable and the Release build of `packaging/MotionBench`. The recorded summary is in the `composition` folder.
