using BirkNext.TestPlanning;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-02 (user report: «Forkast endringer» in Planlegg og klargjør does nothing): discard restores the last SAVED state of the open case only,
/// in every language view, never saves anything, and leaves «Lagre» and «Forkast endringer» disabled when nothing is unsaved.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static TestCaseDraft Translated(TestCaseDraft c, TestCaseTranslation nb) => c with { Translations = new() { [ScenarioPlanning.Norwegian] = nb } };

    private static string Value(IRenderedComponent<BirkNext.Web.Pages.ManualTestingPlan> cut, string testId) => cut.Find($"[data-testid={testId}]").GetAttribute("value") ?? "";

    private static void ExpectClean(IRenderedComponent<BirkNext.Web.Pages.ManualTestingPlan> cut, string because)
    {
        cut.Find("[data-testid=mtp-discard]").HasAttribute("disabled").Should().BeTrue(because);
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeTrue(because);
    }

    [Fact]
    public void D1_one_field_changed_and_discarded_is_restored_and_both_buttons_are_disabled_again()
    {
        Setup();
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=c1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));
        ExpectClean(cut, "an opened case has no unsaved changes");

        cut.Find("[data-testid=mtp-title]").Input("Endret tittel");
        cut.Find("[data-testid=mtp-discard]").HasAttribute("disabled").Should().BeFalse("there is an unsaved change");
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeFalse();

        cut.Find("[data-testid=mtp-discard]").Click();

        Value(cut, "mtp-title").Should().Be("Submit a valid report");
        ExpectClean(cut, "nothing is unsaved after discarding");
        cut.FindAll("[data-testid=mtp-unsaved]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-editor]").Should().NotBeNull("the editor stays on the same case");
        _api.Verify(x => x.SaveAsync(It.IsAny<Guid>(), It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Never, "discard never saves");
    }

    [Fact]
    public void D2_several_fields_and_a_step_changed_and_discarded_are_all_restored()
    {
        Setup();
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=c1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));
        cut.Find("[data-testid=mtp-title]").Input("A");
        cut.Find("[data-testid=mtp-purpose]").Input("B");
        cut.FindAll("[data-testid=mtp-step-action]")[0].Input("C");

        cut.Find("[data-testid=mtp-discard]").Click();

        (Value(cut, "mtp-title"), Value(cut, "mtp-purpose"), cut.FindAll("[data-testid=mtp-step-action]")[0].GetAttribute("value"))
            .Should().Be(("Submit a valid report", "Check Submit a valid report", "Open the form"));
        ExpectClean(cut, "every field is back");
    }

    [Fact]
    public void D3_Norwegian_edits_are_discarded_in_the_compare_view_and_the_saved_translation_is_kept()
    {
        var nb = new TestCaseTranslation { Title = "Send en gyldig rapport", Purpose = "Kontroller", Steps = ["Åpne skjemaet", "Send rapporten"], StepExpected = ["Skjemaet åpnes", null], ExpectedResult = "Rapporten lagres" };
        Setup(Plan(Translated(Case("c1", "Submit a valid report", story: Story6), nb)));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=c1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));
        cut.Find("[data-testid=mtp-lang-option][data-lang=Compare]").Click();
        ExpectClean(cut, "a saved translation is not an unsaved change");

        cut.Find("[data-testid=mtp-tr-title]").Input("Endret norsk tittel");
        cut.Find("[data-testid=mtp-title]").Input("Changed original");
        cut.Find("[data-testid=mtp-discard]").Click();

        (Value(cut, "mtp-tr-title"), Value(cut, "mtp-title")).Should().Be(("Send en gyldig rapport", "Submit a valid report"));
        ExpectClean(cut, "both languages are back to the saved text");
    }

    [Fact]
    public void D4_a_saved_translation_with_surrounding_whitespace_is_not_an_unsaved_change()
    {
        // Translator output and imported text can end with a newline or a space; the editor trims what it compares. Before, a case whose saved
        // Norwegian title or purpose had surrounding whitespace counted as unsaved the moment it opened: «Forkast endringer» restored it and it was
        // still «unsaved» — the button seemed to do nothing, and «Lagre» stayed enabled.
        var nb = new TestCaseTranslation { Title = "Send en gyldig rapport\n", Purpose = " Kontroller ", Preconditions = "En skole\r\n", ExpectedResult = "Rapporten lagres ", Steps = ["Åpne skjemaet", "Send rapporten"] };
        Setup(Plan(Translated(Case("c1", "Submit a valid report", story: Story6), nb)));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=c1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));

        ExpectClean(cut, "only whitespace around the saved text — nothing was edited");
        cut.Find("[data-testid=mtp-tr-title]").Input("Annen tittel");
        cut.Find("[data-testid=mtp-discard]").Click();
        ExpectClean(cut, "after discarding, the case is clean again");
    }

    [Fact]
    public void D5_after_a_save_discard_restores_the_saved_version_not_the_original_one()
    {
        var saved = Plan(Case("c1", "Lagret tittel", story: Story6)) with { Revision = 4 };
        Setup();
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((saved, (string?)null));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=c1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));
        cut.Find("[data-testid=mtp-title]").Input("Lagret tittel");
        cut.Find("[data-testid=mtp-save]").Click();
        cut.WaitForAssertion(() => ExpectClean(cut, "saved"));

        cut.Find("[data-testid=mtp-title]").Input("Ikke lagret");
        cut.Find("[data-testid=mtp-discard]").Click();

        Value(cut, "mtp-title").Should().Be("Lagret tittel", "only the unsaved change is discarded");
        ExpectClean(cut, "back to the saved version");
        _api.Verify(x => x.SaveAsync(It.IsAny<Guid>(), It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Once, "only the explicit save");
    }

    [Fact]
    public void D6_a_case_without_a_user_story_is_discarded_the_same_way()
    {
        Setup(Plan(Case("ui1", "Barnespesifikke roller: «Aktiver»", expected: null, capability: ScenarioOwnership.UiSource)));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=ui1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));
        ExpectClean(cut, "opened");
        cut.Find("[data-testid=mtp-title]").Input("Aktivere barnespesifikk rolle");
        cut.Find("[data-testid=mtp-discard]").Click();
        Value(cut, "mtp-title").Should().Be("Barnespesifikke roller: «Aktiver»");
        ExpectClean(cut, "discarded");
    }
}
