using BirkNext.AzureEnvironment;
using BirkNext.Reviews;
using BirkNext.Readiness;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class AzureEnvironmentReviewFindingsTests
{
    [Fact]
    public void No_review_result_is_shown_before_a_snapshot_exists()
    {
        AzureEnvironmentReviewFindings.Findings(null).Should().BeNull();
        AzureEnvironmentReviewFindings.Coverage(null).Should().BeNull();
    }

    [Fact]
    public void Review_observations_and_relationships_share_the_snapshot_data()
    {
        var snapshot = Snapshot();

        var findings = AzureEnvironmentReviewFindings.Findings(snapshot)!;
        var coverage = AzureEnvironmentReviewFindings.Coverage(snapshot)!;
        var nodes = AzureEnvironmentReviewFindings.Nodes(snapshot);
        var edges = AzureEnvironmentReviewFindings.Edges(snapshot);

        findings.Should().ContainSingle(f => f.Id == "observation:/resource/app:publicNetworkAccess" && f.Severity == ReviewSeverity.Medium);
        findings.Should().ContainSingle(f => f.Id.StartsWith("capability:", StringComparison.Ordinal) && f.Severity == ReviewSeverity.Medium);
        coverage.Partial.Should().BeTrue();
        nodes.Should().Contain(n => n.Id == AzureEnvironmentReviewFindings.ResourceNode("/resource/app"));
        edges.Should().ContainSingle(e => e.From == AzureEnvironmentReviewFindings.ResourceNode("/resource/app"));
        ReviewFindings.Summarize(findings, coverage).State.Should().Be(ReadinessState.ReadyWithLimits);
    }

    [Fact]
    public void A_complete_snapshot_with_no_review_observations_can_be_ready()
    {
        var snapshot = Snapshot() with
        {
            Status = AzureAnalysisStatus.Complete,
            Capabilities = [new(AzureCapabilityArea.ResourceGraph, AzureCapabilityState.Available, "Read", "resource graph")],
            Observations = [],
            Limitations = [],
        };

        ReviewFindings.Summarize(AzureEnvironmentReviewFindings.Findings(snapshot), AzureEnvironmentReviewFindings.Coverage(snapshot)).State
            .Should().Be(ReadinessState.Ready);
    }

    private static AzureEnvironmentSnapshot Snapshot() => new()
    {
        Id = Guid.NewGuid(),
        EnvironmentId = "qa",
        Status = AzureAnalysisStatus.Partial,
        Resources = [new() { Id = "/resource/app", Name = "web-app", CategoryDetail = "Application" }, new() { Id = "/resource/monitor", Name = "monitor", CategoryDetail = "Monitoring" }],
        Relationships = [new("/resource/app", "/resource/monitor", ObservedRelationshipKind.LikelyTelemetryFor, ObservedRelationshipConfidence.Inferred, "Name match")],
        Capabilities = [new(AzureCapabilityArea.ResourceGraph, AzureCapabilityState.NotAuthorized, "No access", "read resources")],
        Observations = [new(ObservationArea.Security, "/resource/app", "web-app", "publicNetworkAccess", "Public access needs review", true)],
        Limitations = [],
    };
}
