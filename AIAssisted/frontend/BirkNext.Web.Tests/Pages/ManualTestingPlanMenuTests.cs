using BirkNext.TestPlanning;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-08 (user: «Audit each menu item» of the plan ⋯; «Where to put Nytt testtilfelle … can be without parent or with parent»; «go ahead with
/// the ⋯-menu version»): the plan ⋯ holds only actions on this plan; «Nytt testtilfelle …» has one name in the plan, Testgruppe and scenario ⋯ menus,
/// and the form shows (and lets the tester change) where the case goes.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static string[] PlanMenuItems(IRenderedComponent<BirkNext.Web.Pages.ManualTestingPlan> cut) =>
        [.. cut.FindAll("[data-testid=mtp-plan-menu] [role=menuitem]").Select(i => i.GetAttribute("data-testid")!)];

    [Fact]
    public void The_plan_menu_holds_only_actions_on_this_plan()
    {
        Setup(GroupedPlan());
        var cut = Open();
        PlanMenuItems(cut).Should().Equal("mtp-new-case", "mtp-add-suite", "mtp-transfer", "mtp-automation", "mtp-rename", "mtp-advanced", "mtp-share", "mtp-archive");
        var back = cut.Find("[data-testid=mtp-planbar] > [data-testid=mtp-manage-plans]");
        (back.GetAttribute("href"), back.TextContent).Should().Be(("manual-testing/plans", "← Alle testplaner"), "navigation is a back link, not a menu item");
        cut.FindAll("[data-testid=mtp-edit-structure], [data-testid=mtp-devreview], [data-testid=mtp-auto-shared]").Should().BeEmpty();
        cut.FindAll("[data-testid=mtp-master-tools] [data-testid=mtp-new-case], .mtp-master-tools .msb-link").Should().BeEmpty("no second «Nytt testtilfelle» above the list");
    }

    [Fact]
    public void A_protected_plan_shows_archive_greyed_out_with_why_and_no_share_items()
    {
        Setup(GroupedPlan() with { PermanentKey = "m03" });
        var cut = Open();
        PlanMenuItems(cut).Should().NotContain("mtp-share");
        var archive = cut.Find("[data-testid=mtp-archive]");
        (archive.GetAttribute("aria-disabled"), archive.HasAttribute("disabled")).Should().Be(("true", false), "focusable, so its tooltip is read");
        archive.GetAttribute("title").Should().Contain("arkiveres aldri");
        archive.Click();
        cut.FindAll("[data-testid=mtp-archive-confirm]").Should().BeEmpty();
    }

    [Fact]
    public void Ny_testgruppe_adds_a_top_level_group_on_the_page()
    {
        var plan = GroupedPlan();
        Setup(plan);
        var saves = SavesKeepingSuites(plan);
        var cut = Open();
        cut.Find("[data-testid=mtp-add-suite]").Click();
        cut.Find("[data-testid=mtp-group-form]").GetAttribute("data-kind").Should().Be("AddTop");
        cut.Find("[data-testid=mtp-group-name]").Input("Etterkontroll");
        cut.Find("[data-testid=mtp-group-save]").Click();
        cut.WaitForAssertion(() => saves.Should().ContainSingle());
        saves[0].Suites.Should().ContainSingle(s => s.Name == "Etterkontroll" && s.ParentId == null);
        cut.Find("[data-testid=mtp-notice]").TextContent.Should().Be("Testgruppen «Etterkontroll» er lagt til.");
    }

    [Fact]
    public void Nytt_testtilfelle_has_one_name_in_every_menu_and_the_form_lets_the_place_change()
    {
        Setup(GroupedPlan());
        var cut = Open();
        cut.Find("[data-testid=mtp-new-case]").TextContent.Should().Be("Nytt testtilfelle …");
        cut.Find("[data-testid=mtp-suite-menu][data-suite='s2']").Click();
        cut.Find("[data-testid=mtp-suite-new-case]").TextContent.Should().Be("Nytt testtilfelle …");
        cut.Find("[data-testid=mtp-suite-menu][data-suite='s2']").Click();
        cut.FindAll("[data-testid=mtp-scenario-menu]")[0].Click();
        cut.Find("[data-testid=mtp-scenario-new-case]").TextContent.Should().Be("Nytt testtilfelle …");
        cut.Find("[data-testid=mtp-scenario-new-case]").Click();

        cut.Find("[data-testid=mtp-new]").GetAttribute("data-scenario").Should().Be("c1");
        cut.Find("[data-testid=mtp-new-title-input]").GetAttribute("value").Should().StartWith("Nytt testtilfelle: ");
        cut.Find("[data-testid=mtp-new-scenario]").Change("");
        cut.Find("[data-testid=mtp-new]").GetAttribute("data-scenario").Should().BeEmpty("the tester moved it out of the scenario");
        cut.Find("[data-testid=mtp-new-context]").TextContent.Should().Be("Skrives direkte i testplanen, uten scenario.");
        cut.Find("[data-testid=mtp-new-title-input]").GetAttribute("value").Should().BeEmpty("the proposed title followed the scenario");
        cut.Find("[data-testid=mtp-new-scenario]").Change("c3");
        cut.Find("[data-testid=mtp-new-context]").TextContent.Should().Contain("Under scenarioet");
    }

    [Fact]
    public void From_the_plan_menu_the_open_cases_group_is_proposed_and_no_scenario()
    {
        Setup(GroupedPlan());
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=c3");
        cut.Find("[data-testid=mtp-new-case]").Click();
        cut.Find("[data-testid=mtp-new]").GetAttribute("data-scenario").Should().BeEmpty();
        cut.Find("[data-testid=mtp-new-suite] option[selected]").GetAttribute("value").Should().Be("s2");
    }

    [Fact]
    public void The_scenario_choices_are_the_plans_scenarios_never_a_row_of_hand_written_cases()
    {
        var plan = Plan(Case("c1", "Submit a valid report"), Case("m1", "Manual check", kind: ScenarioSourceKind.Manual));
        BirkNext.Web.Services.PlanPreparePresentation.ScenarioChoices(plan).Select(x => x.Key).Should().Equal("c1");
    }

    [Fact]
    public void A_new_case_can_be_started_with_unsaved_changes_but_not_in_an_archived_plan()
    {
        Setup(GroupedPlan());
        var cut = Open();
        cut.Find("[data-testid=mtp-case-level]").Change(nameof(ScenarioTestLevel.EndToEnd));
        cut.Find("[data-testid=mtp-new-case]").HasAttribute("aria-disabled").Should().BeFalse("V12: the editor is hidden and kept while a case is created");
        cut.Find("[data-testid=mtp-add-suite]").GetAttribute("title").Should().Be("Lagre eller forkast endringene i testtilfellet først.");
    }
}
