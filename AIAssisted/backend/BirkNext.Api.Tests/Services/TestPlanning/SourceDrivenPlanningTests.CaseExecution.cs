using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-07 (user: «we run testcases and mark them tested», «See testcases»): each case of a scenario gets its own result; the scenario's result is
/// rolled up from its cases (any Feilet wins, then Blokkert, Bestått only when every case passed), in Testgjennomføring and in the plan counts; a
/// case's write is checked against that case's latest result only; the view carries what the tester reads (title, steps, expected results).
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    [Fact]
    public async Task Each_case_has_its_own_result_and_the_scenario_is_rolled_up_from_them()
    {
        await using var db = Context();
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Barn registreres senere", Type = ScenarioCandidateType.BusinessE2E, Area = "Rapportering" };
        _discoveries.Store(Selected("d-cases", DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-cases", CandidateIds = ["a1"],
            PlanName = "Sprint 14", CreationRequestId = "s14" }, "anna", default);
        plan = await x.Plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, "Nytt testtilfelle: barn uten adresse", null, null, ScenarioKey: "a1"), "anna", default);
        var own = plan.Cases.Single(c => c.Source.Kind != ScenarioSourceKind.Manual).Source.ScenarioId;
        var written = plan.Cases.Single(c => c.Source.Kind == ScenarioSourceKind.Manual).Source.ScenarioId;

        var view = await x.Plans.ExecutionAsync(plan.Id, default);
        var occ = view.Occurrences.Single();
        occ.Title.Should().Be("Barn registreres senere", "the scenario's own title, never a hand-written case's");
        occ.Cases.Select(c => c.CaseId).Should().BeEquivalentTo([own, written]);
        occ.Cases.Single(c => c.CaseId == written).Title.Should().Be("Nytt testtilfelle: barn uten adresse");

        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Passed, null, null, null, CaseId: own), "tester", default);
        view = await x.Plans.ExecutionAsync(plan.Id, default);
        view.Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.NotRun, "one of two cases is not run yet");
        view.Occurrences.Single().Cases.Single(c => c.CaseId == own).Status.Should().Be(ScenarioExecutionStatus.Passed);

        // Another case's result is no conflict: the hand-written case had none.
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, "Adressefeltet mangler", "BUG-3", null, CaseId: written), "tester", default);
        view = await x.Plans.ExecutionAsync(plan.Id, default);
        view.Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Failed);

        // A re-run of the passed case does not hide the failure.
        var ownLatest = view.Occurrences.Single().Cases.Single(c => c.CaseId == own).Latest!.Id;
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Passed, null, null, ownLatest, CaseId: own), "tester", default);
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Failed);
        var stale = () => x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Blocked, "x", null, ownLatest, CaseId: own), "other", default);
        (await stale.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("stale-result");

        // The fix passes: the scenario passes and the plan's counts say so.
        var writtenLatest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single(c => c.CaseId == written).Latest!.Id;
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Passed, null, null, writtenLatest, CaseId: written), "tester", default);
        view = await x.Plans.ExecutionAsync(plan.Id, default);
        (view.Passed, view.Failed, view.NotRun).Should().Be((1, 0, 0));
        var overview = await x.Plans.OverviewAsync("import:m", default);
        overview.Plans.Single(p => p.Id == plan.Id).Execution.Should().Be(new PlanExecutionCounts(1, 0, 1, 0, 0) { Cases = 2, CasesRun = 2 }, "both cases have a result, so the run is finished");
    }

    [Fact]
    public async Task A_new_test_round_starts_every_case_not_run_and_keeps_the_earlier_rounds_results()
    {
        await using var db = Context();
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Barn registreres senere", Type = ScenarioCandidateType.BusinessE2E, Area = "Rapportering" };
        _discoveries.Store(Selected("d-rounds", DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-rounds", CandidateIds = ["a1"],
            PlanName = "Sprint 15", CreationRequestId = "s15" }, "anna", default);
        var occ = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single();
        var caseId = occ.CaseIds.Single();

        var empty = () => x.Plans.StartRoundAsync(plan.Id, new StartTestRoundRequest(1), "anna", default);
        (await empty.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("round-empty", "an empty round is never left behind");

        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, "Feil", null, null, CaseId: caseId), "tester", default);
        var view = await x.Plans.StartRoundAsync(plan.Id, new StartTestRoundRequest(1, "Regresjon etter fiks"), "anna", default);
        (view.Round, view.CurrentRound).Should().Be((2, 2));
        view.Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.NotRun, "a new round starts every case «Ikke kjørt»");
        view.Occurrences.Single().History.Should().BeEmpty();
        view.Rounds.Select(r => (r.Number, r.Name, r.Failed, r.NotRun)).Should().Equal((1, "Testrunde 1", 1, 0), (2, "Regresjon etter fiks", 0, 1));
        var stale = () => x.Plans.StartRoundAsync(plan.Id, new StartTestRoundRequest(1), "other", default);
        (await stale.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("stale-round");

        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Passed, null, null, null, CaseId: caseId), "tester", default);
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Passed, "round 1's failure is not this round's");
        var first = await x.Plans.ExecutionAsync(plan.Id, 1, default);
        first.Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Failed, "round 1 keeps its result");
        first.EarlierRound.Should().BeTrue();
        (await x.Plans.OverviewAsync("import:m", default)).Plans.Single(p => p.Id == plan.Id).Execution.Should().Be(new PlanExecutionCounts(1, 0, 1, 0, 0) { Cases = 1, CasesRun = 1 }, "the plan's counts are the current round's");
    }
}
