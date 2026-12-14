using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Services.Explorers;

namespace BirkNext.Web.Services;

/// <summary>
/// The context every Manual Testing page reads, from the same authorities the rest of BirkNext uses: the selected project (shared workspace
/// projection), its source snapshot (project evidence / imported package), its saved plans (Test Plan Suggestions), its last stored discovery,
/// its specification's requirements (the existing parser, as Test Coverage reads them). Manual runs are not BirkNext's: Azure DevOps Test Plans executes. Nothing is copied or cached here
/// beyond one page load; a missing service simply leaves its part empty.
/// </summary>
public sealed class ManualTestingWorkspace(IServiceProvider services)
{
    public sealed record Snapshot(
        string? ProjectKey, string? ProjectName, string? EnvironmentId, Guid? SnapshotId, string? SnapshotBasis,
        TestPlanWorkspace? Plans, ScenarioDiscoveryResult? Discovery, CoverageWorkspaceEvidence? Evidence, List<ProjectRequirementOption>? Requirements, string? Error)
    {
        public ManualTestingPresentation.Facts Facts => new(ProjectKey, ProjectName, Plans?.Drafts ?? [], Discovery, Requirements?.Count,
            Requirements is { Count: > 0 } ? null : RequirementLinkPresentation.SpecificationChoiceNeeded(Specification), AnyProjectImported);

        /// <summary>Whether any project is imported at all (decides "Import a project" or "Choose a project" when none is selected).</summary>
        public bool AnyProjectImported { get; init; } = true;

        /// <summary>The Specification role as the explorers resolve it: says whether a specification still has to be chosen (a monorepo's modules).</summary>
        public ArtifactExplorerState? Specification { get; init; }

        /// <summary>The module + specification selection the shown discovery belongs to (<see cref="BirkNext.TestPlanning.DiscoveryScope"/>, 2026-11-25).
        /// <see cref="Discovery"/> is only ever a result computed for exactly this selection — never another module's.</summary>
        public string? DiscoveryScope { get; init; }
    }

    /// <summary>2026-12-14 (status honesty): a quiet reload after an action whose plans could not be read keeps the list already shown for the same
    /// project (the page says the reload failed above it). Replacing it showed «0 aktive testplaner» and «Du har ikke tilgang …», neither known.</summary>
    public static bool KeepsShownPlans(bool quiet, Snapshot? shown, Snapshot loaded) =>
        quiet && loaded.Plans is null && shown?.Plans is not null && string.Equals(shown.ProjectKey, loaded.ProjectKey, StringComparison.Ordinal);

    private T? Get<T>() where T : class => services.GetService(typeof(T)) as T;

    /// <param name="known">V4 round 8 (performance): a discovery result the caller has just received from <c>POST discover</c> — the same stored
    /// object the server returns from <c>GET discover/last</c> (it stores and returns one instance, both through the same window). Used instead of
    /// downloading it again ONLY when it is for this project and exactly this selection scope; otherwise the stored result is read as before.</param>
    /// <param name="steps">2026-12-07: the page's loading steps — each part of the load is reported as it runs (the page shows them).</param>
    public async Task<Snapshot> LoadAsync(bool discovery = true, bool requirements = true, CancellationToken ct = default, ScenarioDiscoveryResult? known = null,
        LoadingSteps? steps = null)
    {
        steps?.Start("ws-project", "Henter valgt prosjekt og målmiljø", "Reading the selected project and target environment");
        var (key, name) = await ProjectAsync();
        string? environment = null;
        if (Get<IFrontendAnalysisContextFactory>() is { } contexts)
            try { environment = (await contexts.GetActiveContextAsync()).ActiveProfileOrNull?.Id; } catch (InvalidOperationException) { }
        var (snapshotId, basis) = ResolveSnapshot(services);
        steps?.Done("ws-project", name);
        if (key is null)
            return new(null, null, environment, snapshotId, basis, null, null, null, null, null)
            {
                AnyProjectImported = Get<IWorkspaceSessionService>() is not { } session || session.SddLifecycle.ProjectImports.Count > 0,
            };

        string? error = null;
        TestPlanWorkspace? plans = null;
        ScenarioDiscoveryResult? last = null;
        // The selected module + specification first (2026-11-25): the discovery shown is the one computed for exactly this selection, so a module
        // switch (SkoleService → HendelseAdapter) never keeps showing the previous module's scenarios.
        if (requirements || discovery) steps?.Start("ws-specification", "Leser valgt modul og spesifikasjon", "Reading the selected module and specification");
        var (evidence, specification) = requirements || discovery ? await EvidenceWithStateAsync(name) : (null, null);
        var scope = BirkNext.TestPlanning.DiscoveryScope.Of(evidence);
        if (Get<ITestPlanSuggestionsApiService>() is { } api)
        {
            steps?.Start("ws-plans", "Henter testplanene", "Reading the test plans");
            (plans, error) = await api.ProjectAsync(key, environment, ct);
            steps?.Done("ws-plans", plans is null ? null : Count(plans.Drafts.Count, "testplan", "testplaner", steps.Norwegian));
            if (discovery && known is { } k && k.ProjectKey == key && string.Equals(k.SelectionScope, scope, StringComparison.Ordinal)) last = k;
            else if (discovery)
            {
                steps?.Start("ws-discovery", "Henter scenarioene for valget", "Reading the scenarios of the selection");
                var (d, _) = await api.LastDiscoveryAsync(key, snapshotId, scope, ct); last = d?.ProjectKey == key ? d : null;
                steps?.Done("ws-discovery", last is null ? (steps.Norwegian ? "ingen ennå" : "none yet") : Count(last.Candidates.Count + (last.NotKept ?? 0), "scenario", "scenarioer", steps.Norwegian));
            }
        }
        else error = "Test Plan Suggestions is not available in this host.";
        if (requirements) steps?.Start("ws-requirements", "Leser kravene", "Reading the requirements");
        var options = requirements ? await RequirementLinkPresentation.OptionsAsync(evidence, key, Get<ISpecificationCatalogApiService>(), ct) : null;
        steps?.Done();
        return new(key, name, environment, snapshotId, basis, plans, last, requirements ? evidence : null, options, error)
            { Specification = specification, DiscoveryScope = discovery ? scope : null };
    }

