using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class IntegrationOpenDependencyAnalyzerTests
{
    [Fact]
    public void Open_external_dependency_is_a_low_limit_with_item_and_source_reference()
    {
        var findings = IntegrationOpenDependencyAnalyzer.Analyze([
            new("Specification", "specs/001-messaging/spec.md", "## Open questions\n- OQ-14: MU must confirm routing (DEP-03).")
        ], "receipt-integration");

        findings.Should().ContainSingle();
        findings[0].Id.Should().Contain("I-OPENDEP");
        findings[0].Title.Should().Contain("confirmation");
        findings[0].Severity.Should().Be(BirkNext.Reviews.ReviewSeverity.Low);
        findings[0].Nodes.Should().Contain("integration:receipt-integration");
        findings[0].Evidence.Should().ContainSingle(e => e.Text.Contains("OQ-14") && e.Text.Contains("DEP-03")
            && e.File == "specs/001-messaging/spec.md" && e.Line == 2);
    }

    [Fact]
    public void Resolved_dependency_is_not_reported()
    {
        IntegrationOpenDependencyAnalyzer.Analyze([
            new("Plan", "plan.md", "- DEP-03 confirmed by MU; routing is agreed.")
        ]).Should().BeEmpty();
    }

    [Fact]
    public void No_specification_or_open_dependency_produces_nothing()
    {
        IntegrationOpenDependencyAnalyzer.Analyze([]).Should().BeEmpty();
        IntegrationOpenDependencyAnalyzer.Analyze([
            new("Specification", "spec.md", "All routes are confirmed and implemented.")
        ]).Should().BeEmpty();
    }
}
