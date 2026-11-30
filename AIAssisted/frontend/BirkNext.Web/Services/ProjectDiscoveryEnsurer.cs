using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// Dashboard accuracy (2026-11-30, DEF-DASH-01/02): Testoversikt and Teknisk testoversikt read figures from the project's COMPLETE stored discovery.
/// Directly after an import nothing had stored one until Finn og forstå was opened, so Teknisk testoversikt showed 0 for every source figure and
/// Testoversikt left documented tests out — values that changed only because another page was visited. A dashboard now asks for the complete
/// discovery once when the project has none: the same derived, read-only computation Finn og forstå runs by itself (every imported specification and
/// source of the project; no plan, case or decision is written). When it cannot be made, the caller shows «ikke beregnet» — never zeros.
/// </summary>
public static class ProjectDiscoveryEnsurer
{
    /// <summary>True when the project has (or now has) a stored complete discovery; the error in plain Norwegian otherwise.</summary>
    public static async Task<(bool Available, string? Error)> EnsureCompleteAsync(IServiceProvider services, ITestPlanSuggestionsApiService api, string projectKey, CancellationToken ct = default)
    {
        var (snapshot, _) = ManualTestingWorkspace.ResolveSnapshot(services);
        var (last, _) = await api.TechnicalDiscoveryAsync(projectKey, snapshot, ct);
        if (last is null && snapshot is not null) (last, _) = await api.TechnicalDiscoveryAsync(projectKey, null, ct);
        if (last?.ProjectKey == projectKey && DiscoveryScope.IsComplete(last.SelectionScope)) return (true, null);
        var ws = await new ManualTestingWorkspace(services).LoadAsync(discovery: false, requirements: false, ct: ct);
        if (ws.ProjectKey != projectKey) return (false, "Prosjektet er ikke valgt i arbeidsområdet.");
        // No Workspace evidence: no document is selected, so the server reads every imported specification of the source basis («|*», complete).
        var (result, error) = await api.DiscoverAsync(new ScenarioDiscoveryRequest
        {
            ProjectKey = projectKey, ProjectName = ws.ProjectName, SnapshotId = ws.SnapshotId, EnvironmentId = ws.EnvironmentId,
            MemberSnapshotIds = [.. ManualTestingWorkspace.MemberSnapshots(services)],
        }, ct);
        return result?.ProjectKey == projectKey ? (true, null) : (false, error ?? "Scenarioforslagene kunne ikke beregnes.");
    }
}
