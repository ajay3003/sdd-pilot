using BirkNext.Dependencies;
using BirkNext.Web.Models;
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
    public void Readiness_a_project_not_reviewed_yet_with_its_component_included_is_Ready_says_so_and_nothing_runs()
    {
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();
        cut.WaitForElement("[data-testid=dr-landing-include]").Click(); // M2LB.Common, which the project uses, joins the review
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("Ready"));
        cut.Find("[data-testid=dr-readiness-card-line]").TextContent.Should().Contain("M2LB").And.Contain("not reviewed yet");
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "dr-readiness-card", "data-testid=\"dr-landing-run\"");
        cut.FindAll("[data-testid=dr-readiness-card-latest]").Should().BeEmpty("nothing stored yet");
        _api.History.Should().BeEmpty("nothing runs by itself");
    }

    /// <summary>
    /// 2026-12-13 (user's screenshot: «Don't we need COMMON packages selected to make it ready?»): only the project is in the review while
    /// M2LB.Common and Buf.Meldingsutveksler — both used by it — are imported. Ready with limits, each limit named with the fix the «+» chip
    /// does; nothing is added by itself, and the card's fix adds the component exactly as the chip does.
    /// </summary>
    [Fact]
    public void Readiness_used_components_imported_but_not_included_are_limits_with_the_chip_fix()
    {
        var buf = new ReviewSourceSnapshot
        {
            SnapshotId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003"), RepositoryKey = "buf.meldingsutveksler", Repository = "Buf.Meldingsutveksler", IdentityBasis = "Archive file name",
            ArchiveName = "Buf.Meldingsutveksler.zip", Fingerprint = "b0f00000" + new string('2', 56), AnalyzedAt = DateTimeOffset.Parse("2026-10-01T09:30:00Z"), SourceStatus = "Ready",
            HasConsumerEvidence = true, Latest = true,
        };
        _api.Options = new() { Snapshots = [SourceScopeFixture.App, SourceScopeFixture.Common, buf] };
        _api.Candidates =
        [
            SourceScopeFixture.CommonCandidate,
            new RelatedSourceCandidate
            {
                RepositoryKey = "buf.meldingsutveksler", Repository = "Buf.Meldingsutveksler", State = RelatedSourceState.SnapshotAvailable, Reason = "Referenced by 2 project(s).",
                Evidence = [new("PackageReference", "Package Buf.Meldingsutveksler 1.4.0 (exact package ID).", 2, ["Person/src/Person.Api/Person.Api.csproj"])],
                MatchingSnapshotIds = [buf.SnapshotId],
            },
        ];
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();

        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
        cut.Find("[data-testid=dr-readiness-pill]").TextContent.Should().Contain("Ready with limits");
        var items = cut.FindAll("[data-testid=dr-readiness-card-items] li").Select(li => li.TextContent).ToList();
        items.Should().Contain(t => t.Contains("M2LB.Common component not included")).And.Contain(t => t.Contains("Buf.Meldingsutveksler component not included"));
        cut.Find("[data-testid=dr-readiness-card-line]").TextContent.Should().StartWith("Ready with limits").And.Contain("M2LB.Common component not included");
        _api.LastSourceRequest.Should().BeNull("nothing is added or run by itself");

        // The card's fix does what «+ M2LB.Common component» does.
        cut.FindAll("[data-testid=dr-readiness-card-fix-action]").Single(b => b.GetAttribute("data-action")!.StartsWith("include:m2lb.common|")).Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dr-landing-included]").Select(t => t.GetAttribute("data-repository")).Should().Contain("M2LB.Common"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dr-readiness-card-items] li").Select(li => li.TextContent).Should()
            .ContainSingle(t => t.Contains("component not included")).Which.Should().Contain("Buf.Meldingsutveksler"));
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
