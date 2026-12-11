using BirkNext.ApiReview;
using BirkNext.Applicability;
using BirkNext.CriticalE2E;
using BirkNext.PerformanceTests;
using BirkNext.Integrations;
using BirkNext.TechnicalHistory;
using BirkNext.Technology;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using Microsoft.JSInterop;
using TT = BirkNext.Web.Services.TechnicalTestingPresentation;

namespace BirkNext.Web.Services;

/// <summary>
/// The context every Technical Testing page reads, from the authorities the specialist modules already use: the selected project (shared
/// workspace projection), its source snapshot (project evidence), the active Target Environment, Technology Coverage applicability, and the
/// stored results of Frontend Quality Review and API Quality Review (this browser), Integration Quality Review, performance runs and Critical E2E
/// flows (backend stores). Only stored state is read: nothing contacts a target, probes a provider or starts a check. A missing service or a
/// failed read leaves that area's part empty with the reason, never "none".
/// </summary>
public sealed class TechnicalTestingWorkspace(IServiceProvider services)
{
    public sealed record Snapshot(TT.Facts Facts, Guid? SnapshotId, string? EnvironmentId, int? TestDataAssets);

    private T? Get<T>() where T : class => services.GetService(typeof(T)) as T;

    /// <param name="steps">2026-12-07: the page's loading steps — each part of the load is reported as it runs.</param>
    public async Task<Snapshot> LoadAsync(CancellationToken ct = default, LoadingSteps? steps = null)
    {
        steps?.Start("tt-project", "Henter valgt prosjekt og testmiljø");
        var (key, name) = await ProjectAsync();
        FrontendAnalysisProfile? profile = null;
        if (Get<IFrontendAnalysisContextFactory>() is { } contexts)
            try
            {
                var context = await contexts.GetActiveContextAsync();
                profile = context.ActiveTargetError is null && context.ActiveProfile is { Id.Length: > 0 } active ? active : null;
            }
            catch (InvalidOperationException) { }
        var (snapshotId, basis) = ManualTestingWorkspace.ResolveSnapshot(services);
        if (key is null)
            return new(new(null, null, profile?.Name, profile?.TargetUrl, basis, [.. TT.Areas.Select(a => new AreaFacts(a, null, [], [], []))]), snapshotId, profile?.Id, null);

        // The same project ↔ environment rule as Integration Testing: an environment bound to another project contributes no results here.
        var resolution = ProjectEnvironmentResolution.Resolve(key, profile, Get<IFrontendAnalysisSettingsService>()?.Settings?.Profiles ?? []);
        var notice = resolution.State is ProjectEnvironmentResolution.State.Unbound or ProjectEnvironmentResolution.State.OtherProject ? resolution.Notice : null;
        var activeName = profile?.Name;
        if (resolution.State == ProjectEnvironmentResolution.State.OtherProject) profile = null;

        steps?.Start("tt-applicability", "Sjekker hvilke tekniske områder som gjelder");
        var (reviews, applicabilityError) = await ApplicabilityAsync(profile, snapshotId, ct);
        ReviewApplicability? For(TechnicalArea a) => reviews?.GetValueOrDefault(TT.ReviewId(a));

        var targetGaps = new List<string>();
        if (resolution.State == ProjectEnvironmentResolution.State.OtherProject) targetGaps.Add($"Testmiljøet {activeName} tilhører et annet prosjekt. Bytt til et testmiljø som er knyttet til dette prosjektet i Target Environments.");
        else if (profile is null) targetGaps.Add("Ingen testmiljø er aktivt.");
        else if (string.IsNullOrWhiteSpace(profile.TargetUrl)) targetGaps.Add($"Testmiljøet {profile.Name} har ingen mål-URL.");

        var areas = new List<AreaFacts>();
        steps?.Start("tt-frontend", "Leser frontend-resultatene");
        areas.Add(await FrontendAsync(key, profile, For(TechnicalArea.Frontend), targetGaps, ct));
        steps?.Start("tt-api", "Leser API-resultatene og kontraktene");
        areas.Add(await ApiAsync(key, profile, For(TechnicalArea.Api), targetGaps, snapshotId, ct));
        steps?.Start("tt-integration", "Leser integrasjonsresultatene");
        areas.Add(await IntegrationAsync(key, profile, For(TechnicalArea.Integration), ct));
        steps?.Start("tt-performance", "Leser ytelsesresultatene");
        areas.Add(await PerformanceAsync(profile, For(TechnicalArea.Performance), targetGaps, snapshotId, ct));
        // Critical E2E is not a Technical Testing area (product decision 2026-11-30); its module is read on its own pages only.
        steps?.Start("tt-found", "Teller funnet teknisk arbeid i scenarioene");
        if (await FoundAsync(key, ct) is { } read)
            areas = [.. areas.Select(a => a with
            {
                Found = [.. TT.DiscoveredWork(a.Area).Select(w => new FoundWork(w.Key, w.Label, read.Found.GetValueOrDefault(w.Key)))],
                Coverage = read.Coverage.GetValueOrDefault(a.Area),
            })];
        int? assets = null;
        if (Get<ITestDataApiService>() is { } testData)
            try { var (catalog, _) = await testData.CatalogAsync(ct); assets = catalog?.Assets.Count; } catch (Exception e) when (e is not OperationCanceledException) { }
        return new(new(key, name, profile?.Name, profile?.TargetUrl, basis, areas, applicabilityError, notice,
            resolution.State == ProjectEnvironmentResolution.State.OtherProject, resolution, targetGaps), snapshotId, profile?.Id, assets);
    }

