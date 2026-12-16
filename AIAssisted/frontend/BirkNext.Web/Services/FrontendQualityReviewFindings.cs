using BirkNext.Reviews;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>Maps one completed frontend review to the common ReviewPage summary and finding cards.</summary>
public static class FrontendQualityReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(FrontendQualityReviewReport? report)
    {
        if (report is null) return [];
        if (report.LogicalIssues.Count > 0)
            return [.. report.LogicalIssues.Where(issue => !issue.Derived).Select(issue =>
        {
            var severity = issue.Derived || issue.Informational ? ReviewSeverity.Info : Severity(issue.PrimarySeverity);
            var node = Node(issue.Category);
            var evidence = issue.FindingInstances
                .SelectMany(instance => instance.SanitizedEvidence.Select(text => new ReviewEvidence(text)))
                .Take(12).ToList();
            return new ReviewFinding(issue.LogicalId, ShortTitle(issue.CanonicalTitle), severity, Category(issue.Category))
            {
                Fix = issue.IsActionable ? ShortAction(issue.Recommendation) : null,
                Tip = issue.CanonicalTitle == ShortTitle(issue.CanonicalTitle) ? issue.GroupingReason : issue.CanonicalTitle,
                Nodes = [node],
                Evidence = evidence,
            };
        })];

        return [.. report.Findings.Select(finding => new ReviewFinding(finding.Id, ShortTitle(finding.Title), Severity(finding.Severity), Category(finding.Category))
        {
            Fix = finding.Origin == FrontendQualityFindingOrigin.Derived ? null : ShortAction(finding.Recommendation),
            Tip = finding.Description,
            Evidence = [.. finding.Evidence.Select(text => new ReviewEvidence(text))],
            Nodes = [Node(finding.Category)],
        })];
    }

    public static ReviewCoverage? Coverage(FrontendQualityReviewReport? report)
    {
        if (report is null) return null;
        var outcomes = report.EngineOutcomes.Where(outcome => !FrontendQualityCoverage.IsInactive(outcome)).ToList();
        if (outcomes.Count == 0 && report.CategoryScores.Count > 0)
        {
            var checkedCategories = report.CategoryScores.Count(score => score.Assessed);
            var gaps = report.CategoryScores.Where(score => !score.Assessed)
                .Select(score => new ReviewNotChecked(Category(score.Category), score.NotAssessedReason ?? "This category was not assessed."))
                .ToList();
            return new ReviewCoverage(checkedCategories, report.CategoryScores.Count) { Unit = "categories", NotChecked = gaps };
        }
        var notChecked = outcomes.Where(outcome => outcome.ExecutionState != FrontendQualityEngineExecutionState.Assessed)
            .Select(outcome => new ReviewNotChecked(outcome.DisplayName,
                outcome.SanitizedFailureReason ?? outcome.ReadinessReason ?? outcome.ExecutionState.ToString()))
            .ToList();
        var checkedCount = outcomes.Count(outcome => outcome.ExecutionState == FrontendQualityEngineExecutionState.Assessed);
        if (outcomes.Count == 0)
            notChecked.Add(new ReviewNotChecked("Frontend evidence", "No review engines were active for this run."));
        if (report.Completeness == AssessmentCompleteness.Partial && notChecked.Count == 0)
            notChecked.Add(new ReviewNotChecked("Frontend evidence", "Some required review evidence was unavailable."));
        return new ReviewCoverage(checkedCount, outcomes.Count)
        {
            Unit = "engines",
            NotChecked = notChecked,
        };
    }

    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) DiagramFor(FrontendQualityReviewReport? report)
    {
        if (report is null) return ([], []);
        var categories = report.LogicalIssues.Select(issue => issue.Category).Concat(report.CategoryScores.Select(score => score.Category)).Distinct().ToList();
        var nodes = categories.Select(category => new Diagram.DiagramNode(Node(category), Category(category), "category")).ToList();
        var edges = new List<Diagram.DiagramEdge>();
        foreach (var outcome in report.EngineOutcomes.Where(outcome => !FrontendQualityCoverage.IsInactive(outcome)))
        {
            var engineId = $"engine:{outcome.EngineId}";
            var engineLabel = string.IsNullOrWhiteSpace(outcome.DisplayName) ? outcome.EngineId.ToString() : outcome.DisplayName;
            if (nodes.All(node => node.Id != engineId)) nodes.Add(new Diagram.DiagramNode(engineId, engineLabel, "engine"));
            foreach (var category in categories)
            {
                if (report.LogicalIssues.Any(issue => issue.Category == category && issue.Sources.Contains(outcome.EngineId)))
                    edges.Add(new Diagram.DiagramEdge(Node(category), engineId, "observed"));
            }
        }
        return (nodes, edges);
    }

    public static IReadOnlyList<string> Evidence(FrontendQualityReviewReport? report) => report is null
        ? []
        : report.EngineOutcomes.Where(outcome => outcome.ExecutionState != FrontendQualityEngineExecutionState.NotApplicable)
            .Select(outcome => outcome.DisplayName).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().Order().ToList();

    private static ReviewSeverity Severity(FrontendQualitySeverity severity) => severity switch
    {
        FrontendQualitySeverity.Critical => ReviewSeverity.Critical,
        FrontendQualitySeverity.High => ReviewSeverity.High,
        FrontendQualitySeverity.Medium => ReviewSeverity.Medium,
        FrontendQualitySeverity.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static string Category(FrontendQualityCategory category) => category == FrontendQualityCategory.Readiness ? "Readiness" : category.ToString();

    private static string Node(FrontendQualityCategory category) => $"category:{category}";

    private static string ShortTitle(string title)
    {
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? title : string.Join(" ", words.Take(5)) + "…";
    }

    private static string? ShortAction(string recommendation)
    {
        if (string.IsNullOrWhiteSpace(recommendation)) return null;
        var words = recommendation.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 12 ? recommendation : string.Join(" ", words.Take(11)) + "…";
    }
}
