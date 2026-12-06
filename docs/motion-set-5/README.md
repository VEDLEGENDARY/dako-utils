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
| Visible string assignments | 178 | 167 |
| Named brush uses | 10 | 3 |
| Files with inline utility builders | 34 | 32 |

The wallpaper messages, menu search prompt, capture selection hints and Media Tools cancel label now use localized resources. Clipboard and Scratchpad splitters and the mixer volume readout use palette resources. Input exclusions and System Monitor's Copy Local IP action use the shared settings schema.
