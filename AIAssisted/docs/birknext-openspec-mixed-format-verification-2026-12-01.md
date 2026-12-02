# BirkNext — OpenSpec verification, per-module formats and open items (2026-12-01)

**Branch:** `feature/openspec-isolated-route`. **Product code verified:** `e8582f0e` (later commits change tests only).
**Scope:** verification of the OpenSpec gap fixes (`54ecdc4d`), backward compatibility, Spec Kit regression, a mixed-format
application (two Spec Kit modules + two OpenSpec modules), and the open items from the previous status.

## 1. Results

| Run | Commit | Result |
|---|---|---|
| Backend, 6 shards (memory guard 4.5 GB, 2 threads) | `e8582f0e` | **7,864 passed, 0 failed, 20 skipped** (externally gated) |
| Web unit tests | `e8582f0e` + test fixes | **10,151 / 10,151** |
| Spec Kit browser regression: import lifecycle, version switching, manual run lifecycle, scope persistence, layout smoke | `e8582f0e` | **5 / 5** |
| Mixed-format browser regression (A, B Spec Kit; C, D OpenSpec; V2 adds E) | `e8582f0e` + harness fixes | **21 / 21 checks** |
| OpenSpec «Narwhal» journey (M/openspec, plan, execution, V2 with a second root, format gates) | same | **15 passed, 1 not verified** |
| OpenSpec «Orca» journey (fresh import, Finn og forstå, capability plan, execution, navigation, notices) | same + harness fixes | **32 passed, 10 failed, 1 observation, 1 not verified**: import, Finn og forstå, capability plan, execution and navigation pass; all 10 failures are J-OS «at most one status request» (1 notice shown, but 2 status GETs per page, section 8); I-01 not verified |
| Real data: archive-gated backend tests with `M2LB.zip` (10 classes) | `f9e6120f` | **232 passed, 0 failed, 7 skipped** |
| Real data: M2LB browser journeys (M2LB technical import, large dataset, Testoversikt journeys, cross-workspace, direct dashboard) | `f9e6120f` | **47 / 49**; STALE-01 and LARGE-5000 fail, also when run alone (section 8) |

Baseline before this work (`64529592`): backend 7,841 / 7,865 (4 failures: 3 stale tests, fixed in `4bfa96b5`, and
`CI_DEF_3`, which fails only under load); Web 10,145 / 10,147 (2 stale tests, fixed).

Not run: Azure DevOps / GitHub pipelines (no `gh`/`az` on this machine). The Playwright project's
`SpecificationFormatWorkflowTests` compiles but needs an external isolated instance and was not run.

## 2. Defects found and fixed

| # | Defect | Root cause | Fix | Evidence |
|---|---|---|---|---|
| 1 | Every OpenSpec scenario got a new identity with `openspec/2` | The rule version was the identity namespace | Identity namespace fixed at `openspec/1` | `44beb3d1`, test O06b |
| 2 | A second OpenSpec folder could change existing keys | Wrapper folder decided from `.md` files only | Decided from every entry of the import | `44beb3d1`, test G16b |
| 3 | Azure DevOps transfer duplicated suites created before G10 | Transfer created by the readable name only | Reuse the suite the preview matched | `2bacb739` (test failed before, passes after) |
| 4 | Raw `os:` keys in Finn og forstå (requirement chips, coverage) | Not covered by G5 | Readable label, raw key in tooltip | `ce0992a1`, journey H-01/H-03 |
| 5 | Testplaner tab held (blocker) | «Unsaved» compared the form with a newer plan version | Compare with the version the form was opened with; prompt shown | `33045d76`, tests E2/E3 |
| 6 | Testoversikt figures stale after Testplaner | Same component, cached overview | Read again on return; «Tall lest · Oppdater» | `fa3f8a08` |
| 7 | An OpenSpec proposal shown as a current specification (item 3) | The Spec Kit route read `openspec/changes/…/spec.md` | Spec Kit route never reads an OpenSpec tree | `e8582f0e`, journey D-02 (only «auth», «billing») |
| 8 | Wrapped multi-module archives: every module «Prosjektnivå» in Finn og forstå, presets and plan suites | Two module rules | One rule (`ModuleStructure.StrongRoot`) | `bc8d3f81`, MIX-02, MX-06 |
| 9 | A mixed Spec Kit + OpenSpec application lost one format | One route per import | Per-module format «Spec Kit + OpenSpec» | `e8582f0e`, MIX-01..04, MX-01..18 |

## 3. New behaviour

- **Format detection at import** (`e62bb449`, `e8582f0e`): Spec Kit, OpenSpec or both (per module) detected from the paths;
  stored as the application's format with history. A format that differs from the stored one needs a confirmation
  (commit refused with `SPECIFICATION_FORMAT_CHOICE_REQUIRED` until then). OpenSpec → per module needs none (only adds modules).
