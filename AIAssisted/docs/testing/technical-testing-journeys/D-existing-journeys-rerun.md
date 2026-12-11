# D — Existing Technical Testing journeys: rerun and repair (2026-12-11)

Scope: the existing Playwright browser journeys (`AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows`) for the Technical Testing
pages, run with the isolated runner after the 2026-12-11 page moves (Contract Testing → AQR `?view=contracts`, Kode 6/7 → AQR «Kjør som»,
Skolenærvær → IQR `?view=skolenaervaer`, PTR empty state → Real calls, Pipeline Review Review|Testplans).

Every test is a `[BrowserFact]` (`Fixtures/BrowserTestServers.cs`): it skips when the isolated BirkNext is not configured; tests with named
variables (FQR `BIRKNEXT_FQR_TARGET_URL`, PTR `BIRKNEXT_PERFORMANCE_TARGET_URL`, AQR US 52881 `BIRKNEXT_AQR_STANDIN_PORT` +
`BIRKNEXT_AQR_STANDIN_CERT_THUMBPRINT`) skip when the runner did not set them. No test uses `Skip.If`.

## Runs

| Run | Command | Result |
|---|---|---|
| 1 (18:09–18:44) | `powershell -NoProfile -File C:\Users\ajaan\source\sdd-repos\BirkNext\scripts\run-workflow-tests.ps1 -OutDir "$env:TEMP\birknext-wf-D" -Performance -FrontendQuality -Classes TechnicalTestingWorkflowTests,ApiQualityReviewWorkflowTests,…` | Published (25 min on a loaded machine), then stopped with «Unknown workflow test class: TechnicalTestingWorkflowTests,ApiQualityReviewWorkflowTests,…»: with `powershell -File` the comma list reaches `-Classes` as **one string**. No test ran. |
| 2 (18:44–) | `powershell -NoProfile -Command "& 'C:\Users\ajaan\source\sdd-repos\BirkNext\scripts\run-workflow-tests.ps1' -OutDir \"$env:TEMP\birknext-wf-D\" -NoPublish -Performance -FrontendQuality -Classes TechnicalTestingWorkflowTests,ApiQualityReviewWorkflowTests,ApiReviewCheckedWorkflowTests,AqrRealCallsWorkflowTests,AqrUs52881RunWorkflowTests,AutomatedTestplanToolWorkflowTests,ContractTestingWorkflowTests,Kode67InApiQualityReviewWorkflowTests,FrontendQualityReviewWorkflowTests,PerformanceTestReviewWorkflowTests,PerformanceTestplansWorkflowTests,PipelineReviewSecurityWorkflowTests,IntegrationTestingWorkflowTests,IntegrationCatalogSeedWorkflowTests,SkolenaervaerQuickRunWorkflowTests,SkolenaervaerChainWorkflowTests,NavigationWorkflowTests,CoreTesterJourneyWorkflowTests,TestDataWorkflowTests"` (log `%TEMP%\birknext-wf-D-run2.log`) | See the table below. The runner orders the classes alphabetically; one process per class. |

Logs: `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-D\logs\tests-<Class>.log`; trx: `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-D\results\<Class>.trx`.

Tip for the runner: call it with `-Command "& '…\run-workflow-tests.ps1' … -Classes A,B"` (or from a PowerShell prompt), not `-File`, when passing several classes.

## Outcomes (run 2)

<!-- OUTCOMES -->

## Defects and root causes

### DEF-D1 (product, open): an interrupted seeding of the US 52881 plan is not recognised, so the plan gets duplicate cases without their technical values
Evidence (isolated database `birknext_wf_20261211_184445`, table `test_plan_draft_revisions`, plan «US 52881 – kodemappinger…»): revisions 4–10
(17:56:17 UTC) add 7 cases (UT01–UT07), then the pass stops; revisions 11–23 (17:56:22) add all 13 again; revision 25 marks the 13 as applied.
The stored plan has **20 cases**: the first 7 (`manual-4813…` UT01 … UT07) have **no template values** (no `Fast test-ID`, no `tech.tools`,
`tech.operation`, `tech.api-changes`, `tech.api-expect`); the next 13 are complete.

