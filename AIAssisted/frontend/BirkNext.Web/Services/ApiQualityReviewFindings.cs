using BirkNext.ApiReview;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps an API review report to the shared ReviewPage result model.</summary>
public static class ApiQualityReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(ApiReviewReport? report)
    {
        if (report is null || report.Environment.IsProduction) return [];
        var targetIds = report.Targets.Select(t => t.Target.TargetId).ToHashSet(StringComparer.Ordinal);
        return [.. ApiReviewPresentation.LogicalIssues(report).Where(issue => issue.Sources.Count > 0).Select(issue =>
        {
            var sources = issue.Sources;
            var first = sources[0];
            var evidence = sources.SelectMany(f => f.Evidence.Prepend(f.Check))
                .Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.Ordinal).Select(e => new ReviewEvidence(e)).ToList();
            return new ReviewFinding(issue.Key, ShortTitle(issue.Title), Severity(issue.Severity), ApiReviewPresentation.FindingArea(issue.Type))
            {
                Environments = string.IsNullOrWhiteSpace(report.Environment.Name) || ReviewFindings.IsProduction(report.Environment.Name) ? [] : [ReviewFindings.EnvironmentLabel(report.Environment.Name)],
                Fix = string.IsNullOrWhiteSpace(first.Recommendation) ? "Review the API behavior" : first.Recommendation,
                Tip = string.Join(" ", sources.Select(f => f.Description).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct()),
                Nodes = [.. sources.Select(f => f.TargetId).Where(targetIds.Contains).Distinct(StringComparer.Ordinal).Select(TargetNode)],
                Evidence = evidence,
            };
        })];
    }

    public static ReviewCoverage? Coverage(ApiReviewReport? report)
    {
        if (report is null || report.Environment.IsProduction) return null;
        var rows = ApiReviewPostRunPresentation.Coverage(report);
        var gaps = rows.Where(r => r.Limited).Select(r => new ReviewNotChecked(r.Domain, r.Reason ?? r.State));
        return new ReviewCoverage(rows.Count - rows.Count(r => r.Limited), rows.Count)
        {
            Unit = "review areas",
            NotChecked = [.. gaps],
        };
    }

    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) DiagramFor(ApiReviewReport? report)
    {
        if (report is null || report.Environment.IsProduction) return ([], []);
        var targets = report.Targets;
        var nodes = new List<Diagram.DiagramNode>();
        var edges = new List<Diagram.DiagramEdge>();
        foreach (var target in targets)
        {
            var id = TargetNode(target.Target.TargetId);
            nodes.Add(new(id, target.Target.ServiceName, target.Target.ApiType.ToString()));
            foreach (var operation in target.Operations)
            {
                var opId = $"operation:{target.Target.TargetId}:{operation.Method}:{operation.Path}";
                nodes.Add(new(opId, $"{operation.Method} {operation.Path}", "operation"));
                edges.Add(new(id, opId, "reviewed"));
            }
        }
        return (nodes, edges);
    }

    public static IReadOnlyList<string> EvidenceBadges(ApiReviewReport? report) => report is null ? [] :
        [.. report.Targets.Select(t => t.Target.ApiType).Distinct().OrderBy(t => t).Select(t => t == ApiReviewTargetType.Rest ? "REST" : "GraphQL")];

    private static string TargetNode(string targetId) => $"target:{targetId}";

    private static ReviewSeverity Severity(ApiReviewSeverity severity) => severity switch
    {
        ApiReviewSeverity.Critical => ReviewSeverity.Critical,
        ApiReviewSeverity.High => ReviewSeverity.High,
        ApiReviewSeverity.Medium => ReviewSeverity.Medium,
        ApiReviewSeverity.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static string ShortTitle(string? title)
    {
        var words = (title ?? "API finding").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? string.Join(" ", words) : string.Join(" ", words.Take(6));
    }
}
