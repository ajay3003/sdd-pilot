# BirkNext — OpenSpec gaps, updated (2026-12-01)

**Status:** update of `birknext-openspec-gap-audit-2026-11-30.md` (G1–G19) on `feature/openspec-isolated-route`. Two fix rounds:
1. Import, Manual Testing, Technical Testing and System Settings.
2. The remaining gaps, a tighter OpenSpec folder rule, and tests.

**Verification level:**
- The API, Web and both test projects build, including the new tests.
- **No test was run** (by request), and nothing was checked in a browser.
- Breakage was looked for statically: tests that pin the old behaviour were searched for and updated.
- "Fixed" below means "fixed in code, compiled, not run".

**Decisions taken:**
- **D1:** root OpenSpec is labelled **«Prosjektnivå»** on every page (follows `57355d60`, same as Spec Kit's root `specs/`).
- **D2 (identity rule `openspec/2`):** a root's scope depends only on its own path, never on how many roots there are.
  - Root `openspec/` (also below a shared archive folder) is unscoped.
  - `M/openspec/` is `m.openspec~`.
  - So adding a second root never changes existing keys.
  - **One-time change:** a single *nested* root, which was unscoped under `openspec/1`, now gets scoped keys. The catalog fingerprint changes for every OpenSpec import, because the rule version is part of it.
- **D3 (G17):** a wrapper folder in a ZIP keeps showing as a module, as it does for Spec Kit. The identity already drops a shared wrapper. Rewriting import paths for every format is out of scope.
- **D4:** a folder counts as OpenSpec only when it holds `specs/`, `changes/` or `schemas/` on the path, or OpenSpec's own files directly in it (`project.md`, `AGENTS.md`, `config.yaml`). A folder that is only *named* «openspec» is not one.

---

## 1. Status per gap

| # | Gap | Status | What changed |
|---|---|---|---|
| G1 | Three module labels for one OpenSpec scenario | **Fixed** | `ModuleStructure.StrongRoot` and `OpenSpecIndex` (D4). `OverviewModule` maps root OpenSpec to «Prosjektnivå». The Overview's own OpenSpec special case is removed. |
| G2 | Testoversikt → Finn og forstå drill | **Fixed via G1** | Both sides resolve to the explorer project level. No drill UI test. |
| G3 | Finn og forstå: one bucket | **Fixed** | `SpecificationOf` falls back to the capability file (OpenSpec only). Default grouping is Spesifikasjon → Scenariotype when no shown scenario has a story. |
| G4 | False «removed or renamed» link warnings | **Fixed** | `RequirementLinkPresentation.OptionsAsync` / `OpenSpecOptions` read the server catalog. Used by Planlegg og klargjør, Plan & prepare and the journey panel. |
| G5 | `os:` key in titles and rows | **Fixed** | Requirement-only titles are «Name: statement». `SpecificationFormatMarker.DisplayRequirementId` shows «auth › session-timeout» in Planlegg, Finn og forstå, the trace panel and Plan & prepare. A tooltip explains the key (`RequirementKeyExplanation`). |
| G6 | Suggested-plan presets | **Fixed** | `SuggestedPlanPresetKind.Capability`: one preset per capability, shown under «OpenSpec-capabilities». |
| G7 | Teknisk testoversikt «openspec» module | **Fixed via G1** | — |
| G8 | Changes as modules | **Fixed via G1** | — |
| G9 | Plans cannot use capability | **Fixed** | `PlanStructureFacts.Specification`. `UsableForPlan` allows Spesifikasjon. New template «Spesifikasjon → Scenariotype» (`PlanStructureTemplates.SpecificationType`). |
| G10 | ADO suite names | **Fixed** | Transfer creates suites with `PlanStructure.SuiteDisplayName`, and an earlier raw-named suite is still reused. The file export has no suites. OpenSpec transfer is still preview-only by design. |
| G11 | No catalog → silent 0 | **Fixed** | The resolver always adds `OpenSpecCatalogMissing` when OpenSpec is configured without a catalog. Teknisk testoversikt shows it. |
| G12 | Import gap check reads OpenSpec as Spec Kit | **Fixed** | `openspec/` documents are excluded and noted. |
| G13 | Consumer table incomplete | **Fixed** | Rows updated and added. |
| G14 | No on-page notice | **Fixed** | `OpenSpecFormatNotice` on Specification, Task and Plan Explorer, Task Alignment, Implementation Review, Requirements Traceability, Traceability, Test Coverage, Document Quality Review and Project Dashboard. It shows only when the project's catalog is OpenSpec or the application is configured as OpenSpec. |
| G15 | Tests cannot reference OpenSpec requirements | **Fixed** | `[Trait("Requirement", "os:…")]` is read as a confirmed reference (traits only, never comments or strings). |
| G16 | Second root changes all keys | **Fixed** | D2. |
| G17 | Wrapped ZIP module label | **Decided, not changed** | D3. |
| G18 | CandidateId vs scope | **Documented** | `CandidateId` includes the selection scope, so a scoped and a complete discovery give different ids for one scenario. `SourceIdentity` is the stable key, and every cross-page match uses it (`D.Pick`, suggested plans, drills). |
| G19 | Module explanation texts | **Fixed** | `WhyOverviewModule` and `OutsideModulesWhy` mention OpenSpec. |

## 2. Items found after the first audit

| # | Item | Status |
|---|---|---|
| I1 | The import did not say how the specification was read | **Fixed:** `ProjectImportCommitResult.Specification`; `pi-openspec-read` / `pi-openspec-problem` on the import page. |
| N1 | Translation could alter `os:`/`osc:` keys | **Fixed:** `ScenarioCentricPlanning.TechnicalToken` masks them. |
| N2 | Task progress of an OpenSpec change | **Fixed:** `OpenSpecChange.TasksTotal/TasksDone` from the `tasks.md` checkboxes, shown in the Testoversikt OpenSpec panel as stated progress (not verified work). |

## 3. Tests

**Added or changed (compiled, not run):**
- **`OpenSpecRouteTests`:**
  - G1/G8 root rule (theory).
  - D4 folder-name rule.
  - Project level everywhere.
  - G5 titles and display.
  - G6 capability presets.
  - G9 capability plan structure.
  - G16 second root.
  - N2 task progress.
- **`OpenSpecIntegrationTests`:** M01 now asserts «Prosjektnivå» and agreement with the plan structure. New C09 for G11 (`Workspace = null`).
- **`ProjectImportSpecificationRoutingTests`:** I1 outcome on success, and `OPENSPEC_ROOT_MISSING`.
- **`OpenSpecPresentationTests` (new, Web):**
  - G3 grouping and default, plus the Spec Kit regression.
  - G4 catalog options.
  - G14 notice rule.
- **`DiscoverStoryStatusAndTypeTests`:** Spesifikasjon is now usable for plans (G9).

**Still needed:**
- Run both suites, and fix what fails. Watch especially:
  - page tests of the 10 pages that now hold the notice;
  - tests that count plan-structure templates;
  - catalog-fingerprint comparisons across the `openspec/2` version bump.
- §15 browser checks on the OpenSpec fixture: Import → Testoversikt → Finn og forstå → Planlegg og klargjør → Testplaner / Foreslått testplan → Teknisk testoversikt → System Settings.

## 4. Remaining risks

1. The `openspec/2` identity rule is a one-time key change for a single nested OpenSpec root. Plans made from such an import will show their cases as removed + new after the next import.
2. Spec Kit projects with no requirement options make one extra catalog request per load (G4).
3. Saved suggested-plan choices with the old preset id `module:Prosjektnivå` for OpenSpec scenarios no longer match (G6).