Root cause: `TestPlanSuggestionService.EnsurePermanentPlanAsync` (backend/BirkNext.Api/Services/TestPlanning/TestPlanSuggestionService.Permanent.cs:309–311)
continues an interrupted run by reading each case's stable id with `StableId` (same file, ~line 414). For a case that was added but not yet filled,
the fallback reads the id from the title with `^([A-ZÆØÅ]+-\d+) ` — this matches `MT-01 …` but **not** `US52881-UT01 …` (`DisplayTitle`, line 124),
so the 7 half-added cases are not «present» and are added a second time. The first pass most likely stopped because it ran on a request whose
`CancellationToken` was cancelled when the page navigated away (both passes are by «BirkNext (fast testplan)» 5 s apart).

Effect on the journeys: `ApiReviewCheckedWorkflowTests` edits `cases[0]` — one of the empty duplicates — so the case is not «also in Automated
testplans»; `AutomatedTestplanToolWorkflowTests.Automated_API_testplan…` finds no US 52881 plan in AQR «Automated testplans» («No testplan in this
project has a case with the tool API Quality Review»). The plan is shared by every import of the Skole archive (one plan per definition in the
installation), so the first test that imports decides what later tests see.

Proposed fix (not made: backend logic, needs a publish + backend tests to verify, and no time before 20:00): make the title fallback accept the
definition's ids (for example compare the title with `"{definitionCase.Id} "` for the definition's cases, or widen the pattern to
`^([A-ZÆØÅ][A-ZÆØÅ0-9]*(?:-[A-ZÆØÅ0-9]+)+) `), and run the seeding with a token that a navigating browser cannot cancel. Add a backend test:
seed interrupted after N cases → second pass adds only the rest. Then rerun ApiReviewCheckedWorkflowTests and AutomatedTestplanToolWorkflowTests.
The tests were **not** changed to pick another case: that would hide this defect.

## What each journey covers (step by step)

### TechnicalTestingWorkflowTests.Stages_keep_project_and_area_and_verify_never_reports_a_run_that_did_not_happen
1. Import a synthetic specification archive (`PwTechnical*`); `/technical-testing` has it selected.
2. Wait for `ttd-next-action`/`ttd-error`/`ttd-no-discovery`; no `tt-flow`, no `tt-area` cards outside `ttd-tool-results`, no raw «Target Environment "» text.
3. 390×844: no horizontal scroll; back to 1440×900.
4. Stage Discover → `/technical-testing/discover`, title «Finn og forstå».
5. Summary: areas exactly frontend, api, integration, performance (4 coverage, 4 next).
6. Area filter integration → `discover?area=integration`, only that area.
7. Old `/technical-testing/configure?area=api` → `/technical-testing/plan?area=api`; binding check shown, readiness not «Satt opp».
8. Specialist link → `/api-quality-review`; Back keeps `plan?area=api`, area and project.
9. Stage Plans → `/technical-testing/plans`: 3 `mt-plans-tab`, no `tts`; reload still loads.
10. Verify stage: every area shows `tt-runs-none` and `tt-source-tests` — no run is reported that did not happen; no page errors.

### ApiQualityReviewWorkflowTests.Defects_are_found_and_a_fixed_API_no_longer_shows_them
1. Local `ApiStandIn`; Development Target Environment (REST `/api/children`, `/health`, `/openapi.json`); AQR history cleared.
2. `/api-quality-review`: readiness leaves «Assessing», target review visible.
3. Stand-in broken → Run → results «Completed».
4. Tabs contracts/security/performance/overview below the fold: panel and `tab=` URL follow, focus stays, no jump to top.
5. Findings include rest-5xx, cors-wildcard-credentials, rest-slow, sec-no-xcto, oas-no-security-schemes, contract-type-mismatch, contract-missing-required, errors-leak/errors-unknown-route-5xx.
6. Stand-in fixed → Run again; defect and `contract-*` findings gone, `sec-no-tls` and `oas-no-security-schemes` remain.
7. Export HTML `api-quality-review-YYYY-MM-DD.html` contains `/api/children`; no page errors.

