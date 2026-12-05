# Motion Set 5

## Stack landing

Sets 1–4 were landed in order by fast-forwarding `main` through the seven verified review heads. All seven pull requests report merged, and the original commits were preserved. The `dako-motion-baseline` tag identifies `b453344`, the last commit before Set 1. [Baseline tag](https://github.com/VEDLEGENDARY/dako-utils/tree/dako-motion-baseline)

The remaining hardware and human acceptance checks are tracked in the [manual verification checklist](../manual-verification.md). They remain open while Set 5 proceeds.

## Hold-to-quit feedback

The live hold overlay displays a ring around the target application's icon. Full motion rewinds from the displayed position on release and pulses once on completion. Calm closes on release without a rewind, and Off uses a static waiting ring. The visual update shares the motion clock, and fullscreen holds use a single deadline without opening an overlay. The 650 ms hold duration and the existing shortcut validation are preserved.
