using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>Test Plan Suggestions (api/test-plan-suggestions). Errors come back as a message, never as an exception. Read-only towards Azure DevOps:
/// nothing here talks to it.</summary>
public interface ITestPlanSuggestionsApiService
{
    Task<(TestPlanWorkspace? Workspace, string? Error)> WorkspaceAsync(string? guideKey, CancellationToken ct = default);
    /// <summary>Persisted facts only (drafts, snapshots, candidate count): what the Manual Testing focus panel shows.</summary>
    Task<(TestPlanWorkspace? Workspace, string? Error)> SummaryAsync(string? guideKey, CancellationToken ct = default);
    Task<(TestPlanDraft? Draft, string? Error)> DraftAsync(Guid id, CancellationToken ct = default);
    /// <summary>The plan's saved revisions, newest first (version history).</summary>
    Task<(List<TestPlanRevisionSummary>? Revisions, string? Error)> RevisionsAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<(List<TestPlanRevisionSummary>?, string?)>((null, "Version history is not available in this host."));
    Task<(TestPlanDraft? Draft, string? Error)> RevisionAsync(Guid id, int revision, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, "Version history is not available in this host."));
    /// <summary>Restores an earlier revision as the next revision.</summary>
    Task<(TestPlanDraft? Draft, string? Error)> RestoreRevisionAsync(Guid id, int baseRevision, int revision, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, "Version history is not available in this host."));
    Task<(TestPlanDraft? Draft, string? Error)> CreateAsync(CreateTestPlanDraftRequest request, CancellationToken ct = default);
    Task<(TestPlanDraft? Draft, string? Error)> SaveAsync(Guid id, SaveTestPlanDraftRequest request, CancellationToken ct = default);
    Task<(TestPlanDraft? Draft, string? Error)> ReviewAsync(Guid id, ReviewTestCaseRequest request, CancellationToken ct = default);
    Task<(TestPlanDraft? Draft, string? Error)> RefreshAsync(Guid id, int baseRevision, CancellationToken ct = default);
    Task<(SaveTestPlanSnapshotResult? Result, string? Error)> SaveSnapshotAsync(Guid id, SaveTestPlanSnapshotRequest request, CancellationToken ct = default);
    Task<(TestPlanSnapshot? Snapshot, string? Error)> SnapshotAsync(Guid id, CancellationToken ct = default);
    Task<(DeliveryComparison? Comparison, string? Error)> CompareAsync(Guid from, Guid to, CancellationToken ct = default);
    Task<(TestPlanExport? Export, string? Error)> ExportAsync(Guid snapshotId, CancellationToken ct = default);

    /// <summary>MT-7 reviewed requirement coverage of one project scope (GET requirement-coverage). Read-only. Hosts without it report "not available".</summary>
    /// <param name="rows">False: counts and associations only (no row per requirement) — what Test Plan Suggestions and the focus panel need.</param>
    Task<(RequirementCoverageView? Coverage, string? Error)> RequirementCoverageAsync(string scope, CancellationToken ct = default, bool rows = true) =>
        Task.FromResult<(RequirementCoverageView?, string?)>((null, "Reviewed requirement coverage is not available in this host."));

    // ── Project-scoped discovery and plans (hosts without them report "not available") ────────────────────────

    /// <summary>The project's plans, snapshots, Test Data options and its environment's UI automation flows (GET project).</summary>
    Task<(TestPlanWorkspace? Workspace, string? Error)> ProjectAsync(string projectKey, string? environmentId, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanWorkspace?, string?)>((null, NotAvailable));
    /// <summary>«Foreslått testplan» (2026-11-30): presets and the included/excluded scenarios of the project's complete discovery (read-only).</summary>
    Task<(SuggestedPlanPreview? Preview, string? Error)> SuggestPlanAsync(SuggestPlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(SuggestedPlanPreview?, string?)>((null, NotAvailable));
    /// <summary>2026-12-02: the exact Manuell/Teknisk/Begge counts of «Lag E2E-testplan for hele prosjektet» (200 with a reason when none can be given).</summary>
    Task<(E2EPlanCounts? Counts, string? Error)> E2EPlanCountsAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(E2EPlanCounts?, string?)>((null, NotAvailable));
    /// <summary>2026-12-06: the project's testplans with API Quality Review cases (API Quality Review → Testplaner).</summary>
    Task<(List<ApiTestPlanView>? Plans, string? Error)> ApiTestPlansAsync(string? projectKey, CancellationToken ct = default) =>
        Task.FromResult<(List<ApiTestPlanView>?, string?)>((null, NotAvailable));
    /// <summary>Phase 2 / D3: the project's cases prepared from specialist-review findings (origin key → plan and case).</summary>
    Task<(List<FindingOriginLink>? Links, string? Error)> FindingOriginsAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(List<FindingOriginLink>?, string?)>((null, NotAvailable));
    /// <summary>Runs discovery for one project (POST discover). Explicit only.</summary>
    Task<(ScenarioDiscoveryResult? Result, string? Error)> DiscoverAsync(ScenarioDiscoveryRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioDiscoveryResult?, string?)>((null, NotAvailable));
    /// <summary>The last discovery result of the project (and snapshot) — no analyzer runs; (null, null) when there is none. With
    /// <paramref name="scope"/> (<see cref="DiscoveryScope"/>): only a result computed for exactly that module + specification.</summary>
    Task<(ScenarioDiscoveryResult? Result, string? Error)> LastDiscoveryAsync(string projectKey, Guid? snapshotId, string? scope = null, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioDiscoveryResult?, string?)>((null, null));
    /// <summary>Technical Testing V3 (DEF-V3-01): the COMPLETE technical population of the last discovery (<c>focus=technical</c>: a server-side
    /// filter with the project's method choices, no window, <see cref="ScenarioDiscoveryResult.Population"/> set). Default: the ordinary window.</summary>
    Task<(ScenarioDiscoveryResult? Result, string? Error)> TechnicalDiscoveryAsync(string projectKey, Guid? snapshotId, CancellationToken ct = default) =>
        LastDiscoveryAsync(projectKey, snapshotId, null, ct);

    /// <summary>V4 round 2: Finn og forstå's figures over the complete stored population (only figures, never the candidates). Default: none, so
    /// the page keeps its own figures and says they are partial.</summary>
    Task<(ScenarioBrowserPresentation.CountResponse? Result, string? Error)> DiscoveryCountsAsync(ScenarioBrowserPresentation.CountRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioBrowserPresentation.CountResponse?, string?)>((null, null));

    /// <summary>V4 (2026-11-28): the COMPLETE manual E2E population of the last discovery (<c>focus=manual-e2e</c>, server filter, no window).
    /// Default (hosts without it): nothing, so the page shows no figure rather than a figure of a cut population.</summary>
    Task<(ScenarioDiscoveryResult? Result, string? Error)> ManualE2EDiscoveryAsync(string projectKey, Guid? snapshotId, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioDiscoveryResult?, string?)>((null, null));
    /// <summary>V4 round 8: the page's complete filter over the scenarios beyond the window (POST discover/query): one page and the exact total.
    /// Default (hosts without it): not available, so the page says it could not search rather than showing a partial result as complete.</summary>
    Task<(ScenarioBrowserPresentation.QueryResponse? Result, string? Error)> QueryDiscoveryAsync(ScenarioBrowserPresentation.QueryRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioBrowserPresentation.QueryResponse?, string?)>((null, NotAvailable));
    /// <summary>Server-side search among the scenarios the discovery did not send (GET discover/search): one page of matches and their total.</summary>
    Task<(ScenarioSearchPage? Page, string? Error)> SearchDiscoveryAsync(string projectKey, string? scope, string query, int skip, int take, ScenarioSearchFilter? filter = null, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioSearchPage?, string?)>((null, NotAvailable));
    /// <summary>Named scenarios of the last discovery, also beyond the loaded window (2026-11-27; at most 200 ids).</summary>
    Task<(List<DiscoveredScenario>? Items, string? Error)> DiscoveryCandidatesAsync(string projectKey, string? scope, IReadOnlyCollection<string> ids, CancellationToken ct = default) =>
        Task.FromResult<(List<DiscoveredScenario>?, string?)>((null, NotAvailable));
    /// <summary>The plan compared with its application's current source basis (changed, removed, unavailable, new). Read-only.</summary>
    Task<(PlanImpactAnalysis? Impact, string? Error)> ImpactAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<(PlanImpactAnalysis?, string?)>((null, "Konsekvensanalyse er ikke tilgjengelig her."));
    /// <summary>Records which expected result applies to a case whose sources disagree.</summary>
    Task<(TestPlanDraft? Draft, string? Error)> ResolveConflictAsync(Guid id, ResolveConflictRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, "Avklaring er ikke tilgjengelig her."));
    Task<(TestPlanDraft? Draft, string? Error)> CreateProjectAsync(CreateProjectTestPlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    Task<(TestPlanDraft? Draft, string? Error)> AddManualCaseAsync(Guid id, AddManualTestCaseRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    /// <summary>Test-case variants the evidence of one scenario supports (proposals only).</summary>
    Task<(List<TestCaseVariantProposal>? Variants, string? Error)> VariantsAsync(Guid id, string scenarioKey, CancellationToken ct = default) =>
        Task.FromResult<(List<TestCaseVariantProposal>?, string?)>((null, NotAvailable));
    /// <summary>Whether a translation service is configured (nothing is sent to find out).</summary>
    Task<TranslationAvailability> TranslationAsync(CancellationToken ct = default) =>
        Task.FromResult(new TranslationAvailability(false, null, "Translation is not available in this host. You can write the Norwegian text by hand."));
    /// <summary>Translates one scenario's cases to Norwegian with the configured service.</summary>
    /// <summary>Excludes a whole scenario with one reason (every case under it; nothing deleted).</summary>
    Task<(TestPlanDraft? Draft, string? Error)> ExcludeScenarioAsync(Guid id, ExcludeScenarioRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    /// <summary>Testoversikt: the project's saved test work and its specifications' scenarios (read-only).</summary>
    Task<(ManualTestingOverview? Overview, string? Error)> OverviewAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(ManualTestingOverview?, string?)>((null, NotAvailable));
    /// <summary>User story implementation status from tasks.md (2026-11-26): every story of the project, or of one specification. Read-only.</summary>
    /// <summary>2026-12-07: one story with its task lists (the list from <see cref="StoryStatusAsync"/> is compact).</summary>
    Task<(UserStoryStatusView? View, string? Error)> StoryDetailAsync(string projectKey, string? specificationPath, string storyKey, CancellationToken ct = default) =>
        Task.FromResult<(UserStoryStatusView?, string?)>((null, "Story details are not available in this host."));
    Task<(UserStoryStatusView? View, string? Error)> StoryStatusAsync(string projectKey, string? specificationPath, CancellationToken ct = default) =>
        Task.FromResult<(UserStoryStatusView?, string?)>((null, NotAvailable));
    /// <summary>A person confirms (or withdraws) a story's implementation for the task evidence shown now.</summary>
    Task<(UserStoryImplementationStatus? Story, string? Error)> ConfirmStoryAsync(ConfirmUserStoryRequest request, CancellationToken ct = default) =>
        Task.FromResult<(UserStoryImplementationStatus?, string?)>((null, NotAvailable));
    /// <summary>Test plan templates (2026-11-26): built-ins and custom templates (structure only).</summary>
    Task<(List<TestPlanTemplate>? Templates, string? Error)> TemplatesAsync(bool includeArchived = false, CancellationToken ct = default) =>
        Task.FromResult<(List<TestPlanTemplate>?, string?)>((null, NotAvailable));
    Task<(TestPlanTemplate? Template, string? Error)> CreateTemplateAsync(SaveTestPlanTemplateRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanTemplate?, string?)>((null, NotAvailable));
    Task<(TestPlanTemplate? Template, string? Error)> UpdateTemplateAsync(string id, SaveTestPlanTemplateRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanTemplate?, string?)>((null, NotAvailable));
    Task<(TestPlanTemplate? Template, string? Error)> TemplateActionAsync(string id, TemplateAction action, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanTemplate?, string?)>((null, NotAvailable));
    /// <summary>System Settings → Manuell testing → Testoversikt: which dashboard parts are shown.</summary>
    Task<(ManualTestingDashboardSettings? Settings, string? Error)> DashboardSettingsAsync(CancellationToken ct = default) =>
        Task.FromResult<(ManualTestingDashboardSettings?, string?)>((null, NotAvailable));
    Task<(ManualTestingDashboardSettings? Settings, string? Error)> SaveDashboardSettingsAsync(SaveManualTestingDashboardSettingsRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ManualTestingDashboardSettings?, string?)>((null, NotAvailable));
    /// <summary>System Settings → Test Planning → Scenario classification (2026-12-04): the project's settings. Default (a host without them):
    /// none, so every page keeps the earlier behaviour.</summary>
    Task<(ScenarioClassificationSettings? Settings, string? Error)> ClassificationAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioClassificationSettings?, string?)>((null, null));
    Task<(ScenarioClassificationSettings? Settings, string? Error)> SaveClassificationAsync(SaveScenarioClassificationRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioClassificationSettings?, string?)>((null, NotAvailable));
    /// <summary>2026-12-07: the people's Manuell/Teknisk/Begge choices of the whole project per source identity (what the boards apply). Default:
    /// none, so Finn og forstå applies only the open specification's choices (the earlier behaviour).</summary>
    Task<Dictionary<string, ScenarioTestKind>> ProjectKindDecisionsAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult(new Dictionary<string, ScenarioTestKind>(StringComparer.Ordinal));
    /// <summary>Testoversikt's «Klassifiseringsregler» tile. Default: none (no tile).</summary>
    Task<(ScenarioClassificationStatus? Status, string? Error)> ClassificationStatusAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioClassificationStatus?, string?)>((null, null));
    Task<(ScenarioClassificationPreview? Preview, string? Error)> ClassificationPreviewAsync(ScenarioClassificationPreviewRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioClassificationPreview?, string?)>((null, NotAvailable));
    /// <summary>System Settings → Test Planning → Protected test plans (2026-12-04): the sharing folder and the plan files in it.</summary>
    Task<(ProtectedPlanSharingView? View, string? Error)> ProtectedPlanSharingAsync(CancellationToken ct = default) =>
        Task.FromResult<(ProtectedPlanSharingView?, string?)>((null, NotAvailable));
    Task<(ProtectedPlanSharingView? View, string? Error)> SaveProtectedPlanSharingAsync(SaveProtectedPlanSharingRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ProtectedPlanSharingView?, string?)>((null, NotAvailable));
    /// <summary>Imports a shared plan file's new cases into the protected plan (preview unless Apply).</summary>
    Task<(ProtectedPlanImportResult? Result, string? Error)> ImportProtectedPlanAsync(ImportProtectedPlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ProtectedPlanImportResult?, string?)>((null, NotAvailable));
    /// <summary>2026-12-04: start or stop sharing an ordinary plan.</summary>
    Task<(TestPlanDraft? Draft, string? Error)> SetSharingAsync(Guid id, ShareTestPlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    /// <summary>Import or update a shared plan as a read-only copy (preview unless Apply).</summary>
    /// <summary>2026-12-09: «Eksporter som JSON».</summary>
    Task<(TestPlanJsonExport? Export, string? Error)> ExportJsonAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanJsonExport?, string?)>((null, "Eksport er ikke tilgjengelig."));
    Task<(SharedPlanImportPreview? Preview, string? Error)> ImportSharedPlanAsync(ImportSharedPlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(SharedPlanImportPreview?, string?)>((null, NotAvailable));
    /// <summary>Translate all: every scenario of the plan with its user story and linked requirement wording (one saved revision).</summary>
    Task<(TranslateScenarioResult? Result, string? Error)> TranslateAllAsync(Guid id, TranslatePlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TranslateScenarioResult?, string?)>((null, NotAvailable));
    Task<(TranslateScenarioResult? Result, string? Error)> TranslateAsync(Guid id, TranslateScenarioRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TranslateScenarioResult?, string?)>((null, NotAvailable));
    /// <summary>Finn og forstå's work queues for a discovery result (GET project/work-queues): queue membership, rank, reasons and saved test cases
    /// per scenario, computed on the server. Read-only.</summary>
    Task<(ScenarioWorkQueueView? View, string? Error)> WorkQueuesAsync(string projectKey, string? discoveryId, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioWorkQueueView?, string?)>((null, NotAvailable));

    /// <summary>The user story grouping and requirement review decisions of one project and specification (GET story-grouping). Read-only.</summary>
    Task<(StoryGroupingDocument? Document, string? Error)> StoryGroupingAsync(string projectKey, string specificationPath, CancellationToken ct = default) =>
        Task.FromResult<(StoryGroupingDocument?, string?)>((null, NotAvailable));

    /// <summary>Applies grouping / link operations together (POST story-grouping) against the revision the page read; a stale change is refused.</summary>
    Task<(StoryGroupingDocument? Document, string? Error)> ApplyStoryGroupingAsync(string projectKey, string specificationPath, StoryGroupingChangeRequest request, CancellationToken ct = default) =>
        Task.FromResult<(StoryGroupingDocument?, string?)>((null, NotAvailable));

    /// <summary>The project's saved test cases traced to a specification's requirements (POST project/traceability). Read-only.</summary>
    Task<(PreparedCaseTraceView? Trace, string? Error)> PreparedCaseTraceAsync(string projectKey, PreparedCaseTraceRequest request, CancellationToken ct = default) =>
        Task.FromResult<(PreparedCaseTraceView?, string?)>((null, NotAvailable));

    /// <summary>Archives a plan at the revision the tester saw (read-only, listed apart).</summary>
    // Sprint-based scenario execution and plan duplication (2026-11-26).
    Task<(PlanExecutionView? View, string? Error)> ExecutionAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<(PlanExecutionView?, string?)>((null, NotAvailable));
    Task<(PlanExecutionView? View, string? Error)> RecordResultAsync(Guid id, RecordScenarioResultRequest request, CancellationToken ct = default) =>
        Task.FromResult<(PlanExecutionView?, string?)>((null, NotAvailable));
    /// <summary>2026-12-07: one test round of the plan (an earlier round is read-only).</summary>
    Task<(PlanExecutionView? View, string? Error)> ExecutionRoundAsync(Guid id, int round, CancellationToken ct = default) =>
        Task.FromResult<(PlanExecutionView?, string?)>((null, NotAvailable));
    /// <summary>2026-12-08: the plan's cases that have results (GET drafts/{id}/execution/cases); an empty list where unavailable.</summary>
    Task<(List<string>? Cases, string? Error)> CasesWithResultsAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<(List<string>?, string?)>(([], null));
    /// <summary>2026-12-07: starts the plan's next test round (POST drafts/{id}/execution/rounds).</summary>
    Task<(PlanExecutionView? View, string? Error)> StartRoundAsync(Guid id, StartTestRoundRequest request, CancellationToken ct = default) =>
        Task.FromResult<(PlanExecutionView?, string?)>((null, NotAvailable));
    /// <summary>Moves a planned scenario to another suite, or removes a scenario-only item (POST drafts/{id}/place-scenario).</summary>
    Task<(TestPlanDraft? Plan, string? Error)> PlaceScenarioAsync(Guid id, PlaceScenarioRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    Task<(DuplicatePlanPreview? Preview, string? Error)> DuplicatePreviewAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<(DuplicatePlanPreview?, string?)>((null, NotAvailable));
    Task<(TestPlanDraft? Plan, string? Error)> DuplicateAsync(Guid id, DuplicatePlanRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    Task<(TestPlanDraftSummary? Plan, string? Error)> ArchiveAsync(Guid id, TestPlanLifecycleRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraftSummary?, string?)>((null, NotAvailable));
    /// <summary>Tags a plan Manual, Technical or Both (2026-12-04): which workspace's Testplaner lists it.</summary>
    Task<(TestPlanDraftSummary? Plan, string? Error)> SetKindAsync(Guid id, TestPlanKindRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraftSummary?, string?)>((null, NotAvailable));
    /// <summary>2026-12-09: marks a plan «Automatisert» with its tools (or not).</summary>
    Task<(TestPlanDraftSummary? Plan, string? Error)> SetAutomationAsync(Guid id, TestPlanAutomationRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraftSummary?, string?)>((null, NotAvailable));
    /// <summary>2026-12-09: «Tilbakestill til BirkNext-standard» for a seeded or protected plan (the testers' own cases are kept).</summary>
    Task<(TestPlanResetToDefaultResult? Result, string? Error)> ResetToDefaultAsync(Guid id, TestPlanLifecycleRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanResetToDefaultResult?, string?)>((null, NotAvailable));
    /// <summary>Restores an archived plan to active work.</summary>
    Task<(TestPlanDraftSummary? Plan, string? Error)> UnarchiveAsync(Guid id, TestPlanLifecycleRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraftSummary?, string?)>((null, NotAvailable));
    /// <summary>Deletes an archived plan (logical; needs its name). Null error = deleted.</summary>
    Task<string?> DeleteAsync(Guid id, DeleteTestPlanRequest request, CancellationToken ct = default) => Task.FromResult<string?>(NotAvailable);
    /// <summary>The seeded plans of the project's application and where each one is (2026-12-04).</summary>
    Task<(IReadOnlyList<SeededPlanState>? Plans, string? Error)> SeededPlansAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<SeededPlanState>?, string?)>((null, NotAvailable));
    /// <summary>«Hent på nytt fra BirkNext»: a fresh copy of a deleted seeded plan.</summary>
    Task<(TestPlanDraft? Plan, string? Error)> RefetchSeededPlanAsync(string projectKey, string definitionKey, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    /// <summary>Scenario changes of a new import against the application's previous discovery (runs discovery).</summary>
    Task<(ScenarioChangeSummary? Changes, string? Error)> ChangesAsync(ScenarioDiscoveryRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ScenarioChangeSummary?, string?)>((null, NotAvailable));

    /// <summary>Confirms a linked source scenario as it now stands (POST drafts/{id}/source-links/confirm).</summary>
    Task<(TestPlanDraft? Draft, string? Error)> ConfirmSourceLinkAsync(Guid id, ConfirmSourceLinkRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestPlanDraft?, string?)>((null, NotAvailable));
    // 2026-12-06: the DPIA explorer — the DPIA and risk documents of the project's latest import, and one of them.
    Task<(DpiaSourceList? Sources, string? Error)> DpiaSourcesAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(DpiaSourceList?, string?)>((null, NotAvailable));
    // 2026-12-09 (US 52854 step 3): the GraphQL exposure source checks of the project's import (and the import before it).
    Task<(BirkNext.RuntimeSecurity.GraphQlExposureSourceView? View, string? Error)> GraphQlExposureSourceAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(BirkNext.RuntimeSecurity.GraphQlExposureSourceView?, string?)>((null, NotAvailable));
    Task<(DpiaDocument? Document, string? Error)> DpiaDocumentAsync(string projectKey, string id, CancellationToken ct = default) =>
        Task.FromResult<(DpiaDocument?, string?)>((null, NotAvailable));
    // 2026-12-06: Change Review — reviewed document versions, the testplan cases that use a document, and the DPIA changes (api/change-review).
    Task<(ChangeReviewBaselines? Baselines, string? Error)> ChangeReviewBaselinesAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(ChangeReviewBaselines?, string?)>((null, NotAvailable));
    Task<(ChangeReviewBaselines? Baselines, string? Error)> AcceptReviewedAsync(AcceptDocumentRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ChangeReviewBaselines?, string?)>((null, NotAvailable));
    Task<(List<ChangeReviewCase>? Cases, string? Error)> ChangeReviewCasesAsync(string projectKey, string path, CancellationToken ct = default) =>
        Task.FromResult<(List<ChangeReviewCase>?, string?)>((null, NotAvailable));
    Task<(List<DpiaDocumentChanges>? Changes, string? Error)> DpiaChangesAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(List<DpiaDocumentChanges>?, string?)>((null, NotAvailable));
    Task<(List<DpiaDocumentChanges>? Changes, string? Error)> AcceptDpiaReviewedAsync(AcceptDpiaRequest request, CancellationToken ct = default) =>
        Task.FromResult<(List<DpiaDocumentChanges>?, string?)>((null, NotAvailable));
    // 2026-12-03: screenshots and files on a plan's cases and on its execution (drafts/{id}/attachments).
    Task<(List<PlanAttachmentInfo>? Attachments, string? Error)> PlanAttachmentsAsync(Guid id, string kind, string target, CancellationToken ct = default) =>
        Task.FromResult<(List<PlanAttachmentInfo>?, string?)>((null, NotAvailable));
    Task<(PlanAttachmentInfo? Attachment, string? Error)> AddPlanAttachmentAsync(Guid id, string kind, string target, string fileName, byte[] content, string? label, CancellationToken ct = default) =>
        Task.FromResult<(PlanAttachmentInfo?, string?)>((null, NotAvailable));
    Task<(byte[]? Content, string? Error)> PlanAttachmentContentAsync(Guid id, Guid attachmentId, CancellationToken ct = default) =>
        Task.FromResult<(byte[]?, string?)>((null, NotAvailable));
    Task<(PlanAttachmentInfo? Attachment, string? Error)> WithdrawPlanAttachmentAsync(Guid id, Guid attachmentId, string reason, CancellationToken ct = default) =>
        Task.FromResult<(PlanAttachmentInfo?, string?)>((null, NotAvailable));

    const string NotAvailable = "Project test planning is not available in this host.";
}

public sealed class TestPlanSuggestionsApiService(HttpClient http, LastDiscoveryCache? lastDiscoveries = null, InFlightReads? inFlight = null) : ITestPlanSuggestionsApiService
{
    private const string Base = "api/test-plan-suggestions";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public Task<(TestPlanWorkspace?, string?)> WorkspaceAsync(string? guideKey, CancellationToken ct = default) =>
        Send<TestPlanWorkspace>(() => http.GetAsync(guideKey is null ? Base : $"{Base}?guideKey={Uri.EscapeDataString(guideKey)}", ct), ct);

    public Task<(TestPlanWorkspace?, string?)> SummaryAsync(string? guideKey, CancellationToken ct = default) =>
        Send<TestPlanWorkspace>(() => http.GetAsync(guideKey is null ? $"{Base}/summary" : $"{Base}/summary?guideKey={Uri.EscapeDataString(guideKey)}", ct), ct);

    public Task<(TestPlanDraft?, string?)> DraftAsync(Guid id, CancellationToken ct = default) => Send<TestPlanDraft>(() => http.GetAsync($"{Base}/drafts/{id}", ct), ct);
    public Task<(List<TestPlanRevisionSummary>?, string?)> RevisionsAsync(Guid id, CancellationToken ct = default) =>
        Send<List<TestPlanRevisionSummary>>(() => http.GetAsync($"{Base}/drafts/{id}/revisions", ct), ct);
    public Task<(TestPlanDraft?, string?)> RevisionAsync(Guid id, int revision, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.GetAsync($"{Base}/drafts/{id}/revisions/{revision}", ct), ct);
    public Task<(TestPlanDraft?, string?)> RestoreRevisionAsync(Guid id, int baseRevision, int revision, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/restore", new RestoreTestPlanRevisionRequest(baseRevision, revision), ct), ct);

    public Task<(TestPlanDraft?, string?)> CreateAsync(CreateTestPlanDraftRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> SaveAsync(Guid id, SaveTestPlanDraftRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PutAsJsonAsync($"{Base}/drafts/{id}", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> ReviewAsync(Guid id, ReviewTestCaseRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/review", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> RefreshAsync(Guid id, int baseRevision, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsync($"{Base}/drafts/{id}/refresh?baseRevision={baseRevision}", null, ct), ct);

    public Task<(SaveTestPlanSnapshotResult?, string?)> SaveSnapshotAsync(Guid id, SaveTestPlanSnapshotRequest request, CancellationToken ct = default) =>
        Send<SaveTestPlanSnapshotResult>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/snapshots", request, Json, ct), ct);

    public Task<(TestPlanSnapshot?, string?)> SnapshotAsync(Guid id, CancellationToken ct = default) => Send<TestPlanSnapshot>(() => http.GetAsync($"{Base}/snapshots/{id}", ct), ct);

    public Task<(DeliveryComparison?, string?)> CompareAsync(Guid from, Guid to, CancellationToken ct = default) =>
        Send<DeliveryComparison>(() => http.GetAsync($"{Base}/compare?from={from}&to={to}", ct), ct);

    public Task<(TestPlanExport?, string?)> ExportAsync(Guid snapshotId, CancellationToken ct = default) =>
        Send<TestPlanExport>(() => http.GetAsync($"{Base}/snapshots/{snapshotId}/export", ct), ct);

    public Task<(RequirementCoverageView?, string?)> RequirementCoverageAsync(string scope, CancellationToken ct = default, bool rows = true) =>
        Send<RequirementCoverageView>(() => http.GetAsync($"{Base}/requirement-coverage?scope={Uri.EscapeDataString(scope)}{(rows ? "" : "&rows=false")}", ct), ct);

    public Task<(TestPlanWorkspace?, string?)> ProjectAsync(string projectKey, string? environmentId, CancellationToken ct = default) =>
        Send<TestPlanWorkspace>(() => http.GetAsync($"{Base}/project?projectKey={Uri.EscapeDataString(projectKey)}{(string.IsNullOrWhiteSpace(environmentId) ? "" : "&environmentId=" + Uri.EscapeDataString(environmentId))}", ct), ct);

    public Task<(ScenarioDiscoveryResult?, string?)> DiscoverAsync(ScenarioDiscoveryRequest request, CancellationToken ct = default) =>
        Send<ScenarioDiscoveryResult>(() => http.PostAsJsonAsync($"{Base}/discover", request, Json, ct), ct);

    public Task<(ScenarioSearchPage?, string?)> SearchDiscoveryAsync(string projectKey, string? scope, string query, int skip, int take, ScenarioSearchFilter? filter = null, CancellationToken ct = default) =>
        Send<ScenarioSearchPage>(() => http.GetAsync($"{Base}/discover/search?projectKey={Uri.EscapeDataString(projectKey)}{(scope is { } sc ? $"&scope={Uri.EscapeDataString(sc)}" : "")}&q={Uri.EscapeDataString(query)}&skip={skip}&take={take}{FilterQuery(filter)}", ct), ct);

    private static string FilterQuery(ScenarioSearchFilter? f)
    {
        if (f is null || f.IsEmpty && !f.ClassifiableOnly) return "";
        static string P(string name, string? value) => value is null ? "" : $"&{name}={Uri.EscapeDataString(value)}";
        return P("area", f.Area) + P("type", f.Type) + P("story", f.Story) + P("requirement", f.Requirement) + P("priority", f.Priority) + P("level", f.TestLevel)
            + P("module", f.Module) + P("system", f.System) + (f.ClassifiableOnly ? "&plannable=true" : "");
    }

    public Task<(List<DiscoveredScenario>?, string?)> DiscoveryCandidatesAsync(string projectKey, string? scope, IReadOnlyCollection<string> ids, CancellationToken ct = default) =>
        ids.Count == 0 ? Task.FromResult<(List<DiscoveredScenario>?, string?)>(([], null))
        : Send<List<DiscoveredScenario>>(() => http.GetAsync($"{Base}/discover/candidates?projectKey={Uri.EscapeDataString(projectKey)}{(scope is { } sc ? $"&scope={Uri.EscapeDataString(sc)}" : "")}{string.Concat(ids.Take(200).Select(i => "&id=" + Uri.EscapeDataString(i)))}", ct), ct);

    public Task<(ScenarioDiscoveryResult?, string?)> LastDiscoveryAsync(string projectKey, Guid? snapshotId, string? scope = null, CancellationToken ct = default) =>
        LastAsync(projectKey, snapshotId, scope, null, ct);

    public Task<(ScenarioDiscoveryResult?, string?)> TechnicalDiscoveryAsync(string projectKey, Guid? snapshotId, CancellationToken ct = default) =>
        LastAsync(projectKey, snapshotId, null, "technical", ct);

    public Task<(ScenarioDiscoveryResult?, string?)> ManualE2EDiscoveryAsync(string projectKey, Guid? snapshotId, CancellationToken ct = default) =>
        LastAsync(projectKey, snapshotId, null, "manual-e2e", ct);

    public Task<(ScenarioBrowserPresentation.CountResponse?, string?)> DiscoveryCountsAsync(ScenarioBrowserPresentation.CountRequest request, CancellationToken ct = default) =>
        Send<ScenarioBrowserPresentation.CountResponse>(() => http.PostAsJsonAsync($"{Base}/discover/counts", request, Json, ct), ct);

    public Task<(ScenarioBrowserPresentation.QueryResponse?, string?)> QueryDiscoveryAsync(ScenarioBrowserPresentation.QueryRequest request, CancellationToken ct = default) =>
        Send<ScenarioBrowserPresentation.QueryResponse>(() => http.PostAsJsonAsync($"{Base}/discover/query", request, Json, ct), ct);

    /// <summary>2026-12-15 (request burst): the dashboard's discovery check and its manual E2E population ask for the same stored discovery at
    /// the same time; identical reads under way share one request (<see cref="InFlightReads"/>).</summary>
    private Task<(ScenarioDiscoveryResult?, string?)> LastAsync(string projectKey, Guid? snapshotId, string? scope, string? focus, CancellationToken ct)
    {
        // compact=true: stories and existing tests are sent once and expanded here (ScenarioDiscoveryWire; ~half the bytes on M2LB).
        var url = $"{Base}/discover/last?projectKey={Uri.EscapeDataString(projectKey)}{(snapshotId is { } id ? $"&snapshotId={id}" : "")}{(scope is { } sc ? $"&scope={Uri.EscapeDataString(sc)}" : "")}{(focus is null ? "" : $"&focus={focus}")}&compact=true";
        var key = LastDiscoveryCache.KeyOf(projectKey, snapshotId, focus is null ? scope : $"{scope}|focus:{focus}");
        return inFlight is null ? LastCoreAsync(url, key, ct) : Joined(inFlight.Share("GET " + url, () => LastCoreAsync(url, key, CancellationToken.None)), ct);
    }

    /// <summary>A caller that stops waiting gets what a cancelled request of its own gave; the shared request goes on for the others.</summary>
    private static async Task<(T?, string?)> Joined<T>(Task<(T?, string?)> shared, CancellationToken ct)
    {
        try { return await shared.WaitAsync(ct); }
        catch (OperationCanceledException) { return (default, "Test Plan Suggestions is not reachable."); }
    }

    private async Task<(ScenarioDiscoveryResult?, string?)> LastCoreAsync(string url, string key, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            // Revalidate the result already parsed in this session: 304 = byte-identical, reuse it (see LastDiscoveryCache).
            ScenarioDiscoveryResult? cached = null;
            if (lastDiscoveries is not null && lastDiscoveries.TryGet(key, out var etag, out var held))
            {
                cached = held;
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            }
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified && cached is not null) return (cached, null);
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent) { lastDiscoveries?.Remove(key); return (null, null); }
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<ScenarioDiscoveryResult>(Json, ct) is { } read ? ScenarioDiscoveryWire.Expand(read) : null;
                if (lastDiscoveries is not null)
                {
                    if (result is not null && response.Headers.ETag?.Tag is { Length: > 0 } tag) lastDiscoveries.Set(key, tag, result);
                    else lastDiscoveries.Remove(key);
                }
                return (result, null);
            }
            lastDiscoveries?.Remove(key);
            return (null, $"The last discovery could not be read (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return (null, "Test Plan Suggestions is not reachable.");
        }
    }

    public Task<(BirkNext.RuntimeSecurity.GraphQlExposureSourceView?, string?)> GraphQlExposureSourceAsync(string projectKey, CancellationToken ct = default) =>
        Send<BirkNext.RuntimeSecurity.GraphQlExposureSourceView>(() => http.GetAsync($"{Base}/graphql-exposure?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);

    public Task<(DpiaSourceList?, string?)> DpiaSourcesAsync(string projectKey, CancellationToken ct = default) =>
        Send<DpiaSourceList>(() => http.GetAsync($"{Base}/dpia?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);

    public Task<(DpiaDocument?, string?)> DpiaDocumentAsync(string projectKey, string id, CancellationToken ct = default) =>
        Send<DpiaDocument>(() => http.GetAsync($"{Base}/dpia/document?projectKey={Uri.EscapeDataString(projectKey)}&id={Uri.EscapeDataString(id)}", ct), ct);

    private const string ChangeReviewBase = "api/change-review";

    public Task<(ChangeReviewBaselines?, string?)> ChangeReviewBaselinesAsync(string projectKey, CancellationToken ct = default) =>
        Send<ChangeReviewBaselines>(() => http.GetAsync($"{ChangeReviewBase}/baselines?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);

    public Task<(ChangeReviewBaselines?, string?)> AcceptReviewedAsync(AcceptDocumentRequest request, CancellationToken ct = default) =>
        Send<ChangeReviewBaselines>(() => http.PostAsJsonAsync($"{ChangeReviewBase}/accept", request, Json, ct), ct);

    public Task<(List<ChangeReviewCase>?, string?)> ChangeReviewCasesAsync(string projectKey, string path, CancellationToken ct = default) =>
        Send<List<ChangeReviewCase>>(() => http.GetAsync($"{ChangeReviewBase}/cases?projectKey={Uri.EscapeDataString(projectKey)}&path={Uri.EscapeDataString(path)}", ct), ct);

    public Task<(List<DpiaDocumentChanges>?, string?)> DpiaChangesAsync(string projectKey, CancellationToken ct = default) =>
        Send<List<DpiaDocumentChanges>>(() => http.GetAsync($"{ChangeReviewBase}/dpia?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);

    public Task<(List<DpiaDocumentChanges>?, string?)> AcceptDpiaReviewedAsync(AcceptDpiaRequest request, CancellationToken ct = default) =>
        Send<List<DpiaDocumentChanges>>(() => http.PostAsJsonAsync($"{ChangeReviewBase}/dpia/accept", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> ConfirmSourceLinkAsync(Guid id, ConfirmSourceLinkRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/source-links/confirm", request, Json, ct), ct);

    public Task<(List<PlanAttachmentInfo>?, string?)> PlanAttachmentsAsync(Guid id, string kind, string target, CancellationToken ct = default) =>
        Send<List<PlanAttachmentInfo>>(() => http.GetAsync($"{Base}/drafts/{id}/attachments?kind={Uri.EscapeDataString(kind)}&target={Uri.EscapeDataString(target)}", ct), ct);

    public Task<(PlanAttachmentInfo?, string?)> AddPlanAttachmentAsync(Guid id, string kind, string target, string fileName, byte[] content, string? label, CancellationToken ct = default) =>
        Send<PlanAttachmentInfo>(() =>
        {
            var form = new MultipartFormDataContent
            {
                { new ByteArrayContent(content), "file", fileName }, { new StringContent(kind), "kind" }, { new StringContent(target), "target" },
            };
            if (!string.IsNullOrWhiteSpace(label)) form.Add(new StringContent(label), "label");
            return http.PostAsync($"{Base}/drafts/{id}/attachments", form, ct);
        }, ct);

    public async Task<(byte[]?, string?)> PlanAttachmentContentAsync(Guid id, Guid attachmentId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"{Base}/drafts/{id}/attachments/{attachmentId}", ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadAsByteArrayAsync(ct), null);
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
            return (null, message ?? $"Filen kunne ikke hentes (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (null, "Filen kunne ikke hentes."); }
    }

    public Task<(PlanAttachmentInfo?, string?)> WithdrawPlanAttachmentAsync(Guid id, Guid attachmentId, string reason, CancellationToken ct = default) =>
        Send<PlanAttachmentInfo>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/attachments/{attachmentId}/withdraw", new WithdrawAttachmentRequest(reason), Json, ct), ct);

    public Task<(PlanExecutionView?, string?)> ExecutionAsync(Guid id, CancellationToken ct = default) =>
        Send<PlanExecutionView>(() => http.GetAsync($"{Base}/drafts/{id}/execution", ct), ct);

    public Task<(PlanExecutionView?, string?)> RecordResultAsync(Guid id, RecordScenarioResultRequest request, CancellationToken ct = default) =>
        Send<PlanExecutionView>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/execution", request, Json, ct), ct);

    public Task<(PlanExecutionView?, string?)> ExecutionRoundAsync(Guid id, int round, CancellationToken ct = default) =>
        Send<PlanExecutionView>(() => http.GetAsync($"{Base}/drafts/{id}/execution?round={round}", ct), ct);

    public Task<(List<string>?, string?)> CasesWithResultsAsync(Guid id, CancellationToken ct = default) =>
        Send<List<string>>(() => http.GetAsync($"{Base}/drafts/{id}/execution/cases", ct), ct);

    public Task<(PlanExecutionView?, string?)> StartRoundAsync(Guid id, StartTestRoundRequest request, CancellationToken ct = default) =>
        Send<PlanExecutionView>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/execution/rounds", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> PlaceScenarioAsync(Guid id, PlaceScenarioRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/place-scenario", request, Json, ct), ct);

    public Task<(DuplicatePlanPreview?, string?)> DuplicatePreviewAsync(Guid id, CancellationToken ct = default) =>
        Send<DuplicatePlanPreview>(() => http.GetAsync($"{Base}/drafts/{id}/duplicate-preview", ct), ct);

    public Task<(TestPlanDraft?, string?)> DuplicateAsync(Guid id, DuplicatePlanRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/duplicate", request, Json, ct), ct);

    public Task<(TestPlanDraftSummary?, string?)> ArchiveAsync(Guid id, TestPlanLifecycleRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraftSummary>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/archive", request, Json, ct), ct);

    public Task<(TestPlanDraftSummary?, string?)> SetKindAsync(Guid id, TestPlanKindRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraftSummary>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/kind", request, Json, ct), ct);

    public Task<(TestPlanDraftSummary?, string?)> SetAutomationAsync(Guid id, TestPlanAutomationRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraftSummary>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/automation", request, Json, ct), ct);

    public Task<(TestPlanResetToDefaultResult?, string?)> ResetToDefaultAsync(Guid id, TestPlanLifecycleRequest request, CancellationToken ct = default) =>
        Send<TestPlanResetToDefaultResult>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/reset-to-default", request, Json, ct), ct);

    public Task<(TestPlanDraftSummary?, string?)> UnarchiveAsync(Guid id, TestPlanLifecycleRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraftSummary>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/unarchive", request, Json, ct), ct);

    public async Task<(IReadOnlyList<SeededPlanState>?, string?)> SeededPlansAsync(string projectKey, CancellationToken ct = default)
    {
        var (plans, error) = await Send<List<SeededPlanState>>(() => http.GetAsync($"{Base}/project/seeded-plans?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);
        return (plans, error);
    }

    public Task<(TestPlanDraft?, string?)> RefetchSeededPlanAsync(string projectKey, string definitionKey, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsync($"{Base}/project/seeded-plans/{Uri.EscapeDataString(definitionKey)}/refetch?projectKey={Uri.EscapeDataString(projectKey)}", null, ct), ct);

    public async Task<string?> DeleteAsync(Guid id, DeleteTestPlanRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/drafts/{id}/delete", request, Json, ct);
            if (response.IsSuccessStatusCode) return null;
            if ((int)response.StatusCode is 401 or 403) return "Du har ikke tilgang til å slette planer.";
            try { return (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { return $"Slettingen feilet (HTTP {(int)response.StatusCode})."; }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return "Test Plan Suggestions is not reachable."; }
    }

    public Task<(ScenarioChangeSummary?, string?)> ChangesAsync(ScenarioDiscoveryRequest request, CancellationToken ct = default) =>
        Send<ScenarioChangeSummary>(() => http.PostAsJsonAsync($"{Base}/discover/changes", request, Json, ct), ct);

    public Task<(PlanImpactAnalysis?, string?)> ImpactAsync(Guid id, CancellationToken ct = default) =>
        Send<PlanImpactAnalysis>(() => http.GetAsync($"{Base}/drafts/{id}/impact", ct), ct);

    public Task<(TestPlanDraft?, string?)> ResolveConflictAsync(Guid id, ResolveConflictRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/resolve-conflict", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> CreateProjectAsync(CreateProjectTestPlanRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/project-drafts", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> AddManualCaseAsync(Guid id, AddManualTestCaseRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/manual-cases", request, Json, ct), ct);

    public Task<(List<TestCaseVariantProposal>?, string?)> VariantsAsync(Guid id, string scenarioKey, CancellationToken ct = default) =>
        Send<List<TestCaseVariantProposal>>(() => http.GetAsync($"{Base}/drafts/{id}/variants?scenario={Uri.EscapeDataString(scenarioKey)}", ct), ct);

    public async Task<TranslationAvailability> TranslationAsync(CancellationToken ct = default)
    {
        var (availability, error) = await Send<TranslationAvailability>(() => http.GetAsync($"{Base}/translation", ct), ct);
        return availability ?? new TranslationAvailability(false, null, error ?? "Whether translation is available could not be read. You can write the Norwegian text by hand.");
    }

    public Task<(TestPlanDraft?, string?)> ExcludeScenarioAsync(Guid id, ExcludeScenarioRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/exclude-scenario", request, Json, ct), ct);

    /// <summary>
    /// 2026-12-07 (perf: /technical-testing downloaded and parsed the same 1.3 MB overview three times, once per panel): callers that ask
    /// while a request for the same project is running share it. Nothing is kept after it completes, so no caller ever sees stale numbers.
    /// </summary>
    /// <summary>
    /// The project overview (1+ MB), shared by every panel that asks for it at about the same time (2026-12-07): Teknisk testing's dashboard, work
    /// list and release panel asked one after another and the browser downloaded and parsed it three times. A request under way is shared; a
    /// finished one is reused for <see cref="OverviewReuse"/> while no write has gone through any client of the app since it began
    /// (<see cref="ApiWriteEpoch"/>), and never when it failed. Static: typed clients are a new instance per component.
    /// </summary>
    public Task<(ManualTestingOverview?, string?)> OverviewAsync(string projectKey, CancellationToken ct = default)
    {
        if (!ApiWriteEpoch.Tracking)
            return Send<ManualTestingOverview>(() => http.GetAsync($"{Base}/project/overview?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);
        Task<(ManualTestingOverview?, string?)> shared;
        lock (OverviewShared)
        {
            var now = DateTime.UtcNow;
            if (!OverviewShared.TryGetValue(projectKey, out var known) || known.Epoch != ApiWriteEpoch.Current
                || known.Task.IsCompleted && (known.Task.Result.Item1 is null || now - known.Started > OverviewReuse))
            {
                var epoch = ApiWriteEpoch.Current;
                var task = Send<ManualTestingOverview>(() => http.GetAsync($"{Base}/project/overview?projectKey={Uri.EscapeDataString(projectKey)}", CancellationToken.None), CancellationToken.None);
                known = new(task, epoch, now);
                OverviewShared[projectKey] = known;
            }
            shared = known.Task;
        }
        return ct.CanBeCanceled ? WaitShared(shared, ct) : shared;
    }

    internal static readonly TimeSpan OverviewReuse = TimeSpan.FromSeconds(10);
    private sealed record SharedOverview(Task<(ManualTestingOverview?, string?)> Task, int Epoch, DateTime Started);
    private static readonly Dictionary<string, SharedOverview> OverviewShared = new(StringComparer.Ordinal);

    // A caller that gives up gets what Send gave a cancelled request before; the shared request keeps going for the others.
    private static async Task<(ManualTestingOverview?, string?)> WaitShared(Task<(ManualTestingOverview?, string?)> shared, CancellationToken ct)
    {
        try { return await shared.WaitAsync(ct); }
        catch (OperationCanceledException) { return (default, "Test Plan Suggestions is not reachable."); }
    }

    public Task<(SuggestedPlanPreview?, string?)> SuggestPlanAsync(SuggestPlanRequest request, CancellationToken ct = default) =>
        Send<SuggestedPlanPreview>(() => http.PostAsJsonAsync($"{Base}/project/suggest-plan", request, Json, ct), ct);

    public Task<(List<ApiTestPlanView>?, string?)> ApiTestPlansAsync(string? projectKey, CancellationToken ct = default) =>
        Send<List<ApiTestPlanView>>(() => http.GetAsync($"{Base}/api-test-plans" + (string.IsNullOrWhiteSpace(projectKey) ? "" : $"?projectKey={Uri.EscapeDataString(projectKey)}"), ct), ct);

    /// <summary>2026-12-15 (request burst): identical reads under way share one request (<see cref="InFlightReads"/>); none is kept after it answered.</summary>
    public Task<(E2EPlanCounts?, string?)> E2EPlanCountsAsync(string projectKey, CancellationToken ct = default)
    {
        var url = $"{Base}/project/e2e-plan-counts?projectKey={Uri.EscapeDataString(projectKey)}";
        return inFlight is null ? Send<E2EPlanCounts>(() => http.GetAsync(url, ct), ct)
            : Joined(inFlight.Share("GET " + url, () => Send<E2EPlanCounts>(() => http.GetAsync(url, CancellationToken.None), CancellationToken.None)), ct);
    }

    public Task<(List<FindingOriginLink>?, string?)> FindingOriginsAsync(string projectKey, CancellationToken ct = default) =>
        Send<List<FindingOriginLink>>(() => http.GetAsync($"{Base}/project/finding-origins?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);

    public Task<(UserStoryStatusView?, string?)> StoryStatusAsync(string projectKey, string? specificationPath, CancellationToken ct = default) =>
        Send<UserStoryStatusView>(() => http.GetAsync($"{Base}/project/story-status?projectKey={Uri.EscapeDataString(projectKey)}&compact=true"
            + (string.IsNullOrWhiteSpace(specificationPath) ? "" : $"&specificationPath={Uri.EscapeDataString(specificationPath)}"), ct), ct);

    public Task<(UserStoryStatusView?, string?)> StoryDetailAsync(string projectKey, string? specificationPath, string storyKey, CancellationToken ct = default) =>
        Send<UserStoryStatusView>(() => http.GetAsync($"{Base}/project/story-status?projectKey={Uri.EscapeDataString(projectKey)}&storyKey={Uri.EscapeDataString(storyKey)}"
            + (string.IsNullOrWhiteSpace(specificationPath) ? "" : $"&specificationPath={Uri.EscapeDataString(specificationPath)}"), ct), ct);

    public Task<(UserStoryImplementationStatus?, string?)> ConfirmStoryAsync(ConfirmUserStoryRequest request, CancellationToken ct = default) =>
        Send<UserStoryImplementationStatus>(() => http.PostAsJsonAsync($"{Base}/project/story-status/confirm", request, Json, ct), ct);

    public Task<(List<TestPlanTemplate>?, string?)> TemplatesAsync(bool includeArchived = false, CancellationToken ct = default) =>
        Send<List<TestPlanTemplate>>(() => http.GetAsync($"{Base}/templates?includeArchived={(includeArchived ? "true" : "false")}", ct), ct);

    public Task<(TestPlanTemplate?, string?)> CreateTemplateAsync(SaveTestPlanTemplateRequest request, CancellationToken ct = default) =>
        Send<TestPlanTemplate>(() => http.PostAsJsonAsync($"{Base}/templates", request, Json, ct), ct);

    public Task<(TestPlanTemplate?, string?)> UpdateTemplateAsync(string id, SaveTestPlanTemplateRequest request, CancellationToken ct = default) =>
        Send<TestPlanTemplate>(() => http.PutAsJsonAsync($"{Base}/templates/{Uri.EscapeDataString(id)}", request, Json, ct), ct);

    public Task<(TestPlanTemplate?, string?)> TemplateActionAsync(string id, TemplateAction action, CancellationToken ct = default) =>
        Send<TestPlanTemplate>(() => http.PostAsync($"{Base}/templates/{Uri.EscapeDataString(id)}/{action}", null, ct), ct);

    public Task<(ManualTestingDashboardSettings?, string?)> DashboardSettingsAsync(CancellationToken ct = default) =>
        Send<ManualTestingDashboardSettings>(() => http.GetAsync($"{Base}/dashboard-settings", ct), ct);

    public Task<(ManualTestingDashboardSettings?, string?)> SaveDashboardSettingsAsync(SaveManualTestingDashboardSettingsRequest request, CancellationToken ct = default) =>
        Send<ManualTestingDashboardSettings>(() => http.PutAsJsonAsync($"{Base}/dashboard-settings", request, Json, ct), ct);

    public async Task<(ScenarioClassificationSettings?, string?)> ClassificationAsync(string projectKey, CancellationToken ct = default)
    {
        // 204 = a host without the setting: (null, null), the earlier behaviour.
        try
        {
            using var response = await http.GetAsync($"{Base}/classification?projectKey={Uri.EscapeDataString(projectKey)}", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return (null, null);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<ScenarioClassificationSettings>(Json, ct), null);
            return (null, $"The classification settings could not be read (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return (null, "Test Plan Suggestions is not reachable.");
        }
    }

    public Task<(ScenarioClassificationSettings?, string?)> SaveClassificationAsync(SaveScenarioClassificationRequest request, CancellationToken ct = default) =>
        Send<ScenarioClassificationSettings>(() => http.PutAsJsonAsync($"{Base}/classification", request, Json, ct), ct);

    public async Task<Dictionary<string, ScenarioTestKind>> ProjectKindDecisionsAsync(string projectKey, CancellationToken ct = default)
    {
        // Unreachable or refused: none (the page then applies only the open specification's choices; the server's figures still apply them).
        var (decisions, _) = await Send<Dictionary<string, ScenarioTestKind>>(() => http.GetAsync($"{Base}/classification/kind-decisions?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);
        return decisions is null ? new(StringComparer.Ordinal) : new(decisions, StringComparer.Ordinal);
    }

    public Task<(ScenarioClassificationStatus?, string?)> ClassificationStatusAsync(string projectKey, CancellationToken ct = default) =>
        Send<ScenarioClassificationStatus>(() => http.GetAsync($"{Base}/classification/status?projectKey={Uri.EscapeDataString(projectKey)}", ct), ct);

    public Task<(ScenarioClassificationPreview?, string?)> ClassificationPreviewAsync(ScenarioClassificationPreviewRequest request, CancellationToken ct = default) =>
        Send<ScenarioClassificationPreview>(() => http.PostAsJsonAsync($"{Base}/classification/preview", request, Json, ct), ct);

    public Task<(ProtectedPlanSharingView?, string?)> ProtectedPlanSharingAsync(CancellationToken ct = default) =>
        Send<ProtectedPlanSharingView>(() => http.GetAsync($"{Base}/protected-plans/sharing", ct), ct);

    public Task<(ProtectedPlanSharingView?, string?)> SaveProtectedPlanSharingAsync(SaveProtectedPlanSharingRequest request, CancellationToken ct = default) =>
        Send<ProtectedPlanSharingView>(() => http.PutAsJsonAsync($"{Base}/protected-plans/sharing", request, Json, ct), ct);

    public Task<(ProtectedPlanImportResult?, string?)> ImportProtectedPlanAsync(ImportProtectedPlanRequest request, CancellationToken ct = default) =>
        Send<ProtectedPlanImportResult>(() => http.PostAsJsonAsync($"{Base}/protected-plans/import", request, Json, ct), ct);

    public Task<(TestPlanDraft?, string?)> SetSharingAsync(Guid id, ShareTestPlanRequest request, CancellationToken ct = default) =>
        Send<TestPlanDraft>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/sharing", request, Json, ct), ct);

    public Task<(TestPlanJsonExport?, string?)> ExportJsonAsync(Guid id, CancellationToken ct = default) =>
        Send<TestPlanJsonExport>(() => http.GetAsync($"{Base}/drafts/{id}/export-json", ct), ct);
    public Task<(SharedPlanImportPreview?, string?)> ImportSharedPlanAsync(ImportSharedPlanRequest request, CancellationToken ct = default) =>
        Send<SharedPlanImportPreview>(() => http.PostAsJsonAsync($"{Base}/shared-plans/import", request, Json, ct), ct);

    public Task<(TranslateScenarioResult?, string?)> TranslateAllAsync(Guid id, TranslatePlanRequest request, CancellationToken ct = default) =>
        Send<TranslateScenarioResult>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/translate-all", request, Json, ct), ct);

    public Task<(TranslateScenarioResult?, string?)> TranslateAsync(Guid id, TranslateScenarioRequest request, CancellationToken ct = default) =>
        Send<TranslateScenarioResult>(() => http.PostAsJsonAsync($"{Base}/drafts/{id}/translate", request, Json, ct), ct);

    public Task<(ScenarioWorkQueueView?, string?)> WorkQueuesAsync(string projectKey, string? discoveryId, CancellationToken ct = default) =>
        Send<ScenarioWorkQueueView>(() => http.GetAsync($"{Base}/project/work-queues?projectKey={Uri.EscapeDataString(projectKey)}{(discoveryId is { Length: > 0 } d ? $"&discoveryId={Uri.EscapeDataString(d)}" : "")}", ct), ct);

    public Task<(StoryGroupingDocument?, string?)> StoryGroupingAsync(string projectKey, string specificationPath, CancellationToken ct = default) =>
        SendGrouping(() => http.GetAsync($"{Base}/story-grouping?projectKey={Uri.EscapeDataString(projectKey)}&specificationPath={Uri.EscapeDataString(specificationPath)}", ct), read: true, ct);

    public Task<(StoryGroupingDocument?, string?)> ApplyStoryGroupingAsync(string projectKey, string specificationPath, StoryGroupingChangeRequest request, CancellationToken ct = default) =>
        SendGrouping(() => http.PostAsJsonAsync($"{Base}/story-grouping?projectKey={Uri.EscapeDataString(projectKey)}&specificationPath={Uri.EscapeDataString(specificationPath)}", request, Json, ct), read: false, ct);

    /// <summary>
    /// Grouping calls with the tester's language and the truth about what happened (2026-11-25): a refused change names why (duplicate name, stale
    /// revision, permission) and says nothing was saved; an unreachable or failing service never looks like success. The server's own message
    /// (<c>message</c>, else <c>error</c>) is shown when it gives one.
    /// </summary>
    private static async Task<(StoryGroupingDocument? Value, string? Error)> SendGrouping(Func<Task<HttpResponseMessage>> call, bool read, CancellationToken ct)
    {
        var nothing = read ? "" : " Ingenting er lagret.";
        try
        {
            using var response = await call();
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<StoryGroupingDocument>(Json, ct), null);
            if ((int)response.StatusCode is 401 or 403) return (null, (read ? "Du har ikke tilgang til grupperingen." : "Du har ikke tilgang til å endre grupperingen.") + nothing);
            string? message = null;
            try
            {
                var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
                message = body.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()
                    : body.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { }
            if (message is not null) return (null, message.Contains("ingenting", StringComparison.OrdinalIgnoreCase) || read ? message : message + nothing);
            return (null, (int)response.StatusCode >= 500
                ? (read ? "Grupperingen kunne ikke leses (serverfeil)." : "Grupperingen kunne ikke lagres (serverfeil).") + nothing + " Prøv igjen."
                : $"Forespørselen ble avvist (HTTP {(int)response.StatusCode}).{nothing}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return (null, (read ? "Grupperingstjenesten svarer ikke." : "Grupperingstjenesten svarte ikke. Endringen er kanskje ikke lagret; «Prøv igjen» lagrer den bare én gang.") + (read ? " Prøv igjen." : ""));
        }
    }

    public Task<(PreparedCaseTraceView?, string?)> PreparedCaseTraceAsync(string projectKey, PreparedCaseTraceRequest request, CancellationToken ct = default) =>
        Send<PreparedCaseTraceView>(() => http.PostAsJsonAsync($"{Base}/project/traceability?projectKey={Uri.EscapeDataString(projectKey)}", request, Json, ct), ct);

    private static async Task<(T? Value, string? Error)> Send<T>(Func<Task<HttpResponseMessage>> call, CancellationToken ct)
    {
        try
        {
            using var response = await call();
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<T>(Json, ct), null);
            if ((int)response.StatusCode is 401 or 403) return (default, "You do not have permission to change Test Plan proposals.");
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
            return (default, message ?? $"The request failed (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return (default, "Test Plan Suggestions is not reachable.");
        }
    }
}
