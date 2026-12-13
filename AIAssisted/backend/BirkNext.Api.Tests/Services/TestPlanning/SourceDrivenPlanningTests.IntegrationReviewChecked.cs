using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (user: Skolenærvær Testing merged into Integration Quality Review; seeded testplans get «Sjekkes av Integration review»): a run on
/// Integration Quality Review → Skolenærvær writes Bestått / Feilet by «Integration Quality Review» on the cases naming it in «Sjekk i Integration
/// review» — once per case and run, in the current round, never partly checked, never on archived plans; the plan summary carries the flag.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private async Task<(Stack X, TestPlanDraft Plan)> IntegrationReviewCheckedPlanAsync(BirkNext.Api.Data.AppDbContext db, string name, string checks)
    {
        var x = Services(db);
        var ac1 = InSpec("a1", SkoleSpec, "US1", "f1") with { Title = "Rapport mottas", Type = ScenarioCandidateType.BusinessE2E, Area = "Rapportmottak" };
        _discoveries.Store(Selected("d-" + name, DateTimeOffset.UtcNow, SkoleSpec, ac1));
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:m", DiscoveryId = "d-" + name, CandidateIds = ["a1"],
            PlanName = name, CreationRequestId = name }, "anna", default);
        plan = await x.Plans.SaveAsync(plan.Id, Human(plan, (c, part) => part with { Edits = part.Edits with { TestKind = ScenarioTestKind.Technical,
            TemplateValues = new() { ["tech.tools"] = "Skolenærvær", ["tech." + IntegrationReviewCaseChecks.Key] = checks } } }), "anna", default);
        return (x, plan);
    }

    private static string RepoBackend([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "..", "..", ".."));

    private static IntegrationReviewRecordRequest IqrRun(string runId, string project, params IntegrationReviewRunResult[] results) => new(project, runId, "QA", results);

    [Fact]
    public async Task An_Integration_review_run_records_once_per_run_by_Integration_Quality_Review_and_never_a_partly_checked_case()
    {
        await using var db = Context();
        var (x, plan) = await IntegrationReviewCheckedPlanAsync(db, "Skolenærvær", "Rapportmottak; Periodelås");
        IntegrationReviewCaseChecks.PlanIsReviewChecked(plan).Should().BeTrue("the plan summary flag (and «Sjekkes av Integration review») comes from this rule");

        // Only Rapportmottak in this run: partly checked, nothing recorded.
        var partly = await x.Plans.RecordIntegrationReviewAsync(IqrRun("journey-1", "import:m", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Rapportmottak, true, "Altinn-stegene verifisert")), default);
        partly.Single().Should().Match<ReviewCaseWrite>(w => w.Verdict == ReviewCaseVerdictKind.PartlyChecked && !w.Recorded);
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Status.Should().Be(ScenarioExecutionStatus.NotRun);

        // Both checks passed in one run: Bestått by «Integration Quality Review», with the run marker and the tab link.
        var both = IqrRun("journey-2", "import:m", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Rapportmottak, true, "Altinn-stegene verifisert"), new IntegrationReviewRunResult(IntegrationReviewCaseChecks.PeriodLock, true, "Låst"));
        (await x.Plans.RecordIntegrationReviewAsync(both, default)).Single().Recorded.Should().BeTrue();
        var latest = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Latest!;
        (latest.Status, latest.By, latest.Environment).Should().Be((ScenarioExecutionStatus.Passed, IntegrationReviewCaseChecks.By, "QA"));
        latest.Evidence.Should().Contain([IntegrationReviewCaseChecks.RunMarker + "journey-2", "/integration-quality-review?view=skolenaervaer&tab=history"]);

        // The same run again records nothing more.
        (await x.Plans.RecordIntegrationReviewAsync(both, default)).Single().Recorded.Should().BeFalse();
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().History.Should().ContainSingle();

        // A failed lock in a later run: Feilet.
        (await x.Plans.RecordIntegrationReviewAsync(IqrRun("lock-3", "import:m", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.PeriodLock, false, "Avvist (403)")), default)).Single().Recorded.Should().BeTrue();
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Status.Should().Be(ScenarioExecutionStatus.Failed);

        // Another project writes nothing here.
        (await x.Plans.RecordIntegrationReviewAsync(IqrRun("journey-4", "import:other", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Rapportmottak, true, "ok")), default)).Should().BeEmpty();
    }

    /// <summary>2026-12-13 (TEST-REPORT open observation): after a reload «Registrer i testplaner» was enabled again for a run already registered
    /// (the server then said «allerede registrert»). The server lists the registered runs, per project and in the current round only.</summary>
    [Fact]
    public async Task The_server_lists_the_runs_already_registered_so_the_page_can_restore_the_button_after_a_reload()
    {
        await using var db = Context();
        var (x, plan) = await IntegrationReviewCheckedPlanAsync(db, "Skolenærvær låst", "Periodelås");
        (await x.Plans.RecordedIntegrationReviewRunsAsync("import:m", default)).Should().BeEmpty();

        (await x.Plans.RecordIntegrationReviewAsync(IqrRun("lock-a", "import:m", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.PeriodLock, true, "Låst")), default)).Single().Recorded.Should().BeTrue();
        // A run that wrote nothing (partly checked elsewhere / not covered) is not registered.
        await x.Plans.RecordIntegrationReviewAsync(IqrRun("journey-b", "import:m", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Rapportmottak, true, "ok")), default);

        (await x.Plans.RecordedIntegrationReviewRunsAsync("import:m", default)).Should().Equal("lock-a");
        (await x.Plans.RecordedIntegrationReviewRunsAsync("import:other", default)).Should().BeEmpty("another project's plans");

        await x.Plans.StartRoundAsync(plan.Id, new StartTestRoundRequest(1), "anna", default);
        (await x.Plans.RecordedIntegrationReviewRunsAsync("import:m", default)).Should().BeEmpty("a new round can register the run again");
    }

    /// <summary>2026-12-12 (final hardening): the server never writes a verdict from a dry run — named as the dry-run check, or a «dry-…» run id
    /// carrying another check id.</summary>
    [Fact]
    public async Task A_dry_run_is_never_recorded_as_a_test_result()
    {
        await using var db = Context();
        var (x, plan) = await IntegrationReviewCheckedPlanAsync(db, "Skolenærvær tørr", "Tørrkjøring; Rapportmottak");

        var dry = await x.Plans.RecordIntegrationReviewAsync(IqrRun("dry-1", "import:m", new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, true, "Alle klare")), default);
        dry.Single().Should().Match<ReviewCaseWrite>(w => !w.Recorded && w.Verdict == ReviewCaseVerdictKind.NotChecked && w.Note == IntegrationReviewCaseChecks.DryRunNotRecorded);
        var disguised = await x.Plans.RecordIntegrationReviewAsync(IqrRun("dry-2", "import:m",
            new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, true, "ok"), new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Rapportmottak, true, "ok")), default);
        disguised.Single().Recorded.Should().BeFalse("a dry-run row is judged as a dry run whatever check id it carries");
        (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.Single().Cases.Single().Status.Should().Be(ScenarioExecutionStatus.NotRun);
    }

    [Fact]
    public void The_Integration_review_rule_judges_only_what_the_run_covered()
    {
        string[] names = [IntegrationReviewCaseChecks.DryRun, IntegrationReviewCaseChecks.Utdanningsdata];
        // 2026-12-12 (final hardening): a dry run sends nothing — never judged, so the dry-run check stays not checked.
        IntegrationReviewCaseChecks.Judge(names, [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, true, "ok"), new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Utdanningsdata, true, "ok")]).Kind.Should().Be(ReviewCaseVerdictKind.PartlyChecked);
        IntegrationReviewCaseChecks.Judge(names, [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, true, "ok")]).Should().Match<ReviewCaseVerdict>(v => v.Kind == ReviewCaseVerdictKind.NotChecked && v.Summary == IntegrationReviewCaseChecks.DryRunNotRecorded);
        IntegrationReviewCaseChecks.Judge(names, [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, false, "1 scenario ikke klart")]).Kind.Should().Be(ReviewCaseVerdictKind.NotChecked, "a dry run is never Feilet either");
        IntegrationReviewCaseChecks.Judge([IntegrationReviewCaseChecks.Utdanningsdata], [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Utdanningsdata, false, "feilet")]).Kind.Should().Be(ReviewCaseVerdictKind.Failed, "a failed covered check fails the case");
        IntegrationReviewCaseChecks.Judge(names, [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.Rapportmottak, true, "ok")]).Kind.Should().Be(ReviewCaseVerdictKind.NotChecked);
        IntegrationReviewCaseChecks.Judge(names, [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, null, "kunne ikke vurderes")]).Kind.Should().Be(ReviewCaseVerdictKind.NotChecked, "a run that could not judge proves nothing");
        IntegrationReviewCaseChecks.Judge([], [new IntegrationReviewRunResult(IntegrationReviewCaseChecks.DryRun, true, "ok")]).Kind.Should().Be(ReviewCaseVerdictKind.NotChecked);

        var (checks, unknown) = IntegrationReviewCaseChecks.Parse("Tørrkjøring, period lock; Rapportmottak, noe annet, dry-run");
        checks.Select(c => c.Id).Should().Equal(IntegrationReviewCaseChecks.DryRun, IntegrationReviewCaseChecks.PeriodLock, IntegrationReviewCaseChecks.Rapportmottak);
        unknown.Should().Equal("noe annet");
    }

    [Fact]
    public void The_seeded_Skolenaervaer_plan_names_Integration_review_runs()
    {
        var text = File.ReadAllText(System.IO.Path.Combine(RepoBackend(), "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans", "m2lb-skolenaervaer-api-ende-til-ende.json"));
        text.Should().Contain($"\"{IntegrationReviewCaseChecks.Key}\": \"Rapportmottak\"").And.Contain($"\"{IntegrationReviewCaseChecks.Key}\": \"Periodelås\"");
        text.Should().Contain("Integration Quality Review → Skolenærvær").And.NotContain("Skolenærvær Testing");
    }
}