### ApiReviewCheckedWorkflowTests.A_case_checked_by_API_review_gets_its_result_from_a_stored_review_run_and_an_archived_plan_is_disabled
1. Import the Skole archive; `/technical-testing/plans` row «US 52881» has no API-review badge yet.
2. API: set `tech.api-review-checks = "Introspection policy"` on the first case; reload → badge «Sjekkes av API review» next to «Automatisert».
3. POST a stored review run (`gql-introspection` Pass); the case's latest result is by «API Quality Review» with evidence `api-review-run:{id}`.
4. `/api-quality-review?view=api-review`: `arc-run-link` → `?run={id}`; case `data-recorded=passed`, checks text «Introspection policy» + «also in Automated testplans».
5. Archive the plan (API) + refresh: plan archived with the «Archived in Testplaner…» title.
6. `?view=testplaner`: the plan is archived and its toggle disabled/unchecked; cleanup unarchives.

### AqrRealCallsWorkflowTests (stand-in proxy routed by Playwright; QA environment `pw-aqr-real-calls`)
- **Review_real_calls_has_both_tabs_and_keeps_the_advanced_review**: AQR opens with 2 closed groups (REST, GraphQL); opening REST shows 3 sub-groups and no calls; links «Review real calls»/«Automated testplans»; headings Real calls, Review coverage, Known limitations, Optional active checks; «Technical setup & diagnostics» attached.
- **Captured_calls_search_filter_open_and_save_selected**: show all → 4 calls; search, status 4xx, kind gql, API, read-only, with-resent filters; REST sub-groups; noise hidden/shown (3 hidden → 7); collapse/expand; open a read call (request & response) and a write call («never sends it again», no edit); pick 2 → «Saved 2 calls»; saved view groups.
- **Edit_and_resend_compares_with_the_original_and_saves_the_changed_call**: edit g1 variables, send («Sent», stand-in got the variables), compare shows 403, save → «Saved 1 call», saved row «edited copy».
- **Saved_calls_search_filter_rename_run_again_and_compare**: saved search/tag/run filters; rename with tags, note, group «Kodeverk»; write call cannot run; run s-a → differs (500 vs saved 200); run s-b → same; differs filter.
- **Delete_one_delete_selected_and_delete_all_ask_first_where_they_should**: single delete immediate; delete selected and delete all confirm first (cancel keeps), confirm empties.
- **Without_the_proxy_saved_calls_are_readable_and_run_again_is_disabled**: proxy off → saved calls readable, run disabled, captured view says «Endpoint Discovery».
- **Automated_testplans_filter_search_planned_request_run_and_kept_exchange**: `?view=testplaner` 2 cases; search/filter; planned request «Not run yet»; run → Passed, exchange kept, badge «Every check held»; passed filter; exchange survives reload.

### AqrUs52881RunWorkflowTests.The_US_52881_testplan_runs_in_API_Quality_Review_on_captured_calls_and_a_wrong_answer_fails
1. Stand-in certificate from CurrentUser\My (thumbprint variable) with private key and trusted chain.
2. Import Skole; plan «US 52881» is Automatisert for API Quality Review.
3. Test data `us52881-barn`: 13 rows get synthetic ids; the stand-in answers FR04 wrongly.
4. Start the local HTTPS proxy session; a second headless Chromium logs in through it; status gets an authenticated credential.
5. «Kjør» on the plan → AQR autorun: «13 cases sent — 12 passed, 1 failed», FR04 Failed; stand-in answered 14 calls, 0 unauthorized; ≥13 stored case runs without response-body marker; proxy stopped.
Skip: needs `BIRKNEXT_AQR_STANDIN_PORT` + `BIRKNEXT_AQR_STANDIN_CERT_THUMBPRINT` (runner sets them when the trusted certificate exists).

### AutomatedTestplanToolWorkflowTests
- **Automated_renovate_testplan_opens_in_Dependency_Review_and_reads_the_files**: import an M2LB.Common-like archive with `renovate.json`; plan «M2LB.Common – Renovate…» is Automatisert for Dependency Review; run link `dependency-review…section=automation`; from the plan page run → Dependency Review automation section; every case `REN-*` with an answer, never «Passed»; at least one open case; case link has `draft=`.
- **Automated_API_testplan_with_test_data_opens_in_API_Quality_Review_and_says_why_it_waits**: import Skole; plan «US 52881» run link `api-quality-review…autorun=1`; test data `us52881-barn` exists; run → AQR plan toggled on and `atp-autorun-done` «Automatic run: …» (since 2026-12-10 it runs instead of waiting).

