# Technical Testing — final hardening and acceptance verification, 2026-12-12

Summary of the final hardening round for every page under **Technical Testing**. The goal was functional correctness for real testers, not green
tests: every failure was traced to a product defect, a test defect or the environment before anything was changed. The part reports hold every
step (URL, what was asserted, what was observed, screenshot):

| Part | Report | Classes |
|---|---|---|
| A | [Import → Finn og forstå → Planlegg og klargjør → Kjør → Testrapport (real M2LB)](A-import-to-run.md) | TechnicalTestingRealM2lbJourneyTests |
| B | [Seeded testplans run in each tool, results recorded back, Testrapport (real M2LB)](B-seeded-testplans-in-tools.md) | SeededTestplansInToolsRealM2lbTests |
| C | [IQR (incl. real recording), Dependency Review, Pipeline Review, Logging, All Modules](C-tool-pages-all-views.md) | IntegrationQualityReviewRealM2lbTests, **IntegrationQualityReviewRecordRealM2lbTests (new)**, DependencyAndPipelineReviewRealM2lbTests, LoggingAndCommonPagesWorkflowTests |
| D | [The existing Technical Testing journeys](D-existing-journeys-rerun.md) | 19 existing classes |
| E | [Remaining views, redirects, FQR/PTR/Contract-check views, every System Settings section](E-remaining-views.md) | TechnicalTestingViewsWorkflowTests, ToolViewsWorkflowTests, SystemSettingsSectionsWorkflowTests |

Catalog of pages → journeys: [README.md](README.md). Previous round (2026-12-11): git history of this file.

- **Commits:** `6bb85803` (product + test fixes, pushed to ado and origin), then the reports and the last test fixes (this commit).
- **Branch:** `feature/openspec-isolated-route`.

## How it was run

- `scripts/run-workflow-tests.ps1`: Release publish of the working tree to an isolated folder, a throwaway PostgreSQL database in Podman, free
  ports (never 5000/5173), Production + Local Tester Mode, one test process per class. Real data from `AIAssisted\testdata` (`M2LB.zip`,
  `M2LB.Common.zip`); k6 (`-Performance`) and ZAP + node stand-in (`-FrontendQuality`) in Podman.
- The runner now prints its **run order** and runs **RealM2lbManualTestingTests** only when `-Classes` names it or no `-Classes` is given
  (before, `-M2lbArchive` added it silently to every run).
- **No protected environment was reached.** Target Environments are local stand-ins (HttpListener / TLS stand-in / k6 target) or
  `*.invalid`. No sign-in to M2LB QA, TT02 or Entra ID was made; conditional access was never bypassed. Results recorded by the journeys
  say «registrert manuelt» or «kjørt av <tool>», never «kjørt i QA».
- Unit suites were run alone (never alongside a browser run: WebApplicationFactory tests time out under that load).

## Results

### Browser journeys (Playwright)

| Run | Scope | Build | Result |
|---|---|---|---|
| 1 — full | 29 classes, 38 tests, real-m2lb first | fresh publish | **21 passed, 17 failed** — every failure analysed below |
| 2 | the 15 failed classes | fresh publish with the product fixes | **11 passed, 6 failed** (RealM2lbManualTestingTests, A, IQR RealM2lb, Dependency/Pipeline RealM2lb, ATT ×2, CoreTester ×2, Kode 6/7, PTR review, Skolenærvær chain now pass) |
| 3 | the 6 still failing | same publish (only tests changed) | **1 passed (TechnicalTesting), 5 failed**: 3 test defects (fixed) and 2 failures while the PC slept (API «not reachable», 1 h 55 m) |
| 4 | the 5 still failing | same publish | **2 passed (B, PerformanceTestplans), 3 failed** on test defects: AQR summary wording, a client-side «load» wait, the review run's project scope |
| 5 | the last 3 | same publish | **3 passed** (ApiReviewChecked, AqrUs52881 — 13 sent, 12 passed, FR04 failed as designed — PipelineReviewSecurity) |

**Final: every class passed in its latest run — 29 classes, 38 tests, 0 failed, 0 skipped, 0 not run.** The runs were not one single
all-green run: runs 3–5 reused run 2's publish (only test code changed after it) and ran only the classes still failing.

#### Final state per class (last run of each)

