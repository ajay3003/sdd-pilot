# ReadinessPage inventory (2026-12-15)

Every page and tab of BirkNext.Web, classified for the page templates of `AIAssisted/docs/ui-rules.md` (rule 0). A page or tab whose main action
(Run, Generate, Push, Approve, Import, Export, Check, Transfer) needs prerequisites renders through the kit **ReadinessPage** (review pages through
**ReviewPage**, which composes it). Everything else is «not needed» or «other» with the reason, so nothing is skipped silently.

The guard `UiRulesGuardTests` reads the tables below:
- every routable page in `BirkNext.Web/Pages` (not redirect-only) has at least one row, so a **new page must be classified here first**;
- a row marked `needed` whose Source file does not render `<ReadinessPage` (or `<ReviewPage`) is on the G6c baseline, as is every file that renders
  a kit ReadinessCard/ReadinessPill outside the template; the baseline may only shrink, and G6d (skipped until the queue completes) says it is empty;
- Source is the file that hosts the page (a tab's row names the page that hosts the tab), relative to `AIAssisted/frontend/BirkNext.Web`.

Readiness today: **engine** = ReadinessEngine facts with the kit ReadinessPill/ReadinessCard; **own list** = the page builds its own
prerequisites, counters, «Neste steg» or ready/not-ready alerts; **none** = the action has no readiness shown.

## Summary

    Pages and tabs  
 --- --- 
    On the template (`yes`)   30 (Headless E2E Oversikt, «Generer og gjennomgå»; 19 rows of the remaining-pages job, part A; Dependency, Gateway, Messaging, Infrastructure, Integration, Azure Environment, Relationship and Developer Test Review on ReviewPage; Integration Topology)
  Needs it, engine today (tool pages)   0; all six tool reviews are on ReviewPage  
    Needs it, own list or none today   10 pages and tabs (in 9 files) → «ReadinessPage migration — remaining pages», part B (the remaining review rows and the AQR/IQR tabs; brief below)
  Other template (ReviewPage without an action, ExplorerPage, DashboardPage)   27 (7 explorer pages on ExplorerPage, `explorer-inventory.md`; 6 dashboards on DashboardPage, `dashboard-inventory.md`)  
  Not needed   8  
    In all   80 rows; 1 file on the G6c baseline (Parquet Quality Review remains)

## Workspaces (Manual Testing, Technical Testing, Headless E2E)

  Page / tab   Source   Action   Readiness today   Template   Migrated by  
 --- --- --- --- --- --- 
  Headless E2E › Oversikt   `Pages/HeadlessE2e.razor`   Sjekk oppsettet, Neste steg   engine   yes   done (this job)  
  Headless E2E › Generer og gjennomgå   `Pages/HeadlessE2e.razor`   Generer, Sjekk før sending, Godkjenn og send   engine (send closed by the first blocker)   yes   done (this job)  
  Headless E2E › Testflyter   `Pages/HeadlessE2e.razor`   Lag, godkjenn testflyt   none   not needed: a list and an editor; approving one flow needs nothing else; the pill leads to Oversikt   —  
  Headless E2E › Resultater   `Pages/HeadlessE2e.razor`   Importer TRX   none   not needed: reads the file the tester picks; nothing to prepare   —  
  Manual Testing › Testoversikt   `Pages/ManualTesting.razor`   none (links to the stages)   none   other: DashboardPage; the overview, its figures and next steps are links   done (DashboardPage job; dashboard-inventory.md)  
  Manual Testing › Testplaner   `Pages/ManualTesting.razor`   Ny testplan, Importer, Overfør til Azure DevOps   own list (transfer readiness)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Manual Testing › Planlegg og klargjør   `Pages/ManualTestingPlan.razor`   Godkjenn for kjøring   own list (forutsetninger, PlanReadinessBadge)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Manual Testing › Finn og forstå   `Pages/ManualTestingDiscover.razor`   Finn testtilfeller, Forbered testtilfeller   own list (forutsetning, checkpoints)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Manual Testing › Gjennomfør og dokumenter   `Pages/ManualTestingRun.razor`   Start kjøring   own list (forutsetninger per case)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Manual/Technical Testing › Testgjennomføring   `Pages/ManualTestingPlanExecution.razor`   Registrer resultat   own list (run state)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Technical Testing › Teknisk testoversikt   `Pages/TechnicalTesting.razor`   none (the next step is a link)   none   other: DashboardPage; the overview, its next step is a link in «Trenger oppmerksomhet»   done (DashboardPage job; dashboard-inventory.md)  
  Technical Testing › Testplaner   `Pages/TechnicalTestingPlans.razor`   Overfør til Azure DevOps   own list (transfer panel)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Technical Testing › Utviklertestgjennomgang   `Pages/ManualTestingDeveloperReview.razor`   Opprett gjennomgang / next group   engine (saved review findings and coverage)   yes (ReviewPage)   migrated (ReviewPage migration — remaining pages)  
  Plan & prepare / Avanserte verktøy (ADO export)   `Pages/TestPlanSuggestions.razor`   Finn forslag, Sjekk, Eksporter (AdoExportWizard)   own list (prerequisites, export readiness)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Test Data   `Pages/TestDataPage.razor`   Godkjenn data   own list (Next step, readiness per row)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  UI Test Automation   `Pages/CriticalE2ERegression.razor`   Kjør flyter   own list (run readiness)   yes   migrated (ReadinessPage migration — remaining pages, part A)  

## Verktøy (tool and review pages)

  Page / tab   Source   Action   Readiness today   Template   Migrated by  
 --- --- --- --- --- --- 
  Gateway Review   `Pages/GatewayReview.razor`   Run checks   engine   yes (ReviewPage)   done (Gateway redesign job; review-inventory.md)  
  Infrastructure Review   `Pages/InfrastructureReview.razor`   Check again   engine   yes (ReviewPage)   done (Infrastructure redesign job; review-inventory.md)  
  Messaging Review   `Pages/MessagingReview.razor`   Run stand-in checks   engine   yes (ReviewPage)   done (Messaging redesign job; review-inventory.md)  
  Resilience Review   `Pages/ResilienceReview.razor`   Run   engine   yes (ReviewPage)   done (Tool-pages job; review-inventory.md)  
  Pipeline Review   `Pages/PipelineReview.razor`   Run, Re-analyze   engine   yes (ReviewPage)   done (Tool-pages job; review-inventory.md)  
  Dependency Review   `Pages/DependencyReview.razor`   Run review   engine   yes (ReviewPage)   done (ReviewPage job, the model page; review-inventory.md)  
  API Quality Review › Review real calls   `Pages/ApiQualityReview.razor`   Run review   engine   yes (ReviewPage)   Tool-pages job  
  API Quality Review › Contract Testing tab   `Pages/ApiQualityReview.razor`   Run contract tests   engine (target, sign-in, base path, selected tests)   yes (ReviewPage)   ReviewPage migration — part B  
  API Quality Review › Kjør som (Kode 6/7)   `Pages/ApiQualityReview.razor`   Kjør som   engine (target, sign-in, case readiness)   yes (ReviewPage)   ReviewPage migration — part B  
  Integration Quality Review   `Pages/IntegrationQualityReview.razor`   Run review   engine + I-OPENDEP external dependency limits   yes (ReviewPage)   IQR tool-pages job  
  Integration Quality Review › Skolenærvær pack   `Pages/IntegrationQualityReview.razor`   Kjør hurtigtest, rapportmottak   engine (QA target, sign-in, held cases)   yes (ReviewPage)   ReviewPage migration — part B  
  Frontend Quality Review   `Pages/FrontendQualityReview.razor`   Run review   engine   yes (ReviewPage)   Tool-pages job  
  Performance Test Review   `Pages/PerformanceTestReview.razor`   Check readiness, Run load test   engine   yes (ReviewPage)   Tool-pages job
  Code Risk Review   `Pages/AiGeneratedCodeReview.razor`   Run review   kit ReadinessCard (`ReviewPage`)   migrated (ReviewPage)   Code Risk Review kit migration
  Document Quality Review   `Pages/QualityReview.razor`   Run review   kit ReadinessCard (`ReviewPage`)   yes (ReviewPage)   migrated (ReviewPage)  
  Relationship Review   `Pages/CorrelationReview.razor`   Analyze relationships   engine (target environment, selected sources)   yes (ReviewPage)   ReviewPage migration — remaining pages  
  Task Alignment Review   `Pages/TaskToSpecAlignment.razor`   Run analysis   engine (selected Specification and Tasks, currentness)   migrated (ReviewPage)   ReviewPage migration
  Test Coverage Review   `Pages/TestCoverageReview.razor`   Run   engine (selected snapshot, baseline confirmation)   yes (ReviewPage)   ReviewPage migration — part B  
  Parquet Quality Review   `Pages/ParquetViewer.razor`   Generate, Compare, Approve baseline   own list (prerequisites)   needed (ReviewPage)   ReadinessPage migration — remaining pages  
  Integration Test Suites   `Pages/IntegrationSuitesPage.razor`   Generate suite, Run approved stages   engine (project, sources, suite blockers, test target)   yes   migrated (ReadinessPage migration — remaining pages)  
  AI Change Review   `Pages/AIChangeAuditor.razor`   Analyze change   project + description (ReadinessEngine)   yes (ReviewPage)   migrated (ReviewPage)
  Azure Environment Analysis   `Pages/AzureEnvironmentAnalysis.razor`   Analyse   engine (target, sign-in, subscriptions, snapshot limits)   yes (ReviewPage)   migrated (ReviewPage migration)
  Schema Studio   `Pages/SchemaStudio.razor`   Run tests, Generate library   engine (package selected, local analysis, dependency limits)   yes   migrated (ReadinessPage migration — remaining pages)  
  Integration Topology   `Pages/IntegrationTopologyPage.razor`   Discover   engine (target, topology service, input coverage and eligible OpenAPI targets)   yes   ReadinessPage migration — remaining pages
  Implementation Evidence Review   `Pages/ImplementationReview.razor`   none   none   yes (ReviewPage; no prerequisites)   ReadinessPage migration — remaining pages
  Change Review   `Pages/ChangeReview.razor`   Decide per change   none   yes (ReviewPage; no prerequisites)   ReadinessPage migration — remaining pages
  Traceability Suggestions   `Pages/TraceabilitySuggestions.razor`   Accept, reject   none   yes (ReviewPage; no prerequisites)   ReadinessPage migration — remaining pages
  Documentation Drift   `Pages/SpecDrift.razor`   none   none   needed (ReviewPage)   ReviewPage migration
  Delta Review detail   `Pages/CompareReviewDetail.razor`   none   none   not needed: read-only detail of one comparison   —  

## Import, sources, delivery

  Page / tab   Source   Action   Readiness today   Template   Migrated by  
 --- --- --- --- --- --- 
  Prosjektkilder (Project Sources import)   `Pages/ProjectImport.razor`   Importer   own list (required fields, Neste steg)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Source Management   `Pages/SourceManagement.razor`   Import, Check all   own list (origin help, check state)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Snapshots   `Pages/SnapshotBrowser.razor`   Import, Approve   own list (checks)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Delivery Reporting (reports, Azure DevOps import)   `Pages/DeliveryReporting.razor`   Generate report, Import from Azure DevOps   own list (preview, suggestion)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Story closure check   `Pages/StoryClosureCheck.razor`   Check story, Create cases   own list (check rows)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Backup & Transfer   `Pages/WorkspaceTransfer.razor`   Create package, Apply import   own list (transfer readiness)   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  Demo projects   `Pages/SampleProjects.razor`   Import a demo   none   not needed: one-click import of a bundled demo; nothing to prepare   —  
  Source Analysis   `Pages/SourceAnalysis.razor`   Upload, import   none   other: ExplorerPage; import and browse   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Application messaging   `Pages/SourceAnalysisApplicationMessaging.razor`   none   none   other: ExplorerPage; browse only   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Generated Documentation Explorer   `Pages/GeneratedDocumentationExplorer.razor`   Import   none   other: ExplorerPage; import and browse   done (ExplorerPage job; explorer-inventory.md)  
  Delivery Overview   `Pages/DeliveryOverview.razor`   Open report   none   other: DashboardPage; an overview, its report link opens Delivery Reporting   done (DashboardPage job; dashboard-inventory.md)  

## Explorers and overviews

  Page / tab   Source   Action   Readiness today   Template   Migrated by  
 --- --- --- --- --- --- 
  Project Dashboard   `Pages/Dashboard.razor`   Import project   own (dashboard readiness tiles)   other: DashboardPage; overview, the import opens Prosjektkilder   done (DashboardPage job; dashboard-inventory.md)  
  All modules   `Pages/AllModules.razor`   none   none   other: DashboardPage; module overview   done (DashboardPage job; dashboard-inventory.md)  
  Technology & Analysis Coverage   `Pages/TechnologyCoverage.razor`   Open analysis   none   other: DashboardPage; coverage overview   done (DashboardPage job; dashboard-inventory.md)  
  Generated Documentation Health   `Pages/GeneratedDocumentationHealthPage.razor`   Run diagnostics   none   other: ReviewPage job; a health review whose Run reads the stored snapshot the tester picks, nothing else to prepare (dashboard-inventory.md: not a dashboard)   ReviewPage job  
  Test Execution & Evidence   `Pages/ExecutionResults.razor`   Export, delete run   none   other: ExplorerPage; browse runs, export needs nothing   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  System Understanding   `Pages/SystemUnderstanding.razor`   Approve a candidate   none   other: ExplorerPage; approving a listed item needs nothing else   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Specification Explorer   `Pages/SpecificationExplorer.razor`   Analyse   none   other: ExplorerPage; browse documents   done (ExplorerPage job; explorer-inventory.md)  
  Plan Explorer   `Pages/PlanExplorer.razor`   none   none   other: ExplorerPage; browse documents   done (ExplorerPage job; explorer-inventory.md)  
  Task Explorer   `Pages/TaskExplorer.razor`   none   none   other: ExplorerPage; browse documents   done (ExplorerPage job; explorer-inventory.md)  
  Constitution Explorer   `Pages/ConstitutionExplorer.razor`   none   none   other: ExplorerPage; browse documents   done (ExplorerPage job; explorer-inventory.md)  
  Data Model Explorer   `Pages/DataModelExplorer.razor`   Export   none   other: ExplorerPage; browse, export needs nothing   done (ExplorerPage job; explorer-inventory.md)  
  Privacy Impact Explorer   `Pages/DpiaExplorer.razor`   none   none   other: ExplorerPage; browse documents   done (ExplorerPage job; explorer-inventory.md)  
  Requirements Traceability   `Pages/ArtifactTraceability.razor`   none   none   other: ExplorerPage; browse links   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Requirements Traceability (legacy)   `Pages/Traceability.razor`   none   none   other: ExplorerPage; browse links   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Code Traceability   `Pages/CodeTraceability.razor`   none   none (readiness panel of the evidence)   other: ExplorerPage; browse links   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Change Traceability   `Pages/ImplementationTraceability.razor`   Export HTML   none   other: ExplorerPage; browse, export needs nothing   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Impact Analysis   `Pages/ImpactAnalysis.razor`   none   none   other: ExplorerPage; compares two chosen snapshots   done (ExplorerPage migration — remaining explorers; explorer-inventory.md)  
  Integration Journeys   `Pages/IntegrationJourneys.razor`   none   none   not needed: list of declared journeys   —  
  Declared Integration Journeys   `Pages/DeclaredIntegrationJourneys.razor`   Save a declaration   none   not needed: an editor; saving needs nothing else   —  

## System Settings and other pages

  Page / tab   Source   Action   Readiness today   Template   Migrated by  
 --- --- --- --- --- --- 
  System Settings › connection checks (Git Sources, Azure DevOps, Target Environments)   `Pages/Admin/SystemSettings.razor`   Test connection, Check   own list (prerequisites, Next step)   yes   migrated (part A): Git Sources on the card; Azure DevOps and Target Environments keep the checks of their own cards (the page reads no state of them)  
  System Settings › Configuration Health   `Pages/Admin/SystemSettings.razor`   Retry check   own list   yes   migrated (ReadinessPage migration — remaining pages, part A)  
  System Settings › Translation test, Data reset   `Pages/Admin/SystemSettings.razor`   Test translation, Reset   own list   yes   migrated (part A): the data reset on the card (Maintenance); the translation test stays in its own card (the page reads no state of it)  
  UI kit   `Pages/UiKit.razor`   none   none   not needed: the kit catalogue   —  
  Help Center (user guide)   `Pages/UserGuide.razor`   none   none   not needed: documentation   —  

## Brief: «ReadinessPage migration — remaining pages» (new job)

**Goal.** Every row above marked `needed` with «ReadinessPage migration — remaining pages» renders through the kit ReadinessPage (ReviewPage for the
review rows once it exists), so the G6c baseline shrinks to the tool pages' entries. Copy `AIAssisted/docs/ui-rules-checklist.md` into the brief.

**How, per page.** Turn the page's own checks into ReadinessEngine facts (Blocker = stops the action, Limit = the action runs with less, Ok = in
order; `Tip` and `Codes` for the long text and technical names), build one `ReadinessReport` (Norwegian pages: `WithNorwegianLines`), and render
through `<ReadinessPage>` with the slots Setup → (card) → Action → Results → Details. The action's disabled reason is the template's
`ReadinessActionContext.DisabledReason`. Remove the page's own list, counters, «Neste steg» boxes and ready/not-ready alerts. Model: Headless E2E
(`Pages/HeadlessE2e.razor`, `Services/HeadlessE2ePresentation.Readiness`).

