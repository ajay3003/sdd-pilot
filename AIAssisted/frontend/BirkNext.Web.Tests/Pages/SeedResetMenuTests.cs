using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-09 (user: «roll back only seeded data, not manually added data»; «Make sure we have tests for Tilbakestill and menu items»; «Add tooltip
/// what this menu item does»): «Tilbakestill til BirkNext-standard …» is in the ⋯ menu of a plan from BirkNext (plan page and Testplaner list), never
/// of an ordinary plan; its tooltip says what is rolled back and what is kept; it asks first and sends the revision shown.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private Mock<BirkNext.Ui.IConfirmService> Confirm(bool answer)
    {
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        confirm.Setup(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).ReturnsAsync(answer);
        Services.AddSingleton(confirm.Object);
        return confirm;
    }

    [Fact]
    public void A_seeded_plan_menu_has_Tilbakestill_with_a_tooltip_and_an_ordinary_plan_does_not()
    {
        Setup(GroupedPlan() with { SeedKey = "m2lb-iterasjon-14" });
        var cut = Open();
        PlanMenuItems(cut).Should().Contain("mtp-reset-default");
        var item = cut.Find("[data-testid=mtp-reset-default]");
        item.TextContent.Should().Be("Tilbakestill til BirkNext-standard …");
        item.GetAttribute("title").Should().Be(ManualTestingPlan.ResetToDefaultTitle);
        ManualTestingPlan.ResetToDefaultTitle.Should().Contain("Testtilfeller dere har lagt til selv beholdes");
    }

    [Fact]
    public void A_protected_plan_menu_has_Tilbakestill_too()
    {
        Setup(GroupedPlan() with { PermanentKey = "m03" });
        PlanMenuItems(Open()).Should().Contain("mtp-reset-default");
    }

    [Fact]
    public void An_ordinary_plan_menu_has_no_Tilbakestill()
    {
        Setup(GroupedPlan());
        PlanMenuItems(Open()).Should().NotContain("mtp-reset-default");
    }

    [Fact]
    public void Tilbakestill_asks_first_sends_the_revision_and_says_what_it_did()
    {
        var plan = GroupedPlan() with { SeedKey = "m2lb-iterasjon-14" };
        Setup(plan);
        var confirm = Confirm(true);
        _api.Setup(x => x.ResetToDefaultAsync(PlanId, It.IsAny<TestPlanLifecycleRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanResetToDefaultResult(plan with { Revision = plan.Revision + 2 }, 3, 1, 2), (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mtp-reset-default]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should()
            .Be("Tilbakestilt til BirkNext-standard: 3 testtilfeller fra BirkNext tilbakestilt, 1 lagt tilbake, 2 egne beholdt."));
        _api.Verify(x => x.ResetToDefaultAsync(PlanId, new TestPlanLifecycleRequest(plan.Revision, null), It.IsAny<CancellationToken>()), Times.Once);
        confirm.Verify(c => c.AskAsync(It.Is<BirkNext.Ui.ConfirmOptions>(o => o.Danger && o.Message!.Contains("Testtilfeller dere har lagt til selv endres ikke"))), Times.Once);
    }

    [Fact]
    public void Tilbakestill_answered_no_changes_nothing()
    {
        Setup(GroupedPlan() with { SeedKey = "m2lb-iterasjon-14" });
        Confirm(false);
        var cut = Open();
        cut.Find("[data-testid=mtp-reset-default]").Click();
        _api.Verify(x => x.ResetToDefaultAsync(It.IsAny<Guid>(), It.IsAny<TestPlanLifecycleRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}

/// <summary>2026-12-09: the same menu item in the Testplaner list.</summary>
public sealed class SavedPlansResetToDefaultTests : BunitContext
{
    private static readonly Guid Seeded = Guid.Parse("44444444-4444-4444-4444-444444444444"), Ordinary = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public SavedPlansResetToDefaultTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static TestPlanDraftSummary Plan(Guid id, string name, bool seeded) =>
        new(id, "project:m2lb", name, null, 7, 5, 2, 1, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Scenarios = 3, ProjectName = "M2LB", Kind = ScenarioTestKind.Manual, Seeded = seeded };

    private IRenderedComponent<SavedPlans> List(ITestPlanSuggestionsApiService api, Action? changed = null) =>
        Render<SavedPlans>(p => p.Add(x => x.Workspace, new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = [Plan(Seeded, "M2LB – Iterasjon 14", true), Plan(Ordinary, "Vår plan", false)] })
            .Add(x => x.Api, api).Add(x => x.Audience, "manual").Add(x => x.Changed, () => changed?.Invoke()));

    [Fact]
    public void Only_a_plan_from_BirkNext_has_Tilbakestill_with_its_tooltip()
    {
        var cut = List(new Mock<ITestPlanSuggestionsApiService>().Object);
        var item = cut.Find($"[data-testid=mt-plan][data-plan='{Seeded}'] [data-testid=mt-plan-reset-default]");
        item.GetAttribute("title").Should().Be(ManualTestingPlan.ResetToDefaultTitle);
        item.GetAttribute("role").Should().Be("menuitem");
        cut.FindAll($"[data-testid=mt-plan][data-plan='{Ordinary}'] [data-testid=mt-plan-reset-default]").Should().BeEmpty();
    }

    [Fact]
    public void Tilbakestill_from_the_list_asks_sends_the_revision_and_reloads()
    {
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        confirm.Setup(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).ReturnsAsync(true);
        Services.AddSingleton(confirm.Object);
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.ResetToDefaultAsync(Seeded, It.IsAny<TestPlanLifecycleRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanResetToDefaultResult(new TestPlanDraft { Id = Seeded, PlanName = "M2LB – Iterasjon 14" }, 4, 0, 1), (string?)null));
        var reloaded = 0;
        var cut = List(api.Object, () => reloaded++);
        cut.Find($"[data-testid=mt-plan][data-plan='{Seeded}'] [data-testid=mt-plan-reset-default]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-message]").TextContent.Should()
            .Be("«M2LB – Iterasjon 14» er tilbakestilt til BirkNext-standard: 4 tilbakestilt, 0 lagt tilbake, 1 egne beholdt."));
        api.Verify(x => x.ResetToDefaultAsync(Seeded, new TestPlanLifecycleRequest(7, null), It.IsAny<CancellationToken>()), Times.Once);
        reloaded.Should().BeGreaterThan(0);
    }
}
