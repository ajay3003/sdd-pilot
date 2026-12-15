# Explorer inventory (2026-12-15)

Every explorer (import and browse) of BirkNext.Web and the kit template it renders through: **ExplorerPage** (`AIAssisted/frontend/BirkNext.Ui/Components/ExplorerPage.razor`,
rule 0 of `AIAssisted/docs/ui-rules.md`). The document explorers render it through the Web adapter `Components/Explorers/ArtifactExplorerHost.razor`.

ExplorerPage fixes the layout: title + source badge (project · source · imported) + «changed since the previous import» → «See changes» (Change Review
decides); one purpose line and the guide link; the scope (source, module, feature — never the project, the header ContextBar owns it); ONE import
state (nothing imported → EmptyState + «Import», importing → progress, imported → source line + «Import again» in a ⋯ menu, stale or failed → Callout
with the reason and the fix, format not supported → said plainly); then tabs, toolbar, navigation (kit Tree) beside the content, details.

The guards in `AIAssisted/frontend/BirkNext.Web.Tests/UiTemplate/ExplorerPageTests.cs` read the table below:
- **G-EX1:** a row marked `migrated` renders `<ExplorerPage>` (or the adapter) exactly once; every `Pages/*Explorer.razor` and every component that
  renders the template is listed here, so a new explorer cannot skip it;
- **G-EX2:** the Source and the Kit files of a `migrated` row hold no old-school UI (every `UiTemplateSourceScanTests` rule at 0; their entries are gone
  from `ui-template-baseline.json`, which may only shrink).

| Explorer | Source | Kit files | Status |
|---|---|---|---|
| Constitution Explorer | `Pages/ConstitutionExplorer.razor` | `Components/ConstitutionExplorerPanel.razor` `Components/Explorers/ArtifactExplorerHost.razor` `Components/Explorers/ArtifactImportPanel.razor` | migrated |
| Data Model Explorer | `Pages/DataModelExplorer.razor` | `Components/DataModelExplorerPanel.razor` `Components/Explorers/ArtifactExplorerHost.razor` | migrated |
| Plan Explorer | `Pages/PlanExplorer.razor` | `Components/PlanExplorerPanel.razor` `Components/Explorers/ArtifactExplorerHost.razor` | migrated |
| Specification Explorer | `Pages/SpecificationExplorer.razor` | `Components/SpecExplorerPanel.razor` `Components/SpecificationRelationshipsPanel.razor` `Components/Explorers/ArtifactExplorerHost.razor` | migrated |
| Task Explorer | `Pages/TaskExplorer.razor` | `Components/TaskExplorerPanel.razor` `Components/Explorers/ArtifactExplorerHost.razor` | migrated |
| Privacy Impact Explorer (DPIA) | `Pages/DpiaExplorer.razor` | | migrated |
| Generated Documentation Explorer | `Pages/GeneratedDocumentationExplorer.razor` | | migrated |
| Delivery features (in Delivery Overview and Delivery Reporting) | `Components/DeliveryFeatureExplorer.razor` | | migrated |
| Implementation gaps (in Implementation Evidence Review) | `Components/ImplementationGapExplorer.razor` | | migrated |
| Relationships (in Relationship Review) | `Components/RelationshipExplorer.razor` | `Components/RelationshipEntityInspector.razor` | migrated |
| Source Analysis | `Pages/SourceAnalysis.razor` | `Components/SourceAnalysisOverviewPanel.razor` | migrated (browse one stored snapshot; «Upload source only» stays a secondary empty-state action) |
| Application messaging | `Pages/SourceAnalysisApplicationMessaging.razor` | | migrated |
| Test Execution & Evidence | `Pages/ExecutionResults.razor` | `Pages/ExecutionResults.razor.cs` | migrated (nothing is imported here: no «Import»; the empty state links to where tests run) |
| System Understanding | `Pages/SystemUnderstanding.razor` | `Components/SystemUnderstanding/SystemFlowDiagram.razor` `Components/SystemUnderstanding/GuideEvidenceList.razor` | migrated (browse-first: editing, review and publish are secondary actions without prerequisites) |
| Requirements Traceability | `Pages/ArtifactTraceability.razor` | `Components/CanonicalTracePanel.razor` | migrated (the analysis runs on its own when the inputs change; «Analyze again» is in the ⋯ menu) |
| Requirements Traceability (legacy) | `Pages/Traceability.razor` | `Components/SddTraceabilityMatrix.razor` `Components/ReviewedRequirementCoveragePanel.razor` | migrated |
| Code Traceability | `Pages/CodeTraceability.razor` | | migrated (the old readiness panel became the import state) |
| Change Traceability | `Pages/ImplementationTraceability.razor` | | migrated (loading work items is the import, the IDs form is its Scope; «Not configured» = empty state without Import; GitHub mode unchanged) |
| Impact Analysis | `Pages/ImpactAnalysis.razor` | | migrated (the run needs only inputs chosen on the page and saved reports are browsed, so ExplorerPage; the panel is merged into the page) |

The last nine rows (Source Analysis … Impact Analysis) came from NavigationCatalog and the readiness-page inventory («other: ExplorerPage») and were
moved in the follow-up job «ExplorerPage migration — remaining explorers» (2026-12-15), with the same steps: render through ExplorerPage, map the
page's own empty/import/error handling onto the one import state, replace raw HTML with kit components, remove the files from the G1 baseline and
mark the row `migrated`. None of them has a main action with prerequisites, so none moved to ReadinessPage (the reasons are in the Status column).
