using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (user: «see nothing happens after analysing in automated ones»): POST api/frontend-quality/testplans/record — Frontend Quality
/// Review's verdicts of one run on the project's automated frontend cases: Bestått / Feilet by «Frontend Quality Review», once per case and run,
/// never Partly checked or Not run, never on an archived plan; a request without a project or a case is refused.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private async Task<(Stack X, TestPlanDraft Plan, string CaseId)> FrontendCasePlanAsync(AppDbContext db, string name)
    {
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Forsiden består automatisert WCAG 2.1 AA-revisjon", Type = ScenarioCandidateType.BusinessE2E, Area = "UU" };
        _discoveries.Store(Selected("d-" + name, DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-" + name, CandidateIds = ["a1"],
            PlanName = name, CreationRequestId = name }, "anna", default);
        var caseId = plan.Cases.Single().Source.ScenarioId;
        plan = await x.Plans.SaveAsync(plan.Id, Human(plan, (c, part) => part with { Edits = part.Edits with { TestKind = ScenarioTestKind.Technical,
            TemplateValues = new() { ["tech.tools"] = CaseTools.FrontendQualityReview } } }), "anna", default);
        return (x, plan, caseId);
    }

    private static FrontendQualityTestplansController FrontendController(Stack x) => new()
    {
        ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            { RequestServices = new ServiceCollection().AddSingleton(x.Plans).BuildServiceProvider() } },
    };

    private static List<ReviewCaseWrite> Writes(ActionResult<List<ReviewCaseWrite>> result) =>
        (List<ReviewCaseWrite>)((OkObjectResult)result.Result!).Value!;

    [Fact]
    public async Task The_record_endpoint_writes_passed_or_failed_once_per_run_and_never_a_case_it_could_not_judge()
    {
        await using var db = Context();
        var (x, plan, caseId) = await FrontendCasePlanAsync(db, "M2LB – UU endpoint");
        var controller = FrontendController(x);
        static FrontendQualityRecordRequest Request(string runId, string caseId, ReviewCaseVerdictKind kind, string summary) =>
            new("import:m", runId, "M2LB QA", [new(caseId, kind, summary, [new("https://m2lbqa.example/", "Accessibility", kind == ReviewCaseVerdictKind.Failed ? "High" : "Passed", summary)])]);

        // Partly checked: not recorded.
        var partly = Writes(await controller.Record(Request("qa:20261211T103000", caseId, ReviewCaseVerdictKind.PartlyChecked, "Security not run"), default));
        partly.Single().Should().Match<ReviewCaseWrite>(w => !w.Recorded && w.Verdict == ReviewCaseVerdictKind.PartlyChecked);
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Status.Should().Be(ScenarioExecutionStatus.NotRun);

        // Failed: Feilet by «Frontend Quality Review», with the environment, the run marker and the issue line.
        Writes(await controller.Record(Request("qa:20261211T103000", caseId, ReviewCaseVerdictKind.Failed, "Accessibility: 1 issue: Images without alt text"), default))
            .Single().Recorded.Should().BeTrue();
        var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Latest!;
        (latest.Status, latest.By, latest.Environment).Should().Be((ScenarioExecutionStatus.Failed, FrontendQualityCaseChecks.By, "M2LB QA"));
        latest.Evidence.Should().Contain(FrontendQualityCaseChecks.RunMarker + "qa:20261211T103000");
        latest.Evidence.Should().Contain(e => e.Contains("Images without alt text"));

        // The same run again records nothing more; a later run that passes is recorded.
        Writes(await controller.Record(Request("qa:20261211T103000", caseId, ReviewCaseVerdictKind.Failed, "again"), default))
            .Single().Should().Match<ReviewCaseWrite>(w => !w.Recorded && w.Note == "Already recorded from this run.");
        Writes(await controller.Record(Request("qa:20261211T120000", caseId, ReviewCaseVerdictKind.Passed, "No issue found: Accessibility."), default))
            .Single().Recorded.Should().BeTrue();
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Latest!.Status.Should().Be(ScenarioExecutionStatus.Passed);

        // A case the request does not name is untouched; another project writes nothing here.
        Writes(await controller.Record(Request("qa:20261211T130000", "not-a-case", ReviewCaseVerdictKind.Failed, "x"), default)).Should().BeEmpty();
        Writes(await controller.Record(Request("qa:20261211T130000", caseId, ReviewCaseVerdictKind.Failed, "x") with { ProjectKey = "import:other" }, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_record_endpoint_refuses_a_request_without_a_project_or_cases_and_never_writes_to_an_archived_plan()
    {
        await using var db = Context();
        var (x, plan, caseId) = await FrontendCasePlanAsync(db, "M2LB – UU arkiv");
        var controller = FrontendController(x);
        (await controller.Record(new FrontendQualityRecordRequest("", "r1", "QA", [new(caseId, ReviewCaseVerdictKind.Passed, "ok", [])]), default))
            .Result.Should().BeOfType<BadRequestObjectResult>();
        (await controller.Record(new FrontendQualityRecordRequest("import:m", "r1", "QA", []), default)).Result.Should().BeOfType<BadRequestObjectResult>();

        var current = await x.Plans.DraftAsync(plan.Id, default);
        await x.Plans.ArchiveAsync(plan.Id, new TestPlanLifecycleRequest(current.Revision), "anna", default);
        Writes(await controller.Record(new FrontendQualityRecordRequest("import:m", "r2", "QA", [new(caseId, ReviewCaseVerdictKind.Passed, "ok", [])]), default))
            .Should().BeEmpty("an archived plan is never written to");
    }
}
