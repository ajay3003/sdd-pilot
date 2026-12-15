using BirkNext.Applicability;
using BirkNext.PerformanceTests;
using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.Ui;
using System.Globalization;
using ReviewCoverage = BirkNext.Reviews.ReviewCoverage;

namespace BirkNext.Web.Services;

/// <summary>Projects one immutable performance run into the shared review summary, findings, coverage and diagram.</summary>
public static class PerformanceTestReviewFindings
{
    private const string TargetNode = "target";

    public static IReadOnlyList<ReviewFinding> Findings(PerformanceTestRun? run)
    {
        if (run is null || ReviewFindings.IsProduction(run.EnvironmentType)) return [];

        var findings = new List<ReviewFinding>();
        foreach (var result in run.ThresholdResults.Where(r => r.Outcome is CheckOutcome.Fail or CheckOutcome.Warning))
        {
            var required = result.Severity == ThresholdSeverity.Required && result.Outcome == CheckOutcome.Fail;
            findings.Add(new ReviewFinding($"threshold:{result.ThresholdId}",
                $"{PerformanceTestRules.Label(result.Metric)} threshold missed",
                required ? ReviewSeverity.High : ReviewSeverity.Medium,
                "Performance thresholds")
            {
                Environments = [run.EnvironmentType],
                Fix = required ? "Review the target or adjust its required threshold" : "Review the advisory threshold",
                Tip = result.Explanation,
                Nodes = [TargetNode],
                Evidence = [new ReviewEvidence($"Measured {result.Measured?.ToString("0.##", CultureInfo.InvariantCulture) ?? "not available"}; expected {result.Operator} {result.Expected:0.##}")],
            });
        }

        foreach (var regression in run.Drift?.Findings ?? [])
        {
            findings.Add(new ReviewFinding($"drift:{regression.Metric}", $"{PerformanceTestRules.Label(regression.Metric)} regressed from baseline",
                regression.Severity == ThresholdSeverity.Required ? ReviewSeverity.High : ReviewSeverity.Medium, "Baseline comparison")
            {
                Environments = [run.EnvironmentType],
                Fix = "Review the change against the accepted baseline",
                Tip = $"Changed by {regression.Delta:0.##}; policy: {regression.Policy}",
                Nodes = [TargetNode],
                Evidence = [new ReviewEvidence($"Baseline {regression.Baseline:0.##}; current {regression.Current:0.##}")],
            });
        }

        if (run.State is PerformanceRunState.ExecutionFailed or PerformanceRunState.TimedOut or PerformanceRunState.Cancelled or PerformanceRunState.Blocked)
        {
            findings.Add(new ReviewFinding("run-incomplete", "Performance run did not complete", ReviewSeverity.Medium, "Run execution")
            {
                Environments = [run.EnvironmentType],
                Fix = "Review the run details and resolve the reported cause",
                Tip = run.StateReason,
                Nodes = [TargetNode],
                Evidence = [new ReviewEvidence($"Run state: {run.State}")],
            });
        }

        return findings;
    }

    public static ReviewCoverage? Coverage(PerformanceTestRun? run)
    {
        if (run is null || ReviewFindings.IsProduction(run.EnvironmentType)) return null;
        var expected = run.DefinitionSnapshot.Thresholds.Count;
        var assessed = run.ThresholdResults.Count(r => r.Outcome != CheckOutcome.NotAssessed);
        var missing = expected - assessed;
        var notChecked = new List<ReviewNotChecked>();
        if (expected == 0) notChecked.Add(new("Performance thresholds", "No explicit threshold was configured; measured values are not a pass."));
        else if (missing > 0) notChecked.Add(new("Performance thresholds", $"{missing} configured threshold(s) were not assessed because the run did not produce complete metrics."));
        if (run.Metrics is null) notChecked.Add(new("Load metrics", run.StateReason ?? "The run has no completed metric evidence."));
        if (run.MetricsPartial) notChecked.Add(new("Full workload", "The run ended before all configured load was measured."));
        if (run.Drift is { State: PerformanceDriftState.NotComparable } drift)
            notChecked.Add(new("Baseline comparison", string.Join(" ", drift.CompatibilityNotes)));

        return new ReviewCoverage(Math.Min(assessed, expected), expected)
        {
            Unit = expected == 1 ? "threshold" : "thresholds",
            NotChecked = notChecked,
        };
    }

    public static IReadOnlyList<string> Evidence(string? provider) =>
        string.IsNullOrWhiteSpace(provider) ? [] : [provider.Trim()];

    public static IReadOnlyList<string> Evidence(PerformanceTestRun? run) => Evidence(run?.ProviderId);

    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) DiagramFor(PerformanceTestRun? run)
    {
        if (run is null || ReviewFindings.IsProduction(run.EnvironmentType)) return ([], []);
        var nodes = new List<Diagram.DiagramNode> { new(TargetNode, "Test target", "target", run.TargetOrigin) };
        var edges = new List<Diagram.DiagramEdge>();
        string previous = TargetNode;
        foreach (var step in run.DefinitionSnapshot.Scenario.Steps)
        {
            var id = $"step:{step.Id}";
            nodes.Add(new(id, string.IsNullOrWhiteSpace(step.Name) ? "Request" : step.Name, "step", step.RelativePath));
            edges.Add(new(previous, id));
            previous = id;
        }
        return (nodes, edges);
    }

    public static string? Identity(PerformanceTestRun? run) => run is null || ReviewFindings.IsProduction(run.EnvironmentType)
        ? null
        : $"{ReviewFindings.EnvironmentLabel(run.EnvironmentType)} · {run.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}";
}
