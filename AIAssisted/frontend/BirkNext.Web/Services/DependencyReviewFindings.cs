using System.Text.RegularExpressions;
using BirkNext.Dependencies;
using BirkNext.Reviews;
using BirkNext.Ui;
using R = BirkNext.Web.Services.DependencySourceResultPresentation;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (the ReviewPage job): Dependency Review's adapter onto the shared review model. A stored source review becomes ReviewFinding cards
/// (one per finding, grouped under its repository; the repository is its diagram node), a ReviewCoverage (repositories checked; the engine's informational findings
/// and unread manifests as «not checked: why»), the evidence badges (the package managers and update tool detected) and the «What was reviewed»
/// diagram (the reviewed sources, linked where one uses a package another publishes). The page builds none of this itself.
/// Severity: the engine never invents a security severity — «Needs review» is Medium, «Warning» Low (policy risks to review, not vulnerabilities).
/// </summary>
public static class DependencyReviewFindings
{
    /// <summary>The card id: the rule, then the finding's decision key (unique per repository and rule), so a card finds its decision.</summary>
    public static string IdOf(DependencyFinding finding, string decisionKey) => $"{finding.RuleId}|{decisionKey}";

    /// <summary>The decision key inside a card id.</summary>
    public static string DecisionKeyOf(string id) => id[(id.IndexOf('|') + 1)..];

