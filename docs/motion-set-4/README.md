# Dako Set 4 verification

## Manual and accessibility evidence

The [manual checklist](../manual-verification.md) has result slots for compositor tracing, tiling at 60 and 120 Hz, the hand-off filmed at 240 fps, recording exclusion, dialog behavior while recording, mixer overhead, multi-monitor 4K capture, camera throughput and translation review. These checks still require the appropriate session or hardware. The existing Composition result remains open.

The UI Automation fixture compared sixteen named utility surfaces against Set 3, including the screenshot editor and both Quick Tools editors. The keyboard-focusable trees matched in all sixteen. The Displays monitor plate was an intentional Set 3 change and is present on both sides of this comparison. The report covers these fixture entry points. Secondary dialogs and translation drafts still need human review. [UI Automation summary](utility-automation-summary.csv) · [Translation status](../Utility%20string%20translation%20coverage.md)

## Client-side checks

- **Motion goldens** The documented update command renders a fake-clock contact sheet for the moving selection pill, rolling digits, Island outline and projected tiling rectangle. Existing settled screenshots remain separate. A deliberately changed Glide response fails the in-flight check.
- **Colors** The literal ratchet now covers RGB, ARGB and scRGB conversions. It lists 26 remaining conversions outside theme definitions and ScreenshotEditor pixel work. The migrated Island ink, surface, data and status colors resolve through theme tokens.
- **Dialogs** Confirmations await modeless sheets. Cancel is the safe default and Escape dismisses the sheet. Errors use a non-activating notice anchored near the Island or tray. There is one native startup failure exception. The live recording and dialog check remains in the manual checklist.
- **Settings and permissions** The row schema renders typed controls and carries searchable metadata. Command-only feature pages and shared toggles use it. Settings search can use row metadata and the previews can be changed without writing live settings. The older feature layout builders still need a full migration. The privacy guide checks access only while visible. Windows reports grant status where the capability API supports it. [Windows capability status API](https://learn.microsoft.com/en-us/uwp/api/windows.security.authorization.appcapabilityaccess.appcapability.checkaccess)
- **Level and speed feedback** Dako level changes share a coalesced HUD and the Island controls use ModuleSlider. Windows volume keys retain their existing path. Speed-test throughput drives the active needle and sample history; cancel remains available during the test.
- **Music and calendar** The expanded music page and music card share the seek control. The progress scheduler runs only for visible, playing media. Month views reuse the same 42 day cells. Compact calendar marks use fades and live event ink instead of rebuilding their brushes.
- **Tiling** The cover skips duplicate pixel positions and letterboxes the thumbnail to preserve its aspect ratio during motion. Existing fallback conditions remain. Frame pacing and hand-off comparisons are pending, and the cross-monitor path still places the window immediately.
