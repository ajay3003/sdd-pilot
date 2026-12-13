using BirkNext.Dependencies;
using BirkNext.Web.Pages;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-13 (tool readiness): Dependency Review shows the kit readiness — the project's sources, when they were last reviewed and whether
/// they changed since — directly above the review button. Nothing runs by itself.
/// </summary>
public sealed partial class DependencyReviewPageTests
{
    [Fact]
    public void Readiness_a_project_not_reviewed_yet_is_Ready_says_so_and_nothing_runs()
    {
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("Ready"));
        cut.Find("[data-testid=dr-readiness-card-line]").TextContent.Should().Contain("M2LB").And.Contain("not reviewed yet");
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "dr-readiness-card", "data-testid=\"dr-landing-run\"");
        cut.FindAll("[data-testid=dr-readiness-card-latest]").Should().BeEmpty("nothing stored yet");
        _api.History.Should().BeEmpty("nothing runs by itself");
    }

    [Fact]
    public void Readiness_a_stored_review_says_when_and_a_changed_source_makes_it_Ready_with_limits()
    {
        _api.Result = Scoped();
        _api.History.Add(new DependencyReviewRunSummary(_api.Result.RunId, _api.Result.CompletedAt, _api.Result.Label, 2, 3, SourceScopeFixture.App.SnapshotId));
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();
        cut.WaitForElement("[data-testid='dr-summary']");
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("Ready"));
        cut.Find("[data-testid=dr-readiness-card-line]").TextContent.Should().Contain("last reviewed");
        cut.Find("[data-testid=dr-readiness-card-latest]").TextContent.Should().Contain("3 findings");

        cut.Find("[data-testid='dr-landing-remove']").Click(); // the related source the review read is taken out: the sources changed
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        cut.Find("[data-testid=dr-readiness-card-line]").TextContent.Should().Contain("changed since");
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
    }

    [Fact]
    public void Readiness_the_evidence_chooser_shows_the_card_above_its_next_action()
    {
        var cut = Render<DependencyReview>();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().NotBe("Checking"));
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "dr-readiness-card", "data-testid=\"dr-next-action\"");
    }
}
