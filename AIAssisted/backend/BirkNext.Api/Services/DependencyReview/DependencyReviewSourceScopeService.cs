using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Dependencies;
using BirkNext.Integrations;

namespace BirkNext.Api.Services.DependencyReview;

public interface IDependencyReviewSourceScopeService
{
    /// <summary>Source Analysis snapshots as Dependency Review sees them and, for a chosen scope, its candidates, newer snapshots and problems.</summary>
    Task<ReviewSourceOptions> OptionsAsync(string environmentId, ReviewSourceScopeRequest? scope, CancellationToken ct = default);
    /// <summary>Validates the scope and reviews exactly the selected immutable snapshots.</summary>
    Task<(DependencyReviewResult? Result, string? Error)> RunAsync(SourceDependencyReviewRequest request, CancellationToken ct = default);
    /// <summary>Checks the given snapshots' file inventories for supported SBOM/lock-file names. Read-only; never imports or validates content.</summary>
    Task<SbomCandidateScan> SbomCandidatesAsync(string environmentId, IReadOnlyList<Guid> snapshotIds, CancellationToken ct = default);
    /// <summary>Gap #7: per published package of the reviewed sources, its public API change since the previous import of the same source.</summary>
    Task<PublicApiChangeReport> ApiChangesAsync(ReviewSourceScope scope, CancellationToken ct = default) => Task.FromResult(new PublicApiChangeReport());
}

/// <summary>
/// Dependency Review's source snapshot mode. Snapshot access, scope rules and provenance come from the shared
/// <see cref="IReviewSourceEvidenceProvider"/> (no second snapshot store, no upload). Dependency Review owns what the snapshots mean: its
/// dependency evidence, and that every exact package/project reference match is a related-source suggestion for this review.
/// </summary>
public sealed class DependencyReviewSourceScopeService(IReviewSourceEvidenceProvider sources, IDependencyReviewService reviews) : IDependencyReviewSourceScopeService
{
    public const string NoEvidence = "Analyzed before dependency evidence was captured. Analyze the archive again in Source Analysis to create a new snapshot.";

    public static SourceRepositoryIdentity IdentityOf(IqrSourceSnapshot s) => ReviewSourceEvidenceProvider.Identity(s);

    public static SourceScopeEntry Entry(IqrSourceSnapshot s) => ReviewSourceEvidenceProvider.Entry(s);

    public static string SourceStatus(SourceAnalysisStatus status) => ReviewSourceEvidenceProvider.SourceStatus(status);

    /// <summary>Whether a snapshot carries dependency evidence, and what it holds.</summary>
    public static ConsumerSourceEvidence Evidence(IqrSourceSnapshot s) => s.DependencyEvidence is not { } e
        ? new(false, NoEvidence)
        : new(true, e.Dependencies.Count == 0 && e.RenovateFiles.Count == 0 ? "No supported dependency declaration or Renovate configuration was found in this snapshot." : null,
            $"{e.Dependencies.Count} declared dependencies · {e.RenovateFiles.Count} Renovate configuration file(s)" + PipelineChecks(s) + IacAutomation(s));

    /// <summary>Dependency/security checks the snapshot's pipelines intend to run, read from Source Analysis CI/CD evidence (defined, not executed).
    /// Dependency Review keeps its own registry/security/license interpretation; this is context only.</summary>
    public static string PipelineChecks(IqrSourceSnapshot s) => SourceAnalysis.SourceEvidenceQueries.DependencyChecks(s) is { Available: true, Items.Count: > 0 } checks
        ? $" · {checks.Items.Count} pipeline dependency/security check(s) defined" : "";

