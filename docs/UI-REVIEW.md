# Avalonia UI/UX review and migration

> **Historical Windows UI review, recorded through 2026-12-02.** Each section describes its own migration/refinement run, not a fresh audit of the current application. Original product names, executable paths, measurements and evidence counts are preserved. Later sections supersede earlier layout, palette and motion observations; a limitation in one run is not automatically a limitation in every later run.

See the [documentation index](README.md) for current usage and [Verification](verification.md) for the consolidated platform matrix, later cable/localization checks and outstanding gaps. Windows and Linux platform backends now exist, but Linux native runtime/UI/device validation remains blocked and unverified. None of the Windows screenshots or UI Automation results below establishes Linux behavior. Screenshots under ignored `artifacts/` are local historical evidence, not bundled documentation assets.

## Scope and coverage

Reviewed the seven Osiris application pages and their shared lifecycle: Overview, Mouse settings, App profiles, Battery history, Input tester, Diagnostics, and Preferences. This migration moved the visible application from WinForms to Avalonia 12.2.1 / .NET 10 Windows x64, using Fluent controls and a shared code-built `Ui` layer. At that milestone, device protocol, monitor ordering, profile state-machine semantics and persisted data contracts remained in their existing implementations. Standalone investigation tools retained WinForms; the application retained only an invisible WinForms NativeWindow for Raw Input. Subsequent platform extraction separated Windows Raw Input from Linux evdev; this review did not exercise that Linux backend.

Repository guidance found at the time: README and the capability ledger. No separate AGENTS.md, CLAUDE.md, CONTRIBUTING.md or design-system convention file was present in the project.

| Domain | Evidence inspected | Result |
| --- | --- | --- |
| Accessibility | Explicit hardware field names, UI Automation tree, modal cancellation, native control patterns, persistent notifications | Naming and state-cue findings addressed; full screen-reader and keyboard-only traversal not verified |
| Layout | Original fixed 1020×790 minimum; all seven runtime pages at normal and 420×680 window size | Wrapping/scrolling layouts; compact navigation; profile save footer remains visible |
| Writing | Hardware confirmation, discard, profile save, error recovery, offline/last-known text | Verb-first confirmation actions and explicit scope/recovery text |
| Typography | Shared Segoe UI, heading/body/caption roles, wrapping long warnings and IDs | Consistent scale; exact 200% text scaling not verified |
| Colors | Original amber stage pair measured; shared replacement foreground/background pairs computed | Amber small-label failure removed; shared text pairs pass 4.5:1 |
| UI polish | Fluent form controls, grouped cards, selected navigation and stage labels | Shared surfaces and spacing; platform focus/hover styles retained |
| Motion | Application UI construction and timer-driven updates | No custom movement/scale transitions added; live readings and timeline/history viewing have pause controls |

## Findings and changes

Original locations below describe the pre-migration source, not current line numbers.

| Severity | Domain | Location | Before | After | Why |
| --- | --- | --- | --- | --- | --- |
| HIGH | Colors | Former MainForm.cs:702–709; ModePalette.cs:12 | White small text on stage-4 amber: 4.25:1 | Overview uses a text-labeled Active stage and teal/white pair at 7.32:1 | Small stage text failed the 4.5:1 threshold; physical stage colors remain in the tray |
| MEDIUM | Layout | Former MainForm.cs:84,218–220,233; ProfileEditor.cs:29–35 | 1020px minimum width and fixed text/form dimensions | Scrollable/wrapping pages; wide navigation buttons and narrow selector | Original structure could not fit narrow windows |
| MEDIUM | Accessibility | Former MainForm.cs:350–360 | Hardware numeric/combo fields without explicit accessible names | `Ui.Field` assigns each field its visible label as its automation name | Hardware edits need unambiguous names |
| MEDIUM | Writing | Former MainForm.cs:755–758 | Generic OK/Cancel hardware write prompt | “Write settings” / “Cancel”, actual requested values, persistence and recovery warning | Makes the accepted action explicit before device mutation |
| MEDIUM | Layout | Profile editing flow | Save action below a long editor | Persistent save/status footer with independently scrolling editor | Save remains reachable without traversing every mapping field |
| MEDIUM | Accessibility | Former BatteryHistoryView.cs:263–270 | Charging chart distinctions depended on color | Shape distinction and textual chart summary | Meaning does not depend on color perception |
| MEDIUM | Typography | Former BatteryHistoryView.cs:34–42,60–65 | Fixed-height/ellipsized error content | Auto-sized wrapping errors | Recovery details must remain readable |
| LOW | UI | Former ProfileEditor.cs and BatteryHistoryView.cs | Rigid grid layouts and compressed session columns | Stacked labeled groups and session rows | Reduces scanning and clipping pressure |

