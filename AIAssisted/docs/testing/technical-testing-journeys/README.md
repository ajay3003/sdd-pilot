# Technical Testing — browser journeys

2026-12-11, updated 2026-12-12 (final hardening — see [TEST-REPORT.md](TEST-REPORT.md)). Every page in the **Technical Testing** workspace sidebar, the journey (Playwright workflow test) that covers it, and where the
detailed step-by-step results of the latest run are.

- Tests: `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/*.cs`
- Run: `scripts/run-workflow-tests.ps1` — publishes this working tree to an isolated folder, a throwaway database, free ports (never
  5000/5173), one test process per class. Real data: `-M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip`;
  `-Performance` (k6 in Podman) and `-FrontendQuality` (ZAP + node stand-in in Podman) enable those journeys. The runner prints its run order;
  RealM2lbManualTestingTests runs only without `-Classes` or when named. Real-M2LB journeys share `Fixtures/RealM2lbImport.cs` (import through
  Project Sources, then make the import named M2LB current).
- Detailed reports per part (each step: URL, what is asserted, what was observed, screenshot, outcome):
  - [A — Import → Finn og forstå → Planlegg og klargjør → Kjør → Testrapport (real M2LB)](A-import-to-run.md)
  - [B — Seeded testplans run in each tool, results recorded back, reports (real M2LB)](B-seeded-testplans-in-tools.md)
  - [C — Tool and common pages, every view (IQR, Dependency Review, Pipeline Review, Logging, All Modules, System Settings)](C-tool-pages-all-views.md)
  - [D — Re-run of the existing Technical Testing journeys](D-existing-journeys-rerun.md)
  - [E — Remaining views: Technical Testing extra views and redirects, FQR/PTR/Contract-check views, every System Settings section](E-remaining-views.md)
  - [Summary test report](TEST-REPORT.md)

## Sidebar → journeys