    /// <summary>IaC automation dependencies, kept apart from package health: Terraform providers pinned in lock files, modules, and the Python
    /// imports and external tools infrastructure scripts reference. Static references only — nothing is installed, resolved or queried.</summary>
    public static string IacAutomation(IqrSourceSnapshot s)
    {
        if (s.EvidenceDomains?.Infrastructure is not { } i || (i.LockedProviders.Count == 0 && i.Scripts.Count == 0)) return "";
        var providers = i.LockedProviders.Select(p => p.Address).Distinct(StringComparer.Ordinal).Count();
        var imports = i.Scripts.SelectMany(x => x.Imports).Distinct(StringComparer.Ordinal).Count();
        var tools = i.Scripts.SelectMany(x => x.Commands).Where(c => c.ExternalTool).Select(c => c.Command).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return $" · IaC automation dependencies (separate from package health): {providers} locked Terraform provider(s), {i.Modules.Count(m => !m.Local)} external module(s), "
            + $"{imports} Python import(s), external tools {(tools.Count == 0 ? "none" : string.Join(", ", tools.Take(6)))}";
    }

    public static List<ReviewSourceSnapshot> Describe(IReadOnlyList<IqrSourceSnapshot> snapshots) => ReviewSourceEvidenceProvider.Describe(snapshots, Evidence);

    /// <summary>Dependency Review's related sources: every exact package-ID or external ProjectReference match (see the provider).</summary>
    public static List<RelatedSourceCandidate> Candidates(IqrSourceSnapshot primary, IReadOnlyList<IqrSourceSnapshot> all)
    {
        var references = ReviewSourceEvidenceProvider.ReferenceCandidates(primary, all);
        return [.. references, .. ConsumerCandidates(primary, all).Where(c => references.All(r => r.RepositoryKey != c.RepositoryKey))];
    }

