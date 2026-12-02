# Set 2 verification

December 2, 2026.

| Area | Evidence |
| --- | --- |
| Motion and palettes | The Windows suite renders six software PNGs at 96 DPI for the dark and high-contrast palettes and the three motion levels. The fixture lays out real toggles and module sliders and sets the same attached state brush roles used by interactive templates. WPF-bound keyframe tests sample all six motion tokens. Run `packaging/Update-MotionGoldens.ps1` to refresh the PNGs deliberately. |
| Shared UI | Direct brush setters were removed from state triggers. WPF trigger conditions resolve the attached state values and continue to handle the remaining visibility, dimensions and keyboard states. A source audit rejects new direct brush triggers and literal labels passed to UtilityUi. The utility windows share XAML chrome. Their bodies still have feature-specific code. |
| Utility strings | The English resource supplies fallback text for keys listed in [translation coverage](Utility%20string%20translation%20coverage.md). The automated suite checks representative keyboard and automation paths. A full before-and-after UI Automation dump for all eight utilities is still pending. |
| Notifications and rich lists | The Windows suite checks that an unchanged notification group retains its visual, a filtered list retains its keyed item and data source, and unknown provider text stays out of the agent UI. The 1,000-item dropped-frame trace and physical touch flick check are pending. |
| Capture and camera | The capture selection keeps a frozen screenshot and crops the chosen physical rectangle. The ornament and flight render separately. This machine exposed one 2048 × 1280 display and no camera device. The 4K multi-monitor trace, fixed-image byte comparison and 24 fps camera measurement remain pending. |
| System traces | The local gate checks recorded thresholds. WPR system trace setup was denied for DWM and GPU, so displayed thumbnail lag and the compositor percentiles remain unavailable. The measured command bar presentation phase still varies above and below the target. |

The visual fixture applies hover, focus and press brush roles directly to its offscreen sample. Keyboard and pointer interaction are exercised separately by the application paths and tests.
