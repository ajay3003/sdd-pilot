# Technical Testing journeys — test report, 2026-12-11

Summary of the browser journey runs for every page under **Technical Testing** (sidebar pages, every view/tab, redirects, the seeded
testplans run in the tools). Every step — URL, what was asserted, what was observed, screenshot, PASS/FAIL — is in the part reports:

| Part | Report | Classes |
|---|---|---|
| A | [Import → Finn og forstå → Planlegg og klargjør → Kjør → Testrapport (real M2LB)](A-import-to-run.md) | TechnicalTestingRealM2lbJourneyTests |
| B | [Seeded testplans run in each tool, results recorded back, Testrapport (real M2LB)](B-seeded-testplans-in-tools.md) | SeededTestplansInToolsRealM2lbTests |
| C | [IQR, Dependency Review, Pipeline Review, Logging, All Modules — every view](C-tool-pages-all-views.md) | IntegrationQualityReviewRealM2lbTests, DependencyAndPipelineReviewRealM2lbTests, LoggingAndCommonPagesWorkflowTests |
| D | [Re-run and repair of the existing Technical Testing journeys](D-existing-journeys-rerun.md) | 19 existing classes |
| E | [Remaining views, redirects, FQR/PTR/Contract-check views, every System Settings section](E-remaining-views.md) | TechnicalTestingViewsWorkflowTests, ToolViewsWorkflowTests, SystemSettingsSectionsWorkflowTests |

Catalog of pages → journeys: [README.md](README.md).

## How it was run

- `scripts/run-workflow-tests.ps1` — Release publish of this working tree to an isolated folder, a throwaway PostgreSQL database, free ports
  (never 5000/5173), Production + Local Tester Mode, one test process per class. Real data from `AIAssisted\testdata` (`M2LB.zip`,
  `M2LB.Common.zip`) for A, B, C. Five runner instances ran in parallel (A–E), each with its own `-OutDir` (`%TEMP%\birknext-wf-<part>`).
- Give `-Classes` a list through `powershell -Command "& '…\run-workflow-tests.ps1' … -Classes A,B"`; with `-File` the list arrives as one
  string and the runner stops with «Unknown workflow test class».
- No real system was reached: Target Environments are stand-ins or `*.invalid`; no sign-in was made and conditional access was never bypassed.
  Cases that need a real QA sign-in stay «not run» with that reason.
- Time box: the PC restarted at 20:35. Results below are the state at ~20:00; runs still in progress then are marked **not finished**.

## Results per part (state at the deadline)

| Part | Class | Result | Notes |
|---|---|---|---|
| A | TechnicalTestingRealM2lbJourneyTests | **PASSED** (run 4, 9 m 29 s, 0 page errors): import M2LB + M2LB.Common → Teknisk testoversikt (18 modules) → Finn og forstå (4 areas, SkoleService 198 scenarios) → Planlegg og klargjør (new technical plan, case approved, readiness per area) → Kjør (seeded plan case Feilet; new plan case Bestått) → Testrapport 100 % bestått + JSON → round 2 | 3 earlier failures were wrong test expectations (fixed): chip not preselected after an earlier import; multi-module overview needs a module choice; Renovate plan on the hidden «Vis 7 flere» part of the list |
| B | SeededTestplansInToolsRealM2lbTests | Run 2: **10 of 13 steps PASS, 3 FAIL** | PASS: Pipeline Review Security + «Record in testplans» (3 passed, 2 failed recorded, Testrapport shows them), Dependency Review automation for the Skolenærvær Renovate plan, AQR automated testplans US 52881 / US 51990, AQR «checked by API review», PTR testplans, Testrapport. FAIL: DR-1 (below); IQR Skolenærvær record wait (test fixed); Execution Results needs the workspace switch (test fixed) — re-run **not finished** |
| C | DependencyAndPipelineReviewRealM2lbTests | Run 1 **PASSED**; run 2 FAILED on DR-2 (fixed after, not re-run) | Dependency Review: 12 sections, KPIs (1 repo, 617 declarations, 94 NuGet, 51 Renovate rules, 3 need review); Pipeline Review: 8 sections + Testplans |
| C | IntegrationQualityReviewRealM2lbTests | Run 1: every functional step PASS, **failed only at 390 px** → fixed (CSS); run 2 **PASSED** | Review / Setup & evidence / Skolenærvær tabs, 17 subjects, legacy `?view=` (7/7), `/extensions/skolenaervaer` redirect, read-only review «Completed with limitations», HTML export |
| C | LoggingAndCommonPagesWorkflowTests | Run 1: functional steps PASS, **failed only at 390 px** (Log levels select 473 px) → fixed (kit CSS); run 2 **PASSED** | sidebar order, Log levels change persisted and restored, Live log, Unattended login trace |
| D | 19 existing classes | 14 classes / 22 tests ran: **15 passed, 7 failed**; 5 classes **not run** by the deadline (PipelineReviewSecurity, SkolenaervaerChain, SkolenaervaerQuickRun, TechnicalTesting, TestData) | Passed: ApiQualityReview, AqrRealCalls ×7, AutomatedTestplanTool (Renovate), ContractTesting (incl. new canonical-address checks), CoreTesterJourney (technical), IntegrationCatalogSeed, IntegrationTesting, Navigation ×2. Failed: 3 (likely 4) from DEF-D1; 4 stale tests fixed but not re-run (AqrUs52881 UUID test data, CoreTesterJourney manual re-render race, FQR kit-table selector, Kode 6/7 test imported nothing) |
| E | TechnicalTestingViewsWorkflowTests | **PASSED** 17/17 steps | area filters frontend/performance, `?area=e2e`, `?work=`, Discover tabs, Testplaner tabs utviklertester/kildesjekk-graphql/archived/transfer, developer-review redirect, plan panels versions/changes, assess/verify redirects |
| E | ToolViewsWorkflowTests | **PASSED** 14/14 steps | FQR views + testplans, PTR list/real-calls/testplans, Contract checks modes + chains/coverage/lifecycle |
| E | SystemSettingsSectionsWorkflowTests | **40/42 steps PASS, 2 FAIL** | every section + all 13 Target Environments tabs at 1440 and 390; FAIL: Configuration Health 392 px at 390 (open), Logging 473 px at 390 (fixed by part C's kit CSS after E's publish — unverified) |

