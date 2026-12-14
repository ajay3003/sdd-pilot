# Tool-page tab coverage (Verktøy)

Which tab of the six tool pages (plus Contract checks) is reached by which Playwright workflow test, whether the test asserts what the tab shows, and whether it is a full tester journey (act on the tab, reach the outcome, check the outcome where a later page reads it) or only opens the tab.

All classes are in `frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/`. New in this round: `ToolTabsRealM2lbTests` (real M2LB import) and `ToolTabsStandInTests` (stand-ins and synthetic data).

**Columns.**
- *asserts content?* yes = tab-specific text/rows/attributes are asserted; partial = only aria/visibility/length/no-error; no = the tab is only used.
- *full journey?* yes = the tester's action on the tab is carried to its outcome and the outcome is checked (on the tab and where a later page reads it); **open only** = the test only opens the tab and checks that it renders.
- *data*: real M2LB = `testdata/M2LB.zip` + `M2LB.Common.zip` imported through `Fixtures/RealM2lbImport.cs`; stand-in = a local HttpListener/route stand-in; synthetic = `SyntheticProjects` import (US 52881 technical plan) or `testdata/journeys/`.

**Gating.** Real-data tests need `BIRKNEXT_M2LB_MANUAL_ARCHIVE` + `BIRKNEXT_M2LB_COMPONENT_ARCHIVES` (runner `-M2lbArchive` / `-M2lbComponentArchives`). Without them they SKIP while the runner still prints «ALL WORKFLOW TESTS PASSED»: read the results table. PTR journeys need `-Performance` (k6 target), FQR journeys need `-FrontendQuality` (stand-in site).