### ContractTestingWorkflowTests.REST_and_GraphQL_contracts_are_tested_a_broken_API_fails_with_findings_and_a_breaking_version_shows_its_impact
1. `ContractStandIn`; Development environment; approve a KeyValue id collection in Test Data.
2. Import REST (`/openapi.json`) and GraphQL (`/schema.graphql`) by URL in Contract checks (entered through the old `/api-quality-review/contracts` address), bind the endpoint, generate tests, pin the collection on NotReady tests.
3. Working API: run the ready tests of both (REST through the old `&view=tests` address — asserted to redirect to `?view=contracts&contract=…&cview=tests`; GraphQL through the canonical address) → REST 2 + GraphQL 3 Passed (via Execution Results).
4. Broken API: REST both Failed with findings on `name`/`id`; GraphQL «without id» Passed, the other two Failed with findings on `name`/`age`.
5. Import v2 of the REST contract: version 2, Changes shows 1 breaking (Child.name potentially breaking, Child.fullName compatible) and impact rows; stand-in got only documented requests.

### Kode67InApiQualityReviewWorkflowTests.The_old_page_opens_the_Kode67_testplan_and_each_case_says_who_it_runs_as
1. QA environment `pw-k67-qa`.
2. Old `/security-classification-review` → `/api-quality-review?view=testplaner&plan=m2lb-kode67-api-ende-til-ende`.
3. First case `atp-case-run-as` contains «Runs as»; a case with `data-ready=false` has a disabled run button titled «No sign-in as…».

### FrontendQualityReviewWorkflowTests.Defects_block_the_release_and_a_fixed_site_no_longer_shows_them
1. Development environment on the Podman stand-in (`BIRKNEXT_FQR_TARGET_URL`), six engines, release policy blocks on missing CSP.
2. Broken stand-in → Run: all 6 engines complete; disposition Blocked («Content Security Policy»); header, WCAG, CCH-005, runtime, axe, Lighthouse, ZAP 10010/10054 issues (no 10116).
3. Fixed → Run again: none of those families; ReviewRequired without «Coverage is partial»; 2 history runs; HTML export.
Skip: needs `BIRKNEXT_FQR_TARGET_URL` (runner `-FrontendQuality`).

### PerformanceTestReviewWorkflowTests.Scenario_run_baseline_slower_run_shows_the_regression_and_the_report_carries_it
1. Stand-in delay 20 ms; Local environment `pt-standin`.
2. `/performance-test-review`: New REST load test (empty state `pt-empty-new`, or `pt-home-new` on the load-test list when definitions exist).
3. Scenario `/api/items`, 2 VUs/12 s, P95 drift threshold; save; readiness Ready.
4. Run 1 (k6 in Podman): Completed, P95 < 150 ms, thresholds passed.
5. Promote to baseline v1.
6. Delay 250 ms → run 2: P95 > 200 ms, Regression against baseline v1; compare tab PotentialRegression.
7. HTML export carries the baseline comparison and `docker.io/grafana/k6`.
Skip: needs `BIRKNEXT_PERFORMANCE_TARGET_URL` (runner `-Performance`).

### PerformanceTestplansWorkflowTests.A_performance_case_run_automatically_is_listed_in_Automated_testplans_and_follows_the_plans_archive_status
1. Import Skole; API: first case of «US 52881» gets tool Performance + Automated.
2. Technical Testing workspace → sidebar Performance Test Review → «Automated testplans» (`?view=testplans`): 1 case, `data-recorded=none`.
3. Archive (API) + refresh → archived title; unarchive + refresh → not archived.

### PipelineReviewSecurityWorkflowTests.Security_checks_are_shown_per_pipeline_and_recorded_on_the_seeded_testplan_and_an_archived_plan_is_disabled
1. Import a pipeline archive (six M2LB services, `person-qa.yml` with disabled MSDO, Trivy before push, nightly rescan).
2. Technical Testing workspace: sidebar has Pipeline Review; plan «Sikkerhetsskanning i pipelines» badge «Sjekkes av Pipeline Review».
3. `/pipeline-review?view=security`: placeholder-scans Fail, code-scan Fail, every-pipeline-scans/image-scan-before-push/image-scan-blocks/nightly-rescan Pass; placeholder line «disabled».
4. «Testplans» view: SEC-01 now passed, SEC-06 failed, nothing recorded; Record → «Recorded»; again → «already recorded»; latest result by «Pipeline Review».
5. Archive → plan archived, Record disabled; cleanup unarchives.

