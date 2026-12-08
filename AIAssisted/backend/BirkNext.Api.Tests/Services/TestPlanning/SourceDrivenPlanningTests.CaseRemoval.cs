using BirkNext.Api.Data;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-08 (user: «not good idea to delete testcases that are imported … only delete on handwritten test cases and instead have Remove»): a save
/// that drops a case someone depends on (results, review, Azure DevOps, a protected plan, status «Fjernet»/«Erstattet») is refused; a pristine case
/// may go. A removed case keeps its results: Testgjennomføring lists it under «Fjernet etter kjøring», Testoversikt names it.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static SaveTestPlanDraftRequest Without(TestPlanDraft plan, string scenarioId) => new()
    {
        BaseRevision = plan.Revision, PlanName = plan.PlanName, Suites = plan.Suites,
        ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId).Where(id => id != scenarioId)],
    };

    private async Task<(Stack X, TestPlanDraft Plan, string Own, string Written)> RemovalPlanAsync(AppDbContext db, string key)
    {
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Barn registreres senere", Type = ScenarioCandidateType.BusinessE2E, Area = "Rapportering" };
        var ac2 = InSpec("a2", SkoleSpec, "US1", "f2") with { Title = "Rapporten sendes", Type = ScenarioCandidateType.BusinessE2E, Area = "Rapportering" };
        _discoveries.Store(Selected("d-" + key, DateTimeOffset.UtcNow, SkoleSpec, ac1, ac2));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-" + key, CandidateIds = ["a1", "a2"],
            PlanName = "Sprint " + key, CreationRequestId = key }, "anna", default);
        plan = await x.Plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, "Barn uten adresse", null, null, ScenarioKey: "a1"), "anna", default);
        var own = plan.Cases.First(c => c.Source.Kind != ScenarioSourceKind.Manual).Source.ScenarioId;
        var written = plan.Cases.Single(c => c.Source.Kind == ScenarioSourceKind.Manual).Source.ScenarioId;
        return (x, plan, own, written);
    }

    [Fact]
    public async Task A_pristine_case_may_leave_a_plan_but_a_run_reviewed_or_removed_case_is_kept()
    {
        await using var db = Context();
        var (x, plan, own, written) = await RemovalPlanAsync(db, "rm1");

        var occ = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.CaseIds.Contains(own));
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, "Feil", null, null, CaseId: own), "tester", default);
        (await x.Plans.CasesWithResultsAsync(plan.Id, default)).Should().Equal([own], "only the case with its own result");
        var run = () => x.Plans.SaveAsync(plan.Id, Without(plan, own), "anna", default);
        var refused = (await run.Should().ThrowAsync<TestPlanException>()).Which;
        (refused.Code, refused.Message).Should().Match<(string, string)>(r => r.Item1 == "case-not-removable" && r.Item2.Contains("er kjørt"));

        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, written, TestCaseReviewState.NeedsClarification, "Gjelder det også barn uten fødselsnummer? (PO)"), "anna", default);
        var reviewed = () => x.Plans.SaveAsync(plan.Id, Without(plan, written), "anna", default);
        (await reviewed.Should().ThrowAsync<TestPlanException>()).Which.Message.Should().Contain("gjennomgått");

        var untouched = plan.Cases.Single(c => c.Source.Kind != ScenarioSourceKind.Manual && c.Source.ScenarioId != own).Source.ScenarioId;
        plan = await x.Plans.SaveAsync(plan.Id, Without(plan, untouched), "anna", default);
        plan.Cases.Select(c => c.Source.ScenarioId).Should().NotContain(untouched, "a scenario nobody used may still be dropped");
    }

    [Fact]
    public async Task A_case_removed_after_its_run_keeps_its_result_in_execution_and_is_named_in_the_overview()
    {
        await using var db = Context();
        var (x, plan, own, _) = await RemovalPlanAsync(db, "rm2");
        var occ = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.CaseIds.Contains(own));
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, "Feil", null, null, CaseId: own), "tester", default);
        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, own, TestCaseReviewState.Excluded, "Dekket av en annen test"), "anna", default);

        var view = await x.Plans.ExecutionAsync(plan.Id, default);
        view.RemovedAfterRun.Should().ContainSingle(r => r.CaseId == own && r.Reason == "Dekket av en annen test" && r.Latest.Status == ScenarioExecutionStatus.Failed);
        view.Failed.Should().Be(0, "a removed case does not count");
        var removed = () => x.Plans.SaveAsync(plan.Id, Without(plan, own), "anna", default);
        (await removed.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("case-not-removable");

        (await x.Plans.OverviewAsync("import:m", default)).RemovedCases.Should().ContainSingle(r => r.CaseId == own && r.Reason == "Dekket av en annen test" && r.ScenarioIdentity != null);
    }
}
