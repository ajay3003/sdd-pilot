using BirkNext.Applicability;

namespace BirkNext.Web.Services;

/// <summary>
/// Prosjektutvidelser (2026-12-01): which project-specific extensions apply to the SELECTED project, so a workspace shows them only there.
/// <list type="bullet">
/// <item>M01 – Gradert tilgang (Kode 6/7): the shared applicability rule (the M2LB child-security-classification extension is enabled for the
/// active Target Environment). Technical only — it never feeds Manual Testing.</item>
/// <item>Skolenærvær (2026-12-11: a tab of Integration Quality Review, <see cref="SkolenaervaerRoute"/>; the former page
/// /extensions/skolenaervaer redirects there): the test pack's recognised sources include a snapshot of the selected project (its bound or member snapshots), or the
/// active environment binds one of them. A pack whose sources only exist in another application's imports does not apply.</item>
/// </list>
/// Read-only; a failed read hides nothing that was shown before and adds nothing new. The pages stay reachable by URL, search and All modules.
/// </summary>
public sealed class ProjectExtensionState(IServiceProvider services)
{
    public const string M01Route = "security-classification-review";
    /// <summary>2026-12-11: the Skolenærvær pack's home — the Skolenærvær tab of Integration Quality Review (also its applicability key).</summary>
    public const string SkolenaervaerRoute = "integration-quality-review?view=skolenaervaer";
    /// <summary>The former Skolenærvær Testing page: kept only as a redirect to <see cref="SkolenaervaerRoute"/>.</summary>
    public const string LegacySkolenaervaerRoute = "extensions/skolenaervaer";
    public static readonly IReadOnlySet<string> Routes = new HashSet<string>(StringComparer.Ordinal) { M01Route, SkolenaervaerRoute };

    private IReadOnlySet<string> _applicable = new HashSet<string>(StringComparer.Ordinal);
    private int _generation;

    public IReadOnlySet<string> Applicable => _applicable;
    public bool Applies(string route) => _applicable.Contains(route);
    public event Action? Changed;

    /// <summary>True for a route that is a project extension (shown only when it applies).</summary>
    public static bool IsExtension(string route) => Routes.Contains(route);

    private Task? _loading;

    /// <summary>Reads once (several area cards share the first read); <see cref="RefreshAsync"/> re-reads after a project or environment change.</summary>
    public Task EnsureLoadedAsync() => _loading ??= RefreshAsync();

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var generation = ++_generation;
        var applicable = new HashSet<string>(StringComparer.Ordinal);
        var state = services.GetService(typeof(ProjectApplicabilityState)) as ProjectApplicabilityState;
        if (state is { Loaded: false }) await state.EnsureLoadedAsync();
        if (M01Applies(state?.For(M01Route))) applicable.Add(M01Route);
        if (await SkolenaervaerAppliesAsync(state?.Profile?.Id, ct)) applicable.Add(SkolenaervaerRoute);
        if (generation != _generation) return;
        if (applicable.SetEquals(_applicable)) return;
        _applicable = applicable;
        Changed?.Invoke();
    }

    /// <summary>M01 applies when the shared rule says the extension is enabled (any state but not-applicable / unsupported / unread).</summary>
    public static bool M01Applies(ReviewApplicability? a) =>
        a is { Status: not (ApplicabilityStatus.NotApplicable or ApplicabilityStatus.Unsupported) };

    private async Task<bool> SkolenaervaerAppliesAsync(string? environmentId, CancellationToken ct)
    {
        if (services.GetService(typeof(IIntegrationJourneysApiService)) is not IIntegrationJourneysApiService api) return false;
        try
        {
            // 2026-12-02 (performance): the project evidence service reads the same setup on the same page load — share its read.
            var setup = services.GetService(typeof(BirkNext.Web.Services.ProjectEvidence.IProjectEvidenceService)) is BirkNext.Web.Services.ProjectEvidence.ProjectEvidenceService evidence
                ? await evidence.SourceSetupAsync(environmentId, refresh: true, ct) // as fresh as before; a read in progress is shared
                : (await api.SourceSetupAsync(environmentId, ct)).Value;
            var project = ManualTestingWorkspace.MemberSnapshots(services);
            return PackApplies(setup, MessageVerificationPresentation.PackId, project);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    /// <summary>A pack applies to a project when one of its recognised sources is a snapshot of the project, or is bound in the environment.</summary>
    public static bool PackApplies(BirkNext.Integrations.SourceSetupView? setup, string packId, IReadOnlyCollection<Guid> projectSnapshots) =>
        setup?.Packs.FirstOrDefault(p => p.PackId == packId) is { } pack
        && pack.Sources.SelectMany(s => s.Candidates).Any(c => c.Bound || projectSnapshots.Contains(c.SnapshotId));
}
