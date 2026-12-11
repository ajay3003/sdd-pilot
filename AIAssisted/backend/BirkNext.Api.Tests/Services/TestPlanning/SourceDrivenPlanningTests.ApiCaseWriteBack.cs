using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (Kode 6/7 page → API Quality Review: «pass/fail written back per case»): «Kjør» on an API case in Automated testplans writes
/// Bestått / Feilet by «API Quality Review» on that case in its plan's current round — once per run, with «Kjør som» in the evidence; a run that
/// was not judged (refused, not assessed) and an archived plan get nothing.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static ApiCaseRunResult CaseRun(TestPlanDraft plan, ApiCaseOutcome outcome, string? runAs = "Saksbehandler B – uten gradert tilgang") =>
        new(Guid.NewGuid(), plan.Id.ToString(), plan.PlanName, plan.Cases.Single().Source.ScenarioId, "Saksbehandler B ser ikke kode 6-barn", "m2lb-qa", outcome,
            outcome == ApiCaseOutcome.Passed ? "Passed: HTTP 200 in 80 ms, every check held." : "Failed: HTTP 200, 1 of 2 checks did not hold.", 200,
            [new(ApiCaseAntiDisclosure.Label, outcome == ApiCaseOutcome.Passed, "detail")], null, null, DateTimeOffset.UtcNow) { FromCase = true, SignIn = "your signed-in proxy session", RunAs = runAs };

    private async Task<(Stack X, TestPlanDraft Plan)> ApiCasePlanAsync(BirkNext.Api.Data.AppDbContext db, string name)
    {
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Saksbehandler B ser ikke kode 6-barn", Type = ScenarioCandidateType.BusinessE2E, Area = "Kode 6/7" };
        _discoveries.Store(Selected("d-" + name, DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-" + name, CandidateIds = ["a1"],
            PlanName = name, CreationRequestId = name }, "anna", default);
        plan = await x.Plans.SaveAsync(plan.Id, Human(plan, (c, part) => part with { Edits = part.Edits with { TestKind = ScenarioTestKind.Technical,
            TemplateValues = new() { ["tech.tools"] = "API Quality Review", ["tech.run-as"] = "kode67-saksbehandlere/saksbehandler-b" } } }), "anna", default);
        return (x, plan);
    }

    [Fact]
    public async Task An_API_case_run_is_written_back_to_its_case_once_and_never_when_not_judged()
    {
        await using var db = Context();
        var (x, plan) = await ApiCasePlanAsync(db, "Kode 6/7 API");

        (await x.Plans.RecordApiCaseRunAsync(plan.Id, CaseRun(plan, ApiCaseOutcome.Refused), default)).Should().BeFalse("a refused run proves nothing");
        (await x.Plans.RecordApiCaseRunAsync(plan.Id, CaseRun(plan, ApiCaseOutcome.NotAssessed), default)).Should().BeFalse();

        var passed = CaseRun(plan, ApiCaseOutcome.Passed);
        (await x.Plans.RecordApiCaseRunAsync(plan.Id, passed, default)).Should().BeTrue();
        (await x.Plans.RecordApiCaseRunAsync(plan.Id, passed, default)).Should().BeFalse("once per run");
        var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Latest!;
        latest.Status.Should().Be(ScenarioExecutionStatus.Passed);
        latest.By.Should().Be(ApiTestPlans.By);
        latest.Evidence.Should().Contain(ApiTestPlans.CaseRunMarker + passed.Id).And.Contain("Kjør som: Saksbehandler B – uten gradert tilgang");

        (await x.Plans.RecordApiCaseRunAsync(plan.Id, CaseRun(plan, ApiCaseOutcome.Failed), default)).Should().BeTrue();
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Failed);
        (await x.Plans.RecordApiCaseRunAsync(Guid.NewGuid(), CaseRun(plan, ApiCaseOutcome.Passed), default)).Should().BeFalse("an unknown plan");
    }
}
