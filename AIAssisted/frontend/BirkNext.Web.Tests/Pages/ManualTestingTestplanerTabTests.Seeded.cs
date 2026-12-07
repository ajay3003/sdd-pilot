using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Seeded plans (2026-12-04, e.g. the Renovate plans for M2LB): marked «Seedet» with what that means on hover, and — unlike a protected plan — offered
/// «Del testplan» like any ordinary plan.
/// </summary>
public sealed partial class ManualTestingTestplanerTabTests
{
    [Fact]
    public void A_seeded_plan_has_the_Seedet_badge_and_is_an_ordinary_plan_in_the_list()
    {
        Setup();
        var seeded = Summary() with { Id = Guid.NewGuid(), PlanName = "M2LB.Common – Renovate og automatisk versjonsøkning", Seeded = true };
        _plans.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [Summary(), seeded] }, (string?)null));
        var cut = Open();
        var row = cut.Find($"[data-testid=mt-plan][data-plan='{seeded.Id}']");

        var badge = row.QuerySelector("[data-testid=mt-plan-seeded]")!;
        badge.TextContent.Trim().Should().Be("Fra BirkNext");
        badge.GetAttribute("title").Should().Be(SeededPlanBadge.Explanation);
        SeededPlanBadge.Explanation.Should().Contain("én gang").And.Contain("vanlig testplan").And.Contain("arkivere og slette");
        row.QuerySelector("[data-testid=mt-plan-permanent]").Should().BeNull("a seeded plan is not protected");
        row.QuerySelector("[data-testid=mt-plan-auto-shared]").Should().BeNull();
        cut.Find($"[data-testid=mt-plan][data-plan='{PlanId}']").QuerySelector("[data-testid=mt-plan-seeded]").Should().BeNull("an ordinary plan has no badge");
    }
}