| Sidebar | Page / views | Journey class(es) |
|---|---|---|
| Technical Testing → Teknisk testoversikt | `/technical-testing` (incl. «Brukerhistorier») | TechnicalTestingWorkflowTests, TechnicalTestingRealM2lbJourneyTests, StoryStatusRealM2lbTests |
| Technical Testing → Finn og forstå | `/technical-testing/discover` (areas frontend / api / integration / performance, `?area=`) | TechnicalTestingWorkflowTests, TechnicalTestingRealM2lbJourneyTests, IntegrationTestingWorkflowTests |
| Technical Testing → Planlegg og klargjør | `/technical-testing/plan` (`?area=`; old `/technical-testing/configure` redirects) | TechnicalTestingWorkflowTests, TechnicalTestingRealM2lbJourneyTests |
| Technical Testing → Testplaner | `/technical-testing/plans` (plan tabs, run per case, rounds, Testrapport, tool badges) | TechnicalTestingRealM2lbJourneyTests, SeededTestplansInToolsRealM2lbTests, CoreTesterJourneyWorkflowTests, ApiReviewCheckedWorkflowTests, PerformanceTestplansWorkflowTests, PipelineReviewSecurityWorkflowTests, AutomatedTestplanToolWorkflowTests |
| Verktøy → API Quality Review | `/api-quality-review` (review, `?view=contracts`, real calls, automated testplans, `?view=api-review`, `?view=testplaner`, «Kjør som» Kode 6/7; old `/contract-testing` and `/security-classification-review` redirect) | ApiQualityReviewWorkflowTests, ContractTestingWorkflowTests, AqrRealCallsWorkflowTests, AqrUs52881RunWorkflowTests, ApiReviewCheckedWorkflowTests, Kode67InApiQualityReviewWorkflowTests, SeededTestplansInToolsRealM2lbTests |
| Verktøy → Integration Quality Review | `/integration-quality-review` tabs Review · Setup & evidence · Skolenærvær | IntegrationQualityReviewRealM2lbTests, IntegrationQualityReviewRecordRealM2lbTests (real period lock against a local stand-in, recorded once, dry run never), SkolenaervaerQuickRunWorkflowTests, SkolenaervaerChainWorkflowTests, IntegrationCatalogSeedWorkflowTests |
| Verktøy → Frontend Quality Review | `/frontend-quality-review` | FrontendQualityReviewWorkflowTests (needs `-FrontendQuality`) |
| Verktøy → Performance Test Review | `/performance-test-review` (load-test list, `?definition=`, new, Real calls, testplans) | PerformanceTestReviewWorkflowTests, PerformanceTestplansWorkflowTests (needs `-Performance`) |
| Verktøy → Pipeline Review | `/pipeline-review` Review (overview, flow, findings, tests, security, environments, dependencies, changes) · `?view=testplans` | DependencyAndPipelineReviewRealM2lbTests, PipelineReviewSecurityWorkflowTests |
| Verktøy → Dependency Review | `/dependency-review` (every section, `?section=automation`) | DependencyAndPipelineReviewRealM2lbTests, AutomatedTestplanToolWorkflowTests |
| Felles → All Modules | `/all-modules` | NavigationWorkflowTests, LoggingAndCommonPagesWorkflowTests |
| Felles → System Settings | `/admin/system-settings` | LoggingAndCommonPagesWorkflowTests (and the System Settings journeys) |
| System Settings → Logging · Diagnostics → Live log · unattended login «Last run» | `/admin/system-settings?section=logging` · `?section=live-log` · `?section=target-environments&tab=auth&focus=unattended-trace` (old `/logging?view=` and `…section=logging&tab=live\|trace` redirect) | LoggingAndCommonPagesWorkflowTests, SystemSettingsSectionsWorkflowTests |
| (extra views) | TT plans tabs utviklertester / kildesjekk-graphql / archived / transfer, developer-review, `?work=`, `?area=e2e`, `/technical-testing/assess` and `/verify` redirects; FQR `?view=testplans`; PTR list, `?view=real-calls`, `?view=testplans`; Contract checks modes and sub-views; every System Settings section and Target Environments tab | TechnicalTestingViewsWorkflowTests, ToolViewsWorkflowTests, SystemSettingsSectionsWorkflowTests |
| (prerequisite) Test Data | `/test-data` | TestDataWorkflowTests |

## «Slik tester du» (User Guide) ↔ journey tests (2026-12-12)

Every journey card in the User Guide's «Slik tester du» articles (`Components/Guide/GuideHowTo.razor`) is listed here with the Playwright
journey that runs it. **Real data** = the real M2LB packages from `AIAssisted/testdata` and the seeded Test Data rows (Anand children, US 52881/51990
rows); calls that would reach M2LB QA or TT02 go to deterministic stand-ins (no protected environment without approval).