    /// <summary>2026-12-01: Teknisk testoversikt's discovery figures for the project — the complete technical population, the same scope, decisions
    /// and rules as the list each figure opens (TechnicalWorkList), so a card's number is that list's length. Null when not readable.</summary>
    /// <remarks>2026-12-06: with the scope's cases, so each area also gets its coverage (automated tests in the source, technical cases, results).</remarks>
    private async Task<(IReadOnlyDictionary<string, int> Found, IReadOnlyDictionary<TechnicalArea, AreaCoverage> Coverage)?> FoundAsync(string project, CancellationToken ct)
    {
        if (Get<ITestPlanSuggestionsApiService>() is not { } api) return null;
        try
        {
            var (snapshot, _) = ManualTestingWorkspace.ResolveSnapshot(services);
            var (last, _) = await api.TechnicalDiscoveryAsync(project, snapshot, ct);
            if (last is null && snapshot is not null) (last, _) = await api.TechnicalDiscoveryAsync(project, null, ct);
            if (last?.ProjectKey != project) return null;
            var (overview, _) = await api.OverviewAsync(project, ct);
            var ov = overview?.ProjectKey == project ? overview : new ManualTestingOverview { ProjectKey = project };
            var scope = (await TestScopeReader.ReadAsync(services)).Scope;
            var board = TechnicalTestingDashboard.Build(last.Candidates, ManualTestingOverviewPresentation.Of(ov, scope).Cases, TechnicalTestingDashboard.Decisions(ov.MethodDecisions),
                scope, ov.Specifications.Select(x => x.Path));
            return (board.Discovered.ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal), TT.CoverageByArea(board));
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    private async Task<(string? Key, string? Name)> ProjectAsync()
    {
        if (Get<ICurrentWorkspaceProjection>() is not { } projection) return (null, null);
        try
        {
            var w = await projection.GetAsync();
            return string.IsNullOrWhiteSpace(w.ProjectSlug) ? (null, null) : (w.ProjectSlug, w.ProjectName ?? w.ProjectSlug);
        }
        catch (InvalidOperationException) { return (null, null); }
    }

    /// <summary>
    /// Applicability of each review for the selected project: Technology Coverage of the project's own source snapshot (the imported package
    /// in scope, else the project evidence's main package) evaluated by the shared <see cref="ApplicabilityEvaluator"/> — the same rules the
    /// sidebar and Technology Coverage use. Without a project snapshot no coverage is read (never the newest snapshot of another project).
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, ReviewApplicability>? Reviews, string? Error)> ApplicabilityAsync(FrontendAnalysisProfile? profile, Guid? snapshotId, CancellationToken ct)
    {
        if (Get<ITechnologyCoverageApiService>() is not { } api) return (null, "Teknologidekning er ikke tilgjengelig her.");
        ProjectTechnologyCoverage? coverage = null;
        try { if (snapshotId is { } s) coverage = await api.GetAsync(profile?.Id ?? "", s, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return (null, "Teknologidekningen kunne ikke leses, så det er ukjent hvilke områder som gjelder."); }
        IReadOnlySet<WorkspaceArtifactType> present = new HashSet<WorkspaceArtifactType>();
        if (Get<ICurrentWorkspaceProjection>() is { } projection)
            try { present = await projection.GetRolePresenceAsync(); } catch (InvalidOperationException) { }
        var reviews = ApplicabilityEvaluator.EvaluateAll(TechnologyCoveragePresentation.Input(coverage, profile,
            present.Contains(WorkspaceArtifactType.Specification), present.Contains(WorkspaceArtifactType.Plan) || present.Contains(WorkspaceArtifactType.Constitution)));
        return (reviews, null);
    }

    private static List<StaticFact> FromApplicability(ReviewApplicability? a) =>
        a is null ? [] : [.. a.Evidence.Take(3).Select(e => new StaticFact(e, "technology-coverage"))];

    /// <summary>Specialist reviews stored on the server for this environment that belong to this project (or were stored without one, before
    /// projects were recorded). Null when the server could not be read.</summary>
    private async Task<List<StoredTechnicalReviewRun>?> StoredReviewsAsync(string kind, string projectKey, string environmentId, CancellationToken ct)
    {
        if (Get<ITechnicalHistoryApiService>() is not { } api) return null;
        var (runs, error) = await api.ReviewRunsAsync(kind, environmentId, null, ct);
        return error is not null || runs is null ? null : [.. runs.Where(r => r.ProjectKey is null || r.ProjectKey == projectKey)];
    }

    public static RuntimeResult Stored(StoredTechnicalReviewRun r, string? environment)
    {
        var (state, verdict) = r.Kind switch
        {
            TechnicalReviewKinds.FrontendQuality => r.Outcome switch
            {
                nameof(FrontendQualityReleaseDisposition.Blocked) => (AreaRuntime.Failed, "Blokkerende funn"),
                nameof(FrontendQualityReleaseDisposition.ReviewRequired) => (AreaRuntime.ReviewRequired, "Må vurderes"),
                nameof(FrontendQualityReleaseDisposition.NoAutomatedBlockDetected) => (AreaRuntime.Passed, "Ingen blokkerende funn"),
                _ => (AreaRuntime.Incomplete, "Ufullstendig"),
            },
            TechnicalReviewKinds.SafeFuzzing => r.Outcome switch
            {
                "Full" when r.Problems == 0 => (AreaRuntime.Passed, "Ingen funn fra fuzzing"),
                "Full" or "Partial" when r.Problems > 0 => (AreaRuntime.ReviewRequired, $"{r.Problems} funn fra fuzzing"),
                _ => (AreaRuntime.Incomplete, r.Outcome == "Partial" ? "Delvis kjørt" : "Ikke fullført"),
            },
            _ => r.Outcome switch
            {
                "Not run" => (AreaRuntime.Incomplete, "Ikke kjørt"),
                _ when r.Problems > 0 => (AreaRuntime.Failed, $"{r.Problems} uventede tilgangsresultater"),
                _ => (AreaRuntime.Passed, "Tilgang som forventet"),
            },
        };
        var href = r.Kind == TechnicalReviewKinds.FrontendQuality ? $"frontend-quality-review?storedRun={r.Id:D}" : "api-quality-review";
        return new(state, verdict, r.GeneratedAt, environment ?? r.EnvironmentName, null, TechnicalReviewKinds.Label(r.Kind), href,
            Detail: r.Kind == TechnicalReviewKinds.FrontendQuality ? $"{r.Summary} · lagret på serveren" : $"{r.Summary} · lagret på serveren; rapporten åpnes fra sikkerhetshistorikken i API Quality Review");
    }

    // Frontend Quality Review: runs stored on the server for this project first (each opens its own report); the browser copy is the fallback.
    private async Task<AreaFacts> FrontendAsync(string projectKey, FrontendAnalysisProfile? profile, ReviewApplicability? a, List<string> targetGaps, CancellationToken ct)
    {
        var facts = FromApplicability(a);
        var runs = new List<RuntimeResult>();
        string? error = null;
        if (profile is not null)
        {
            if (await StoredReviewsAsync(TechnicalReviewKinds.FrontendQuality, projectKey, profile.Id, ct) is { Count: > 0 } stored)
                runs.AddRange(stored.Select(r => Stored(r, profile.Name)));
            else if (Get<FrontendQualityReviewHistory>() is { } history)
                try
                {
                    await history.LoadAsync(profile.Id);
                    runs.AddRange(history.For(profile.Id).Select(r => Frontend(r, profile)));
                }
                catch (Exception e) when (e is not OperationCanceledException) { error = "Tidligere kjøringer i Frontend Quality Review kunne ikke leses."; }
            if (Get<IEndpointDiscoveryService>() is { } discovery && Get<IJSRuntime>() is { } js)
                try
                {
                    await discovery.LoadAsync(js);
                    var snapshot = discovery.GetSnapshot(profile.Id);
                    if (snapshot.Pages.Count > 0)
                        facts.Add(new($"{snapshot.Pages.Count} side{(snapshot.Pages.Count == 1 ? "" : "r")} funnet i nettleseren (sist {snapshot.UpdatedAt.ToLocalTime():yyyy-MM-dd HH:mm})",
                            TT.TargetEnvironmentsRoute + "&tab=browser"));
                }
                catch (Exception e) when (e is not OperationCanceledException) { }
        }
        return new(TechnicalArea.Frontend, a, facts, targetGaps, runs, error);
    }

    public static RuntimeResult Frontend(FrontendQualityReviewHistoryEntry r, FrontendAnalysisProfile profile)
    {
        var (state, verdict) = r.Disposition switch
        {
            FrontendQualityReleaseDisposition.Blocked => (AreaRuntime.Failed, "Blokkerende funn"),
            FrontendQualityReleaseDisposition.ReviewRequired => (AreaRuntime.ReviewRequired, "Må vurderes"),
            FrontendQualityReleaseDisposition.NoAutomatedBlockDetected => r.RequiredAssessed < r.RequiredTotal
                ? (AreaRuntime.Incomplete, "Ufullstendig") : (AreaRuntime.Passed, "Ingen blokkerende funn"),
            _ => (AreaRuntime.Incomplete, "Ufullstendig"),
        };
        return new(state, verdict, r.CompletedAt, profile.Name, null, "Frontend Quality Review", "frontend-quality-review?tab=History",
            Detail: $"{r.RequiredAssessed} av {r.RequiredTotal} påkrevde kontroller vurdert · {r.IssueCount} funn");
    }

    // API Quality Review: runtime results per Target Environment in this browser; contracts (static) in the backend contract store.
    private async Task<AreaFacts> ApiAsync(string projectKey, FrontendAnalysisProfile? profile, ReviewApplicability? a, List<string> targetGaps, Guid? snapshotId, CancellationToken ct)
    {
        var facts = FromApplicability(a);
        var runs = new List<RuntimeResult>();
        string? error = null;
        // Server-side history first: every stored run opens its own report. The browser copy is the fallback (older hosts, backend unreachable).
        // Only this project's runs (and runs stored before projects were recorded) count here.
        if (profile is not null && Get<ITechnicalHistoryApiService>() is { } stored
            && (await stored.ApiReviewRunsAsync(profile.Id, null, ct)).Runs?.Where(r => r.ProjectKey is null || r.ProjectKey == projectKey).ToList() is { Count: > 0 } storedRuns)
            runs.AddRange(storedRuns.Select(r => Api(new ApiReviewRunSummary(r.GeneratedAt, r.EnvironmentName, r.Targets, r.Completed, r.Blocked, r.High, r.Medium, r.Low, r.Info))
                with { Href = $"api-quality-review?run={r.Id:D}&tab=findings" }));
        else if (profile is not null && Get<IApiReviewHistoryService>() is { } history && Get<IJSRuntime>() is { } js)
            try
            {
                await history.LoadAsync(js);
                // API Quality Review keeps the full report of the latest run only: older runs are summaries and must not open the latest report as if it were theirs.
                runs.AddRange(history.For(profile.Id).Runs.OrderByDescending(r => r.GeneratedAt).Select((r, i) => i == 0 ? Api(r) : Api(r) with { Href = "", Detail = Api(r).Detail + " · bare et sammendrag; den fullstendige rapporten lagres bare for siste kjøring" }));
            }
            catch (Exception e) when (e is not OperationCanceledException) { error = "Tidligere kjøringer i API Quality Review kunne ikke leses."; }
        // Safe fuzzing and authorization checks stored on the server (previously browser-only).
        if (profile is not null)
            foreach (var kind in new[] { TechnicalReviewKinds.SafeFuzzing, TechnicalReviewKinds.Authorization })
                if (await StoredReviewsAsync(kind, projectKey, profile.Id, ct) is { Count: > 0 } specialist)
                    runs.AddRange(specialist.Select(r => Stored(r, profile.Name)));
        if (Get<IContractTestingApiService>() is { } contracts)
            try
            {
                var (projects, contractError) = await contracts.ProjectsAsync(ct);
                // Contracts belong to a repository identity; this project's is the one whose latest analysed snapshot is the project's snapshot.
                // A project with no contracts in its source has no contract evidence to show ("0 contracts" is not evidence).
                if (snapshotId is { } s && projects?.FirstOrDefault(p => p.LatestSnapshotId == s || p.SnapshotIds?.Contains(s) == true) is { Contracts: > 0 } project)
                    facts.Add(new($"{project.Contracts} kontrakt{(project.Contracts == 1 ? "" : "er")} fra den analyserte kilden (ikke kjøretidsvalidering)",
                        $"api-quality-review?view=contracts&project={Uri.EscapeDataString(project.Key)}"));
                else if (contractError is not null) error ??= "Kontraktene kunne ikke leses.";
            }
            catch (Exception e) when (e is not OperationCanceledException) { error ??= "Kontraktene kunne ikke leses."; }
        return new(TechnicalArea.Api, a, facts, targetGaps, runs, error);
    }

    public static RuntimeResult Api(ApiReviewRunSummary r)
    {
        var (state, verdict) = r switch
        {
            { Targets: 0 } or { Completed: 0, Blocked: > 0 } => (AreaRuntime.Blocked, "Blokkert"),
            { High: > 0 } => (AreaRuntime.Failed, $"{r.High} funn med høy alvorlighet"),
            _ when r.Completed < r.Targets => (AreaRuntime.Incomplete, "Ufullstendig"),
            { Medium: > 0 } => (AreaRuntime.ReviewRequired, $"{r.Medium} funn med middels alvorlighet"),
            _ => (AreaRuntime.Passed, "Ingen funn med høy eller middels alvorlighet"),
        };
        return new(state, verdict, r.GeneratedAt, r.EnvironmentName, null, "API Quality Review", "api-quality-review?tab=Findings",
            Detail: $"{r.Completed} av {r.Targets} mål fullført" + (r.Blocked > 0 ? $" · {r.Blocked} blokkert" : ""));
    }

    // Integrations: declared journeys (static, per project) and Integration Quality Review runs (backend, per Target Environment).
    private async Task<AreaFacts> IntegrationAsync(string projectKey, FrontendAnalysisProfile? profile, ReviewApplicability? a, CancellationToken ct)
    {
        var facts = FromApplicability(a);
        var runs = new List<RuntimeResult>();
        string? error = null;
        if (Get<IDeclaredIntegrationJourneyApiService>() is { } journeys)
            try
            {
                var (list, journeyError) = await journeys.ListAsync(projectKey, ct);
                if (list is { Count: > 0 }) facts.Add(new($"{list.Count} deklarert{(list.Count == 1 ? "" : "e")} integrasjonsreise{(list.Count == 1 ? "" : "r")}", "integration-journeys"));
                else if (journeyError is not null) error = "Deklarerte integrasjonsreiser kunne ikke leses.";
            }
            catch (Exception e) when (e is not OperationCanceledException) { error = "Deklarerte integrasjonsreiser kunne ikke leses."; }
        if (profile is not null && Get<IIntegrationCatalogApiService>() is { } iqr)
            try { runs.AddRange((await iqr.HistoryAsync(profile.Id, ct)).OrderByDescending(r => r.CompletedAt).Select(r => Integration(r, profile.Name))); }
            catch (Exception e) when (e is not OperationCanceledException) { error ??= "Kjøringer i Integration Quality Review kunne ikke leses."; }
        return new(TechnicalArea.Integration, a, facts, profile is null ? ["Ingen testmiljø er aktivt."] : [], runs, error);
    }

    public static RuntimeResult Integration(IntegrationReviewRunSummary r, string? environment)
    {
        var (state, verdict) = r.Outcome switch
        {
            IntegrationReviewOutcome.Completed when r.Findings > 0 => (AreaRuntime.ReviewRequired, $"{r.Findings} funn"),
            IntegrationReviewOutcome.Completed => (AreaRuntime.Passed, "Fullført uten funn"),
            IntegrationReviewOutcome.CompletedWithLimitations => (AreaRuntime.Incomplete, "Fullført med begrensninger"),
            IntegrationReviewOutcome.ManualReviewRequired => (AreaRuntime.ReviewRequired, "Manuell vurdering kreves"),
            _ => (AreaRuntime.Incomplete, "Ingenting vurdert"),
        };
        return new(state, verdict, r.CompletedAt, environment, null, "Integration Quality Review", $"integration-quality-review?view=review",
            Detail: $"{r.Topics} tema · {r.Findings} funn");
    }

    // Performance: runs stored in the backend per Target Environment (no provider probe: the overview endpoint is not used here).
    private async Task<AreaFacts> PerformanceAsync(FrontendAnalysisProfile? profile, ReviewApplicability? a, List<string> targetGaps, Guid? snapshotId, CancellationToken ct)
    {
        var runs = new List<RuntimeResult>();
        string? error = null;
        if (profile is not null && Get<IPerformanceTestApiService>() is { } api)
            try { runs.AddRange((await api.RunsAsync(profile.Id, null, ct)).OrderByDescending(r => r.FinishedAt ?? r.StartedAt ?? r.CreatedAt).Select(r => Performance(r, profile.Name, snapshotId))); }
            catch (Exception e) when (e is not OperationCanceledException) { error = "Ytelseskjøringene kunne ikke leses."; }
        return new(TechnicalArea.Performance, a, FromApplicability(a), targetGaps, runs, error);
    }

    public static RuntimeResult Performance(PerformanceTestRun r, string? environment, Guid? currentSnapshot)
    {
        var (state, verdict) = r.State switch
        {
            PerformanceRunState.Completed => r.Verdict switch
            {
                PerformanceQualityVerdict.Pass => (AreaRuntime.Passed, "Målene er nådd"),
                PerformanceQualityVerdict.Warning => (AreaRuntime.ReviewRequired, "Advarsel"),
                PerformanceQualityVerdict.Fail => (AreaRuntime.Failed, "Målene er ikke nådd"),
                _ => (AreaRuntime.Incomplete, "Ikke vurdert mot mål"),
            },
            PerformanceRunState.Blocked => (AreaRuntime.Blocked, "Blokkert"),
            PerformanceRunState.ExecutionFailed or PerformanceRunState.TimedOut => (AreaRuntime.Incomplete, "Ble ikke fullført"),
            PerformanceRunState.Cancelled or PerformanceRunState.Cancelling => (AreaRuntime.Incomplete, "Avbrutt"),
            _ => (AreaRuntime.Running, "Kjører"),
        };
        var stale = r.SourceSnapshotId is { } ran && currentSnapshot is { } now && ran != now ? "Kjørt mot en eldre kildeversjon enn prosjektets gjeldende." : null;
        return new(state, verdict, r.FinishedAt ?? r.StartedAt ?? r.CreatedAt, environment ?? r.EnvironmentType, r.VersionLabel, "Performance Test Review", "performance-test-review",
            stale, r.DefinitionSnapshot?.Name is { Length: > 0 } scenario ? $"Scenario: {scenario}" : null);
    }

    // Critical E2E: flow definitions (static) and each flow's latest result (runtime); the release verdict needs a build and stays in the module.
    private async Task<AreaFacts> CriticalE2EAsync(FrontendAnalysisProfile? profile, ReviewApplicability? a, CancellationToken ct)
    {
        var facts = FromApplicability(a);
        var gaps = new List<string>();
        var runs = new List<RuntimeResult>();
        string? error = null;
        if (profile is null) gaps.Add("Ingen testmiljø er aktivt.");
        else if (Get<ICriticalE2EApiService>() is { } api)
            try
            {
                var overview = await api.OverviewAsync(new CriticalE2EOverviewRequest { ProfileId = profile.Id, EnvironmentId = profile.Id, EnvironmentName = profile.Name }, ct);
                var enabled = overview.Flows.Where(f => f.Enabled).ToList();
                if (overview.Flows.Count > 0)
                    facts.Add(new($"{enabled.Count} enabled critical flow{(enabled.Count == 1 ? "" : "s")} ({enabled.Count(f => f.RequiredForRelease)} required for release)", "ui-test-automation"));
                else gaps.Add("No critical flow is defined yet.");
                runs.AddRange(CriticalE2E(overview.Flows, profile.Name));
            }
            catch (Exception e) when (e is not OperationCanceledException) { error = "UI automation flows could not be read."; }
        return new(TechnicalArea.CriticalE2E, a, facts, gaps, runs, error);
    }

    /// <summary>Each flow's latest result, the most severe first (each flow is a different subject, so the newest alone would hide a failure).</summary>
    public static IEnumerable<RuntimeResult> CriticalE2E(IEnumerable<CriticalE2EFlowSummary> flows, string? environment) =>
        flows.Where(f => f.LastRunAt is not null && f.LastStatus != CriticalE2EStatus.NotRun)
            .Select(f =>
            {
                var (state, verdict) = f.LastStatus switch
                {
                    CriticalE2EStatus.Passed => (AreaRuntime.Passed, "Passed"),
                    CriticalE2EStatus.Failed => (AreaRuntime.Failed, "Failed"),
                    CriticalE2EStatus.Blocked => (AreaRuntime.Blocked, "Blokkert"),
                    CriticalE2EStatus.Running => (AreaRuntime.Running, "Kjører"),
                    _ => (AreaRuntime.Incomplete, f.LastResultLabel ?? "Not proven"),
                };
                return new RuntimeResult(state, verdict, f.LastRunAt!.Value, environment, null, "UI Test Automation", "ui-test-automation",
                    f.LastRunStale ? "The flow changed after this run, or the run is older than the flow's current definition." : null, f.Name);
            })
            .OrderBy(r => r.State switch { AreaRuntime.Failed => 0, AreaRuntime.Blocked => 1, AreaRuntime.Incomplete => 2, _ => 3 })
            .ThenByDescending(r => r.At);
}
