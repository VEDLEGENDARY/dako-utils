# Set 1 acceptance gate

Run the benchmark on the local Windows desktop with `-Gate` to compare against the limits in `packaging/MotionGate.json`. Use the same monitor mode, workload and host as the reference captures. Hosted CI runs the deterministic test suite. It lacks the dedicated 120 Hz desktop display and GPU needed for the benchmark.

The gate treats missing measurements as failures. The Island uses the repeatable WPF callback and plate-size signals until a DWM trace is available. The switcher retains the one-frame displayed-thumbnail limit. The command metric measures keyboard focus and usable search layout as a proxy for the first usable frame. The radial limit is one frame at 120 Hz for the synthetic routed input measurement.

Raw Set 1 captures are preserved in dako-motion-set-1-traces.zip, SHA-256 0A07DF5AB4DD389FFAEE65EEFFFA759071B3D70BB6DC143AD451172C9EE483E5. Git keeps the summary CSVs and reproduction instructions.

## Command bar focus follow-up

Two fresh Set 2 fixture processes measured 316.33 ms and 91.34 ms. View construction stayed between 19 and 21 ms and configuration between 10 and 13 ms. Presentation, which includes Show, first layout and activation, was 283.22 ms and 58.40 ms. This locates the spread in the presentation phase. The samples do not isolate which Windows operation caused the delay, and the 100 ms gate still fails on the slower run.

## Release inventory

On December 2, 2026, the upstream repository advertised no Git tags and the public GitHub releases endpoint returned no releases. The published branch history still contains the earlier Island motion files. Build current distributable packages from a revision containing the MIT replacement. This inventory covers the repository's published tags and releases.