Run results of the new tests are in [Results of the new tests](#results-of-the-new-tests).

## API Quality Review (`/api-quality-review`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Review real calls (landing groups/headings) | URL | AqrRealCallsWorkflowTests.Review_real_calls_has_both_tabs_and_keeps_the_advanced_review | yes | open only | stand-in |
| Review real calls › Captured: search, filters, open, save selected | URL + `rcw-show-all` | AqrRealCallsWorkflowTests.Captured_calls_search_filter_open_and_save_selected | yes | yes | stand-in |
| Captured › call detail, save, then Seen in real use | `rcw-open`, `rcw-save-selected` | ToolTabsStandInTests.Api_Quality_Review_real_calls_are_saved_and_Seen_in_real_use_categories_filter_and_open_their_verdicts | yes (call ids, detail text, «Saved 2 calls») | yes | stand-in proxy |
| Captured › Edit & resend › compare › save copy | `rcw-edit` | AqrRealCallsWorkflowTests.Edit_and_resend_compares_with_the_original_and_saves_the_changed_call | yes | yes | stand-in |
| same, GraphQL getBarn B022-0059 → B022-0108 | `rcw-edit` | TesterJourneysRealM2lbTests.Edit_and_resend_of_a_GraphQL_barn_call_from_B022_0059_to_B022_0108_shows_the_hidden_child_and_saves_an_edited_copy | yes | yes | real M2LB Test Data + proxy stand-in |
| Review real calls › Saved: search, tag, rename, run again, compare | `rcw-view[data-key=saved]` | AqrRealCallsWorkflowTests.Saved_calls_search_filter_rename_run_again_and_compare | yes | yes | stand-in |
| Saved › delete one/selected/all | testid | AqrRealCallsWorkflowTests.Delete_one_delete_selected_and_delete_all_ask_first_where_they_should | yes | yes | stand-in |
| Captured/Saved without the proxy | testid | AqrRealCallsWorkflowTests.Without_the_proxy_saved_calls_are_readable_and_run_again_is_disabled | yes | yes | stand-in |
| Seen in real use › KPIs, category tabs `siru-cat-*` (reachability, performance, All) filter the verdicts; a verdict opens | `siru-cat-*` | ToolTabsStandInTests.Api_Quality_Review_real_calls_are_saved_and_Seen_in_real_use_categories_filter_and_open_their_verdicts | yes (counts per category, rows match the category, verdict text) | yes | stand-in proxy |
| Review run → result | `aqr-run` | ApiQualityReviewWorkflowTests.Defects_are_found_and_a_fixed_API_no_longer_shows_them | partial | yes (fix → findings gone) | stand-in API |
| Result › Overview (key issues, coverage) | `aqr-tab-overview` | ApiQualityReviewWorkflowTests.Defects_are_found_… | partial | open only | stand-in API |
| same | same | ToolTabsStandInTests.Api_Quality_Review_review_findings_prepare_a_test_and_an_automated_case_run_is_recorded_in_the_Testrapport | yes (15 key issues with rule ids) | yes | stand-in API (broken) |
| Result › Contracts | `aqr-tab-contracts` | same new test | yes («1 of 1 service had a usable contract», 7 check ids) | yes | stand-in API |
| Result › Security (CORS rows, headers, docs exposure) | `aqr-tab-security` | same new test | yes (CORS wildcard+credentials «Issue detected», `/openapi.json` «AsExpected») | yes | stand-in API |
| Result › Performance / REST (response times) | `aqr-tab-performance`, `aqr-tab-rest` | same new test | yes (slow `/api/children` ≈2 s) | yes | stand-in API |
| Result › GraphQL, Errors, HTML export | `aqr-tab-*` | ApiQualityReviewWorkflowTests.Defects_are_found_… | yes | open only | stand-in API |
| Result › Findings → «Prepare test» → case opens in its testplan | `aqr-tab-findings`, `ptf-*` | ToolTabsStandInTests.Api_Quality_Review_review_findings_… | yes (prepared title, plan US 52881, origin run) | yes — opens in Technical Testing (D1 fixed, run 10) | stand-in API + synthetic plan |
| Automated testplans: filter, search, run, kept exchange | `?view=testplaner` | AqrRealCallsWorkflowTests.Automated_testplans_filter_search_planned_request_run_and_kept_exchange | yes | yes | stand-in |
| Automated testplans: US 52881 UT01 run → Passed, FR04 (wrong answer) → Failed, both recorded and kept after reload; Testgjennomføring/Testrapport show both | `atp-run` | ToolTabsStandInTests.Api_Quality_Review_review_findings_… | yes (`atp-case-result[data-outcome]`, stored status by «API Quality Review», «kjørt av API Quality Review») | yes | synthetic plan + TLS stand-in `aqr-standin.birknext.test` through the Local HTTPS proxy (gate `BIRKNEXT_AQR_STANDIN_PORT` / `_CERT_THUMBPRINT`) |
| Automated testplans: US 52881 autorun, 12 pass / 1 fail | link autorun=1 | AqrUs52881RunWorkflowTests.The_US_52881_testplan_runs_in_API_Quality_Review_on_captured_calls_and_a_wrong_answer_fails | yes | yes | synthetic + TLS stand-in |
| Automated testplans: autorun says why it waits | plan link | AutomatedTestplanToolWorkflowTests.Automated_API_testplan_with_test_data_opens_in_API_Quality_Review_and_says_why_it_waits | yes | yes | synthetic |
| Automated testplans: Kode 6/7 «Runs as» | redirect | Kode67InApiQualityReviewWorkflowTests.The_old_page_opens_the_Kode67_testplan_and_each_case_says_who_it_runs_as | yes | open only | synthetic |
| Automated testplans: seeded M2LB plans run and record Blocked | plan link | SeededTestplansInToolsRealM2lbTests.Seeded_testplans_of_the_real_M2LB_import_run_in_their_tools_record_back_and_show_in_the_reports | yes | yes | real M2LB |
| Automated testplans: archived/restored/deleted copies | URL | TesterJourneysRealM2lbTests.Archived_copies_of_automated_seeded_plans_cannot_be_run_in_the_tools_restored_ones_can_and_deleted_ones_are_gone | yes | yes | real M2LB |
| Testplans checked by API review | `?view=api-review` | ApiReviewCheckedWorkflowTests.A_case_checked_by_API_review_gets_its_result_from_a_stored_review_run_and_an_archived_plan_is_disabled | yes | yes | synthetic |
| same | URL | SeededTestplansInToolsRealM2lbTests.Seeded_testplans_… | partial | open only | real M2LB |

### Contract checks (`/api-quality-review?view=contracts`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Modes import/configure/coverage/review | URL `&mode=` | ToolViewsWorkflowTests.Frontend_Performance_and_Contract_check_views_open_by_address | partial | open only | ContractStandIn |
| Import by URL → Operations/Tests/Changes, run, Execution Results | `ct-open-import` | ContractTestingWorkflowTests.REST_and_GraphQL_contracts_are_tested_a_broken_API_fails_with_findings_and_a_breaking_version_shows_its_impact | yes | yes | ContractStandIn |
| Import by URL → Configure environment: the URL contract is not offered and the note says why (`ct-configure-unscoped`) | `ct-mode-configure` | ToolTabsStandInTests.Contract_checks_import_configure_run_chain_cover_review_and_retire_a_contract_version | yes (note text, contract not selectable) | yes (by design: a file/URL import belongs to no project) — the note shows (D5 fixed, run 10) | ContractStandIn |
| Tests: test data pin + run → Execution Results all Passed | `ct-tab-tests` | same | yes | yes | ContractStandIn |
| Chains: accept → approve → run | `cview=chains` | same | yes («Search then details» Passed ×2) | yes | ContractStandIn |
| Coverage | `cview=coverage` | same | yes (operations-executed 2/2) | yes | ContractStandIn |
| Contract review: choice kept after reload | `ct-mode-review` | same | yes («chosen …@v1 (kept after reload)») | yes | ContractStandIn |
| Lifecycle & retention: deprecate, kept after reload | `cview=lifecycle` | same | yes (Deprecated) | yes | ContractStandIn |
| Import › From Source Analysis (M2LB contract) → Configure environment preview/apply → Project coverage | `ct-import-source-mode` | ToolTabsRealM2lbTests.Contract_checks_import_an_M2LB_source_contract_configure_its_environment_and_see_it_in_project_coverage | yes («37 contract(s) in 11 module(s)», binding applied, «Nothing was sent to any API.», tests n/) | yes | real M2LB, local profile `127.0.0.1:9` |

## Integration Quality Review (`/integration-quality-review`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Review landing, subject selector, Run → report, export | URL, `iqr-run` | IntegrationQualityReviewRealM2lbTests.Every_view_of_Integration_Quality_Review_works_on_M2LB_and_the_read_only_review_gives_a_report | partial | open only | real M2LB |
| Run → result tab Overview (findings line, 10 domain cards, runtime evidence) | `iqr-run`, `iqr-tab-overview` | ToolTabsRealM2lbTests.Integration_Quality_Review_result_tabs_Skolenaervaer_pack_and_scenario_capability_show_their_own_content_on_M2LB | yes | yes | real M2LB |
| Result tabs Configuration … Data quality (one per domain) | `iqr-tab-<slug>` | same | yes (each tab shows its own domain rows or its own empty statement) | yes | real M2LB |
| Result › Findings («Prepare test» or no-findings statement) | `iqr-tab-findings` | same | yes (M2LB gives 0 findings → the no-findings statement) | yes (no finding to prepare) | real M2LB |
| History: the run is stored, reload → «Previous runs» opens the same result | `iqr-history-toggle` | same | yes (same outcome, findings, domains) | yes | real M2LB |
| Setup & evidence stages | `iqr-view-setup-evidence` | IntegrationQualityReviewRealM2lbTests.Every_view_… | yes | open only | real M2LB |
| Skolenærvær › Oversikt (context, guided steps, source evidence, configuration, test data, flows) | `?view=skolenaervaer` | ToolTabsRealM2lbTests.Integration_Quality_Review_result_tabs_… | yes | yes | real M2LB |
| Oversikt › «Fortsett oppsettet» → Guided Setup focused on the next required step | `snt-setup-continue` | same | yes (focus on first required non-ready `js-step`, each open step names its blocker/action) | yes | real M2LB |
| Flyter Utdanningsdata / Rapportmottak / Periodeavslutning by address (`?tab=…&setup=continue`) | URL | same | yes | yes | real M2LB |
| Utdanningsdata › step action → Integration Catalog proposals | `js-step-action` | same | yes (`ip-pack-proposal`) | yes | real M2LB |
| Sikkerhet (Gradert tilgang) → full review → Kode 6/7 testplan in AQR | `snt-area-Security`, `sc-open-full-review` | same | yes (plan selected with cases; not run) | yes — the AQR page opens with the plan selected (D2 fixed, run 10) | real M2LB |
| Verifisering › Runtime Message Verification | `snt-subtab-*` | same | yes (read-only scope, panel) | open only (verify reads protected telemetry) | real M2LB |
| Verifisering › Source / Architecture Checks → summary action «Add the integration for M2LB application» → Target Environment › Integrations → Period Closed (or Education CDC) proposal «Review & add» with the M2LB.zip evidence → saved → bound in Setup & evidence → rules assessed | `snt-rules-summary-action`, `ip-pack-proposal-review`, `ip-edit-*`, `#iqr-source-integration`, `iqr-primary` | same | yes (action label, reason names Education CDC/Period Closed, saved row bound, ≥1 rule not NotAssessed) | yes (D3 fixed, run 10: `skoleadapter-no-person` → Conforms) | real M2LB |
| Skolenærvær quick run DEV/PROD, dry runs, Rydd opp | URL | SkolenaervaerQuickRunWorkflowTests.Development_environment_seeds_the_setup_runs_every_scenario_dry_and_cleans_up; …Production_environment_is_never_seeded_but_a_dry_run_still_sends_nothing | yes | yes | none (invalid host) |
| Period lock + History registration | URL | IntegrationQualityReviewRecordRealM2lbTests.A_real_period_lock_against_a_local_stand_in_is_registered_once_a_dry_run_never_and_an_unreachable_target_fails | yes | yes | real M2LB + stand-in |
| Setup & evidence › Integration journeys › Scenario capability | `ijp-tab-scenarios` | ToolTabsRealM2lbTests.Integration_Quality_Review_result_tabs_… | yes (what each scenario needs, how far verifiable) | open only (read-only matrix) | real M2LB |

## Frontend Quality Review (`/frontend-quality-review`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Page views Review / Automated testplans | URL, click | ToolViewsWorkflowTests.Frontend_Performance_and_Contract_check_views_open_by_address | partial | open only | ContractStandIn |
| Run → Coverage, Summary, Issues, History, Export; fix → issues gone | `fqr-tab-*` | FrontendQualityReviewWorkflowTests.Defects_block_the_release_and_a_fixed_site_no_longer_shows_them | yes | yes | Podman stand-in site |
| Run → Summary key issue opened | `fqr-tab-summary` | ToolTabsStandInTests.Frontend_Quality_Review_run_issues_evidence_history_and_the_result_is_recorded_in_the_testplan | yes | yes | stand-in site (broken) |
| Issues: CSP issue opened with pages and source-finding evidence | `fqr-tab-issues` | same | yes | yes | stand-in site |
| Coverage (engine matrix) | `fqr-tab-coverage` | same | yes (6 engines) | yes | stand-in site |
| Evidence: source findings behind the issues | `fqr-tab-evidence` | same | yes | yes | stand-in site |
| History: run stored for the Target Environment | `fqr-tab-history` | same | yes | yes | stand-in site |
| Automated testplans: case judged from latest run, «Record in testplans»; Testgjennomføring/Testrapport | `?view=testplans`, `fqt-record-all` | same | yes («Recorded 1 result: 0 passed, 1 failed.», «kjørt av Frontend Quality Review») | yes | stand-in site + synthetic plan |
| Automated testplans (seeded/archived) | URL | SeededTestplansInToolsRealM2lbTests…; TesterJourneysRealM2lbTests.Archived_copies_… | partial | open only | real M2LB |

## Performance Test Review (`/performance-test-review`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Load tests list + New REST/GraphQL | URL | ToolViewsWorkflowTests.Frontend_Performance_and_Contract_check_views_open_by_address | yes | open only | ContractStandIn |
| Real calls: saved calls listed; DELETE cannot become a step; «New load test from selected» | `pt-page-views[data-key=real-calls]` | ToolTabsStandInTests.Performance_Test_Review_real_calls_become_a_load_test_that_runs_gets_a_baseline_and_is_recorded_in_a_testplan | yes | yes | proxy stand-in + k6 target |
| Editor › Scenario (steps from the saved calls) | `pt-tab-scenario` | same | yes | yes | k6 target |
| Editor › Workload, Thresholds (2 VU/12 s, P95 drift), save | `pt-tab-workload`, `pt-tab-thresholds` | same | yes | yes | k6 target |
| Editor › Overview (summary + next step) | `pt-tab-overview` | same | yes | yes | k6 target |
| Editor › Resources: observation on without a component blocks readiness; a component resolves it | `pt-tab-resources` | same | yes (`resource-config` blocking → resolved) | yes | k6 target |
| Editor › Run → Results, History baseline, slower run → Compare regression | `pt-tab-*` | same; PerformanceTestReviewWorkflowTests.Scenario_run_baseline_slower_run_shows_the_regression_and_the_report_carries_it | yes | yes | k6 target |
| Automated testplans: case prepared as a load test → run refused while the environment is unbound (says why) → bound → run recorded → Testgjennomføring | `ptp-case-prepare`, `ptp-case-run` | ToolTabsStandInTests.Performance_Test_Review_… | yes | yes — recorded «Performance Test Review» (D4 fixed, run 9); «Prepare» opens the editor: **D6 fixed** (runs 11, 12) | k6 target + synthetic plan |
| Automated testplans: listed, archive status | nav | PerformanceTestplansWorkflowTests.A_performance_case_run_automatically_is_listed_in_Automated_testplans_and_follows_the_plans_archive_status | yes | yes | synthetic |
| Automated testplans (seeded/archived) | URL | SeededTestplansInToolsRealM2lbTests…; TesterJourneysRealM2lbTests.Archived_copies_… | partial | open only | real M2LB |

## Pipeline Review (`/pipeline-review`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Section tabs (all) | `pr-tabs[data-key]` | DependencyAndPipelineReviewRealM2lbTests.Dependency_Review_and_Pipeline_Review_show_every_section_and_view_on_M2LB | partial | open only | real M2LB |
| Overview: counts, DEV/QA validation cards, M2LB triggers and artifacts | `data-key=overview` | ToolTabsRealM2lbTests.Pipeline_Review_section_tabs_show_M2LB_pipelines_stages_templates_and_environments | yes | yes (read-only review) | real M2LB |
| Flow: every pipeline with its M2LB stages | `data-key=flow` | same | yes | yes | real M2LB |
| Findings: grouped, naming M2LB pipelines | `data-key=gaps` | same | yes | accept / dismiss / undo covered by FindingDecisionsRealM2lbTests (c40f42e1) | real M2LB |
| Tests: gating matrix and test steps | `data-key=tests` | same | yes | yes | real M2LB |
| Security: six checks with results | `?view=security` | same; PipelineReviewSecurityWorkflowTests.Security_checks_are_shown_per_pipeline_and_recorded_on_the_seeded_testplan_and_an_archived_plan_is_disabled | yes | yes | real M2LB / synthetic |
| Testplans: «Record in testplans» on the seeded plan; Testgjennomføring/Testrapport «kjørt av Pipeline Review» | `pr-page-views` | same new test; SeededTestplansInToolsRealM2lbTests… | yes | yes | real M2LB |
| Environments: DEV/QA cards, deployments, progression | `data-key=environments` | same new test | yes | yes | real M2LB |
| Dependencies: pipelines with roles and stage templates | `data-key=dependencies` | same new test | yes | yes | real M2LB |
| Changes: comparison or «only one snapshot» | `data-key=changes` | same new test | yes | yes | real M2LB |

## Dependency Review (`/dependency-review`)

| Tab › inner tab | reached by | covered by (class.method) | asserts content? | full journey? | data |
|---|---|---|---|---|---|
| Landing, sections, export | URL, `dr-section` | DependencyAndPipelineReviewRealM2lbTests.Dependency_Review_and_Pipeline_Review_show_every_section_and_view_on_M2LB | partial | open only | real M2LB |
| Review with M2LB.Common included | `dr-landing-primary` | ToolTabsRealM2lbTests.Dependency_Review_source_sections_show_M2LB_and_M2LB_Common_rules_packages_and_versions | yes | yes | real M2LB |
| Update flow (Renovate rules, groups, never-updated Parquet.Net) | section | same | yes | yes | real M2LB |
| Findings (need review, coverage limitations) | section | same | yes | accept / dismiss / undo covered by FindingDecisionsRealM2lbTests (c40f42e1) | real M2LB |
| Dependency mapping (M2LB.Common package at 6.3.0) | section | same | yes | yes | real M2LB |
| Rule check: select a package → Patch/Minor/Major scenarios | `rc-package-run` | same | yes | yes | real M2LB |
| Usage, Version differences, Policy & updates, Source scope, Technical details | section | same | yes | yes | real M2LB |
| History + «Review again» stores a second run | `dr-history` | same | yes | yes | real M2LB |
| Automation (seeded Renovate plan) | plan link | SeededTestplansInToolsRealM2lbTests…; TesterJourneysRealM2lbTests.A_deleted_seeded_Renovate_plan_leaves_Dependency_Review_and_Hent_pa_nytt_fra_BirkNext_brings_it_back_fresh; AutomatedTestplanToolWorkflowTests.Automated_renovate_testplan_opens_in_Dependency_Review_and_reads_the_files | yes | yes | real M2LB / synthetic |
| Evidence chooser (four modes) | `dr-landing-other` | ToolTabsStandInTests.Dependency_Review_SBOM_deployed_evidence_and_inventory_journeys_end_in_stored_health_results | yes | yes | synthetic `testdata/journeys/dependency-review` |
| Review SBOM: packages.lock.json validate (NuGet, offline) | `dr-mode-sbom` | same | yes («7 dependencies») | yes (validation only) | synthetic |
| Review SBOM: image build SBOM → health → Summary, Findings, Dependencies, Evidence, History | same | same | yes | yes | synthetic |
| Review SBOM: deployed QA SBOM validated | same | same | yes («8 dependencies») | yes | synthetic |
| Deployed evidence: build vs QA SBOM → Differences, Target, History | `dr-mode-deployed` | same | yes (older openssl-libs, extra curl-libs) | yes | synthetic |
| Deployed evidence: capture from a stand-in Blazor site → comparison | `dh-deployed-target` | same | yes («3 deployed artifacts», PersonService.Web) | yes | in-test boot-manifest stand-in |
| Existing inventory → health with Automation | `dr-mode-inventory` | same | yes («Not assessed in this run») | yes | synthetic |

## Results of the new tests

**All calls in these runs went to local stand-ins and the isolated stack** (fresh Postgres database per run, the runner's own API/web ports, AQR TLS stand-in `aqr-standin.birknext.test`, k6 performance stand-in, frontend stand-in site; M2LB data only as the local `testdata` ZIPs). **Nothing was sent to M2LB QA, TT02 or any other protected environment.**

Runner: `scripts/run-workflow-tests.ps1 -FrontendQuality -Performance -M2lbArchive …\testdata\M2LB.zip -M2lbComponentArchives …\testdata\M2LB.Common.zip -Classes ToolTabsRealM2lbTests,ToolTabsStandInTests` (published, not `-NoPublish`). Call the script with `&` from PowerShell: through `powershell -File` a comma list reaches `-Classes` as one string and the runner stops with «Unknown workflow test class».

Runs after the D1–D5 fixes (2135b6a8) and the new D3 journey step:
- **Run 9** (2026-12-12 22:49, `birknext_wf_20261212_224921`, OutDir `%TEMP%\birknext-wf-dfix2`, fresh publish).
- **Run 9b** (2026-12-12 23:35, `birknext_wf_20261212_233509`, same OutDir, `-NoPublish`, IQR test alone after the step-25 fix).
- **Run 10** (2026-12-12 23:47, `birknext_wf_20261212_234700`, OutDir `%TEMP%\birknext-wf-dfix3`, fresh publish). Its screenshots of the D-steps and of D6 are copied to `%TEMP%\birknext-wf-dfix3\shots\`; all screenshots are in `%TEMP%\birknext-shots\E\`.

| Test | Run 9 | Run 10 | Notes |
|---|---|---|---|
| ToolTabsRealM2lbTests.Pipeline_Review_section_tabs_show_M2LB_pipelines_stages_templates_and_environments | **Passed** (1:50) | **Passed** (1:01), 11/11 | — |
| ToolTabsRealM2lbTests.Dependency_Review_source_sections_show_M2LB_and_M2LB_Common_rules_packages_and_versions | **Passed** (0:49) | **Passed** (0:41), 12/12 | — |
| ToolTabsRealM2lbTests.Contract_checks_import_an_M2LB_source_contract_configure_its_environment_and_see_it_in_project_coverage | **Passed** (2:16) | **Passed** (3:54), 3/3 | — |
| ToolTabsRealM2lbTests.Integration_Quality_Review_result_tabs_Skolenaervaer_pack_and_scenario_capability_show_their_own_content_on_M2LB | Failed (2:28), 24/26: step 22 timed out (not reproduced), step 25 test bug (fixed) | **Passed** (3:40), 26/26 (run 9b: **Passed** 10:37, 26/26) | D2 (step 22) and D3 (step 25) fixed |
| ToolTabsStandInTests.Api_Quality_Review_real_calls_are_saved_and_Seen_in_real_use_categories_filter_and_open_their_verdicts | **Passed** (0:29) | **Passed** (0:28), 8/8 | — |
| ToolTabsStandInTests.Api_Quality_Review_review_findings_prepare_a_test_and_an_automated_case_run_is_recorded_in_the_Testrapport | **Passed** (3:22) | **Passed** (3:32), 12/12 | D1 fixed (step 8) |
| ToolTabsStandInTests.Contract_checks_import_configure_run_chain_cover_review_and_retire_a_contract_version | **Passed** (6:24) | **Passed** (5:17), 7/7 | D5 fixed (step 2) |
| ToolTabsStandInTests.Performance_Test_Review_real_calls_become_a_load_test_that_runs_gets_a_baseline_and_is_recorded_in_a_testplan | **Passed** (4:21), 14/14 | Failed (5:33), 10/14 | D4 fixed (run 9 step 14: «Bestått … · Performance Test Review»); run 10 steps 10, 11, 13, 14 → **D6** |
| ToolTabsStandInTests.Dependency_Review_SBOM_deployed_evidence_and_inventory_journeys_end_in_stored_health_results | **Passed** (1:23) | **Passed** (0:35), 7/7 | — |
| ToolTabsStandInTests.Frontend_Quality_Review_run_issues_evidence_history_and_the_result_is_recorded_in_the_testplan | **Passed** (3:18) | **Passed** (2:46), 8/8 | — |

Every run reported «page errors: 0» (D2's crash also showed as a page error before the fix).

Runs after the D6 fix (2026-12-13, `ToolTabsStandInTests` with `-Performance`, M2LB.zip + M2LB.Common.zip; the Frontend Quality Review test is skipped without `-FrontendQuality`):

| Run | When | Database | OutDir | Publish | Result | PTR journey |
|---|---|---|---|---|---|---|
| **Run 11** | 2026-12-13 02:15–02:32 | `birknext_wf_20261213_021505` | `%TEMP%\birknext-wf-d6` (trx kept as `results\run1-ToolTabsStandInTests.trx`) | fresh | **5 passed**, 1 skipped (FQR), 48/48 steps, page errors 0 | **Passed** (2:42), 14/14; step 10 «Load test: Load: children list stays fast … · 1 request» |
| **Run 12** | 2026-12-13 02:32–02:42 | `birknext_wf_20261213_023244` | `%TEMP%\birknext-wf-d6` | `-NoPublish` | **5 passed**, 1 skipped (FQR), 48/48 steps, page errors 0 | **Passed** (2:46), 14/14 |

What the fixed D-steps saw (run 10):
- **D1 (AQR step 8):** opened `technical-testing/plan?draft=…&case=manual-…`.
- **D2 (IQR step 22):** API Quality Review opens with «Kode 6/7 – API-kall ende til ende» selected and 10 cases; 7 graded-access requirements listed, page errors 0.
- **D3 (IQR step 25):** action «Add the integration for M2LB application», reason names «Skolenærvær – Education CDC or Skolenærvær – Period Closed». Known gaps 2026-12-14: when an earlier run added Education CDC from the proposal without its CDC source table, the reason is «1 integration added but not identified: <name> needs the CDC source table …» and the action «Complete <name> in Integrations»; the journey accepts both. Target Environment › Integrations: the ready Period Closed proposal → «Review & add» with evidence `M2LB.zip` → «Integration saved · Review still needed: 1 (Consumer mapping).», its catalog row is bound. In Setup & evidence the M2LB source is bound to it. Rules `[NotAssessed ×4]` → `[NotAssessed, Conforms, NotAssessed, NotAssessed]` (`skoleadapter-no-person` Conforms).
- **D4 (PTR step 14, run 9):** «… 1 testtilfelle Bestått 12.12.2026 23:28 · Performance Test Review».
- **D5 (Contract step 2):** «1 contract(s) imported from a file or URL are not listed: they belong to no project. …» with M2LB chosen.

The D3 step was rewritten for the new journey. The first version matched the proposal card by its title, but the title describes the flow («Skolenærvær – Period closed → Bufdata»). It now matches by the card's template key (`data-template`) and takes the card that is ready to add (`data-ready`), as a tester would. All assertions stay strict.

`TesterJourneysRealM2lbTests` was not rerun: no product code changed in this round. Its last run (2026-12-12 21:32, `%TEMP%\birknext-wf-dfix`, with the D1–D5 fixes) was **10/10 passed**.

Earlier runs before the fixes: run 6 (`birknext_wf_20261212_152826`) and run 8 (`birknext_wf_20261212_171138`) failed exactly on D1–D5.

Values the passing steps saw:
- **IQR on M2LB:** «Completed with limitations»; 0 findings; 6 of 10 domains; every result tab shows its own domain rows; History reopens the stored run; Oversikt / Fortsett oppsettet / Flyter / Utdanningsdata → Integration Catalog proposals; Scenario capability lists 36 scenarios.
- **Dependency Review on M2LB:** 2 repositories, 649 declarations, 107 NuGet packages, 54 rules; Rule check «212 updates checked»; «Review again» adds a stored run.
- **AQR:** UT01 → Passed and FR04 (wrong answer from the TLS stand-in) → Failed. Both are recorded by «API Quality Review», kept after reload, and shown in Testgjennomføring and Testrapport.
- **PTR:** k6 sends 39 `/api/items` requests (6 users, 15 s), exactly what the stand-in served. A slower second run shows «Potential regression» on P95. The testplan case is refused while the environment is not bound; after binding it is recorded.
- **FQR:** «Recorded 1 result: 0 passed, 1 failed.»; Testrapport «kjørt av Frontend Quality Review».
- **Dependency Review SBOM/deployed:** 7/8 dependencies; differences openssl-libs 3.3.2-1.azl3 and curl-libs; capture «3 deployed artifacts».

## Product defects found

All assertions are kept strict. Screenshots are from run 6 unless noted. **D1–D5 are fixed** in 2135b6a8 and proven by the runs in [Results of the new tests](#results-of-the-new-tests). **D6 is fixed** (2026-12-13; runs 11 and 12).

**D1. «Prepare test» links a technical testplan's case to the Manual Testing editor, which says the testplan does not exist.** — **Fixed** (2135b6a8; run 10 AQR step 8 opens `technical-testing/plan?draft=…`).
- Where: `frontend/BirkNext.Web/Services/FindingTestPreparation.cs:65`. `CaseHref` always returns `manual-testing/plan?draft=…`; it should use the plan's own workspace route (`TestingWorkspaceRoutes.Plan(technical)`).
- Proof: `shots-run6\E\tt-aqr-08-*.png` shows «Testplanen i lenken finnes ikke (lenger) i dette prosjektet».

**D2. Leaving the Skolenærvær pack while it loads crashes the next page («This page could not be shown»).** — **Fixed** (2135b6a8: the CTS is cancelled, not disposed; run 10 IQR step 22 passes, page errors 0).
- Where: `Components/SkoleNaervaerPack.razor:1248` reads `_disposed.Token` after `Dispose()` (`:1381-1385`) has disposed the CancellationTokenSource. The `ObjectDisposedException` is not caught (`:1251` catches only Http/TaskCanceled/Json/NullReference), so the app's ErrorBoundary replaces the page the tester went to (API Quality Review › Kode 6/7 testplan).
- Proof: `shots-run6\E\tt-iqr-22-*.png`; browser console in `logs\tests-ToolTabsRealM2lbTests.log` (`System.ObjectDisposedException: CancellationTokenSource_Disposed at SkoleNaervaerPack.LoadQuickRunAsync`).

**D3. Source / Architecture Checks offers «Choose M2LB application evidence», but there is nothing to bind it to.** — **Fixed** (2135b6a8: the action is now «Add the integration for M2LB application» → Target Environment › Integrations; run 10 IQR step 25 adds Period Closed, binds M2LB.zip and gets `skoleadapter-no-person` Conforms).
- The action leads to Setup & evidence, which offers only «Skolenærvær – Altinn report intake».
- The M2LB application role binds through its own integrations, Education CDC and Period Closed (`SkoleNaervaerJourneyPack.cs:204`, `TestPackSources.cs:17-25`). Neither is in the Target Environment's catalog; the Utdanningsdata step shows both as *ambiguous* proposals.
- Where:
  - `Components/SkoleNaervaerPack.razor:1129-1147`: `RulesRootCause` offers the binding action without checking that the role has an integration.
  - `TestPackSources.cs:160-168`: «Review … and bind one in IQR Evidence» even when `names` is empty.
- Proof: `shots-run6\E\tt-iqr-25-*.png`. The step's failure text lists what is offered.
- The rules stay NotAssessed. The summary should send the tester to configure the integration first.

**D4. Performance Test Review records a testplan result as «local-user», not as the tool.** — **Fixed** (2135b6a8: `RecordScenarioResultRequest.RunBy` «Performance Test Review»; run 9 PTR step 14 «Bestått … · Performance Test Review»).
- Testgjennomføring shows «… Bestått · local-user», while API Quality Review, Frontend Quality Review and Pipeline Review record «kjørt av {tool}».
- Where: `Pages/PerformanceTestReview.razor:625-633`. `RecordOnCaseAsync` uses the manual `RecordResultAsync`, not a tool write-back.
- Proof: `%TEMP%\birknext-wf-tooltabs-standin\shots-run8\E\tt-ptr-14-*.png`; the row reads «… Bestått 12.12.2026 17:34 · local-user».
- 2026-12-13 follow-up (TEST-REPORT F3): D4 fixed «By» but the result was still stored as Origin = Manual, so Testgjennomføring and the Testrapport said «registrert manuelt». The server now stores an allow-listed tool's result as Origin = Tool; PTR step 15 asserts it (run 2, `birknext_wf_20261213_110015`: «kjørt av Performance Test Review», origin Tool). The PTR journey now starts a new test round when the shared seeded US 52881 plan's case already has another tool's result (run 1 failed steps 10–15 on «Bestått · API Quality Review» from the AQR journey of the same class).

**D5. The new Configure-environment note for file/URL contracts (`ct-configure-unscoped`) can never show.** — **Fixed** (2135b6a8: counted from the full contract list; run 10 Contract step 2 shows the note with M2LB chosen).
- Where: `Pages/ContractTesting.razor:704` loads `_contracts` per selected project (`ProjectContractsAsync(Project)`). So `unscoped` (`:1866-1872`) is always 0 once a project is chosen. With «All projects», the «Choose the project above» branch shows instead.
- Proof: `shots-run6\E\tt-ct-02-*.png` (M2LB chosen, the URL contract absent, no note).

**D6. Performance Test Review › Automated testplans: «Prepare» pressed while the page is still loading shows the Load tests list instead of the new load test's editor.** — **Fixed** (2026-12-13: «Prepare run», «Run», «Run all ready» and «Open definition» are disabled while the page loads and say why; `LocationChanged` is subscribed before the first await; «Prepare run», «Open definition» and a case run wait for the first load (`WhenLoadedAsync`) instead of racing it. bUnit `Prepare_run_pressed_while_the_page_still_loads_opens_the_cases_draft_not_the_list` holds the load open, presses «Prepare run» and fails without the fix (the list is shown, no editor). Runs 11 and 12: PTR 14/14.)
- The Automated testplans view renders before the page has loaded (`Pages/PerformanceTestReview.razor:72` does not wait for `_loaded`; the skeleton at `:80` only covers the Load tests view), so «Prepare» can be pressed while `OnInitializedAsync` is still running.
- `PrepareCaseAsync` (`:550-579`) sets `_home = false` and navigates to `?definition=new`. Then the still-running `OnInitializedAsync` sets `_home = true` (`:1034`; `definition=new` is read as «no definition» at `:1031`). It subscribes `LocationChanged` only at `:1035`, after that navigation, so nothing reopens the editor.
- The tester sees the «New definition from the test case …» message and «Unsaved changes: … Continue editing» above the list, not the editor. The case is not linked, so the later run and record steps fail as well.
- Proof: run 10 (`birknext_wf_20261212_234700`) PTR steps 10, 11, 13, 14 failed; `%TEMP%\birknext-wf-dfix3\shots\tt-ptr-10-*.png`. The step already waits for network idle + 2 s before pressing «Prepare» and passed in run 9, so it is timing-dependent.
- Fix direction: gate the Automated testplans view (or the «Prepare»/«Run» buttons) on `_loaded`, or subscribe `LocationChanged` before the awaits and do not overwrite `_home`/`_draft` once `StartFromCase` has run.

**Not defects (by design or missing capability):**
- Pipeline Review and Dependency Review Findings got accept / dismiss / undo in c40f42e1 (2026-12-12); journey: `FindingDecisionsRealM2lbTests`.
- File/URL contracts belong to no project by design. Configure and Project coverage are covered from a source import in the real-M2LB contract test.
- AQR case runs need an HTTPS Target Environment. The test uses the trusted TLS stand-in `aqr-standin.birknext.test`.
- PTR refuses to record for an environment that is not bound to the testplan's version, and says so; the journey binds it and records.

## Still not covered

- **Pipeline Review › Findings and Dependency Review › Findings: no decision journey.** The pages have no decide/accept/dismiss action; only their content is asserted.
- **IQR › Findings «Prepare test» on M2LB:** the read-only M2LB run gives 0 findings, so the test asserts the no-findings statement.
- **IQR › Runtime Message Verification «verify»:** it reads Azure Log Analytics in protected environments (QA/TT02), which tests must not call. Only the read-only panel is asserted.
- **IQR › Kode 6/7 plan run:** opened in AQR with the plan selected, not run: its cases need sign-in as protected users in QA.
- **Dependency Review NuGet health for packages.lock.json:** a health review would query nuget.org/OSV (`RegistryEvidence.cs:102`), so the lock file is only validated. Health runs offline on the rpm SBOM components.
- **IQR step 22 timeout in run 9:** «Timeout 60000ms exceeded» after the AQR page had opened with the plan (likely the wait for the AQR URL). It did not come back in run 9b or run 10. `JourneySteps` now writes the full failure (`STEP-FAILURE|…`, with Playwright's call log) to the test output, so a repeat shows what it waited for.
