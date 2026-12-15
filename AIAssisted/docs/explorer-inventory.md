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
| Source Analysis | `Pages/SourceAnalysis.razor` | | next: ExplorerPage migration — remaining explorers |
| Application messaging | `Pages/SourceAnalysisApplicationMessaging.razor` | | next: ExplorerPage migration — remaining explorers |
| Test Execution & Evidence | `Pages/ExecutionResults.razor` | | next: ExplorerPage migration — remaining explorers |
| System Understanding | `Pages/SystemUnderstanding.razor` | | next: ExplorerPage migration — remaining explorers |
| Requirements Traceability | `Pages/ArtifactTraceability.razor` | | next: ExplorerPage migration — remaining explorers |
| Requirements Traceability (legacy) | `Pages/Traceability.razor` | | next: ExplorerPage migration — remaining explorers |
| Code Traceability | `Pages/CodeTraceability.razor` | | next: ExplorerPage migration — remaining explorers |
| Change Traceability | `Pages/ImplementationTraceability.razor` | | next: ExplorerPage migration — remaining explorers |
| Impact Analysis | `Pages/ImpactAnalysis.razor` | | next: ExplorerPage migration — remaining explorers |

The `next` rows came from NavigationCatalog and the readiness-page inventory («other: ExplorerPage»); they browse imported evidence and move to the
template in a follow-up job, with the same steps: render through ExplorerPage, map the page's own empty/import/error handling onto the one import
state, replace raw HTML with kit components, remove the files from the G1 baseline and mark the row `migrated`.