| Class | Tests | Result | Run |
|---|---|---|---|
| RealM2lbManualTestingTests (reported separately) | 1 | **PASSED** (4 m 37 s) | 2 |
| TechnicalTestingRealM2lbJourneyTests (A) | 1 | **PASSED** (7 m 24 s) | 2 |
| SeededTestplansInToolsRealM2lbTests (B) | 1 | **PASSED** 18/18 steps (3 m 26 s) | 4 |
| IntegrationQualityReviewRealM2lbTests | 1 | **PASSED** (6 m 0 s) | 2 |
| IntegrationQualityReviewRecordRealM2lbTests (new) | 1 | **PASSED** (4 m 38 s) | 1 |
| DependencyAndPipelineReviewRealM2lbTests | 1 | **PASSED** (3 m 55 s) | 2 |
| LoggingAndCommonPagesWorkflowTests | 1 | **PASSED** | 1 |
| TechnicalTestingViewsWorkflowTests | 1 | **PASSED** | 1 |
| ToolViewsWorkflowTests (incl. new PTR-without-target step) | 1 | **PASSED** | 1 |
| SystemSettingsSectionsWorkflowTests (every section at 1440 and 390 px) | 1 | **PASSED** (7 m 23 s) | 1 |
| TechnicalTestingWorkflowTests | 1 | **PASSED** | 3 |
| ApiQualityReviewWorkflowTests (incl. new REST/GraphQL/Errors tab steps) | 1 | **PASSED** | 1 |
| ApiReviewCheckedWorkflowTests | 1 | **PASSED** | 5 |
| AqrRealCallsWorkflowTests | 7 | **PASSED** 7/7 | 1 |
| AqrUs52881RunWorkflowTests | 1 | **PASSED** (13 sent, 12 passed, 1 failed by design) | 5 |
| AutomatedTestplanToolWorkflowTests | 2 | **PASSED** 2/2 | 2 |
| ContractTestingWorkflowTests | 1 | **PASSED** | 1 |
| Kode67InApiQualityReviewWorkflowTests | 1 | **PASSED** | 2 |
| FrontendQualityReviewWorkflowTests (ZAP stand-in) | 1 | **PASSED** | 1 |
| PerformanceTestReviewWorkflowTests (k6) | 1 | **PASSED** | 2 |
| PerformanceTestplansWorkflowTests | 1 | **PASSED** | 4 |
| PipelineReviewSecurityWorkflowTests | 1 | **PASSED** | 5 |
| IntegrationTestingWorkflowTests | 1 | **PASSED** | 1 |
| IntegrationCatalogSeedWorkflowTests | 1 | **PASSED** | 1 |
| SkolenaervaerQuickRunWorkflowTests | 2 | **PASSED** 2/2 | 1 |
| SkolenaervaerChainWorkflowTests | 1 | **PASSED** | 2 |
| NavigationWorkflowTests | 2 | **PASSED** 2/2 | 1 |
| CoreTesterJourneyWorkflowTests | 2 | **PASSED** 2/2 | 2 |
| TestDataWorkflowTests | 1 | **PASSED** | 1 |

### New real-data tester journeys (2026-12-12)

`TesterJourneysRealM2lbTests` (real M2LB.zip + M2LB.Common.zip, seeded «Kode 6/7 – manuell test i M2LB», Anand Test Data rows; AQR through a stand-in):
copy → JSON export → import as own plan → archive → restore; move a case to the technical twin (asks first); Bestått/Feilet, new round, Testrapport;
Edit and resend B022-0059 → B022-0108; «Del testplan» → another tester imports a read-only «Delt av» copy → «Slutt å dele»; a changed M2LB version →
«Kildegrunnlaget er endret» → Kildeendringer → «Oppdater planen fra gjeldende kilde». First run: 1 passed, 5 failed — all on product defects P11–P13,
no test step wrong. After the fixes: **6/6 passed**.

### Unit and component tests

