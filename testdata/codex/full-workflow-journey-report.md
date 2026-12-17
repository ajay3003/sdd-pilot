# Full Playwright workflow run - manual repeat guide

Updated: 2026-12-17 16:15:21 +01:00

## Run setup

- Scope: 66 workflow journey classes, including the opt-in archive journey in Batch A.
- Data: `testdata/codex/M2LB.zip`, a local copy; the supplied archive remains in AIAssisted/testdata.
- Execution: isolated local API and web instances, independent databases, and local stand-ins. No real QA or external identity/provider service is called.
- Sleep handling: system sleep is temporarily held off while the batches run; the helper restores normal sleep when both batches exit.
- Manual use: follow each class summary and complete its ordered JourneySteps checklist with synthetic accounts and local stand-ins.
- Run note: the initial parallel batches produced 102 cases: 62 passed, 9 failed, 31 skipped. Batch A/B overlapped and competed for CPU. Serial reruns confirmed one infrastructure timeout (Project Evidence passed), and exposed a repeated-load defect in the embedded Contract Testing view.
- Why Frontend Quality and Performance were not enabled in the initial batch: `run-batch.ps1` did not pass `-FrontendQuality` or `-Performance`. The runner starts the local target and exports the target URL only when each switch is present; the browser journeys require those variables and are skipped otherwise. The launcher now passes both switches. In the serial `ToolTabsStandInTests` rerun, the Frontend Quality and Performance journeys both passed against local stand-ins. Their standalone workflow classes remain to be rerun.
- Serial rerun progress: AQR Real Calls improved from 2 failures to 1; Project Evidence passed; Tool Tabs had 5/6 cases pass, with Contract Testing still failing. Tool Views was stopped after confirming the same repeated Contract Testing requests. The guard fix is committed with this report; affected journeys are to be rerun after push.

## Batch A

| Journey | Status | Result |
|---|---|---|
| RealM2lbManualTestingTests | Passed | 1 total; 0 failed; 0 skipped |
| ApiQualityReviewWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ApiReviewCheckedWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| AqrRealCallsWorkflowTests | Failed | 7 total; 1 failed; 0 skipped |
| AqrUs52881RunWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| AutomatedTestplanToolWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| AzureDevOpsTransferWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ContentIntegrityWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ContractTestingWorkflowTests | Failed | 1 total; 1 failed; 0 skipped |
| CoreTesterJourneyWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| CriticalE2ECompanionWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| DataQualityRealM2lbTests | Skipped | 1 total; 0 failed; 1 skipped |
| DependencyAndPipelineReviewRealM2lbTests | Skipped | 1 total; 0 failed; 1 skipped |
| DependencyReviewGapsWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ExplorerTextCoverageWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| FindingDecisionsRealM2lbTests | Skipped | 1 total; 0 failed; 1 skipped |
| FrontendCapabilitiesWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| FrontendQualityReviewWorkflowTests | Skipped | 1 total; 0 failed; 1 skipped |
| GatewayReviewWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| HeadlessE2eWorkflowTests | Failed | 3 total; 1 failed; 0 skipped |
| InfrastructureReviewWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| InfrastructureWorkspaceWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| IntegrationCatalogSeedWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| IntegrationQualityReviewRealM2lbTests | Skipped | 1 total; 0 failed; 1 skipped |
| IntegrationQualityReviewRecordRealM2lbTests | Passed | 1 total; 0 failed; 0 skipped |
| IntegrationTestingWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| IqrLocalVerificationTests | Skipped | 2 total; 0 failed; 2 skipped |
| Kode67InApiQualityReviewWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| Kode67StandInTests | Failed | 1 total; 1 failed; 0 skipped |
| LoggingAndCommonPagesWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ManualTestingRailAndBadgesWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ManualTestingReloadTests | Passed | 1 total; 0 failed; 0 skipped |
| ManualTestingWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |

### RealM2lbManualTestingTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-real-m2lb.log`

**Test method(s):**
- `A_tester_goes_from_the_M2LB_archive_to_an_Azure_DevOps_import_file`

**What this journey covers:**

Manual testing on the real M2LB archive, end to end, as a tester does it (opt-in: set BIRKNEXT_M2LB_MANUAL_ARCHIVE to a local M2LB ZIP and point the browser servers at an isolated BirkNext with an empty database). Import → the home asks to choose the specification (M2LB is a monorepo) → choose a module in the Specification Explorer → Discover lists its requirements → discover scenarios → prepare a selection → fill what the evidence left open, save, approve → the home offers the export → export an XLSX for Azure DevOps Test Plans and read it back. Nothing is written to Azure DevOps and no external system is contacted. Guide: docs/guides/manual-testing-m2lb.md.

**Manual repeat steps:**
- [ ] Import the local M2LB ZIP into the isolated app; confirm the import completes and leads to Manual Testing.
- [ ] Open Finn og forstaa. Confirm the monorepo requires an explicit module choice and has no silently selected module.
- [ ] Choose SkoleService (or set BIRKNEXT_M2LB_MANUAL_MODULE); choose a feature/specification if the module offers several.
- [ ] Read the discovered requirements, expanding the requirements section if it is folded; confirm requirement text is rendered as readable text.
- [ ] Confirm scenarios appear for the selected specification.
- [ ] Open advanced test plan suggestions and discover candidates; confirm discovery completes and does not repeat on reload.
- [ ] Select three scenarios and prepare them as test cases.
- [ ] Open the first prepared case; add a Norwegian test step, fill expected results, and record the observation method.
- [ ] Save the draft and approve the case; confirm the approved state is shown.
- [ ] Open the draft transfer view, set the area path to M2LB\\Manuell test, and confirm export readiness.
- [ ] Download the XLSX and inspect it locally; confirm the test step and area path are present. Do not upload it to Azure DevOps.

### ApiQualityReviewWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ApiQualityReviewWorkflowTests.log`

**Test method(s):**
- `Defects_are_found_and_a_fixed_API_no_longer_shows_them`

**What this journey covers:**

API Quality Review end to end against a local stand-in API (ApiStandIn; nothing external): the Target Environment names the REST base URL, health endpoint and OpenAPI contract → readiness → Run → the deliberate defects are reported (server error, contract violation, slow response, unsafe CORS, a leaking error page, missing headers, no security scheme in the contract) → the stand-in is fixed → Run review again → exactly those findings are gone, plain HTTP is still reported → the HTML report carries the result. Guide: docs/guides/technical-testing.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ApiReviewCheckedWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ApiReviewCheckedWorkflowTests.log`

**Test method(s):**
- `A_case_checked_by_API_review_gets_its_result_from_a_stored_review_run_and_an_archived_plan_is_disabled`

**What this journey covers:**

2026-12-10 (user: «Testplans checked by API review»; «updates status automatically»; «one more badge … In Testplans»; «disabled with tooltip … In Automated testplans and new tab»): a testplan case that names a check of Run API Quality Review gets its result from a stored review run, end to end in the browser: The seeded US 52881 plan (Skole source); one case gets «Sjekk i API review: Introspection policy» through the plan's own save API. Testplaner shows «Sjekkes av API review» next to «Automatisert». A review run is stored for the environment (as the review page stores every run): the case gets «Bestått» by «API Quality Review» in Testgjennomføring, and the new tab shows it with the run it came from. The plan is archived: both API Quality Review tabs show it disabled with the reason. No request leaves the machine: the review run is a stored report, not a run against a target.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### AqrRealCallsWorkflowTests

**Run status:** Failed - 7 total; 1 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-AqrRealCallsWorkflowTests.log`

**Test method(s):**
- `Review_real_calls_has_both_tabs_and_keeps_the_advanced_review`
- `Captured_calls_search_filter_open_and_save_selected`
- `Edit_and_resend_compares_with_the_original_and_saves_the_changed_call`
- `Saved_calls_search_filter_rename_run_again_and_compare`
- `Delete_one_delete_selected_and_delete_all_ask_first_where_they_should`
- `Without_the_proxy_saved_calls_are_readable_and_run_again_is_disabled`
- `Automated_testplans_filter_search_planned_request_run_and_kept_exchange`

**What this journey covers:**

2026-12-10 (user: «Create tests for all the journeys in AQR … Also create Playwright tests … Cover all scenarios»): API Quality Review in a real browser against the isolated BirkNext. The Local HTTPS proxy, its captured calls, the saved calls and the testplan list are answered by an in-test stand-in (ProxyStandIn) through Playwright routing, so nothing external is contacted and no M2LB sign-in is needed; the backend's own saved-calls and case-exchange endpoints are covered by BirkNext.Api.Tests (SavedCallsEndpointTests, SavedCallStoreTests). The two tabs «Review real calls» and «Automated testplans»; the advanced review sections stay under Review real calls. Captured calls: search, kind/status/API filters, read-only and resent toggles, open a call (request and response), edit and resend with a comparison, save the changed call, save selected. Saved calls: search, tag and last-run filters, rename/tag/note, run again and compare, delete one, delete selected and delete all (each confirm can be cancelled). Automated testplans: filter, search, the planned request before a run, Run on a row shows the kept request and response, tooltips. Without the proxy: plain guidance, saved calls still readable, run again disabled.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### AqrUs52881RunWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-AqrUs52881RunWorkflowTests.log`

**Test method(s):**
- `The_US_52881_testplan_runs_in_API_Quality_Review_on_captured_calls_and_a_wrong_answer_fails`

**What this journey covers:**

2026-12-09 (user: «The US 52881 testplan … It should be run in AQR»; «Make sure it is tagged automatisert»): the seeded «US 52881 – kodemappinger» testplan RUNS in API Quality Review, end to end, on this machine only: A source with SkoleService and SkoleAdapter brings the plan (Teknisk, «Automatisert» with API Quality Review) and its Test Data «us52881-barn»; the test fills each row's barnRegistreringId with a synthetic id (no real child). A DEV Target Environment for ReportMonthStandIn.Host; BirkNext's Local HTTPS proxy is started for it with «Show real values» on (the same backend calls Endpoint Discovery makes). A browser routed through the proxy opens the stand-in's month report page once: its GetReportMonth call is captured and the bearer promoted, as when a tester uses M2LB through the proxy. The plan's «Kjør automatisk i API Quality Review» resends that call once per case with the case's child (a read-only query) and judges the answer: 12 cases pass; FR04's child is answered with the opposite of what the case expects, so it FAILS — nothing passes by itself. The proxy is stopped through the app; the stored runs hold outcomes and checks, never a body. Prerequisites (scripts/run-workflow-tests.ps1 sets them only when they hold): a certificate for ReportMonthStandIn.Host in CurrentUser\My that this user trusts (the proxy validates upstream TLS the normal Windows way and never intercepts loopback names), and the isolated backend started with LocalHttpsProxy__UpstreamProxy = the stand-in's port, so no DNS lookup or traffic leaves the machine.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### AutomatedTestplanToolWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-AutomatedTestplanToolWorkflowTests.log`

**Test method(s):**
- `Automated_renovate_testplan_opens_in_Dependency_Review_and_reads_the_files`
- `Automated_API_testplan_with_test_data_opens_in_API_Quality_Review_and_says_why_it_waits`

**What this journey covers:**

2026-12-09 (user: «Technical test plan that is tagged automatisert > with correct verktøy > click on button in test plan > it opens in verktøy like AQR and Dependency Review. Report of auto test that is detailed and readable.»): a source with the M2LB.Common folders is imported, so the seeded «M2LB.Common – Renovate og automatisk versjonsøkning» testplan is there, Technical, «Automatisert» with Dependency Review. Its button on Testplaner and on the plan page opens Dependency Review on the Automation tab; one review of the imported files answers the cases the files can answer (each with a readable answer, never a pass) and lists the ones they cannot. Nothing is sent to Azure DevOps.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### AzureDevOpsTransferWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-AzureDevOpsTransferWorkflowTests.log`

**Test method(s):**
- `A_tester_sets_up_a_new_test_plan_exports_to_file_by_default_and_transfers_directly_only_after_the_approval_warning_and_review`

**What this journey covers:**