| Guide card | Covered by | Real data? |
|---|---|---|
| mt-import, tt-import | RealM2lbProjectSourcesTests, `RealM2lbImport` fixture (A, B, IQR, Pipeline/Dependency) | Yes (M2LB.zip + components) |
| mt-find | RealM2lbManualTestingTests steps 2–5 | Yes |
| mt-plan, mt-write, mt-approve | RealM2lbManualTestingTests 6–7; CoreTesterJourney (MT) | Yes / synthetic |
| mt-environment | CoreTesterJourney (bind environment); SystemSettingsSections; TesterJourneysRealM2lb `A_local_test_environment_of_another_project_is_refused_and_once_bound_to_M2LB_the_Testrapport_names_it` — **passes**: a local environment (Custom on localhost; the Local type cannot be enabled in the UI) tied to another project gives «Testmiljøet hører til et annet prosjekt» and «Velg eller knytt testmiljø», which opens the Project tab; after M2LB is chosen and «Knytt testmiljøet til denne versjonen» is used the notice is gone; a Bestått result on an own Kode 6/7 copy puts «Testmiljø knyttet til prosjektet: PW Lokal …» in the Testrapport. Never QA/TT02 | Yes (real M2LB import; local environment) |
| mt-run, mt-report | CoreTesterJourney (pass, Testrapport, JSON) | Synthetic |
| mt-retest | TechnicalTestingRealM2lbJourney (rounds); TesterJourneysRealM2lb `Own_Kode67_copy_is_run_Bestatt_and_Feilet_…` — **passes** after the D1 fix (failed before only on the lost «… er opprettet» confirmation); Bestått/Feilet, new round «Ikke kjørt», round 1 readable and Testrapport all pass | Yes (technical plan; seeded Kode 6/7 copy) |
| mt-export | RealM2lbManualTestingTests 8–9 (XLSX, `M2LB\Manuell test`); AzureDevOpsTransfer | Yes |
| mt-share | TesterJourneysRealM2lb `Del_testplan_another_tester_imports_a_read_only_Delt_av_copy_…` — **passes** after the D1/D2 fix (failed before only on lost confirmations): share file in a temp folder, «Delt av PW Annen Tester» read-only copy, «Kopier testplan» editable, «Slutt å dele» removes the file all pass. The other tester is simulated by a re-keyed copy of the shared file (one installation sees its own file as «Din egen») | Yes (seeded Kode 6/7 copy) |
| mt-tidy | TesterJourneysRealM2lb `Seeded_Kode67_plan_is_copied_exported_as_JSON_imported_…_archived_and_restored` — **passes** after the D1/D2 fix (failed before only on lost confirmations); copy, JSON export (case title + Anand reference), import as own plan, archive, Gjenopprett pass. `A_case_of_the_own_Kode67_copy_moves_to_the_technical_twin_…` — **passes** after the D1 fix (failed before only on D1); asks first, «Fjernet», twin in Technical Testing with the case pass | Yes |
| mt-changes | TesterJourneysRealM2lb `A_changed_scenario_in_a_new_M2LB_version_…` (changed copy of the real M2LB.zip, SkoleService scenario 7) — **passes** after the D3 fix (failed before on D3); chip, Kildeendringer old/new text, nothing changed until accepted, accepted text pass. The UI says «Kildegrunnlaget er endret», not «Kilden er endret» as the guide does; the new version must be read in Finn og forstå before Kildeendringer shows it (the chip says so) | Yes |
| tt-overview, tt-find, tt-plan, tt-plans, tt-results | TechnicalTestingRealM2lbJourney (A) | Yes |
| mt-stories, mt-after-import, tt-stories, tt-after-import | StoryStatusRealM2lbTests `After_the_next_M2LB_import_both_boards_show_completed_and_new_stories_…` (2026-12-12): v1 then v2 of the small M2LB cut (`testdata/journeys/story-status/build-storystatus-zips.ps1`) through Project Sources; on Manual Testing's board (Frontend 009) and Technical Testing's board (Proxy 001, Teknisk by rule) the banner, «Fullført nå»/«Ny» rows, «Bare endret siden forrige import», «Test nå» → Finn og forstå → «Klargjør AC», Bestått + Feilet on two cases of one story → red row, a row opening its cases, and the System Settings switch hiding/showing the section across a reload. Run with `-M2lbArchive AIAssisted\testdata\story-status\M2LB-storystatus-v1.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip -Classes StoryStatusRealM2lbTests` | Yes (cut of the real M2LB.zip) |
| tt-environment, tt-signin | AqrUs52881Run (fingerprint, held without sign-in); Kode67StandIn steps 15–16 (2026-12-13, F1 in TEST-REPORT): the top banner says «Attended» only when the server's binding for the active Target Environment is Bound, and «Attended · sign in again» after the environment changed — **passes** (database birknext_wf_20261213_111112) | Yes (US 52881 rows) |
| tt-aqr | AqrUs52881Run (13 sent), ApiReviewChecked, Kode67InApiQualityReview, SeededTestplansInTools (B) | Yes |
| tt-aqr: Edit and resend | AqrRealCalls `Edit_and_resend_…`; TesterJourneysRealM2lb `Edit_and_resend_of_a_GraphQL_barn_call_from_B022_0059_to_B022_0108_…` — **passes** (stand-in answers like the hidden child, difference shown, «edited copy» saved) | Yes (seeded Anand rows; stand-in instead of M2LB QA) |
| tt-iqr | IntegrationQualityReviewRealM2lb, …RecordRealM2lb | Yes |
| tt-iqr: Skolenærvær › Verifisering › Runtime Message Verification | IqrLocalVerificationTests `Runtime_message_verification_reads_the_local_stand_in_labels_it_and_stores_delivered_and_rejected_verdicts` (2026-12-12) — **passes** (6 min 36 s, database birknext_wf_20261212_231518): the M2LB DEV integration template is applied; before setup the MM and Skoletjenesten providers say no integration names them; the M2LB DEV Service Bus gets a (synthetic) Log Analytics workspace id under «Configure Azure runtime access» and the MU → MM and Skolenærværsrapport integrations are added on it; the providers turn Ready and say «local stand-in … not Azure telemetry»; message `…8d01` gives MM delivered, Skoletjenesten 200 Mottatt and receipt sent Passed, acceptance Not evaluated; `…8d02` gives Failed with «Avvist (UGYLDIG_TIMEVERDI)», and Passed when a Skoletjenesten rejection is expected; after a reload the three verdicts are in «Earlier verifications». **Local stand-in, not M2LB QA or Azure:** the isolated API (Local Tester Mode + `BirkNext__LocalMessageTelemetryFile`, set by the runner for this class only) reads synthetic events from `testdata/journeys/iqr-message-verification/message-telemetry.json`. It does **not** prove that MM or Skoletjenesten write these events, that the Log Analytics queries, field names or the backend identity's access work, or anything about a real message — only QA with approved telemetry access can | Real M2LB import; synthetic telemetry (local stand-in) |
| tt-iqr: «Prepare test» from a finding | IqrLocalVerificationTests `A_contract_fault_gives_an_IQR_finding_that_is_prepared_into_a_technical_testplan_whose_case_links_back_to_that_run` (2026-12-12) — **passes** (2 min 12 s, same database): in Target Environment › Integrations a tester adds an Event Hub integration (no platform, so no probe) and uploads a producer schema and a consumer schema that requires `Fodselsnummer`, which the producer does not define; the IQR review of that integration gives a `contract-incompatible` finding; «Prepare test» puts «Verify: …» into a new technical testplan; the case opens in Technical Testing with «Integration Review» as origin, and «Åpne funnet» goes back to exactly that run, where the finding shows it is prepared and links to the same case. **Synthetic contracts** (`testdata/journeys/iqr-prepare-test/`), not M2LB QA: it does not show that a real M2LB integration has such a fault (the real M2LB run gives 0 findings) | Real M2LB import; synthetic contract fault |
| tt-ptr | PerformanceTestReview (baseline → potential regression), PerformanceTestplans | Stand-in target; seeded Ytelsestest plan |
| tt-fqr | FrontendQualityReview, B | Stand-in site |
| tt-pipeline | PipelineReviewSecurity, DependencyAndPipelineReviewRealM2lb | Yes (M2LB YAML) |
| tt-dependency | DependencyAndPipelineReviewRealM2lb, AutomatedTestplanTool | Yes |
| tt-pipeline, tt-dependency: accept / dismiss findings | FindingDecisionsRealM2lbTests `Dismiss_reload_review_again_and_undo_a_finding_on_Dependency_Review_and_Pipeline_Review_of_M2LB` (2026-12-12) — **passes** (5 m 18 s, local isolated stack, fresh DB, no QA): Dependency Review dismisses «M2LB\|rule-scope-inconsistent\|#50» as «Not relevant» (need review 3 → 2, «1 dismissed»), Pipeline Review dismisses a TestGatingGap finding as «Accepted risk» (findings 85 → 84, overview metric too); under «Dismissed» with reason, comment and who; still dismissed after reload and after «Review again» (unchanged); «Undo» opens it again. «Changed since it was dismissed …» (changed content) is covered by FindingDecisionStoreTests and the Dependency/Pipeline Review bUnit decision tests, not by a second import. Run with `-M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip -Classes FindingDecisionsRealM2lbTests` | Yes (M2LB.zip + M2LB.Common.zip) |
| tt-developer | TechnicalTestingViews; TesterJourneysRealM2lb `Utviklertestgjennomgang_of_a_real_M2LB_module_keeps_Godta_forslaget_…` — **passes**: review of SkoleService lists 80 groups of real M2LB test files (paths checked against the ZIP entries); «Godta forslaget», «Foreslå teknisk test» (draft case in a technical testplan) and «Trenger avklaring» (reason required) are kept after reload («3 av N vurdert»); the draft is opened, filled in, sent to review and approved («Godkjent for kjøring») and shows in Testgjennomføring | Yes (M2LB.zip) |
| tt-export | RealM2lbManualTestingTests 9, CoreTesterJourney JSON | Yes |
| tt-trouble | AqrUs52881Run (held / unreachable as «Ikke kjørt») | Yes |
| tp-kinds, tp-seeded | SeededTestplansInTools (B), Seeding | Yes |
| tp-kinds: archive / restore / delete → Verktøy | TesterJourneysRealM2lb `Archived_copies_of_automated_seeded_plans_cannot_be_run_in_the_tools_restored_ones_can_and_deleted_ones_are_gone` — **passes after the D4/D5 fixes (rerun 2026-12-12 15:28)**; before them it failed only on D4, every other step passed: copies of US 52881 and «Sikkerhetsskanning i pipelines» are listed on API Quality Review / UI Test Automation and Pipeline Review / UI Test Automation; once archived, AQR, PTR, FQR and Pipeline Review show «Archived» with «Archived in Testplaner. Restore it there to run it.» and cannot select it (UI Test Automation drops an archived plan with no chosen items — finding); after «Gjenopprett» they can be selected again, Pipeline «Record in testplans» writes 10 results and Testgjennomføring of the restored copy shows «3 bestått · 2 feilet»; after «Slett …» no tool lists the copies and none shows an error. D4: `/api-quality-review?view=testplaner&plan=<deleted id>` silently ticks every other plan («8 of 8 selected»). `A_deleted_seeded_Renovate_plan_leaves_Dependency_Review_and_Hent_pa_nytt_fra_BirkNext_brings_it_back_fresh` — **fails only on defect D5**: deleting the seeded Renovate plan removes its cases (R52-01/03/05/07) from Dependency Review → Automation without an error, «Hent på nytt fra BirkNext» brings it back with a new id, the same 7 cases and no old results, and Dependency Review lists R52 again. D5: an archived plan's cases simply vanish from Dependency Review with no archived mark or reason | Yes (seeded automated plans) |
| tp-testdata | TestData `Kode67_link_edit_delete_and_restore…` | Yes (Kode 6/7 rows) |
| tp-automated, tp-always | B, AqrUs52881Run, IQR record, Pipeline, PerformanceTestplans | Yes |

