using System.Text.Json;
using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// V4 round 9 (2026-11-29) — SERVER-SIDE execution validation (round 8's P1: the block existed only in the browser). Through the API controllers
/// (what any client reaches — the BirkNext browser, another client or a direct call) on a fresh migrated PostgreSQL database: a run cannot be
/// started, saved or completed and a scenario result cannot be recorded for a plan of a source version the named environment's SERVER-SIDE
/// binding does not run — and a refusal creates or changes nothing. The binding's application is derived on the server from the import's own
/// Source Analysis snapshot. Runs started before environments were validated may still be completed (existing history is kept).
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private const string AppE = "repo:v4-r9-exec";
    private const string Dev = "dev", Qa = "qa";

    /// <summary>An import as Project Import records it: the snapshot carries the import's provenance (how the server finds an import's snapshot).</summary>
    private async Task<Guid> ImportWithProvenanceAsync(string importId, string repository, char content, DateTimeOffset at, params (string Path, string Text)[] documents)
    {
        var id = Guid.NewGuid();
        await using var db = Context();
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord
        {
            Id = id, EnvironmentId = "", IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = at,
            EvidenceJson = JsonSerializer.Serialize(new IqrSourceSnapshot
            {
                Id = id, Archive = new SourceArchive($"{importId}.zip", new string('e', 63) + content, 10, $"{importId}.zip"), AnalyzedAt = at,
                Repository = new SourceRepositoryIdentity(repository, repository, "Test"),
                Projects = [new SourceProject("App.Api", "App/src/App.Api", false, "Api", SourceConfidence.Confirmed)],
                ProjectImport = new ProjectImportProvenance { ImportId = importId, ArchiveFileName = $"{importId}.zip", ArchiveSha256 = new string('e', 63) + content, ImportedAt = at },
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync();
        await new SpecificationCatalogService(db).CaptureAsync(importId, $"{importId}-sha", id, documents.Select(d => new SpecificationCatalogService.Document(d.Path, d.Text)), default);
        return id;
    }

    /// <summary>A controller as the API runs it: with an HTTP context (an anonymous caller — what a direct API call without a session looks like).</summary>
    private static T Http<T>(T controller) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() };
        return controller;
    }

    private static IConfiguration ExecutionOn() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [ManualExecutionSettings.Key] = "true" }).Build();

    private static (int Status, string? Code) Refusal(ActionResult result)
    {
        var o = result.Should().BeAssignableTo<ObjectResult>().Subject;
        var code = JsonSerializer.SerializeToElement(o.Value).GetProperty("code").GetString();
        return (o.StatusCode ?? 0, code);
    }

    /// <summary>V1 and V2 of one application, each discovered; a plan on V1 with one case.</summary>
    private async Task<(TestPlanDraft Plan, string V1, string V2)> TwoVersionsWithAPlanAsync()
    {
        var day = DateTimeOffset.UtcNow.AddDays(-3);
        var s1 = await ImportWithProvenanceAsync("exec-v1", AppE, '1', day, (SpecPath, Spec(A, B)));
        await ImportWithProvenanceAsync("exec-v2", AppE, '2', day.AddDays(1), (SpecPath, Spec(A, B)));
        await using var db = Context();
        var x = Services(db);
        var d1 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:exec-v1", ProjectName = "E", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
        var a = About(d1, "valid attendance");
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = "import:exec-v1", ProjectName = "E", DiscoveryId = d1.DiscoveryId, CandidateIds = [a.CandidateId], PlanName = "Exec plan",
        }, "lead", default);
        return (plan, "exec-v1", "exec-v2");
    }

    [Fact]
    public async Task V4_R9_a_binding_derives_its_application_on_the_server_and_an_import_without_source_is_refused()
    {
        var (_, v1, _) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var x = Services(db);
        var bindings = Http(new TestEnvironmentBindingsController(new TestEnvironmentBindingService(db, x.Baselines)));

        var bound = (await bindings.Bind(Dev, new BindTestEnvironmentRequest("Dev", v1), default)).Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<TestEnvironmentBinding>().Subject;
        bound.ImportId.Should().Be(v1);
        bound.ApplicationKey.Should().NotBeNullOrWhiteSpace("derived from the import's own snapshot — the request names no application");
        (await bindings.Get(Dev, default)).Should().BeOfType<OkObjectResult>();

        Refusal(await bindings.Bind(Qa, new BindTestEnvironmentRequest("QA", "no-such-import"), default)).Should().Be((400, "import-without-source"));
        (await bindings.Get(Qa, default)).Should().BeOfType<NoContentResult>("a refused binding stores nothing (not bound = 204, a normal state)");
    }

    [Fact]
    public async Task V4_R9_starting_a_run_is_refused_without_a_compatible_environment_and_creates_nothing()
    {
        var (plan, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        var runs = Http(new ManualTestRunsController(new ManualTestRunService(db, x.Plans), ExecutionOn()));
        var caseId = plan.Cases[0].Source.ScenarioId;
        StartManualRunRequest Start(string? env) => new("import:exec-v1", plan.Id, caseId, "Dev", env);
        async Task<int> Runs() => await db.ManualTestRuns.AsNoTracking().CountAsync(r => r.DraftId == plan.Id);

        Refusal(await runs.Start(Start(null), environments, x.Plans, default)).Should().Be((409, "execution-environment-required"), "a direct call naming no environment");
        Refusal(await runs.Start(Start(Dev), environments, x.Plans, default)).Should().Be((409, "execution-environment-not-bound"));
        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2), "admin", default);
        Refusal(await runs.Start(Start(Dev), environments, x.Plans, default)).Should().Be((409, "execution-environment-version-mismatch"), "Dev runs V2, the plan is V1");
        (await Runs()).Should().Be(0, "no refused request created a run");

        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "admin", default);
        var configured = await environments.GetAsync(Dev, default); // as stored (database time precision)
        var run = (await runs.Start(Start(Dev), environments, x.Plans, default)).Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<ManualTestRun>().Subject;
        (run.ExecutionEnvironmentId, run.ExecutionImportId).Should().Be((Dev, v1), "the run records the environment and version it was checked against");
        (await Runs()).Should().Be(1);
        (await environments.GetAsync(Dev, default)).Should().Be(configured, "starting a run never creates, changes or overwrites the binding");
    }

    [Fact]
    public async Task V4_R9_results_of_a_run_are_refused_once_its_environment_runs_another_version_and_the_run_stays_unchanged()
    {
        var (plan, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        var service = new ManualTestRunService(db, x.Plans);
        var runs = Http(new ManualTestRunsController(service, ExecutionOn()));
        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "admin", default);
        var run = (ManualTestRun)((OkObjectResult)await runs.Start(new("import:exec-v1", plan.Id, plan.Cases[0].Source.ScenarioId, "Dev", Dev), environments, x.Plans, default)).Value!;
        var save = new SaveManualRunRequest { BaseRevision = run.Revision, Steps = [.. run.Steps.Select(s => new ManualStepInput(s.Number, ManualStepOutcome.Pass, null))] };

        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2), "admin", default); // Dev now runs V2
        Refusal(await runs.Save(run.Id, "import:exec-v1", save, environments, x.Plans, default)).Should().Be((409, "execution-environment-version-mismatch"));
        Refusal(await runs.Complete(run.Id, "import:exec-v1", new CompleteManualRunRequest(run.Revision), environments, x.Plans, default)).Should().Be((409, "execution-environment-version-mismatch"));
        var unchanged = await service.GetAsync("import:exec-v1", run.Id, default);
        (unchanged.Revision, unchanged.State, unchanged.Steps.All(s => s.Outcome is null)).Should().Be((run.Revision, ManualRunState.InProgress, true), "a refusal changes nothing");

        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "admin", default); // back on V1
        (await runs.Save(run.Id, "import:exec-v1", save, environments, x.Plans, default)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task V4_R9_a_run_started_before_environments_were_validated_can_still_be_completed()
    {
        var (plan, _, _) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        var service = new ManualTestRunService(db, x.Plans);
        // As recorded before round 9: no environment on the run (the service's own start, without the controller's check).
        var legacy = await service.StartAsync(new StartManualRunRequest("import:exec-v1", plan.Id, plan.Cases[0].Source.ScenarioId, "gammel"), "tester", default);
        legacy.ExecutionEnvironmentId.Should().BeNull("fixture premise: a run from before environments were validated");
        var runs = Http(new ManualTestRunsController(service, ExecutionOn()));
        var save = new SaveManualRunRequest { BaseRevision = legacy.Revision, Steps = [.. legacy.Steps.Select(s => new ManualStepInput(s.Number, ManualStepOutcome.Pass, null))] };
        var saved = (ManualTestRun)((OkObjectResult)await runs.Save(legacy.Id, "import:exec-v1", save, environments, x.Plans, default)).Value!;
        (await runs.Complete(legacy.Id, "import:exec-v1", new CompleteManualRunRequest(saved.Revision), environments, x.Plans, default)).Should().BeOfType<OkObjectResult>(
            "existing history is preserved: a run in progress before the change can be finished");
    }

    /// <summary>2026-12-09 (CoreTesterJourney): a documents-only version cannot be bound, so it must not need a binding — results are accepted;
    /// a version with source code still needs its binding.</summary>
    [Fact]
    public async Task A_documents_only_version_needs_no_binding_while_a_version_with_source_still_does()
    {
        var (plan, _, _) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        (await environments.EnsureCompatibleAsync("unknown-env", plan with { ProjectKey = "import:documents-only" }, default)).Should().BeNull("nothing to bind to");
        (await environments.EnsureCompatibleAsync(null, plan with { ProjectKey = "import:documents-only" }, default)).Should().BeNull();
        var refused = async () => await environments.EnsureCompatibleAsync("unknown-env", plan, default);
        (await refused.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("execution-environment-not-bound");
    }

    [Fact]
    public async Task V4_R9_recording_a_scenario_result_is_refused_without_a_compatible_environment_and_records_nothing()
    {
        var (plan, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        var controller = Http(new TestPlanSuggestionsController(x.Plans, null!));
        var occurrence = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.First();
        RecordScenarioResultRequest Result(string? env) => new(occurrence.Key, ScenarioExecutionStatus.Passed, "ok", null, null, EnvironmentId: env);
        async Task<int> Results() => await db.ManualTestRuns.AsNoTracking().CountAsync(r => r.DraftId == plan.Id && r.CaseId.StartsWith(ManualTestRunService.ScenarioResultPrefix));

        Refusal(await controller.RecordResult(plan.Id, Result(null), environments, default)).Should().Be((409, "execution-environment-required"));
        await environments.BindAsync(Qa, new BindTestEnvironmentRequest("QA", v2), "admin", default);
        Refusal(await controller.RecordResult(plan.Id, Result(Qa), environments, default)).Should().Be((409, "execution-environment-version-mismatch"));
        Refusal(await controller.RecordResult(plan.Id, Result("unknown-env"), environments, default)).Should().Be((409, "execution-environment-not-bound"));
        (await Results()).Should().Be(0, "no refused request recorded a result");
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.First().Latest.Should().BeNull("the plan's execution view is unchanged");

        await environments.BindAsync(Qa, new BindTestEnvironmentRequest("QA", v1), "admin", default);
        var configured = await environments.GetAsync(Qa, default); // as stored (database time precision)
        (await controller.RecordResult(plan.Id, Result(Qa), environments, default)).Should().BeOfType<OkObjectResult>();
        (await Results()).Should().Be(1);
        (await environments.GetAsync(Qa, default)).Should().Be(configured, "recording a result never changes the binding");
    }

    [Fact]
    public void V4_R9_a_plan_without_an_imported_source_version_has_no_version_to_be_incompatible_with()
    {
        TestEnvironmentBindingService.ImportOf("import:import-abc").Should().Be("import-abc");
        TestEnvironmentBindingService.ImportOf("library").Should().BeNull("a Sample Project or the manual workspace");
        TestEnvironmentBindingService.ImportOf("import:").Should().BeNull();
    }

    [Fact]
    public async Task V4_R9_a_binding_changed_by_someone_else_meanwhile_is_refused_never_silently_overwritten()
    {
        var (_, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var environments = new TestEnvironmentBindingService(db, Services(db).Baselines);
        var first = await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1, ExpectedRevision: 0), "anne", default);
        first.Revision.Should().Be(1);

        // Ola saw no binding (revision 0) and binds V2: Anne's binding is not overwritten.
        var refused = await FluentActions.Awaiting(() => environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2, ExpectedRevision: 0), "ola", default))
            .Should().ThrowAsync<TestPlanException>();
        (refused.Which.Status, refused.Which.Code).Should().Be((409, "environment-binding-changed"));
        refused.Which.Message.Should().Contain("anne").And.Contain("Last siden på nytt");
        (await environments.GetAsync(Dev, default))!.ImportId.Should().Be(v1);

        // With the revision he saw after reloading, the change is accepted.
        (await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2, ExpectedRevision: 1), "ola", default)).ImportId.Should().Be(v2);
    }

    [Fact]
    public async Task V4_R9_a_binding_change_waits_until_a_result_being_written_has_committed()
    {
        // The check and the write run in one transaction that holds the binding row (FOR SHARE): a binding change from another connection waits,
        // so a result is never recorded against a binding that changed between the check and the write.
        var (plan, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using (var setup = Context())
            await new TestEnvironmentBindingService(setup, Services(setup).Baselines).BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "admin", default);

        await using var writing = Context();
        var writer = new TestEnvironmentBindingService(writing, Services(writing).Baselines);
        var inside = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var write = writer.ExecuteCheckedAsync(Dev, plan, async binding => { binding!.ImportId.Should().Be(v1); inside.SetResult(); await release.Task; return binding.ImportId; }, default);
        await inside.Task;

        await using var other = Context();
        var rebind = new TestEnvironmentBindingService(other, Services(other).Baselines).BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2), "ola", default);
        var finished = await Task.WhenAny(rebind, Task.Delay(TimeSpan.FromSeconds(3)));
        finished.Should().NotBeSameAs(rebind, "the binding change waits while the result is being written");

        release.SetResult();
        (await write).Should().Be(v1, "the result was recorded against the binding it was checked against");
        (await rebind).ImportId.Should().Be(v2, "then the change goes through");
    }

    [Fact]
    public async Task V4_R9_refusals_tell_a_manual_tester_what_to_do_in_Norwegian()
    {
        var (plan, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var environments = new TestEnvironmentBindingService(db, Services(db).Baselines);
        async Task<string> MessageOf(string? env) =>
            (await FluentActions.Awaiting(() => environments.EnsureCompatibleAsync(env, plan, default)).Should().ThrowAsync<TestPlanException>()).Which.Message;

        (await MessageOf(null)).Should().Contain("Velg testmiljøet").And.Contain("Systeminnstillinger → Testmiljøer");
        (await MessageOf("989b616d20114b538c486d47380a103b")).Should().Contain("ikke knyttet").And.Contain("Knytt testmiljøet til denne versjonen")
            .And.NotContain("989b616d", "an internal environment id is never the message a tester reads (round 10, seen in TECH_B13)");
        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2), "admin", default);
        var mismatch = await MessageOf(Dev);
        mismatch.Should().Contain("exec-v2.zip").And.Contain("exec-v1.zip", "both versions named as the tester recognizes them")
            .And.Contain("Vis testmiljøets versjon i Prosjektimport").And.Contain("knytt testmiljøet til den");
        mismatch.Should().NotContain(" kjører ", "BirkNext does not verify what is installed: the binding is what a person stated");
        await environments.UnbindAsync(Dev, default);
        (await MessageOf(Dev)).Should().Contain("ikke knyttet", "a deleted binding is reported like a missing one");
    }

    /// <summary>A clock the test moves (who changed a binding and WHEN is part of the audit).</summary>
    private sealed class SettableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    // ── Round 10: the remaining cases of the environment-binding regression matrix (ENV-01…ENV-18; the others are covered above) ──

    /// <summary>A started run of the V1 plan in Dev (bound to V1).</summary>
    private async Task<(ManualTestRun Run, ManualTestRunsController Runs, ManualTestRunService Service, TestEnvironmentBindingService Environments, Stack X)> StartedRunAsync(AppDbContext db, TestPlanDraft plan, string v1)
    {
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        var service = new ManualTestRunService(db, x.Plans);
        var runs = Http(new ManualTestRunsController(service, ExecutionOn()));
        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "admin", default);
        var run = (ManualTestRun)((OkObjectResult)await runs.Start(new("import:exec-v1", plan.Id, plan.Cases[0].Source.ScenarioId, "Dev", Dev), environments, x.Plans, default)).Value!;
        return (run, runs, service, environments, x);
    }

    [Fact]
    public async Task ENV_06_completing_after_the_binding_was_deleted_is_refused_and_changes_nothing()
    {
        var (plan, v1, _) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var (run, runs, service, environments, x) = await StartedRunAsync(db, plan, v1);
        (await environments.UnbindAsync(Dev, default)).Should().BeTrue();
        Refusal(await runs.Complete(run.Id, "import:exec-v1", new CompleteManualRunRequest(run.Revision), environments, x.Plans, default))
            .Should().Be((409, "execution-environment-not-bound"));
        (await service.GetAsync("import:exec-v1", run.Id, default)).State.Should().Be(ManualRunState.InProgress, "the refused completion changed nothing");
    }

    [Fact]
    public async Task ENV_16_abandoning_a_run_whose_environment_now_runs_another_version_is_allowed_and_records_no_result()
    {
        var (plan, v1, v2) = await TwoVersionsWithAPlanAsync();
        await using var db = Context();
        var (run, runs, service, environments, _) = await StartedRunAsync(db, plan, v1);
        await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2), "admin", default);
        (await runs.Abandon(run.Id, "import:exec-v1", new AbandonManualRunRequest(run.Revision, "Testmiljøet fikk ny versjon"), default)).Should().BeOfType<OkObjectResult>();
        var abandoned = await service.GetAsync("import:exec-v1", run.Id, default);
        abandoned.State.Should().Be(ManualRunState.Abandoned);
        abandoned.Steps.Should().OnlyContain(s => s.Outcome == null, "abandoning records no result");
        (await db.ManualTestRuns.AsNoTracking().CountAsync(r => r.DraftId == plan.Id && r.CaseId.StartsWith(ManualTestRunService.ScenarioResultPrefix))).Should().Be(0);
    }

    [Fact]
    public async Task ENV_08_bindings_of_two_applications_never_contaminate_each_other()
    {
        var (planA, v1, _) = await TwoVersionsWithAPlanAsync();
        var day = DateTimeOffset.UtcNow.AddDays(-2);
        var b1 = await ImportWithProvenanceAsync("other-b1", "repo:v4-r10-other", 'b', day, (SpecPath, Spec(A, B)));
        await using var db = Context();
        var x = Services(db);
        var environments = new TestEnvironmentBindingService(db, x.Baselines);
        var a = await environments.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "admin", default);
        var b = await environments.BindAsync(Qa, new BindTestEnvironmentRequest("QA", "other-b1"), "admin", default);
        a.ApplicationKey.Should().NotBe(b.ApplicationKey, "two applications, derived on the server");
        (await environments.GetAsync(Dev, default))!.ImportId.Should().Be(v1, "binding QA to the other application left Dev untouched");

        // A plan of application B cannot be executed in Dev (bound to application A), even though both are imports.
        var dB = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:other-b1", ProjectName = "B", SnapshotId = b1, MemberSnapshotIds = [b1] }, default);
        var planB = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
            { ProjectKey = "import:other-b1", ProjectName = "B", DiscoveryId = dB.DiscoveryId, CandidateIds = [About(dB, "valid attendance").CandidateId], PlanName = "B plan" }, "lead", default);
        var refused = await FluentActions.Awaiting(() => environments.EnsureCompatibleAsync(Dev, planB, default)).Should().ThrowAsync<TestPlanException>();
        refused.Which.Code.Should().Be("execution-environment-version-mismatch");
        (await environments.EnsureCompatibleAsync(Qa, planB, default))!.ImportId.Should().Be("other-b1");
        (await environments.EnsureCompatibleAsync(Dev, planA, default))!.ImportId.Should().Be(v1);
    }

    [Fact]
    public async Task ENV_12_and_ENV_17_a_binding_persists_across_a_restart_and_every_explicit_change_is_auditable()
    {
        var (_, v1, v2) = await TwoVersionsWithAPlanAsync();
        var clock = new SettableClock(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        await using (var db = Context())
            await new TestEnvironmentBindingService(db, Services(db).Baselines, clock).BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v1), "anne", default);

        // Restart: a new context and service read the stored binding.
        await using var after = Context();
        var restarted = new TestEnvironmentBindingService(after, Services(after).Baselines, clock);
        var stored = (await restarted.GetAsync(Dev, default))!;
        (stored.ImportId, stored.BoundBy, stored.Revision, stored.BoundAt).Should().Be((v1, "anne", 1, clock.GetUtcNow()));

        clock.Advance(TimeSpan.FromHours(2));
        var changed = await restarted.BindAsync(Dev, new BindTestEnvironmentRequest("Dev", v2, ExpectedRevision: 1), "ola", default);
        (changed.ImportId, changed.BoundBy, changed.Revision, changed.BoundAt).Should().Be((v2, "ola", 2, clock.GetUtcNow()), "who changed it, when, and a new revision");
    }

    [Fact]
    public void ENV_13_changing_or_removing_a_binding_requires_the_configuration_write_permission()
    {
        // The policy check itself is enforced by ASP.NET Core authorization; this pins that the binding endpoints use the same permission every other
        // environment configuration write uses (no new role). Reading a binding needs no write permission.
        static string? PolicyOf(string action) => typeof(TestEnvironmentBindingsController).GetMethod(action)!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().SingleOrDefault()?.Policy;
        PolicyOf(nameof(TestEnvironmentBindingsController.Bind)).Should().Be(BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy);
        PolicyOf(nameof(TestEnvironmentBindingsController.Unbind)).Should().Be(BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy);
        PolicyOf(nameof(TestEnvironmentBindingsController.Get)).Should().BeNull();
    }
}
