using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.TestEvidence;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class DeveloperTestReviewFindingsTests
{
    [Fact]
    public void Findings_and_coverage_are_absent_before_a_review_exists()
    {
        DeveloperTestReviewFindings.Findings(null).Should().BeNull();
        DeveloperTestReviewFindings.Coverage(null).Should().BeNull();
    }

    [Fact]
    public void Open_groups_become_findings_and_unreviewed_groups_are_not_counted_as_checked()
    {
        var view = View(Status: DevReviewStatus.PossibleGap);

        var findings = DeveloperTestReviewFindings.Findings(view)!;
        var coverage = DeveloperTestReviewFindings.Coverage(view)!;

        findings.Should().ContainSingle(f => f.Id == "group-1" && f.Severity == ReviewSeverity.Medium);
        coverage.Checked.Should().Be(0);
        coverage.Total.Should().Be(1);
    }

    [Fact]
    public void No_findings_with_new_groups_is_partial_not_green()
    {
        var view = View(Status: DevReviewStatus.NoFurtherTest) with
        {
            NewGroups = [new DevReviewGroup { GroupId = "new", Module = "module", DisplayName = "New group" }],
        };
        var findings = DeveloperTestReviewFindings.Findings(view)!;
        var coverage = DeveloperTestReviewFindings.Coverage(view)!;

        findings.Should().BeEmpty();
        coverage.Partial.Should().BeTrue();
        ReviewFindings.Summarize(findings, coverage).State.Should().Be(ReadinessState.ReadyWithLimits);
    }

    private static DevReviewPlanView View(DevReviewStatus Status)
    {
        var group = new DevReviewPlanGroup("group-1", "module", "Group one", 1, "fingerprint");
        var current = new DevReviewGroup { GroupId = group.GroupId, Module = group.Module, PrimaryFile = "tests.cs", TrackReason = "Source evidence" };
        var state = new DevReviewPlanGroupState(group, current,
            new DevReviewDecision { GroupId = group.GroupId, Status = Status }, false, null, [], [], []);
        return new DevReviewPlanView(Guid.NewGuid(), "Review", 1, "project", new DevReviewPlanContent(),
            new DevReviewModel { Groups = [current] }, [state], DateTimeOffset.UtcNow, "reviewer");
    }
}