**Result 2026-12-12** (`TesterJourneysRealM2lbTests`, fresh DB `birknext_wf_20261212_085854`, 18 min): 1 passed, 5 failed — every failure is a
product defect the journeys record and continue past, not a test step:

**Fixed 2026-12-12 (P11–P13 in TEST-REPORT):** D1/D2 — Testplaner and «Importer testplan» reload quietly after an action, so the confirmation stays; D3 — the planned item follows its case to the scenario's new id. Rerun with the real M2LB.zip + M2LB.Common.zip: **6/6 passed** (database birknext_wf_20261212_095425).

**Rerun after the fixes, 2026-12-12 15:28** (runner run database birknext_wf_20261212_152826, 33 min 39 s): **10 of 10 passed**. D4 fixed: a link with `?plan=` to a deleted or archived testplan shows `atp-linked-missing` («… no longer exists … Nothing was run automatically.») and never autoruns (`ApiTestPlansPresentation.LinkedPlanProblem`, bUnit `A_link_with_autorun_to_a_deleted_testplan_says_it_is_gone_and_runs_nothing`). D5 fixed: Dependency Review → Automation names an archived Renovate testplan (`dr-automation-archived`; `RenovateRuleCheck.Build(..., archived)`, xUnit `An_archived_Renovate_plan_about_this_repository_is_named_as_archived_instead_of_its_cases_disappearing`). D6 (by design, explained): contracts imported by file or URL belong to no project; Contract checks → Configure environment now says so (`ct-configure-unscoped`).

