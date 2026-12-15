using BirkNext.PipelineReview;
using BirkNext.Reviews;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class PipelineReviewFindingsTests
{
    private static ReviewedPipeline Pipeline(string environment, params PipelineTriggerSummary[] triggers) => new()
    {
        Id = "qa-release",
        Name = "QA release",
        File = "pipelines/qa.yml",
        Environments = [environment],
        Triggers = [.. triggers],
    };

    private static PipelineTriggerSummary Trigger(string text) => new("Trigger", text, [], [], [], null);

    [Fact]
    public void Manual_QA_deployment_is_a_low_limit()
    {
        var result = new PipelineReviewResult { Pipelines = [Pipeline("QA", Trigger("trigger: none"), Trigger("pr: none"))] };

        var finding = PipelineReviewFindings.Findings(result).Should().ContainSingle().Subject;
        finding.Id.Should().StartWith("P-MANQA:");
        finding.Severity.Should().Be(ReviewSeverity.Low);
        finding.Environments.Should().Equal("QA");
        finding.Tip.Should().Be("QA is only updated when someone starts the pipeline by hand.");
    }

    [Fact]
    public void Automatic_branch_trigger_has_no_manual_QA_finding()
    {
        var result = new PipelineReviewResult { Pipelines = [Pipeline("QA", Trigger("trigger: branches: main"), Trigger("pr: branches: main"))] };

        PipelineReviewFindings.Findings(result).Should().BeEmpty();
    }

    [Fact]
    public void Review_projection_removes_production_values_from_every_environment_surface()
    {
        var result = new PipelineReviewResult
        {
            Pipelines = [Pipeline("Production") with { Id = "prod", Name = "Production release" },
                Pipeline("QA") with { Id = "qa", Name = "QA and release", Environments = ["QA", "Production"] }],
            DeliveryPath = ["QA", "PROD"],
            Environments = [new EnvironmentSummary { Environment = "Production", Pipelines = ["prod"] }, new EnvironmentSummary { Environment = "QA", Pipelines = ["qa"] }],
        };

        var visible = PipelineReviewFindings.WithoutProduction(result);

        visible.Pipelines.SelectMany(p => p.Environments).Should().NotContain(e => BirkNext.SourceDomains.InfrastructureProduction.Marked(e));
        visible.Pipelines.Select(p => p.Id).Should().Contain("qa").And.NotContain("prod");
        visible.DeliveryPath.Should().Equal("QA");
        visible.Environments.Select(e => e.Environment).Should().Equal("QA");
    }
    [Fact]
    public void Production_pipeline_is_not_shown_as_a_manual_QA_finding()
    {
        var result = new PipelineReviewResult { Pipelines = [Pipeline("Production", Trigger("trigger: none"), Trigger("pr: none"))] };

        PipelineReviewFindings.Findings(result).Should().BeEmpty();
    }
}