System Settings › Azure DevOps (Connection + Test Plans) and «Overfør testplan» end to end (2026-11-25) on an isolated BirkNext whose Azure DevOps is a local stand-in (AzureDevOpsStandIn, reached through the development-only DevelopmentBaseUrl seam; nothing external, no real organization): System Settings (English, Git Sources design) adds a connection, chooses a project, creates a NEW test plan and a NEW suite after a review, and saves the destination locally; Manual Testing opens «Overfør testplan» on «Eksporter til fil» every time, downloads a file without writing to Azure DevOps, shows the test lead approval warning for «Send direkte», cancels without writing, transfers after the final review, reports a partial failure per case, lists the history with date and time, fetches results back, and leaves the plan's revision unchanged. Screenshots of Git Sources and the new screens (desktop and 390 px) go to BIRKNEXT_PLAYWRIGHT_SHOTS for the UX review.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ContentIntegrityWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ContentIntegrityWorkflowTests.log`

**Test method(s):**
- `Content_integrity_headline_agrees_with_the_groups_without_horizontal_scroll`

**What this journey covers:**

2026-12-14 (Content Integrity overhaul, the Explorer Text Coverage model): System Settings › Content Integrity in a real browser, against the local API only (built-in samples, and the acceptance ZIP only when the local API has one configured; no real environment). «How to read» sits above «Run check» and is closed; after the run the headline agrees with the groups (files, failed, status), a group is open exactly when it has a problem, «0 changed or cut off» never sits beside a red summary and «Partial» never appears; a rerun keeps the results on screen; «All files» lists a page at a time; no horizontal scroll at 1440 and 390 px; StableRender after the run. Screenshots at both widths.

**Manual repeat steps:**
- [ ] Before the run: explanation above the action, nothing pretends to be a result
- [ ] Run check: the headline agrees with the groups
- [ ] Stable after the run
- [ ] A rerun keeps the results on screen
- [ ] All files: one page at a time, stage chains and technical details
- [ ] No horizontal scroll at 1440 and 390 px

### ContractTestingWorkflowTests

**Run status:** Failed - 1 total; 1 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ContractTestingWorkflowTests.log`

**Test method(s):**
- `REST_and_GraphQL_contracts_are_tested_a_broken_API_fails_with_findings_and_a_breaking_version_shows_its_impact`

**What this journey covers:**

Contract Testing end to end for REST and GraphQL, as a tester runs it, against a local stand-in API (ContractStandIn; nothing external): import the OpenAPI contract and the GraphQL schema by URL → bind each contract's endpoint in the Target Environment → generate tests and synthetic test data → run the ready tests → every call passes against the documented API → the API breaks its contract → the same tests fail with the contract findings in Execution Results → the API is fixed → they pass again → v2 of the REST contract renames a required field → Changes shows the breaking change and the tests it affects. Guide: docs/guides/technical-testing.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### CoreTesterJourneyWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-CoreTesterJourneyWorkflowTests.log`

**Test method(s):**
- `Manual_testing_core_journey_from_import_to_the_report`
- `Technical_testing_core_journey_from_import_to_the_report`

**What this journey covers:**

2026-12-09 (user: «Core journey starts with import > choose module > Testoversikt > Finn og forstå > Legg til scenario i eksisterende eller ny test plan > rediger > godkjenn og andre status > Gjennomfør»; «In some cases move groups, under-groups, testcases»; «We have export as json»): the tester's core journey on the test's own synthetic project, once in Manual Testing and once in Technical Testing. Import → module (when the project has modules) → Testoversikt → Finn og forstå → the scenario into an EXISTING testplan and another into a NEW testplan made from the selection → Planlegg og klargjør: a test case for the scenario, edited and saved, through every status (Klar for gjennomgang → Venter på svar → Klar → Godkjent for kjøring) → a second, hand-written case → a new group with a sub-group and the second case moved into it (still there after a reload) → Gjennomfør: the approved case passes → Testrapport JSON names the groups, the cases and the result. Technical Testing has no «Ny testplan» (only Manual Testing creates plans): the plan is made in Manual Testing and tagged «Teknisk».

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### CriticalE2ECompanionWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-CriticalE2ECompanionWorkflowTests.log`

**Test method(s):**
- `Pair_generate_verify_approve_run_and_a_changed_page_fails_with_what_was_observed`

**What this journey covers:**

Critical E2E end to end with the REAL Browser Companion extension and the isolated BirkNext, against a stand-in single-page application that the browser serves itself (https://e2e-standin.example.test — never on the network): import a project with Razor UI source → pair the extension (pairing code issued by BirkNext, redeemed by the extension) → the attended page is ready → generate suggestions → review (Approve says what is missing) → Verify DOM in Edge → accept the locator → approve into a Diagnostic flow (shown at once) → run it (the Companion performs the steps on the stand-in) → passed; the stand-in's link changed → run → failed with the observed route. Guide: docs/guides/technical-testing.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### DataQualityRealM2lbTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-DataQualityRealM2lbTests.log`

**Test method(s):**
- `Run_all_Data_Quality_checks_on_M2LB_and_read_the_result_by_project_name`

**What this journey covers:**

2026-12-13 (Data Quality overhaul; user: «this feature also needs overhauling + UI fixes») on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in like FindingDecisionsRealM2lbTests): a tester opens System Settings › Data Quality, sees M2LB by name (never «import:…»), the specification catalog as «Revision N · imported dd.MM.yyyy HH:mm», the three checks as cards, Start check says why it is disabled when no check is chosen, runs all checks, sees progress in the action bar and then the result card (outcome, counts, checks by group, the dashboard figures as the browser shows them) and the run in Recent checks by project name. The page stays still afterwards and has no horizontal scroll at 390 px. Read-only: nothing in the project is changed and nothing leaves the machine.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### DependencyAndPipelineReviewRealM2lbTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-DependencyAndPipelineReviewRealM2lbTests.log`

**Test method(s):**
- `Dependency_Review_and_Pipeline_Review_show_every_section_and_view_on_M2LB`

**What this journey covers:**

2026-12-11 Technical Testing journey C (tool pages, every view) on the REAL M2LB (opt-in like RealM2lbProjectSourcesTests): Dependency Review reviews M2LB's newest snapshot and every result section, KPI and the HTML export work; Pipeline Review shows every section tab of the review and the Testplans view, and a reload keeps the view. No horizontal scroll at 390 px. Nothing leaves the machine.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### DependencyReviewGapsWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-DependencyReviewGapsWorkflowTests.log`

**Test method(s):**
- `A_test_lead_sees_versions_inside_one_source_indirect_packages_build_settings_and_ignore_files`

**What this journey covers:**

2026-12-14 (test-lead audit of an M2LB story): Dependency Review › Build & supply chain on a SYNTHETIC multi-module source built at test time (DependencyReviewGapsSource, journey-data/dependency-review-gaps; nothing is written to testdata). A test lead imports the source, reviews it and reads: the package at three versions inside one source by module, the indirect packages (one lock file: partly checked), the override reference, NU1608 in a test project and NU1903 in a production project, the ignore file's exception — and the headline names every limit. Then a second import without a lock file says «Indirect packages not checked: no lock file in source». Nothing leaves the machine: the source review contacts no registry or advisory source.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ExplorerTextCoverageWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ExplorerTextCoverageWorkflowTests.log`

**Test method(s):**
- `Explorer_text_coverage_headline_agrees_with_the_groups_without_horizontal_scroll`

**What this journey covers:**

2026-12-14 (user: «This page needs an overhaul like System Diagnostics… Maybe we will also need to see if the code behind it needs changes»): System Settings › Explorer Text Coverage in a real browser, against the local API only (built-in samples; no real environment). «How to read» sits above «Run check» and is closed; after the run the headline agrees with the groups (files, blocks, missing, status), a group is open exactly when it fails, «0 missing» never sits beside a red summary and «Partial» never appears; a rerun keeps the results on screen; «All blocks» lists a page at a time; no horizontal scroll at 1440 and 390 px; StableRender after the run. Screenshots at both widths.

**Manual repeat steps:**
- [ ] Before the run: explanation above the action, nothing pretends to be a result
- [ ] Run check: the headline agrees with the groups
- [ ] Stable after the run
- [ ] A rerun keeps the results on screen
- [ ] All blocks: one page at a time, stage chains and technical details
- [ ] No horizontal scroll at 1440 and 390 px

### FindingDecisionsRealM2lbTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-FindingDecisionsRealM2lbTests.log`

**Test method(s):**
- `Dismiss_reload_review_again_and_undo_a_finding_on_Dependency_Review_and_Pipeline_Review_of_M2LB`

**What this journey covers:**

2026-12-12 (accept / dismiss findings) on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in like DependencyAndPipelineReviewRealM2lbTests): on Dependency Review and on Pipeline Review a tester dismisses one open finding with a reason, sees the open count drop and the finding under «Dismissed» with its reason and who, reloads (still dismissed), reviews again (still dismissed — the finding is unchanged) and undoes it (open again, the count back). Nothing leaves the machine. The «changed content» case (fingerprint differs → open again with «Changed since …») needs a second, edited import and is covered by FindingDecisionStoreTests (xUnit) and the Dependency/Pipeline Review decision bUnit tests.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### FrontendCapabilitiesWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-FrontendCapabilitiesWorkflowTests.log`

**Test method(s):**
- `Frontend_testing_capabilities_reads_like_diagnostics_without_overlap_or_horizontal_scroll`

**What this journey covers:**

2026-12-13 (user: «This page also needs an overhaul like System Diagnostics… maybe Frontend Testing Capabilities can have a similar UI?»): System Settings › Frontend Testing Capabilities in a real browser. The headline agrees with the count tags and the row statuses; groups are full width, open only with a problem; in every row the name, value and status never overlap (bounding boxes) at 1440 and at 390 px; no horizontal scroll; «Refresh local capabilities» sits beside the summary; the browser automation diagnostic is last and closed. Screenshots at both widths. Read-only: nothing is refreshed, switched or run.

**Manual repeat steps:**
- [ ] The headline agrees with the count tags and the rows
- [ ] Groups are full width; open only with a problem
- [ ] No overlap and no horizontal scroll at 1440 and 390 px
- [ ] The developer diagnostic is last and closed

### FrontendQualityReviewWorkflowTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-FrontendQualityReviewWorkflowTests.log`

**Test method(s):**
- `Defects_block_the_release_and_a_fixed_site_no_longer_shows_them`

**What this journey covers:**

