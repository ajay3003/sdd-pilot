using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class TaskAlignmentReviewFindingsTests
{
    [Fact]
    public void Findings_map_deviations_and_review_questions_but_not_successful_links()
    {
        var report = new AlignmentReport
        {
            TotalTasks = 3,
            Findings =
            [
                Finding("T-1", AlignmentStatus.PossibleDeviation, AlignmentRisk.High),
                Finding("T-2", AlignmentStatus.NeedsReview, AlignmentRisk.High),
                Finding("T-3", AlignmentStatus.Linked, AlignmentRisk.Low),
            ],
        };

        var findings = TaskAlignmentReviewFindings.Findings(report)!;

        findings.Should().HaveCount(2);
        findings.Should().ContainSingle(f => f.Id == "T-1" && f.Severity == ReviewSeverity.High);
        findings.Should().ContainSingle(f => f.Id == "T-2" && f.Severity == ReviewSeverity.Medium);
        TaskAlignmentReviewFindings.Coverage(report)!.Partial.Should().BeFalse();
        ReviewFindings.Summarize(TaskAlignmentReviewFindings.Findings(new AlignmentReport
        {
            TotalTasks = 1,
            Findings = [Finding("T-3", AlignmentStatus.Linked, AlignmentRisk.Low)],
        }), TaskAlignmentReviewFindings.Coverage(new AlignmentReport
        {
            TotalTasks = 1,
            Findings = [Finding("T-3", AlignmentStatus.Linked, AlignmentRisk.Low)],
        })).State.Should().Be(BirkNext.Readiness.ReadinessState.Ready, "a classified clean task and full coverage may be green");
    }

    [Fact]
    public void Findings_and_coverage_are_absent_before_analysis()
    {
        TaskAlignmentReviewFindings.Findings(null).Should().BeNull();
        TaskAlignmentReviewFindings.Coverage(null).Should().BeNull();
    }

    [Fact]
    public void An_empty_task_artifact_is_partial_not_green()
    {
        var coverage = TaskAlignmentReviewFindings.Coverage(new AlignmentReport());

        coverage.Should().NotBeNull();
        ReviewFindings.Summarize([], coverage).State.Should().Be(BirkNext.Readiness.ReadinessState.ReadyWithLimits);
    }

    private static TaskFinding Finding(string id, AlignmentStatus status, AlignmentRisk risk) => new()
    {
        TaskId = id,
        Title = "Review the task requirement",
        Status = status,
        Risk = risk,
        Reason = "The authored relationship needs checking.",
        RecommendedAction = "Review the linked authored evidence",
    };
}
