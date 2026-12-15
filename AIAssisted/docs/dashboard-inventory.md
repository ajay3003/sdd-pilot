# Dashboard inventory (2026-12-15)

Every dashboard and overview page of BirkNext.Web and the kit template it renders through: **DashboardPage**
(`AIAssisted/frontend/BirkNext.Ui/Components/DashboardPage.razor`, rule 0 of `AIAssisted/docs/ui-rules.md`).

DashboardPage fixes the layout: the title row (generic title, scope badges — never the project or the test environment, the header ContextBar
owns them —, «Oppdatert / Updated» and a refresh icon button); one purpose line (at most 15 words) and the guide link; the page's «(filter)»
pickers; the KPI row (kit Metric tiles: a number, a label of at most 3 words, a kit tone, a tooltip with how it is counted, a click-through to the
filtered detail list; skeletons while loading, so nothing jumps); the status row (kit StatusBar: Bestått green, Feilet red, Blokkert orange, Ikke
kjørt grey, Uten testtilfelle neutral); «Trenger oppmerksomhet / Needs attention» (at most 5 items, each a title + a badge + one action, «Vis alle»);
the sections (kit DashboardSection cards in a responsive grid, «Vis alle» links, long ones folded); the empty state (kit EmptyState, one line, the
first action). Configurable tiles (Testoversikt's KpiTileEditor) plug into the KPI row; a tile is a kit Metric with `ui-dashboard-tile`, `data-key`
and `data-count`.

The guards in `AIAssisted/frontend/BirkNext.Web.Tests/UiTemplate/DashboardPageTests.cs` read the table below:
- **G-DB1:** a row marked `migrated` renders `<DashboardPage>` in its Source or one of its Kit files; every file that renders the template is listed
  here, and every page that `readiness-page-inventory.md` sends to «other: DashboardPage» is a row here, so a new dashboard cannot skip it;
- **G-DB2:** the Source and the Kit files of a `migrated` row hold no old-school UI (every `UiTemplateSourceScanTests` rule at 0; their entries are
  gone from `ui-template-baseline.json`, which may only shrink);
- **G-DB3:** each migrated dashboard with a render fixture proves that its tile counts equal the detail data they open
  (`DashboardPageTests.TilesEqualDetails`; the fixtures are named in the Status column).

| Dashboard | Source | Kit files | Layout today | Status |
|---|---|---|---|---|
| Teknisk testoversikt (Technical Testing home) | `Pages/TechnicalTesting.razor` | `Components/TechnicalDashboard.razor` | DashboardPage: stage navigation, scope picker (Filters), five figures, the next step in «Trenger oppmerksomhet», sections Brukerhistorier, Testplaner, Flere tall (folded), Resultater fra verktøyene | migrated (G-DB3: TechnicalTestingSeparationTests, the five figures equal «Flere tall») |
| All modules | `Pages/AllModules.razor` | | DashboardPage: figures per workspace reach (a click filters the list), search and area chips (Filters), one section per area | migrated (G-DB3: AllModulesPageTests) |
| Testoversikt (Manual Testing home) | `Pages/ManualTesting.razor` | `Components/ManualTesting/KpiTileEditor.razor`, `Components/ManualTesting/ManualTestingDashboardSettingsCard.razor` | DashboardPage: stage navigation, «Tilpass oversikten» (title actions), source and stale notices, scope picker (Filters), the configurable figures (core and secondary, KpiTileEditor in KpiTools), «Trenger oppmerksomhet» (the recommended step, P1 and E2E follow-ups), sections with kit BarChart, Testplaner, Brukerhistorier, «Detaljert analyse» folded; the Testplaner view of the same file uses kit Select, Radio, Checkbox and TextInput | migrated (no Status row: execution results live in «Brukerhistorier», decision 2026-12-12) |
| Project Dashboard | `Pages/Dashboard.razor` | | DashboardPage: Export HTML (title actions), current project and review readiness (Notices), quality summary as kit Metric tiles, review status with decisions and charts, «Needs attention» (5, Show all opens the folded full list with area filter), sections Evidence inventory, Imported evidence packages, Available next reviews, Review availability, Current operations, Recent activity; detailed analysis folded | migrated |
| Delivery Overview | `Pages/DeliveryOverview.razor` | `Components/DeliveryTimeline.razor` | DashboardPage: «View as» in the title row, checklist note and snapshot context (Notices), project, section tabs, search and «(filter)» pickers (Filters), KPI tiles, attention list (at most 5, «Show all» opens the risks section), sections with kit BarChart, ProgressBar and the timeline | migrated (DeliveryKpiGrid, DeliveryBarChart, DeliveryFeatureList and DeliveryRolePicker stay shared with Delivery Reporting) |
| Technology & Analysis Coverage | `Pages/TechnologyCoverage.razor` | | DashboardPage: three views as kit Tabs, four review-readiness tiles on the project view, sections Source coverage, Project coverage, What needs attention, Reviews, Detected technologies, Capability reference | migrated |
| Generated Documentation Health | `Pages/GeneratedDocumentationHealthPage.razor` | | a diagnostic: pick project and snapshot, «Run diagnostics», results | not a dashboard: a health review whose Run reads the stored snapshot the tester picks; ReviewPage job (readiness-page-inventory.md) |
| Home | `Pages/Home.razor` | | redirect to the workspace's start page | not a dashboard: redirect only (Testoversikt or the Project Dashboard) |
| Headless E2E › Oversikt | `Pages/HeadlessE2e.razor` | | ReadinessPage: pill, card and «Sjekk oppsettet» | not a dashboard: stays on ReadinessPage — its content is the readiness of «Sjekk oppsettet» and the next step (one pill + one card); wrapping it in DashboardPage would repeat the title row and double-wrap the card |
| Test Execution & Evidence | `Pages/ExecutionResults.razor` | | runs list with filters, export, delete | not a dashboard: browses stored runs; ExplorerPage migration — remaining explorers (explorer-inventory.md) |
| Delivery Reporting (reports) | `Pages/DeliveryReporting.razor` | | report generator with Azure DevOps import | not a dashboard: its action (Generate report, Import) needs prerequisites; ReadinessPage migration — remaining pages. Its overview is Delivery Overview |
| Feature Readiness (in Document Quality Review) | `Pages/QualityReview.razor` | | a section of the review's results | not a dashboard: part of a review page; ReviewPage job |
| Configuration Health (System Settings) | `Pages/Admin/SystemSettings.razor` | | a settings card with «Retry» | not a dashboard: a connection check with an action; ReadinessPage migration — remaining pages |
| Data Quality (System Settings) | `Components/DataQuality/DataQualityCenter.razor` | | choose checks, «Start check», results | not a dashboard: a check runner with an action; ReadinessPage migration — remaining pages (System Settings checks) |
| System Settings overview | `Components/Admin/SettingsOverview.razor` | | one row per settings section with its state | not a dashboard: the index of the settings page, not an overview of project data |
| Integration Test Suites | `Pages/IntegrationSuitesPage.razor` | | suites list, «Generate suite», «Run approved stages» | not a dashboard: its actions need prerequisites; ReadinessPage migration — remaining pages |
| Skolenærvær (Integration Quality Review tab) | `Components/SkoleNaervaerPack.razor` | | setup, quick test, report receipt | not a dashboard: a run tab with prerequisites; ReadinessPage migration — remaining pages |