    /// <summary>«1 485 scenarioer» / «1 testplan» — a step's finding.</summary>
    internal static string Count(int n, string one, string many, bool norwegian) =>
        $"{n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(",", norwegian ? " " : ",")} {(n == 1 ? one : many)}";

    /// <summary>Ids per <c>discover/candidates</c> request: below the server's 200 and short enough for the query string.</summary>
    public const int DiscoveryIdChunk = 150;

    /// <summary>
    /// The snapshot with these scenarios added to its discovery when they are beyond the loaded window (2026-11-27): a page asked for a scenario
    /// it did not load (<c>?scenario=</c>, a plan's scenarios, a Testoversikt selection; candidate ids or source identities) fetches exactly
    /// those, never the whole population. A complete population, or ids already held, makes no request. The counts stay whole: what is added
    /// leaves <see cref="ScenarioDiscoveryResult.NotKept"/>.
    /// </summary>
    public async Task<Snapshot> WithScenariosAsync(Snapshot snapshot, IEnumerable<string?> ids, CancellationToken ct = default)
    {
        if (snapshot is not { ProjectKey: { } key, Discovery: { NotKept: > 0 } d } || Get<ITestPlanSuggestionsApiService>() is not { } api) return snapshot;
        var held = d.Candidates.SelectMany(c => new[] { c.CandidateId, c.SourceIdentity }).ToHashSet(StringComparer.Ordinal);
        var missing = ids.OfType<string>().Where(i => i.Length > 0 && !held.Contains(i)).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count == 0) return snapshot;
        // V4 round 7 (2026-11-29): the server answers at most 200 ids per request (and the client used to cut the list there silently), so a plan
        // with more scenarios beyond the window lost the rest. The ids are sent in chunks; every requested id is asked for.
        var found = new List<DiscoveredScenario>();
        foreach (var chunk in missing.Chunk(DiscoveryIdChunk))
            found.AddRange((await api.DiscoveryCandidatesAsync(key, snapshot.DiscoveryScope, chunk, ct)).Item1 ?? []);
        var added = found.Where(c => !held.Contains(c.CandidateId)).DistinctBy(c => c.CandidateId).ToList();
        if (added.Count == 0) return snapshot;
        return snapshot with
        {
            Discovery = d with
            {
                Candidates = [.. d.Candidates, .. added],
                NotKept = Math.Max(0, d.NotKept.Value - added.Count),
                NotKeptNeedsClarification = d.NotKeptNeedsClarification is { } n ? Math.Max(0, n - added.Count(c => c.NeedsClarification)) : null,
            },
        };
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

    /// <summary>The project's own documents, parsed by the existing specification parser (the evidence Test Coverage reads); null when unreadable.</summary>
    public async Task<CoverageWorkspaceEvidence?> EvidenceAsync(string? projectName) => (await EvidenceWithStateAsync(projectName)).Evidence;

    private async Task<(CoverageWorkspaceEvidence? Evidence, ArtifactExplorerState? Specification)> EvidenceWithStateAsync(string? projectName)
    {
        ArtifactExplorerState? specification = null;
        try
        {
            if (Get<IArtifactExplorerContext>() is { } artifacts) specification = await artifacts.GetStateAsync(WorkspaceArtifactType.Specification);
            var reviewContext = Get<IReviewContextProvider>();
            if (reviewContext is not null) await reviewContext.WhenCurrentAsync();
            if (Get<IWorkspaceSessionService>() is { } session)
                return (TestScopeReader.WithCrossModule(TestCoveragePresentation.WorkspaceEvidence(session, reviewContext?.GetCurrent(), projectName, specification), services, specification), specification);
        }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return (null, specification);
    }