Frontend Quality Review end to end against a local stand-in website (frontend-target/server.js in Podman; nothing external): all six engines on (HTTP Security, HTTP Performance, Browser Runtime, Accessibility, Lighthouse, Passive Web Security/ZAP) → Run → the deliberate defects are reported and the release policy blocks → the site is fixed → Run again → those issues are gone, the decision is no longer Blocked, both runs are in the history → the HTML report carries the result. Start the stand-in with frontend-target/start-target.ps1 and set BIRKNEXT_FQR_TARGET_URL (http://localhost:18092); the backend needs the engines allowed and the stand-in registered for ZAP (scripts/run-workflow-tests.ps1 does both). Guide: docs/guides/technical-testing.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### GatewayReviewWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-GatewayReviewWorkflowTests.log`

**Test method(s):**
- `Routes_checks_against_the_stand_in_and_record_in_Proxy_roeyktest`

**What this journey covers:**

2026-12-14: Gateway Review end to end in the browser, against a stand-in gateway on localhost (never QA, TT02, Azure or ADO): A synthetic shop with a YARP proxy is imported (journey-data/gateway-review; the files are built in the test, nothing is written to testdata). The Target Environment is a Local stand-in with an environment API key. Verktøy holds Gateway Review; the title names the gateway («Shop Proxy (YARP)»). Routes: Local and Qa only — the production-only route is never shown; findings and file:line evidence. Checks: run against the stand-in — 401 anonymous, 200 signed in, 502 for the route whose backend is down, 404 unknown, the correlation id echoed; only safe GET calls reach the stand-in. Testplans: «Record in testplans» writes the run on «Proxy røyktest». No horizontal scroll at 1440 and 390 px; the page is stable (no flicker); screenshots of every step.

**Manual repeat steps:**
- [ ] Import the shop with its YARP proxy
- [ ] Verktøy has Gateway Review and the title names the gateway
- [ ] Routes: Local and QA, production never shown, findings with their source
- [ ] Stable on open (no flicker)
- [ ] Checks against the stand-in: setup above Run, results below, safe GET only
- [ ] Record in Proxy røyktest
- [ ] No horizontal scroll at 1440 and 390 px

### HeadlessE2eWorkflowTests

**Run status:** Failed - 3 total; 1 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-HeadlessE2eWorkflowTests.log`

**Test method(s):**
- `A_flow_is_generated_reviewed_and_sent_as_a_branch_to_a_local_repository_without_touching_main`
- `A_flow_is_proposed_from_saved_calls_and_the_seeded_flow_is_edited_and_approved_again`
- `The_seeded_integration_flow_shows_its_chain_cannot_be_approved_without_a_marked_child_and_a_nightly_run_reads_as_a_chain`

**What this journey covers:**

2026-12-14: Headless E2E end to end in the browser, with stand-ins only. Nothing outside this machine is contacted: the repository is a LOCAL bare git repository made by the test (main refuses direct pushes, like Azure DevOps' branch policy), the QA Target Environment is a stand-in on example.test, and no TRX from a real pipeline is used. The settings and the Git Sources link are put back at the end. The menu has its own section «Headless E2E»; Oversikt lists the prerequisites and none of them is green before a push or a run. Testflyter: «Barneprofil» with the test child from Test Data (B022-0059) and the part with no API as «Ikke dekket». 2026-12-15 (Oppsett removed): System Settings › Git Sources links the local repository with the role «Test automation»; Azure DevOps › Pipelines has no password field; Oversikt shows the active stand-in QA («Bruk det aktive miljøet») and the linked repository. Generer og gjennomgå: the files and the library as its own group; «Godkjenn og send» says why it is disabled until a name is given; the branch birknext/headless-e2e/… reaches the local repository and main is unchanged; no pull request link for a non-Azure DevOps repository. Resultater: the plain empty state. Stable on open; no horizontal scroll at 1440 and 390 px; screenshots of every step. Proof of concept (2026-12-14): Oversikt names one «Neste steg»; «Sjekk oppsettet» (on Oversikt since 2026-12-15) lists each check with a state and never asks for a password; «Godkjenn og send» stays disabled with its reason until «Sjekk før sending» passed for this preview (the compile runs dotnet build on this machine, nothing is sent). Phase 2 (Testflyter, second test; Testflyt 2026-12-14: «Ny testflyt fra testplan» with stand-in cases): saved real calls are a stand-in answer (the AQR store of this PC is not touched and no proxy session is needed); a call that changes data cannot be chosen; «Foreslå flyt» adds a draft; the seeded «Barneprofil» is edited (a check off) on the real backend, becomes «Utkast», is approved again («Godkjent») and BirkNext's flow is put back with «Reset to default» at the end. «Ny flyt fra koden eller for hånd» reads a stand-in source answer (no import is touched): a mutation cannot be chosen and both buttons say why they are disabled until an operation and a name are given. Integration flows (third test, 2026-12-14): the seeded «Skolenærvær rapport» on the real backend — an «Utkast» marked «Integrasjon», its chain with identities, wait limits («antatt» and «fra Terraform»), the stages BirkNext cannot observe, the receiver «Bekreftet indirekte» and Bufdata «Ikke implementert»; «Godkjenn flyt» stays disabled with its reason (no child is marked for integration flows). Test Data shows the integration card and Azure DevOps › Pipelines the ID-porten TEST names (never values). Resultater shows a stand-in nightly run (a time-out) as a chain: Altinn, ID-porten and the pipeline are never contacted, and nothing is approved or saved.

**Manual repeat steps:**
- [ ] Test Data: mark a synthetic child for the integration flow
- [ ] The menu has its own Headless E2E section; Oversikt is one readiness card, never Klar before a push or a run
- [ ] Stable on open (no flicker)
- [ ] Testflyter: Barneprofil with B022-0059 from Test Data and the part with no API as «Ikke dekket»
- [ ] Git Sources: the local repository is linked with the role «Test automation»; no password or PAT field
- [ ] Azure DevOps › Pipelines: variable group and identities by name only, no password field
- [ ] Oversikt: the stand-in QA chosen in the header is taken into use (no button) and the linked repository is the repository item's detail
- [ ] Sjekk oppsettet on Oversikt («Sjekk på nytt» in the readiness card): checked time shown, nothing about QA missing, no password asked
- [ ] Generer og gjennomgå: files, the library as its own group, send disabled with its reason until a name is given
- [ ] Sjekk før sending: «Godkjenn og send» says why until every check is green for this preview
- [ ] Godkjenn og send: the branch is in the local repository, main is unchanged, no pull request link
- [ ] Resultater: the plain empty state before a TRX is imported
- [ ] The old Oppsett address and ?tab=setup open Oversikt; the menu has no Oppsett
- [ ] No horizontal scroll at 1440 and 390 px
- [ ] Testflyter: the table with source, status and last result; Barneprofil is «Fra BirkNext» and «Godkjent for kjøring»
- [ ] Ny testflyt fra lagrede kall: a mutation cannot be chosen; «Foreslå testflyt» says why until calls and a name are given; the draft is listed
- [ ] Ny testflyt fra testplan (stand-in cases): a case that is not ready cannot be chosen; «Lag testflyt» says why until a case and a name are given; the step shows its case
- [ ] Ny testflyt fra koden eller for hånd: a mutation cannot be chosen; both buttons say why until an operation and a name are given
- [ ] Endre testflyt (real backend): Barneprofil is shared, so «Lag kopi» opens the copy; a check turned off makes the copy «Utkast»; «Godkjenn for kjøring» says why until a name is given
- [ ] Godkjenn for kjøring: the copy is «Godkjent for kjøring»
- [ ] No horizontal scroll on Testflyter at 1440 and 390 px
- [ ] Testflyter: «Skolenærvær rapport» is an Utkast marked «Integrasjon» with its chain, identities, wait limits, the indirect receiver and Bufdata «Ikke implementert»
- [ ] «Godkjenn for kjøring» stays disabled with its reason until a child is marked for integration flows
- [ ] Test Data and Azure DevOps › Pipelines: the integration child card and the ID-porten TEST names, never values
- [ ] Resultater (stand-in run): the chain with the followed reference, the time used, Blokkert as orange and later stages «Ikke nådd»
- [ ] No horizontal scroll on Resultater at 1440 and 390 px

### InfrastructureReviewWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-InfrastructureReviewWorkflowTests.log`

**Test method(s):**
- `Terraform_for_QA_and_TT02_is_checked_against_the_Target_Environments_and_never_shows_production`

**What this journey covers:**

2026-12-14: Infrastructure Review end to end in the browser. Nothing is contacted: every host is example.test and only BirkNext's own API is called. A synthetic shop with Terraform for qa, tt02 and prod is imported (journey-data/infrastructure-workspace/terraform with the overlay in journey-data/infrastructure-review/terraform; zipped in memory, nothing is written to testdata). This browser has a QA Target Environment whose REST address differs from the Terraform, and a Production one that must never be sent or shown. Verktøy holds Infrastructure Review right after Pipeline Review; the page (kit ReviewPage, 2026-12-15) shows the two test environments only in its result line and diagram, readiness never greener than the findings, the link to Source Analysis › Infrastructure. Findings: the API address «Differs» (Medium card), the plain secret is named by its key only — its value is nowhere; Checks › Stated facts holds the matching frontend address; no production name, host or file. Testplan: «Infrastruktur røyktest i QA» is seeded with five cases. The Feature Visibility switch off (the flags the app reads, switched in this browser only) removes the menu entry and the page says so. Stable on open; no horizontal scroll at 1440 and 390 px; screenshots of every step.

**Manual repeat steps:**
- [ ] Import the shop with its Terraform
- [ ] Verktøy has Infrastructure Review right after Pipeline Review
- [ ] Overview: two test environments only, readiness never greener than the findings, link to Source Analysis
- [ ] Stable on open (no flicker)
- [ ] Findings: the API address differs, the secret is named by its key only
- [ ] Environments: the two test environments, QA matched with the Target Environment
- [ ] Testplan: «Infrastruktur røyktest i QA» is seeded
- [ ] No horizontal scroll at 1440 and 390 px
- [ ] The Feature Visibility switch off hides the menu entry and the page says so

### InfrastructureWorkspaceWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-InfrastructureWorkspaceWorkflowTests.log`

**Test method(s):**
- `A_tester_finds_the_QA_addresses_compares_them_and_never_sees_production`

**What this journey covers:**

2026-12-14 Infrastructure overhaul (user: «Show QA related information, URLs, other details etc., using BirkNext.Ui») and «Don't show production infrastructure», in a real browser. The journey imports synthetic Terraform (journey-data/infrastructure-workspace/terraform: qa, tt02 and prod; «shop», example.test hosts; zipped at test time into a temporary folder, never into testdata) through the Source Analysis upload, then: «Per environment» opens on QA; nothing from production is on any tab; the stand-in QA Target Environment is «Not configured»; «Use as QA URL…» asks first — Cancel saves nothing, Use saves and the comparison turns «Matches»; an old deep link (tab=identity) opens «Access & network»; no horizontal scroll at 1440 and 390 px; no flicker; screenshots. No environment is contacted: the addresses are example.test and only BirkNext's own API is called.

**Manual repeat steps:**
- [ ] Import the synthetic Terraform and open Per environment
- [ ] Production is not shown on any tab, and the page says so
- [ ] Use as QA URL… asks first; Cancel saves nothing, Use saves and it matches
- [ ] An old deep link opens the new tab and group
- [ ] No horizontal scroll at 1440 and 390 px

### IntegrationCatalogSeedWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-IntegrationCatalogSeedWorkflowTests.log`

**Test method(s):**
- `M2lb_dev_template_is_reviewed_applied_restored_and_a_used_platform_is_kept`

**What this journey covers:**

2026-12-09 (user: «Also Integration Testing and Skolenærvær journeys»): the integration catalog of a Target Environment. On the M2LB DEV environment the setup template is offered with a review of exactly what it adds (nothing overwritten) → applied, its records are seeded content → a deleted seeded integration is missing and «Restore missing» brings it back → a platform an integration uses is not deleted (the reason is shown). The template is never offered for Production. Nothing is called: the catalog is configuration only.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### IntegrationQualityReviewRealM2lbTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-IntegrationQualityReviewRealM2lbTests.log`

**Test method(s):**
- `Every_view_of_Integration_Quality_Review_works_on_M2LB_and_the_read_only_review_gives_a_report`

**What this journey covers:**

2026-12-11 Technical Testing journey C (tool pages, every view): Integration Quality Review on the REAL M2LB (opt-in like RealM2lbProjectSourcesTests). Review | Setup & evidence | Skolenærvær (the pack tab), the subject selector, readiness, legacy ?view= values and the old Skolenærvær route, reload keeps the view, no horizontal scroll at 390 px, and the read-only review with its report (export, back to setup). Nothing leaves the machine: the review reads the imported source and configuration only.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### IntegrationQualityReviewRecordRealM2lbTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-IntegrationQualityReviewRecordRealM2lbTests.log`

**Test method(s):**
- `A_real_period_lock_against_a_local_stand_in_is_registered_once_a_dry_run_never_and_an_unreachable_target_fails`

**What this journey covers:**

2026-12-12 (final hardening, IQR positive and negative registration on REAL M2LB data): the seeded testplan «Skolenærvær – API-kall ende til ende» names «Periodelås» in «Sjekk i Integration review» (SN-API-08). On a LOCAL Target Environment the tester locks a test period against a stand-in of local SkoleService's POST /api/skole/v1/local/periods/{period}/lock-now (loopback only, an approved local stand-in; nothing external), then registers the run in the testplans: a dry run is never registrable (disabled, says why); the real lock run is registered once as Bestått by «Integration Quality Review» in the plan's current round; a second registration (also after a reload) writes nothing new and says so; a lock against an address where nothing answers is a failed run (Feilet), never a pass; the Testrapport names the tool and does not claim a QA execution.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### IntegrationTestingWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-IntegrationTestingWorkflowTests.log`

**Test method(s):**
- `Old_address_redirects_handoff_and_a_journey_saved_with_its_exact_chain_is_prepared_in_suites`

**What this journey covers:**

Integration testing after Technical Testing → Integrasjonstesting was retired (2026-12-06): the old address lands on the Technical Testing overview, Technical Testing's Integration area hands off to Integration Journeys, a journey defined from typed steps is saved with its exact (reordered) chain and is still there after a reload, and «Prepare test suite» opens Integration Test Suites with the journey selected and its requirements panel. No integration is executed.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### IqrLocalVerificationTests

**Run status:** Skipped - 2 total; 0 failed; 2 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-IqrLocalVerificationTests.log`

**Test method(s):**
- `Runtime_message_verification_reads_the_local_stand_in_labels_it_and_stores_delivered_and_rejected_verdicts`
- `A_contract_fault_gives_an_IQR_finding_that_is_prepared_into_a_technical_testplan_whose_case_links_back_to_that_run`

**What this journey covers:**

2026-12-12: two Integration Quality Review journeys that were «open only» because they needed M2LB QA, made runnable on the isolated stack with the REAL M2LB import (M2LB.zip + M2LB.Common.zip) and LOCAL STAND-INS only — nothing contacts M2LB QA/DEV, TT02 or Azure. A — Skolenærvær › Verifisering › Runtime Message Verification: the tester sets up the MM and Skolenærværsrapport integrations and the telemetry source of their platform in Target Environment › Integrations (as the panel's provider rows ask), then verifies two message ids. The isolated API reads MM / Skoletjenesten events from the synthetic file AIAssisted/testdata/journeys/iqr-message-verification/message-telemetry.json (BirkNext:LocalMessageTelemetryFile, Local Tester Mode only, set by run-workflow-tests.ps1 for this class) and the panel must say «local stand-in» wherever it shows that evidence. B — «Prepare test» from a finding: an Event Hub integration whose consumer contract requires a field the producer contract does not define (a realistic contract fault, synthetic JSON Schemas from AIAssisted/testdata/journeys/iqr-prepare-test/) gives an IQR finding; the finding is prepared into a new technical testplan, the case opens in Technical Testing with the finding as its origin, and «Åpne funnet» goes back to exactly that IQR run. The review is scoped to that integration, which has no platform, so no probe is made.

**Manual repeat steps:**
- [ ] The real M2LB (with M2LB.Common) is the current project
- [ ] Target Environment M2LB DEV › Integrations: the M2LB DEV setup template is reviewed and applied
- [ ] Before setup, the verification panel says MM and Skoletjenesten evidence is not configured (and why)
- [ ] Integrations › Advanced › M2LB DEV Service Bus › runtime access: the Log Analytics workspace of its applications is named
- [ ] Integrations › «+ Add»: MU → MM (Service Bus) and Skolenærværsrapport → Bufdata (period closed, Service Bus) on that platform
- [ ] The panel's providers are now ready and say the evidence comes from a local stand-in, not Azure
- [ ] After a reload the three verdicts are stored in «Earlier verifications» and the first opens with its own verdict
- [ ] Target Environment (synthetic QA) › Integrations › «Add manually»: BIRK Person CDC → PersonService (Event Hub, no platform)
- [ ] Its contracts: the producer schema and a consumer schema that requires Fodselsnummer, which the producer does not define
- [ ] IQR review of that integration: the contract fault is a finding (contract-incompatible), with «Prepare test»
- [ ] Technical Testing › Testplaner › «+ Ny testplan»: an empty technical testplan to prepare the test into
- [ ] IQR › the same run (by its link) › Findings › «Prepare test» → the new technical testplan
- [ ] The prepared case opens in Technical Testing, keeps the finding as its origin, starts not run
- [ ] «Åpne funnet» opens exactly that IQR run, where the finding says it is prepared and links back to the case

### Kode67InApiQualityReviewWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-Kode67InApiQualityReviewWorkflowTests.log`

**Test method(s):**
- `The_old_page_opens_the_Kode67_testplan_and_each_case_says_who_it_runs_as`

**What this journey covers:**

2026-12-11 (user: «yes build it based on your suggestions»): the «M01 – Gradert tilgang (Kode 6/7)» page is gone (replaces Kode67QuickRunWorkflowTests and Kode67SecurityWorkflowTests). The old address opens API Quality Review → Automated testplans with the Kode 6/7 API testplan selected; each case says who it runs as («Kjør som», a case handler from Test Data) and, in QA without a sign-in as that person, Run is disabled with a tooltip naming the person. Nothing is sent. Not run in this round (written with the change).

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### Kode67StandInTests

**Run status:** Failed - 1 total; 1 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-Kode67StandInTests.log`

**Test method(s):**
- `The_Kode67_testplan_runs_as_caseworkers_A_C_and_B_against_a_PersonService_stand_in_and_is_recorded_and_a_leak_fails`

**What this journey covers:**

2026-12-12 (coordinator: the Kode 6/7 journeys only OPENED the plan because it needs QA): the tester RUNS the seeded «Kode 6/7 – API-kall ende til ende» testplan (seed m2lb-kode67-api-ende-til-ende) in API Quality Review › Automated testplans, as caseworker A, tilgangsforvalter C and caseworker B in turn, and the results are recorded in the testplan (Testgjennomføring, Testrapport — «kjørt av API Quality Review»). THE CALLS GO TO PersonServiceStandIn, a local stand-in on this machine, NOT M2LB QA. It answers with the seeded test children (Test Data «kode67-barn») and enforces graded access from the caller's test-made JWT, following the rules the seed cites. The run therefore proves BirkNext's part — each case is sent as its «Kjør som» person through the app's normal attended sign-in (the Local HTTPS proxy holds the sign-in of the person who last used the application through it), the checks judge the answers, a broken answer fails with a clear reason, and the outcome is written to the testplan — not that M2LB QA follows the rules. An application with M2LB's six service folders is imported: the Kode 6/7 testplan and its Test Data are seeded. A Target Environment of type Test for PersonServiceStandIn.Host that requires sign-in (attended, Local HTTPS proxy); the proxy is started for it with «Show real values» on. Caseworker A signs in in the dedicated browser (the stand-in's page calls the APIs with A's token); Target Environments → Authentication → Sign-in per API shows the APIs signed in. AQR › Automated testplans: only A's cases can run (the others name the person they wait for); Run all → K67-API-01 and -03 pass. Tilgangsforvalter C signs in → Refresh → Run all → K67-API-06 passes. Caseworker B signs in → Run all → K67-API-02, -04, -05, -09 and -10 pass (B sees neither graded child, the answers for graded children equal those for an id that does not exist, the audit log is refused). K67-API-07/-08 (mutations) are never sent: BirkNext refuses writes, they are done in the application. Every run case is recorded on the testplan as Passed by «API Quality Review»; Testgjennomføring and Testrapport show it. A deliberate fault: the stand-in leaks the Kode 6 child to B in searchBarn. K67-API-02 is run again and FAILS with the check naming the child's BirkId; the response in «Request & response» contains it; the testplan records Failed. Prerequisites as AqrUs52881RunWorkflowTests (scripts/run-workflow-tests.ps1 sets them only when they hold).

**Manual repeat steps:**
- [ ] Import: an application with M2LB's service folders brings the Kode 6/7 testplan and its Test Data
- [ ] Test Data: the four kode67 test children and caseworkers A, B and C are what the stand-in serves
- [ ] Header before the proxy runs: «Sign-in not started · Start» (attended chosen), click → Authentication at the proxy step
- [ ] Target Environment (Test, sign-in required) on the stand-in host; the Local HTTPS proxy runs for it with real values on
- [ ] Header after the proxy starts and before any sign-in: «Open dedicated browser» (BirkNext's dedicated browser is not open)
- [ ] Caseworker A signs in in the dedicated browser; Sign-in per API shows the stand-in's APIs signed in
- [ ] AQR › Automated testplans: the tester selects only the Kode 6/7 testplan; every case says who it runs as
- [ ] Signed in as A: only A's cases can run; Run all → K67-API-01 and K67-API-03 pass
- [ ] Tilgangsforvalter C signs in; Refresh; Run all → K67-API-06 passes
- [ ] Caseworker B signs in; Refresh; Run all → K67-API-02, -04, -05, -09 and -10 pass
- [ ] Each case's checks, sign-in and «as» person are shown; the mutation cases K67-API-07/-08 are never sent
- [ ] The testplan records every run case as Passed by API Quality Review
- [ ] Testgjennomføring and Testrapport show the cases as run by API Quality Review
- [ ] Fault: the stand-in leaks the Kode 6 child to B; K67-API-02 run again FAILS naming the child, and the testplan records Failed
- [ ] Testrapport after the fault: K67-API-02 is reported failed
- [ ] Caseworker A signs in again after B; Refresh; Run all → K67-API-01 and K67-API-03 pass again (the run follows the person signed in now)
- [ ] Top banner: «Attended» while the proxy session belongs to this Target Environment
- [ ] Top banner after the Target Environment is changed: «Attended · sign in again», runs held, back to «Attended» when restored
- [ ] Header when the sign-in expires: «expires in» ahead, then «Session expired · Sign in again» on any page, one toast, the click opens Authentication
- [ ] Expired notice on page open: a new tab opened after the expiry shows it once; reload → not repeated; the tab that saw it stays quiet

### LoggingAndCommonPagesWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-LoggingAndCommonPagesWorkflowTests.log`

**Test method(s):**
- `The_Technical_Testing_common_pages_open_from_the_sidebar_and_System_Settings_Logging_keeps_its_views_and_a_changed_level`

**What this journey covers:**

2026-12-11 Technical Testing journey C (common pages): from the Technical Testing sidebar, Verktøy lists the ten tools in order and Felles opens All Modules (its Verktøy section lists the same ten tools in the same order) and System Settings; each loads without a page error and the sidebar keeps Technical Testing. 2026-12-13: Logging is System Settings → Logging (no sidebar row), opened from the System Settings menu. 2026-12-13 (user-approved split): Logging holds the log levels only (no tabs) and links to Diagnostics → Live log, which links back; the unattended login trace is «Last run» below «Validate unattended login» (Target Environments → Authentication); the sidebar search finds each by name; a reload keeps each address; the old /logging?view=|tab= addresses redirect to the new places; a changed level is stored (seen after a reload) and then restored. No horizontal scroll at 390 px.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ManualTestingRailAndBadgesWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ManualTestingRailAndBadgesWorkflowTests.log`

**Test method(s):**
- `Areas_are_neutral_the_selected_story_is_green_rows_show_US_and_AC_and_Kildegrunnlag_starts_collapsed`

**What this journey covers:**

Three small Manual Testing changes (2026-11-25) in a real browser on an isolated BirkNext with a synthetic specification that has three functional areas (bold section lines under Functional Requirements) and three user stories: Finn og forstå → every functional area header has the same neutral background (open or closed, with or without the selected story), only the selected user story is soft green with the blue bar; Planlegg og klargjør → each scenario row shows its US and AC badges from the saved identity (AC 1 under US1 and AC 1 under US2 are different rows), the detail heading names the same AC, «Kildegrunnlag» starts collapsed, expands, collapses and is collapsed again for another case; no horizontal scroll at 390 px. Screenshots go to BIRKNEXT_PLAYWRIGHT_SHOTS.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ManualTestingReloadTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ManualTestingReloadTests.log`

**Test method(s):**
- `A_selection_a_hand_written_case_and_unsaved_export_settings_behave_as_a_tester_expects_across_a_reload`

**What this journey covers:**

Manual Testing work that is not saved yet survives a reload of the browser tab (it is kept in that tab only, never sent anywhere): the scenario selection in Plan & prepare and export field values not saved as the project's export settings. A hand-written test case opens at its first step, and a step is added together with its expected result.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ManualTestingWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchA\logs\tests-ManualTestingWorkflowTests.log`

**Test method(s):**
- `Discover_prepare_save_approve_and_export_on_a_synthetic_project`

**What this journey covers:**

Manual Testing, end to end on the test's own synthetic project: discover scenarios from the specification → prepare one as a test case → edit and save it → reload and find exactly the saved content → approve it → the Manual Testing home lists the plan → export it to an XLSX file for Azure DevOps Test Plans and read the file back. Execution happens in Azure DevOps, not in BirkNext.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

## Batch B

| Journey | Status | Result |
|---|---|---|
| MessagingReviewWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| NavigationWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| NewTestPlanFromTemplateWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| PerformanceTestplansWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| PerformanceTestReviewWorkflowTests | Skipped | 1 total; 0 failed; 1 skipped |
| PipelineReviewSecurityWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| ProjectEvidenceWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ProjectSourcesWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| RealM2lbProjectSourcesTests | Skipped | 1 total; 0 failed; 1 skipped |
| RecommendedWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| RenderStabilityRealM2lbTests | Skipped | 3 total; 0 failed; 3 skipped |
| ResilienceOverviewWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| RuntimeDiagnosticsWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ScenarioCentricManualTestingWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| SeededTestplansInToolsRealM2lbTests | Skipped | 1 total; 0 failed; 1 skipped |
| SeedingWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| SignInPerApiStandInTests | Passed | 1 total; 0 failed; 0 skipped |
| SkolenaervaerChainWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| SkolenaervaerQuickRunWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| SpecificationFormatWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| StoryClosureCheckWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| StoryStatusRealM2lbTests | Skipped | 1 total; 0 failed; 1 skipped |
| SystemSettingsSectionsWorkflowTests | Passed | 2 total; 0 failed; 0 skipped |
| TechnicalTestingRealM2lbJourneyTests | Skipped | 1 total; 0 failed; 1 skipped |
| TechnicalTestingViewsWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| TechnicalTestingWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| TestDataWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| TesterJourneysRealM2lbTests | Skipped | 10 total; 0 failed; 10 skipped |
| TestPlanningSettingsWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ToolReadinessWorkflowTests | Passed | 1 total; 0 failed; 0 skipped |
| ToolTabsRealM2lbTests | Skipped | 4 total; 0 failed; 4 skipped |
| ToolTabsStandInTests | Failed | 6 total; 1 failed; 0 skipped |
| ToolViewsWorkflowTests | Failed | 1 total; 1 failed; 0 skipped |

### MessagingReviewWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-MessagingReviewWorkflowTests.log`

**Test method(s):**
- `A_tester_reviews_the_messaging_runs_the_stand_in_and_records_the_smoke_test`

**What this journey covers:**

2026-12-14 Messaging Review (Verktøy) in a real browser. A tester imports a synthetic «Shop» (journey-data/messaging-review/source: two services on Wolverine over Azure Service Bus and their Service Bus in Terraform for qa, tt02 and prod; zipped in memory at test time, never into testdata) as a new project, then: the menu has Messaging Review under Verktøy; Handlers shows the handlers with their policies and file:line, the default-policy text, the findings and the Terraform match per environment without production; Checks says it never touches QA above the Run button and runs the stand-in; Testplans shows the seeded «Meldinger røyktest» and «Record in testplans» writes the stand-in result once; no horizontal scroll at 1440 and 390 px; no flicker; screenshots. No message is sent anywhere.

**Manual repeat steps:**
- [ ] Import the synthetic shop as a new project
- [ ] Messaging Review is under Verktøy
- [ ] Handlers: policies with file:line, the default policy, the findings
- [ ] Queues and topics against Terraform, production never shown
- [ ] Checks: never QA, above the Run button; the stand-in runs
- [ ] Testplans: «Meldinger røyktest» is seeded and the stand-in result is recorded once
- [ ] No horizontal scroll at 1440 and 390 px

### NavigationWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-NavigationWorkflowTests.log`

**Test method(s):**
- `All_modules_lists_every_module_once_and_every_enabled_module_opens`
- `A_module_outside_the_workspace_opens_without_switching_it_and_the_choice_survives_a_reload`

**What this journey covers:**

All Modules is the complete catalog and every workspace view only a preference: every enabled module is listed once and opens at its route, search finds a module by what it does, a module outside the current workspace opens without switching the workspace silently, Back/Forward work, and the chosen workspace survives a reload.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### NewTestPlanFromTemplateWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-NewTestPlanFromTemplateWorkflowTests.log`

**Test method(s):**
- `A_testplan_from_a_template_gets_exactly_its_groups_and_a_persons_own_template_is_offered_while_an_archived_one_is_not`

**What this journey covers:**

2026-12-09 (no browser test covered it): «Testplaner → Ny testplan → Fra mal», the way a tester starts an empty testplan. The template's groups are previewed, the plan is created with exactly those groups and no test cases, and it opens in «Planlegg og klargjør». A person's own template (a copy of a built-in one, made through the template API that answered 405 before 2026-12-09) is offered as «(egen mal)», and an archived one is not.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### PerformanceTestplansWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-PerformanceTestplansWorkflowTests.log`

**Test method(s):**
- `A_performance_case_run_automatically_is_listed_in_Automated_testplans_and_follows_the_plans_archive_status`

**What this journey covers:**

2026-12-11 (user: «create same type of Automated testplan tab as you did in AQR … Move Performance Test Review to verktøy … Testplans should follow status from testplans page»; «Journey tests for PTR and pipeline review are also important»; «Also ui tests - with screenshots»). Performance Test Review → Automated testplans end to end in the browser, without k6 (that is PerformanceTestReviewWorkflowTests): The seeded US 52881 plan (Skole source); one case is made a performance case run automatically («Verktøy: Performance», «Utførelse: Automatisert») through the plan's own save API. The main menu has Performance Test Review under Verktøy, and it opens on Load tests | Automated testplans. Automated testplans lists the plan with that case only. The plan is archived in Testplaner: the tab shows it disabled with the reason; restored, it is active again.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### PerformanceTestReviewWorkflowTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-PerformanceTestReviewWorkflowTests.log`

**Test method(s):**
- `Scenario_run_baseline_slower_run_shows_the_regression_and_the_report_carries_it`

**What this journey covers:**

Performance Test Review end to end with the real k6 engine (Podman) against a local stand-in target, as a tester does it: add a scenario, set a small workload and a P95 drift policy, save, check readiness, run, promote the run to the baseline, make the target slower, run again, see the parameter changes against the baseline (results, regression comparison) and export the HTML report. Opt-in: start the stand-in with performance-target/start-target.ps1 and set BIRKNEXT_PERFORMANCE_TARGET_URL (for example http://localhost:18091) next to the browser server variables. No external system is contacted. Guide: docs/guides/technical-testing.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### PipelineReviewSecurityWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-PipelineReviewSecurityWorkflowTests.log`

**Test method(s):**
- `Security_checks_are_shown_per_pipeline_and_recorded_on_the_seeded_testplan_and_an_archived_plan_is_disabled`
- `Tests_tab_shows_which_tests_each_pipeline_runs_what_is_built_but_not_run_the_opt_in_and_result_publishing`

**What this journey covers:**

2026-12-11 (user: «Maybe we can have similar functionality as we did in AQR and PTR in Pipeline review .. new tab etc.. create seeded testplan like iteration14»; «And this should be moved to verktøy + userguide»; «Journey tests for PTR and pipeline review are also important»; «Also ui tests - with screenshots»). End to end in the browser, with screenshots of every view: A project with M2LB's six service folders and pipelines like M2LB's: a disabled MSDO step, Trivy before the push, a deployment to QA and a nightly re-scan of QA. The seeded «M2LB – Sikkerhetsskanning i pipelines» testplan comes with the import. The main menu has Pipeline Review under Verktøy (not under Source & Architecture). Teknisk testing → Testplaner shows «Sjekkes av Pipeline Review» on the plan. Pipeline Review → Security: the placeholder and the missing code scan fail; the image scan before the push, blocking and the nightly re-scan pass. Pipeline Review → Testplans: «Record in testplans» writes Bestått on SEC-01 and Feilet on SEC-06 by «Pipeline Review», and a second click records nothing new. The plan is archived: it is shown disabled with the reason, and nothing can be recorded. No request leaves the machine: Pipeline Review reads the imported source only.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ProjectEvidenceWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ProjectEvidenceWorkflowTests.log`

**Test method(s):**
- `A_source_shows_its_roles_for_the_Target_Application_and_they_are_edited_in_place`

**What this journey covers:**

Project Evidence, end to end on an isolated BirkNext (2026-11-20): a synthetic project is imported and becomes the QA environment's Target Application; the Project tab lists its source with detected capabilities, assigned roles (several, primary marked), review status and evidence completeness; Edit roles opens the checklist in place and saves; the roles survive a reload; no horizontal scrolling at 1440 and 390 px.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ProjectSourcesWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ProjectSourcesWorkflowTests.log`

**Test method(s):**
- `Project_component_and_infrastructure_import_in_one_go_from_the_folder_with_the_project_first`

**What this journey covers:**

Project Sources → Import from folder (2026-12-09), end to end: a project's sources (project, component, infrastructure) point at a folder of synthetic ZIPs → the pop-up suggests the folder's ZIP files per tab, the project's own ZIP preselected → one click per optional tab → Import runs the project first, then the component, then the infrastructure, each through the ordinary import → the project is the current project with its component → importing the same component again says «Already imported» and imports nothing. Nothing leaves the machine.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### RealM2lbProjectSourcesTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-RealM2lbProjectSourcesTests.log`

**Test method(s):**
- `M2LB_and_its_components_import_in_one_go_and_the_modules_and_filters_work`

**What this journey covers:**

2026-12-09 real acceptance (user: «Make sure in import we import M2LB as main application and components and see all are included in modules combobox.. select different modules, filters etc»). Opt-in: BIRKNEXT_M2LB_MANUAL_ARCHIVE (the M2LB ZIP) and BIRKNEXT_M2LB_COMPONENT_ARCHIVES (component ZIPs, «;»-separated, e.g. M2LB.Common). Project Sources imports M2LB first and then its components in one go from a local folder; the project is current; «Modul» in Finn og forstå lists M2LB's modules (and a component's, when it has a specification); choosing modules changes the scenarios; the filters (Manuell/Teknisk/Alle, search, priority) narrow the list and «Nullstill» restores it. Nothing leaves the machine.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### RecommendedWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-RecommendedWorkflowTests.log`

**Test method(s):**
- `Old_getting_started_links_land_on_the_dashboard_with_their_query_kept`

**What this journey covers:**

Recommended Workflow was retired on 2026-11-19 (the Dashboard owns the review path). Old /getting-started links, bookmarks and deep links land on the Dashboard with their query kept, and the retired page is not left in the history (Back does not bounce to it again).

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### RenderStabilityRealM2lbTests

**Run status:** Skipped - 3 total; 0 failed; 3 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-RenderStabilityRealM2lbTests.log`

**Test method(s):**
- `Pipeline_Review_flow_and_every_view_stay_still_once_loaded`
- `Main_journey_pages_stay_still_once_loaded`
- `Sibling_tool_pages_and_workspaces_stay_still_once_loaded`

**What this journey covers:**

2026-12-13 (user: «flickering in Pipeline Review › Flow › aspire-validation — check other areas as well»), on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in like RealM2lbProjectSourcesTests). Cause: the browser fires «toggle» for every change of a details element's open attribute, also the ones a render makes; the kit's Details reported each as «!Open», so opening a second pipeline made the page re-open the first, close the second, and so on for ever. Every view of Pipeline Review, the Flow disclosures (aspire-validation, switching pipelines, returning to the tab, filtering) and the sibling tool pages must go idle: no DOM mutation and no toggle event in a 3 s window once loaded (StableRender). Read-only: nothing is run, sent or recorded. Every step runs and is screenshotted.

**Manual repeat steps:**
- [ ] Pipeline Review loads M2LB's review and then stays still
- [ ] Flow › open aspire-validation: it opens once and nothing changes afterwards
- [ ] Flow › open person-dev while aspire-validation is open: one pipeline open, no ping-pong
- [ ] Flow › back to aspire-validation: person-dev closes, no ping-pong
- [ ] Flow › leave the tab and come back: aspire-validation is still open and still
- [ ] Flow › filter by «aspire», then clear: rows re-used, no disclosure toggles by itself
- [ ] Dependency Review › every source section stays still

### ResilienceOverviewWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ResilienceOverviewWorkflowTests.log`

**Test method(s):**
- `A_tester_sees_what_happens_when_a_service_is_slow_or_down_and_never_sees_production`

**What this journey covers:**

2026-12-14 Resilience overview (Verktøy → Resilience: «what happens when service X is slow or down?»), in a real browser. The journey imports a synthetic multi-service source (journey-data/resilience-overview/source: OrderService → PaymentService → BankService and StockService → BankService, with a custom pipeline, the standard handler, Polly v7, a client without resilience and a production appsettings; example.test hosts; zipped in memory, never into testdata) through the Source Analysis upload, then: the table per service with QA values first, the paths with their worst-case wait or «can't compute», the findings (stacked retries, timeout order, no timeout, retried POST), the Gateway layer read from Gateway Review (2026-12-14: the Proxy's routes, so whole paths are computed), Messaging read from Messaging Review, production never on the page, no horizontal scroll at 1440 and 390 px, no flicker, screenshots. No environment is contacted: only BirkNext's own API is called.

