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
| OpenSpec «Orca» journey (fresh import, Finn og forstå, capability plan, execution, navigation, notices) | same | **12 checks passed** (A-01..A-04, E-01..E-04, D-01, D-02, H-01, H-02); the remaining steps (H-03 chip, F capability plan, G execution, H-04/05, J notices) were stopped by harness interaction with the hidden detail pane; rerun in progress at push time, result in a follow-up commit |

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
| 2. OpenSpec browser journeys | Mixed 21/21, Narwhal 15 + 1 not verified, Orca 12 passed (rest rerunning) |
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
9. Synthetic fixtures only; no real OpenSpec project was imported.

## 7. Recommendation

**Conditional GO for an internal OpenSpec pilot**, including applications with Spec Kit and OpenSpec modules, on these
conditions:
- the Orca journey's remaining steps pass (capability plan, execution, notices on the ten pages);
- the pipelines are green on the pushed commit;
- Azure DevOps transfer is excluded for OpenSpec and mixed projects (preview only);
- the first real OpenSpec project is imported and reviewed with the tester before wider use (only synthetic fixtures so far).