**Result 2026-12-12, 10 journeys** (`TesterJourneysRealM2lbTests`, real M2LB.zip + M2LB.Common.zip, database birknext_wf_20261212_124014, 39 min): **8 passed, 2 failed**.
Both failures are product defects that the journeys record; no test step failed. D4: an AQR link to a deleted plan selects every plan
(`ApiTestPlansPresentation.cs` selection when `?plan=` is unknown, `ApiTestPlansPanel.razor`). D5: Dependency Review → Automation drops an archived
plan with no mark (`TestPlanSuggestionService` workspace drafts hold active plans only; `DependencyReview.razor` LoadRuleCheckAsync). Seen once
(database birknext_wf_20261212_121940), not repeated: a page load of `/dependency-review?section=automation` showed «Choose a project in Manual Testing …» while M2LB was
selected (LoadRuleCheckAsync catches InvalidOperationException from a projection that is not ready).

D1 Testplaner confirmations («… er opprettet», «… er arkivert», «… er gjenopprettet», «… deles nå», «… er fjernet fra delingsmappen») are never
shown — `ManualTesting.razor` passes `Changed="LoadAsync"` to SavedPlans, LoadAsync swaps the page for the spinner and the remounted SavedPlans
loses its message. D2 the same for Importer testplan (`Imported="LoadAsync"`, «… er importert …» lost). D3 after «Oppdater planen fra gjeldende
kilde» the case follows the new scenario id but the plan's planned-scenario entry keeps the old id
(`TestPlanSuggestionService.Sources.cs` refresh rewrites `Source.ScenarioId`, not `PlannedScenarios`), so the plan shows «2 scenarioer» and the
updated scenario again as «Planlagt – ikke klargjort».

