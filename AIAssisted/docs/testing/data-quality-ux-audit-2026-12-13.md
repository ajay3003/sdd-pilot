# System Settings › Data Quality — UX audit and overhaul (2026-12-13)

User: «this feature also needs overhauling + UI fixes (use BirkNext.Ui — create new components if missing)», with a screenshot of
System Settings › Testing › Data Quality.

Scope: `frontend/BirkNext.Web/Components/DataQuality/DataQualityCenter.razor` (+ `.razor.css`), `DataQualityController.Projects`,
`shared/DataQualityContracts.cs`, the English guide reference (`DocumentationCatalog`, «Data Quality»).

Method: code reading of the page, the controller, `DataQualityEngine` and `DataQualityRunCoordinator`. The isolated stack was not started for
this audit (coordinator instruction: no Playwright, no stack); the new journey `DataQualityRealM2lbTests` runs the real M2LB check at the end.

## What each check really verifies

| Check (category) | What it proves, in plain words | How (technical) | Result shape |
|---|---|---|---|
| Dashboard figures (`Dashboard`) | The Testoversikt numbers match a fresh count of the stored data. | Independent `ReferenceCalculator` over a read-only snapshot → compared with the overview API (stored → API, server) and with the dashboard's own code in the browser (API → display, `DataQualityUiStage`). | One check per figure (expected, actual, difference); KPI rows for the browser stage. |
| Requirement identities (`RequirementIdentity`) | Each requirement can be told apart, so cases and approvals point to the right one. | Shared v1 identities, ambiguous relations, a simulated source-aware v2 (`IdentityDryRun`) — dry run, nothing written. | Checks + one row per affected requirement (Unique / Ambiguous / Unresolved). |
| Source and import (`SourceImport`) | The imported specification texts say the same as the stored source. | Stored source text read again by `ReferenceSpecParser`, compared with the import's parse. Heavier: reads all stored text. | Checks with the differing records; archive-level checks are NOT VERIFIED (the ZIP is not kept). |

Every run first reads a consistent snapshot and a baseline check; if the data changes during the run, PASS becomes INCONCLUSIVE. For an
OpenSpec catalog the three Spec Kit checks are replaced by the OpenSpec reconciliation (said under «Not checked»). Runs: one at a time,
newest 20 kept in the diagnostics store; Markdown/JSON reports.

## Findings (before)

| # | Finding | Severity |
|---|---|---|
| F1 | **Bug:** the project picker showed the internal key «import:import-94416e7ddc535550». `DataQualityController.Projects` returned `Name = ProjectKey`; the page never looked the name up. Recent checks listed the key too. | High |
| F2 | Raw native `<select>`, tiny and unstyled; no default to the open project (only when there was exactly one). | Medium |
| F3 | «Source baseline: Latest specification catalog: Revision 1 · 2026-12-13 13:44 · archive 94416e7ddc53 (the same baseline the dashboard uses)» — hash-heavy, ISO date, explanation inline. | Medium |
| F4 | Intro full of jargon («independent reference calculation», «a v2 dry run — nothing is migrated»). | Medium |
| F5 | «Checks» a raw fieldset with plain checkboxes and jargon hints («stored data → API → display…»); no select all/none; no workload marker per check. | Medium |
| F6 | Start check + «Workload: heavier — …» as loose text; disabled Start never said why. | Medium |
| F7 | Progress a bordered text line («Running · phase · n checks completed»): no progress bar, outside the action. | Low |
| F8 | Results: one flat table of all checks with page-local badges, PASS/FAIL in capitals; no outcome, no «what next» near the top; follow-ups at the bottom. | Medium |
| F9 | «Recent checks»: plain list of `dd.MM.yyyy HH:mm · <key>` with five capitalised counts. Empty state a bare sentence. | Low |
| F10 | Page-local CSS with hex fallbacks (`#57606a`, `#dafbe1` …) instead of kit tokens; dark mode relied on fallbacks. | Low |
| F11 | A failed project read showed an error with no Retry. | Low |

## Redesign (after)

- Purpose line for testers/leads: «Check that an imported project's numbers and texts are read correctly — nothing is changed.»; the details
  in a collapsed kit `Details` «How it works».
- Project: kit `Select` labelled «Project», options «M2LB · imported 13.12.2026 13:44 · open now» (archive shown only when it differs from
  the name). Name from the workspace's import record, else the server's archive name (F1 fix in `DataQualityController`), else «Imported
  project (name not known)» — never the key. Default: the open project, else the only one. No projects → kit `EmptyState` with «Open
  Prosjektkilder». Failed read → `Alert` with Retry.
- Catalog: new kit `FactRow` «Specification catalog  Revision 1 · imported 13.12.2026 13:44  94416e7ddc53», the full SHA-256 only in the
  tooltip.
- Checks: new kit `OptionCardGroup` + `OptionCard` — title, one plain sentence, the technical details in a one-line tooltip, a «Heavier»
  tag for Source and import, Select all / Select none (disabled with a reason when already so), a disabled reason while a check runs.
- Kit `ActionBar`: summary «3 checks on M2LB · reads all stored source text · last time it took 14 s · nothing is changed»; Start check
  (disabled reason: Import a project first / Choose a project / Choose at least one check / A check is running); Cancel while running;
  progress in the bar (kit `ProgressBar` steps done of 1 + chosen checks, `StatusPill`, phase, counts, elapsed).
- Results after the bar: a kit `Card` «Result · M2LB» with download buttons, an outcome `StatusPill` (Passed / Failed / Needs a look /
  Not verified …), five count `Tag`s (tooltip has PASS/FAIL…), «Checked dd.MM.yyyy HH:mm · Revision N», «What to do next» (follow-ups, or
  a plain sentence). Filters (kit `SearchInput`, `Select`). Checks grouped by kind in kit `Details` that open once only when something
  differs (no-flicker: state set once, then only the person toggles); kit `Table` with Result, Check (stage + scope small, tooltip has the
  technical stage), Expected, Found, Difference, Details (counting rule, likely cause, exact records). Dashboard figures in the browser,
  Requirement identities (Resolvable / Ambiguous / Unresolved, column tooltips for v1/v2), Not checked — each a `Details`.
- Recent checks: kit `Table` (When, Project by name, Outcome tag, plain counts, Open); kit `EmptyState` «No checks yet».
- CSS: layout only, kit tokens only (light + dark); wide tables scroll inside the kit table wrapper; nothing forces page-level horizontal
  scroll at 390 px.

## Kit components added (BirkNext.Ui)

- `OptionCard` — `Title`, `Description`, `Help` (tooltip), `Tags` (RenderFragment), `Icon`, `Checked`/`CheckedChanged`, `Disabled`,
  `DisabledReason`, `Class`; extra attributes go on the checkbox.
- `OptionCardGroup` — `Title` (accessible name), `Description`, `Actions`, `ChildContent`, `Class`; responsive grid (one column on a phone).
- `FactRow` — `Label`, `Value`/`ChildContent`, `Tooltip`, `Secondary` (small monospace id), `SecondaryTooltip`, `Icon`, `Class`.
  (Named FactRow: `InfoRow` already exists in BirkNext.Web.Shared.)

All three in `UiGallery` (data-ui-component) and `ui-kit.css` (own block at the end).

## Left for the final Playwright run

- `DataQualityRealM2lbTests` (new): real M2LB import → Data Quality → all checks → result, recent list by name, StableRender, 390 px.
- `SystemSettingsSectionsWorkflowTests`: the section renders and has no horizontal scroll.
- `TestingBoardCountsFeature` (real project acceptance) still selects the project by name and ticks `dq-category` checkboxes.
