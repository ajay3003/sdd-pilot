using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07 (user: «Maybe we should have auto status logic for testplans based on test cases status??»): a plan's status is worked out from its
/// active cases, never set by hand: Tom → Under arbeid → Venter på svar (wins) → Kan ikke kjøres ennå (approved but hindered) → Klar for kjøring.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static TestCaseDraft In(TestCaseDraft c, TestCaseReviewState state, string? blockedBy = null) =>
        c with { Review = state, Edits = new TestCaseEdits { BlockedBy = blockedBy } };

    [Fact]
    public void A_plans_status_follows_its_active_cases()
    {
        TestPlanReadiness.Of([]).State.Should().Be(TestPlanReadinessState.Empty);
        TestPlanReadiness.Of([In(Case("c1", "A"), TestCaseReviewState.Excluded)]).State.Should().Be(TestPlanReadinessState.Empty, "an excluded case does not count");

        var progress = TestPlanReadiness.Of([In(Case("c1", "A"), TestCaseReviewState.Accepted), In(Case("c2", "B"), TestCaseReviewState.Generated)]);
        progress.State.Should().Be(TestPlanReadinessState.InProgress);
        PlanReadinessPresentation.Label(progress).Should().Be("Under arbeid · 1 av 2 godkjent");

        var waiting = TestPlanReadiness.Of([In(Case("c1", "A"), TestCaseReviewState.NeedsClarification), In(Case("c2", "B"), TestCaseReviewState.UnderReview)]);
        waiting.State.Should().Be(TestPlanReadinessState.WaitingForAnswer, "someone else must act, so it wins over «Under arbeid»");
        PlanReadinessPresentation.Label(waiting).Should().Be("Venter på svar · 1 testtilfelle");

        var hindered = TestPlanReadiness.Of([In(Case("c1", "A"), TestCaseReviewState.Accepted, "QA er nede"), In(Case("c2", "B"), TestCaseReviewState.Accepted, "QA er nede")]);
        hindered.State.Should().Be(TestPlanReadinessState.Hindered);
        PlanReadinessPresentation.Title(hindered).Should().Contain("QA er nede");

        var ready = TestPlanReadiness.Of([In(Case("c1", "A"), TestCaseReviewState.Accepted), In(Case("c2", "B"), TestCaseReviewState.Superseded)]);
        ready.State.Should().Be(TestPlanReadinessState.ReadyToRun);
        PlanReadinessPresentation.Label(ready).Should().Be("Klar for kjøring · 1 testtilfelle");
        PlanReadinessPresentation.Title(ready).Should().Contain("kan ikke settes for hånd");
    }

    [Fact]
    public void The_plan_shows_its_status_next_to_its_name_and_it_changes_when_a_case_is_approved()
    {
        Setup(Plan(Case("c1", "Submit a valid report"), Case("c2", "Reject an empty report")));
        var cut = Open();
        cut.Find("[data-testid=mtp-plan-readiness]").GetAttribute("data-state").Should().Be("InProgress");
        cut.Find("[data-testid=mtp-plan-readiness]").TextContent.Should().Be("Under arbeid · 0 av 2 godkjent");
    }

    [Fact]
    public void The_badge_renders_nothing_without_a_status_from_the_server()
    {
        Render<PlanReadinessBadge>(p => p.Add(x => x.Readiness, null)).Markup.Trim().Should().BeEmpty();
        Render<PlanReadinessBadge>(p => p.Add(x => x.Readiness, TestPlanReadiness.Of([])).Add(x => x.TestId, "x"))
            .Find("[data-testid=x]").TextContent.Should().Be("Ingen testtilfeller ennå");
    }
}
