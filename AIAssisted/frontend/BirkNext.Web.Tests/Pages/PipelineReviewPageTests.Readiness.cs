using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-13 (tool readiness): Pipeline Review shows the kit readiness — snapshot, pipeline definitions, current CI/CD evidence — read from
/// the stored Source Analysis; the latest saved evidence is the snapshot's analysis. The title pill and the card agree.
/// </summary>
public sealed partial class PipelineReviewPageTests
{
    [Fact]
    public void Readiness_older_CICD_evidence_is_Ready_with_limits_at_the_top_of_the_setup_and_the_pill_agrees()
    {
        var page = Page();
        page.WaitForAssertion(() => ToolReadinessAssert.State(page, "pr-readiness-card").Should().Be("ReadyWithLimits"));
        page.Find("[data-testid=pr-readiness-card-items]").TextContent.Should().Contain("older CI/CD analyser (v2;");
        ToolReadinessAssert.PillAndCardAgree(page, "pr-readiness-pill", "pr-readiness-card");
        ToolReadinessAssert.CardIsAbove(page, "pr-readiness-card", "data-testid=\"pr-run\"");
        page.Find("[data-testid=pr-readiness-card-latest]").TextContent.Should().Contain("shop.zip");
        page.Find("h1").TextContent.Should().Be("Pipeline Review", "the pill sits beside the heading, not in it");
    }

    [Fact]
    public void Readiness_current_evidence_with_manual_QA_is_Ready_with_limits()
    {
        _sources = new(true, [new(SnapshotId, "shop.zip", "abc", DateTimeOffset.Parse("2026-10-02T10:00:00Z"), 4, 4, 4, "shop")], SnapshotId);
        var page = Page();
        page.WaitForAssertion(() => ToolReadinessAssert.State(page, "pr-readiness-card").Should().Be("ReadyWithLimits"));
        page.Find("[data-testid=pr-readiness-pill]").TextContent.Should().Contain("Ready with limits");
    }

    [Fact]
    public void Readiness_without_a_snapshot_is_Not_ready_with_the_fix_and_no_review_is_read()
    {
        _sources = new(true, [], null);
        var page = Page();
        page.WaitForAssertion(() => ToolReadinessAssert.State(page, "pr-readiness-card").Should().Be("NotReady"));
        page.Find("[data-testid=pr-readiness-card-fix]").GetAttribute("href").Should().Be("/source-analysis");
        ToolReadinessAssert.PillAndCardAgree(page, "pr-readiness-pill", "pr-readiness-card");
        _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
