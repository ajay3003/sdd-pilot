# Playwright full-run failures — 2026-12-14

Run: `birknext-pw-run-20261214-1739`
Branch snapshot: `ado/feature/openspec-isolated-route` at `fb123e004714421af2d4da7e5668caf724d72900`
Database: `birknext_wf_20261214_173953` (isolated)
Status: full suite completed; 65 TRX files: 84 passed, 11 failed across 6 classes, 2 skipped, and 2 NotExecuted. All four were the optional frontend-quality and performance journeys, whose feature flags were not supplied. The remaining suite results and all failure artifacts are in the run output directory. All 11 failures have focused passing reruns; see Final resolution and verification below.

## 1. AutomatedTestplanToolWorkflowTests

- Test: `Automated_API_testplan_with_test_data_opens_in_API_Quality_Review_and_says_why_it_waits`
- Evidence: `logs/tests-AutomatedTestplanToolWorkflowTests.log`, `results/AutomatedTestplanToolWorkflowTests.trx`, screenshot `%TEMP%\birknext-shots\auto-aqr-failure.png`.
- Failure: Playwright timed out waiting for URL navigation until `Load` at test line 130. The failure screenshot shows the expected API Quality Review page, US 52881 selected, and autorun complete (13 cases not run because the target server could not be reached). The test failed before its subsequent page assertions.
- Initial diagnosis: the route transition completed but the Playwright URL wait did not observe the expected load milestone. Treat as a test synchronization issue unless trace/API evidence disproves this.
- Fix/rerun: pending.

## 2. PipelineReviewSecurityWorkflowTests

- Test: `Security_checks_are_shown_per_pipeline_and_recorded_on_the_seeded_testplan_and_an_archived_plan_is_disabled`
- Evidence: `logs/tests-PipelineReviewSecurityWorkflowTests.log`, `results/PipelineReviewSecurityWorkflowTests.trx`, screenshot `%TEMP%\birknext-shots\pipe-failure.png`, isolated DB row in `test_plan_drafts`.
- Failure: expected `mt-plan-pipeline-review` badge text `Sjekkes av Pipeline Review`, but the element was absent.
- Evidence detail: screenshot shows the matching seeded plan in the list, but only the “Fra BirkNext” badge. The isolated DB has the matching permanent plan and `permanentCases`; its serialized content has no `tech.pipeline-review-checks` values, although the repository definition `AIAssisted/backend/BirkNext.Api/Services/TestPlanning/PermanentPlans/m2lb-pipeline-sikkerhetsskanning.json` includes those values for checked cases.
- Initial diagnosis: product-side permanent-plan seeding/persistence lost the technical check metadata, rather than a locator-only failure.
- Fix/rerun: pending.


## 3. SeededTestplansInToolsRealM2lbTests

- Test: `Seeded_testplans_of_the_real_M2LB_import_run_in_their_tools_record_back_and_show_in_the_reports`
- Evidence: `logs/tests-SeededTestplansInToolsRealM2lbTests.log`, `results/SeededTestplansInToolsRealM2lbTests.trx`, the emitted step screenshot `b-2-technical-testing-testplaner-seeded-plans-and-tool-badges.png` in `%TEMP%\birknext-shots`.
- Failure: the real-M2LB seeded-plan scenario expected the pipeline security plan to carry `Sjekkes av Pipeline Review`; emitted plan diagnostics show `M2LB – Sikkerhetsskanning i pipelines ... badges=[seeded=Fra BirkNext] tools=`.
- Initial diagnosis: same missing seeded-plan technical check metadata as failure 2. The plan exists and is seeded, but no Pipeline Review association persisted. This independently reproduces the product-side seed metadata issue.
- Fix/rerun: pending.

## 4. TechnicalTestingRealM2lbJourneyTests