## Kode 6/7 testplan RUN against a local PersonService stand-in (2026-12-13)

`Kode67StandInTests` (class `Tests/Workflows/Kode67StandInTests.cs`, stand-in `Fixtures/PersonServiceStandIn.cs`). **The calls go to a local
stand-in of M2LB PersonService/Autorisasjon/Skole on this machine, NOT to M2LB QA or TT02.** The stand-in is reached like the other AQR
stand-ins (host `aqr-standin.birknext.test`, trusted test certificate, the isolated API's `LocalHttpsProxy:UpstreamProxy`); it answers
searchBarn, getBarn, getAuditLog, getGradertBarntilgang (PersonService GraphQL), `GET /api/autorisasjon/v1/users/{id}/barn` and Skole
reportMonth with the four seeded test children of Test Data «kode67-barn», and enforces graded access from the caller's test-made JWT (oid =
brukerId of Test Data «kode67-saksbehandlere»): Kode 6/7 only with ViewGradertBarn, hidden children left out of results AND totalCount and
answered like an id that does not exist, audit log only with ViewAuditLog, queries/GET only (a mutation is refused).

Journey: import → Test Data → Target Environment (Test, sign-in required, Local HTTPS proxy, real values) → caseworker A signs in in the
dedicated browser (Sign-in per API shows /api/person, /api/autorisasjon, /api/skole signed in) → AQR › Automated testplans, only the Kode 6/7
plan → Run all as A (K67-API-01, -03 pass) → tilgangsforvalter C (K67-API-06) → caseworker B (K67-API-02, -04, -05, -09, -10) → every case's
checks, sign-in and «as» person shown, «Last run: 8 passed» with no problem lines, K67-API-07/-08 (mutations) never sent → all 8 recorded on the
testplan as Passed by «API Quality Review» → Testgjennomføring and Testrapport → deliberate fault (stand-in leaks the Kode 6 child to B):
K67-API-02 FAILS naming B022-0108, recorded Failed, Testrapport shows it → A signs in again and runs again (passes).

