using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-09 (user: «All automatisert testplan should run in their respective tools (verktøy)»).</summary>
public sealed class AutomatedPlanRunNoticeTests : BunitContext
{
    [Fact]
    public void An_automated_plan_says_it_runs_in_its_tools_and_links_each_tool_with_the_plan()
    {
        var cut = Render<AutomatedPlanRunNotice>(p => p.Add(x => x.Automation, new TestPlanAutomation(true, ["API Quality Review", "Dependency Review"]))
            .Add(x => x.PlanKey, "m2lb-us52881-kodemappinger"));

        cut.Find("[data-testid=automated-plan-run]").TextContent.Should().Contain("kjøres i API Quality Review og Dependency Review");
        var links = cut.FindAll("[data-testid=automated-plan-run-tool]").Select(a => (a.GetAttribute("data-tool"), a.GetAttribute("href"))).ToList();
        links.Should().HaveCount(2);
        links[0].Item2.Should().Contain("m2lb-us52881-kodemappinger");
        links[1].Item2.Should().Be("/dependency-review?section=automation&plan=m2lb-us52881-kodemappinger");
    }

    [Fact]
    public void A_plan_that_is_not_automated_shows_nothing()
    {
        Render<AutomatedPlanRunNotice>(p => p.Add(x => x.Automation, new TestPlanAutomation(false, ["API Quality Review"])).Add(x => x.PlanKey, "x"))
            .FindAll("[data-testid=automated-plan-run]").Should().BeEmpty();
        Render<AutomatedPlanRunNotice>(p => p.Add(x => x.PlanKey, "x")).FindAll("[data-testid=automated-plan-run]").Should().BeEmpty();
    }
}
