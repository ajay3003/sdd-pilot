using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Templates, empty plans and manual cases in Planlegg og klargjør (2026-11-26): an empty plan says so and offers «Opprett testgruppe» and «Legg til
/// testtilfelle»; an empty suite (from a template) is shown with «+ Nytt testtilfelle», which proposes the suite and its level; the editor carries the
/// case's own Testnivå and Scenariotype; «Lagre som mal» saves the plan's structure only.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static TestPlanDraft EmptyPlan() => Plan() with { Suites = [] };

    private static TestPlanDraft TemplatePlan() => Plan() with
    {
        Suites =
        [
            new("t-e2e", "Ende til ende", "template", null) { TestLevel = ScenarioTestLevel.EndToEnd },
            new("t-int", "Integrasjon", "template", null) { Order = 1, TestLevel = ScenarioTestLevel.Integration },
        ],
    };

    [Fact]
    public void T01_an_empty_plan_says_it_is_empty_and_offers_a_suite_and_a_case()
    {
        Setup(EmptyPlan());
        var cut = Open();

        cut.Find("[data-testid=mtp-plan-empty]").TextContent.Should().Contain("Testplanen er tom.");
        cut.FindAll("[data-testid=mtp-rows-none]").Should().BeEmpty("an empty plan is not «Ingen treff»");
        // 2026-12-01: the structure is edited in ONE place, Testplaner — «Opprett testgruppe» opens this plan's structure editor there.
        cut.Find("[data-testid=mtp-plan-empty-suite]").GetAttribute("href").Should().Be($"manual-testing/plans?structure={PlanId}");
        cut.Find("[data-testid=mtp-plan-empty-case]").Click();
        cut.Find("[data-testid=mtp-new]").Should().NotBeNull();
    }

    [Fact]
    public void T02_empty_template_suites_are_shown_and_a_new_case_in_a_suite_proposes_its_level_and_sends_suite_level_and_type()
    {
        Setup(TemplatePlan());
        AddReturns(TemplatePlan() with { Revision = 4 });
        var cut = Open();

        cut.FindAll("[data-testid=mtp-suite]").Select(s => s.GetAttribute("data-suite")).Should().Equal("t-e2e", "t-int");
        cut.FindAll("[data-testid=mtp-suite-empty]").Should().HaveCount(2);
        cut.Find("[data-testid=mtp-suite-menu][data-suite=t-int]").Click();
        cut.Find("[data-testid=mtp-suite-new-case]").Click();

        cut.Find("[data-testid=mtp-new-suite]").QuerySelector("option[selected]")!.GetAttribute("value").Should().Be("t-int");
        cut.Find("[data-testid=mtp-new-level]").QuerySelector("option[selected]")!.GetAttribute("value").Should().Be("Integration", "the suite's level is proposed");
        cut.Find("[data-testid=mtp-new-level]").Change("EndToEnd");
        cut.Find("[data-testid=mtp-new-level-differs]").TextContent.Should().Contain("Det er lov", "a different level is allowed, only explained");
        cut.FindAll("[data-testid=mtp-new-type]").Should().BeEmpty("2026-12-10: Scenariotype follows Testtype, no own field");
        cut.Find("[data-testid=mtp-new-help-level]").GetAttribute("title").Should().StartWith("Testnivå – hvor mye av systemet dekker testen?");
        cut.Find("[data-testid=mtp-new-title-input]").Input("Send meldingen til mottaket");
        cut.Find("[data-testid=mtp-new-create]").Click();

        _api.Verify(x => x.AddManualCaseAsync(PlanId, It.Is<AddManualTestCaseRequest>(r => r.SuiteId == "t-int" && r.TestLevel == ScenarioTestLevel.EndToEnd
            && r.ScenarioType == null && r.TestKind == ScenarioTestKind.Manual && r.ScenarioKey == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void T03_the_editor_saves_the_case_own_test_level_and_scenario_type()
    {
        var plan = TemplatePlan() with { Cases = [Case("m1", "Skrevet for hånd", kind: ScenarioSourceKind.Manual, steps: []) with { SuiteId = "t-e2e", Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Manual } }] };
        Setup(plan);
        SaveAsyncReturns(plan with { Revision = 4 });
        var cut = Open();
        cut.Find("[data-testid=mtp-case][data-case=m1]").Click();

        cut.Find("[data-testid=mtp-case-level]").Change("Integration");
        // 2026-12-10: Scenariotype follows Testtype — a non-functional type makes the case non-functional.
        cut.Find("[data-testid=mtp-testtype]").Change(nameof(TestCaseType.Security));
        cut.Find("[data-testid=mtp-save]").Click();

        _api.Verify(x => x.SaveAsync(PlanId, It.Is<SaveTestPlanDraftRequest>(r => r.Cases.Single().Edits.TestLevel == ScenarioTestLevel.Integration
            && r.Cases.Single().Edits.TestType == TestCaseType.Security && r.Cases.Single().Edits.ScenarioType == ScenarioRequirementType.NonFunctional && r.Cases.Single().SuiteId == "t-e2e"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void T04_the_structure_is_edited_on_Testplaner_and_Planlegg_links_there()
    {
        // 2026-12-01: the group editor (and «Lagre som mal») moved to Testplaner → «Vis struktur» → «Rediger struktur» (PlanStructureEditorTests).
        Setup(TemplatePlan());
        var cut = Open();
        cut.FindAll("[data-testid=mtp-suite-panel]").Should().BeEmpty("no second structure editor in Planlegg og klargjør");
        cut.FindAll("[data-testid=mtp-edit-structure]").Should().BeEmpty("2026-12-08: «Ny testgruppe …» is in the plan ⋯; each group has its own ⋯");
    }
}
