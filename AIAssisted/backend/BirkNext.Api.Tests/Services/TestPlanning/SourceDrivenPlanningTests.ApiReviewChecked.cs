using BirkNext.ApiReview;
using BirkNext.Api.Data;
using Microsoft.Extensions.DependencyInjection;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-10 (user: «Can you check if API quality review already runs these tests from US and updates status automatically»; «Testplans checked
/// by API review»; «When a testplan is deleted or archived … what happens in AQR»): a stored review run records Bestått / Feilet on the cases that
/// name its checks (once per run, by «API Quality Review», in the current round); partly checked is not recorded; archived plans are listed
/// flagged and never written to; deleted plans are not listed.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static ApiReviewReport ReviewReport(string env, params (string Service, ApiReviewTargetType Type, string CheckId, ApiReviewCheckResult Result)[] rows) => new()
    {
        Environment = new ApiReviewEnvironmentSnapshot { EnvironmentId = "qa", Name = env, EnvironmentType = "QA" },
        GeneratedAt = DateTimeOffset.UtcNow,
        Targets = [.. rows.GroupBy(r => (r.Service, r.Type)).Select(g => new ApiReviewTargetResult
        {
            Target = new ApiReviewTarget { ServiceName = g.Key.Service, ApiType = g.Key.Type, Host = "qa.example" },
            Status = ApiReviewTargetStatus.Completed,
            Checks = [.. g.Select(r => new ApiReviewCheck { CheckId = r.CheckId, Title = r.CheckId, Result = r.Result, Detail = $"{r.CheckId} {r.Result}" })],
        })],
    };

    private async Task<(Stack X, TestPlanDraft Plan, string CaseId, string OccKey)> ReviewCheckedPlanAsync(AppDbContext db, string name, string checks)
    {
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Introspeksjon avvises", Type = ScenarioCandidateType.BusinessE2E, Area = "Sikkerhet" };
        _discoveries.Store(Selected("d-" + name, DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-" + name, CandidateIds = ["a1"],
            PlanName = name, CreationRequestId = name }, "anna", default);
        var caseId = plan.Cases.Single().Source.ScenarioId;
        plan = await x.Plans.SaveAsync(plan.Id, Human(plan, (c, part) => part with { Edits = part.Edits with { TestKind = ScenarioTestKind.Technical,
            TemplateValues = new() { ["tech.tools"] = "API Quality Review", ["tech." + ApiReviewCaseChecks.Key] = checks } } }), "anna", default);
        var occ = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single();
        return (x, plan, caseId, occ.Key);
    }

    [Fact]
    public async Task A_stored_review_run_records_passed_or_failed_once_per_run_and_never_a_partly_checked_case()
    {
        await using var db = Context();
        var (x, plan, caseId, _) = await ReviewCheckedPlanAsync(db, "US 52854", "Introspection policy; Nitro");

        // Partly checked: Skole was not signed in (NotTested) → nothing recorded.
        var partly = ReviewReport("QA", ("Person", ApiReviewTargetType.GraphQl, "gql-introspection", ApiReviewCheckResult.Pass), ("Person", ApiReviewTargetType.GraphQl, "gql-nitro", ApiReviewCheckResult.Pass),
            ("Skole", ApiReviewTargetType.GraphQl, "gql-introspection", ApiReviewCheckResult.NotTested), ("Skole", ApiReviewTargetType.GraphQl, "gql-nitro", ApiReviewCheckResult.Pass),
            ("Autorisasjon REST", ApiReviewTargetType.Rest, "auth-enforcement", ApiReviewCheckResult.Pass));
        var writes = await x.Plans.RecordApiReviewRunAsync(Guid.NewGuid(), "import:m", partly, default);
        writes.Single().Should().Match<ApiReviewCaseWrite>(w => w.Verdict == ApiReviewCaseVerdictKind.PartlyChecked && !w.Recorded);
        writes.Single().Note.Should().Contain("not tested on Skole");
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Status.Should().Be(ScenarioExecutionStatus.NotRun);

        // Every GraphQL API passed: Bestått by «API Quality Review», with the environment and the run.
        var run = Guid.NewGuid();
        var passed = ReviewReport("QA", ("Person", ApiReviewTargetType.GraphQl, "gql-introspection", ApiReviewCheckResult.Pass), ("Person", ApiReviewTargetType.GraphQl, "gql-nitro", ApiReviewCheckResult.Pass),
            ("Skole", ApiReviewTargetType.GraphQl, "gql-introspection", ApiReviewCheckResult.Pass), ("Skole", ApiReviewTargetType.GraphQl, "gql-nitro", ApiReviewCheckResult.Pass));
        (await x.Plans.RecordApiReviewRunAsync(run, "import:m", passed, default)).Single().Recorded.Should().BeTrue();
        var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Latest!;
        (latest.Status, latest.By, latest.Environment).Should().Be((ScenarioExecutionStatus.Passed, "API Quality Review", "QA"));
        latest.Evidence.Should().Contain([ApiReviewCaseChecks.RunMarker + run, $"/api-quality-review?run={run}"]);
        latest.Comment.Should().Contain("held on 2 APIs (Person, Skole)");

        // The same run stored again records nothing more.
        (await x.Plans.RecordApiReviewRunAsync(run, "import:m", passed, default)).Single().Should().Match<ApiReviewCaseWrite>(w => !w.Recorded && w.Note == "Already recorded from this run.");
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().History.Should().ContainSingle();

        // A later run where Nitro answers on Skole: Feilet.
        var failed = ReviewReport("QA", ("Person", ApiReviewTargetType.GraphQl, "gql-introspection", ApiReviewCheckResult.Pass), ("Skole", ApiReviewTargetType.GraphQl, "gql-nitro", ApiReviewCheckResult.Fail));
        (await x.Plans.RecordApiReviewRunAsync(Guid.NewGuid(), "import:m", failed, default)).Single().Recorded.Should().BeTrue();
        var view = await x.Plans.ExecutionAsync(plan.Id, default);
        view.Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Failed);
        view.Occurrences.Single().Cases.Single().Latest!.Comment.Should().Contain("Nitro on Skole");

        // The API review view shows the recorded result and what the latest run showed.
        var plans = await x.Plans.ApiReviewCheckedPlansAsync("import:m", partly, default);
        var c = plans.Single().Cases.Single();
        (c.CaseId, c.Recorded!.Status, c.LastRun!.Kind).Should().Be((caseId, ScenarioExecutionStatus.Failed, ApiReviewCaseVerdictKind.PartlyChecked));
        c.Checks.Should().Equal("Introspection policy", "Nitro");
        // Another project's run writes nothing here.
        (await x.Plans.RecordApiReviewRunAsync(Guid.NewGuid(), "import:other", passed, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Archived_plans_are_listed_flagged_never_written_to_and_deleted_plans_are_not_listed()
    {
        await using var db = Context();
        var (x, plan, _, _) = await ReviewCheckedPlanAsync(db, "US 52854 arkiv", "Schema download");
        (await x.Plans.ApiTestPlansAsync("import:m", default)).Single().Archived.Should().BeFalse();
        (await x.Plans.PlanLifecycleAsync(plan.Id, default)).Should().Be(TestPlanLifecycle.Active);

        var current = await x.Plans.DraftAsync(plan.Id, default);
        await x.Plans.ArchiveAsync(plan.Id, new TestPlanLifecycleRequest(current.Revision), "anna", default);
        (await x.Plans.ApiTestPlansAsync("import:m", default)).Single().Archived.Should().BeTrue("listed, shown disabled");
        (await x.Plans.ApiReviewCheckedPlansAsync("import:m", null, default)).Single().Archived.Should().BeTrue();
        (await x.Plans.PlanLifecycleAsync(plan.Id, default)).Should().Be(TestPlanLifecycle.Archived);
        var passed = ReviewReport("QA", ("Person", ApiReviewTargetType.GraphQl, "gql-sdl", ApiReviewCheckResult.Pass));
        (await x.Plans.RecordApiReviewRunAsync(Guid.NewGuid(), "import:m", passed, default)).Should().BeEmpty("an archived plan is never written to");

        current = await x.Plans.DraftAsync(plan.Id, default);
        await x.Plans.DeleteAsync(plan.Id, new DeleteTestPlanRequest(current.Revision, current.PlanName), "anna", default);
        (await x.Plans.ApiTestPlansAsync("import:m", default)).Should().BeEmpty();
        (await x.Plans.ApiReviewCheckedPlansAsync("import:m", null, default)).Should().BeEmpty();
        (await x.Plans.PlanLifecycleAsync(plan.Id, default)).Should().Be(TestPlanLifecycle.Deleted);
    }

    [Fact]
    public async Task Storing_a_review_run_through_the_endpoint_records_the_results_and_a_run_on_an_archived_plan_is_refused()
    {
        await using var db = Context();
        var (x, plan, _, _) = await ReviewCheckedPlanAsync(db, "US 52854 endpoint", "Introspection policy");
        var services = new ServiceCollection().AddSingleton(x.Plans).BuildServiceProvider();
        var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = services };
        var history = new BirkNext.Api.Controllers.TechnicalHistoryController(new BirkNext.Api.Services.TechnicalHistory.TechnicalHistoryService(db))
            { ControllerContext = new() { HttpContext = http } };

        var report = ReviewReport("QA", ("Person", ApiReviewTargetType.GraphQl, "gql-introspection", ApiReviewCheckResult.Pass));
        var stored = await history.StoreRun(new BirkNext.TechnicalHistory.StoreApiReviewRunRequest("import:m", "qa", report), default);
        var run = (BirkNext.TechnicalHistory.StoredApiReviewRun)((Microsoft.AspNetCore.Mvc.OkObjectResult)stored.Result!).Value!;
        var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Latest!;
        (latest.Status, latest.By).Should().Be((ScenarioExecutionStatus.Passed, ApiReviewCaseChecks.By));
        latest.Evidence.Should().Contain(ApiReviewCaseChecks.RunMarker + run.Id);

        var view = (ApiReviewCheckedView)((Microsoft.AspNetCore.Mvc.OkObjectResult)(await history.ApiReviewChecked("qa", "import:m", default)).Result!).Value!;
        (view.RunId, view.Environment).Should().Be((run.Id, "QA"));
        view.Plans.Single().Cases.Single().LastRun!.Kind.Should().Be(ApiReviewCaseVerdictKind.Passed);

        // Run on a case of a plan archived meanwhile (another tab): refused with the reason, nothing sent.
        var current = await x.Plans.DraftAsync(plan.Id, default);
        await x.Plans.ArchiveAsync(plan.Id, new TestPlanLifecycleRequest(current.Revision), "anna", default);
        var proxy = new BirkNext.Api.Controllers.LocalHttpsProxyController(new Moq.Mock<BirkNext.Api.Services.LocalHttpsProxy.ILocalHttpsProxyService>().Object,
            new Moq.Mock<BirkNext.Api.Services.LocalHttpsProxy.IAuthenticatedApiExecutionService>().Object) { ControllerContext = new() { HttpContext = http } };
        var refused = await proxy.RunApiCaseDirect(null!, new ApiCaseDirectRunRequest { ProfileId = "qa", TargetUrl = "https://qa.example", PlanId = plan.Id.ToString() }, default);
        var conflict = refused.Should().BeOfType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>().Subject;
        System.Text.Json.JsonSerializer.Serialize(conflict.Value).Should().Contain("archived in Testplaner");
    }
}