**Facts per page (first cut) and where each is fixed.**
- **Manual Testing (Testoversikt, Planlegg og klargjør, Finn og forstå, Gjennomfør, Testgjennomføring):** a project is chosen (Blocker → header ContextBar); the testplan has cases (Blocker → «Nytt testtilfelle»); every case has steps and an expected result (Limit per case → the case); Testdata is linked (Limit → Test Data); approved for running (Blocker for Start → «Godkjenn for kjøring»); Azure DevOps connected for transfer (Blocker for Overfør → System Settings › Azure DevOps).
- **Technical Testing (oversikt, Testplaner, Utviklertestgjennomgang):** the same as Manual Testing, plus a QA test environment active (Blocker → ContextBar) and sign-in per API (Limit → System Settings › Target Environments › Authentication).
- **Plan & prepare / ADO export, Test Data:** sources imported (Blocker → Prosjektkilder); a test environment active (Blocker → ContextBar); Azure DevOps connected (Blocker for export → System Settings › Azure DevOps); unapproved test data (Limit → Test Data).
- **UI Test Automation:** flows exist (Blocker → Manual Testing); the browser engine available (Blocker → System Settings › Frontend analysis); sign-in (Limit → Authentication).
- **Contract Testing, Kode 6/7 (AQR tabs), Skolenærvær (IQR tab):** a QA target active (Blocker → ContextBar); sign-in per API (Blocker or Limit → Authentication); the base path (Blocker → the tab's setup); held cases (Limit → the case list).
- **Code Risk Review, Document Quality, Relationship, Task Alignment, Test Coverage, Parquet Quality Review:** the inputs imported (Blocker → Prosjektkilder or the page's import); stale analysis (Limit → «Review again»); optional engines (Limit → System Settings).
- **AI Change Review, Azure Environment Analysis, Schema Studio, Integration Topology, Integration Test Suites:** the input present (Blocker → the page's setup); the engine or service available (Blocker → System Settings); a production scope is never offered (rule 11).
- **Prosjektkilder, Source Management, Snapshots:** the file or repository chosen (Blocker → the setup); the application, format and roles chosen (Blocker each → the field); a duplicate import (Limit → «Import again»).
- **Delivery Reporting, Story closure, Backup & Transfer:** the period or work item chosen (Blocker → the setup); Azure DevOps connected (Blocker → System Settings › Azure DevOps); evidence older than the sources (Limit → re-import).
- **System Settings checks (connections, Configuration Health, translation, data reset):** each connection's configured values (Blocker → the field); the last check's result (Limit when stale → «Check again»).

**Selectors and journeys.** Keep the pages' test ids (ReadinessPage's `TestIdPrefix` produces `<prefix>-readiness-pill`, `-readiness-card`,
`-lead`, `-guide-link`, `-views`, `-tab-…`). Run each migrated page's Playwright journey class (targeted) and the guards; lower
`UiRulesGuardTests.Ceilings` with the baseline.

**Follow-up (from the Infrastructure Review job, 2026-12-15): message receipts are personal data.** A message receipt («kvittering») can carry
the reporter's identity in its recipient field (seen in a real receiver's receipt payload). No privacy-family detector exists in the repository
yet, so nothing recognises a receipt payload as a personal-data flow. When the DPIA / privacy review gets its own page or job: classify
receipt and kvittering payloads (recipient, sender, reporter fields) as a personal-data flow, with a test of that shape (a receipt whose
recipient holds a person's identity is flagged; a receipt with only a system id is not).
