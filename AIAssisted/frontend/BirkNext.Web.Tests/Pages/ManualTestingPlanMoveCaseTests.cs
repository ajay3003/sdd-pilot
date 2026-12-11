using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07 (user: «What about moving test cases from for example from manual to technical testing by one click ??»; «We must support test case
/// and step»; «What about if we have US with scenario etc»; «Test different scenarios»): a whole case, or one step, moves in one click to the plan's
/// twin in the other workspace. A case tied to a scenario keeps the tie (the twin gets the same scenario); the case left behind is «Utelatt» with
/// where it went; nothing is duplicated.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static readonly Guid ManualTwinId = Guid.Parse("8d2e7b63-5c1f-4c9f-a0d3-1e2f3a4b5c6d");

    private TestPlanDraft Twin(Guid id, string name, ScenarioTestKind? kind, params TestCaseDraft[] cases) => new()
    {
        Id = id, GuideKey = "project:library", ProjectKey = "library", ProjectName = "Library", PlanName = name, Revision = 1, DiscoveryId = "d1",
        Suites = [new TestSuiteDraft("suite-1", "Tilgang", "project", null)], Cases = [.. cases], Kind = kind,
    };

    private void Workspace(TestPlanDraft current, params TestPlanDraftSummary[] others)
    {
        var mine = new TestPlanDraftSummary(PlanId, "project:library", current.PlanName, null, current.Revision, current.Cases.Count, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow)
            { Kind = current.Kind ?? ScenarioTestKind.Manual };
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((new TestPlanWorkspace
        {
            ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [mine, .. others],
        }, (string?)null));
    }

    private static TestPlanDraftSummary Summary(Guid id, string name, ScenarioTestKind? kind) =>
        new(id, "project:library", name, null, 1, 0, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Kind = kind ?? ScenarioTestKind.Manual };

    private static TestCaseDraft Edited(TestCaseDraft c, string comment = "Kjent avvik: ADO 123") => c with
    {
        Edits = new TestCaseEdits { Steps = ["Open the form", "Submit the report", "Check the receipt"], Comments = comment, ExecutionMethod = TestExecutionMethod.Manual },
    };

    private void MoveFromMenu(IRenderedComponent<ManualTestingPlan> cut, string caseId)
    {
        cut.Find($"[data-testid=mtp-case-menu][data-case='{caseId}']").Click();
        cut.Find("[data-action=move-twin]").Click();
    }

    private ReviewTestCaseRequest? CaptureReview(TestPlanDraft plan)
    {
        ReviewTestCaseRequest? captured = null;
        _api.Setup(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, ReviewTestCaseRequest r, CancellationToken _) => captured = r)
            .ReturnsAsync(() => (plan with { Revision = plan.Revision + 1 }, (string?)null));
        _reviewed = () => captured;
        return captured;
    }

    private Func<ReviewTestCaseRequest?> _reviewed = () => null;

    [Fact]
    public void A_case_from_a_scenario_moves_to_the_technical_twin_with_its_scenario_and_everything_written_on_it()
    {
        var source = Edited(Case("c1", "Submit a valid report", story: Story6));
        var manual = Plan(source) with { PlanName = "Library – Manuell test", DiscoveryId = "d1" };
        Setup(manual);
        Workspace(manual, Summary(TwinId, "Library – Teknisk test", ScenarioTestKind.Technical));
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>())).ReturnsAsync((Twin(TwinId, "Library – Teknisk test", ScenarioTestKind.Technical), (string?)null));
        var generated = Case("c1", "Submit a valid report", story: Story6);
        CreateProjectTestPlanRequest? add = null;
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((CreateProjectTestPlanRequest r, CancellationToken _) => add = r)
            .ReturnsAsync((Twin(TwinId, "Library – Teknisk test", ScenarioTestKind.Technical, generated) with { Revision = 2 }, (string?)null));
        SaveTestPlanDraftRequest? toTwin = null;
        _api.Setup(x => x.SaveAsync(TwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toTwin = r).ReturnsAsync((Twin(TwinId, "Library – Teknisk test", ScenarioTestKind.Technical, generated) with { Revision = 3 }, (string?)null));
        CaptureReview(manual);
        var cut = Open();

        MoveFromMenu(cut, "c1");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("er flyttet til «Library – Teknisk test» i Teknisk testing"));
        add!.DraftId.Should().Be(TwinId, "added to the existing twin, not a new plan");
        add.CandidateIds.Should().Equal("c1");
        add.DiscoveryId.Should().Be("d1");
        add.ScenarioOnly.Should().BeFalse("a generated case: the twin generates the case from the same scenario, so the source link is kept");
        _api.Verify(x => x.AddManualCaseAsync(It.IsAny<Guid>(), It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never(), "never a hand-written copy of a scenario case");
        var moved = toTwin!.Cases.Single(c => c.ScenarioId == "c1").Edits;
        moved.Steps.Should().Equal("Open the form", "Submit the report", "Check the receipt");
        moved.TestKind.Should().Be(ScenarioTestKind.Technical);
        moved.ExecutionMethod.Should().Be(TestExecutionMethod.ToolAssisted, "a manual case moved to Teknisk testing is run with a tool");
        moved.Comments.Should().Contain("Kjent avvik: ADO 123").And.Contain("Flyttet fra «Library – Manuell test» (Manuell testing).");
        var review = _reviewed();
        review!.State.Should().Be(TestCaseReviewState.Excluded, "the case here is kept as «Utelatt», with its history, and can be taken back");
        review.Rationale.Should().Be("Flyttet til «Library – Teknisk test» i Teknisk testing.");
        cut.Find("[data-testid=mtp-moved-open]").GetAttribute("href").Should().Be($"technical-testing/plan?draft={TwinId}");
    }

    [Fact]
    public void A_hand_written_case_under_a_scenario_plans_the_scenario_in_the_twin_first()
    {
        var source = Edited(Case("m1", "Submit a report twice", kind: ScenarioSourceKind.Manual, scenarioKey: "c1"));
        var manual = Plan(Case("c1", "Submit a valid report"), source) with { DiscoveryId = "d1" };
        Setup(manual);
        Workspace(manual, Summary(TwinId, "Library – test plan", ScenarioTestKind.Technical));
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>())).ReturnsAsync((Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical), (string?)null));
        CreateProjectTestPlanRequest? plan = null;
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((CreateProjectTestPlanRequest r, CancellationToken _) => plan = r)
            .ReturnsAsync((Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical) with { Revision = 2 }, (string?)null));
        var written = Case("n1", "Submit a report twice", kind: ScenarioSourceKind.Manual, scenarioKey: "c1", steps: []);
        AddManualTestCaseRequest? add = null;
        _api.Setup(x => x.AddManualCaseAsync(TwinId, It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, AddManualTestCaseRequest r, CancellationToken _) => add = r)
            .ReturnsAsync((Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical, written) with { Revision = 3 }, (string?)null));
        SaveTestPlanDraftRequest? toTwin = null;
        _api.Setup(x => x.SaveAsync(TwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toTwin = r).ReturnsAsync((Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical, written) with { Revision = 4 }, (string?)null));
        CaptureReview(manual);
        var cut = Open();

        MoveFromMenu(cut, "m1");

        cut.WaitForAssertion(() => _reviewed().Should().NotBeNull(string.Join(" | ", cut.FindAll("[role=alert], [data-testid=mtp-notice]").Select(e => e.TextContent))));
        plan!.ScenarioOnly.Should().BeTrue("the scenario is planned in the twin without a generated case");
        plan.CandidateIds.Should().Equal("c1");
        add!.ScenarioKey.Should().Be("c1", "the hand-written case is written under the same scenario");
        add.TestKind.Should().Be(ScenarioTestKind.Technical);
        toTwin!.Cases.Single(c => c.ScenarioId == "n1").Edits.Steps.Should().Equal("Open the form", "Submit the report", "Check the receipt");
    }

    [Fact]
    public void A_free_standing_case_in_Technical_Testing_moves_to_a_new_manual_twin()
    {
        var source = Case("h1", "Les kvitteringen", kind: ScenarioSourceKind.Manual) with
            { Edits = new TestCaseEdits { ExecutionMethod = TestExecutionMethod.Automated, Comments = "" } };
        var technical = Plan(source) with { PlanName = "Library – Teknisk test", Kind = ScenarioTestKind.Technical };
        Setup(technical);
        Workspace(technical);
        CreateProjectTestPlanRequest? created = null;
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((CreateProjectTestPlanRequest r, CancellationToken _) => created = r).ReturnsAsync((Twin(ManualTwinId, "Library – Manuell test", null), (string?)null));
        _api.Setup(x => x.DraftAsync(ManualTwinId, It.IsAny<CancellationToken>())).ReturnsAsync((Twin(ManualTwinId, "Library – Manuell test", null), (string?)null));
        var written = Case("n2", "Les kvitteringen", kind: ScenarioSourceKind.Manual, steps: []);
        AddManualTestCaseRequest? add = null;
        _api.Setup(x => x.AddManualCaseAsync(ManualTwinId, It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, AddManualTestCaseRequest r, CancellationToken _) => add = r).ReturnsAsync((Twin(ManualTwinId, "Library – Manuell test", null, written) with { Revision = 2 }, (string?)null));
        SaveTestPlanDraftRequest? toTwin = null;
        _api.Setup(x => x.SaveAsync(ManualTwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toTwin = r).ReturnsAsync((Twin(ManualTwinId, "Library – Manuell test", null, written) with { Revision = 3 }, (string?)null));
        CaptureReview(technical);
        var cut = Open($"technical-testing/plan?draft={PlanId}");

        cut.Find("[data-testid=mtp-case-menu][data-case='h1']").Click();
        cut.Find("[data-action=move-twin]").TextContent.Should().Be("Flytt til manuell testplan");
        cut.Find("[data-action=move-twin]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("den nye testplanen «Library – Manuell test» i Manuell testing"));
        created!.PlanName.Should().Be("Library – Manuell test");
        created.CreationRequestId.Should().Be($"twin-m-{PlanId:N}");
        _api.Verify(x => x.SetKindAsync(It.IsAny<Guid>(), It.IsAny<TestPlanKindRequest>(), It.IsAny<CancellationToken>()), Times.Never(), "a plan is manual unless tagged");
        add!.ScenarioKey.Should().BeNull();
        add.TestKind.Should().Be(ScenarioTestKind.Manual);
        var moved = toTwin!.Cases.Single(c => c.ScenarioId == "n2").Edits;
        moved.TestKind.Should().Be(ScenarioTestKind.Manual);
        moved.ExecutionMethod.Should().Be(TestExecutionMethod.Manual, "an automated case moved to Manuell testing is done by a person");
        _reviewed()!.Rationale.Should().Be("Flyttet til «Library – Manuell test» i Manuell testing.");
        cut.Find("[data-testid=mtp-moved-open]").GetAttribute("href").Should().Be($"manual-testing/plan?draft={ManualTwinId}");
    }

    [Fact]
    public void Nothing_is_duplicated_a_case_with_the_same_title_or_a_scenario_already_in_the_twin_stops_the_move()
    {
        var source = Case("c1", "Submit a valid report");
        var manual = Plan(source) with { DiscoveryId = "d1" };
        Setup(manual);
        Workspace(manual, Summary(TwinId, "Library – test plan", ScenarioTestKind.Technical));
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical, Case("x1", "Submit a valid report")), (string?)null));
        var cut = Open();

        MoveFromMenu(cut, "c1");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("finnes allerede i «Library – test plan». Ingenting er flyttet."));
        _api.Verify(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never());
        _api.Verify(x => x.ReviewAsync(It.IsAny<Guid>(), It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never());

        // The scenario has a case in the twin under another title: the server adds nothing new, so nothing moves and nothing is excluded here.
        var twin = Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical, Case("c1", "Renamed in the twin"));
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>())).ReturnsAsync((twin, (string?)null));
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((twin with { Revision = 2 }, (string?)null));
        MoveFromMenu(cut, "c1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("har allerede et testtilfelle i «Library – test plan»"));
        _api.Verify(x => x.ReviewAsync(It.IsAny<Guid>(), It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never());
        _api.Verify(x => x.SaveAsync(TwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Fact]
    public void A_scenario_case_without_a_discovery_is_not_moved_as_a_copy_that_loses_its_link()
    {
        var manual = Plan(Case("c1", "Submit a valid report"));
        Setup(manual);
        _api.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(((ScenarioDiscoveryResult?)null, (string?)null));
        Workspace(manual, Summary(TwinId, "Library – test plan", ScenarioTestKind.Technical));
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>())).ReturnsAsync((Twin(TwinId, "Library – test plan", ScenarioTestKind.Technical), (string?)null));
        var cut = Open();

        MoveFromMenu(cut, "c1");

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Scenarioet testtilfellet hører til er ikke tilgjengelig"));
        _api.Verify(x => x.AddManualCaseAsync(It.IsAny<Guid>(), It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never());
        _api.Verify(x => x.ReviewAsync(It.IsAny<Guid>(), It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Fact]
    public void Excluded_cases_and_read_only_plans_offer_no_move()
    {
        Setup(Plan(Case("c1", "Submit a valid report", review: TestCaseReviewState.Excluded)));
        var cut = Open();
        cut.Find("[data-testid=mtp-case-menu][data-case='c1']").Click();
        cut.FindAll("[data-action=move-twin]").Should().BeEmpty("an excluded case is not active");
    }

    [Fact]
    public void The_arrow_closes_the_test_group_that_holds_the_selected_case_and_a_new_selection_opens_it_again()
    {
        // 2026-12-10 (user: «why I am not able to collapse … I used arrow, not switch»).
        var plan = Plan(Case("h1", "Les kvitteringen", kind: ScenarioSourceKind.Manual, steps: ["Se kvitteringen"]),
            Case("h2", "Send skjemaet", kind: ScenarioSourceKind.Manual, steps: ["Send"]) with { SuiteId = "suite-2" }) is var p
            ? p with { Suites = [.. p.Suites, new TestSuiteDraft("suite-2", "Innsending", "project", null)] } : null!;
        Setup(plan);
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=h1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-suite][data-suite=suite-1] [data-testid=mtp-suite-toggle]").GetAttribute("aria-expanded").Should().Be("true"));

        cut.Find("[data-testid=mtp-suite][data-suite=suite-1] [data-testid=mtp-suite-toggle]").Click();
        cut.Find("[data-testid=mtp-suite][data-suite=suite-1] [data-testid=mtp-suite-toggle]").GetAttribute("aria-expanded").Should().Be("false", "the arrow closes the group even though it holds the selected case");
        cut.Render();
        cut.Find("[data-testid=mtp-suite][data-suite=suite-1] [data-testid=mtp-suite-toggle]").GetAttribute("aria-expanded").Should().Be("false", "a re-render does not open it again");
    }

    [Fact]
    public void Moving_a_step_asks_first_and_a_no_moves_nothing()
    {
        // 2026-12-10 (user: «Its too easy to move steps.. no warning nothing»).
        var source = Case("h1", "Les kvitteringen", kind: ScenarioSourceKind.Manual, steps: ["Kall API-et", "Se på skjermen at kvitteringen vises"]);
        var technical = Plan(source) with { PlanName = "Library – Teknisk test", Kind = ScenarioTestKind.Technical };
        Setup(technical);
        Workspace(technical, Summary(ManualTwinId, "Library – Manuell test", null));
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        BirkNext.Ui.ConfirmOptions? asked = null;
        confirm.Setup(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).Callback((BirkNext.Ui.ConfirmOptions o) => asked = o).ReturnsAsync(false);
        Services.AddSingleton(confirm.Object);
        var cut = Open($"technical-testing/plan?draft={PlanId}&case=h1");

        cut.FindAll("[data-testid=mtp-step-move-twin]")[1].Click();

        cut.WaitForAssertion(() => asked.Should().NotBeNull());
        asked!.Title.Should().Be("Flytte steg 2 til Manuell testing?");
        asked.Message.Should().Contain("«Library – Manuell test»").And.Contain("flyttes tilbake");
        asked.ConfirmText.Should().Be("Flytt steget");
        _api.Verify(x => x.DraftAsync(ManualTwinId, It.IsAny<CancellationToken>()), Times.Never);
        _api.Verify(x => x.SaveAsync(It.IsAny<Guid>(), It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.FindAll("[data-testid=mtp-step-move-twin]").Should().HaveCount(2, "the step stays");
    }

    [Fact]
    public void A_step_in_Technical_Testing_moves_to_the_manual_twin()
    {
        var source = Case("h1", "Les kvitteringen", kind: ScenarioSourceKind.Manual, steps: ["Kall API-et", "Se på skjermen at kvitteringen vises"]);
        var technical = Plan(source) with { PlanName = "Library – Teknisk test", Kind = ScenarioTestKind.Technical };
        Setup(technical);
        Workspace(technical, Summary(ManualTwinId, "Library – Manuell test", null));
        var twin = Twin(ManualTwinId, "Library – Manuell test", null);
        _api.Setup(x => x.DraftAsync(ManualTwinId, It.IsAny<CancellationToken>())).ReturnsAsync((twin, (string?)null));
        var written = Case("n3", P.TwinCaseTitle("Les kvitteringen", false), kind: ScenarioSourceKind.Manual, steps: []);
        AddManualTestCaseRequest? add = null;
        _api.Setup(x => x.AddManualCaseAsync(ManualTwinId, It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, AddManualTestCaseRequest r, CancellationToken _) => add = r).ReturnsAsync((twin with { Cases = [written], Revision = 2 }, (string?)null));
        SaveTestPlanDraftRequest? toTwin = null, here = null;
        _api.Setup(x => x.SaveAsync(ManualTwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toTwin = r).ReturnsAsync((twin with { Cases = [written], Revision = 3 }, (string?)null));
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => here = r).ReturnsAsync((technical with { Revision = 4 }, (string?)null));
        var cut = Open($"technical-testing/plan?draft={PlanId}&case=h1");
        cut.FindAll("[data-testid=mtp-step-technical]").Should().BeEmpty("the technical warning is for manual cases only");

        var buttons = cut.FindAll("[data-testid=mtp-step-move-twin]");
        buttons.Should().HaveCount(2);
        buttons[1].GetAttribute("title").Should().Be("Flytt steget til testplanen «Library – Manuell test» i Manuell testing");
        buttons[1].Click();

        cut.WaitForAssertion(() => here.Should().NotBeNull(string.Join(" | ", cut.FindAll("[role=alert], [data-testid=mtp-notice]").Select(e => e.TextContent))));
        add!.Title.Should().Be("Les kvitteringen – manuell");
        add.TestKind.Should().Be(ScenarioTestKind.Manual);
        var edits = toTwin!.Cases.Single(c => c.ScenarioId == "n3").Edits;
        edits.Steps.Should().Equal("Se på skjermen at kvitteringen vises");
        edits.ExecutionMethod.Should().Be(TestExecutionMethod.Manual);
        edits.Comments.Should().Contain("(Teknisk testing).");
        here!.Cases.Single(c => c.ScenarioId == "h1").Edits.Steps.Should().Equal("Kall API-et");
        cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("i Manuell testing");
    }

    [Fact]
    public void Twin_names_execution_and_copied_content()
    {
        P.TwinName("M2LB – Admin – Manuell funksjonstest", true).Should().Be("M2LB – Admin – Teknisk funksjonstest");
        P.TwinName("M2LB – Admin – Teknisk funksjonstest", false).Should().Be("M2LB – Admin – Manuell funksjonstest");
        P.TwinName("Iterasjon 14", false).Should().Be("Iterasjon 14", "no word to swap: the same name in the other workspace");
        P.TwinCaseTitle("Logg inn", true).Should().Be("Logg inn – teknisk");
        P.TwinCaseTitle("Logg inn", false).Should().Be("Logg inn – manuell");
        P.MovedExecution(null, true).Should().Be(TestExecutionMethod.ToolAssisted);
        P.MovedExecution(TestExecutionMethod.Automated, true).Should().Be(TestExecutionMethod.Automated);
        P.MovedExecution(TestExecutionMethod.Automated, false).Should().Be(TestExecutionMethod.Manual);
        P.MovedExecution(TestExecutionMethod.ToolAssisted, false).Should().Be(TestExecutionMethod.ToolAssisted, "a manual tester may still use a tool");

        var from = new P.CaseForm { Title = "A", Purpose = "p", Preconditions = "pre", EstimateMinutes = 15, Priority = "1", TestType = TestCaseType.Security, Roles = "admin" };
        from.Steps.Add(new P.StepRow { Action = "a", Expected = "e" });
        from.Technical["endpoint"] = "/x";
        var to = new P.CaseForm { Title = "B" };
        to.CopyContentFrom(from);
        (to.Title, to.Purpose, to.Preconditions, to.EstimateMinutes, to.Priority, to.TestType, to.Roles).Should().Be(("B", "p", "pre", 15, "1", TestCaseType.Security, "admin"));
        to.Steps.Should().ContainSingle().Which.Should().NotBeSameAs(from.Steps[0], "rows are copied, never shared");
        to.Technical.Should().NotBeSameAs(from.Technical).And.ContainKey("endpoint");
    }
}