**Manual repeat steps:**
- [ ] Import the synthetic shop source and open Resilience
- [ ] The table shows each call with QA values and a plain sentence
- [ ] Production is not shown, and the page says so
- [ ] The paths show the worst-case wait, or what is unknown
- [ ] The findings name stacked retries, timeout order, no timeout and the retried POST
- [ ] Switching to Default rebuilds the table from the base configuration
- [ ] No horizontal scroll at 1440 and 390 px

### RuntimeDiagnosticsWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-RuntimeDiagnosticsWorkflowTests.log`

**Test method(s):**
- `Runtime_diagnostics_reads_plainly_without_overlap_and_keeps_developer_actions_last`

**What this journey covers:**

2026-12-13 (Diagnostics overhaul; user: long service names ran over their values, «Warning» beside «Warnings 0», red buttons on top): System Settings › Diagnostics › Runtime Diagnostics and System Diagnostics in a real browser. The headline never says «warning» without a warning count; groups are full width, healthy ones closed; in Runtime services the name and the value of every row never overlap (bounding boxes) at 1440 and at 390 px; no horizontal scroll; Developer actions come last and closed, and «Reset workspace» asks in the kit dialog (answered Cancel: nothing is reset). Screenshots at both widths. Read-only.

**Manual repeat steps:**
- [ ] Runtime Diagnostics: the headline matches the counts
- [ ] Groups are full width; healthy groups are closed
- [ ] Runtime services: name and value never overlap at 1440 and 390 px
- [ ] Developer actions come last, closed, and Reset workspace asks first
- [ ] System Diagnostics uses the same summary and rows

### ScenarioCentricManualTestingWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ScenarioCentricManualTestingWorkflowTests.log`

**Test method(s):**
- `A_tester_prepares_cases_under_a_scenario_links_a_requirement_translates_reviews_and_exports_in_Norwegian`
- `A_tester_works_by_user_story_translates_the_whole_plan_and_reorders_scenarios_cases_and_steps`

**What this journey covers:**

Scenario-centric Plan & prepare, end to end on an isolated BirkNext with a synthetic project shaped like M2LB's SkoleService specification (own wording: user stories with numbered Given/When/Then acceptance scenarios, functional requirements in their own section, none named by the scenario). A tester chooses three scenarios, opens the "child past compulsory school age" scenario, confirms a suggested requirement, translates the scenario through the LibreTranslate provider (a local stand-in: nothing external), edits the Norwegian text, adds a second test case beneath the scenario, reloads, asks for clarification and approves, reads the version history and exports the scenario's cases in Norwegian to an Azure DevOps XLSX file whose content is checked.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### SeededTestplansInToolsRealM2lbTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SeededTestplansInToolsRealM2lbTests.log`

**Test method(s):**
- `Seeded_testplans_of_the_real_M2LB_import_run_in_their_tools_record_back_and_show_in_the_reports`

**What this journey covers:**

