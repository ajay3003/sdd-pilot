using BirkNext.SourceEvidence;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-08 (real-data check): which infrastructure sources the Dependency Review landing offers to include. Never included silently — the page
/// shows each one as an «Include …» button.
/// <list type="bullet">
/// <item><b>Project</b>: the project's other components (same application) that are infrastructure — by the role «Infrastructure evidence», or
/// because Source Analysis read the snapshot as «Infrastructure only» (imports made before roles were suggested have no role).</item>
/// <item><b>Unlinked</b>: infrastructure imported as a project of its own (every import of that application is «Infrastructure only»), e.g.
/// Terraform ZIPs imported before they were suggested as components. Offered separately, marked as not linked to this project.</item>
/// </list>
/// The project link is <see cref="SddProjectImportRecord.ApplicationId"/>; <see cref="SddProjectImportRecord.ProjectName"/> is the component's own name.
/// </summary>
public static class DependencyLandingInfrastructure
{
    public const string InfrastructureOnly = "Infrastructure only";
    private const string InfrastructureRole = nameof(ProjectImport.PackageEvidenceRole.Infrastructure);

    public static (List<ReviewSourceSnapshot> Project, List<ReviewSourceSnapshot> Unlinked) Find(
        IReadOnlyList<SddProjectImportRecord> imports, SddProjectImportRecord current, IReadOnlyList<ReviewSourceSnapshot> snapshots, string primaryRepositoryKey)
    {
        ReviewSourceSnapshot? SnapshotOf(SddProjectImportRecord i) => i.SourceSnapshotId is { } id ? snapshots.FirstOrDefault(s => s.SnapshotId == id) : null;
        bool SameProject(SddProjectImportRecord i) => current.ApplicationId is { Length: > 0 } app
            ? i.ApplicationId == app
            : string.Equals(i.ProjectName, current.ProjectName, StringComparison.OrdinalIgnoreCase);
        bool HasRole(SddProjectImportRecord i) => (i.ConfirmedRoles.Count > 0 ? i.ConfirmedRoles : i.DetectedRoles).Contains(InfrastructureRole);
        static bool IsInfrastructureOnly(ReviewSourceSnapshot? s) => s?.SourceStatus == InfrastructureOnly;

        var others = imports.Where(i => i.ImportId != current.ImportId).ToList();
        var project = others.Where(SameProject).Where(i => HasRole(i) || IsInfrastructureOnly(SnapshotOf(i))).Select(SnapshotOf);
        var unlinked = others.Where(i => !SameProject(i) && i.ApplicationId is { Length: > 0 })
            .GroupBy(i => i.ApplicationId!)
            .Where(g => g.All(i => IsInfrastructureOnly(SnapshotOf(i))))
            .SelectMany(g => g.Select(SnapshotOf));

        List<ReviewSourceSnapshot> Newest(IEnumerable<ReviewSourceSnapshot?> found, ISet<string> skip) => [.. found.OfType<ReviewSourceSnapshot>()
            .Where(s => s.RepositoryKey != primaryRepositoryKey && !skip.Contains(s.RepositoryKey))
            .GroupBy(s => s.RepositoryKey).Select(g => g.MaxBy(s => s.AnalyzedAt)!)
            .OrderBy(s => s.Repository, StringComparer.OrdinalIgnoreCase)];

        var projectList = Newest(project, new HashSet<string>());
        return (projectList, Newest(unlinked, projectList.Select(s => s.RepositoryKey).ToHashSet()));
    }
}
