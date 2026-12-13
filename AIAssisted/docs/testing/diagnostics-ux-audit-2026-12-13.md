# Diagnostics UX audit — 2026-12-13

Trigger: a screenshot of System Settings › Diagnostics › Runtime Diagnostics, with the overlapping text marked in yellow. The user asked for an overhaul with BirkNext.Ui, and for any missing shared component to be created in the kit.

## How the sections are built

| Section (id) | Renderer | Problems found | Fixed here |
|---|---|---|---|
| Runtime Diagnostics (`ui-migration`) | `DiagnosticPageRenderer` | 1. Long names (WorkspaceArtifactRepository, RuntimeReviewSessionService) ran over their values: a `<tr>` with `display:grid` inside a `table-layout:fixed` table, with no `min-width:0` on the `th`. 2. Seven narrow cards (`auto-fill minmax(21rem)`). 3. Statuses in ALL CAPS. 4. «Not evaluated» was also used for empty states («None selected», «0»). 5. «Overall Status: Warning» beside «Warnings 0»: `OverallStatusFor` counted Unavailable as a warning. 6. Four full-width red buttons above the status, asking through the browser's `confirm()`. 7. A «Runtime summary» card repeated the counts and counted itself as checks («Runtime status PASS»). 8. «Current project» was Unavailable when it was only empty. | All |
| System Diagnostics (`diagnostics`) | `DiagnosticPageRenderer` | 2, 3 and 5 as above. Build, Commit and Package Root were «Not evaluated» on a local run where they are only not configured. | All |
| Environment Diagnostics (`environment-diagnostics`) | `DiagnosticPageRenderer` | 2, 3 and 5. The error panel used inline hex colours and a raw show/hide button. Export JSON/HTML were disabled with no reason given until a run. | All. Export now sits beside the summary, shown after a run. The error is a kit Alert, with the stack trace in a kit Details. |
| ReviewContext Validation (`review-context-validation`, developer only) | `DiagnosticPageRenderer` | 2, 3 and 5; Export disabled with no reason given | All, same as Environment |
| Documentation Health (`doc-health`) | `DiagnosticPageRenderer` | 2, 3 and 5 | All |
| Maintenance (`maintenance`) | `DiagnosticPageRenderer` | 3 and 5 (the Danger Zone already came after the status) | All |
| Project Compatibility | Inline in SystemSettings.razor | Raw `<button class="btn-edit-settings">`; a 5-column `settings-table` | Follow-up (not in scope: SystemSettings.razor is shared with feature/layout-rest) |
| Content Integrity | Inline | Raw button; a 7-column table of long text in `table-responsive` | Follow-up |
| Explorer Text Coverage | Inline | Raw button, a raw `<select>`, raw `<details>`, a 7-column table | Follow-up |
| Live log | Kit Card + LiveLog | — | — |

## The redesign (shared, so every renderer page benefits)

- **Top:** a kit `StatusSummary`. Its headline is computed from the counts only (`DiagnosticOverall.Describe`), so it cannot contradict them:
  - «All 16 checks passed»
  - «3 unavailable — nothing failed»
  - «1 warning, 2 unavailable — nothing failed»
  - «2 failed, 2 warnings»
  - «Nothing to check yet — 5 not checked»

  Count tags follow in sentence case: «19 checks run», «16 passed», «0 failed», «3 unavailable», «18 not checked». Copy and Export buttons sit beside them.
- **Body:** one full-width kit `Details` per section. A group is open when it holds a failed, warning or unavailable check, and closed otherwise with a one-line summary («1 failed · 4 passed · 2 not checked»). Opening or closing a group is remembered per title; nothing flips on browser events.
- **Rows:** a kit `CheckList` of `CheckRow`s. Each row shows:
  - the plain label, which wraps;
  - the technical name in monospace under the label;
  - the value on one line, cut with …, with the whole value in its tooltip and a focusable «more» when it is long;
  - the detail or recommendation;
  - the status as a kit `Tag`: Passed, Warning, Failed, Unavailable, Not evaluated, Not run or Info.

  Each row is a CSS grid in which every cell can shrink (`min-width:0`). When the list is narrower than 34rem, a container query stacks each row as name and status, then the value. Nothing can overlap.
- **Info kinds** (`SettingsItemDto.InfoKind`, frontend only): NotEvaluated is the default and what the backend means; NotRun covers «not run in this session»; Empty covers «None selected», «0» and «Not configured». None of them is ever a problem.
- **Runtime Diagnostics:**
  - The «Runtime summary» group is removed; the summary line says it.
  - Services get plain labels: Imported files, Runtime review results, Extraction session, Markdown parser, Analysis results. The class name stays underneath.
  - «Export diagnostics» sits beside the summary.
  - The developer actions come last, in a collapsed «Developer actions» section, introduced by an explanation. Each action is a kit `ActionBar` with a one-line effect and a danger-outline button sized to its content. Each asks first in the kit confirmation dialog (`ConfirmAsync` → `ConfirmHost`). The actions themselves are unchanged.

## New kit components (BirkNext.Ui)

- `CheckState`: Passed, Warning, Failed, Unavailable, NotRun, Info. `CheckStateStyle.Color/Icon/IsProblem/Worst` map it to colours and icons. Only Warning and Failed use problem colours.
- `StatusCount(Text, Status, Tooltip?, TestId?)`
- `StatusSummary`: `Headline`, `Status`, `Counts`, `CountsLabel`, `Note`, `HeadlineTestId`, `Actions`. The headline has `role="status"`.
- `CheckList`: `Label` (aria-label), `ChildContent`. A `<ul role="list">` that acts as the container-query host.
- `CheckRow`: `Label`, `LabelTooltip`, `TechnicalId`, `TechnicalIdTooltip`, `Value`, `MoreLabel`, `LongValue` (default 60), `Detail`, `Status`, `StatusText`, `StatusTooltip`.

The kit adds no words of its own; the caller writes the text in the page's language. All four components are shown in UiGallery (`data-ui-component`).

## Test ids

- **New:** `diag-page`, `diag-summary`, `diag-headline`, `diag-total-count`, `diag-pass-count`, `diag-warning-count`, `diag-fail-count`, `diag-unavailable-count`, `diag-group` (with `data-group` and `data-status`), `diag-group-summary`, `diag-row`, `diag-check-list`, `diag-message`, `diag-run`, `runtime-export`, `runtime-dev-actions`, `runtime-dev-actions-summary`, `runtime-reset-workspace`, `runtime-clear-sessions`, `runtime-clear-analysis`, `runtime-clear-caches`, `env-diag-error`, `env-diag-stack-summary`.
- **Kept:** `diag-info-count`, which now reads «N not checked».
- **Removed:** the old classes `tr.diag-row`, `.ss-health-sev`, `.dev-diag-section`, `.dev-diag-subgrid` and `table.settings-table` on renderer pages. `SystemSettingsPlaywrightTests_PreStarted` (Maintenance) and `LiveDOMInspectionTest` were updated to the new selectors. `LiveMaintenanceInspectionTest` and `LiveBrowserInspection` only print what they find. `FrontendQualityEngineSettings` keeps its own `.dev-diag-section`.
- **New journey:** `RuntimeDiagnosticsWorkflowTests` checks that the headline matches the counts and that groups are full width and open only with a problem. In Runtime services it checks, by bounding boxes, that name, value and status never overlap at 1440 and 390 px, and that there is no horizontal scroll. Developer actions must come last and closed, and Reset workspace must ask in the kit dialog (answered Cancel). It also runs System Diagnostics at 390 px.
