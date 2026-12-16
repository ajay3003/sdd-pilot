using BirkNext.Reviews;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class AiChangeReviewFindingsTests
{
    [Fact]
    public void High_risk_requirement_is_high_and_execution_is_reported_as_unchecked()
    {
        var report = new AiChangeReviewResult("High",
            [new AiChangeReviewItem("REQ-1", "Duplicate cases are rejected", "Validation may change.", "High")],
            [new AiChangeReviewItem("TEST-1", "Reject duplicate cases", "This test may be affected.")], [], [], null, null);

        var findings = AiChangeReviewFindings.Findings(report);

        findings.Should().ContainSingle(f => f.Severity == ReviewSeverity.High && f.Nodes.Contains("requirement-REQ-1"));
        AiChangeReviewFindings.Coverage(report)!.Partial.Should().BeTrue();
        AiChangeReviewFindings.Coverage(report)!.NotChecked.Should().ContainSingle(x => x.What == "Test execution");
    }

    [Fact]
    public void Findings_and_coverage_are_absent_before_a_report_exists()
    {
        AiChangeReviewFindings.Findings(null).Should().BeEmpty();
        AiChangeReviewFindings.Coverage(null).Should().BeNull();
    }
}
