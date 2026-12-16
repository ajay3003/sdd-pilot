using BirkNext.Reviews;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>Adapts saved structural documentation comparisons to the shared review page model.</summary>
public static class DocumentationDriftReviewFindings
{
    public static IReadOnlyList<ReviewFinding>? Findings(SddLifecycleState? state, IReadOnlyList<QualityArea> areas)
    {
        if (state is null || !areas.Any(a => a.Comparison is not null)) return null;
        return [.. DocumentationQuality.Findings(state, areas).Where(f => f.Classification != FindingClassification.Consistent)
            .Select(f => new ReviewFinding(f.Id, ShortTitle(f.Concept), Severity(f.Severity), $"{f.Module} · {f.Concern}")
            {
                Tip = f.Explanation,
                Fix = f.Classification == FindingClassification.Conflict ? "Decide which authored statement applies" : "Review the authored and generated evidence",
                Nodes = [AreaNode(f.ImportId, f.Module, f.Concern)],
                Evidence = Evidence(f),
            })];
    }

    public static ReviewCoverage? Coverage(IReadOnlyList<QualityArea> areas)
    {
        if (areas.Count == 0) return null;
        var uncheckedAreas = areas.Where(a => a.Status != QualityAreaStatus.Compared)
            .Select(a => new ReviewNotChecked($"{a.Module} · {DocumentationDriftComposite.ConcernLabel(a.Concern)}", a.Reason)).ToList();
        return new ReviewCoverage(areas.Count(a => a.Status == QualityAreaStatus.Compared), areas.Count)
        {
            Unit = "documentation areas",
            NotChecked = uncheckedAreas,
        };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(IReadOnlyList<QualityArea> areas) =>
        [.. areas.Select(a => new Diagram.DiagramNode(AreaNode(a.ImportId, a.Module, DocumentationDriftComposite.ConcernLabel(a.Concern)),
            $"{a.Module} · {DocumentationDriftComposite.ConcernLabel(a.Concern)}", a.Status.ToString(), a.Reason))];

    private static string AreaNode(string importId, string module, string concern) => $"area:{importId}:{module}:{concern}";

    private static IReadOnlyList<ReviewEvidence> Evidence(QualityFinding finding)
    {
        var evidence = finding.AuthoredReferences.Select(path => new ReviewEvidence("Authored evidence", path)).ToList();
        if (finding.GeneratedReference is { Length: > 0 } generated) evidence.Add(new ReviewEvidence("Generated evidence", generated));
        return evidence;
    }

    private static ReviewSeverity Severity(FindingSeverity severity) => severity switch
    {
        FindingSeverity.High => ReviewSeverity.High,
        FindingSeverity.Medium or FindingSeverity.NeedsReview => ReviewSeverity.Medium,
        FindingSeverity.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static string ShortTitle(string concept)
    {
        var words = concept.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? concept : string.Join(" ", words.Take(5)) + "…";
    }
}
