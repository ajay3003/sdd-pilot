using BirkNext.PipelineReview;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-12 (final hardening): (1) «Kjørt x av y» on Testplaner — the server's overview counts a result on a seeded and on a protected testplan
/// (keyed by the plan row's id), only in the current round, and a tool write-back counts like a manual one. (2) Testrapport «Miljø» — a manual
/// result stores the testmiljø binding the server checked (Origin = Manual), a tool's result is Origin = Tool, and Pipeline Review's source
/// archive is the result's basis, never its environment.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static readonly TestEnvironmentBinding QaBinding = new("env-qa", "QA", M2lb, "import-m2lb-origin", Guid.NewGuid(), DateTimeOffset.UtcNow, "admin", 1);

    private static async Task<(ScenarioOccurrence Occurrence, string CaseId)> FirstCaseAsync(Stack x, Guid planId)
    {
        var occ = (await x.Plans.ExecutionAsync(planId, default)).Occurrences.First(o => o.CaseIds.Count > 0);
        return (occ, occ.CaseIds[0]);
    }

    [Fact]
    public async Task Seeded_and_protected_testplans_count_a_recorded_result_in_the_overview_and_only_in_the_current_round()
    {
        var project = await ImportApplicationAsync("import-m2lb-origin", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var seeded = (await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-common-renovate");
        var protectedPlan = (await PermanentRowsAsync(db)).Single().Id;

        foreach (var planId in new[] { seeded.Id, protectedPlan })
        {
            var (occ, caseId) = await FirstCaseAsync(x, planId);
            await x.Plans.RecordResultAsync(planId, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, "Feil", null, null, CaseId: caseId), "tester", default, QaBinding);
            var counted = (await x.Plans.OverviewAsync(project, default)).Plans.Single(p => p.Id == planId).Execution!;
            counted.Failed.Should().Be(1, "the result is keyed by the plan row's id, seeded or protected alike");
            (counted.Passed + counted.Failed + counted.Blocked + counted.NotRun).Should().Be(counted.Scenarios, "the chip's total is the plan's scenarios");
        }

        // A new round: the earlier round's result is history, not counted.
        await x.Plans.StartRoundAsync(seeded.Id, new StartTestRoundRequest(1), "tester", default);
        var next = (await x.Plans.OverviewAsync(project, default)).Plans.Single(p => p.Id == seeded.Id).Execution!;
        (next.Failed, next.NotRun).Should().Be((0, next.Scenarios), "a result from an earlier round is not counted");
    }

    /// <summary>2026-12-14 (missing things 3.3): Testoversikt and the story status read the latest result's origin and basis from the overview, so a
    /// result «fra testflyt» is labelled there with the testflyt, step and run, as in the report.</summary>
    [Fact]
    public async Task The_overview_carries_the_origin_and_basis_of_a_result_from_a_testflyt()
    {
        var project = await ImportApplicationAsync("import-m2lb-origin", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var plan = (await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-common-renovate");
        var (_, caseId) = await FirstCaseAsync(x, plan.Id);
        const string basis = "Fra testflyt «Barneprofil», steg 1, kjøring headless-e2e.trx (15.12.2026 03:00)";

        (await x.Plans.RecordTestflowResultAsync(plan.Id, caseId, ScenarioExecutionStatus.Passed, basis, "testflyt-run:r1", "Headless E2E (testflyt)", default)).Should().BeTrue();

        var overviewCase = (await x.Plans.OverviewAsync(project, default)).Cases.Single(c => c.PlanId == plan.Id && c.CaseId == caseId);
        (overviewCase.Execution, overviewCase.ExecutedOrigin, overviewCase.ExecutedBasis).Should().Be((ScenarioExecutionStatus.Passed, ScenarioResultOrigin.Testflow, basis));
    }

    [Fact]
    public async Task A_manual_result_stores_the_checked_testmiljo_binding_and_keeps_the_testers_free_text()
    {
        var project = await ImportApplicationAsync("import-m2lb-origin", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var plan = (await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-common-renovate");
        var (occ, caseId) = await FirstCaseAsync(x, plan.Id);

        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Passed, null, null, null, CaseId: caseId,
            Environment: "QA (Edge)", EnvironmentId: "env-qa"), "tester", default, QaBinding);
        var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.Key == occ.Key).Cases.Single(c => c.CaseId == caseId).Latest!;
        (latest.Origin, latest.EnvironmentId, latest.EnvironmentName, latest.BoundToProject, latest.Environment, latest.Basis)
            .Should().Be((ScenarioResultOrigin.Manual, "env-qa", "QA", (bool?)true, "QA (Edge)", (string?)null));

        // Nothing checked (no binding): still a manual registration, never claimed bound.
        var other = occ.CaseIds.Count > 1 ? occ.CaseIds[1] : caseId;
        var expected = other == caseId ? latest.Id : (Guid?)null;
        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, null, null, expected, CaseId: other), "tester", default);
        var unbound = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.Key == occ.Key).Cases.Single(c => c.CaseId == other).Latest!;
        (unbound.Origin, unbound.BoundToProject, unbound.EnvironmentName).Should().Be((ScenarioResultOrigin.Manual, (bool?)null, (string?)null));
    }

    /// <summary>2026-12-13 (TEST-REPORT open observation): a Performance Test Review result sent through the record-result endpoint was stored
    /// as Origin = Manual, so Testgjennomføring and the Testrapport said «registrert manuelt». It is the tool's result (By and Origin); a client
    /// naming any other tool, or a person, still records a manual result by the signed-in user (D4's allow-list).</summary>
    [Fact]
    public async Task A_result_sent_by_Performance_Test_Review_through_the_record_endpoint_is_a_tool_result_and_no_other_name_is_accepted()
    {
        var project = await ImportApplicationAsync("import-m2lb-origin", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var plan = (await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-common-renovate");
        var (occ, caseId) = await FirstCaseAsync(x, plan.Id);

        await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Passed, "k6: 0 feil", null, null, CaseId: caseId,
            Environment: "QA", EnvironmentId: "env-qa", RunBy: BrowserToolRunners.PerformanceTestReview), "local-user", default, QaBinding);
        var tool = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.Key == occ.Key).Cases.Single(c => c.CaseId == caseId).Latest!;
        (tool.By, tool.Origin, tool.Environment).Should().Be((BrowserToolRunners.PerformanceTestReview, ScenarioResultOrigin.Tool, "QA"));

        foreach (var claimed in new[] { "API Quality Review", "Integration Quality Review", "performance test review", "Kari Nordmann" })
        {
            var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.Key == occ.Key).Cases.Single(c => c.CaseId == caseId).Latest!;
            await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occ.Key, ScenarioExecutionStatus.Failed, null, null, latest.Id, CaseId: caseId,
                RunBy: claimed), "local-user", default, QaBinding);
            var manual = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single(o => o.Key == occ.Key).Cases.Single(c => c.CaseId == caseId).Latest!;
            (manual.By, manual.Origin).Should().Be(("local-user", ScenarioResultOrigin.Manual), $"«{claimed}» is not an allowed browser tool");
        }
    }

    [Fact]
    public async Task A_Pipeline_Review_write_back_on_a_seeded_testplan_counts_is_by_a_tool_and_keeps_the_archive_as_its_basis()
    {
        var project = await ImportApplicationAsync("import-m2lb-origin", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var plan = (await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-pipeline-sikkerhetsskanning");
        string[] ids = [PipelineSecurityCheckIds.PlaceholderScans, PipelineSecurityCheckIds.CodeScan, PipelineSecurityCheckIds.EveryPipelineScans,
            PipelineSecurityCheckIds.ImageScanBeforePush, PipelineSecurityCheckIds.ImageScanBlocks, PipelineSecurityCheckIds.NightlyRescan];
        var review = new PipelineReviewResult
        {
            SourceSnapshotId = Guid.NewGuid(), ArchiveName = "M2LB.zip",
            SecurityChecks = [.. ids.Select(id => new PipelineSecurityCheck(id, id, PipelineCheckResult.Fail, "Ikke konfigurert", []))],
        };

        var writes = await x.Plans.RecordPipelineReviewAsync(project, review, default);
        writes.Should().Contain(w => w.Recorded && w.PlanId == plan.Id);

        var recorded = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.SelectMany(o => o.History).Where(e => e.By == PipelineReviewCaseChecks.By).ToList();
        recorded.Should().NotBeEmpty().And.OnlyContain(e => e.Origin == ScenarioResultOrigin.Tool && e.Environment == null
            && e.Basis == "M2LB.zip (kildegjennomgang, ikke et testmiljø)" && e.BoundToProject == null);
        (await x.Plans.OverviewAsync(project, default)).Plans.Single(p => p.Id == plan.Id).Execution!.Failed.Should().BeGreaterThan(0,
            "a tool's write-back counts in «Kjørt x av y» like a manual result");
    }
}
