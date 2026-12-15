using BirkNext.Dependencies;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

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
        // 2026-12-13: M2LB.Common, which the project uses, is in the review from the first open (included by default).
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dr-landing-included]").Select(t => t.GetAttribute("data-repository")).Should().Equal("M2LB.Common"));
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
    /// Since components the project references are included by default, «not included» here is the saved choice: the user removed
    /// M2LB.Common earlier, and Buf.Meldingsutveksler was imported after that choice.
    /// </summary>
    [Fact]
    public void Readiness_used_components_imported_but_not_included_are_limits_with_the_chip_fix()
    {
        var choices = new DependencyReviewScopeChoices();
        choices.Save(SourceScopeFixture.App.RepositoryKey, new([], ["m2lb.common"], []));
        Services.AddSingleton(choices);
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
        cut.FindAll("[data-testid=dr-landing-included]").Should().BeEmpty("a removed component and one imported after the choice are not added by themselves");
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
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
        cut.Find("[data-testid=dr-readiness-card-latest]").TextContent.Should().Contain("3 findings");

        cut.Find("[data-testid='dr-landing-remove']").Click(); // the related source the review read is taken out: the sources changed
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        cut.FindAll("[data-testid=dr-readiness-card-items] li").Select(li => li.TextContent).Should().Contain(t => t.Contains("changed since"),
            "the concise headline stays short while the readiness card retains the detailed source-change reason");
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

    // ── 2026-12-13 (user approved: «include the components the project references by default; the user can still remove them with ×») ──

    private static readonly ReviewSourceSnapshot Buf = new()
    {
        SnapshotId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000004"), RepositoryKey = "buf.meldingsutveksler", Repository = "Buf.Meldingsutveksler", IdentityBasis = "Archive file name",
        ArchiveName = "Buf.Meldingsutveksler.zip", Fingerprint = "b0f00000" + new string('4', 56), AnalyzedAt = DateTimeOffset.Parse("2026-10-02T09:30:00Z"), SourceStatus = "Ready",
        HasConsumerEvidence = true, Latest = true,
    };

    private static readonly RelatedSourceCandidate BufCandidate = new()
    {
        RepositoryKey = "buf.meldingsutveksler", Repository = "Buf.Meldingsutveksler", State = RelatedSourceState.SnapshotAvailable, Reason = "Referenced by 2 project(s).",
        Evidence = [new("PackageReference", "Package Buf.Meldingsutveksler 1.4.0 (exact package ID).", 2, ["Person/src/Person.Api/Person.Api.csproj"])],
        MatchingSnapshotIds = [Buf.SnapshotId],
    };

    [Fact]
    public void Default_components_on_first_open_M2LB_Common_is_included_and_Ready_after_removal_Ready_with_limits_and_it_stays_removed_after_a_reload()
    {
        var choices = new DependencyReviewScopeChoices();
        Services.AddSingleton(choices);
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dr-landing-included]").Select(t => t.GetAttribute("data-repository")).Should().Equal("M2LB.Common"));
        var included = cut.Find("[data-testid=dr-landing-included]");
        included.GetAttribute("data-default").Should().Be("true");
        included.GetAttribute("title").Should().Contain("Added because M2LB references it", "the tooltip says why it is in the review");
        cut.Find("[data-testid=dr-landing-default-note]").TextContent.Should().Contain("added because M2LB references it");
        cut.FindAll("[data-testid=dr-landing-include]").Should().BeEmpty("nothing left to add");
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("Ready"));
        ToolReadinessAssert.PillAndCardAgree(cut, "dr-readiness-pill", "dr-readiness-card");
        choices.For(SourceScopeFixture.App.RepositoryKey)!.Included.Should().Equal("m2lb.common");
        _api.LastSourceRequest.Should().BeNull("including by default runs nothing");

        cut.Find("[data-testid=dr-landing-remove]").Click();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        cut.FindAll("[data-testid=dr-landing-included]").Should().BeEmpty();
        cut.FindAll("[data-testid=dr-readiness-card-items] li").Select(li => li.TextContent).Should()
            .ContainSingle(t => t.Contains("M2LB.Common component not included")).Which.Should().Contain("you removed it");
        cut.FindAll("[data-testid=dr-readiness-card-fix-action]").Should().Contain(b => b.GetAttribute("data-action")!.StartsWith("include:m2lb.common|"), "the limit keeps its Add fix");
        choices.For(SourceScopeFixture.App.RepositoryKey)!.Removed.Should().Equal("m2lb.common");

        // A reload (the page opened again in the same browser) keeps the removal: it is never added back by itself.
        var reloaded = Render<DependencyReview>();
        reloaded.WaitForAssertion(() => ToolReadinessAssert.State(reloaded, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        reloaded.FindAll("[data-testid=dr-landing-included]").Should().BeEmpty("a removal is remembered per project");
        var chip = reloaded.Find("[data-testid=dr-landing-include]");
        chip.GetAttribute("data-repository").Should().Be("M2LB.Common", "it stays offered under «Can be added»");
        chip.GetAttribute("title").Should().Contain("You removed it");
        ToolReadinessAssert.PillAndCardAgree(reloaded, "dr-readiness-pill", "dr-readiness-card");
        _api.LastSourceRequest.Should().BeNull();
    }

    [Fact]
    public void Default_components_a_component_imported_after_the_choice_is_not_added_by_itself_it_is_a_limit_with_the_Add_fix()
    {
        var choices = new DependencyReviewScopeChoices();
        Services.AddSingleton(choices);
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var first = Render<DependencyReview>();
        first.WaitForAssertion(() => ToolReadinessAssert.State(first, "dr-readiness-card").Should().Be("Ready"));

        // Buf.Meldingsutveksler, which M2LB also references, is imported after the choice was made.
        _api.Options = new() { Snapshots = [SourceScopeFixture.App, SourceScopeFixture.Common, Buf] };
        _api.Candidates = [SourceScopeFixture.CommonCandidate, BufCandidate];
        var cut = Render<DependencyReview>();

        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("ReadyWithLimits"));
        cut.FindAll("[data-testid=dr-landing-included]").Select(t => t.GetAttribute("data-repository")).Should().Equal(new[] { "M2LB.Common" }, "the saved choice is kept; the new component is not added by itself");
        cut.Find("[data-testid=dr-landing-include]").GetAttribute("data-repository").Should().Be("Buf.Meldingsutveksler");
        cut.FindAll("[data-testid=dr-readiness-card-items] li").Select(li => li.TextContent).Should()
            .ContainSingle(t => t.Contains("component not included")).Which.Should().Contain("Buf.Meldingsutveksler").And.NotContain("you removed it");
        choices.For(SourceScopeFixture.App.RepositoryKey)!.Included.Should().Equal("m2lb.common");

        cut.FindAll("[data-testid=dr-readiness-card-fix-action]").Single(b => b.GetAttribute("data-action")!.StartsWith("include:buf.meldingsutveksler|")).Click();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("Ready"));
        cut.FindAll("[data-testid=dr-landing-included]").Select(t => t.GetAttribute("data-repository")).Should().BeEquivalentTo("M2LB.Common", "Buf.Meldingsutveksler");
        choices.For(SourceScopeFixture.App.RepositoryKey)!.Included.Should().Equal("buf.meldingsutveksler", "m2lb.common");
    }

    [Fact]
    public void Default_components_a_component_that_only_uses_the_projects_packages_stays_under_Can_be_added()
    {
        var consumer = Buf with { SnapshotId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000005"), RepositoryKey = "person.consumer", Repository = "Person.Consumer", ArchiveName = "Person.Consumer.zip" };
        _api.Options = new() { Snapshots = [SourceScopeFixture.App, SourceScopeFixture.Common, consumer] };
        _api.Candidates =
        [
            SourceScopeFixture.CommonCandidate,
            new RelatedSourceCandidate
            {
                RepositoryKey = consumer.RepositoryKey, Repository = consumer.Repository, State = RelatedSourceState.SnapshotAvailable, Reason = "Uses 1 of this source's published packages in 1 project.",
                Evidence = [new("PackageConsumer", "Uses 1 package this source publishes: M2LB.Contracts (exact package ID).", 1, ["Consumer/Consumer.csproj"])],
                MatchingSnapshotIds = [consumer.SnapshotId],
            },
        ];
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();

        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "dr-readiness-card").Should().Be("Ready"));
        cut.FindAll("[data-testid=dr-landing-included]").Select(t => t.GetAttribute("data-repository")).Should().Equal("M2LB.Common");
        cut.Find("[data-testid=dr-landing-include]").GetAttribute("data-repository").Should().Be("Person.Consumer", "a consumer of the project's packages is offered, not included");
    }
}
