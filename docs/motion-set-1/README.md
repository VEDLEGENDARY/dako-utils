# Dako Set 1 motion benchmark

December 1, 2026. Windows 11 build 26300, Intel Arc graphics, 120 Hz display, .NET 8 Release builds and PresentMon 2.6.0. Baseline is `b453344`. The candidate captures were taken during Set 1 verification. The harness opens the real overlays in an isolated Dako profile. It uses 20 pinned Island expand/collapse cycles, a 60-second synthetic playback session, 30 synthetic switcher windows alongside the desktop's existing windows, a calculator query entered character by character, and the radial menu's slot enter handler.

| Scenario | PresentMon baseline p50 / p95 / p99 ms | Baseline dropped | PresentMon candidate p50 / p95 / p99 ms | Candidate dropped | WPF callback p95 ms, baseline → candidate | Process CPU s, baseline → candidate |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Island expand/collapse ×20 | — | — | — | — | 25.83 → 28.54 | 10.31 → 7.72 |
| Island with music, 60 s | — | — | — | — | 31.54 → 27.19 | 5.58 → 5.05 |
| Switcher | 9.72 / 499.77 / 499.77 | 1 | 16.38 / 476.40 / 512.91 | 2 | 38.60 → 30.97 | 2.61 → 3.31 |
| Command bar | 118.37 / 291.84 / 291.84 | 0 | 8.43 / 109.78 / 254.84 | 3 | 53.04 → 44.72 | 2.94 → 3.30 |
| Radial menu | — | — | — | — | 32.51 → 21.30 | 1.58 → 2.83 |

A dash means PresentMon reported zero process presents. The WPF callback CSVs record dispatcher render cadence, which serves as a separate signal for the layered windows. The probe's render subscription can itself keep frames flowing. Process CPU is consumed CPU time over the capture wall time. Check `WallMs` before comparing CPU samples, especially in the switcher run. The non-layered windows emitted few process presents and those intervals include idle gaps. [PresentMon console metrics](https://github.com/GameTechDev/PresentMon/blob/v2.6.0/README-ConsoleApplication.md)

Set 1 finding 5 overlooked the original IslandRollingDigits control. It already drove the timer, calendar and system tiles at the baseline. P1 generalized it into RollingText.

## Acceptance checks

- **I1** The matched follow-up Island run reduced the content plate's size changes from 2,047 to 40 across 40 motion legs. CPU went from 10.34 s to 7.67 s. Callback p95 went from 24.05 ms to 25.02 ms in the follow-up. A prior pair measured 25.83 ms versus 23.35 ms. The layout result reproduced and the p95 target remains unmet.
- **I2** The 60-second shape fixture ran 100 split and merge legs. From leg 20 to 100, private bytes ranged from 104.7 MB to 109.3 MB and landed at 104.7 MB. Managed bytes stayed around 3.48 MB after collection. The soak exercised the reusable outline directly.
- **L1 and I4** The contrast audit checks light and dark palettes across black, white and saturated samples with peak grain and sheen. The moving-sheen fixture added 1.20 s CPU over roughly 6.74 s on this run. WPF callback p95 went from 22.31 ms to 23.04 ms. The 60-second music rows include the reactive equalizer and the normal Island UI.
- **S1** The command-focus fixture recorded 126 ms and 1,901 ms to WPF keyboard focus with a laid-out search box in two follow-up builds. The 100 ms target remains unmet in those runs. Displayed-frame latency remains unverified.
- **S2 and S3** DWM thumbnails are synchronized from WPF geometry changes and release their frame subscription when motion ends. The trace did not establish displayed thumbnail lag. Radial dispatch-to-highlight was 2.66 ms for one synthetic routed pointer event. It excludes device and display latency.
- **M2 through S4** Release tests cover Full, Calm and Off driver behavior, representative Gallery controls and the high-contrast palette. A full manual pass of every control, wallpaper and keyboard path was outside the measured runs.

## Reproduce

Build Dako and the benchmark in Release. Pass the desired build's `Dako.dll` and `MotionBench.exe` to `packaging/Measure-Motion.ps1` with a fresh output directory and the PresentMon console executable. Run baseline and candidate serially on the same desktop. The script takes scenarios through `-Scenario`. The default covers G2. Additional scenarios are `split`, `sheen-control` and `sheen`. Raw process and WPF CSVs accompany this report. Composition is documented separately in [R1](Composition.md).