**Result 2026-12-13 00:35** (fresh publish, database birknext_wf_20261213_002528, OutDir `%TEMP%\birknext-wf-kode67`): **passed**, 14/14 steps,
1 min 9 s. In 2 of 10 runs that evening (both right after a fresh publish) the FIRST «Run all» as caseworker A refused both A cases («Kjør som …
the sign-in is another person, so nothing was sent»; fail-safe, nothing reached the stand-in) while later runs as A in the same session passed.
The test logs run-as-status, the page/proxy fingerprint and the sign-in areas around every Run all.

**Root cause (fixed 2026-12-13): a race in the proxy's credential store, not the identity check.** The stand-in page — like M2LB — calls its
three APIs in parallel with one token, so the Local HTTPS proxy stores the sign-in three times within a millisecond
(`TransientAuthenticatedApiContextStore.Store`). Store published the environment's entry and only then copied its secret for the API area
(`(byte[])bytes.Clone()` after `_entries.AddOrUpdate`); a parallel Store that replaced the entry in between wiped (zeroed) that array, so the
API area kept a «token» of zero bytes. Run-as status still said «signed in as A» (it accepts any area's token, and the other areas held A's),
and Sign-in per API listed all three areas with A's sign-in time, but a run on /api/person sent the zeroed value, which `BearerTokenInspector.IsFor`
rightly says is nobody → WrongIdentity at `ApiCaseDirectRunService.cs:197`. Both A cases are /api/person, so both were refused; the next sign-in
re-stored the area, so later runs passed. Timing-dependent (a slow, freshly started machine widens the window). Fix: the area's own copy is
made before either entry is published, and a secret wiped while being read is never returned (the current entry is read again). Fail-closed is
unchanged: a sign-in as another person is still refused (`ApiCaseRunAsTests.A_sign_in_as_another_person_is_refused_before_anything_is_sent`).
Reproduced deterministically before the fix (the first Store gets a long request path so the parallel Store lands in the window):
`TransientAuthenticatedApiContextStoreTests.A_parallel_sign_in_with_the_same_token_never_leaves_an_API_area_with_a_wiped_token` (the area held
`\0\0\0…`) and `ApiCaseRunAsTests.A_run_after_parallel_sign_ins_of_the_person_is_sent_as_that_person` (refused as «another person»); both pass after.
After the fix (OutDir `%TEMP%\birknext-wf-k67flake`, 2026-12-13): 2 fresh publishes (02:39, 03:01) and 3 -NoPublish runs (02:52, 02:54, 03:00)
all **passed**, 14/14 steps each, 1 min 10 s – 1 min 40 s.

What it proves: BirkNext sends each case as its «Kjør som» person with that person's own sign-in through the proxy, judges the answers with the
case's checks (including «same answer as a child that does not exist»), fails a case with a clear reason when the API leaks a graded child,
never sends writes, and records Passed/Failed on the testplan attributed to API Quality Review. What it does NOT prove: that M2LB QA enforces
the Kode 6/7 rules, that the real QA users (Ajay/Ernesta) hold the roles the seed says, the real Entra ID sign-in, or the real audit log — only
a run against M2LB QA shows those.
