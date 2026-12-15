using BirkNext.Applicability;
using BirkNext.PerformanceTests;
using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.Web.Services;
using Xunit;

namespace BirkNext.Web.Tests.Services;

public sealed class PerformanceTestReviewFindingsTests
{
    [Fact]
    public void Required_miss_is_high_and_advisory_miss_is_a_limit()
    {
        var run = new PerformanceTestRun
        {
            EnvironmentType = "QA",
            State = PerformanceRunState.Completed,
            Metrics = new PerformanceMetrics { RequestCount = 20 },
            DefinitionSnapshot = new PerformanceTestDefinition
            {
                Thresholds =
                [
                    new() { Id = "required-p95", Metric = PerformanceMetric.LatencyP95Ms, Value = 300, Severity = ThresholdSeverity.Required },
                    new() { Id = "advisory-error", Metric = PerformanceMetric.ErrorRatePercent, Value = 2, Severity = ThresholdSeverity.Advisory },
                ],
            },
            ThresholdResults =
            [
                new() { ThresholdId = "required-p95", Metric = PerformanceMetric.LatencyP95Ms, Expected = 300, Measured = 420, Severity = ThresholdSeverity.Required, Outcome = CheckOutcome.Fail, Explanation = "p95 exceeded" },
                new() { ThresholdId = "advisory-error", Metric = PerformanceMetric.ErrorRatePercent, Expected = 2, Measured = 3, Severity = ThresholdSeverity.Advisory, Outcome = CheckOutcome.Warning, Explanation = "advisory exceeded" },
            ],
        };

        var findings = PerformanceTestReviewFindings.Findings(run);

        Assert.Equal([ReviewSeverity.High, ReviewSeverity.Medium], findings.Select(f => f.Severity));
        Assert.All(findings, f => Assert.Equal("QA", Assert.Single(f.Environments)));
        Assert.Equal(2, PerformanceTestReviewFindings.Coverage(run)!.Checked);
    }

    [Fact]
    public void Unassessed_threshold_and_missing_metrics_are_reported_as_limits()
    {
        var run = new PerformanceTestRun
        {
            EnvironmentType = "TEST",
            State = PerformanceRunState.TimedOut,
            StateReason = "The load generator stopped before metrics were collected.",
            MetricsPartial = true,
            DefinitionSnapshot = new() { Thresholds = [new() { Id = "p95", Metric = PerformanceMetric.LatencyP95Ms }] },
            ThresholdResults = [new() { ThresholdId = "p95", Outcome = CheckOutcome.NotAssessed }],
        };

        var coverage = PerformanceTestReviewFindings.Coverage(run)!;
        var findings = PerformanceTestReviewFindings.Findings(run);

        Assert.True(coverage.Partial);
        Assert.Contains(coverage.NotChecked, item => item.What == "Load metrics");
        Assert.Contains(findings, finding => finding.Id == "run-incomplete" && finding.Severity == ReviewSeverity.Medium);
    }

    [Fact]
    public void No_run_has_no_result_and_production_evidence_is_never_projected()
    {
        Assert.Empty(PerformanceTestReviewFindings.Findings(null));
        var production = new PerformanceTestRun { EnvironmentType = "Production" };

        Assert.Empty(PerformanceTestReviewFindings.Findings(production));
        Assert.Null(PerformanceTestReviewFindings.Coverage(production));
        Assert.Empty(PerformanceTestReviewFindings.DiagramFor(production).Nodes);
    }
}
