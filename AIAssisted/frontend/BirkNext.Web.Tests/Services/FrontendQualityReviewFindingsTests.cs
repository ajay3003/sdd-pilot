using BirkNext.Reviews;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class FrontendQualityReviewFindingsTests
{
    [Fact]
    public void High_issue_keeps_its_severity_and_fix_for_the_shared_review_page()
    {
        var report = new FrontendQualityReviewReport
        {
            LogicalIssues =
            [
                new FrontendQualityLogicalIssue
                {
                    LogicalId = "csp-missing", CanonicalTitle = "Content security policy is missing on the landing page",
                    PrimarySeverity = FrontendQualitySeverity.High, Category = FrontendQualityCategory.Security,
                    Recommendation = "Add a restrictive content security policy.",
                },
            ],
        };

        var finding = FrontendQualityReviewFindings.Findings(report).Should().ContainSingle().Subject;
        finding.Severity.Should().Be(ReviewSeverity.High);
        finding.Title.Should().Be("Content security policy is missing…");
        finding.Fix.Should().Be("Add a restrictive content security policy.");
        finding.Nodes.Should().Contain("category:Security");
    }

    [Fact]
    public void Missing_active_engine_coverage_is_a_limit()
    {
        var report = new FrontendQualityReviewReport
        {
            EngineOutcomes =
            [
                new FrontendQualityEngineOutcome
                {
                    EngineId = FrontendQualityEngineId.Accessibility, DisplayName = "Accessibility", Enabled = true,
                    Requirement = FrontendQualityEngineRequirement.Required, ExecutionState = FrontendQualityEngineExecutionState.EngineError,
                    SanitizedFailureReason = "Browser could not start.",
                },
            ],
        };

        var coverage = FrontendQualityReviewFindings.Coverage(report)!;
        coverage.Partial.Should().BeTrue();
        coverage.Checked.Should().Be(0);
        coverage.Total.Should().Be(1);
        coverage.NotChecked.Should().ContainSingle().Which.Why.Should().Be("Browser could not start.");
    }
}
