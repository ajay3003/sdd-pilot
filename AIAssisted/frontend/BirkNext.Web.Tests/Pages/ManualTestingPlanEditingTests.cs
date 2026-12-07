using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Editing a test plan's scenarios in Planlegg og klargjør (2026-12-02), for generated and manual plans alike: ↑/↓ for scenarios within a test
/// group and for cases within a scenario, removing a scenario from THIS plan (or excluding it with a reason when its cases were reviewed or run),
/// and plan-local scenario wording that never reaches the source or other plans. Each change is one ordinary save of the plan.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private readonly List<SaveTestPlanDraftRequest> _saves = [];

    /// <summary>The server's save: cases in the order sent (the ones left out removed), scenario edits as sent (null = unchanged).</summary>
    private void SavesApply(TestPlanDraft plan)
    {
        var current = plan;
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) =>
            {
                _saves.Add(r);
                current = current with
                {
                    Revision = current.Revision + 1,
                    Cases = [.. r.ScenarioIds.Select(id => current.Cases.Single(c => c.Source.ScenarioId == id))],
                    ScenarioEdits = r.ScenarioEdits is { } edits ? [.. edits.Select(e => e with { By = "anna" })] : current.ScenarioEdits,
                };
                return (current, (string?)null);
            });
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<ManualTestingPlan> cut, string key) =>
        cut.FindAll("[data-testid=mtp-scenario]").Single(r => r.GetAttribute("data-key") == key);

    /// <summary>2026-12-07: a scenario's actions are in its ⋯ menu; opens the menu and returns the item.</summary>
    private static AngleSharp.Dom.IElement RowAction(IRenderedComponent<ManualTestingPlan> cut, string key, string testId)
    {
        if (Row(cut, key).QuerySelector("[data-testid=mtp-scenario-menu-list]") is null) Row(cut, key).QuerySelector("[data-testid=mtp-scenario-menu]")!.Click();
        return Row(cut, key).QuerySelector($"[data-testid={testId}]")!;
    }

    private static TestPlanDraft ThreeScenarios() => Plan(Case("c1", "Submit a valid report"), Case("c2", "Reject an empty report"), Case("c3", "Report a late month"));

    [Fact]
    public void E01_a_scenario_moves_down_and_up_within_its_test_group_and_the_order_is_saved()
    {
        var plan = ThreeScenarios();
        Setup(plan);
        SavesApply(plan);
        var cut = Open();

        RowAction(cut, "c1", "mtp-scenario-up").HasAttribute("disabled").Should().BeTrue("the first scenario cannot move up");
        RowAction(cut, "c1", "mtp-scenario-down").Click();

        cut.WaitForAssertion(() => _saves.Should().ContainSingle());
        _saves[0].ScenarioIds.Should().Equal(["c2", "c1", "c3"]);
        _saves[0].ScenarioEdits.Should().BeNull("a move leaves the scenario edits as they are");
        cut.FindAll("[data-testid=mtp-scenario]").Select(r => r.GetAttribute("data-key")).Should().Equal(["c2", "c1", "c3"]);

        RowAction(cut, "c3", "mtp-scenario-up").Click();
        cut.WaitForAssertion(() => _saves.Should().HaveCount(2));
        _saves[1].ScenarioIds.Should().Equal(["c2", "c3", "c1"]);
    }

    [Fact]
    public void E02_a_test_case_moves_within_its_scenario()
    {
        var plan = Plan(Case("c1", "Submit a valid report"), Case("m1", "Submit twice", kind: ScenarioSourceKind.Manual, scenarioKey: "c1"),
            Case("m2", "Submit after the deadline", kind: ScenarioSourceKind.Manual, scenarioKey: "c1"), Case("c2", "Reject an empty report"));
        Setup(plan);
        SavesApply(plan);
        var cut = Open();

        Row(cut, "c1").QuerySelectorAll("[data-testid=mtp-case-menu]").Should().HaveCount(3);
        cut.Find("[data-testid=mtp-case-menu][data-case='c1']").Click();
        cut.Find("[data-testid=mtp-case-menu-list] [data-action=down]").Click();

        cut.WaitForAssertion(() => _saves.Should().ContainSingle());
        _saves[0].ScenarioIds.Should().Equal(["m1", "c1", "m2", "c2"], "only the scenario's own cases change places");
        cut.Find("[data-testid=mtp-case-menu][data-case='c2']").Click();
        cut.FindAll("[data-testid=mtp-case-menu-list] [data-action=down]").Should().BeEmpty("a scenario with one case has nothing to move between");
    }

    [Fact]
    public void E03_an_unreviewed_scenario_is_removed_from_this_plan_only()
    {
        var plan = ThreeScenarios();
        Setup(plan);
        SavesApply(plan);
        var cut = Open();

        RowAction(cut, "c2", "mtp-scenario-remove").Click();
        var panel = cut.Find("[data-testid=mtp-remove-scenario]");
        panel.GetAttribute("data-mode").Should().Be("remove");
        cut.Find("[data-testid=mtp-remove-scenario-why]").TextContent.Should().Contain("blir værende i prosjektet");
        _saves.Should().BeEmpty("nothing is removed before it is confirmed");

        cut.Find("[data-testid=mtp-remove-scenario-yes]").Click();

        cut.WaitForAssertion(() => _saves.Should().ContainSingle());
        _saves[0].ScenarioIds.Should().Equal(["c1", "c3"]);
        cut.FindAll("[data-testid=mtp-scenario]").Select(r => r.GetAttribute("data-key")).Should().Equal(["c1", "c3"]);
    }

    [Fact]
    public void E04_a_reviewed_scenario_is_excluded_with_a_reason_instead_and_its_history_is_kept()
    {
        var plan = Plan(Case("c1", "Submit a valid report"), Case("c2", "Reject an empty report", review: TestCaseReviewState.Accepted));
        Setup(plan);
        SavesApply(plan);
        _api.Setup(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((plan with { Revision = 4, Cases = [plan.Cases[0], plan.Cases[1] with { Review = TestCaseReviewState.Excluded }] }, (string?)null));
        var cut = Open();

        RowAction(cut, "c2", "mtp-scenario-remove").Click();
        cut.Find("[data-testid=mtp-remove-scenario]").GetAttribute("data-mode").Should().Be("exclude");
        cut.FindAll("[data-testid=mtp-remove-scenario-yes]").Should().BeEmpty("a reviewed case is never deleted");
        cut.Find("[data-testid=mtp-remove-scenario-exclude]").HasAttribute("disabled").Should().BeTrue("a reason is required");
        cut.Find("[data-testid=mtp-remove-scenario-reason]").Input("Dekkes av regresjonsplanen");
        cut.Find("[data-testid=mtp-remove-scenario-exclude]").Click();

        cut.WaitForAssertion(() => _api.Verify(x => x.ReviewAsync(PlanId, new ReviewTestCaseRequest(3, "c2", TestCaseReviewState.Excluded, "Dekkes av regresjonsplanen"), It.IsAny<CancellationToken>()), Times.Once));
        _saves.Should().BeEmpty("excluding is a review action, not a removal");
    }

    [Fact]
    public void E05_the_last_scenario_of_a_plan_cannot_be_removed()
    {
        var plan = Plan(Case("c1", "Submit a valid report"));
        Setup(plan);
        var cut = Open();

        RowAction(cut, "c1", "mtp-scenario-remove").Click();

        cut.Find("[data-testid=mtp-remove-scenario]").GetAttribute("data-mode").Should().Be("blocked");
        cut.Find("[data-testid=mtp-remove-scenario-why]").TextContent.Should().Contain("minst ett testtilfelle");
    }

    [Fact]
    public void E06_a_scenario_is_reworded_in_this_plan_only_shown_as_edited_and_reset_to_the_source()
    {
        var plan = ThreeScenarios();
        Setup(plan);
        SavesApply(plan);
        var cut = Open();
        cut.Find("[data-testid=mtp-scenario-local]").GetAttribute("data-edited").Should().Be("false");

        cut.Find("[data-testid=mtp-scenario-edit]").Click();
        cut.Find("[data-testid=mtp-scenario-form-title]").GetAttribute("value").Should().Be("Submit a valid report", "the form starts from the source's text");
        cut.Find("[data-testid=mtp-scenario-form-title]").Input("Send inn en gyldig rapport for juni");
        cut.Find("[data-testid=mtp-scenario-form-expected]").Input("Rapporten lagres med status Mottatt");
        cut.Find("[data-testid=mtp-scenario-save]").Click();

        cut.WaitForAssertion(() => _saves.Should().ContainSingle());
        var edit = _saves[0].ScenarioEdits.Should().ContainSingle().Subject;
        (edit.ScenarioKey, edit.Title, edit.ExpectedResult, edit.Given).Should().Be(("c1", "Send inn en gyldig rapport for juni", "Rapporten lagres med status Mottatt", null));
        _saves[0].Cases.Single(c => c.ScenarioId == "c1").Edits.Should().Be(plan.Cases[0].Edits, "the case's own text is not changed by a scenario edit");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-scenario-edited]").TextContent.Should().Be("Endret i denne planen"));
        cut.Find("[data-testid=mtp-scenario-heading]").TextContent.Should().Contain("Send inn en gyldig rapport for juni");
        Row(cut, "c1").QuerySelector("[data-testid=mtp-scenario-title]")!.TextContent.Should().Be("Send inn en gyldig rapport for juni");
        Row(cut, "c1").QuerySelector("[data-testid=mtp-row-edited]").Should().NotBeNull();
        cut.Find("[data-testid=mtp-scenario-compare]").TextContent.Should().Contain("Submit a valid report", "the source's text is one click away");

        cut.Find("[data-testid=mtp-scenario-reset]").Click();

        cut.WaitForAssertion(() => _saves.Should().HaveCount(2));
        _saves[1].ScenarioEdits.Should().BeEmpty("«Tilbakestill til kilden» removes the plan's edit");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-scenario-local]").GetAttribute("data-edited").Should().Be("false"));
    }

    [Fact]
    public void E07_saving_the_source_text_unchanged_is_no_edit()
    {
        var plan = ThreeScenarios();
        Setup(plan);
        SavesApply(plan);
        var cut = Open();

        cut.Find("[data-testid=mtp-scenario-edit]").Click();
        cut.Find("[data-testid=mtp-scenario-save]").Click();

        cut.WaitForAssertion(() => _saves.Should().ContainSingle());
        _saves[0].ScenarioEdits.Should().BeEmpty();
    }

    [Fact]
    public void E08_a_read_only_plan_offers_no_editing()
    {
        Setup(ThreeScenarios(), canWrite: false);
        var cut = Open();

        cut.FindAll("[data-testid=mtp-row-tools]").Should().BeEmpty();
        cut.FindAll("[data-testid=mtp-scenario-edit]").Should().BeEmpty();
    }
}
