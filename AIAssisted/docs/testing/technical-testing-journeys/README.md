# Technical Testing — browser journeys

2026-12-11. Every page in the **Technical Testing** workspace sidebar, the journey (Playwright workflow test) that covers it, and where the
detailed step-by-step results of the latest run are.

- Tests: `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/*.cs`
- Run: `scripts/run-workflow-tests.ps1` — publishes this working tree to an isolated folder, a throwaway database, free ports (never
  5000/5173), one test process per class. Real data: `-M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip`;
  `-Performance` (k6 in Podman) and `-FrontendQuality` (ZAP + node stand-in in Podman) enable those journeys.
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
| Verktøy → Integration Quality Review | `/integration-quality-review` tabs Review · Setup & evidence · Skolenærvær | IntegrationQualityReviewRealM2lbTests, SkolenaervaerQuickRunWorkflowTests, SkolenaervaerChainWorkflowTests, IntegrationCatalogSeedWorkflowTests |
| Verktøy → Frontend Quality Review | `/frontend-quality-review` | FrontendQualityReviewWorkflowTests (needs `-FrontendQuality`) |
| Verktøy → Performance Test Review | `/performance-test-review` (load-test list, `?definition=`, new, Real calls, testplans) | PerformanceTestReviewWorkflowTests, PerformanceTestplansWorkflowTests (needs `-Performance`) |
| Verktøy → Pipeline Review | `/pipeline-review` Review (overview, flow, findings, tests, security, environments, dependencies, changes) · `?view=testplans` | DependencyAndPipelineReviewRealM2lbTests, PipelineReviewSecurityWorkflowTests |
| Verktøy → Dependency Review | `/dependency-review` (every section, `?section=automation`) | DependencyAndPipelineReviewRealM2lbTests, AutomatedTestplanToolWorkflowTests |
| Felles → All Modules | `/all-modules` | NavigationWorkflowTests, LoggingAndCommonPagesWorkflowTests |
| Felles → System Settings | `/admin/system-settings` | LoggingAndCommonPagesWorkflowTests (and the System Settings journeys) |
| Felles → Logging | `/logging` (`?view=levels`, `live`, `trace`) | LoggingAndCommonPagesWorkflowTests |
| (extra views) | TT plans tabs utviklertester / kildesjekk-graphql / archived / transfer, developer-review, `?work=`, `?area=e2e`, `/technical-testing/assess` and `/verify` redirects; FQR `?view=testplans`; PTR list, `?view=real-calls`, `?view=testplans`; Contract checks modes and sub-views; every System Settings section and Target Environments tab | TechnicalTestingViewsWorkflowTests, ToolViewsWorkflowTests, SystemSettingsSectionsWorkflowTests |
| (prerequisite) Test Data | `/test-data` | TestDataWorkflowTests |