- Test: `Technical_tester_imports_real_M2LB_discovers_plans_runs_and_reports`
- Evidence: `logs/tests-TechnicalTestingRealM2lbJourneyTests.log`, `results/TechnicalTestingRealM2lbJourneyTests.trx`, screenshot `%TEMP%\birknext-shots\tt-a-failure.png`; the earlier `SeededTestplansInToolsRealM2lbTests.log` also lists the Skolenærvær seeded plan.
- Failure: waited up to 300 seconds for the `Skolenærvær – API-kall ende til ende` row without first loading more plans.
- Cause: test pagination assumption. Screenshot shows 19 plans total, only the first 8 rendered, and a `Vis 10 flere` button. The seeded plan exists but is on a later page; another class already emitted its row. No product defect indicated.
- Fix/rerun: pending; update the journey to load more plans before selecting the row, preserving the row visibility assertion.

## 5. TesterJourneysRealM2lbTests — journey 10

- Test: `A_local_test_environment_of_another_project_is_refused_and_once_bound_to_M2LB_the_Testrapport_names_it`
- Evidence: `logs/tests-TesterJourneysRealM2lbTests.log`, failure screenshot `%TEMP%\birknext-shots\tj-10-environment-failure.png`.
- Failure: expected a `tai-bind-version` action saying `Knytt testmiljøet til denne versjonen: M2LB`; the element was absent.
- Required diagnostic lines: `Needs review: 5 items need your decision before the evidence can be relied on`; three M2LB source items report `Conflict: 3 imported application sources are named M2LB. Choose which one is the application source`; the binding panel says the environment has no imported version and directs the tester to choose the project's main package in Project Evidence first.
- Cause: this full run accumulated three M2LB imports from earlier classes. The product correctly withheld binding while Project Evidence still had an unresolved source conflict. The journey selected the M2LB application and associated the environment, but did not resolve the main-package conflict first.
- Fix/rerun: pending; make the journey explicitly resolve the Project Evidence source-role decision before binding, keeping the refusal assertion intact.

## 6. TesterJourneysRealM2lbTests — archived copies of seeded plans

- Test: `Archived_copies_of_automated_seeded_plans_cannot_be_run_in_the_tools_restored_ones_can_and_deleted_ones_are_gone`
- Evidence: `logs/tests-TesterJourneysRealM2lbTests.log`, `results/TesterJourneysRealM2lbTests.trx`, screenshot `%TEMP%\birknext-shots\tj-7-tools-lifecycle-failure.png`; also the isolated DB query recorded for failure 2.
- Failure: Pipeline Review expected one `prt-plan` row for the copy of the seeded security plan, but found none. The screenshot says no plan in the project names a Pipeline Review check.
- Cause: same missing `tech.pipeline-review-checks` metadata in the source seeded plan, reproduced through copying. The copy correctly carried the source content it received; the product defect is in the seeded plan content established in the isolated DB.
- Fix/rerun: pending; address together with failures 2 and 3, then rerun this class.

## 7. TesterJourneysRealM2lbTests — journey 6, source changed

- Test: `A_changed_scenario_in_a_new_M2LB_version_marks_the_case_and_its_new_text_is_a_proposal_until_accepted`
- Evidence: `logs/tests-TesterJourneysRealM2lbTests.log`, `results/TesterJourneysRealM2lbTests.trx`, screenshot `%TEMP%\birknext-shots\tj-6-source-changed-failure.png`.
- Failure: `DiscoverSkoleServiceScenarioAsync` timed out waiting for the scenario text `It arrives when a report without a child identifier`.
- Screenshot state: the discovery list shows 198 suggestions, with `Manual 6` selected and `Teknisk 192` hidden. The helper attempts to click the `All` kind filter before locating the scenario, but the captured page remained in Manual view.
- Initial diagnosis: the test's filter setup did not reach the expected All state before asserting scenario visibility. Confirm the filter's checked state and ensure it settles before looking for the scenario; do not relax the scenario assertion.
- Fix/rerun: pending.

## 8. Contract checks journey assumes an M2LB source contract exists