    /// <summary>
    /// 2026-12-08 (user: «What if another new project starts using common packages?»): the other direction — sources whose newest snapshot references
    /// a package the primary source publishes (exact package ID), such as M2LB and a newly imported project for M2LB.Common. Suggested only, like
    /// every related source; Dependency Review alone (other reviews keep their own candidates).
    /// </summary>
    public static List<RelatedSourceCandidate> ConsumerCandidates(IqrSourceSnapshot primary, IReadOnlyList<IqrSourceSnapshot> all)
    {
        if (primary.DependencyEvidence is not { PublishedPackages.Count: > 0 } evidence) return [];
        var published = evidence.PublishedPackages.Select(p => p.PackageId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var primaryKey = IdentityOf(primary).Key;
        var result = new List<RelatedSourceCandidate>();
        foreach (var repo in all.Where(s => IdentityOf(s).Key != primaryKey && s.DependencyEvidence is not null).GroupBy(s => IdentityOf(s).Key))
        {
            var newest = repo.OrderByDescending(s => s.AnalyzedAt).First();
            var uses = newest.DependencyEvidence!.Dependencies.Where(d => d.Manager == "nuget" && published.Contains(d.PackageName)).ToList();
            if (uses.Count == 0) continue;
            var packages = uses.Select(d => d.PackageName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            var projects = uses.SelectMany(d => d.ReferencedBy.Count > 0 ? d.ReferencedBy : [d.OwnerFile]).Distinct().ToList();
            result.Add(new RelatedSourceCandidate
            {
                RepositoryKey = repo.Key, Repository = IdentityOf(newest).DisplayName, State = RelatedSourceState.SnapshotAvailable,
                Evidence = [new("PackageConsumer", $"Uses {packages.Count} package{(packages.Count == 1 ? "" : "s")} this source publishes: {string.Join(", ", packages.Take(6))}{(packages.Count > 6 ? " …" : "")} (exact package ID).",
                    projects.Count, [.. projects.Take(5)])],
                Reason = $"Uses {packages.Count} of this source's published package{(packages.Count == 1 ? "" : "s")} in {projects.Count} project{(projects.Count == 1 ? "" : "s")}.",
                MatchingSnapshotIds = [.. repo.OrderByDescending(s => s.AnalyzedAt).Select(s => s.Id)],
            });
        }
        return [.. result.OrderBy(c => c.Repository, StringComparer.OrdinalIgnoreCase)];
    }

    private static string? Problem(IqrSourceSnapshot s) => s.DependencyEvidence is null ? NoEvidence : null;

    public static ReviewSourceScopeRequest Scope(SourceDependencyReviewRequest request) => new()
    {
        PrimarySnapshotId = request.PrimarySnapshotId, RelatedSnapshotIds = request.RelatedSnapshotIds, ExcludedSuggestions = request.ExcludedSuggestions,
    };

    /// <summary>The shared scope rules plus Dependency Review's own: every snapshot must carry dependency evidence.</summary>
    public static (List<IqrSourceSnapshot>? Selected, string? Error) Validate(SourceDependencyReviewRequest request, IReadOnlyList<IqrSourceSnapshot> snapshots, bool sourceAnalysisEnabled = true) =>
        ReviewSourceEvidenceProvider.Validate(Scope(request), snapshots, Problem, sourceAnalysisEnabled);

    public async Task<ReviewSourceOptions> OptionsAsync(string environmentId, ReviewSourceScopeRequest? scope, CancellationToken ct = default)
    {
        var snapshots = sources.SourceAnalysisEnabled ? await sources.ListAsync(environmentId, ct) : [];
        return ReviewSourceEvidenceProvider.Options(sources.SourceAnalysisEnabled, snapshots, Evidence, scope, primary => Candidates(primary, snapshots), Problem);
    }

    /// <summary>SBOM candidates of exactly the given snapshots, by file name from the snapshot's file inventory.</summary>
    public static SbomCandidateScan ScanForSbom(IEnumerable<IqrSourceSnapshot> snapshots)
    {
        var checkedSnapshots = new List<SbomCheckedSnapshot>();
        var candidates = new List<SbomCandidate>();
        var limitations = new List<string>();
        foreach (var s in snapshots)
        {
            var repository = IdentityOf(s).DisplayName;
            var files = s.TargetIndex?.Files ?? [];
            checkedSnapshots.Add(new(s.Id, repository, s.TargetIndex?.FileInventoryComplete == true, files.Count));
            if (s.TargetIndex is null) limitations.Add($"{repository}: analyzed before Source Analysis kept a file inventory, so it could not be checked for SBOM files.");
            else if (!s.TargetIndex.FileInventoryComplete) limitations.Add($"{repository}: the snapshot's file inventory is incomplete; SBOM files outside it were not checked.");
            foreach (var file in files)
                if (SbomCandidates.Classify(file.RelativePath) is { } format) candidates.Add(new(s.Id, repository, file.RelativePath, format, s.AnalyzedAt));
        }
        return new SbomCandidateScan { Checked = checkedSnapshots, Candidates = [.. candidates.OrderBy(c => c.Repository, StringComparer.Ordinal).ThenBy(c => c.Path, StringComparer.Ordinal)], Limitations = limitations };
    }

    public async Task<SbomCandidateScan> SbomCandidatesAsync(string environmentId, IReadOnlyList<Guid> snapshotIds, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled || snapshotIds.Count == 0) return new SbomCandidateScan();
        var wanted = snapshotIds.ToHashSet();
        return ScanForSbom((await sources.ListAsync(environmentId, ct)).Where(s => wanted.Contains(s.Id)));
    }

    public async Task<PublicApiChangeReport> ApiChangesAsync(ReviewSourceScope scope, CancellationToken ct = default) =>
        sources.SourceAnalysisEnabled ? ApiChanges([scope.Primary, .. scope.Related], await sources.ListAsync("", ct)) : new PublicApiChangeReport();

    /// <summary>
    /// 2026-12-08 (gap #7 «M2LB.Common API changes»): compares each reviewed snapshot that publishes packages with the previous import of the same
    /// source (by identity). Files only. Anything that cannot be compared is named with its reason, never reported as «no change».
    /// </summary>
    public static PublicApiChangeReport ApiChanges(IReadOnlyList<SourceScopeEntry> reviewed, IReadOnlyList<IqrSourceSnapshot> snapshots)
    {
        var changes = new List<PublicApiChange>();
        var notKnown = new List<PublicApiNotKnown>();
        foreach (var entry in reviewed)
        {
            if (snapshots.FirstOrDefault(s => s.Id == entry.SnapshotId) is not { } now) continue;
            var name = IdentityOf(now).DisplayName;
            if (now.DependencyEvidence is not { } evidence || evidence.PublishedPackages.Count == 0) continue;
            if (evidence.PublicApi is null) { notKnown.Add(new(name, null, "this import was analysed before the public API was read — import it again")); continue; }
            var key = IdentityOf(now).Key;
            var previous = snapshots.Where(s => s.Id != now.Id && IdentityOf(s).Key == key && s.AnalyzedAt < now.AnalyzedAt).OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();
            if (previous is null) { notKnown.Add(new(name, null, "no earlier import of this source to compare with")); continue; }
            if (previous.DependencyEvidence?.PublicApi is not { } before) { notKnown.Add(new(name, null, $"the earlier import ({previous.AnalyzedAt:yyyy-MM-dd}) was analysed before the public API was read")); continue; }
            foreach (var api in evidence.PublicApi)
            {
                if (before.FirstOrDefault(b => string.Equals(b.PackageId, api.PackageId, StringComparison.OrdinalIgnoreCase)) is not { } old)
                {
                    notKnown.Add(new(name, api.PackageId, "new package in this import: nothing to compare with"));
                    continue;
                }
                changes.Add(PublicApiDiff.Compare(name, old, api, previous.AnalyzedAt, now.AnalyzedAt));
            }
            foreach (var gone in before.Where(b => !evidence.PublicApi.Any(a => string.Equals(a.PackageId, b.PackageId, StringComparison.OrdinalIgnoreCase))))
                changes.Add(new PublicApiChange
                {
                    Repository = name, PackageId = gone.PackageId, FromVersion = gone.Version, FromAt = previous.AnalyzedAt, ToAt = now.AnalyzedAt,
                    Removed = [$"package {gone.PackageId} is no longer published by this source"], Complete = gone.Complete,
                });
        }
        return new PublicApiChangeReport
        {
            Changes = [.. changes.OrderByDescending(c => c.PossiblyBreaking).ThenBy(c => c.PackageId, StringComparer.OrdinalIgnoreCase)], NotKnown = notKnown,
        };
    }

    public async Task<(DependencyReviewResult? Result, string? Error)> RunAsync(SourceDependencyReviewRequest request, CancellationToken ct = default)
    {
        var snapshots = await sources.ListAsync(request.EnvironmentId, ct);
        var (selected, error) = Validate(request, snapshots, sources.SourceAnalysisEnabled);
        if (selected is null) return (null, error);
        var inputs = selected.Select(s =>
        {
            var name = IdentityOf(s).DisplayName;
            var over = request.ConfigOverrides.FirstOrDefault(o => string.Equals(o.Repository, name, StringComparison.OrdinalIgnoreCase));
            // 2026-12-08 (gap #1): Terraform providers and modules from the snapshot's Infrastructure evidence join the declared dependencies.
            var evidence = TerraformDependencies.With(s.DependencyEvidence!, name, s.EvidenceDomains?.Infrastructure);
            return (SourceDependencyEvidenceExtractor.Input(name, s.Archive.Sha256, evidence, over is null ? null : (over.FileName, over.Content)), evidence);
        }).ToList();
        var scope = ReviewSourceEvidenceProvider.Scope(selected, Candidates(selected[0], snapshots), request.ExcludedSuggestions);
        var label = string.IsNullOrWhiteSpace(request.Label) ? string.Join(" + ", selected.Select(s => IdentityOf(s).DisplayName)) : request.Label.Trim();
        return (await reviews.ReviewAsync(label, inputs, scope, ct), null);
    }
}