- **Per-module format** (`e8582f0e`): one catalog per import; Spec Kit identities and OpenSpec keys are each route's own.
  C/openspec «auth» and D/openspec «auth» stay `os:c.openspec~auth/…` and `os:d.openspec~auth/…`.
- **System Settings → Specification format** in English, with the format history and the per-module choice.
- **«Lag E2E-testplan»** one click; **Ende-til-ende** tile redesign; **PD-1**: «Bare ende-til-ende-flyter» with a module
  includes the flows whose participating systems are that module (`92292f93`).

## 4. Mixed-format regression (browser, MX-01..18)

All passed: per-module detection with no choice (A, B Spec Kit; C, D OpenSpec); four modules discovered (A=2, B=1, C=4, D=4);
no shared identity; «auth» in C and D distinct; module filter offers A–D; module figures sum to the application figure (11)
and clearing returns to it; Finn og forstå «Alle scenarioer» = 11; one plan with a Spec Kit and an OpenSpec case, both
executed Passed; V2 adds module E with 0 identities changed, plan «changed 0, removed 0», runs unchanged; System Settings
shows «Spec Kit + OpenSpec» with history.

## 5. Open items (status of the previous list)

| Item | Status |
|---|---|
| 1. Tests on the last commits | Done (section 1). Pipelines not checked from here. |
| 2. OpenSpec browser journeys | Mixed 21/21, Narwhal 15 + 1 not verified, Orca 32 passed + 10 failed (duplicate status GET, section 8) |
| 3. Proposal item in Finn og forstå | Explained and fixed (defect 7) |
| 4. Left-shifted suggested-plan page | **Not reproduced**: layout smoke on the open form, 0 px overflow at 1440, 1024 and 390 px. Likely data-specific (M2LB) or scroll position; needs the exact page state. |
| 5. E2E flows per module | Done (PD-1 projection, `92292f93`) |

## 6. Limitations and risks

1. **Azure DevOps transfer** stays preview-only for any catalog containing OpenSpec, mixed included.
2. **Method choices across a new version** (Manuell/Teknisk/Begge) are not browser-verified; they follow the source
   identity, which the journeys verified (C-03, MX-14).
3. **Wrapper folder in module labels** (D3): a wrapped archive shows «MyProject/A», not «A».
4. **A single nested OpenSpec root** got scoped keys once with `openspec/2` (documented one-time change).
5. **Spec Kit → per module** gives the former OpenSpec-as-Spec-Kit scenarios new identities (confirmation required).
6. The **reconciliation check rows** and Data Quality texts stay Norwegian.
7. **No bUnit coverage yet** for `mto-e2e-cta`, `mto-read-at`, `mto-refresh` (registered in the Testoversikt inventory).
8. The **import may write the application format** under the import's own permission (actor «Prosjektimport (…)»), not the
   System Settings permission.
9. Synthetic OpenSpec fixtures only; no real OpenSpec project was imported (the real-data run is M2LB, Spec Kit).
10. **Observation F-00:** for API-only sources, OpenSpec scenarios are proposed «Teknisk» (PD-3) and are therefore left out of a suggested
    manual plan unless «Ta med tekniske» is ticked.

## 7. Recommendation

**Conditional GO for an internal OpenSpec pilot**, including applications with Spec Kit and OpenSpec modules, on these
conditions:
- STALE-01 and LARGE-5000 (section 8) are classified against the baseline and fixed if they are regressions;
- the two untested changes (section 8) are verified;
- the pipelines are green on the pushed commit;
- Azure DevOps transfer is excluded for OpenSpec and mixed projects (preview only);
- the first real OpenSpec project is imported and reviewed with the tester before wider use (only synthetic fixtures so far).

## 8. Open findings and untested changes (2026-12-02)

**Open findings (real-data browser run, both reproduce when run alone):**

| Test | Failure | Assessment |
|---|---|---|
| `STALE_01_a_newer_import_is_announced_and_a_stale_selection_never_widens` | `mto-source-stale` never shown after Cirrus V2 is imported into the Cirrus project | Most likely **pre-existing**: since `d3e8feca` (2026-12-01, before this work) a newer version is announced only for imports linked by an explicit «Ny versjon» choice (`ImportVersioning`), and a documents-only archive (Cirrus has no source) is never offered that choice. No file on that path changed in this work. Not confirmed: the baseline run was stopped (low memory). |
| `LARGE_5000_scenario_browser_journey_with_exact_identities` | The Technical Testing population (`discover/last?focus=technical`) contains the scenario decided «Manuell» (`KEP-R1-2123`) | **Not classified.** Cause not found; the baseline comparison (`64529592`) was stopped by the memory guard before it built. |
| Orca J-OS (10 pages) | Every page shows exactly one notice but sends 2 status GETs (`api/specification-format/projects/…/openspec`); the Spec Kit pages (no notice) also send 2. CORS preflights are already excluded. | **Product, minor** (efficiency, not correctness): `OpenSpecFormatNotice` reads the status in `OnInitializedAsync`, which apparently runs twice per page load (the component is created twice). Cause not yet found. |

