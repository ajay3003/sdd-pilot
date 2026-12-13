using BirkNext.Governance;
using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.StatusHonesty;

/// <summary>
/// 2026-12-13 (status honesty audit, user: «Check other pages as well for such issues»): in Manual Testing, Technical Testing and the delivery /
/// governance gates, a green or «ready» summary never sits next to details that show a limit, and «not run» / «could not be read» is never shown
/// as a failure. One test per fixed case; each renders or computes the limited state and asserts the summary is not green.
/// </summary>
public sealed class TestingStatusHonestyTests : BunitContext
{
    private static TestCaseDraft Case(string id, TestCaseReviewState review = TestCaseReviewState.Accepted, List<string>? blockers = null,
        CaseSourceState? source = null, string? blockedBy = null) => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.ProjectDiscovery, Owner = "m2lb", ScenarioId = id },
        Review = review,
        SourceState = source,
        Edits = new TestCaseEdits { BlockedBy = blockedBy },
        Generated = new TestCaseContent { Title = id, Steps = ["Open the form"], StepExpected = ["It opens"], ExpectedResult = "It opens" },
        Testability = new TestCaseTestability { Blockers = blockers ?? [] },
    };

    // ── F1: «Klar for kjøring» ──

    [Fact]
    public void An_approved_testplan_with_a_case_missing_test_data_is_not_klar_for_kjoring()
    {
        var r = TestPlanReadiness.Of([Case("c1"), Case("c2", blockers: ["No approved Test Data linked"])]);

        r.State.Should().Be(TestPlanReadinessState.ApprovedWithLimits);
        PlanReadinessPresentation.Label(r).Should().StartWith("Godkjent – ikke klar").And.NotContain("Klar for kjøring");
        PlanReadinessPresentation.Tone(r).Should().Be("warn");
        PlanReadinessPresentation.Title(r).Should().Contain("No approved Test Data linked");

        var badge = Render<PlanReadinessBadge>(p => p.Add(x => x.Readiness, r).Add(x => x.TestId, "b")).Find("[data-testid=b]");
        badge.ClassList.Should().NotContain("msb-tone-ok");
        badge.GetAttribute("data-state").Should().Be(nameof(TestPlanReadinessState.ApprovedWithLimits));
    }

    [Fact]
    public void Scenarios_without_a_test_case_or_a_changed_source_keep_an_approved_testplan_from_klar()
    {
        TestPlanReadiness.Of([Case("c1")], plannedOnly: 2).State.Should().Be(TestPlanReadinessState.ApprovedWithLimits);
        TestPlanReadiness.Of([Case("c1", source: CaseSourceState.Changed)]).State.Should().Be(TestPlanReadinessState.ApprovedWithLimits);
        TestPlanReadiness.Of([Case("c1")]).State.Should().Be(TestPlanReadinessState.ReadyToRun, "nothing limits it");
        TestPlanReadiness.Of([Case("c1", blockedBy: "QA er nede", blockers: ["x"])]).State.Should().Be(TestPlanReadinessState.Hindered, "a hindrance still blocks");
    }

    // ── F3: preview «Godkjent for kjøring … ingen kjente mangler» ──

    [Fact]
    public void The_preview_never_says_no_known_gaps_while_required_test_data_is_not_linked()
    {
        var c = Case("c1", blockers: ["No approved Test Data linked"]) with { Generated = Case("c1").Generated with { TestDataNeed = TestDataNeed.Required } };
        var problems = PlanPreparePresentation.PreviewProblems(c);

        problems.Should().Contain("Testdata kreves, men ingen er koblet.");
        PlanPreparePresentation.PreviewStatus(c, problems).Should().StartWith("Godkjent for kjøring – ikke klar").And.NotContain("ingen kjente mangler");
    }

    // ── F4: «Gjennomført» while test cases are «Ikke kjørt» ──

    [Fact]
    public void A_testplan_is_not_gjennomfort_while_some_test_cases_are_not_run()
    {
        var run = PlanRunPresentation.Of(3, 0, 2, 1, 0, cases: 6, casesRun: 4);
        run.Finished.Should().BeFalse("2 of 6 test cases have no result");
        run.State.Should().Be(PlanRunPresentation.RunState.Running);
        run.Label.Should().Be("Kjøres · 4 av 6 testtilfeller");

        var plans = new List<OverviewPlan>
        {
            new(Guid.NewGuid(), "Delvis", 6, 6, 0, 0, [], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(3, 0, 2, 1, 0) { Cases = 6, CasesRun = 4 } },
        };
        var cut = Render<OverviewPlansPanel>(p => p.Add(x => x.Plans, plans).Add(x => x.PlanRoute, "manual-testing/plan").Add(x => x.PlansRoute, "manual-testing/plans"));
        cut.FindAll("[data-testid=mto-plan-done]").Should().BeEmpty("no ✓ «Gjennomført» badge while test cases are not run");
        cut.Find("[data-testid=mto-plan-card]").ClassList.Should().Contain("is-run-running");
    }

    // ── F5: Testplaner row run chip ──

    [Fact]
    public void A_partial_run_chip_is_not_green()
    {
        SavedPlanFilters.RunChipTone(passed: 1, failed: 0, blocked: 0, notRun: 9).Should().Be("info");
        SavedPlanFilters.RunChipTone(10, 0, 0, 0).Should().Be("ok");
        SavedPlanFilters.RunChipTone(0, 0, 0, 10).Should().Be("muted");
    }

    // ── F6 / F6b: Brukerhistorier ──

    [Fact]
    public void A_story_with_scenarios_without_a_test_case_is_not_ferdig_og_bestatt()
    {
        var tone = StoryOverviewPresentation.ToneOf(UserStoryTaskStatus.TasksCompleted, new StoryOverviewPresentation.Results(3, 0, 0, 0), uncovered: 2);
        tone.Should().Be(StoryOverviewPresentation.Tone.Amber);
        StoryOverviewPresentation.ToneLabel(tone).Should().NotBe("Ferdig og bestått");
        StoryOverviewPresentation.ToneOf(UserStoryTaskStatus.TasksCompleted, new StoryOverviewPresentation.Results(3, 0, 0, 0), uncovered: 0)
            .Should().Be(StoryOverviewPresentation.Tone.Green);
    }

    [Fact]
    public void A_completed_story_with_nothing_run_is_not_shown_as_a_failure()
    {
        StoryOverviewPresentation.ToneOf(UserStoryTaskStatus.TasksCompleted, null).Should().Be(StoryOverviewPresentation.Tone.Neutral);
        StoryOverviewPresentation.ToneOf(UserStoryTaskStatus.TasksCompleted, new StoryOverviewPresentation.Results(0, 0, 0, 4)).Should().Be(StoryOverviewPresentation.Tone.Neutral);
        StoryOverviewPresentation.ToneOf(UserStoryTaskStatus.TasksCompleted, new StoryOverviewPresentation.Results(2, 1, 0, 0)).Should().Be(StoryOverviewPresentation.Tone.Red, "a real failure stays red");
    }

    // ── F7: Finn og forstå basis dot ──

    [Fact]
    public void The_source_basis_dot_is_not_green_while_a_source_needs_attention_or_only_documents_are_known()
    {
        var current = new DiscoverySourceMember { DisplayName = "M2LB", SnapshotId = Guid.NewGuid(), ArchiveName = "m2lb.zip", StateCode = "BASELINE_SELECTED" };
        PlanSourcePresentation.BasisTone(new DiscoverySourceBasis { Kind = DiscoveryBasisKind.Current, Members = [current] }).Should().Be("ok");
        PlanSourcePresentation.BasisTone(new DiscoverySourceBasis { Kind = DiscoveryBasisKind.Current, Members = [current with { NewerArchiveName = "m2lb-2.zip" }] })
            .Should().Be("warn", "a newer version exists");
        PlanSourcePresentation.BasisTone(new DiscoverySourceBasis { Kind = DiscoveryBasisKind.DocumentsOnly }).Should().Be("warn", "no source version is linked");
    }

    // ── F8: Delivery readiness gates ──

    [Fact]
    public void A_delivery_gate_with_a_high_blocker_or_a_check_not_assessed_is_not_ready()
    {
        var high = new ReadinessBlocker { Title = "High violation: R1", Severity = GateSeverity.High, Category = "Compliance" };
        DeliveryReadinessService.DetermineState(95, [high]).Should().Be(ReadinessState.MostlyReady);
        DeliveryReadinessService.DetermineState(95, [], ["Constitution not loaded — compliance not assessed"]).Should().Be(ReadinessState.MostlyReady);
        DeliveryReadinessService.DetermineState(95, []).Should().Be(ReadinessState.Ready);
        DeliveryReadinessService.DetermineState(95, [new ReadinessBlocker { Title = "x", Severity = GateSeverity.Critical }]).Should().Be(ReadinessState.Blocked);
    }

    [Fact]
    public void Inputs_that_are_not_loaded_are_not_assessed_not_passed_or_failed()
    {
        var traceability = new ArtifactTraceabilityService();
        var compliance = new ConstitutionComplianceService();
        var service = new DeliveryReadinessService(traceability, compliance, new QAReadinessService(traceability, compliance), new QaAuditorService(traceability, compliance));
        var report = service.Assess(null, null, null, null);

        report.TestingGate.SkippedChecks.Should().Contain(s => s.StartsWith("Specification not loaded"));
        report.TestingGate.FailedChecks.Should().NotContain(s => s.Contains("not loaded"));
        report.ReleaseGate.PassedChecks.Should().NotContain(s => s.Contains("skipped") || s.Contains("not loaded"));
        report.ReleaseGate.State.Should().NotBe(ReadinessState.Ready);
    }

    // ── F9: Siste kjøring «kan være utdatert» ──

    [Fact]
    public void A_stale_passed_run_is_not_green()
    {
        TechnicalTestingPresentation.Tone(AreaRuntime.Passed, "the target changed").Should().Be("warn");
        TechnicalTestingPresentation.Tone(AreaRuntime.Passed, null).Should().Be("ok");
    }

    // ── F11: Governance gate ──

    [Fact]
    public void A_governance_gate_with_an_analysis_limitation_is_not_plain_ready()
    {
        var limitation = GovernancePolicies.Limitation;
        var finding = new GovernanceFinding(limitation.Id, limitation.Version, limitation.Title, limitation.Purpose, 1, ["x"], limitation.Owner, limitation.Resolution, []);
        var gate = GovernanceGate.Evaluate(GateAction.Review, [finding], null, DateTimeOffset.UtcNow);
        gate.Decision.Should().Be(GateDecision.ReadyWithLimitations);
        gate.Reason.Should().Contain("analysis limitation");
    }

    // ── F12: Release evidence «Could not be read» ──

    [Fact]
    public void Evidence_that_could_not_be_read_is_not_shown_as_a_failure()
    {
        ReleaseEvidenceByOwner.Tone(OwnerEvidenceState.Unavailable).Should().Be("warn").And.NotBe("bad");
    }

    // ── F13: Testrapport «Ingen testtilfeller feilet» ──

    private static PlanReportBuilder.Report Report(int total, int passed, int notRun) =>
        new("Plan", null, DateTimeOffset.UtcNow, "x", 1, total, passed, 0, 0, notRun, 0, null, null, [], [], [], []);

    [Fact]
    public void The_report_says_no_failures_in_green_only_when_every_case_has_a_result()
    {
        PlanReportBuilder.NoProblemsNote(Report(5, 0, 5)).Should().Be(("Ingen resultater registrert ennå.", "muted"));
        PlanReportBuilder.NoProblemsNote(Report(5, 3, 2)).Class.Should().Be("muted");
        PlanReportBuilder.NoProblemsNote(Report(5, 3, 2)).Text.Should().Contain("2 ikke kjørt");
        PlanReportBuilder.NoProblemsNote(Report(5, 5, 0)).Class.Should().Be("ok-note");
    }

    // ── F14: «Neste steg» ──

    [Fact]
    public void Neste_steg_says_scenarios_without_a_test_case_next_to_all_cases_ready()
    {
        var fig = new ManualTestingOverviewPresentation.Figures(10, 8, 5, 5, 5, 0, 1);
        var basis = new ManualTestingOverviewPresentation.Basis(10, 10, 0, 0, 10, 8);
        var step = ManualTestingNextStep.Of(fig, basis, null);
        step.Kind.Should().Be(ManualTestingNextStep.Kind.Run);
        step.Text.Should().Contain("2 scenarioer mangler fortsatt testtilfelle");
    }
}
