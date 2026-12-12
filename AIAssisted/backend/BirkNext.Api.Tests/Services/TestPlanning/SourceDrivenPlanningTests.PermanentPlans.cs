using System.Runtime.CompilerServices;
using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.SourceEvidence;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// M03 (2026-12-03): the permanent, human-authored manual integration test plan for M2LB. Created through the manual creation path (empty plan →
/// groups → hand-written cases → one content save), once per application, followed across imports, never archived, deleted or overwritten.
/// The expected content is read independently from the definition file in the repository (raw JSON), not from the production loader.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private const string M2lb = "m2lb";

    private static JsonElement M03File([CallerFilePath] string here = "")
    {
        var backend = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
        var path = Path.Combine(backend, "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans", "m03-manuell-integrasjonstest.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    /// <summary>An import of an application with the given repository identity (as Project Import records it).</summary>
    private async Task<string> ImportApplicationAsync(string importId, string repositoryKey, string archive, IReadOnlyList<string>? projectPaths = null)
    {
        var id = Guid.NewGuid();
        await using var db = Context();
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord
        {
            Id = id, EnvironmentId = "", IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = DateTimeOffset.UtcNow,
            EvidenceJson = JsonSerializer.Serialize(new IqrSourceSnapshot
            {
                Id = id, Archive = new SourceArchive(archive, Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 10, archive), AnalyzedAt = DateTimeOffset.UtcNow,
                Repository = new SourceRepositoryIdentity(repositoryKey, repositoryKey.ToUpperInvariant(), "Archive file name"),
                Projects = [.. (projectPaths ?? []).Select(path => new SourceProject(path.Split('/')[^1], path, false, "Api", SourceConfidence.Confirmed))],
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync();
        await new SpecificationCatalogService(db).CaptureAsync(importId, archive, id, [new SpecificationCatalogService.Document(SpecPath, Spec(A))], default);
        return SpecificationCatalogService.ProjectKeyOf(importId);
    }

    private static async Task<List<TestPlanDraftRecord>> PermanentRowsAsync(AppDbContext db) =>
        await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains("m03-manuell-integrasjonstest")).ToListAsync();

    [Fact]
    public async Task M03_is_created_once_for_M2LB_through_the_manual_path_with_five_groups_and_nine_complete_cases()
    {
        var project = await ImportApplicationAsync("import-m2lb-1", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);

        var workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        var file = M03File();
        var rows = await PermanentRowsAsync(db);
        rows.Should().ContainSingle("reading the plans twice never creates a second M03");
        var summary = workspace.Drafts.Single(d => d.Id == rows[0].Id);
        (summary.PlanName, summary.Permanent, summary.Cases, summary.ApplicationKey).Should().Be((file.GetProperty("planName").GetString(), true, 9, M2lb));
        var plan = await x.Plans.DraftAsync(rows[0].Id, default);

        plan.PermanentKey.Should().Be("m03-manuell-integrasjonstest");
        plan.CreationRequestId.Should().Be(TestPlanSuggestionService.PermanentCreationId("m03-manuell-integrasjonstest"));
        plan.Description.Should().Be(string.Join("\n", file.GetProperty("description").EnumerateArray().Select(l => l.GetString())));
        plan.DeliveryLabel.Should().Be("Altinn → MU → MM → SkoleService → Skolenærvær");
        plan.DiscoveryId.Should().BeNull("not generated from scenario discovery");
        plan.PlannedScenarios.Should().BeNullOrEmpty();

        var groups = file.GetProperty("groups").EnumerateArray().ToList();
        plan.Suites.Select(s => s.Name).Should().Equal(groups.Select(g => g.GetProperty("name").GetString()));
        var expectedOrder = groups.SelectMany(g => g.GetProperty("cases").EnumerateArray().Select(c => (Suite: g.GetProperty("id").GetString(), Id: c.GetString()))).ToList();
        expectedOrder.Select(e => e.Id).Should().Equal("MT-01", "MT-02", "MT-03", "MT-04", "MT-05", "MT-06", "MT-07", "MT-08", "MT-09");
        plan.Cases.Select(c => c.Edits.Title![..5]).Should().Equal(expectedOrder.Select(e => e.Id), "the explicit case order");
        plan.Cases.Select(c => c.SuiteId).Should().Equal(expectedOrder.Select(e => e.Suite));

        var cases = file.GetProperty("cases").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        foreach (var c in plan.Cases)
        {
            var want = cases[c.Edits.Title![..5]];
            c.Source.Kind.Should().Be(ScenarioSourceKind.Manual, "a hand-written case, no discovered-scenario provenance");
            c.Edits.Title.Should().Be($"{want.GetProperty("id").GetString()} {want.GetProperty("title").GetString()}");
            c.Edits.Purpose.Should().Be(want.GetProperty("purpose").GetString());
            c.Edits.Priority.Should().Be(want.GetProperty("priority").GetString());
            c.Edits.EstimateMinutes.Should().Be(want.GetProperty("estimateMinutes").GetInt32());
            c.Edits.TestKind.Should().Be(ScenarioTestKind.Manual);
            c.Edits.ExecutionMethod.Should().Be(TestExecutionMethod.Manual);
            var steps = want.GetProperty("steps").EnumerateArray().ToList();
            c.Edits.Steps.Should().Equal(steps.Select(s => s.GetProperty("action").GetString()));
            c.Edits.StepExpected.Should().Equal(steps.Select(s => s.GetProperty("expected").GetString()), "every step keeps its expected result");
            foreach (var pre in want.GetProperty("preconditions").EnumerateArray()) c.Edits.Preconditions.Should().Contain(pre.GetString());
            c.Edits.TestDataDescription.Should().Be(want.GetProperty("testData").GetString(), "the test data in its own field");
            c.Edits.EnvironmentPrerequisites.Should().BeNull();
            c.Edits.TestLevel.Should().NotBeNull("the group's test level");
            c.Edits.ScenarioType.Should().NotBeNull("the group's scenario type");
            TestCaseFields.Evidence(c.Edits).Should().Be(want.GetProperty("evidence").GetString(), "2026-12-08: the evidence is «Ta vare på»");
            c.Edits.ObservationMethod.Should().BeNull();
            c.Edits.BlockedBy.Should().Be(file.GetProperty("blockedBy").GetString(), "the prerequisites are not confirmed yet");
            c.Review.Should().NotBe(TestCaseReviewState.Accepted, "nothing is approved automatically");
            c.Testability.Ready.Should().BeFalse("not ready until the environment, data and teams are confirmed");
        }
        plan.Cases.Sum(c => c.Edits.EstimateMinutes).Should().Be(405, "MT-01..MT-09: 90+45+35+45+35+45+35+45+30");
        plan.Cases.Count(c => c.Edits.Priority == "P1").Should().Be(8);
        plan.Cases.Single(c => c.Edits.Priority == "P2").Edits.Title.Should().StartWith("MT-07");
        (await db.ManualTestRuns.CountAsync(r => r.DraftId == plan.Id)).Should().Be(0, "no execution is recorded");
    }

    [Fact]
    public async Task M03_follows_M2LB_to_a_newer_import_keeps_tester_edits_and_is_never_created_for_another_application()
    {
        var first = await ImportApplicationAsync("import-m2lb-a", M2lb, "M2LB.zip");
        var other = await ImportApplicationAsync("import-other", "other-app", "Other.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(first, null, true, default);
        var id = (await PermanentRowsAsync(db)).Single().Id;

        // A tester edits a case; the plan is read again: the edit stays (the definition never overwrites).
        var plan = await x.Plans.DraftAsync(id, default);
        var edited = plan.Cases[0];
        plan = await x.Plans.SaveAsync(id, TestPlanSuggestionsTestRequests.Save(plan, edited.Source.ScenarioId, edited.Edits with { Title = "MT-01 Gyldig rapport (endret av tester)" }), "tester", default);
        await x.Plans.ProjectWorkspaceAsync(first, null, true, default);
        (await x.Plans.DraftAsync(id, default)).Cases[0].Edits.Title.Should().Be("MT-01 Gyldig rapport (endret av tester)");

        // A newer import of M2LB (another archive, same application): the same plan is listed there, and no second one is made.
        var second = await ImportApplicationAsync("import-m2lb-b", M2lb, "M2LB (2).zip");
        var newer = await x.Plans.ProjectWorkspaceAsync(second, null, true, default);
        newer.Drafts.Should().ContainSingle(d => d.Permanent && d.PlanName == "M03 – Manuell integrasjonstest").Which.Id.Should().Be(id);
        (await PermanentRowsAsync(db)).Should().ContainSingle();

        // Another application gets no M03.
        var unrelated = await x.Plans.ProjectWorkspaceAsync(other, null, true, default);
        unrelated.Drafts.Should().NotContain(d => d.Permanent);
    }

    [Fact]
    public async Task M03_cannot_be_archived_or_deleted_and_a_copy_of_it_is_an_ordinary_plan()
    {
        var project = await ImportApplicationAsync("import-m2lb-p", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var plan = await x.Plans.DraftAsync((await PermanentRowsAsync(db)).Single().Id, default);

        var archive = () => x.Plans.ArchiveAsync(plan.Id, new TestPlanLifecycleRequest(plan.Revision), "tester", default);
        (await archive.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("plan-permanent");
        var delete = () => x.Plans.DeleteAsync(plan.Id, new DeleteTestPlanRequest(plan.Revision, plan.PlanName), "tester", default);
        (await delete.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("plan-permanent");
        (await x.Plans.DraftAsync(plan.Id, default)).Revision.Should().Be(plan.Revision, "a refused change changes nothing");

        var copy = await x.Plans.DuplicateAsync(plan.Id, new DuplicatePlanRequest("M03 – kopi", null, null), "tester", default);
        copy.PermanentKey.Should().BeNull();
        copy.Cases.Should().HaveCount(9);
        await x.Plans.ArchiveAsync(copy.Id, new TestPlanLifecycleRequest(copy.Revision), "tester", default);
    }

    private static JsonElement AdminFile([CallerFilePath] string here = "")
    {
        var backend = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(backend, "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans", "m2lb-admin-manuell-tilgangstest.json"))).RootElement.Clone();
    }

    [Fact]
    public async Task The_Admin_plan_is_created_beside_M03_with_seven_groups_24_cases_and_the_source_gaps_as_known_deviations()
    {
        var project = await ImportApplicationAsync("import-m2lb-admin", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        var workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        var file = AdminFile();
        workspace.Drafts.Where(d => d.Permanent).Select(d => d.PlanName).Should().BeEquivalentTo(["M03 – Manuell integrasjonstest", file.GetProperty("planName").GetString(),
            // 2026-12-06: the four M2LB quality plans are protected too.
            "M2LB – Ytelsestest", "M2LB – Sikkerhetstest", "M2LB – Personverntest", "M2LB – Universell utforming (WCAG 2.1 AA)",
            // 2026-12-07: the technical twin of the Admin plan (its API check moved out of ADM-02).
            "M2LB – Admin – Teknisk funksjons- og tilgangstest"]);
        var rows = await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains("m2lb-admin-manuell-tilgangstest")).ToListAsync();
        rows.Should().ContainSingle("no duplicate on a second read");
        var plan = await x.Plans.DraftAsync(rows[0].Id, default);

        var groups = file.GetProperty("groups").EnumerateArray().ToList();
        plan.Suites.Select(s => s.Name).Should().Equal(groups.Select(g => g.GetProperty("name").GetString()));
        var order = groups.SelectMany(g => g.GetProperty("cases").EnumerateArray().Select(c => c.GetString())).ToList();
        order.Should().Equal(Enumerable.Range(1, 24).Select(n => $"ADM-{n:00}"));
        plan.Cases.Select(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey]).Should().Equal(order, "stable ids, explicit order");
        plan.PermanentCases.Should().BeEquivalentTo(order);
        var cases = file.GetProperty("cases").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        foreach (var c in plan.Cases)
        {
            var want = cases[c.Edits.TemplateValues![PermanentTestCase.StableIdKey]];
            c.Source.Kind.Should().Be(ScenarioSourceKind.Manual);
            c.Edits.Priority.Should().Be(want.GetProperty("priority").GetString());
            c.Edits.Steps.Should().Equal(want.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("action").GetString()));
            c.Edits.StepExpected.Should().Equal(want.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("expected").GetString()));
            c.Edits.TestDataDescription.Should().Be(want.GetProperty("testData").GetString());
            TestCaseFields.Evidence(c.Edits).Should().NotBeNullOrEmpty();
            c.Edits.EstimateMinutes.Should().BeNull("no estimate was given for Admin; none is invented");
            c.Testability.Ready.Should().BeFalse();
            if (want.TryGetProperty("sourceNote", out var note)) c.Edits.Comments.Should().Contain("Kildeverifisering: " + note.GetString());
            c.Edits.Preconditions.Should().NotContain("Kildeverifisering").And.NotContain("Kjent avvik", "they are comments, not preconditions");
            if (want.TryGetProperty("knownDeviation", out var deviation)) c.Edits.Comments.Should().StartWith("Kjent avvik: " + deviation.GetString());
            else (c.Edits.Comments ?? "").Should().NotContain("Kjent avvik");
            c.Review.Should().NotBe(TestCaseReviewState.Accepted).And.NotBe(TestCaseReviewState.NeedsClarification, "decided 2026-12-03: known deviations, not open questions");
        }
        plan.Cases.Count(c => c.Edits.Priority == "P1").Should().Be(cases.Values.Count(c => c.GetProperty("priority").GetString() == "P1"));
        plan.Cases.Count(c => c.Edits.Comments?.Contains("Kjent avvik: ") == true).Should().Be(12);
        plan.Cases.Should().OnlyContain(c => ScenarioPlanning.OriginalIsNorwegian(c), "every case is written in Norwegian");
    }

    [Fact]
    public async Task A_permanent_plan_only_gains_cases_it_never_had_and_keeps_tester_edits_and_removals()
    {
        var project = await ImportApplicationAsync("import-topup", "topup-app", "Topup.zip");
        await using var db = Context();
        var x = Services(db);
        PermanentTestCase Case(string id) => new()
        {
            Id = id, Title = "Tittel " + id, Priority = "P2", Purpose = "Formål " + id, Preconditions = ["Forutsetning"], TestData = "Data", Evidence = "Bevis",
            Steps = [new PermanentTestStep("Gjør noe", "Noe skjer")],
        };
        var v1 = new PermanentTestPlanDefinition
        {
            Key = "topup-test", ApplicationKey = "topup-app", ApplicationName = "Topup", PlanName = "Topup", Description = ["Beskrivelse"],
            Groups = [new("suite:r:t1", "1. Gruppe", ["T-01", "T-02"])], Cases = [Case("T-01"), Case("T-02")],
        };
        var plan = await x.Plans.EnsurePermanentPlanAsync(v1, project, "topup-app", default);
        plan.Cases.Should().HaveCount(2);

        // A tester edits T-01 and removes T-02 (2026-12-08: status «Fjernet» with a reason; a case of a protected plan is never deleted).
        var t1 = plan.Cases.Single(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey] == "T-01");
        var t2 = plan.Cases.Single(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey] == "T-02").Source.ScenarioId;
        plan = await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = plan.PlanName, Suites = plan.Suites, ScenarioIds = [t1.Source.ScenarioId, t2],
            Cases = [new TestCaseHumanPart { ScenarioId = t1.Source.ScenarioId, SuiteId = t1.SuiteId, Edits = t1.Edits with { Purpose = "Endret av tester" } }],
        }, "tester", default);
        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, t2, TestCaseReviewState.Excluded, "Ikke relevant"), "tester", default);

        // A later definition adds T-03 in a new group: only T-03 is added; T-02 stays removed and T-01 keeps the tester's text.
        var v2 = v1 with { Groups = [.. v1.Groups, new("suite:r:t2", "2. Ny gruppe", ["T-03"])], Cases = [.. v1.Cases, Case("T-03")] };
        plan = await x.Plans.EnsurePermanentPlanAsync(v2, project, "topup-app", default);
        plan.Cases.Select(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey]).Should().Equal("T-01", "T-02", "T-03");
        plan.Cases.Single(c => c.Source.ScenarioId == t2).Review.Should().Be(TestCaseReviewState.Excluded, "T-02 stays removed");
        plan.Cases[0].Edits.Purpose.Should().Be("Endret av tester");
        plan.Suites.Select(s => s.Name).Should().Equal("1. Gruppe", "2. Ny gruppe");
        var again = await x.Plans.EnsurePermanentPlanAsync(v2, project, "topup-app", default);
        again.Revision.Should().Be(plan.Revision, "nothing left to add: the plan is not written again");
    }

    /// <summary>
    /// 2026-12-12 (DEF-D1 recovery): plans that an interrupted seeding gave empty duplicates (before 210030c3) are repaired on the next seeding pass.
    /// An empty duplicate only BirkNext wrote is deleted (seeded) or removed («Fjernet», protected); one a person edited is kept and listed; the
    /// complete case, the tester's other edits and the plan's history stay; a second pass changes nothing.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_interrupted_seedings_empty_duplicates_are_repaired_and_nothing_a_person_wrote_is_touched(bool protectedPlan)
    {
        var project = await ImportApplicationAsync($"import-dup-{protectedPlan}", $"dup-app-{protectedPlan}", "Dup.zip");
        await using var db = Context();
        var x = Services(db);
        PermanentTestCase Case(string id) => new()
        {
            Id = id, Title = "Tittel " + id, Priority = "P2", Purpose = "Formål " + id, Preconditions = ["Forutsetning"], TestData = "Data", Evidence = "Bevis",
            Steps = [new PermanentTestStep("Gjør noe", "Noe skjer")],
        };
        var definition = new PermanentTestPlanDefinition
        {
            Key = $"dup-test-{protectedPlan}", ApplicationKey = $"dup-app-{protectedPlan}", ApplicationName = "Dup", PlanName = "Dup", Description = ["Beskrivelse"],
            Protected = protectedPlan,
            Groups = [new("suite:r:d1", "1. Gruppe", ["US52881-UT01", "US52881-UT02", "US52881-UT03"])],
            Cases = [Case("US52881-UT01"), Case("US52881-UT02"), Case("US52881-UT03")],
        };
        var plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, definition.ApplicationKey, default);
        plan.Cases.Should().HaveCount(3);
        var complete = plan.Cases.Select(c => (c.Source.ScenarioId, c.Edits.Purpose)).ToList();

        // The state an interrupted seeding left before the fix: «+ Nytt testtilfelle» with the title only, for UT01 and UT02 a second time.
        foreach (var id in new[] { "US52881-UT01", "US52881-UT02" })
            plan = await x.Plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, Case(id).DisplayTitle, null, null, SuiteId: "suite:r:d1"),
                TestPlanSuggestionService.PermanentActor, default);
        plan.Cases.Should().HaveCount(5);
        // A person later edited the UT02 duplicate: it is theirs now and is never removed by BirkNext.
        var editedDup = plan.Cases.Last();
        plan = await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = plan.PlanName, Suites = plan.Suites, ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
            Cases = [new TestCaseHumanPart { ScenarioId = editedDup.Source.ScenarioId, SuiteId = editedDup.SuiteId, Edits = editedDup.Edits with { Purpose = "Skrevet av tester" } }],
        }, "tester", default);
        var emptyDup = plan.Cases[3].Source.ScenarioId;
        var revisionBefore = plan.Revision;

        // Next seeding pass (application start, repeated import, reimport): the repair runs.
        plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, definition.ApplicationKey, default);
        var repair = TestPlanSuggestionService.SeedingRepairs[definition.Key];
        repair.Removed.Should().ContainSingle().Which.Should().Contain("US52881-UT01").And.Contain(emptyDup);
        repair.KeptForReview.Should().ContainSingle().Which.Should().Contain("US52881-UT02").And.Contain("endret av en person");
        if (protectedPlan)
        {
            plan.Cases.Single(c => c.Source.ScenarioId == emptyDup).Review.Should().Be(TestCaseReviewState.Excluded, "a case of a protected plan is never deleted");
            plan.Cases.Single(c => c.Source.ScenarioId == emptyDup).ReviewHistory.Last().Rationale.Should().Contain("DEF-D1");
        }
        else plan.Cases.Should().NotContain(c => c.Source.ScenarioId == emptyDup, "the empty duplicate only BirkNext wrote is deleted");
        plan.Cases.Should().Contain(c => c.Source.ScenarioId == editedDup.Source.ScenarioId && c.Edits.Purpose == "Skrevet av tester");
        foreach (var (id, purpose) in complete) plan.Cases.Single(c => c.Source.ScenarioId == id).Edits.Purpose.Should().Be(purpose, "the complete cases are unchanged");
        plan.Revision.Should().BeGreaterThan(revisionBefore, "the repair is an ordinary new revision; earlier revisions keep the duplicate");

        var again = await x.Plans.EnsurePermanentPlanAsync(definition, project, definition.ApplicationKey, default);
        again.Revision.Should().Be(plan.Revision, "a repaired plan is not written again");
        again.Cases.Where(c => c.Review is not TestCaseReviewState.Excluded).Should().HaveCount(4, "3 complete cases + the duplicate a person edited");
    }

    /// <summary>The M2LB services as source project paths, optionally wrapped in one archive folder.</summary>
    private static List<string> M2lbProjects(string root = "") =>
        [.. new[] { "SkoleService", "AutorisasjonService", "MeldingsutvekslerReceiver", "PersonService", "HendelseService", "TjenesteService" }
            .Select(service => $"{root}{service}/src/M2LB.{service}.Api")];

    [Fact]
    public async Task The_tools_list_the_same_application_plans_as_Testplaner_for_a_newer_import()
    {
        // 2026-12-12 (final hardening): the seeded/protected plans belong to the import that created them (one per definition). A newer import of
        // the application lists them on Testplaner; the tools (API Quality Review's Automated testplans and «checked by API review», and the
        // write-backs that use the same list) must see them too.
        var first = await ImportApplicationAsync("import-m2lb-tools-a", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(first, null, true, default);
        var fromFirst = (await x.Plans.ApiTestPlansAsync(first, default)).Select(p => p.PlanId).ToList();
        fromFirst.Should().NotBeEmpty("M2LB's seeded plans have API Quality Review cases");

        var second = await ImportApplicationAsync("import-m2lb-tools-b", M2lb, "M2LB (2).zip");
        var listed = (await x.Plans.ProjectWorkspaceAsync(second, null, true, default)).Drafts.Select(d => d.Id).ToHashSet();
        var fromSecond = (await x.Plans.ApiTestPlansAsync(second, default)).Select(p => p.PlanId).ToList();
        fromSecond.Should().BeEquivalentTo(fromFirst, "the newer import's tools see the plans its Testplaner lists");
        fromSecond.Should().OnlyContain(id => listed.Contains(id));
        (await x.Plans.ApiReviewCheckedPlansAsync(second, null, default)).Select(p => p.PlanId)
            .Should().BeEquivalentTo((await x.Plans.ApiReviewCheckedPlansAsync(first, null, default)).Select(p => p.PlanId));

        // An unrelated application's import sees none of them.
        var other = await ImportApplicationAsync("import-other-tools", "other-app", "Other.zip");
        await x.Plans.ProjectWorkspaceAsync(other, null, true, default);
        (await x.Plans.ApiTestPlansAsync(other, default)).Select(p => p.PlanId).Should().NotIntersectWith(fromFirst);
    }

    [Fact]
    public async Task M2LB_is_recognised_by_its_content_whatever_the_archive_is_called_and_keeps_one_plan_per_definition()
    {
        // First import under an unrelated name: the plans are created from the content (no «m2lb» anywhere in the name).
        var renamed = await ImportApplicationAsync("import-kildekode", "kildekode", "Kildekode.zip", M2lbProjects());
        await using var db = Context();
        var x = Services(db);
        var first = await x.Plans.ProjectWorkspaceAsync(renamed, null, true, default);
        first.Drafts.Where(d => d.Permanent).Select(d => d.PlanName).Should().BeEquivalentTo(["M03 – Manuell integrasjonstest", "M2LB – Admin – Manuell funksjons- og tilgangstest",
            "M2LB – Ytelsestest", "M2LB – Sikkerhetstest", "M2LB – Personverntest", "M2LB – Universell utforming (WCAG 2.1 AA)",
            // 2026-12-07: the technical twin of the Admin plan (its API check moved out of ADM-02).
            "M2LB – Admin – Teknisk funksjons- og tilgangstest"]);

        // A later import named «M2LB.zip», and one wrapped in a folder under yet another name: the SAME plans are listed, none is created again.
        var named = await ImportApplicationAsync("import-m2lb-named", M2lb, "M2LB.zip");
        var wrapped = await ImportApplicationAsync("import-wrapped", "m2lb-main-2026", "m2lb-main-2026.zip", M2lbProjects("m2lb-main/"));
        var ids = first.Drafts.Where(d => d.Permanent).Select(d => d.Id).ToList();
        foreach (var project in new[] { named, wrapped })
            (await x.Plans.ProjectWorkspaceAsync(project, null, true, default)).Drafts.Where(d => d.Permanent).Select(d => d.Id).Should().BeEquivalentTo(ids);
        (await db.TestPlanDrafts.IgnoreQueryFilters().CountAsync(r => r.ContentJson.Contains("permanentKey"))).Should().Be(7, "one plan per definition (M03, Admin, its technical twin and the four quality plans)");

        // Content that lacks one of the services is not M2LB.
        var partial = await ImportApplicationAsync("import-partial", "annet", "Annet.zip", M2lbProjects().Skip(1).ToList());
        (await x.Plans.ProjectWorkspaceAsync(partial, null, true, default)).Drafts.Should().NotContain(d => d.Permanent);
    }

    [Fact]
    public async Task An_empty_hand_made_plan_follows_its_application_to_a_newer_import()
    {
        var first = await ImportApplicationAsync("import-app-1", "app-x", "App.zip");
        await using var db = Context();
        var x = Services(db);
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = first, PlanName = "Håndlaget", AllowEmpty = true }, "tester", default);
        plan.ApplicationKey.Should().Be("app-x", "before 2026-12-03 an empty plan had no application and stayed with its import");
        var second = await ImportApplicationAsync("import-app-2", "app-x", "App (2).zip");
        (await x.Plans.ProjectWorkspaceAsync(second, null, true, default)).Drafts.Should().Contain(d => d.Id == plan.Id);
    }
}

/// <summary>A save request that changes one case's edits and keeps everything else as stored.</summary>
internal static class TestPlanSuggestionsTestRequests
{
    public static SaveTestPlanDraftRequest Save(TestPlanDraft plan, string caseId, TestCaseEdits edits) => new()
    {
        BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
        ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
        Cases = [.. plan.Cases.Select(c => new TestCaseHumanPart
        {
            ScenarioId = c.Source.ScenarioId, SuiteId = c.SuiteId, Edits = c.Source.ScenarioId == caseId ? edits : c.Edits, Risk = c.Risk,
            TestDataAssetIds = [.. c.TestData.Select(d => d.AssetId)],
        })],
    };
}
