using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.TestCoverage;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

public sealed class TestCoverageReviewFindingsTests
{
    [Fact]
    public void No_findings_with_partial_coverage_is_ready_with_limits()
    {
        var result = new TestCoverageReviewResult
        {
            Partial = true,
            Inventory = new CoverageInventory { TestsDiscovered = 3, TestsAnalyzed = 3 },
            Limitations = ["Some imported execution evidence was unavailable."],
        };

        var findings = TestCoverageReviewFindings.Findings(result);
        var coverage = TestCoverageReviewFindings.Coverage(result);
        var summary = ReviewFindings.Summarize(findings, coverage);

        findings.Should().BeEmpty();
        summary.State.Should().Be(ReadinessState.ReadyWithLimits);
        summary.Line.Should().Contain("Partly reviewed");
    }
}
