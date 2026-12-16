# Review inventory (2026-12-15)

Every review page of BirkNext.Web and the kit template it renders through: **ReviewPage** (`AIAssisted/frontend/BirkNext.Ui/Components/ReviewPage.razor`,
rule 0 of `AIAssisted/docs/ui-rules.md`). ReviewPage composes ReadinessPage, so a review on it also satisfies G6c.

ReviewPage fixes the layout: the generic title + evidence badges (what was detected; a type that cannot be read is a limit badge) + the ONE
ReadinessPill; one purpose line (at most 15 words) + the guide link; «What was reviewed» (the kit Diagram from the analysed code; a click on a node
filters the findings; folded when there are no relations); the scope (shared pickers, QA upper case, never production) and the folded advanced
settings; the ONE ReadinessCard → the action; the result summary (the engine's state, kit MetricGroup by severity, «Checked X of Y», «not checked:
why») built from the same findings as the cards; the findings as kit cards by severity, then area (title + severity badge + environment badges + one
fix; the evidence in «Where this comes from»; duplicates across environments merged; an empty group is one muted line); the review's own extras as
tabs; the earlier runs (+ «Compare» where the review has a compare view) in a fold-out.

The shared model is `AIAssisted/shared/ReviewFindings.cs`: `ReviewFinding` (id, title, severity, area, environments, evidence, fix), `ReviewCoverage`,
`ReviewFindings.Merge` and `ReviewFindings.Summarize` (through the shared ReadinessEngine). Each review's adapter stays in BirkNext.Web
(Dependency Review: `Services/DependencyReviewFindings.cs`).

The guards in `AIAssisted/frontend/BirkNext.Web.Tests/UiTemplate/ReviewPageTests.cs` read the table below:
- **G-RV1:** a row marked `migrated` renders `<ReviewPage>` exactly once; every routable review page (a file name with Review, Analysis, Auditor,
  Drift, Alignment or Suggestions) is listed here, so a new review page cannot skip the template; the number of `next` rows may only shrink
  (`ReviewPageTests.NotMigratedCeiling`).