2026-12-11 (journey B): on the REAL M2LB import (M2LB + M2LB.Common), the seeded testplans that come with the import are each taken to their own tool page, run or evaluated where that is possible locally (no real sign-in, nothing bypassed: a case that needs a QA sign-in must be held with its reason), recorded back on the testplan where the tool records, and the plan's Testgjennomføring / Testrapport show the result. One import, then one step per tool. Every step is asserted; a failing step is collected (with its screenshot) so one run shows every tool, and the test fails at the end when any step failed. A step log (JSON) is written next to the screenshots.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### SeedingWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SeedingWorkflowTests.log`

**Test method(s):**
- `Seeded_content_follows_one_rule_a_delete_stays_deleted_until_Restore_missing`
- `A_copy_of_a_built_in_template_is_the_persons_own_and_can_be_renamed_archived_and_restored`

**What this journey covers:**

2026-12-09 (one seeding rule, shared seed engine), end to end in the browser: System Settings → Seeded content lists what BirkNext seeded with the same two actions everywhere; a built-in testplan template that is archived stays archived until «Restore missing» shows it again; a deleted seeded Target Environment stays deleted until «Restore missing» brings it back; «Reset to default…» asks first and keeps the environments. Every change is undone by the test itself (the shared database of the run keeps BirkNext's built-ins).

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### SignInPerApiStandInTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SignInPerApiStandInTests.log`

**Test method(s):**
- `One_click_opens_person_in_the_dedicated_browser_searches_the_Test_Data_child_and_the_API_signs_in_without_Check_sign_ins`

**What this journey covers:**

2026-12-13 (user: «After opening dedicated browser I have to go to /person and search for child. Can't we open the dedicated browser directly with /person and Anand as search criteria so that we don't have to check sign-ins manually?»): Target Environments → Authentication → Sign-in per API → «Open in dedicated browser» on Person opens /person in the dedicated browser's signed-in tab, types the Test Data search term (a QA test child's surname) into the child search box, and the line flips to «Signed in» WITHOUT pressing «Check sign-ins». THE APPLICATION IS PersonServiceStandIn, a local stand-in on this machine, NOT M2LB QA: one token per API (like M2LB's one Entra sign-in per API); its start page signs in to Autorisasjon only and its person lookup there is refused (401), so Person needs a search on /person — the page shaped like M2LB's (child search box «Søk etter barn med navn eller barn-ID», plus a list filter). The dedicated browser is Chromium with the REAL Browser Companion extension, paired for the stand-in's origin, going through the isolated BirkNext's Local HTTPS proxy. Prerequisites as Kode67StandInTests (the stand-in certificate; scripts/run-workflow-tests.ps1 sets them only when they hold). 2026-12-13 (audit G3/G4, user: «fix»): a SECOND tab of the application is open in the dedicated browser (opened after sign-in, without the sign-in), and the one click still searches in the tab the tester signed in with. A run on Person before its sign-in is refused (401); after the environment changes, that «Refused (401)» is not shown for the new environment. 2026-12-13 (user: «In the older version we had /person in Check sign-ins. How is it handled now?»): after the environment change the proxy runs a FRESH session in which the dedicated browser has called nothing yet; Person is still listed («Not used yet», known from the earlier session) with its «Open in dedicated browser» on /person and the Test Data term, and «Sign in to all remaining» counts it — before /person is visited in the new session.

**Manual repeat steps:**
- [ ] Import: an application with M2LB's service folders brings its Test Data (the QA test children)
- [ ] Target Environment (Test, sign-in per API) on the stand-in; the Local HTTPS proxy runs for it
- [ ] The dedicated browser: Chromium with the real Browser Companion (paired for the stand-in) through the proxy; caseworker A signs in
- [ ] A run on Person before its sign-in is refused (401): Person is «Refused (401)» for this environment
- [ ] Authentication → Sign-in per API: Person not signed in; «Open page» says (tooltip) it opens /person and searches the Test Data term
- [ ] One click with two tabs open: /person opens and the search runs in the tab the tester signed in with; Person flips to «Signed in» without Refresh status
- [ ] The environment changes: the old «Refused (401)» is not shown for the new environment, not even briefly; Person is listed «Not used yet» in the fresh session

### SkolenaervaerChainWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SkolenaervaerChainWorkflowTests.log`

**Test method(s):**
- `Altinn_to_Bufdata_is_verified_end_to_end_and_a_broken_handoff_is_reported_as_what_it_is`

**What this journey covers:**

The Skolenærvær chain end to end in Integration suites, as a test lead runs it, against a local stand-in of every system (SkolenaervaerStandIn; nothing external): the project → the four source packages (Altinn app + MU, MM, SkoleService + Person, Bufdata) → discover and approve the sources per stage → save the composite context → generate the suite → approve the plan → preflight (FULL_E2E, data-changing calls named) → confirm and authorise → run: every stage observed, every boundary's correlation confirmed, the stand-in's own ledger shows one report through all seven transitions → MM rejects → Incomplete (never a pass) → MM answers with another message id → WrongCorrelation. Guide: docs/guides/technical-testing.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### SkolenaervaerQuickRunWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SkolenaervaerQuickRunWorkflowTests.log`

**Test method(s):**
- `Development_environment_seeds_the_setup_runs_every_scenario_dry_and_cleans_up`
- `Production_environment_is_never_seeded_but_a_dry_run_still_sends_nothing`

**What this journey covers:**

2026-12-09 (user: «Also Integration Testing and Skolenærvær journeys»): Skolenærvær med ett klikk. On a Development Target Environment the default setup is seeded (and shown as seeded content), «Kjør alle tester» stores a dry run of every scenario with a reason for each one that is not ready, a second run is kept beside the first, real sending stays off without Local Tester trust, and «Rydd opp» removes the stored runs. On Production nothing is seeded (the default setup is refused), while a dry run, which sends nothing, still works.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### SpecificationFormatWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SpecificationFormatWorkflowTests.log`

**Test method(s):**
- `An_OpenSpec_import_is_detected_stored_corrected_in_System_Settings_and_Testoversikt_shows_current_proposed_and_archived_apart`

**What this journey covers:**

System Settings → Spesifikasjonsformat and Testoversikt with an OpenSpec project, in a real browser (2026-11-27). A synthetic OpenSpec package is imported through Project Import (a new application: processed as Spec Kit, the default), the application is switched to OpenSpec in System Settings (impact shown, confirmation required, persisted across a reload), the same package is imported again as a new version of that application, and Testoversikt shows the OpenSpec source status: current figures, proposals and archive apart. The reconciliation runs on request.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### StoryClosureCheckWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-StoryClosureCheckWorkflowTests.log`

**Test method(s):**
- `A_tester_checks_whether_a_story_can_be_closed_creates_the_suggested_cases_after_confirming_and_copies_the_comment`

**What this journey covers:**

Change Traceability › Story closure check (2026-12-14) end to end on an isolated BirkNext whose Azure DevOps is the local stand-in (AzureDevOpsStandIn with a synthetic story, reached through the DevelopmentBaseUrl seam; nothing external). A tester imports a synthetic source, connects Azure DevOps in System Settings, checks user story 16843 and sees ONE verdict computed from the facts (never greener than a row: the imported ZIP has no commit, so «Changed lines» is not verified and the verdict is «Ready with limits»), the PR's «43/43» as «Reported», the pipeline run after the merge, creates the suggested Teknisk testing cases after the kit confirm (a re-check shows them as created, never twice), copies the Norwegian comment (nothing posted: the stand-in records reads only), with no horizontal scroll at 1440/390 px, a stable render and screenshots per step. Synthetic data only.

**Manual repeat steps:**
- [ ] Import the synthetic source
- [ ] Connect Azure DevOps (stand-in) in System Settings
- [ ] Open Story Closure Check from the menu
- [ ] Check the story: one verdict from the facts
- [ ] No horizontal scroll at 1440 and 390 px
- [ ] Create the suggested cases in Teknisk testing after the confirm
- [ ] Checking again shows the cases as created, never twice
- [ ] Copy the Norwegian comment (nothing is posted)
- [ ] Change Traceability links to the check

### StoryStatusRealM2lbTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-StoryStatusRealM2lbTests.log`

**Test method(s):**
- `After_the_next_M2LB_import_both_boards_show_completed_and_new_stories_their_results_and_the_section_follows_its_switch`

**What this journey covers:**

2026-12-12 (user decision): «Brukerhistorier» on Testoversikt after a new import, on REAL data — two small cuts of the real M2LB.zip (journey-data/story-status/build-storystatus-zips.ps1, written next to it; the ZIPs are git-ignored and run-workflow-tests.ps1 builds them): M2LB-storystatus-v1.zip: Frontend 002 and 009, Proxy 001 and the Proxy source, with their real, mixed task status. M2LB-storystatus-v2.zip: the next version — 009 US1 and US4 and Proxy US1 have every task ticked, and 009 US6 and Proxy US4 are new. Both are imported as M2LB.zip through Project Sources (with M2LB.Common.zip), so the second import is the next version of the same application. On BOTH boards (Manual Testing: Frontend; Technical Testing: Proxy, Teknisk by M2LB's classification rule «Proxy/specs/*»): the banner, the «Fullført nå»/«Ny» rows, «Bare endret siden forrige import», «Test nå» → Finn og forstå → Klargjør AC, results after a Bestått and a Feilet on the cases of one story (red: tasks completed and a failure), a row opening its cases, and the System Settings switch hiding and showing the section, also after a reload. Nothing external is contacted.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### SystemSettingsSectionsWorkflowTests

**Run status:** Passed - 2 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-SystemSettingsSectionsWorkflowTests.log`

**Test method(s):**
- `A_rebuilt_BirkNext_offers_a_reload_and_a_start_against_mixed_files_says_so`
- `Every_System_Settings_section_and_Target_Environments_tab_opens_by_address`

**What this journey covers:**

Read-only smoke of System Settings: every section in the menu (DocumentationCatalog.SettingsGroups) opened by its address, and every Target Environments tab (?section=target-environments&tab=…): the menu marks it, the content names it, no page error, and no horizontal scroll at 1440 px and at 390 px. The retired «authentication» section opens Target Environments → Authentication; an unknown section opens General. The only interaction is the menu search (filter, then cleared): no setting is changed.

**Manual repeat steps:**
- [ ] Feature visibility opens; the tab knows the build it booted with
- [ ] The server now serves another build: «BirkNext was updated» with Reload, once
- [ ] Reload starts the new build and the notice is gone
- [ ] A start against files from another build says «rebuilt while loading — reload»
- [ ] Target Environments tabs: click and arrow keys move across groups
- [ ] Retired section=authentication opens Target Environments → Authentication
- [ ] Unknown section opens General
- [ ] Menu search filters the sections and clearing restores them (changes no setting)

### TechnicalTestingRealM2lbJourneyTests

**Run status:** Skipped - 1 total; 0 failed; 1 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-TechnicalTestingRealM2lbJourneyTests.log`

**Test method(s):**
- `Technical_tester_imports_real_M2LB_discovers_plans_runs_and_reports`

**What this journey covers:**

2026-12-11: the technical tester's main path on REAL data. Opt-in: BIRKNEXT_M2LB_MANUAL_ARCHIVE (M2LB ZIP) and BIRKNEXT_M2LB_COMPONENT_ARCHIVES (M2LB.Common). Import M2LB + components through Project Sources → switch the workspace to Technical Testing → Teknisk testoversikt (next action, no horizontal scroll at 390 px) → Finn og forstå (four areas, coverage, area filter keeps the stage, «Modul» lists M2LB's modules) → Planlegg og klargjør (a new technical testplan, a scenario added and prepared as a test case, readiness checklist, specialist link) → Testplaner: a seeded plan and the new one run (result per case), a new test round, the Testrapport shows the recorded results, a reload keeps them. Report: AIAssisted\docs\testing\technical-testing-journeys\A-import-to-run.md.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### TechnicalTestingViewsWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-TechnicalTestingViewsWorkflowTests.log`

**Test method(s):**
- `Technical_Testing_filters_tabs_panels_and_old_addresses_open_the_right_view`

**What this journey covers:**

The Technical Testing views no other journey opens, on the test's own synthetic project: the per-area filter for frontend and performance, the old «?area=e2e» link, a figure opened from the overview (?work=), the Discover tabs in technical mode, the Testplaner tabs (Utviklertestgjennomgang, Kildesjekk GraphQL, archived plans, Overfør testplan), the developer-review redirect, a plan's Versjoner and Kildeendringer panels, the old /assess and /verify addresses and the overview's ?area= filter. Each step is screenshotted.

**Manual repeat steps:**
- [ ] Import a synthetic project and open Technical Testing
- [ ] Old link ?area=e2e says UI Test Automation moved and links to it
- [ ] A figure on the overview opens its work list on Finn og forstå (?work=)
- [ ] Discover tabs scenarios, cases and coverage in technical mode
- [ ] Create a technical plan for the plan views
- [ ] Testplaner ?tab=utviklertester shows the developer-test review
- [ ] Testplaner ?tab=kildesjekk-graphql shows the GraphQL source check
- [ ] Testplaner ?plans=archived lists archived plans without the create form
- [ ] Testplaner ?transfer=<id> opens Overfør testplan for the plan
- [ ] /technical-testing/developer-review without a plan redirects to Testplaner's review tab
- [ ] /technical-testing/assess redirects to Finn og forstå
- [ ] /technical-testing/verify redirects to the overview
- [ ] Overview ?area=api shows only the API area's tool results

### TechnicalTestingWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-TechnicalTestingWorkflowTests.log`

**Test method(s):**
- `Stages_keep_project_and_area_and_verify_never_reports_a_run_that_did_not_happen`

**What this journey covers:**

Technical Testing on the test's own project: home → Discover & assess (four areas, area filter keeps the stage) → Configure & prepare → a specialist module and Back to the same stage and area with the same project → Verify & investigate. A project with no recorded runs must say so for every area — static evidence is never shown as a runtime result — and a reload keeps the stage.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### TestDataWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-TestDataWorkflowTests.log`

**Test method(s):**
- `Kode67_link_edit_delete_and_restore_of_the_built_in_set_keeps_the_edit`

**What this journey covers:**

Test Data redesign (2026-12-06) end to end, as a tester uses it with the built-in Kode 6/7 data (synthetic; nothing external is called): the Kode 6/7 page's «Endre testbarn og saksbehandlere» → the Data tab with the «Built-in · Kode 6/7» group open → edit the case handlers → the row says Built-in · Edited → delete one built-in GraphQL variable set (the dialog says it can be restored) → the missing notice appears without a reload → Restore missing on the group → the item is back, the edited item is kept as edited, and Maintenance shows the set complete. The seeds stay add-missing only: the restore never overwrites the edit. Guide: user-guide#test-data-built-in.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### TesterJourneysRealM2lbTests

**Run status:** Skipped - 10 total; 0 failed; 10 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-TesterJourneysRealM2lbTests.log`

**Test method(s):**
- `Seeded_Kode67_plan_is_copied_exported_as_JSON_imported_as_an_own_plan_archived_and_restored`
- `A_case_of_the_own_Kode67_copy_moves_to_the_technical_twin_after_asking_and_is_Fjernet_here`
- `Own_Kode67_copy_is_run_Bestatt_and_Feilet_a_new_round_starts_Ikke_kjort_and_the_report_shows_round_1`
- `Edit_and_resend_of_a_GraphQL_barn_call_from_B022_0059_to_B022_0108_shows_the_hidden_child_and_saves_an_edited_copy`
- `Del_testplan_another_tester_imports_a_read_only_Delt_av_copy_and_Slutt_a_dele_removes_the_file`
- `A_changed_scenario_in_a_new_M2LB_version_marks_the_case_and_its_new_text_is_a_proposal_until_accepted`
- `Archived_copies_of_automated_seeded_plans_cannot_be_run_in_the_tools_restored_ones_can_and_deleted_ones_are_gone`
- `A_deleted_seeded_Renovate_plan_leaves_Dependency_Review_and_Hent_pa_nytt_fra_BirkNext_brings_it_back_fresh`
- `Utviklertestgjennomgang_of_a_real_M2LB_module_keeps_Godta_forslaget_Foresla_teknisk_test_with_a_draft_and_Trenger_avklaring`
- `A_local_test_environment_of_another_project_is_refused_and_once_bound_to_M2LB_the_Testrapport_names_it`

**What this journey covers:**

2026-12-12: the User Guide's tester journeys («Slik tester du manuelt» 3, 7, 8, 9, 11, 12 and «Slik tester du teknisk» 7) that no browser journey covered yet, on REAL data: the real M2LB import (M2LB.zip + M2LB.Common.zip through Project Sources, RealM2lbImport), BirkNext's seeded testplan «Kode 6/7 – manuell test i M2LB» and the seeded Test Data rows of the Anand children (B022-0059 ordinary, B022-0108 Kode 6). Nothing external is contacted: M2LB QA is never called (the API Quality Review journey answers through an in-test stand-in, as AqrRealCallsWorkflowTests does). Each test makes its own copy of the seeded plan, so the tests do not depend on each other. Kopier testplan → Eksporter som JSON → Importer testplan (as an own plan) → Arkiver → Gjenopprett. «Flytt til teknisk testplan» on a case: BirkNext asks first; the case is «Fjernet» here and is in the twin plan in Technical Testing. Testgjennomføring: Bestått and Feilet (with a comment), «Start ny testrunde» (all «Ikke kjørt», round 1 readable), Testrapport. API Quality Review: «Edit and resend» of a GraphQL read call for B022-0059 changed to B022-0108; the difference is shown and «Save the changed call» keeps an «edited copy». «Del testplan» to a temporary sharing folder: another tester imports a read-only «Delt av …» copy (changed by «Kopier testplan»), «Slutt å dele testplanen» removes the file; the folder setting is put back afterwards. A changed version (a temp copy of the real M2LB.zip with one SkoleService scenario changed) is imported: the case is marked, the new text is a proposal in Kildeendringer that changes nothing until «Oppdater planen fra gjeldende kilde».

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### TestPlanningSettingsWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-TestPlanningSettingsWorkflowTests.log`

**Test method(s):**
- `A_tester_switches_a_part_off_moves_a_card_by_keyboard_saves_and_sees_it_on_Testoversikt`

**What this journey covers:**

2026-12-13 (System Settings › Test Planning overhaul: «See the long tab names. Too much text.»), end to end in the browser on the real M2LB import: the short tabs with tooltips; a dashboard part switched off; a card of the top row moved one place up with the KEYBOARD (Arrow Up on its handle — the kit ReorderList); Save in the sticky ActionBar; Testoversikt then shows the new order without the part; no horizontal scroll at 390 px; screenshots of each step. Everything changed is put back by the test (the setup is installation-wide). Not run by the agent that wrote it («Don't wait for tests»): the first run is the user's.

**Manual repeat steps:**
- [ ] Follow the test method and class summary; this class does not emit JourneySteps labels.

### ToolReadinessWorkflowTests

**Run status:** Passed - 1 total; 0 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ToolReadinessWorkflowTests.log`

**Test method(s):**
- `Every_tool_shows_its_readiness_card_after_open_and_the_title_pill_agrees`

**What this journey covers:**

2026-12-13 (tool readiness): every page under Verktøy shows its readiness the same way — a kit ReadinessCard above Run, computed read-only on open, and a ReadinessPill in the title row. One step per tool: after open the card shows a state other than «Checking», the title pill and the card agree (state, tooltip = the card's line), a click on the pill brings focus to the card, and the page renders stably. The Target Environment is a local stand-in (ContractStandIn); nothing real is contacted and no review, check or load test runs.

**Manual repeat steps:**
- [ ] Frontend Quality Review: partial scope on the stand-in is «Ready with limits» in the pill and the card
- [ ] Opening the tools contacted nothing

### ToolTabsRealM2lbTests

**Run status:** Skipped - 4 total; 0 failed; 4 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ToolTabsRealM2lbTests.log`

**Test method(s):**
- `Integration_Quality_Review_result_tabs_Skolenaervaer_pack_and_scenario_capability_show_their_own_content_on_M2LB`
- `Pipeline_Review_section_tabs_show_M2LB_pipelines_stages_templates_and_environments`
- `Dependency_Review_source_sections_show_M2LB_and_M2LB_Common_rules_packages_and_versions`
- `Contract_checks_import_an_M2LB_source_contract_configure_its_environment_and_see_it_in_project_coverage`

**What this journey covers:**

2026-12-12 tab coverage of the tool pages whose content depends on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in like RealM2lbProjectSourcesTests): every tab is opened AND its content is asserted — its own content for M2LB, or a plain empty state that says why — never only that the tab opened. Integration Quality Review (every result tab after a read-only run, the Skolenærvær pack's areas and sub tabs, Setup & evidence › Integration journeys › Scenario capability), Pipeline Review (every section tab against facts from M2LB's YAML) and Dependency Review (every source section against M2LB's renovate.json and csproj files). Read-only: nothing is sent, locked, recorded or run against a target. Every step runs and is screenshotted (JourneySteps); the test fails at the end with every failed step.

**Manual repeat steps:**
- [ ] IQR read-only run on M2LB gives a result
- [ ] IQR result tab Overview: findings line, ten domain cards with coverage, runtime evidence sources
- [ ] IQR result tab Findings: «Prepare test» on a finding, or the no-findings statement
- [ ] IQR › the run is stored: after a reload «Previous runs» lists it and opens the same result
- [ ] Skolenærvær › Oversikt: context, guided steps, source evidence, configuration, test data, setup per flow, flows
- [ ] Skolenærvær › Oversikt › «Fortsett oppsettet»: the first open flow's Guided Setup, focused on its next required step
- [ ] Skolenærvær › Flyter by address with setup=continue opens Guided Setup directly
- [ ] Skolenærvær › Utdanningsdata: the open integration step's action leads to the Integration Catalog proposals
- [ ] Skolenærvær › Sikkerhet (Gradert tilgang): graded-access requirements and the Kode 6/7 testplan
- [ ] Skolenærvær › Verifisering › Runtime Message Verification: read-only scope and the verification panel
- [ ] Skolenærvær › Verifisering › Source / Architecture Checks: rule results with their evidence source
- [ ] Source / Architecture Checks › the summary's action: the M2LB integration is added from its Test Pack proposal, the M2LB application source is bound to it in Setup & evidence and the rules are assessed against it
- [ ] Setup & evidence › Integration journeys › Scenario capability: what each scenario needs and how far it is verifiable
- [ ] Pipeline Review opens M2LB's reviewed snapshot
- [ ] Pipeline Review › Overview: counts, DEV/QA validation cards, M2LB triggers and artifacts
- [ ] Pipeline Review › Flow: every pipeline with its M2LB stages
- [ ] Pipeline Review › Findings: source-based findings grouped, naming M2LB pipelines
- [ ] Pipeline Review › Tests: gating matrix and M2LB's test steps
- [ ] Pipeline Review › Security: the six pipeline security checks with results
- [ ] Pipeline Review › Testplans: «Record in testplans» records the security checks' results on the seeded M2LB testplan
- [ ] Testgjennomføring and Testrapport show the results recorded by Pipeline Review
- [ ] Pipeline Review › Environments: DEV and QA cards, M2LB deployments, progression stated
- [ ] Pipeline Review › Dependencies: M2LB's pipelines with roles and their stage templates
- [ ] Pipeline Review › Changes: snapshot comparison, or the plain «only one snapshot» state
- [ ] Dependency Review reviews M2LB with M2LB.Common included
- [ ] Dependency Review › Update flow: M2LB's 51 Renovate rules, groups and the never-updated Parquet.Net
- [ ] Dependency Review › Findings: findings that need review and the coverage limitations
- [ ] Dependency Review › Dependency mapping: M2LB uses M2LB.Common's package at 6.3.0
- [ ] Dependency Review › Rule check: what Renovate would do, per package of M2LB
- [ ] Dependency Review › Usage: real NuGet packages from M2LB's csproj files with their projects
- [ ] Dependency Review › Version differences: packages declared at other versions in M2LB and M2LB.Common
- [ ] Dependency Review › Policy & updates: M2LB's renovate.json files, managers and package rules
- [ ] Dependency Review › Source scope: M2LB primary with M2LB.Common related
- [ ] Dependency Review › Technical details: the declared inventory of M2LB
- [ ] Dependency Review › History: the stored source reviews
- [ ] Dependency Review › «Review again» stores a second run; History lists it first and shows it
- [ ] Contract checks › Import › From Source Analysis: one of M2LB's contracts is imported with its tests generated
- [ ] Configure environment: the imported contract is previewed against the local environment and its binding applied
- [ ] Project coverage: the contract is counted for M2LB with its generated tests

### ToolTabsStandInTests

**Run status:** Failed - 6 total; 1 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ToolTabsStandInTests.log`

**Test method(s):**
- `Api_Quality_Review_real_calls_are_saved_and_Seen_in_real_use_categories_filter_and_open_their_verdicts`
- `Api_Quality_Review_review_findings_prepare_a_test_and_an_automated_case_run_is_recorded_in_the_Testrapport`
- `Contract_checks_import_configure_run_chain_cover_review_and_retire_a_contract_version`
- `Performance_Test_Review_real_calls_become_a_load_test_that_runs_gets_a_baseline_and_is_recorded_in_a_testplan`
- `Dependency_Review_SBOM_deployed_evidence_and_inventory_journeys_end_in_stored_health_results`
- `Frontend_Quality_Review_run_issues_evidence_history_and_the_result_is_recorded_in_the_testplan`

**What this journey covers:**

2026-12-12 FULL tester journeys through the tool pages whose content does not depend on M2LB (user: «We should cover full journey.. not opening and closing»): every tab is acted on as a tester does, in the order a tester uses them, and its outcome is verified — on the tab and where a later page reads it (Testgjennomføring, Testrapport, Execution Results, reload, History). Targets are stand-ins only: API Quality Review › Real calls + Seen in real use: captured calls answered by an in-test proxy stand-in → open → save → saved list → each Seen-in-real-use category filters the verdicts → open a verdict. API Quality Review › review: ApiStandIn review → Overview, Contracts, Security (CORS + documentation exposure), Performance, Findings: open a finding → «Prepare test» into the application's testplan → the case exists → Automated testplans: run a case → recorded in the testplan → Testrapport says «kjørt av API Quality Review». Contract checks with ContractStandIn: import by URL → bind → Configure environment says why a URL import is not listed (it belongs to no project; configure + project coverage run from a source import in ToolTabsRealM2lbTests) → Tests: run → Execution Results → Chains: suggest, accept, approve, run → Coverage counts the executed operations → Contract review: choose the version, kept after reload → Lifecycle: deprecate, kept after reload. Performance Test Review (k6, opt-in like PerformanceTestReviewWorkflowTests): Real calls → «New load test from selected» → Overview → Scenario → Workload → Thresholds → Resources: observation on (readiness blocks, then is resolved) → Readiness → Run → Results → History: baseline → second slower run → Compare; Automated testplans: a performance case is prepared, run and recorded. Dependency Review with the synthetic files in testdata/journeys/dependency-review: Review SBOM (packages.lock.json validated; build SBOM → health result → Summary, Findings, Dependencies, Evidence, History) → deployed SBOM → Deployed evidence comparison → Differences, Target, History → Deployed capture from a local Blazor stand-in site → comparison → Existing inventory with Automation. Only rpm components are reviewed: Dependency Review sends only NuGet names to nuget.org / OSV, so nothing leaves the machine. Frontend Quality Review (opt-in, stand-in site): run → Summary → Issues: open an issue → Coverage → Evidence → History → Automated testplans: «Record in testplans» → the case is recorded → Testgjennomføring and Testrapport show «Frontend Quality Review». Every step runs and is screenshotted (JourneySteps); a test fails at the end with every failed step.

**Manual repeat steps:**
- [ ] Real calls › Captured: the three calls the proxy caught are listed; one is opened with its request and response
- [ ] Real calls › «Save selected» keeps two calls; the Saved view lists them
- [ ] Seen in real use reads the captured calls: KPIs and All
- [ ] Seen in real use › All again shows every verdict
- [ ] The tester's application (synthetic Skole) with its technical testplan US 52881 is selected
- [ ] AQR reviews the deliberately broken stand-in
- [ ] AQR › Overview: what needs attention, coverage and the reviewed service
- [ ] AQR › Contracts: the published OpenAPI and the contract checks
- [ ] AQR › Security: CORS wildcard-with-credentials issue, headers and the documentation exposure probe
- [ ] AQR › Performance: the timing summary and the slow /api/children answer on REST
- [ ] AQR › Findings: open a finding and «Prepare test» adds it to the testplan US 52881
- [ ] The prepared case opens in its testplan from the finding
- [ ] Run setup: US 52881 Test Data children, the DEV Target Environment on the HTTPS stand-in, the application used once through the Local HTTPS proxy
- [ ] AQR › Automated testplans: UT01 is run against the stand-in, passes and is recorded in the testplan
- [ ] AQR › Automated testplans: FR04 gets the wrong answer, fails and is recorded in the testplan
- [ ] Testgjennomføring and Testrapport show both cases as run by API Quality Review
- [ ] Import: the stand-in's OpenAPI contract by URL, bound to the environment, tests generated
- [ ] Configure environment: a URL-imported contract belongs to no project, so it is not offered and the page says why
- [ ] Tests: approved test data pinned, the ready tests run, Execution Results shows every call passed
- [ ] Chains: a suggested chain (list → details by id) is accepted, approved and run; every call passes
- [ ] Coverage: the runs count — operations executed and verified are assessed
- [ ] Contract review: API Quality Review's service uses this contract version; the choice is kept after reload
- [ ] Lifecycle: the version is deprecated; after reload the state, banner and list tag say Deprecated
- [ ] Real calls: the saved calls are listed; a DELETE call cannot become a load-test step
- [ ] Real calls › «New load test from selected» makes one load test of the two GET calls
- [ ] Scenario: the two steps are the saved calls' GET requests
- [ ] Workload and Thresholds: 6 users for 15 s (the saved calls keep their 1 s think time); a P95 drift threshold is added; the load test is saved
- [ ] Overview: the saved load test's scenario, workload and next step
- [ ] Resources: resource observation without a component blocks readiness; observing the BirkNext API component resolves it
- [ ] Run → Results: the run completes with its percentiles and thresholds passed; k6 loaded the stand-in
- [ ] History: the run is promoted to the baseline
- [ ] A second run against a slower target regresses against the baseline; Compare says potential regression on P95
- [ ] Automated testplans: a performance case is prepared as a load test (linked when saved)
- [ ] Automated testplans: the case runs, but is not recorded while the Target Environment is not bound to the testplan's version — the page says what to do
- [ ] «Knytt testmiljøet til denne versjonen»: the k6 Target Environment is bound to the testplan's version
- [ ] Automated testplans: run again, the case's result is recorded on the case
- [ ] Testgjennomføring shows the performance case's recorded result, run by Performance Test Review
- [ ] Testrapport: the performance result is «kjørt av Performance Test Review», stored as a tool result, never manual
- [ ] Evidence chooser: four modes with their purpose
- [ ] Review SBOM: the PersonService packages.lock.json is validated into a NuGet inventory (validation only, offline)
- [ ] Review SBOM: the PersonService image build SBOM → health review → Summary, Findings, Dependencies, Evidence, History
- [ ] Sbom
- [ ] Review SBOM: the image SBOM deployed to QA is validated as deployed evidence
- [ ] Deployed evidence: build SBOM vs the QA SBOM → Differences (older openssl-libs, extra curl-libs), Target, History
- [ ] Deployed
- [ ] Deployed evidence: capture from the stand-in Blazor site (classic boot manifest) → comparison with the build SBOM
- [ ] Existing inventory: the build SBOM's stored inventory → health review with Automation
- [ ] Inventory
- [ ] A testplan case becomes an automated Frontend Quality Review case
- [ ] Before the run: the review page, everything that sets up the run above Run
- [ ] Run against the stand-in site (broken mode) → Summary: the key issues; one is opened
- [ ] Issues: the missing CSP issue is opened with its pages and source-finding evidence
- [ ] Coverage: the engine matrix of this run
- [ ] Evidence: the source findings behind the issues
- [ ] History: the completed run is stored for this Target Environment
- [ ] Automated testplans: the case is judged from the latest run and «Record in testplans» records it
- [ ] Testgjennomføring and Testrapport show the case as run by Frontend Quality Review

### ToolViewsWorkflowTests

**Run status:** Failed - 1 total; 1 failed; 0 skipped.
**Log:** `C:\Users\ajaan\AppData\Local\Temp\birknext-wf-journeys-batchB\logs\tests-ToolViewsWorkflowTests.log`

**Test method(s):**
- `Frontend_Performance_and_Contract_check_views_open_by_address`

**What this journey covers:**

The tool views no other journey opens: Frontend Quality Review's page views and «Automated testplans» (?view=testplans); Performance Test Review's load-test list with a saved definition, «Real calls» and «Automated testplans»; API Quality Review → Contract checks' workspace modes (?view=contracts&mode=…) and a contract's Chains, Coverage and Lifecycle views (&cview=…). The Target Environment and the contract come from a local stand-in (ContractStandIn); no load is run and nothing external is contacted.

**Manual repeat steps:**
- [ ] FQR page views: Review is current
- [ ] FQR ?view=testplans shows Automated testplans
- [ ] PTR: save a load test definition (no run)
- [ ] PTR list shows the saved definition and both New buttons
- [ ] PTR ?view=real-calls shows the Real calls workspace
- [ ] PTR ?view=real-calls without an active Target Environment shows «No Target Environment»
- [ ] PTR ?view=testplans shows Automated testplans
- [ ] Import the stand-in's OpenAPI contract by URL

## Results notes

- Status updates as each test log is written and xUnit records final totals.
- Failure assertions and screenshot paths are available in each linked per-class log.