| Suite | Result |
|---|---|
| Backend, focused (TestPlanning, ApiCase, RuleCheck, DependencyReview, IntegrationReview, SkoleNaervaer) | 1593 passed, 0 failed, 9 skipped (before the last two backend fixes) |
| Backend, the two new regression tests | `The_tools_list_the_same_application_plans_as_Testplaner_for_a_newer_import` **fails on the old code** («misses 8 plans»), passes with the fix; with `M03_follows`: 2/2 |
| Backend, full suite (2026-12-12, run alone, 20 m 51 s) | 8 829 tests: **8 723 passed, 3 failed, 103 skipped**. The 3 failures were stale tests, not product defects (see «Test defects» below: two expected English import texts after 5abf0959 made them Norwegian; one read the Altinn value from the old owner after ae3c4658). After the test fixes the 30 tests of both classes pass (30/30). |
| Frontend (bUnit), full suite (2026-12-12, after the guide change) | 11 150 tests: **11 147 passed, 1 failed, 2 skipped**. The failure, `ApiQualityReviewReadinessLoadingTests.Refresh_keeps_the_last_assessed_readiness_while_evidence_reloads`, is the known AQR page race under full-suite load (earlier runs: 6 and 3 different AQR tests). All 186 AQR page tests pass when run alone (186/186). Not caused by this change. |
| Frontend, the new race test | `An_earlier_load_without_an_environment_never_overwrites_the_newer_answer` **fails on the old code**, passes with the fix (5/5) |

## Defects found and fixed

### Product defects

| # | Where | Defect (what a tester saw) | Root cause | Fix | Regression coverage |
|---|---|---|---|---|---|
| P1 | AQR «Automated testplans» / «Testplans checked by API review», PTR and Pipeline Review testplans | For a project imported after another import of the same application, the tools listed **no seeded testplan** (no «Runs as», no run link), while Testplaner listed them | `ProjectPlanRowsAsync` read only the selected import's own plans; seeded plans are one per application, owned by the import that created them | Lists the application's plans (as `ProjectWorkspaceAsync` does), deduplicated, archived only on request | backend test (fails on old code); ApiReviewChecked, AutomatedTestplanTool, Kode67, PerformanceTestplans journeys |
| P2 | AQR «Testplans checked by API review» | The tab could show «Choose a Target Environment» / no run link although an environment was active | Race: the load started before the environment was known finished last and overwrote the newer answer | Load generation counter; a stale answer is dropped | bUnit test (fails on old code) |
| P3 | AQR direct runs | An environment that requires sign-in could be called **without** sign-in; unreachable/refused/held cases vanished from the testplan | No fail-closed check; only answered calls were recorded | Held with the reason («Held, not sent …»); refused, held and unreachable cases recorded as «Ikke kjørt» (Blocked); never a pass | backend tests; AqrUs52881, B step 3c/3c-auth |
| P4 | IQR Skolenærvær | A dry run could be recorded as a result | No dry-run guard | Record disabled on a dry run with the reason; only a real lock is recorded, once | new IntegrationQualityReviewRecordRealM2lbTests |
| P5 | Testrapport | «Miljø: Ikke oppgitt», and no way to tell the project's environment from the one actually used | Events carried no origin/environment | Events carry Origin (manual/tool) and Environment; report shows «Testmiljø knyttet til prosjektet» separately and says «registrert manuelt» / «kjørt av <tool>» | PlanReportEnvironmentTests, ResultOrigin tests, A and IQR-record journeys |
| P6 | Testplaner | Seeded plan row showed no «Kjørt x av y» | Chip not rendered for seeded rows before the overview loaded | Chip «Kjørt x av y scenarioer · n feilet» with `data-overview-loaded` | SavedPlansRunChipTests, A step 5 |
| P7 | Seeding (DEF-D1) | An interrupted seeding gave US 52881 20 cases (7 empty duplicates) | Resume did not recognise every id shape | `RepairInterruptedSeedingAsync` removes the empty duplicates on fresh and existing databases | backend Theory test; B step 2b asserts 13 cases |
| P8 | Finn og forstå (A-1) | «Ingenting funnet i kilden» for API/Integrasjon/Ytelse on SkoleService | A specification choice removed contract/source work that never cites a specification | Technical work follows the chosen module when the specification choice is valid | Dashboard tests; A step 3 |
| P9 | Dependency Review | The M2LB.Common Renovate plan was answered from **another repository's** files; `?section=automation` landed on Summary (DR-1) | No repository scope; landing race | Plan answered only from its own repository, otherwise «… is about M2LB.Common» with how to add it; landing fixed | RenovateRuleCheck tests; ATT Renovate, B 3b |
| P10 | System Settings → Configuration Health (SS-1) | Horizontal scroll at 390 px | Long values without wrapping | `min-width:0; overflow-wrap:anywhere` | SystemSettingsSections at 390 px |
| P11 | Testplaner (Manual and Technical Testing) | «… er opprettet», «… er arkivert», «… er gjenopprettet», «… deles nå», «… er fjernet fra delingsmappen» were **never shown** (D1) | After an action the page reloaded with the loading view, which unmounted the plan list and its message | Quiet reload (`ReloadQuietlyAsync`): the loading view only when nothing is shown yet | TesterJourneysRealM2lbTests 1, 2, 3, 5 |
| P12 | Testplaner → «Importer testplan» | «… er importert som din egen testplan» / «… som en kopi …» lost (D2) | Same reload unmounted the import panel | Same fix | TesterJourneysRealM2lbTests 1, 5 |
| P13 | Testplan after «Oppdater planen fra gjeldende kilde» | The updated scenario showed again as «Planlagt – ikke klargjort» («2 scenarioer · 1 testtilfelle») (D3) | The refresh moved the case to the scenario's new id but left the planned item on the old id | The planned item follows the case (and a renumbered scenario) | backend `When_a_scenario_gets_a_new_id_…` (fails on the old code: «{"a"} differs», passes with the fix); TesterJourneysRealM2lbTests 6 |