### IntegrationTestingWorkflowTests.Old_address_redirects_handoff_and_a_journey_saved_with_its_exact_chain_is_prepared_in_suites
1. Import a synthetic archive; old `/technical-testing/integrations?stage=define` → `/technical-testing`.
2. Discover integration area: no link to the old page; link to `integration-journeys`.
3. Declare journey: 3 components, move one down, save → chain «pw-topic → Pw.Producer → Pw.Consumer», survives reload.
4. Prepare in suites → `its-page` with the journey context.

### IntegrationCatalogSeedWorkflowTests.M2lb_dev_template_is_reviewed_applied_restored_and_a_used_platform_is_kept
1. DEV + PROD environments; Target Environment settings `tab=integrations`: M2LB DEV template visible.
2. Review (0 overwritten) → apply → rows, `data-missing=0`.
3. Delete a row → `data-missing=1`; restore → 0.
4. A used platform cannot be deleted («Not deleted»).
5. PROD active → no template.

### SkolenaervaerQuickRunWorkflowTests
- **Development_environment_seeds_the_setup_runs_every_scenario_dry_and_cleans_up**: `/integration-quality-review?view=skolenaervaer` with a DEV environment: default setup «Connected Systems → Altinn» + seed; Run all → dry run with ready+blocked scenarios, each blocked one says why; run again → «2 lagrede kjøringer», Real calls link to the AQR plan `m2lb-skolenaervaer-api-ende-til-ende`; cleanup «Ryddet: 2 tørrkjøringer»; reload keeps it clean.
- **Production_environment_is_never_seeded_but_a_dry_run_still_sends_nothing**: PROD environment: no default setup/seed, not trusted, dry run without period lock, cleanup «Ryddet: 1 tørrkjøringer».

### SkolenaervaerChainWorkflowTests.Altinn_to_Bufdata_is_verified_end_to_end_and_a_broken_handoff_is_reported_as_what_it_is
1. `SkolenaervaerStandIn`; import the project and four source packages.
2. `/integration-suites`: discover and approve 4 sources, save context «Revision 1 saved»; generate composite draft.
3. Spec links: intake FR-008 Answers; period-lock OQ-26 open; Kode 6/7 K67-01 proposed → confirmed, K67-09 open.
4. Execution plan 7 stages in order; approve; preflight FullE2E; authorize; run → FullE2EVerified (7 stages, 6 correlations, 2 POSTs).
5. mm-reject → Incomplete (mm TimedOut); wrong-correlation → WrongCorrelation.

### NavigationWorkflowTests
- **All_modules_lists_every_module_once_and_every_enabled_module_opens**: `/all-modules` ≥ 60 unique modules, disabled never linked, at least one hidden by the workspace view; search «declared journeys» → 1; every enabled route opens without «nothing at this address» or page errors.
- **A_module_outside_the_workspace_opens_without_switching_it_and_the_choice_survives_a_reload**: Manual Testing workspace; open `/api-quality-review` → outside-view banner, no sidebar link, workspace unchanged; Back/Forward; choose Technical Testing → survives reload.

### CoreTesterJourneyWorkflowTests (one shared `JourneyAsync(technical)`)
- **Manual_testing_core_journey_from_import_to_the_report** / **Technical_testing_core_journey_from_import_to_the_report**: import; create an empty testplan; Discover: add «valid attendance report» to it; optional new plan from selection; prepare the case, edit, save; statuses UnderReview → NeedsClarification → UnderReview → Accepted («Godkjent for kjøring»); new own case (kind Manual / Technical); group + sub-group, move the case, reload, `suiteId` via API; bind environment; plan execution Passed; Testrapport JSON has groups and results.

### TestDataWorkflowTests.Kode67_link_edit_delete_and_restore_of_the_built_in_set_keeps_the_edit
1. Development environment; Maintenance: restore the Kode 6/7 built-in set → «Everything is present».
2. `/test-data?set=kode67`: built-in group, `kode67-barn` «Seeded».
3. Edit `kode67-saksbehandlere` → «Edited»; delete `kode67-sok-testbarn` (built-in note) → «1 item in Kode 6/7» removed.
4. Group restore → row back unedited, the edit kept; Maintenance shows «edited by you» and restore enabled.
