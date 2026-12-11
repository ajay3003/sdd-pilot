using BirkNext.Api.Data;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (user: «create same type of Automated testplan tab as you did in AQR.. All testplans tagged automatisert og ytelse … shared engine …
/// Testplans should follow status from testplans page — like arkivert»; «We should have common rules engine»): Performance Test Review's
/// Automated testplans — the shared ToolTestPlans rule, the recorded result per case, archived plans flagged and deleted plans left out.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private async Task<(Stack X, TestPlanDraft Plan, string CaseId)> PerformancePlanAsync(AppDbContext db, string name, TestExecutionMethod method, string? tools = null)
    {
        var x = Services(db);
        var ac1 = InSpec("p1", SkoleSpec, "US1", "f1") with { Title = "Søk svarer raskt under last", Type = ScenarioCandidateType.BusinessE2E, Area = "Ytelse" };
        _discoveries.Store(Selected("d-" + name, DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-" + name, CandidateIds = ["p1"],
            PlanName = name, CreationRequestId = name }, "anna", default);
        var caseId = plan.Cases.Single().Source.ScenarioId;
        plan = await x.Plans.SaveAsync(plan.Id, Human(plan, (c, part) => part with { Edits = part.Edits with
        {
            TestKind = ScenarioTestKind.Technical, TestType = TestCaseType.Performance, ExecutionMethod = method,
            ExpectedResult = "300 søk per time; p95 under 2000 ms",
            TemplateValues = tools is null ? null : new() { ["tech.tools"] = tools },
        } }), "anna", default);
        return (x, plan, caseId);
    }

    [Fact]
    public void The_shared_rule_takes_automated_cases_of_the_tool_and_a_plan_tag_only_counts_for_its_own_tools()
    {
        TestCaseDraft Case(string id, TestCaseType type, TestExecutionMethod method, TestCaseReviewState review = TestCaseReviewState.Accepted) => new()
        {
            Source = new() { ScenarioId = id },
            Edits = new() { Title = id, TestType = type, ExecutionMethod = method },
            Review = review,
        };
        var plan = new TestPlanDraft
        {
            Id = Guid.NewGuid(), PlanName = "Ytelse",
            Cases = [Case("auto", TestCaseType.Performance, TestExecutionMethod.Automated), Case("manual", TestCaseType.Performance, TestExecutionMethod.Manual),
                     Case("excluded", TestCaseType.Performance, TestExecutionMethod.Automated, TestCaseReviewState.Excluded),
                     Case("functional", TestCaseType.Functional, TestExecutionMethod.Automated)],
        };
        ToolTestPlans.Cases(plan, CaseTools.Performance).Select(c => c.Source.ScenarioId).Should().Equal("auto");

        // Tagged Automatisert for API Quality Review only: the manual performance case stays manual.
        var apiTagged = plan with { Automation = new TestPlanAutomation(true, [CaseTools.ApiQualityReview]) };
        ToolTestPlans.Cases(apiTagged, CaseTools.Performance).Select(c => c.Source.ScenarioId).Should().Equal("auto");
        // Tagged Automatisert with Performance: every active performance case is k6's.
        var perfTagged = plan with { Automation = new TestPlanAutomation(true, [CaseTools.Performance]) };
        ToolTestPlans.Cases(perfTagged, CaseTools.Performance).Select(c => c.Source.ScenarioId).Should().Equal("auto", "manual");
        var view = ToolTestPlans.View(perfTagged, CaseTools.Performance, archived: true)!;
        (view.Archived, view.PlanAutomated, view.CaseCount).Should().Be((true, true, 3));

        ToolTestPlans.View(plan with { Cases = [Case("f", TestCaseType.Functional, TestExecutionMethod.Manual)] }, CaseTools.Performance, archived: false).Should().BeNull();
    }

    [Fact]
    public async Task Automated_performance_plans_show_the_recorded_result_follow_archive_and_leave_deleted_plans_out()
    {
        await using var db = Context();
        var (x, plan, caseId) = await PerformancePlanAsync(db, "Ytelse søk", TestExecutionMethod.Automated);
        await PerformancePlanAsync(db, "Ytelse manuell", TestExecutionMethod.Manual);

        var listed = await x.Plans.ToolTestPlansAsync("import:m", CaseTools.Performance, default);
        listed.Should().ContainSingle("only the automated performance case's plan").Which.PlanName.Should().Be("Ytelse søk");
        var c = listed.Single().Cases.Single();
        (c.CaseId, c.Type, c.Recorded).Should().Be((caseId, TestCaseType.Performance, (ScenarioExecutionEvent?)null));
        c.LoadText.Should().Contain("300 søk per time");

        var occ = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single();
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, "p95 2600 ms", null, null, caseId, "QA"), "anna", default);
        (await x.Plans.ToolTestPlansAsync("import:m", CaseTools.Performance, default)).Single().Cases.Single().Recorded!.Status.Should().Be(ScenarioExecutionStatus.Failed);

        var current = await x.Plans.DraftAsync(plan.Id, default);
        await x.Plans.ArchiveAsync(plan.Id, new TestPlanLifecycleRequest(current.Revision), "anna", default);
        (await x.Plans.ToolTestPlansAsync("import:m", CaseTools.Performance, default)).Single().Archived.Should().BeTrue("listed, shown disabled");

        current = await x.Plans.DraftAsync(plan.Id, default);
        await x.Plans.DeleteAsync(plan.Id, new DeleteTestPlanRequest(current.Revision, current.PlanName), "anna", default);
        (await x.Plans.ToolTestPlansAsync("import:m", CaseTools.Performance, default)).Should().BeEmpty();
        (await x.Plans.ToolTestPlansAsync("import:other", CaseTools.Performance, default)).Should().BeEmpty();
    }
}
