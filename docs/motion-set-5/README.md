# Motion Set 5

## Stack landing

Sets 1–4 were landed in order by fast-forwarding `main` through the seven verified review heads. All seven pull requests report merged, and the original commits were preserved. The `dako-motion-baseline` tag identifies `b453344`, the last commit before Set 1. [Baseline tag](https://github.com/VEDLEGENDARY/dako-utils/tree/dako-motion-baseline)

The remaining hardware and human acceptance checks are tracked in the [manual verification checklist](../manual-verification.md). They remain open while Set 5 proceeds.

## Hold-to-quit feedback

The live hold overlay displays a ring around the target application's icon. Full motion rewinds from the displayed position on release and pulses once on completion. Calm closes on release without a rewind, and Off uses a static waiting ring. The visual update shares the motion clock, and fullscreen holds use a single deadline without opening an overlay. The 650 ms hold duration and the existing shortcut validation are preserved.

## Source audits

The new audits parse C# syntax and XAML. They track visible property strings, named brushes other than `Transparent`, and files that invoke the old utility control factories outside `SettingsSchema`. Each uses an exact per-file count so the recorded allowance must shrink as the legacy code is updated. Temporary C# and XAML fixtures verified that the audits reject new literal labels and named brushes. The C# fixture also verified rejection of a new file with an inline builder.

| Audit | Before | Current |
| --- | ---: | ---: |
| Visible string assignments | 178 | 164 |
| Named brush uses | 10 | 3 |
| Files with inline utility builders | 34 | 27 |

The wallpaper messages, menu search prompt, capture selection hints and Media Tools cancel label now use localized resources. Clipboard and Scratchpad splitters and the mixer volume readout use palette resources. Input exclusions and System Monitor's Copy Local IP action use the shared settings schema.

## Settings and utility follow-up

Shortcut settings, command shortcuts, radial profiles, onboarding actions and the update action use shared settings controls. The inline builder count is now 27 files. The Set 5 target is fewer than 10. The Permissions page already reports the features that use a capability and grants with no current consumer.

Dynamic Island is split by responsibility. Its largest source file is 589 lines, and the Island source audits retain or reduce their previous allowances.

- Capture uses one overlay for area and point selection. The live keyboard fixture checked capture exclusion, Escape, arrow movement and byte-exact area and point results.
- Cleaner and Port Manager use keyed, virtualized lists. The 1,000-row fixture realized at most 20 containers. A regression check covers extended selection when row instances and order change.
- Cleaner scans, WinGet, Media Tools, Disk Images and the Island speed test share progress presentation. WinGet queries and storage inspections can be canceled. Package changes and disk mount or eject finish under Windows control.
- Menu Help and the command bar share menu path and shortcut chips. Setup resumes its saved step, features, motion mode and setup language. The permission guide closes during setup, and the release digest is recorded after it is displayed.

## Accessibility comparison

The UI Automation comparison used the landed Sets 1–4 build as its baseline. Cleaner, Disk Images, Media Tools, Package Manager, Command Shortcuts, Radial Profiles and Dynamic Island Settings matched. Port Manager now exposes each visible endpoint's label in UI Automation and fits fewer rows because each row shows a process name and state. The first-run window adds one focusable language menu.

## Motion comparison

On the local desktop, the music gate passed at 24.07 ms WPF callback p95 and the command-bar gate passed at 81.36 ms to focus. The first Island run measured 24.53 ms callback p95 and 40 content-plate size changes. A paired rerun measured 33.57 ms and 40 changes on the landed main build, then 25.29 ms and 41 changes on Set 5. The Island gate remains open against its limits of 24.05 ms and 40 changes. PresentMon captured no Island or music process presents, so the WPF callback measurements do not establish displayed frame timing.
