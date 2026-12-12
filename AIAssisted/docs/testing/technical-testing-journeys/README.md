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
| Technical Testing → Teknisk testoversikt | `/technical-testing` | TechnicalTestingWorkflowTests, TechnicalTestingRealM2lbJourneyTests |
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
| Felles → Logging | `/logging` (`?view=levels`, `live`, `trace`) | LoggingAndCommonPagesWorkflowTests |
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
| mt-environment | CoreTesterJourney (bind environment); SystemSettingsSections | Synthetic |
| mt-run, mt-report | CoreTesterJourney (pass, Testrapport, JSON) | Synthetic |
| mt-retest | TechnicalTestingRealM2lbJourney (rounds) | Yes (technical plan) |
| mt-export | RealM2lbManualTestingTests 8–9 (XLSX, `M2LB\Manuell test`); AzureDevOpsTransfer | Yes |
| mt-share, mt-tidy, mt-changes | **Gap** — share/import a copy, archive/restore, move case MT→TT with confirmation, «Kilden er endret» after a new version | — |
| tt-overview, tt-find, tt-plan, tt-plans, tt-results | TechnicalTestingRealM2lbJourney (A) | Yes |
| tt-environment, tt-signin | AqrUs52881Run (fingerprint, held without sign-in) | Yes (US 52881 rows) |
| tt-aqr | AqrUs52881Run (13 sent), ApiReviewChecked, Kode67InApiQualityReview, SeededTestplansInTools (B) | Yes |
| tt-aqr: Edit and resend | AqrRealCalls `Edit_and_resend_…` | **Synthetic call** — gap: resend with the real Anand BirkIds (B022-0059 → B022-0108) |
| tt-iqr | IntegrationQualityReviewRealM2lb, …RecordRealM2lb | Yes |
| tt-ptr | PerformanceTestReview (baseline → potential regression), PerformanceTestplans | Stand-in target; seeded Ytelsestest plan |
| tt-fqr | FrontendQualityReview, B | Stand-in site |
| tt-pipeline | PipelineReviewSecurity, DependencyAndPipelineReviewRealM2lb | Yes (M2LB YAML) |
| tt-dependency | DependencyAndPipelineReviewRealM2lb, AutomatedTestplanTool | Yes |
| tt-developer | TechnicalTestingViews | Synthetic |
| tt-export | RealM2lbManualTestingTests 9, CoreTesterJourney JSON | Yes |
| tt-trouble | AqrUs52881Run (held / unreachable as «Ikke kjørt») | Yes |
| tp-kinds, tp-seeded | SeededTestplansInTools (B), Seeding | Yes |
| tp-testdata | TestData `Kode67_link_edit_delete_and_restore…` | Yes (Kode 6/7 rows) |
| tp-automated, tp-always | B, AqrUs52881Run, IQR record, Pipeline, PerformanceTestplans | Yes |

**Gaps to close next** (one new class with the real M2LB import): share and import a copy («Delt av»), archive and restore, move a case to the
technical twin (asks first), a new test round in Manual Testing, «Kilden er endret» after importing a changed version, and Edit and resend with the
real Anand BirkIds against the stand-in.