## Product fixes made from the journeys (committed)

1. **Logging → stored logs were never saved** (`LogStore.ToRecord`): entries carried local time (+01:00) and PostgreSQL `timestamptz` accepts
   only UTC — now written as UTC. API compiles; not yet re-run in the browser.
2. **System Settings**: a developer-only section opened by address outside Development showed a blank page — it now opens General (verified by E run 2).
3. **390 px**: ReviewDisclosure toggles wrap instead of widening the page (IQR Setup & evidence was 613 px); kit `Select`/text inputs are never
   wider than their container (Logging was 473 px). Token-only CSS; desktop unchanged.

4. **DEF-D1 fixed**: seeding resume recognises every seeded id shape (`MT-01`, `R52-01`, `K67-API-11`, `US52881-UT01`; all 193 ids in
   `PermanentPlans/*.json` checked) — an interrupted seeding no longer adds duplicate cases. Backend seeding tests: 161 passed, 1 skipped.
   Browser re-run of ApiReviewChecked / AutomatedTestplanTool / AqrUs52881 still to do (on a fresh database; plans already duplicated stay so).
5. **DR-2 fixed**: Dependency Review → Rule check: the Renovate log file input had no button wrapper, so its invisible full-size input covered
   the section tabs (clicks on «Usage» opened the file picker). Now in its «Choose log file» button like the other file pickers. Not re-run.

## Open defects

| Id | Where | Defect | Evidence |
|---|---|---|---|
| ~~DEF-D1~~ (fixed, see above) | Seeding (`TestPlanSuggestionService.Permanent.cs` ~414, `StableId`) | An interrupted seeding of the US 52881 plan is not recognised on resume: the id regex `^([A-ZÆØÅ]+-\d+) ` does not match `US52881-UT01`, so the plan gets 20 cases (7 empty duplicates without technical values). Breaks ApiReviewChecked, AutomatedTestplanTool (API), likely PerformanceTestplans | plan revision history in the isolated DB (part D) |
| DR-1 | Dependency Review | `?section=automation&plan=…` opens on Summary when a stored review already exists (second Renovate plan) | part B step 3b-2, screenshot |
| A-1 | Technical Testing | after a seeded plan's case is set to Feilet, its row on Testplaner shows no «Kjørt x av y» chip; Finn og forstå with SkoleService says «Ingenting funnet i kilden» for api/integration/performance although contracts were found | part A (observations, not asserted) |
| SS-1 | System Settings → Configuration Health | horizontal scroll at 390 px (scrollWidth 392) | part E |
| B-3e | IQR Skolenærvær «Registrer i testplaner» | after a dry run with 0 of 5 ready scenarios, no result by Integration Quality Review appeared on the plan — to confirm with the fixed wait (may be correct: nothing ran) | part B step 3e |
| — | Runner | `-M2lbArchive` always adds RealM2lbManualTestingTests, which failed in every run here (not investigated) | parts A, B |

## Not covered / not finished

- Re-runs after the last fixes (B run 4, C DependencyAndPipeline after DR-2, D's 4 test fixes and 5 classes not started, the DEF-D1 classes, E's Logging 390 px) did not finish before the restart.
- AQR result tabs rest / graphql / errors; PTR `pt-real-calls-no-target` (a Target Environment is always active in the isolated stack).
- The overview figure → `?work=` click (the address itself is verified).

## Next run (after restart)

```powershell
# everything Technical Testing, real data, with k6 and ZAP stand-ins (publish once, ~25 min on a loaded machine)
powershell -NoProfile -Command "& 'C:\Users\ajaan\source\sdd-repos\BirkNext\scripts\run-workflow-tests.ps1' -Performance -FrontendQuality -M2lbArchive C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.zip -M2lbComponentArchives C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.Common.zip -Classes TechnicalTestingRealM2lbJourneyTests,SeededTestplansInToolsRealM2lbTests,IntegrationQualityReviewRealM2lbTests,DependencyAndPipelineReviewRealM2lbTests,LoggingAndCommonPagesWorkflowTests,TechnicalTestingViewsWorkflowTests,ToolViewsWorkflowTests,SystemSettingsSectionsWorkflowTests,TechnicalTestingWorkflowTests,ApiQualityReviewWorkflowTests,ApiReviewCheckedWorkflowTests,AqrRealCallsWorkflowTests,AqrUs52881RunWorkflowTests,AutomatedTestplanToolWorkflowTests,ContractTestingWorkflowTests,Kode67InApiQualityReviewWorkflowTests,FrontendQualityReviewWorkflowTests,PerformanceTestReviewWorkflowTests,PerformanceTestplansWorkflowTests,PipelineReviewSecurityWorkflowTests,IntegrationTestingWorkflowTests,IntegrationCatalogSeedWorkflowTests,SkolenaervaerQuickRunWorkflowTests,SkolenaervaerChainWorkflowTests,NavigationWorkflowTests,CoreTesterJourneyWorkflowTests,TestDataWorkflowTests"
```
Fix DEF-D1 first, or ApiReviewChecked / AutomatedTestplanTool (API) / AqrUs52881 stay red.
