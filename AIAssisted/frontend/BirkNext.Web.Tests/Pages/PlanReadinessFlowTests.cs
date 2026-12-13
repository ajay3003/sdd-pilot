using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07 (user: «auto status logic for testplans based on test cases status» and «Create tests for this flow»): the plan status the server
/// derives from the cases is shown on the Testplaner tab and on Testoversikt's plan cards; a server without it shows nothing (no invented status).
/// </summary>
public sealed class PlanReadinessFlowTests : BunitContext
{
    private static readonly Guid A = Guid.Parse("33333333-3333-3333-3333-333333333333"), B = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static TestPlanDraftSummary Summary(Guid id, string name, TestPlanReadiness? readiness) =>
        new(id, "project:m2lb", name, null, 3, 2, 2, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Scenarios = 2, ProjectName = "M2LB", Readiness = readiness };

    private static TestPlanReadiness Ready => new(TestPlanReadinessState.ReadyToRun, 2, 2, 0, 0, 0, null);
    private static TestPlanReadiness Waiting => new(TestPlanReadinessState.WaitingForAnswer, 3, 1, 1, 1, 0, null);

    [Fact]
    public void The_Testplaner_tab_shows_each_plans_status_and_an_older_server_shows_none()
    {
        var workspace = new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = [Summary(A, "Regresjon M2LB", Ready), Summary(B, "Uten status", null)] };
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, workspace).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object));

        var badges = cut.FindAll("[data-testid=mt-plan-readiness]");
        badges.Should().ContainSingle("the plan without a status from the server gets none");
        badges[0].TextContent.Should().Be("Klar for kjøring · 2 testtilfeller");
        badges[0].GetAttribute("data-state").Should().Be("ReadyToRun");
        badges[0].ClassList.Should().Contain("msb-tone-ok");
        // 2026-12-13: approval is preparation, not a test result: the neutral kit ProgressBar (was the Bestått green), its numbers for screen readers.
        var progress = cut.FindAll("[data-testid=mt-plan-progress]");
        progress.Should().HaveCount(2);
        progress.Should().OnlyContain(b => b.GetAttribute("role") == "progressbar" && b.GetAttribute("data-tone") == "None" && b.ClassList.Contains("ui-progress"));
        progress[0].GetAttribute("aria-valuetext").Should().MatchRegex(@"^\d+ av \d+ testtilfeller godkjent$");
    }

    [Fact]
    public void Testoversikt_plan_cards_show_the_status_with_its_reason_on_hover()
    {
        var plans = new List<OverviewPlan>
        {
            new(A, "Regresjon M2LB", 3, 1, 2, 0, ["SkoleService"], DateTimeOffset.UtcNow) { Readiness = Waiting },
            new(B, "Uten status", 1, 0, 1, 0, [], DateTimeOffset.UtcNow),
        };
        var cut = Render<OverviewPlansPanel>(p => p.Add(x => x.Plans, plans).Add(x => x.PlanRoute, "manual-testing/plan").Add(x => x.PlansRoute, "manual-testing/plans"));

        var card = cut.Find($"[data-testid=mto-plan-card][data-plan='{A}']");
        var badge = card.QuerySelector("[data-testid=mto-plan-readiness]")!;
        badge.TextContent.Should().Be("Venter på svar · 1 testtilfelle");
        badge.ClassList.Should().Contain("msb-tone-warn");
        badge.GetAttribute("title").Should().Contain("venter på svar fra noen andre").And.Contain("kan ikke settes for hånd");
        cut.Find($"[data-testid=mto-plan-card][data-plan='{B}']").QuerySelector("[data-testid=mto-plan-readiness]").Should().BeNull();
    }
}