## Color measurements

Computed sRGB relative-luminance contrast, not estimates from screenshots. These cover shared text roles, not every Fluent system control state.

| Pair | Ratio |
| --- | ---: |
| Body #1F2D3D / white | 13.99:1 |
| Secondary #526174 / white | 6.32:1 |
| Secondary #526174 / page #F3F6FA | 5.83:1 |
| White / accent #145E71 | 7.32:1 |
| Warning #805200 / white | 6.72:1 |

## Verification

- `build.ps1 -NoDeploy`: application, regression runner and capture tools compile with zero warnings/errors.
- `verify.ps1 -NoBuild`: protocol, notification ordering, mapping state, history persistence, diagnostics redaction and input-state regressions passed on .NET 10.
- Real UI Automation: all seven pages opened and captured at normal and 420×680 window sizes. Screenshots retained under ignored `artifacts/avalonia-*.png`.
- Input tester registered and stopped when navigating away. This automated scenario observed no physical target input; it proves lifecycle, not button/wheel delivery.
- Live pause changed the actual application state; manual refresh worked; live updates were restored.
- Hardware editor changed a local DPI value, acknowledged risk, opened the value-bearing confirmation, then cancelled. Discard/reload restored the editor. No hardware write was accepted.
- Profiles were saved with their original enabled state. Clear-history confirmation was cancelled; stored history was not cleared.
- Redacted support-report preview opened. History CSV export completed through the native picker; the exported file contained 125 samples and 30 gap records in that selected window, with no charge-session records.
- Hide-to-tray and second-launch activation returned the original process/window. At this milestone activation was asynchronous on the 500ms timer, not synchronous with second-process exit; this is historical behavior, not the current platform-service activation contract.
- Explicit Exit completed and disposed the live monitor.

Not verified: full screen-reader traversal, complete keyboard-only workflows, high-contrast mode, 200% display/text scaling, RTL/localization, physical side-button gestures, physical input delivery in the migrated tester, post-migration mouse power cycling, real sign-out/sign-in, support-report save picker, or hardware-write acceptance. Existing regression coverage and prior hardware observations are not substitutes for these UI/runtime checks.

## Verdict

Approve for the inspected states and domains: the confirmed contrast failure is fixed and no HIGH finding remains in the checked surfaces. This is not a full accessibility certification; the checks explicitly listed as not verified remain limitations of this run. At this milestone the application was Windows-specific despite Avalonia's cross-platform UI support. Later Linux implementation and its unverified runtime status are recorded in [Verification](verification.md#linux-implementation-and-packaging).

Final deployment check: self-contained `bin/OsirisCompanion.exe` started without an externally installed .NET 10 runtime. Locked restore passed after pinning `win-x64` as a supported runtime identifier. Final regression/live-read output reported 67% battery, stage 4 / 2400 DPI and polling code 3. Live updates remained enabled, mappings remained disabled, and the existing Run-key path was unchanged. The dynamic diagnostics Pause/Resume action exposed its current accessible name.

## Design refinement and tray regression repair

The user reported that the tray icon was absent after migration. The previous hide/second-launch check did not verify a notification icon. Avalonia 12.2.1 creates the native tray implementation only when `TrayIcon.SetIcons(Application, TrayIcons)` attaches it; constructing the object and setting IsVisible alone did not register it. Setup now attaches the icon to Application and shutdown detaches/disposes it.

Actual Windows notification-area verification found Osiris in the hidden-icons overflow (not the taskbar button). Invoking that icon reopened the hidden window. Its native menu exposed Open, Refresh, mapping toggle, active profile, Battery history, Input tester and Exit. Invoking the native menu's Exit shut down the process cleanly.

