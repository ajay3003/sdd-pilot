using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07 (user: «This looks like technical testcases in ADM testplan … This can happen in future»; «create testplan with same name in Technical
/// Testing and move testcase there in one click»; «technical twin testplan can be overwritten if tester finds one more test case»): a technical step
/// of a manual case is said on the step and moves, in one click, to the plan's technical twin — created the first time, reused after that.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static readonly Guid TwinId = Guid.Parse("7c1f6a52-4b0e-4b8e-9f7a-0c2d1e3f4a5b");

    private static TestCaseDraft ApiStepCase() => Case("c1", "Uautorisert bruker nektes Admin-tilgang",
        steps: ["Åpne en kjent Admin-URL direkte.", "Send en tillatt testforespørsel mot Admin-API-et uten Admin-autorisasjon."]) with
    {
        Generated = Case("c1", "x").Generated with { Title = "Uautorisert bruker nektes Admin-tilgang", Steps = ["Åpne en kjent Admin-URL direkte.", "Send en tillatt testforespørsel mot Admin-API-et uten Admin-autorisasjon."],
            StepExpected = ["Tilgang nektes, og ingen Admin-data vises.", "Uten token: HTTP 401."] },
    };

    private static TestPlanDraft ManualPlan() => Plan(ApiStepCase()) with { PlanName = "M2LB – Admin – Manuell funksjons- og tilgangstest" };

    private TestPlanDraft TwinPlan(params TestCaseDraft[] cases) => new()
    {
        Id = TwinId, GuideKey = "project:library", ProjectKey = "library", ProjectName = "Library", PlanName = "M2LB – Admin – Teknisk funksjons- og tilgangstest",
        Revision = 1, Suites = [new TestSuiteDraft("suite-1", "Tilgang", "project", null)], Cases = [.. cases], Kind = ScenarioTestKind.Technical,
    };

    private void WithTwinInWorkspace(TestPlanDraft manual)
    {
        var mine = new TestPlanDraftSummary(PlanId, "project:library", manual.PlanName, null, manual.Revision, 1, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow);
        var twin = new TestPlanDraftSummary(TwinId, "project:library", "M2LB – Admin – Teknisk funksjons- og tilgangstest", null, 1, 1, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow)
            { Kind = ScenarioTestKind.Technical, Permanent = true };
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((new TestPlanWorkspace
        {
            ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [mine, twin],
        }, (string?)null));
    }

    [Fact]
    public void A_technical_step_in_a_manual_case_is_said_on_the_step_only()
    {
        Setup(ManualPlan());
        var cut = Open();
        cut.FindAll("[data-testid=mtp-step-technical]").Should().HaveCount(1, "the URL step is a screen step; the API call is not");
        cut.Find("[data-testid=mtp-step-move-technical]").GetAttribute("title").Should().Contain("M2LB – Admin – Teknisk funksjons- og tilgangstest");
        P.IsTechnicalStep("Åpne egen bruker i Brukertilgang.", "Handlingen avvises (API: SELF_ASSIGNMENT_FORBIDDEN).").Should().BeFalse("a note in the expected result is not a tool step");
        P.IsTechnicalStep("Kall endepunktet uten token.", "401").Should().BeTrue();
        P.TechnicalTwinName("Library – test plan").Should().Be("Library – test plan", "no «Manuell» in the name: the same name, in Teknisk testing");
    }

    [Fact]
    public void Moving_a_step_reuses_the_twin_and_appends_to_its_existing_technical_case()
    {
        var manual = ManualPlan();
        Setup(manual);
        WithTwinInWorkspace(manual);
        var existing = Case("t1", P.TechnicalCaseTitle("Uautorisert bruker nektes Admin-tilgang"), kind: ScenarioSourceKind.Manual, steps: ["Send en Admin-spørring uten token."]) with
        {
            Generated = Case("t1", "x").Generated with { Title = P.TechnicalCaseTitle("Uautorisert bruker nektes Admin-tilgang"), Steps = ["Send en Admin-spørring uten token."], StepExpected = ["HTTP 401."] },
        };
        var twin = TwinPlan(existing);
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>())).ReturnsAsync((twin, (string?)null));
        SaveTestPlanDraftRequest? toTwin = null, toManual = null;
        _api.Setup(x => x.SaveAsync(TwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toTwin = r).ReturnsAsync((twin with { Revision = 2 }, (string?)null));
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toManual = r).ReturnsAsync((manual with { Revision = 4 }, (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mtp-step-move-technical]").Click();

        cut.WaitForAssertion(() => toManual.Should().NotBeNull(string.Join(" | ", cut.FindAll(".mt-alert, [role=alert], [data-testid=mtp-notice]").Select(e => e.TextContent))));
        _api.Verify(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never(), "the twin exists: reused");
        _api.Verify(x => x.AddManualCaseAsync(It.IsAny<Guid>(), It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never(), "the same case in the twin gets the step");
        var twinCase = toTwin!.Cases.Single(c => c.ScenarioId == "t1").Edits;
        twinCase.Steps.Should().Equal("Send en Admin-spørring uten token.", "Send en tillatt testforespørsel mot Admin-API-et uten Admin-autorisasjon.");
        twinCase.Comments.Should().Contain("Steg flyttet fra «M2LB – Admin – Manuell funksjons- og tilgangstest»");
        var manualCase = toManual!.Cases.Single(c => c.ScenarioId == "c1").Edits;
        manualCase.Steps.Should().Equal("Åpne en kjent Admin-URL direkte.");
        manualCase.Comments.Should().Contain("er flyttet til «M2LB – Admin – Teknisk funksjons- og tilgangstest»");
        cut.Find("[data-testid=mtp-moved-open]").GetAttribute("href").Should().Be($"technical-testing/plan?draft={TwinId}");
    }

    [Fact]
    public void Moving_a_step_without_a_twin_creates_it_tagged_Teknisk_with_a_new_technical_case()
    {
        var manual = ManualPlan();
        Setup(manual);
        var empty = TwinPlan() with { Kind = null };
        CreateProjectTestPlanRequest? created = null;
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback((CreateProjectTestPlanRequest r, CancellationToken _) => created = r).ReturnsAsync((empty, (string?)null));
        _api.Setup(x => x.SetKindAsync(TwinId, It.IsAny<TestPlanKindRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanDraftSummary(TwinId, "project:library", empty.PlanName, null, 2, 0, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Kind = ScenarioTestKind.Technical }, (string?)null));
        _api.Setup(x => x.DraftAsync(TwinId, It.IsAny<CancellationToken>())).ReturnsAsync((TwinPlan() with { Revision = 2 }, (string?)null));
        var added = Case("n1", P.TechnicalCaseTitle("Uautorisert bruker nektes Admin-tilgang"), kind: ScenarioSourceKind.Manual, steps: []) with
            { Generated = Case("n1", "x").Generated with { Title = P.TechnicalCaseTitle("Uautorisert bruker nektes Admin-tilgang"), Steps = [], StepExpected = [] } };
        AddManualTestCaseRequest? add = null;
        _api.Setup(x => x.AddManualCaseAsync(TwinId, It.IsAny<AddManualTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, AddManualTestCaseRequest r, CancellationToken _) => add = r).ReturnsAsync((TwinPlan(added) with { Revision = 3 }, (string?)null));
        SaveTestPlanDraftRequest? toTwin = null;
        _api.Setup(x => x.SaveAsync(TwinId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => toTwin = r).ReturnsAsync((TwinPlan(added) with { Revision = 4 }, (string?)null));
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((manual with { Revision = 4 }, (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mtp-step-move-technical]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("den nye testplanen «M2LB – Admin – Teknisk funksjons- og tilgangstest» i Teknisk testing"));
        created!.PlanName.Should().Be("M2LB – Admin – Teknisk funksjons- og tilgangstest");
        created.AllowEmpty.Should().BeTrue();
        created.CreationRequestId.Should().Be($"twin-{PlanId:N}", "a second move from this plan returns the same twin, never a second one");
        _api.Verify(x => x.SetKindAsync(TwinId, new TestPlanKindRequest(1, ScenarioTestKind.Technical), It.IsAny<CancellationToken>()));
        add!.TestKind.Should().Be(ScenarioTestKind.Technical);
        var edits = toTwin!.Cases.Single(c => c.ScenarioId == "n1").Edits;
        edits.Steps.Should().Equal("Send en tillatt testforespørsel mot Admin-API-et uten Admin-autorisasjon.");
        edits.TestKind.Should().Be(ScenarioTestKind.Technical);
        edits.ExecutionMethod.Should().Be(TestExecutionMethod.ToolAssisted);
    }

    [Fact]
    public void Estimert_tid_is_5_minutes_and_up_in_steps_of_5()
    {
        P.EstimateStep("1").Should().Be(5);
        P.EstimateStep("12").Should().Be(10);
        P.EstimateStep("13").Should().Be(15);
        P.EstimateStep("0").Should().BeNull();
        P.EstimateStep("").Should().BeNull();
        Setup(Plan(Case("c1", "A")));
        var cut = Open();
        var input = cut.Find("[data-testid=mtp-estimate]");
        (input.GetAttribute("min"), input.GetAttribute("step")).Should().Be(("5", "5"));
        input.Change("7");
        cut.Find("[data-testid=mtp-estimate]").GetAttribute("value").Should().Be("5");
    }
}