**Changes committed without a test run:**
1. Testoversikt toolbar: «Tall lest», «Oppdater» and «Tilpass oversikten» on one row (`mto-toolbar-row`); they each took a grid line and «Oppdater» sat centred. Compiled (the Orca rerun used this build); Web unit tests not run.
2. `OpenSpecRouteTests` G6 extension (the auth preset evaluated).
3. Orca harness edits (chip read when attached, plan link followed by address, F-00 observation, GET-only count) — these did run (r29 above).

## 9. Follow-up round (2026-12-02): findings fixed, E2E plan by method, plan editing, translation

**Section 8 findings, resolved:**

| Finding | Cause | Fix | Evidence |
|---|---|---|---|
| Orca J-OS: 2 status requests per page | `WorkspaceDocumentsGate` showed the page as soon as the deferred documents loaded, hid it while the review context was built and showed it again: **every page was created twice** on a full load (every page-load request ran twice) | One continuous wait (documents, then context); the page renders once | bUnit `J_OS_after_deferred_documents…created_once`; Orca 10/10 notice pages |
| STALE-01: no «newer version» notice | Since `d3e8feca` (before this work) only an explicit «Ny versjon» links versions, and a documents-only import is never offered that choice | A later documents-only import of the same project with no recorded relation is its newer version again (the rule before per-component versioning); a source component is never matched | unit tests (2 new); browser STALE-01 passes |
| LARGE-5000: a «Manuell» scenario in the technical population | **Not a product defect.** Since PD-3 the fixture's specification scenarios are technical by source (API-only source); the server's population is complete by contract and the page applies the choice | The journey checks the contract (Manuell excluded only when the source leaves manual scenarios out); the page's Teknisk view is still checked | browser LARGE-5000 passes |
| Orca H-CONSOLE «Failed to fetch» | An aborted request (page left while it ran) was logged as an error | Logged as a warning | Orca passes |

**New behaviour:**
- **«Lag E2E-testplan for hele prosjektet»:** Manuell E2E / Teknisk E2E / Begge with exact counts before creation (Manuell from Testoversikt and Testplaner, Teknisk from Technical Testing). The counts, the preview and the plan come from one server evaluation (`SuggestedPlanOptions.E2EPlan`) using the figures' own rules; without a method the existing generator is unchanged. The tile is titled «Manuelle E2E-tester».
- **Scenarios in another active plan** are included and marked by default; leaving them out is an explicit option (also in «Foreslå testplan»). A plan never holds a scenario twice; archived plans never restrict.
- **Counts** verified in every case: explicit choices, hybrid flows, a duplicated source identity (now counted once, as the tiles count), flows without an expected result, planned flows kept or left out, the plan limit — against the tile code (5 tests) and on real M2LB data. Fixed on the way: with «Utelat …», a technical flow was counted as «left out as planned» under Manuell.
- **Plan editing** (Planlegg og klargjør, generated and manual plans): ↑/↓ for scenarios within a test group and cases within a scenario; remove a scenario from this plan, or exclude it with a reason when its cases were reviewed, run or transferred to Azure DevOps; plan-local scenario wording («Endret i denne planen», the source's text beside it, «Tilbakestill til kilden», a later source change shown). Decision: scenario edits are **plan-local**; the specification, Finn og forstå, Testoversikt and other plans keep the source text.
- **Translation** (the existing feature, reused): generated open questions are translated with the case; cases added with «Legg til scenarioer» or from a design proposal are translated at once.

**Results (round 2026-12-02):**

| Run | Result |
|---|---|
| Browser: Orca, STALE-01, mixed format, layout smoke, import lifecycle, manual run lifecycle | **6 / 6** (Orca 44 checks, 0 failed) |
| Backend, full suite in 6 shards (memory guard, real M2LB archive; g6 rerun on `b2621854` after a guard stop) | **7,871 passed, 0 failed, 15 skipped** (externally gated) |
| Backend plan, translation and scenario-edit tests on `b2621854` | **84 / 84** |
| Web, full suite on `b2621854` | **10,172 / 10,172** |

**Limitations:**
1. A plan-local scenario edit is not used by Azure DevOps transfer or export (they take the source text) and is not machine-translated.
2. Editing a scenario does not regenerate its cases' steps (cases are edited separately).
3. A brand-new hand-written case is translated when the plan is next opened, not at once (it has only a title then).
4. The plan-editing controls have bUnit coverage but no browser journey yet.
5. Database sharing: Backup & Transfer restores only into an isolated database (no cutover), and project packages do not include test plans, cases or results. Sharing work between users currently means one shared PostgreSQL server.