### Test defects (the test was wrong, the product right)

| Class | What the test assumed | Fix |
|---|---|---|
| RealM2lbManualTestingTests | `mtd-req-none` with no module; Krav open | d970608a made «Velg modul» the default and Krav collapsed: asserts «Velg en modul ovenfor» and opens Krav as a tester does |
| AqrUs52881RunWorkflowTests | `authenticationType: 'EntraId'`; a made-up proxy fingerprint; stand-in on `/graphql` only | Valid enum `MicrosoftEntraId` (an invalid value made all settings unreadable); the app's own `LocalHttpsProxyScope.Fingerprint`; stand-in also on M2LB's `/api/skole/graphql/` (cases name it since 0760f21f) |
| AutomatedTestplanTool (Renovate) | Renovate plan answered from a non-M2LB.Common repository | Asserts the repository note (P9) |
| CoreTesterJourney ×2 | Every import can be bound to an environment | A documents-only import cannot be bound (product rule `import-without-source`); results are written without binding |
| Pipeline/IQR/Dependency RealM2lb, A, B | M2LB chip preselected; «current application contains M2LB» means the M2LB import | Shared `RealM2lbImport` helper: selects the chips, then «Vis denne pakken» on the M2LB row when the **import name** is not M2LB (a synthetic import of M2LB's folders belongs to application M2LB too) |
| PerformanceTestReview | One element `pt-export` | Scoped to the run's «Export HTML» (the page's ExportMenu has the same id since 34e4fe79) |
| PerformanceTestplans, ApiReviewChecked, B | The seeded plan is fresh | The plan is shared: expects the stored state; stores the review run under the page's own scope (`import:<id>`, read from the tab's request — the project selector's value is an `app:` selection option); counts only results recorded during the step |
| PipelineReviewSecurity | Choosing the workspace opens Testplaner | It opens the workspace home; opens Testplaner from the sidebar; expands «Vis flere» |
| SkolenaervaerChain | Integration Suite tab «Review real calls» | 3667d2c8 renamed the AQR tab and changed this unrelated tab by mistake: back to «Review» |
| ProjectImportSpecificationRouting ×2 (backend) | The format-confirmation reason in English («are not read», «new identit») | 5abf0959 (2026-12-09) made Prosjektkilder Norwegian: asserts «leses ikke modulene i det andre formatet» and «ny identitet» — the same meaning |
| SetupProfileService RunConfiguration (backend) | The imported Altinn environment is written to the message-flow configuration | Since ae3c4658 (2026-12-11) the value has one owner, Connected Systems → Altinn; without that store nothing is written (by design). The test gives the pack the store (in memory) and asserts what a run reads (`AltinnTestingPolicy.Effective`): environment Test, the explicit app id kept, base URL filled. The assertion now also names the apply detail on failure |
| TechnicalTesting | The verify stage always shows area cards | A specification-only project without environment has no area in scope: asserts `tt-none` + every hidden area named; never a run claimed |

## Five verification levels