Visual refinements: persistent dark navigation rail, narrow-window selector, vector device illustration, responsive metric cards, grouped profile expanders, compact diagnostic counters and consistent Fluent button states. Screenshots inspected at 1180×900 and 420×720. No new motion or device writes. Build/regressions passed after integration. Shared palette contrast: white/teal 6.17:1, sidebar text 12.29:1, sidebar secondary 7.47:1, selected navigation text 8.25:1, muted text on page 5.07:1. These replace the earlier shared palette values above.

## IF-603 artwork and projected input tester

Reference images inspected: [IF-603 product overview](https://www.youtube.com/shorts/PgAoKbq7QaE) ([thumbnail](https://i.ytimg.com/vi/PgAoKbq7QaE/maxresdefault.jpg)) and [white/black IF-603 on its dock](https://www.youtube.com/shorts/PORag06RG4g) ([thumbnail](https://i.ytimg.com/vi/PORag06RG4g/maxresdefault.jpg)). Retailer pages were blocked by 403/access checks. The vector is an original estimated top-view interpretation of the photographs, not a CAD model: angular split front panels, recessed wheel channel, pinched sides, broad rounded rear and two left thumb controls. No retailer photograph or trademark artwork is shipped.

Overview, tester and navigation share cached Avalonia geometry; tray/app icons use simplified matching contours for small-size readability. The native button mapping remains L=0, R=1, M=2, rear X1=3 and forward X2=4. Text counts accompany projected highlights. Recent-click retention is UI-only and never creates input events or changes native button state. Stopping clears pulses and mutes retained observations. No moving animation is used.

Verification: Release build and regression runner passed with zero warnings/errors. Added deterministic tests for all five quick-click regions, expiry, wheel reversal, horizontal-wheel exclusion and reset. An isolated actual-renderer sheet covered unobserved, every held region, recent/wheel-up and stopped states without device access or desktop input injection; inspected at 280×350 per model. Inspected generated tray icons at 16/32px, the app icon, real Overview, and tester at 1180×900 and 420×900. Native tester started successfully, but no physical receiver reports arrived during the automated observation window; hands-on button/wheel highlighting remains unverified in that run.

### Thumb-button cohesion correction

The separate thumb polygons previously sat outside the mouse contour. Both are now inset into one continuous sidewall recess, and X1/X2 callouts terminate on the corrected regions. The obsolete intersecting left-side seam was removed; the application icon's side marks were also moved inside its silhouette. Actual-renderer inspection covered neutral, each thumb button held, recent clicks, stopped, and the small Overview model. A quarter-unit geometry sampling check confirmed both button fills and the recess are contained within the shell. Input mappings, counters and highlighting logic were unchanged.

### Real-time DPI, wheel and movement feedback

Input tester now observes automatically while its page is visible, resumes on reentry/window activation, and restores mappings on leave/hide. Start/Stop controls were removed; Reset observations remains. Vendor DPI notifications feed the DPI model region and stage/event summary; no held-state claim is made. Wheel-up/down counts remain beside the model. A clipped floor grid translates opposite relative X/Y report deltas without autonomous movement or inertia. Latest deltas and absolute per-axis travel remain visible; absolute-position reports are excluded. The animation toggle and Windows SPI_GETCLIENTAREAANIMATION preference disable floor motion without suppressing counts.

Fixed failed Raw Input device-name lookups being cached as rejected identities. Failed lookups can now be retried by subsequent reports; no unverified alternate receiver identity was added.

Verification: zero-warning Release build and regressions passed. New deterministic cases cover cancelling net displacement with nonzero travel, absolute-input exclusion, signed-minimum deltas, disabled animation, DPI baseline/change/invalid state/expiry/reset. Actual renderer frames show shifted floor, DPI pulse, wheel arrow and disabled motion. Real UI automation verified automatic page observation, no Start button, page reentry and floor-toggle restoration. A 40-second physical-input window recorded no matching receiver reports or DPI notifications; physical gesture delivery is not claimed verified. No hardware writes or synthetic desktop mouse input were sent.

### Stationary wheel-test workspace

Removed the tester's outer ScrollViewer and expanding detail section. Mouse, Buttons and Details are separate fitted views with fixed Reset/motion controls. Only the tester's routed pointer-wheel UI event is consumed; native Raw Input is unchanged. Verified all three views at 1180×900 and 420×720: no visible scrollbars, window-targeted positive/negative WM_MOUSEWHEEL messages did not move controls or change the selected view. Screenshots were inspected for fit. Build and existing regressions passed. These UI wheel messages test layout interaction, not physical receiver delivery.

### Distribution-facing copy cleanup

Removed repeated shell branding, the workspace breadcrumb, filler page subtitles and redundant tester statuses. Shortened profile hints and recovery guidance; moved history interpretation and privacy/recovery details into labeled disclosures. Preserved experimental-write risk, confirmation values, stale/unsaved status, mapping scope, units, destructive-action confirmation and error recovery. This is a UI copy pass, not release certification: installer/signing, clean-machine installation, full accessibility and physical receiver-input delivery checks remain outside this pass.

## Battery history chart redesign

Design references: [Samsung's battery overview/details workflow](https://www.samsung.com/us/support/answer/ANS10002534/), a [version-specific One UI daily/since-last-charge example](https://community.samsung.com/us-bp/conversations/tips/Far-Better-Battery-Usage-Stats/us_3427606), [ONS line-chart guidance](https://service-manual.ons.gov.uk/data-visualisation/chart-types/line-chart), and [Government Analysis Function chart guidance](https://analysisfunction.civilservice.gov.uk/policy-store/data-visualisation-charts/).

Adapt the clear headline and overview-to-detail hierarchy, not phone-specific usage estimates. Keep a fixed percentage scale, sparse time labels, quiet grid, a line/fill only across continuous observations, and charging in a separate strip. Remove the per-reading dots and full-height warning lines that compete with the data. Inspect exact values through the chart or native Previous/Next controls; retain a text alternative, pause, CSV export and confirmed deletion. Collection diagnostics and destructive controls belong under the visible About disclosure, rather than above the plot.

Measured existing token contrast against white: accent `#146D65` **6.17:1**, muted text `#596C74` **5.49:1**, ink `#1C3038` **13.73:1**. Accent against the pale fill `#E3F1EF` is **5.31:1**. The fill/grid are supplementary; the darker boundary and text carry the information. No new animation or claimed battery-health/remaining-runtime calculation is added.

Verification: Windows verifier **238 passed, 0 failed**, production line coverage **93.06%**, branch coverage **85.33%**. Windows deployment and Linux cross-build completed without warnings; Linux runtime was not exercised. Rendered English and Brazilian Portuguese layouts at 1000 px and 360 px, with chart cases for empty/singleton data, gaps, charging, dense readings, and 24-hour/7-day/30-day ranges. The deployed Windows history page was captured successfully; live UI Automation verified Latest reading, Previous, and Clear selection against recorded data. Existing collection gaps remain visible rather than being interpolated.

### Hover inspection and cycle colors

The displayed trend now uses a three-reading weighted average (1:2:1) with bounded cubic curves inside each continuous, same-charge-state segment. Segment endpoints remain exact; smoothing never crosses recording gaps or charge-state boundaries. Stored percentages, headline ranges, selected readings and CSV values remain unchanged. Charging uses blue `#245DA8`, discharging/on-battery uses teal `#146D65`; a labeled legend, separate charging lane and textual inspection retain non-color cues. Neutral connectors indicate an observed state change whose precise transition time is unknown.

Hover opens a localized exact-reading tooltip without changing the pinned selection. Moving into a gap/outside the plot, Escape, refresh or detachment closes it. Keyboard and Previous/Next inspection remain available. Measured blue contrast is **6.55:1** against white and **5.66:1** against its fill `#E8EFF9`.

Verification: **240 tests passed**, no build warnings. Added rendered smoothing/state-boundary checks and English/Portuguese hover, gap, dismissal and raw-value preservation checks. Inspected wide/narrow rendered layouts and captured the deployed Windows chart with a real pointer-opened tooltip. Existing recording interruptions still produce visible gaps; smoothing does not fabricate missing observations.

This follow-up was verified on Windows; Linux execution was not repeated for the tooltip/smoothing change.