    /// <summary>Every source snapshot bound to the project (all roles; the server resolves each to its logical source and analysis baseline, so a
    /// discovery reads one consistent source basis), plus the resolved project snapshot. Empty when no project evidence is known.</summary>
    /// <summary>The imports of the components the project's figures read besides the shown import: the sources bound to the Target Environment
    /// project's roles, under the same rule as <see cref="MemberSnapshots"/> (never another application's). Empty when none are known.</summary>
    public static IReadOnlyList<string> MemberImports(IServiceProvider services)
    {
        try
        {
            if (services.GetService(typeof(ProjectEvidence.IProjectEvidenceService)) is not ProjectEvidence.IProjectEvidenceService evidence) return [];
            var view = evidence.Peek();
            if (!EnvironmentProjectIsShown(services, view) || view.Project is not { } project) return [];
            return [.. project.Evidence.SelectMany(r => r.Sources).Select(s => s.ImportId).OfType<string>().Where(i => i.Length > 0).Distinct(StringComparer.Ordinal)];
        }
        catch (InvalidOperationException) { return []; }
    }

    public static IReadOnlyList<Guid> MemberSnapshots(IServiceProvider services)
    {
        try
        {
            if (services.GetService(typeof(ProjectEvidence.IProjectEvidenceService)) is not ProjectEvidence.IProjectEvidenceService evidence) return [];
            var view = evidence.Peek();
            // DEF-V12-04 (2026-11-28): the Target Environment project's bound sources belong to ITS application; a shown import of another
            // application never borrows them (its discovery read the other application's specification).
            var bound = EnvironmentProjectIsShown(services, view) ? ProjectEvidence.ProjectEvidenceResolver.BoundSnapshots(view.Project).ToList() : [];
            if (ResolveSnapshot(services).Id is { } main && !bound.Contains(main)) bound.Insert(0, main);
            return bound;
        }
        catch (InvalidOperationException) { return []; }
    }

    /// <summary>
    /// DEF-V12-04 (2026-11-28): whether the Target Environment project's packages may stand in for the shown import — only when no import is shown,
    /// the shown import IS that project's main import, or both imports belong to the same project in the Project list (the tester's own grouping).
    /// Before, a documents-only import (no snapshot of its own) took the environment project's main snapshot, which can be another application:
    /// its «Finn og forstå» then stored the other application's scenarios under its own project key.
    /// </summary>
    private static bool EnvironmentProjectIsShown(IServiceProvider services, ProjectEvidence.ProjectEvidenceView view)
    {
        var scope = (services.GetService(typeof(IArtifactExplorerContext)) as IArtifactExplorerContext)?.CurrentScope;
        if (scope is not { } s || !s.StartsWith("import:", StringComparison.Ordinal)) return true;
        var shown = s["import:".Length..];
        if (view.Main?.ImportId is not { } mainImport || mainImport == shown) return true;
        if (services.GetService(typeof(IWorkspaceSessionService)) is not IWorkspaceSessionService session) return false;
        var imports = session.SddLifecycle.ProjectImports;
        var a = imports.FirstOrDefault(i => i.ImportId == shown)?.ApplicationId;
        var b = imports.FirstOrDefault(i => i.ImportId == mainImport)?.ApplicationId;
        return a is { Length: > 0 } && a == b;
    }

    /// <summary>The project's snapshot: the imported package of the current workspace scope, else the project evidence's main package. Never the
    /// newest snapshot of some other repository.</summary>
    public static (Guid? Id, string? Basis) ResolveSnapshot(IServiceProvider services)
    {
        try
        {
            if (services.GetService(typeof(ProjectEvidence.IProjectEvidenceService)) is not ProjectEvidence.IProjectEvidenceService evidence) return (null, null);
            var view = evidence.Peek();
            var scope = (services.GetService(typeof(IArtifactExplorerContext)) as IArtifactExplorerContext)?.CurrentScope;
            if (scope is { } s && s.StartsWith("import:", StringComparison.Ordinal) && view.Packages.FirstOrDefault(p => p.ImportId == s["import:".Length..]) is { SnapshotId: { } imported } package)
                return (imported, $"Importert pakke {package.DisplayName}");
            if (view.Main?.SnapshotId is { } main && EnvironmentProjectIsShown(services, view)) return (main, $"Prosjektkilde: {view.Main.DisplayName}");
        }
        catch (InvalidOperationException) { }
        return (null, null);
    }
}