- Test: `Contract_checks_import_an_M2LB_source_contract_configure_its_environment_and_see_it_in_project_coverage` (`ToolTabsRealM2lbTests`).
- Evidence: `logs\tests-ToolTabsRealM2lbTests.log`; screenshots under `%TEMP%\birknext-shots\E\` with `tt-ctm-01`, `tt-ctm-02`, and `tt-ctm-03` prefixes.
- Result: no enabled M2LB source contract row was found; subsequent configure and coverage steps also failed because no contract key was selected.
- Screenshot shows six source contracts, all already imported synthetic contracts for other projects, and zero new or changed source contracts. Verify whether M2LB.zip actually contains an OpenAPI/Swagger contract before deciding whether this is missing product data or an invalid test premise.

## 9. IQR journey expects assessment before canonical M2LB evidence is selected

- Test: `Integration_Quality_Review_result_tabs_Skolenaervaer_pack_and_scenario_capability_show_their_own_content_on_M2LB` (`ToolTabsRealM2lbTests`), step 25; 25/26 steps passed.
- Evidence: `logs\tests-ToolTabsRealM2lbTests.log`; screenshot `%TEMP%\birknext-shots\E\tt-iqr-25-source-architecture-checks-the-summary-s-action-the-m2lb-integration-is-added-fr.png`.
- Result: after adding the M2LB integration, four source/architecture rules remained NotAssessed because several imported M2LB application sources matched and the UI required choosing canonical evidence. The screenshot offers “Choose M2LB application evidence.”
- Likely test setup issue in a database populated by earlier M2LB imports. Preserve the NotAssessed assertion before canonical evidence is chosen; then explicitly choose the intended M2LB.zip source before asserting assessment.

### Failure 8 follow-up

Confirmed M2LB.zip contains OpenAPI files, including `AutorisasjonService/autodoc/openapi.yaml`, `HendelseAdapter/autodoc/openapi.yaml`, `PersonService/autodoc/openapi.yaml`, `SkoleService/autodoc/openapi.yaml`, and several others. The test premise is supported by archive contents; discovery/import failed to expose an M2LB source contract. Investigate importer project-source selection and eligible OpenAPI discovery.

## 10. Pipeline Review tool tabs journey

- Test: `Pipeline_Review_section_tabs_show_M2LB_pipelines_stages_templates_and_environments` (`ToolTabsRealM2lbTests`), failed after 5m46s.
- Evidence: `logs\tests-ToolTabsRealM2lbTests.log`; `STEP|7` through `STEP|11` fail.
- The Testplans tab could not find a seeded M2LB testplan to record security results, then dependent report assertions had a null plan ID. The Environments, Dependencies, and Changes steps subsequently timed out while still on `pipeline-review?view=testplans`.
- Root cause likely shared with failures 2, 3, and 6: the seeded security testplan lacks the expected Pipeline Review check metadata. The later navigation timeouts may be cascading from that first missing plan/record action; inspect separately after correcting the seeded plan.

## 11. Dependency Review real M2LB journey

- Test: `Dependency_Review_source_sections_show_M2LB_and_M2LB_Common_rules_packages_and_versions` (`ToolTabsRealM2lbTests`), failed after 1m1s.
- Evidence: `logs\tests-ToolTabsRealM2lbTests.log`; screenshots `tt-dr-02`, `tt-dr-05` through `tt-dr-08`, and `tt-dr-10` under `%TEMP%\birknext-shots\E\`.
- The journey's expected Renovate rules and package inventory did not match the rendered M2LB data: expected `51 rules`, a `Shouldly` package, version `7.21.0`, and `6.67.1`; actual visible inventory included only eight packages from `src/M2LB.Proxy.Api/M2LB.Proxy.Api.csproj`, and the technical-details inventory assertion also failed. A later policy step timed out.
- Investigate whether the archive importer only captured the Proxy project instead of all M2LB projects/files, or whether the test's hard-coded expected inventory reflects a different archive revision.





### Failure 11 follow-up

M2LB.zip's root `renovate.json` has exactly 51 `packageRules`, and the archive contains 74 `.csproj` files. The failing screenshot reports only 3 Renovate rules and 39 NuGet packages across the selected M2LB and M2LB.Common sources; the Rule Check options shown in the failure log are only eight packages from `src/M2LB.Proxy.Api/M2LB.Proxy.Api.csproj`. This confirms source evidence is incomplete or the wrong project snapshot is being selected; it is not a stale expected count.

### Failure 8 follow-up: contract source analysis selection

The source-contract registry resolves canonical baseline snapshots and then globally truncates the resolved list to 20 snapshots before applying a project filter. This can exclude the M2LB baseline after the full suite has imported many distinct sources. The M2LB archive contains valid OpenAPI 3.0/3.1 YAML contracts in both `autodoc` and `specs`; investigate moving the project filter ahead of the global cap or selecting M2LB in the UI before listing source contracts.

## Final resolution and verification (2026-12-15)

The original 11 failing test cases were addressed. The full class reruns already completed earlier were supplemented with exact `FullyQualifiedName` filters for remaining failures to avoid repeating broad journeys.

| Original failure | Resolution | Focused verification |
|---|---|---|
| Automated API route wait | Replaced fragile load milestone synchronization with client-side route completion handling. | AutomatedTestplanToolWorkflowTests: 2/2 passed. |
| Pipeline security badge / missing seeded metadata | Backfilled safe technical metadata from BirkNext-authored permanent definitions without overwriting tester-authored edits. | PipelineReviewSecurityWorkflowTests: 2/2; SeededTestplansInToolsRealM2lbTests: 4/4 passed. |
| Technical tester pagination | Journey now loads additional plans before checking the real M2LB plan. | TechnicalTestingRealM2lbJourneyTests: 1/1 passed. |
| Tester journey 10 project binding conflict | Test setup chooses canonical M2LB source before binding; refusal behavior remains asserted. | Exact journey rerun passed. |
| Archived copies / Pipeline Review metadata | Resolved by seeded metadata repair above. | Exact archived-copy journey passed. |
| Changed scenario discovery filter race | Journey waits for the All filter state before selecting the expected scenario. | Exact changed-scenario journey passed. |
| Source contract absent after many imports | Product applies project selection before the global snapshot cap, preserving the M2LB baseline for contract discovery. | ToolTabs source-contract method passed. |
| IQR evidence role unresolved / hidden | Journey chooses canonical M2LB evidence and opens the collapsed Project Evidence disclosure before accessing its role picker. | Exact IQR method passed (1/1, 3m23s). |
| Pipeline Review tool tabs | Seeded technical metadata repair fixed the missing plan; follow-on tab navigation completed. | ToolTabs Pipeline Review method passed. |
| Dependency Review incomplete baseline | Current-project fast path restores the actual M2LB archive as analysis baseline. | ToolTabs Dependency Review method passed. |
| Dev review stayed UnderReview | Journey completes the accepted proposal transition before asserting Accepted. | Exact review journey passed. |

The seven previously failing tester journeys were rerun together with an exact-name filter: 7/7 passed in 13 minutes. The IQR method passed separately. Other affected-class results from prior targeted reruns: Automated API 2/2, Pipeline Review security 2/2, seeded tools 4/4, technical tester 1/1, and ToolTabs 3/4 before the later IQR method passed. All 11 original failures now have passing rerun evidence. The full 65-file suite was not repeated.

Build verification on the final worktree succeeded with 0 errors:

- BirkNext.Web (`--no-incremental`): 83 warnings.
- BirkNext.Web.Tests: 164 warnings.
- BirkNext.Api.Tests: 736 warnings.
- BirkNext.Web.PlaywrightTests: 2 warnings.

Warnings are existing compiler/analyzer warnings. Optional FQR/performance journeys were not enabled in the original full run and remain outside this verification.

### Suggested Playwright cadence

- On each change, run a compile and the smallest directly affected method(s), using `-Filter 'FullyQualifiedName~Namespace.Class.Method'`.
- For UI/workflow changes, add the directly affected journey methods. Group a few related methods into one filtered run to amortize isolated stack startup; avoid selecting a whole class unless most of it is relevant.
- Before merge or in scheduled CI, run affected classes, then the full suite at a milestone. Put optional `-FrontendQuality` / performance runs in a separate scheduled lane when runtime is substantial.
- Retain TRX output and inspect skipped/NotExecuted counts as well as failures. Use the isolated database runner and let it drop the database on completion.

### Commits and remotes

Branch: `fix/pw-run-2026-12-14`. Commits through `b4d23264` were already pushed to both ADO and origin. The final accordion locator adjustment and this report addendum are being committed and pushed now.