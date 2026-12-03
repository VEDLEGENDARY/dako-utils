# Manual verification

Record the Dako commit, Windows build, GPU, monitor modes, camera model and evidence directory. Leave unavailable results open.

| Check | Run | Result | Evidence |
| --- | --- | --- | --- |
| Graphics trace | Open Terminal as Administrator, or use an account in Performance Log Users after signing out and back in. Run `wpr -start DesktopComposition -filemode`. Run the same Island, composition and switcher workloads in the motion benchmark. Stop each trace with `wpr -stop <scenario>.etl`. If policy still refuses the profile, try PresentMon from the elevated terminal and retain its output. Report displayed p50, p95, p99, DWM cost and thumbnail lag in frames. Record unavailable metrics explicitly and update the Composition decision when the trace supports it. | Pending | |
| Tiling pacing | Repeat ten flights at 60 Hz and 120 Hz. Record cover position updates per second and displayed frame intervals. Include a cross-monitor move, a chained half-to-quarter move and the elevated, fullscreen and unsupported-window fallbacks. | Pending | |
| Tiling hand-off | Film the same workload at 240 fps. Step through the last thumbnail frame and first live frame. Record any duplicated window, blank frame, size snap or visible flash. Repeat in Calm and Off. | Pending | |
| Recording exclusion | Keep the toolbar, Island, thumbnails and click ripples visible during a short recording. Inspect the exported video frame by frame. Repeat with each available backend and click feedback explicitly opted in. Record which overlays appeared. | Pending | |
| Recording while a sheet is open | Open a non-destructive confirmation during a recording. Wait at least five seconds, cancel, and compare the pill elapsed time with a stopwatch. Repeat with keyboard input in Full, Calm and Off. | Pending | |
| Mixer overhead | Play a repeatable audio fixture. Record Dako CPU and allocations for one minute with the mixer visible, then one minute hidden. Record the workload, sample tool and both measurements. | Pending | |
| 4K multi-monitor capture | Use a 4K monitor and a second monitor. Drag the selection and loupe across scales and verify physical crop bounds and exclusion. Record frame intervals and save a screenshot or trace. | Pending | |
| Camera throughput | Use a camera offering 30 fps. Time 30 seconds of the visible and hidden preview. Record delivered frames per second, CPU and time to resume. Compare visible throughput with the 24 fps target. | Pending | |
| Translation review | Ask fluent German, Spanish and French reviewers to check the utility drafts in the window context, then record reviewed and remaining draft counts per locale. | Pending | |

See [the composition decision](motion-set-1/Composition.md) and [Set 3 evidence](motion-set-3/README.md).
