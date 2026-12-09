using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using Bunit;
using FluentAssertions;
using Moq;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Testform on a test case in Planlegg og klargjør. 2026-12-09 (user: «no point of tagging … testcases as technical in Manual testing»): the
/// workspace is the form — a new case gets it without a choice, the editor shows it, and a case whose scenario reads as the other form is
/// flagged with «Flytt til …» (moved with its scenario). Suggestions never retype a case; an older case stays unset. Never "automated" or "passed".
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static readonly CoverageUserStory SpecStory = new() { Key = "s1", StoryId = "US1", Title = "User Story 1 - Accept a report", SpecificationPath = "specs/001/spec.md" };

    private static StoryGroupingDocument Decided(string scenarioId, ScenarioTestKind kind) =>
        StoryGroupingEngine.Apply(new StoryGroupingDocument { ProjectKey = "library", SpecificationPath = "specs/001/spec.md" },
            [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = scenarioId, TestKind = kind }], "anna", DateTimeOffset.UtcNow, _ => true);

    private void AddReturns(TestPlanDraft after) =>
        _api.Setup(x => x.AddManualCaseAsync(PlanId, It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((after, (string?)null));

    /// <summary>2026-12-09 (user: «no point of tagging … testcases as technical in Manual testing»): a new case has the workspace's form — no choice.</summary>
    [Fact]
    public void K01_K03_K20_a_direct_case_has_the_workspaces_form_needs_only_a_title_and_nothing_is_created_before_Legg_til()
    {
        Setup();
        AddReturns(Plan([.. Standard().Cases, Case("m9", "Kontroller at rapporten kan sendes", kind: ScenarioSourceKind.Manual, steps: [])
            with { Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Manual } }]) with { Revision = 4 });
        var cut = Open();

        cut.Find("[data-testid=mtp-new-case]").Click();
        cut.Find("[data-testid=mtp-new-context]").TextContent.Should().Contain("uten scenario");
        cut.FindAll("[data-testid=mtp-new-kind-option]").Should().BeEmpty("the form is the workspace's, not a choice");
        cut.Find("[data-testid=mtp-new-kind]").GetAttribute("data-kind").Should().Be(nameof(ScenarioTestKind.Manual));
        cut.FindAll("[data-testid=mtp-new-kind-hint]").Should().BeEmpty("a case without a scenario has nothing that reads as technical");
        cut.Find("[data-testid=mtp-new-create]").HasAttribute("disabled").Should().BeTrue("a title is needed");

        cut.Find("[data-testid=mtp-new-title-input]").Input("Kontroller at rapporten kan sendes");
        _api.Verify(x => x.AddManualCaseAsync(It.IsAny<Guid>(), It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.Find("[data-testid=mtp-new-create]").HasAttribute("disabled").Should().BeFalse("only the title was missing");
        cut.Find("[data-testid=mtp-new-create]").Click();

        _api.Verify(x => x.AddManualCaseAsync(PlanId, It.Is<AddManualTestCaseRequest>(r => r.ScenarioKey == null && r.Title == "Kontroller at rapporten kan sendes"
            && r.TestKind == ScenarioTestKind.Manual), It.IsAny<CancellationToken>()), Times.Once);
        cut.FindAll("[data-testid=mtp-new]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-kind-workspace]").TextContent.Should().Be("Manuell", "the new case opens with the workspace's form");
    }

    [Fact]
    public void K04_K05_K07_a_scenario_reviewed_as_technical_is_said_with_the_move_and_the_new_case_still_gets_the_workspaces_form()
    {
        Setup(Plan(Case("c1", "Submit a valid report", story: SpecStory), Case("c2", "Reject an invalid report", story: SpecStory)));
        _api.Setup(x => x.StoryGroupingAsync("library", "specs/001/spec.md", It.IsAny<CancellationToken>())).ReturnsAsync((Decided("c2", ScenarioTestKind.Technical), (string?)null));
        AddReturns(Plan(Case("c1", "Submit a valid report", story: SpecStory), Case("c2", "Reject an invalid report", story: SpecStory)) with { Revision = 4 });
        var cut = Open();

        NewCaseInScenario(cut, 0); // c1: no reviewed decision
        cut.FindAll("[data-testid=mtp-new-kind-hint]").Should().BeEmpty("an unreviewed recommendation says nothing about the workspace");
        cut.Find("[data-testid=mtp-new-cancel]").Click();

        NewCaseInScenario(cut, 1); // c2: reviewed Teknisk in Finn og forstå
        cut.Find("[data-testid=mtp-new-kind-hint]").TextContent.Should().Contain("vurdert som teknisk").And.Contain("Teknisk testing").And.Contain("Flytt til Teknisk testing");
        cut.Find("[data-testid=mtp-new-create]").Click();

        _api.Verify(x => x.AddManualCaseAsync(PlanId, It.Is<AddManualTestCaseRequest>(r => r.ScenarioKey == "c2" && r.TestKind == ScenarioTestKind.Manual), It.IsAny<CancellationToken>()));
        _api.Verify(x => x.ApplyStoryGroupingAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<StoryGroupingChangeRequest>(), It.IsAny<CancellationToken>()), Times.Never,
            "creating a case never changes the scenario's decision");
    }

    [Fact]
    public void K08_K11_K12_the_editor_has_no_testform_choice_the_form_is_the_workspace_and_nothing_is_dirty()
    {
        var c1 = Case("c1", "Submit a valid report", story: Story6) with { Edits = new TestCaseEdits { Title = "Send inn en gyldig rapport", Priority = "P1" } };
        Setup(Plan(c1));
        var cut = Open();

        cut.FindAll("[data-testid=mtp-kind-option]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-kind]").GetAttribute("data-kind").Should().Be(nameof(ScenarioTestKind.Manual));
        cut.Find("[data-testid=mtp-kind-workspace]").TextContent.Should().Be("Manuell");
        cut.FindAll("[data-testid=mtp-kind-wrong-place]").Should().BeEmpty("nothing reads the case as technical");
        cut.Find("[data-testid=mtp-kind-move]").TextContent.Should().Be("Flytt til Teknisk testing");
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeTrue("showing the form is not an edit");
        cut.FindAll("[data-testid=mtp-case-kind]").Should().BeEmpty("2026-12-06: the list shows no Manuell / Teknisk chip");
    }

    [Fact]
    public void K10_K13_K14_a_case_whose_scenario_was_reviewed_as_technical_is_flagged_with_the_move_and_an_older_case_stays_unset()
    {
        var manual = Case("c1", "Submit a valid report", story: SpecStory) with { Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Manual } };
        var legacy = Case("c2", "Reject an invalid report", story: SpecStory);
        Setup(Plan(manual, legacy));
        _api.Setup(x => x.StoryGroupingAsync("library", "specs/001/spec.md", It.IsAny<CancellationToken>())).ReturnsAsync((Decided("c1", ScenarioTestKind.Technical), (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mtp-kind]").GetAttribute("data-kind").Should().Be(nameof(ScenarioTestKind.Manual), "the form is the workspace's");
        cut.FindAll("[data-testid=mtp-kind-option]").Should().BeEmpty();

        var form = P.CaseForm.From(legacy);
        form.TestKind.Should().BeNull("an older case is never given a type it was not given");
        form.ToEdits(legacy).TestKind.Should().BeNull();
        form.IsDirty(legacy).Should().BeFalse();
    }

    [Fact]
    public void K15_K16_every_case_is_listed_a_technical_case_in_a_manual_plan_is_flagged_with_the_move_and_the_list_never_says_automation_or_a_result()
    {
        // api1 is technical by the heuristic; a person chose Manuell for it, so it is manual. c3 is Teknisk: it belongs in Technical Testing.
        var api = Case("api1", "GET /reports", capability: ScenarioOwnership.ApiContract, type: ScenarioCandidateType.ApiContract) with { Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Manual } };
        var tech = Case("c3", "Submit a valid report", story: Story6) with { Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Technical } };
        P.TechnicalReason(api).Should().BeNull();
        P.TechnicalReason(tech).Should().Be("Testtypen er Teknisk");

        Setup(Plan(api, tech));
        var cut = Open();
        cut.FindAll("[data-testid=mtp-case]").Select(c => c.GetAttribute("data-case")).Should().BeEquivalentTo(["api1", "c3"], "2026-12-09: nothing is hidden");
        cut.FindAll("[data-testid=mtp-hidden]").Should().BeEmpty();
        cut.FindAll("[data-testid=mtp-technical]").Should().BeEmpty("«Vis teknisk innhold» is gone");
        var wrong = cut.Find("[data-testid=mtp-wrong-place]");
        wrong.GetAttribute("data-count").Should().Be("1");
        wrong.TextContent.Should().Contain("hører hjemme i Teknisk testing");
        cut.Find("[data-testid=mtp-wrong-place-move]").TextContent.Should().Be("Flytt det til Teknisk testing");
        cut.FindAll("[data-testid=mtp-case-kind]").Should().BeEmpty("2026-12-06: the list shows no Manuell / Teknisk chip");
        // 2026-12-07: «Automatisert» is a choice of the editor's «Utførelse»; the LIST never says it.
        cut.Find("[data-testid=mtp-master]").TextContent.Should().NotContain("Automatisert").And.NotContain("Bestått");
    }

    [Fact]
    public void K06_suggestions_say_where_they_come_from_and_a_direct_case_has_none()
    {
        var c = Case("c1", "Submit a valid report", story: SpecStory);
        P.SuggestKind(null, null).Should().BeNull();
        P.SuggestionText(null).Should().Be("Velg testtype for testtilfellet.");
        var open = P.SuggestKind(c, null)!;
        open.Reviewed.Should().BeNull("an unreviewed scenario has no decision");
        P.SuggestionText(open).Should().StartWith("Anbefalt for scenarioet:", "the execution suitability Finn og forstå shows; «Manuell + teknisk» leaves both choices open");
        P.CaseKindLabel(null).Should().Be("Ikke angitt");
        P.CaseKindLabel(ScenarioTestKind.Technical).Should().Be("Teknisk");
    }

    [Fact]
    public void K05b_a_scenario_reviewed_as_Begge_needs_no_move_hint()
    {
        Setup(Plan(Case("c1", "Submit a valid report", story: SpecStory)));
        _api.Setup(x => x.StoryGroupingAsync("library", "specs/001/spec.md", It.IsAny<CancellationToken>())).ReturnsAsync((Decided("c1", ScenarioTestKind.Both), (string?)null));
        var cut = Open();

        NewCaseInScenario(cut, 0);
        cut.FindAll("[data-testid=mtp-new-kind-option]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-new-kind]").GetAttribute("data-kind").Should().Be(nameof(ScenarioTestKind.Manual));
        cut.FindAll("[data-testid=mtp-new-kind-hint]").Should().BeEmpty("«Begge» belongs in both workspaces");
    }
}