| Level | What is verified | Status |
|---|---|---|
| **UI-verifisering** | Every sidebar page, view, tab and redirect opens; 390 px without horizontal scroll (System Settings, IQR, Logging, Teknisk testoversikt) | Verified (journeys C, E, D, A) |
| **Funksjonell** | Import → discover → plan → run → report; tools run seeded plans and record back; dry run never recorded; unreachable never a pass; held cases say why | Verified against stand-ins (all 38 tests pass) |
| **Data** | Results persisted with origin/environment/round; reload and API restart keep result, counts, round and binding; logging `time` is `timestamptz` UTC; DEF-D1 13 cases on a fresh database | Verified (IQR-record journey reads the API; restart check on the diag stack — origin fields verified by API, not across a restart on the final build) |
| **Integrasjon** | AQR ↔ proxy session ↔ stand-in GraphQL; IQR ↔ M2LB period lock (local stand-in); PTR ↔ k6; FQR ↔ ZAP; Dependency/Pipeline Review ↔ real M2LB/M2LB.Common source | Verified **against stand-ins only** |
| **Miljø** | Real M2LB QA / TT02, Entra ID sign-in, conditional access | **Not verified** — not reached by design (no approval) |

## Limitations

- Every integration was verified against deterministic stand-ins; nothing here proves the behaviour against M2LB QA or TT02.
- The API restart check (result, counts, round, binding identical after restart) ran on an earlier build; on the final build the origin and
  environment fields were verified through the API within a run, not across a restart.
- Frontend bUnit: 3–6 AQR page tests fail under full-suite load (different ones each run); they pass alone. Pre-existing.
- Open product observation: unreadable saved settings show only «Choose a Target Environment first».
- **Fixed 2026-12-13** (three earlier open observations; see «Fixes 2026-12-13» below): the «Attended» banner, the record button after a
  reload, and performance results shown as manual.

## Fixes 2026-12-13

| # | Observation | Root cause | Fix | Regression tests (fail before the fix) | Proving journey |
|---|---|---|---|---|---|
| F1 | Banner said «Attended» for any proxy session, while a run is held «no sign-in» when the session is bound to another sign-in | `SignInStatusLight.Decide` read only `GET /api/local-https-proxy/runtime` (`AuthenticatedCredentialAvailable`); a run reads `TransientAuthenticatedApiContextStore.Describe(profileId, contextFingerprint)` (`ApiCaseDirectRunService.SignInFor`) | New `POST /api/local-https-proxy/binding` (`LocalHttpsProxyService.BindingAsync`, shared `LocalHttpsProxyBindingRules`): the same lookup a run makes, with the active Target Environment's id and `LocalHttpsProxyScope.Fingerprint`. Banner: «Attended» only when Bound; «Attended · sign in again» (amber, link to Target Environments → Authentication) for another environment or a changed configuration; «Not connected» with the reason when expired / not signed in; «Attended · not checked» when the server cannot answer. API Quality Review holds cases on «sign in again» as the server would | `LocalHttpsProxyServiceTests.The_binding_is_Bound_only_for_the_sessions_own_environment_and_configuration`; `SignInStatusLightTests` (mismatch, unchecked) and `SignInStatusLightRenderTests` | Kode67StandInTests steps 15–16 (run 3, 11:14): «Attended», then in a second tab with the environment's health endpoint changed «Attended · sign in again» + «… runs are held: no sign-in …»; binding API ConfigurationChanged for the changed fingerprint, Bound for the session's own |
| F2 | IQR › Skolenærvær › Historikk: «Registrer i testplaner» enabled again after a reload; the server then said «allerede registrert» | «Allerede registrert» lived only in `SkoleNaervaerPack._recorded` (client memory) | New `GET /api/integration-review/testplans/recorded?projectKey=` (`RecordedReviewRunsAsync`: run markers by Integration Quality Review on active plans, current round); the pack reads it with the history (load, reload, after a run) and replaces its memory with it | `SourceDrivenPlanningTests.The_server_lists_the_runs_already_registered_…`; bUnit `SkoleNaervaerPackTests.After_a_reload_a_run_the_server_already_registered_shows_Allerede_registrert_…` | IntegrationQualityReviewRecordRealM2lbTests step 6 (run 1, 10:48): after reload the button is disabled, title «Allerede registrert for denne kjøringen.», still 1 event |
| F3 | A Performance Test Review result recorded through the record-result endpoint read «registrert manuelt» | D4 (2135b6a8) set `By` from the allow-listed `RunBy`, but `RecordResultAsync` always stored `Origin = Manual` (`TestPlanSuggestionService.Execution.cs`) | The service resolves `BrowserToolRunners.Tool(request.RunBy)` (same allow-list): By and `Origin = Tool` for an allowed tool, a manual result by the signed-in user otherwise. `PlanReportBuilder.Normalize` reads results stored between D4 and this fix (By = the tool, Origin = Manual) as the tool's. The other tools (AQR, FQR, IQR, Pipeline Review) already write back server-side with Origin = Tool; PTR is the only browser tool on the manual endpoint | `SourceDrivenPlanningTests.A_result_sent_by_Performance_Test_Review_through_the_record_endpoint_is_a_tool_result_…` (verified failing on the old `Execution.cs`); `BrowserToolRunnersTests.Only_an_allowed_browser_tool_is_a_tool`; `PlanReportEnvironmentTests.A_Performance_Test_Review_result_reads_as_run_by_the_tool_…` | ToolTabsStandInTests PTR step 15 (run 2, 11:05): API latest by «Performance Test Review», origin «Tool»; Testgjennomføring and Testrapport «kjørt av Performance Test Review», never «registrert manuelt» |