    public static ReviewSeverity Severity(DependencyFindingSeverity severity) => severity switch
    {
        DependencyFindingSeverity.NeedsReview => ReviewSeverity.Medium,
        DependencyFindingSeverity.Warning => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    /// <summary>
    /// The findings needing review (the groups the page shows after its decision filter): one card per finding, its repository as the area, so
    /// the summary counts what a decision counts (a dismissal lowers both by one). A rule number in the title keeps two findings of one rule apart.
    /// </summary>
    public static IReadOnlyList<ReviewFinding> Findings(IEnumerable<DependencyReviewPresentation.FindingGroup> groups, IReadOnlyDictionary<DependencyFinding, string> decisionKeys) =>
        [.. groups.SelectMany(g => g.Findings.Select(f => (Group: g, f.Repository, f.Finding))).Select(x =>
        {
            var finding = x.Finding;
            var title = finding.RuleIndex is { } rule && x.Group.Findings.Count(o => o.Repository == x.Repository) > 1 ? $"{finding.Title} (rule #{rule})" : finding.Title;
            return new ReviewFinding(IdOf(finding, decisionKeys.GetValueOrDefault(finding) ?? $"{x.Repository}|{finding.RuleIndex}"), title, Severity(finding.Severity), x.Repository)
            {
                Fix = R.Action(finding.RuleId),
                Tip = R.WhyItMatters(finding.RuleId) is { Length: > 0 } why ? why : null,
                Nodes = [x.Repository],
                Evidence = [.. EvidenceOf(x.Repository, finding)],
            };
        })];

    private static readonly Regex FileLine = new(@"^(?<file>[\w./\\-]+\.[A-Za-z0-9]+)(?::(?<line>\d+))?$", RegexOptions.Compiled);

    private static IEnumerable<ReviewEvidence> EvidenceOf(string repository, DependencyFinding finding)
    {
        var where = finding.RuleIndex is { } rule ? $"{repository} · rule #{rule}" : repository;
        yield return new ReviewEvidence(finding.Detail.Length > 0 ? $"{where}: {finding.Detail}" : where);
        foreach (var item in finding.Evidence)
        {
            var match = FileLine.Match(item.Trim());
            yield return match.Success
                ? new ReviewEvidence(repository, match.Groups["file"].Value, match.Groups["line"].Success ? int.Parse(match.Groups["line"].Value) : 0)
                : new ReviewEvidence(item);
        }
    }

    /// <summary>Repositories checked of those in the review; what the offline review could not evaluate is «not checked: why».</summary>
    public static ReviewCoverage Coverage(DependencyReviewResult result)
    {
        var notChecked = new List<ReviewNotChecked>();
        foreach (var group in R.Limitations(result))
            notChecked.Add(new(group.Findings[0].Finding.Title, string.Join(", ", group.Findings.Select(f => f.Repository).Distinct(StringComparer.Ordinal))));
        foreach (var repo in result.Repositories.Where(r => r.UnsupportedManifests.Count > 0))
            notChecked.Add(new("Manifests this review does not read", $"{repo.Repository}: {string.Join(", ", repo.UnsupportedManifests.Select(ManifestKind).Distinct())}"));
        var assessed = result.Repositories.Count(r => r.Coverage != RenovateCoverage.NotAssessed);
        return new ReviewCoverage(assessed, result.Repositories.Count) { Unit = result.Repositories.Count == 1 ? "repository" : "repositories", NotChecked = notChecked };
    }

    /// <summary>What was detected: the package managers with declared dependencies, and the update tool when it is configured.</summary>
    public static IReadOnlyList<string> Evidence(DependencyReviewResult result)
    {
        var found = result.Repositories.SelectMany(r => r.Managers.Where(m => m.Dependencies > 0).Select(m => ManagerName(m.Manager))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (result.Repositories.Any(r => r.ConfigFiles.Count > 0)) found.Insert(0, "Renovate");
        return found;
    }

    /// <summary>Manifests found but not read by this review (a limit each), by kind, never by file name.</summary>
    public static IReadOnlyList<string> EvidenceLimits(DependencyReviewResult result) =>
        [.. result.Repositories.SelectMany(r => r.UnsupportedManifests).Select(ManifestKind).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The reviewed sources.</summary>
    public static IReadOnlyList<Diagram.DiagramNode> Nodes(DependencyReviewResult result)
    {
        var primary = result.SourceScope?.Primary.Repository;
        return [.. result.Repositories.Select(r => new Diagram.DiagramNode(r.Repository, r.Repository, primary is null ? null : r.Repository == primary ? "project" : "related source",
            $"{r.Dependencies.Count} declared dependencies"))];
    }

    /// <summary>Who uses whose packages: one arrow from the source that publishes a package to each reviewed source that references it.</summary>
    public static IReadOnlyList<Diagram.DiagramEdge> Edges(DependencyReviewResult result)
    {
        var reviewed = result.Repositories.Select(r => r.Repository).ToHashSet(StringComparer.Ordinal);
        return [.. result.SourceRelationships.Where(r => reviewed.Contains(r.FromRepository) && reviewed.Contains(r.ToRepository) && r.FromRepository != r.ToRepository)
            .GroupBy(r => (r.ToRepository, r.FromRepository))
            .Select(g => new Diagram.DiagramEdge(g.Key.ToRepository, g.Key.FromRepository, $"uses {string.Join(", ", g.Select(r => r.PackageName).Distinct(StringComparer.OrdinalIgnoreCase).Take(5))}"))];
    }

    public static UiColor CategoryColor(ReviewCategoryState state) => state switch
    {
        ReviewCategoryState.Ready => UiColor.Success,
        ReviewCategoryState.NeedsReview or ReviewCategoryState.Issue or ReviewCategoryState.Missing => UiColor.Warning,
        ReviewCategoryState.Partial => UiColor.Info,
        _ => UiColor.Neutral,
    };

    private static string ManagerName(string manager) => manager.ToLowerInvariant() switch
    {
        "nuget" => "NuGet",
        "npm" => "npm",
        "dockerfile" or "docker-compose" => "Docker",
        "azure-pipelines" => "Azure Pipelines",
        "github-actions" => "GitHub Actions",
        "terraform" => "Terraform",
        "maven" => "Maven",
        "gradle" => "Gradle",
        "pip_requirements" or "pip-compile" or "pep621" => "Python",
        _ => manager,
    };

    private static string ManifestKind(string path)
    {
        var name = path.Replace('\\', '/').Split('/').Last().ToLowerInvariant();
        return name switch
        {
            "pom.xml" => "Maven",
            "go.mod" => "Go modules",
            "cargo.toml" => "Cargo",
            "gemfile" => "Bundler",
            "composer.json" => "Composer",
            "requirements.txt" or "pyproject.toml" or "pipfile" => "Python",
            "package.json" => "npm",
            "packages.config" => "NuGet (old format)",
            _ when name.EndsWith(".gradle", StringComparison.Ordinal) || name.EndsWith(".gradle.kts", StringComparison.Ordinal) => "Gradle",
            _ => "Other manifests",
        };
    }
}