- **G-RV2:** a review summary is never green while its coverage is partial (a unit test on the template and one per migrated page).
- **G6c** (`UiRulesGuardTests`) accepts ReviewPage as the readiness template.

  Review   Source   Status   Migrated by  
 --- --- --- --- 
  Dependency Review   `Pages/DependencyReview.razor`   migrated   ReviewPage job (the model page)  
  Gateway Review   `Pages/GatewayReview.razor`   migrated   Gateway redesign job (adapter `Services/GatewayReviewFindings.cs`; the shared G-WAF firewall check `shared/PublicRouteFirewallRules.cs`)  
  Infrastructure Review   `Pages/InfrastructureReview.razor`   migrated   Infrastructure redesign job (adapter `Services/InfrastructureReviewFindings.cs`; the shared G-WAF check and I-ALERT `shared/AlertDeploymentRules.cs`)  
  Messaging Review   `Pages/MessagingReview.razor`   migrated   Messaging redesign job (adapter `Services/MessagingReviewFindings.cs`; kit SourcePicker; checks M-PBC, M-NOC)  
  Resilience Review   `Pages/ResilienceReview.razor`   migrated   Tool-pages job  
  Pipeline Review   `Pages/PipelineReview.razor`   migrated   Tool-pages job  
  API Quality Review (AQR)   `Pages/ApiQualityReview.razor`   migrated   Tool-pages job  
  Integration Quality Review (IQR)   `Pages/IntegrationQualityReview.razor`   migrated   IQR tool-pages job (I-OPENDEP; editable Skolenærvær manual cases)  
  Frontend Quality Review (FQR)   `Pages/FrontendQualityReview.razor`   migrated   Tool-pages job  
  Performance Test Review (PTR)   `Pages/PerformanceTestReview.razor`   migrated   Tool-pages job
  Code Risk Review   `Pages/AiGeneratedCodeReview.razor`   migrated   Code Risk Review kit migration (adapter `Services/AiCodeReviewFindings.cs`)
  Relationship Review   `Pages/CorrelationReview.razor`   migrated   ReviewPage migration — remaining pages (canonical decision queue adapter; duplicate explorer heading removed)  
  Implementation Evidence Review   `Pages/ImplementationReview.razor`   migrated   ReadinessPage migration — remaining pages
  Document Quality Review   `Pages/QualityReview.razor`   migrated   ReviewPage migration (adapter `Services/QualityReviewFindings.cs`)
  Test Coverage Review   `Pages/TestCoverageReview.razor`   migrated   ReviewPage migration — part B (adapter `Services/TestCoverageReviewFindings.cs`)
  Azure Environment Analysis   `Pages/AzureEnvironmentAnalysis.razor`   migrated   ReviewPage migration (adapter `Services/AzureEnvironmentReviewFindings.cs`)
  Developer test review (Utviklertestgjennomgang)   `Pages/ManualTestingDeveloperReview.razor`   migrated   ReviewPage migration — remaining pages (Norwegian: Language="nb"; findings and coverage from saved review state)  
  Change Review   `Pages/ChangeReview.razor`   migrated   ReadinessPage migration — remaining pages (decisions per change; no run action)
  Contract Testing (AQR tab)   `Pages/ApiQualityReview.razor`   migrated   AQR ReviewPage tab; contract prerequisites reported as engine facts
  Task Alignment Review   `Pages/TaskToSpecAlignment.razor`   migrated   ReviewPage migration (adapter `Services/TaskAlignmentReviewFindings.cs`)
  Parquet Quality Review   `Pages/ParquetViewer.razor`   migrated   ReviewPage migration — remaining pages (adapter `Services/ParquetReviewFindings.cs`; validation, requirements, schema and baseline results)
  AI Change Review   `Pages/AIChangeAuditor.razor`   migrated   ReviewPage migration (adapter `Services/AiChangeReviewFindings.cs`)
  Documentation Drift   `Pages/SpecDrift.razor`   migrated   ReviewPage migration (adapter `Services/DocumentationDriftReviewFindings.cs`; includes saved structural comparison findings and coverage)
  Traceability Suggestions   `Pages/TraceabilitySuggestions.razor`   migrated   ReadinessPage migration — remaining pages
  Delta Review detail (Compare reviews)   `Pages/CompareReviewDetail.razor`   other: ExplorerPage — a read-only detail of one stored comparison, nothing is reviewed or run here; the Compare reviews list was retired (redirects to Documentation Drift)   ExplorerPage migration — remaining explorers  
  Impact Analysis   `Pages/ImpactAnalysis.razor`   other: ExplorerPage — browses what changed between two chosen snapshots; no findings, no run (explorer-inventory.md)   ExplorerPage migration — remaining explorers  
  Source Analysis   `Pages/SourceAnalysis.razor`   other: ExplorerPage — imports and browses the analysed source (explorer-inventory.md)   ExplorerPage migration — remaining explorers  
  Source Analysis › Application messaging   `Pages/SourceAnalysisApplicationMessaging.razor`   other: ExplorerPage — browses the messaging found in the source (explorer-inventory.md)   ExplorerPage migration — remaining explorers  
  Test plan suggestions   `Pages/TestPlanSuggestions.razor`   other: ReadinessPage — generates suggestions from prerequisites; it lists suggestions, not findings   ReadinessPage migration — remaining pages  

The `next` rows came from NavigationCatalog, `readiness-page-inventory.md` («needed (ReviewPage)» and «other: ReviewPage job») and the job brief.
Migrating one: write the review's adapter (its result → `ReviewFinding` + `ReviewCoverage`, its relations → diagram nodes and edges), render the page
through `<ReviewPage>` (the readiness report, the action, the extras as tabs, the history), delete the page's own title row, readiness, summary,
KPI tiles and findings list, add a G-RV2 page test (no findings + partial coverage is not green), mark the row `migrated` and lower
`NotMigratedCeiling` and the baselines.