Runs (fresh publish in run 1; runs 2–3 `-NoPublish` on the same build, journey changes only), OutDir `%TEMP%\birknext-wf-small3`, isolated stack, stand-ins only, no QA/TT02:

| Run | Class | Outcome | Duration | Database |
|---|---|---|---|---|
| 1 (10:38) | IntegrationQualityReviewRecordRealM2lbTests | Passed | 2 m 01 s | birknext_wf_20261213_103845 |
| 1 | AqrUs52881RunWorkflowTests | Failed (timeout waiting for «load» after the automated-run link; URL had changed) — passed in run 2 | 1 m 20 s | same |
| 1 | Kode67StandInTests | Failed step 16 only (journey: the context's init script rewrote the edited settings) — fixed in the journey, passed in run 3 | 2 m 38 s | same |
| 1 | ToolTabsStandInTests PTR | Failed steps 10–15 (journey: the shared seeded US 52881 plan's case already had AQR's result) — journey now starts a new round, passed in run 2 | 2 m 56 s | same |
| 2 (11:00) | AqrUs52881RunWorkflowTests | Passed | 24 s | birknext_wf_20261213_110015 |
| 2 | ToolTabsStandInTests (5 tests incl. PTR 15/15) | Passed; FQR NotExecuted (needs `-FrontendQuality`) | 6 m 11 s | same |
| 2 | Kode67StandInTests | Failed step 16 (same journey issue) | 2 m 38 s | same |
| 3 (11:11) | Kode67StandInTests (16/16) | Passed | 1 m 41 s | birknext_wf_20261213_111112 |

## Functional assessment per page

| Page | Assessment |
|---|---|
| Teknisk testoversikt | Works: figures, figure → `?work=` list (count matches), verify results; no run claimed that did not happen |
| Finn og forstå | Works: areas, module scope (P8 fixed) |
| Planlegg og klargjør | Works: new technical plan, case approval, readiness per area |
| Testplaner | Works: seeded/protected badges, «Kjørt x av y», run per case, rounds, Testrapport with origin/environment |
| API Quality Review | Works against stand-ins; fails closed without sign-in; tool lists fixed (P1, P2) |
| Integration Quality Review | Works; real lock against a local stand-in recorded once; dry run never recorded |
| Frontend Quality Review | Works against ZAP stand-in |
| Performance Test Review | Works with k6; testplans and «no Target Environment» state |
| Pipeline Review | Works; security checks recorded on the seeded plan |
| Dependency Review | Works on real M2LB/M2LB.Common source; repository scope (P9) |
| Logging, All Modules, System Settings | Work; 390 px fixed |

## GO / NO-GO

- **GO for tester use against local stand-ins and for QA-environment trials by a tester** (UI, Funksjonell, Data verified; failures are
  explicit, never silent passes).
- **NO-GO for claiming real-environment readiness**: Integrasjon was verified only against stand-ins and Miljø not at all. That needs an
  approved run against M2LB QA with a real sign-in.

## Next run

```powershell
powershell -NoProfile -Command "& 'C:\Users\ajaan\source\sdd-repos\BirkNext\scripts\run-workflow-tests.ps1' -Performance -FrontendQuality -M2lbArchive C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.zip -M2lbComponentArchives C:\Users\ajaan\source\sdd-repos\BirkNext\AIAssisted\testdata\M2LB.Common.zip"
```
Without `-Classes` every class runs, RealM2lbManualTestingTests first. Keep the PC awake: a sleep shows as «… is not reachable».
