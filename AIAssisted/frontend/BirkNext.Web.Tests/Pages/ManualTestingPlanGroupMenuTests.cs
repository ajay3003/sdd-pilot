using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07 (user: «Maybe Nytt tilfelle can be moved to a new meny for group and under groups like we did to test cases (se ... menu)?? We need to
/// audit this.. What kind of items can be parent of test cases»): one ⋯ menu per level. A Testgruppe's menu holds «Nytt testtilfelle i gruppen»,
/// a subgroup, rename, up/down and delete (its cases move to a group the tester chooses); a scenario's menu holds «Nytt testtilfelle i scenarioet»,
/// up/down, «Flytt til testgruppe», Finn og forstå and «Fjern»; a case's menu no longer holds scenario actions.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static TestPlanDraft GroupedPlan() => Plan(
            Case("c1", "Submit a valid report"), Case("c2", "Reject an empty report"), Case("c3", "Report a late month") with { SuiteId = "s2" }) with
    {
        Suites =
        [
            new TestSuiteDraft("suite-1", "Intake", "project", null),
            new TestSuiteDraft("s2", "Rapportering", "project", null) { Order = 1 },
            new TestSuiteDraft("s3", "Avvik", "reviewer", null) { ParentId = "s2" },
        ],
    };

    private List<SaveTestPlanDraftRequest> SavesKeepingSuites(TestPlanDraft plan)
    {
        var saves = new List<SaveTestPlanDraftRequest>();
        var current = plan;
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) =>
            {
                saves.Add(r);
                current = current with
                {
                    Revision = current.Revision + 1, Suites = r.Suites,
                    Cases = [.. current.Cases.Select(c => r.Cases.FirstOrDefault(x => x.ScenarioId == c.Source.ScenarioId) is { } sent ? c with { SuiteId = sent.SuiteId } : c)],
                };
                return (current, (string?)null);
            });
        return saves;
    }

    private static void NewCaseInScenario(IRenderedComponent<ManualTestingPlan> cut, int index)
    {
        cut.FindAll("[data-testid=mtp-scenario-menu]")[index].Click();
        cut.Find("[data-testid=mtp-scenario-new-case]").Click();
    }

    private static void SuiteAction(IRenderedComponent<ManualTestingPlan> cut, string suite, string action)
    {
        cut.Find($"[data-testid=mtp-suite-menu][data-suite='{suite}']").Click();
        cut.Find($"[data-testid=mtp-suite-menu-list] [data-action={action}]").Click();
    }

    [Fact]
    public void A_test_group_menu_renames_adds_a_subgroup_and_moves_the_group()
    {
        var plan = GroupedPlan();
        Setup(plan);
        var saves = SavesKeepingSuites(plan);
        var cut = Open();
        cut.FindAll("[data-testid=mtp-suite-menu]").Select(m => m.GetAttribute("data-suite")).Should().Equal("suite-1", "s2", "s3");
        cut.FindAll("[data-testid=mtp-suite-new-case]").Should().BeEmpty("«Nytt testtilfelle» lives in the group's menu, not under every group");

        SuiteAction(cut, "suite-1", "rename");
        cut.Find("[data-testid=mtp-group-name]").GetAttribute("value").Should().Be("Intake");
        cut.Find("[data-testid=mtp-group-name]").Input("Mottak");
        cut.Find("[data-testid=mtp-group-save]").Click();
        cut.WaitForAssertion(() => saves.Should().ContainSingle());
        saves[0].Suites.Single(s => s.Id == "suite-1").Name.Should().Be("Mottak");
        cut.FindAll("[data-testid=mtp-group-form]").Should().BeEmpty();

        SuiteAction(cut, "s2", "add-child");
        cut.Find("[data-testid=mtp-group-save]").HasAttribute("disabled").Should().BeTrue("a subgroup needs a name");
        cut.Find("[data-testid=mtp-group-name]").Input("Frister");
        cut.Find("[data-testid=mtp-group-name]").KeyDown("Enter");
        cut.WaitForAssertion(() => saves.Should().HaveCount(2));
        saves[1].Suites.Should().Contain(s => s.Name == "Frister" && s.ParentId == "s2");

        SuiteAction(cut, "suite-1", "down");
        cut.WaitForAssertion(() => saves.Should().HaveCount(3));
        saves[2].Suites.Where(s => s.ParentId is null).OrderBy(s => s.Order).Select(s => s.Id).Should().Equal("s2", "suite-1");
    }

    [Fact]
    public void Deleting_a_test_group_asks_where_its_cases_go_and_deletes_no_case()
    {
        var plan = GroupedPlan();
        Setup(plan);
        var saves = SavesKeepingSuites(plan);
        var cut = Open();

        SuiteAction(cut, "suite-1", "remove");
        cut.Find("[data-testid=mtp-group-form]").TextContent.Should().Contain("har 2 testtilfeller");
        cut.Find("[data-testid=mtp-group-save]").HasAttribute("disabled").Should().BeTrue("the cases need a group first");
        cut.FindAll("[data-testid=mtp-group-target] option").Select(o => o.GetAttribute("value")).Should().NotContain("suite-1");
        cut.Find("[data-testid=mtp-group-target]").Change("s3");
        cut.Find("[data-testid=mtp-group-save]").Click();

        cut.WaitForAssertion(() => saves.Should().ContainSingle());
        saves[0].Suites.Select(s => s.Id).Should().NotContain("suite-1");
        saves[0].Cases.Where(c => c.ScenarioId is "c1" or "c2").Select(c => c.SuiteId).Should().AllBe("s3");
        saves[0].ScenarioIds.Should().HaveCount(3, "no case is deleted");
    }

    [Fact]
    public void A_scenario_menu_holds_new_case_move_to_group_and_remove_and_the_case_menu_no_longer_holds_scenario_actions()
    {
        var plan = GroupedPlan();
        Setup(plan);
        var saves = SavesKeepingSuites(plan);
        var cut = Open();

        Row(cut, "c1").QuerySelector("[data-testid=mtp-scenario-menu]")!.Click();
        cut.Find("[data-testid=mtp-scenario-menu-list]").QuerySelectorAll("[role=menuitem]").Select(b => b.GetAttribute("data-action"))
            .Should().Equal("new-case", "up", "down", "move-group", "discover", "remove");
        cut.Find("[data-testid=mtp-scenario-menu-list] [data-action=move-group]").Click();
        cut.Find("[data-testid=mtp-group-target]").Change("s2");
        cut.Find("[data-testid=mtp-group-save]").Click();
        cut.WaitForAssertion(() => saves.Should().ContainSingle());
        saves[0].Cases.Single(c => c.ScenarioId == "c1").SuiteId.Should().Be("s2");
        saves[0].Cases.Single(c => c.ScenarioId == "c2").SuiteId.Should().Be("suite-1", "only the scenario's own cases move");

        cut.Find("[data-testid=mtp-case-menu][data-case='c2']").Click();
        var caseItems = cut.Find("[data-testid=mtp-case-menu-list]").QuerySelectorAll("[role=menuitem]").Select(b => b.GetAttribute("data-action")).ToList();
        caseItems.Should().NotContain("new", "a new case belongs to the scenario's menu");
        caseItems.Should().Contain("move-group");
    }

    [Fact]
    public void A_new_case_from_the_group_menu_starts_in_that_group()
    {
        var plan = GroupedPlan();
        Setup(plan);
        var cut = Open();

        SuiteAction(cut, "s2", "new-case");

        cut.Find("[data-testid=mtp-new-suite]").QuerySelector("option[selected]")!.GetAttribute("value").Should().Be("s2");
    }

    [Fact]
    public void A_read_only_plan_has_no_group_or_scenario_menus()
    {
        Setup(GroupedPlan(), canWrite: false);
        var cut = Open();
        cut.FindAll("[data-testid=mtp-suite-menu]").Should().BeEmpty();
        cut.FindAll("[data-testid=mtp-scenario-menu]").Should().BeEmpty();
    }
}
