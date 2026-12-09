using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-09 (user: «mark testplans as automatisert (⋯ menus)», «automatisert and verktøy … not bound only to AQR … for Renovate … Dependency
/// Review»): the plan's own «Automatisert» mark with its tools, the dialog that sets it, and where «Kjør …» goes for each tool.
/// </summary>
public sealed class PlanAutomationTests : BunitContext
{
    public PlanAutomationTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void The_badge_names_the_tools_and_is_absent_when_the_plan_is_not_automated()
    {
        var cut = Render<AutomatedPlanBadge>(p => p.Add(x => x.Automation, new TestPlanAutomation(true, ["Dependency Review"])));
        cut.Find("[data-testid=plan-automated]").TextContent.Should().Contain("Automatisert").And.Contain("Dependency Review");

        Render<AutomatedPlanBadge>(p => p.Add(x => x.Automation, new TestPlanAutomation(false, ["Dependency Review"]))).Markup.Trim().Should().BeEmpty();
        Render<AutomatedPlanBadge>(p => p.Add(x => x.Automation, (TestPlanAutomation?)null)).Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void Each_tool_opens_its_own_page_and_API_Quality_Review_runs_the_plan_at_once()
    {
        CaseToolOptions.RunHref(CaseTools.ApiQualityReview, "m2lb-us52881-kodemappinger").Should()
            .Be("/api-quality-review?view=testplaner&plan=m2lb-us52881-kodemappinger&autorun=1#testplaner");
        CaseToolOptions.RunHref("Dependency Review", "m2lb-common-renovate").Should().Be("/dependency-review?section=automation&plan=m2lb-common-renovate");
        CaseToolOptions.RunHref(CaseTools.Skolenaervaer, "x").Should().Be(ProjectExtensionState.SkolenaervaerRoute);
        CaseToolOptions.RunHref("Et eget verktøy", "x").Should().BeNull("a tool written under «Annet» has no page");
        CaseToolOptions.AutomationTools.Should().Contain(["API Quality Review", "Dependency Review"]).And.NotContain(CaseTools.Manual);
        ApiTestPlansPresentation.AutoRunRequested("https://localhost/api-quality-review?view=testplaner&autorun=1").Should().BeTrue();
        ApiTestPlansPresentation.AutoRunRequested("https://localhost/api-quality-review?run=1b4e28ba-2fa1-11d2-883f-0016d3cca427").Should().BeFalse("«run» is the stored-run id");
    }

    [Fact]
    public void The_dialog_saves_Automatisert_with_the_chosen_tools_at_the_plans_revision()
    {
        var id = Guid.NewGuid();
        TestPlanAutomationRequest? sent = null;
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(a => a.SetAutomationAsync(id, It.IsAny<TestPlanAutomationRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, TestPlanAutomationRequest, CancellationToken>((_, r, _) => sent = r)
            .ReturnsAsync((new TestPlanDraftSummary(id, "g", "Renovate", null, 8, 0, 0, 0, 0, 0, 0, "t", DateTimeOffset.UnixEpoch) { Automation = new(true, ["Dependency Review"]) }, (string?)null));
        TestPlanDraftSummary? saved = null;
        var cut = Render<PlanAutomationDialog>(p => p.Add(x => x.PlanId, id).Add(x => x.Revision, 7).Add(x => x.PlanName, "Renovate").Add(x => x.Api, api.Object)
            .Add(x => x.OnSaved, (TestPlanDraftSummary s) => saved = s));

        cut.Find("[data-testid=plan-automation-save]").HasAttribute("disabled").Should().BeTrue("Automatisert needs a tool");
        cut.Find("input[data-testid=plan-automation-tool][data-tool='Dependency Review']").Change(true);
        cut.Find("[data-testid=plan-automation-save]").Click();

        sent.Should().BeEquivalentTo(new TestPlanAutomationRequest(7, true, ["Dependency Review"]));
        saved!.Automation!.Tools.Should().Equal("Dependency Review");
    }
}
