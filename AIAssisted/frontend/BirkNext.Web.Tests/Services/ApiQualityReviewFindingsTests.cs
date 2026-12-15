using BirkNext.ApiReview;
using BirkNext.Reviews;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class ApiQualityReviewFindingsTests
{
    [Fact]
    public void Maps_a_high_finding_to_its_diagram_target_and_keeps_qa_uppercase()
    {
        var report = Report();
        var findings = ApiQualityReviewFindings.Findings(report);
        var diagram = ApiQualityReviewFindings.DiagramFor(report);

        findings.Should().ContainSingle();
        ApiQualityReviewFindings.EvidenceBadges(report).Should().Equal("REST");
        findings[0].Severity.Should().Be(ReviewSeverity.High);
        findings[0].Environments.Should().Equal("QA");
        findings[0].Nodes.Should().Contain("target:service-1");
        diagram.Nodes.Should().Contain(n => n.Id == "target:service-1");
        diagram.Edges.Should().Contain(e => e.From == "target:service-1" && e.To == "operation:service-1:GET:/items");
    }

    [Fact]
    public void Production_reports_are_not_exposed_as_findings_or_diagrams()
    {
        var report = Report() with { Environment = new ApiReviewEnvironmentSnapshot { Name = "Production", IsProduction = true } };

        ApiQualityReviewFindings.Findings(report).Should().BeEmpty();
        ApiQualityReviewFindings.DiagramFor(report).Nodes.Should().BeEmpty();
        ApiQualityReviewFindings.EvidenceBadges(report).Should().NotContain("Production");
    }

    private static ApiReviewReport Report() => new()
    {
        Environment = new ApiReviewEnvironmentSnapshot { Name = "qa", IsProduction = false },
        Targets =
        [
            new ApiReviewTargetResult
            {
                Target = new ApiReviewTarget { TargetId = "service-1", ServiceName = "Items", ApiType = ApiReviewTargetType.Rest },
                Operations = [new ApiReviewOperationResult { Method = "GET", Path = "/items" }],
            },
        ],
        Findings =
        [
            new ApiReviewFinding { Id = "security-1", TargetId = "service-1", Severity = ApiReviewSeverity.High, Type = ApiReviewFindingType.Security,
                Title = "Response exposes internal error details", Check = "Error response", Description = "The response includes internal details.",
                Recommendation = "Return a generic error response", Evidence = ["HTTP 500 response"] },
        ],
    };
}
