using System.Runtime.CompilerServices;
using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Seeded test plans (2026-12-04): the two Renovate plans for M2LB (US 51518 M2LB.Common and US 52393 the school-attendance modules) are created
/// automatically once per application, like the protected plans, but are ordinary plans afterwards — they can be archived and deleted, are not
/// created again while they exist, and are not marked protected. The expected content is read from the definition files (raw JSON).
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static readonly string[] SeededKeys = ["m2lb-common-renovate", "m2lb-renovate-skolenaervaer", "m2lb-iterasjon-14",
        // 2026-12-06: the seeded Kode 6/7 and Skolenærvær API testplans (Technical / Manual).
        "m2lb-kode67-api-ende-til-ende", "m2lb-kode67-manuell", "m2lb-skolenaervaer-api-ende-til-ende", "m2lb-skolenaervaer-meldingsflyt-manuell",
        // 2026-12-09: US 52854 GraphQL exposure (only what the developer tests do not cover).
        "m2lb-graphql-eksponering",
        // 2026-12-09: US 52881 code mappings, run automatically in API Quality Review.
        "m2lb-us52881-kodemappinger",
        // 2026-12-10: US 51990 Skoletjeneste, run automatically in API Quality Review for QA children Ajay Barn Anand and Barn fire Anand.
        "m2lb-us51990-skoletjeneste",
        // 2026-12-11: security scanning in the pipelines (MSDO, Trivy before push, nightly rescan), judged by Pipeline Review.
        "m2lb-pipeline-sikkerhetsskanning"];

    private static JsonElement PlanFile(string key, [CallerFilePath] string here = "")
    {
        var backend = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(backend, "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans", key + ".json"))).RootElement.Clone();
    }

    private static async Task<List<TestPlanDraft>> SeededPlansAsync(BirkNext.Api.Data.AppDbContext db) =>
        [.. (await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains("seedKey")).ToListAsync())
            .Select(r => JsonSerializer.Deserialize<TestPlanDraft>(r.ContentJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!)];

    [Fact]
    public void The_Renovate_plan_definitions_are_seeded_not_protected_and_valid()
    {
        foreach (var key in SeededKeys)
        {
            var definition = PermanentTestPlans.All.Single(d => d.Key == key);
            definition.Protected.Should().BeFalse(key);
            definition.ApplicationKey.Should().Be(M2lb);
            PlanFile(key).GetProperty("protected").GetBoolean().Should().BeFalse();
        }
        PermanentTestPlans.All.Where(d => d.Protected).Select(d => d.Key).Should().BeEquivalentTo(["m03-manuell-integrasjonstest", "m2lb-admin-manuell-tilgangstest", "m2lb-admin-teknisk-tilgangstest",
            "m2lb-ytelsestest", "m2lb-sikkerhetstest", "m2lb-personverntest", "m2lb-universell-utforming"],
            "M03 and Admin stay protected; the four M2LB quality plans (2026-12-06) are protected like Admin");
        PermanentTestPlans.All.Single(d => d.Key == "m2lb-common-renovate").Cases.Select(c => c.Id).Should().Equal(
            "REN-01", "REN-02", "REN-03", "REN-04", "REN-05", "REN-06", "REN-07", "REN-08", "REN-09", "REN-10", "REN-11");
        PermanentTestPlans.All.Single(d => d.Key == "m2lb-renovate-skolenaervaer").Cases.Select(c => c.Id).Should().Equal("R52-01", "R52-02", "R52-03", "R52-07", "R52-04", "R52-05", "R52-06");
    }

    [Fact]
    public void Skolenaervaer_cross_service_cases_are_seeded_editable_manual_and_require_QA_MU()
    {
        var plan = PermanentTestPlans.All.Single(d => d.Key == "m2lb-skolenaervaer-meldingsflyt-manuell");
        plan.Protected.Should().BeFalse();
        plan.Kind.Should().Be(ScenarioTestKind.Manual);
        plan.Cases.Select(c => c.Id).Should().Equal("SN-MU-01", "SN-MU-02", "SN-MU-03");
        plan.Cases.SelectMany(c => c.Preconditions).Should().OnlyContain(p => p.Contains("QA/MU", StringComparison.Ordinal));
        plan.Cases.Should().OnlyContain(c => c.TestKind == ScenarioTestKind.Manual && c.ExecutionMethod == TestExecutionMethod.Manual);
        plan.Cases.Select(c => string.Join(' ', c.Title, c.Purpose, string.Join(' ', c.Steps.Select(s => s.Action + " " + s.Expected))))
            .Should().Contain(c => c.Contains("kvittering", StringComparison.OrdinalIgnoreCase) && c.Contains("ikke sendt flere ganger", StringComparison.OrdinalIgnoreCase))
            .And.Contain(c => c.Contains("slettet", StringComparison.OrdinalIgnoreCase) && c.Contains("feiler synlig", StringComparison.OrdinalIgnoreCase))
            .And.Contain(c => c.Contains("Feilmelding", StringComparison.OrdinalIgnoreCase) && c.Contains("riktig mottaker", StringComparison.OrdinalIgnoreCase));
        PlanFile("m2lb-skolenaervaer-meldingsflyt-manuell").GetProperty("protected").GetBoolean().Should().BeFalse();
    }

    /// <summary>2026-12-06 (user: «Are all of these really testplaner for Manual Testing?»): the Renovate plans check dependency updates, pipelines and
    /// versioning — Technical Testing's work, so they are tagged Teknisk; and a case without its own type in a Teknisk plan is Teknisk (before, every
    /// such case became Manuell, and the plan card said «Testtilfellene tilsier Manuell»).</summary>
    [Fact]
    public void The_Renovate_plans_are_Teknisk_and_untyped_cases_of_a_Teknisk_plan_are_Teknisk()
    {
        foreach (var key in new[] { "m2lb-common-renovate", "m2lb-renovate-skolenaervaer" })
            PermanentTestPlans.All.Single(d => d.Key == key).Kind.Should().Be(ScenarioTestKind.Technical, key);
        var i14 = PermanentTestPlans.All.Single(d => d.Key == "m2lb-iterasjon-14");
        var untyped = i14.Cases.First(c => c.TestKind is null);
        untyped.Edits(null, i14.Kind).TestKind.Should().Be(ScenarioTestKind.Technical);
        untyped.KindIn(ScenarioTestKind.Manual).Should().Be(ScenarioTestKind.Manual);
        untyped.KindIn(null).Should().Be(ScenarioTestKind.Manual, "an untagged plan's untyped case stays Manuell");
    }

    /// <summary>2026-12-06 (user chose to realign): a seeded case BirkNext created «Manuell» in a Teknisk plan before the fix is set to «Teknisk» on
    /// the next read — only when nobody edited it; a case a person edited keeps its type, and the realignment is recorded in the case's history.</summary>
    [Fact]
    public async Task Seeded_cases_BirkNext_created_Manuell_in_a_Teknisk_plan_are_realigned_unless_a_person_edited_them()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-realign", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var i14 = await x.Plans.DraftAsync((await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-iterasjon-14").Id, default);
        var untypedIds = PermanentTestPlans.All.Single(d => d.Key == "m2lb-iterasjon-14").Cases.Where(c => c.TestKind is null).Select(c => c.Id).ToHashSet();
        var targets = i14.Cases.Where(c => untypedIds.Any(id => c.EffectiveTitle.StartsWith(id + " ", StringComparison.Ordinal))).Take(2).ToList();
        targets.Should().HaveCount(2);
        targets.Should().OnlyContain(c => c.Edits.TestKind == ScenarioTestKind.Technical, "new seeds take the plan's Teknisk");

        // The state before the fix: BirkNext's own write made them «Manuell»; then a person edits the second one.
        async Task<TestPlanDraft> SetManual(TestPlanDraft plan, TestCaseDraft c, string actor) =>
            await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                ScenarioIds = [.. plan.Cases.Select(k => k.Source.ScenarioId)],
                Cases = [new TestCaseHumanPart { ScenarioId = c.Source.ScenarioId, SuiteId = c.SuiteId, Edits = c.Edits with { TestKind = ScenarioTestKind.Manual } }],
            }, actor, default);
        i14 = await SetManual(i14, targets[0], TestPlanSuggestionService.PermanentActor);
        i14 = await SetManual(i14, i14.Cases.Single(c => c.Source.ScenarioId == targets[1].Source.ScenarioId), "tester");

        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var after = await x.Plans.DraftAsync(i14.Id, default);
        var first = after.Cases.Single(c => c.Source.ScenarioId == targets[0].Source.ScenarioId);
        first.Edits.TestKind.Should().Be(ScenarioTestKind.Technical, "BirkNext's own «Manuell» is realigned");
        first.EditHistory.Last().Fields.Should().ContainSingle(f => f.Contains("Manuell → Teknisk"));
        after.Cases.Single(c => c.Source.ScenarioId == targets[1].Source.ScenarioId).Edits.TestKind.Should().Be(ScenarioTestKind.Manual, "a person's edit is kept");

        var revision = after.Revision;
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        (await x.Plans.DraftAsync(i14.Id, default)).Revision.Should().Be(revision, "nothing is written once aligned");
    }

    /// <summary>2026-12-07 (user: «what about this message: Hindring for testplanen: Testbarna og saksbehandlerne må finnes i målmiljøet …»):
    /// test data and users the tester checks before starting are a prerequisite in the description, never a hindrance on every case.</summary>
    [Theory]
    [InlineData("m2lb-kode67-manuell")]
    [InlineData("m2lb-kode67-api-ende-til-ende")]
    public void The_Kode_6_7_plans_state_their_test_data_as_a_prerequisite_not_a_hindrance(string key)
    {
        var d = PermanentTestPlans.All.Single(p => p.Key == key);
        d.BlockedBy.Should().BeNull();
        string.Join(" ", d.Description).Should().Contain("Før du starter").And.Contain("kode67");
    }

    /// <summary>
    /// Iteration 14 (2026-12-04): one seeded plan, in Norwegian, for every scenario of the iteration that was handed over — US 52582 (AC 1–7),
    /// US 52747, bugs 52361, 52363 and 52365 — each case with detailed steps and an expected result per step.
    /// </summary>
    [Fact]
    public void The_Iteration_14_plan_is_seeded_Norwegian_and_covers_every_story_and_bug()
    {
        var d = PermanentTestPlans.All.Single(p => p.Key == "m2lb-iterasjon-14");
        (d.Protected, d.ApplicationKey, d.PlanName).Should().Be((false, M2lb, "M2LB – Iterasjon 14"));
        // Test data and users are checked before starting, not a blocker: BlockedBy would mark every case «Blokkert av forutsetning».
        d.BlockedBy.Should().BeNull();
        string.Join(" ", d.Description).Should().Contain("Før du starter");
        d.Cases.Select(c => c.Id).Should().BeEquivalentTo(Enumerable.Range(1, 17).Select(i => $"I14-{i:00}"));
        d.Groups.SelectMany(g => g.Cases).Should().BeEquivalentTo(d.Cases.Select(c => c.Id), "every case is in exactly one group");
        foreach (var work in new[] { "US 52582", "US 52747", "Bug 52361", "Bug 52363", "Bug 52365" })
            d.Groups.Should().Contain(g => g.Name.Contains(work, StringComparison.Ordinal), work);
        d.Cases.Should().OnlyContain(c => c.Steps.Count >= 3 && c.Steps.All(s => s.Action.Length > 0 && s.Expected.Length > 0) && c.Purpose.Length > 0);
        string.Join(" ", d.Description).Should().Contain("Local HTTPS proxy").And.Contain("Ikke stopp proxyen");
        d.Cases.SelectMany(c => c.Steps).Should().Contain(s => s.Action.Contains("«Resend with changes»", StringComparison.Ordinal));
        // 2026-12-04: every acceptance scenario of the two specifications behind US 52582 and US 52747 is verified by a case («Kildegrunnlag»).
        var covered = d.Cases.SelectMany(c => c.Sources).Where(s => s.Ac is not null).Select(s => $"{s.Specification}|{s.Story}|{s.Ac}").ToHashSet();
        foreach (var (spec, story, count) in new[] { ("specs/003-birkid-partial-search/spec.md", "US1", 5), ("specs/003-birkid-partial-search/spec.md", "US2", 3),
                     ("specs/003-birkid-partial-search/spec.md", "US3", 4), ("specs/004-search-barn-tiered-detail/spec.md", "US1", 5),
                     ("specs/004-search-barn-tiered-detail/spec.md", "US2", 5), ("specs/004-search-barn-tiered-detail/spec.md", "US3", 3),
                     ("specs/004-search-barn-tiered-detail/spec.md", "US4", 4) })
            foreach (var ac in Enumerable.Range(1, count)) covered.Should().Contain($"{spec}|{story}|{ac}");
        // The test users are named per case, and the M2LB steps come before the one evidence step in BirkNext.
        d.Cases.Should().OnlyContain(c => c.Roles != null && c.Roles.Length > 0);
        string.Join(" ", d.Description).Should().Contain("Bruker A").And.Contain("ViewGradertBarn").And.Contain("Test Data «i14-barn»");
        foreach (var c in d.Cases.Where(c => c.Steps.Any(s => s.Action.StartsWith("Bevis i BirkNext", StringComparison.Ordinal))))
            c.Steps.FindIndex(s => s.Action.StartsWith("Bevis i BirkNext", StringComparison.Ordinal)).Should().BeGreaterThan(0, c.Id);
        d.Cases.Count(c => c.Steps.Any(s => s.Action.StartsWith("Bevis i BirkNext", StringComparison.Ordinal))).Should().BeGreaterThanOrEqualTo(15);
        d.Cases.Where(c => c.Id != "I14-13").Should().OnlyContain(c => c.TestLevel == null, "the group says Integration; no single-page search is «Ende til ende»");
        d.Groups.Should().OnlyContain(g => g.TestLevel == ScenarioTestLevel.Integration);
    }

    [Fact]
    public async Task The_Renovate_plans_are_seeded_once_for_M2LB_with_the_Seeded_mark_and_their_cases()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);

        var workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        var seeded = await SeededPlansAsync(db);
        seeded.Select(p => p.SeedKey).Should().BeEquivalentTo(SeededKeys, "one plan per definition, never a second one");
        seeded.Should().OnlyContain(p => p.PermanentKey == null, "a seeded plan is not protected");
        foreach (var key in SeededKeys)
        {
            var file = PlanFile(key);
            var plan = seeded.Single(p => p.SeedKey == key);
            var summary = workspace.Drafts.Single(d => d.Id == plan.Id);
            (summary.PlanName, summary.Seeded, summary.Permanent, summary.Cases).Should().Be((file.GetProperty("planName").GetString(), true, false, file.GetProperty("cases").GetArrayLength()));
            plan.Suites.Select(s => s.Name).Should().Equal(file.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
            plan.DeliveryLabel.Should().Be(file.GetProperty("deliveryLabel").GetString());
        }
        // The open question about automerge for MAJOR updates starts the case as «Må avklares».
        var common = await x.Plans.DraftAsync(seeded.Single(p => p.SeedKey == "m2lb-common-renovate").Id, default);
        common.Cases.Single(c => c.Edits.Title!.StartsWith("REN-06", StringComparison.Ordinal)).Review.Should().Be(TestCaseReviewState.NeedsClarification);
    }

    [Fact]
    public async Task A_seeded_plan_can_be_archived_and_deleted_and_is_not_seeded_again()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-life", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var seeded = await SeededPlansAsync(db);
        var common = await x.Plans.DraftAsync(seeded.Single(p => p.SeedKey == "m2lb-common-renovate").Id, default);
        var schools = await x.Plans.DraftAsync(seeded.Single(p => p.SeedKey == "m2lb-renovate-skolenaervaer").Id, default);

        var copy = await x.Plans.DuplicateAsync(common.Id, new DuplicatePlanRequest("Renovate – kopi", null, null), "tester", default);
        copy.SeedKey.Should().BeNull("a copy is an ordinary plan");
        common = await x.Plans.DraftAsync(common.Id, default);
        await x.Plans.ArchiveAsync(common.Id, new TestPlanLifecycleRequest(common.Revision), "tester", default);
        // Only an archived plan can be deleted.
        await x.Plans.ArchiveAsync(schools.Id, new TestPlanLifecycleRequest(schools.Revision), "tester", default);
        schools = await x.Plans.DraftAsync(schools.Id, default);
        await x.Plans.DeleteAsync(schools.Id, new DeleteTestPlanRequest(schools.Revision, schools.PlanName), "tester", default);

        var after = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        after.Drafts.Where(d => d.Seeded).Select(d => d.PlanName).Should().BeEquivalentTo(["M2LB – Iterasjon 14", "Kode 6/7 – API-kall ende til ende", "Kode 6/7 – manuell test i M2LB", "Skolenærvær – API-kall ende til ende", "Skolenærvær – manuell meldingsflyt",
            "US 52854 – GraphQL-eksponering utenfor Local", "US 52881 – kodemappinger via API Quality Review", "US 51990 – Skoletjeneste via API Quality Review",
            "M2LB – Sikkerhetsskanning i pipelines (MSDO, Trivy, nattlig rescan)"],
            "an archived or deleted seeded plan is not brought back");
        (await SeededPlansAsync(db)).Should().HaveCount(SeededKeys.Length, "nothing is created again");
    }

    /// <summary>
    /// Testplan tags (2026-12-04): Iterasjon 14 starts tagged Teknisk (its definition says so), the Renovate plans too (2026-12-06; before, untagged = Manual). A tester
    /// changes the tag at the revision they saw, it is recorded, and seeding again never overwrites it.
    /// </summary>
    [Fact]
    public async Task Iteration_14_starts_tagged_technical_and_a_testers_tag_is_kept()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-kind", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        var ws = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        ws.Drafts.Single(d => d.PlanName == "M2LB – Iterasjon 14").Kind.Should().Be(ScenarioTestKind.Technical);
        ws.Drafts.Where(d => d.PlanName.Contains("Renovate")).Should().OnlyContain(d => d.Kind == ScenarioTestKind.Technical, "2026-12-06: Renovate is Teknisk");

        var i14 = await x.Plans.DraftAsync((await SeededPlansAsync(db)).Single(p => p.SeedKey == "m2lb-iterasjon-14").Id, default);
        var stale = () => x.Plans.SetKindAsync(i14.Id, new TestPlanKindRequest(i14.Revision - 1, ScenarioTestKind.Both), "tester", default);
        await stale.Should().ThrowAsync<Exception>("a tag is set at the revision the tester saw");
        var tagged = await x.Plans.SetKindAsync(i14.Id, new TestPlanKindRequest(i14.Revision, ScenarioTestKind.Both), "tester", default);
        (tagged.Kind, tagged.Revision).Should().Be((ScenarioTestKind.Both, i14.Revision + 1));

        var again = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        again.Drafts.Single(d => d.PlanName == "M2LB – Iterasjon 14").Kind.Should().Be(ScenarioTestKind.Both, "seeding again keeps the tester's tag");
    }

    /// <summary>
    /// 2026-12-09 (user: «automatisert and verktøy … for Renovate we can choose automated and Dependency Review as tool»): a plan's automation is its own
    /// mark. The Renovate plans start Automatisert with Dependency Review and US 52881 with API Quality Review; a tester changes it at the revision they
    /// saw (no tool = refused), and seeding again keeps the tester's choice, also «not automated».
    /// </summary>
    [Fact]
    public async Task Seeded_plans_declare_their_automation_and_a_testers_choice_is_kept()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-automation", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        var ws = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        ws.Drafts.Where(d => d.PlanName.Contains("Renovate")).Should().NotBeEmpty().And.OnlyContain(d => d.Automation != null && d.Automation.Automated && d.Automation.Tools.SequenceEqual(new[] { "Dependency Review" }));
        ws.Drafts.Single(d => d.SeedKey == "m2lb-us52881-kodemappinger").Automation!.Tools.Should().Equal("API Quality Review");
        ws.Drafts.Single(d => d.SeedKey == "m2lb-iterasjon-14").Automation.Should().BeNull("a plan that declares nothing is not automated");

        var plan = ws.Drafts.Single(d => d.SeedKey == "m2lb-common-renovate");
        var stale = () => x.Plans.SetAutomationAsync(plan.Id, new TestPlanAutomationRequest(plan.Revision - 1, false, []), "tester", default);
        await stale.Should().ThrowAsync<Exception>();
        var noTool = () => x.Plans.SetAutomationAsync(plan.Id, new TestPlanAutomationRequest(plan.Revision, true, ["  "]), "tester", default);
        await noTool.Should().ThrowAsync<ArgumentException>();
        var off = await x.Plans.SetAutomationAsync(plan.Id, new TestPlanAutomationRequest(plan.Revision, false, []), "tester", default);
        (off.Automation!.Automated, off.Revision).Should().Be((false, plan.Revision + 1));

        var again = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        again.Drafts.Single(d => d.SeedKey == "m2lb-common-renovate").Automation!.Automated.Should().BeFalse("seeding again keeps the tester's choice");
    }

    [Fact]
    public async Task Existing_seeded_plans_backfill_missing_technical_values_but_keep_tester_edits()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-technical-backfill", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        var workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var plan = await x.Plans.DraftAsync(workspace.Drafts.Single(d => d.SeedKey == "m2lb-pipeline-sikkerhetsskanning").Id, default);
        var definition = PermanentTestPlans.All.Single(d => d.Key == plan.SeedKey);
        var targets = new[] { (Id: "SEC-01", Actor: TestPlanSuggestionService.PermanentActor), (Id: "SEC-02", Actor: "tester") };
        foreach (var target in targets)
        {
            var testCase = plan.Cases.Single(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) == target.Id);
            var values = new Dictionary<string, string>(testCase.Edits.TemplateValues ?? [], StringComparer.Ordinal);
            values.Remove(TechnicalCaseTemplates.Prefix + "pipeline-review-checks");
            await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
                Cases = [new TestCaseHumanPart { ScenarioId = testCase.Source.ScenarioId, SuiteId = testCase.SuiteId, Edits = testCase.Edits with { TemplateValues = values } }],
            }, target.Actor, default);
            plan = await x.Plans.DraftAsync(plan.Id, default);
        }

        // Simulate a process interrupted after it added the case title but before it saved the definition's steps.
        var interrupted = plan.Cases.Single(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) == "SEC-03");
        await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
            ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
            Cases = [new TestCaseHumanPart { ScenarioId = interrupted.Source.ScenarioId, SuiteId = interrupted.SuiteId, Edits = interrupted.Edits with { Steps = [], StepExpected = [] } }],
        }, TestPlanSuggestionService.PermanentActor, default);

        workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        plan = await x.Plans.DraftAsync(workspace.Drafts.Single(d => d.SeedKey == "m2lb-pipeline-sikkerhetsskanning").Id, default);
        var expected = definition.Cases.Single(c => c.Id == "SEC-01").Technical!["pipeline-review-checks"];
        plan.Cases.Single(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) == "SEC-01")
            .Edits.TemplateValues!.GetValueOrDefault(TechnicalCaseTemplates.Prefix + "pipeline-review-checks").Should().Be(expected);
        plan.Cases.Single(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) == "SEC-02")
            .Edits.TemplateValues!.Should().NotContainKey(TechnicalCaseTemplates.Prefix + "pipeline-review-checks", "a tester's edit is respected");
        var expectedSteps = definition.Cases.Single(c => c.Id == "SEC-03").Steps.Count;
        plan.Cases.Single(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) == "SEC-03")
            .EffectiveSteps.Should().HaveCount(expectedSteps, "BirkNext's interrupted seed content is restored");
    }

    /// <summary>
    /// «Hent på nytt fra BirkNext» (2026-12-04): a deleted seeded plan comes back as a fresh copy on request; the deleted one stays deleted and no
    /// longer counts as the definition's plan. Refused while the plan is active or archived, and for a protected definition.
    /// </summary>
    [Fact]
    public async Task A_deleted_seeded_plan_can_be_fetched_again_from_BirkNext()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-refetch", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        const string key = "m2lb-renovate-skolenaervaer";
        var original = await x.Plans.DraftAsync((await SeededPlansAsync(db)).Single(p => p.SeedKey == key).Id, default);

        (await x.Plans.SeededPlansAsync(project, default)).Single(s => s.Key == key).State.Should().Be(SeededPlanLifecycle.Active);
        (await FluentActions.Awaiting(() => x.Plans.RefetchSeededPlanAsync(project, key, "tester", default)).Should().ThrowAsync<TestPlanException>())
            .Which.Code.Should().Be("seed-exists");

        await x.Plans.ArchiveAsync(original.Id, new TestPlanLifecycleRequest(original.Revision), "tester", default);
        (await x.Plans.SeededPlansAsync(project, default)).Single(s => s.Key == key).State.Should().Be(SeededPlanLifecycle.Archived);
        (await FluentActions.Awaiting(() => x.Plans.RefetchSeededPlanAsync(project, key, "tester", default)).Should().ThrowAsync<TestPlanException>())
            .Which.Message.Should().Contain("Gjenopprett");

        original = await x.Plans.DraftAsync(original.Id, default);
        await x.Plans.DeleteAsync(original.Id, new DeleteTestPlanRequest(original.Revision, original.PlanName), "tester", default);
        (await x.Plans.SeededPlansAsync(project, default)).Single(s => s.Key == key).State.Should().Be(SeededPlanLifecycle.Deleted);

        var fresh = await x.Plans.RefetchSeededPlanAsync(project, key, "tester", default);
        fresh.Id.Should().NotBe(original.Id);
        (fresh.SeedKey, fresh.PlanName, fresh.Cases.Count).Should().Be((key, original.PlanName, PlanFile(key).GetProperty("cases").GetArrayLength()));
        (await x.Plans.SeededPlansAsync(project, default)).Single(s => s.Key == key).State.Should().Be(SeededPlanLifecycle.Active);
        var all = await SeededPlansAsync(db);
        all.Where(p => p.SeedKey == key).Select(p => p.Id).Should().Equal([fresh.Id], "the deleted copy no longer counts as the seeded plan");
        var workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        workspace.Drafts.Should().ContainSingle(d => d.Id == fresh.Id && d.Seeded);
        workspace.Drafts.Should().NotContain(d => d.Id == original.Id, "the deleted copy stays deleted");

        (await FluentActions.Awaiting(() => x.Plans.RefetchSeededPlanAsync(project, "m03-manuell-integrasjonstest", "tester", default)).Should().ThrowAsync<TestPlanException>())
            .Which.Code.Should().Be("seed-protected");
        (await FluentActions.Awaiting(() => x.Plans.RefetchSeededPlanAsync(project, "finnes-ikke", "tester", default)).Should().ThrowAsync<TestPlanException>())
            .Which.Code.Should().Be("seed-unknown");
    }

    /// <summary>
    /// 2026-12-09 (user: «roll back only seeded data, not manually added data (example testplan)»): «Tilbakestill til BirkNext-standard» gives
    /// BirkNext's cases their original content, takes a removed one back in, and keeps the tester's own case and the plan's name as they are.
    /// </summary>
    [Fact]
    public async Task Reset_to_default_rolls_back_only_BirkNexts_cases_and_keeps_the_testers_own()
    {
        var project = await ImportApplicationAsync("import-reset-default", "reset-app", "Reset.zip");
        await using var db = Context();
        var x = Services(db);
        PermanentTestCase Case(string id) => new()
        {
            Id = id, Title = "Tittel " + id, Priority = "P2", Purpose = "Formål " + id, Preconditions = ["Forutsetning"], TestData = "Data", Evidence = "Bevis",
            Steps = [new PermanentTestStep("Gjør noe", "Noe skjer")],
        };
        var d = new PermanentTestPlanDefinition
        {
            Key = "reset-test", ApplicationKey = "reset-app", ApplicationName = "Reset", PlanName = "Reset", Description = ["Beskrivelse"], Protected = false,
            Groups = [new("suite:r:g1", "1. Gruppe", ["R-01", "R-02"])], Cases = [Case("R-01"), Case("R-02")],
        };
        var plan = await x.Plans.EnsurePermanentPlanAsync(d, project, "reset-app", default);
        var r1 = plan.Cases.Single(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey] == "R-01");
        var r2 = plan.Cases.Single(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey] == "R-02").Source.ScenarioId;
        plan = await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = "Vårt navn", Suites = plan.Suites, ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
            Cases = [new TestCaseHumanPart { ScenarioId = r1.Source.ScenarioId, SuiteId = r1.SuiteId, Edits = r1.Edits with { Purpose = "Endret av tester" } }],
        }, "tester", default);
        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, r2, TestCaseReviewState.Excluded, "Ikke relevant"), "tester", default);
        plan = await x.Plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, "Vår egen sjekk", "Eget formål", null, TestKind: ScenarioTestKind.Manual), "tester", default);
        var own = plan.Cases.Single(c => c.Edits.Title == "Vår egen sjekk" || c.Generated.Title == "Vår egen sjekk").Source.ScenarioId;

        var stale = () => x.Plans.ResetToDefaultAsync(plan.Id, new TestPlanLifecycleRequest(plan.Revision - 1), "tester", d, default);
        await stale.Should().ThrowAsync<Exception>();
        var result = await x.Plans.ResetToDefaultAsync(plan.Id, new TestPlanLifecycleRequest(plan.Revision), "tester", d, default);

        (result.Reset, result.Restored, result.Kept).Should().Be((2, 1, 1));
        result.Plan.Cases.Single(c => c.Source.ScenarioId == r1.Source.ScenarioId).Edits.Purpose.Should().Be("Formål R-01", "BirkNext's case is rolled back");
        result.Plan.Cases.Single(c => c.Source.ScenarioId == r2).Review.Should().NotBe(TestCaseReviewState.Excluded, "a removed BirkNext case is taken back in");
        result.Plan.Cases.Should().Contain(c => c.Source.ScenarioId == own, "the tester's own case is kept");
        result.Plan.PlanName.Should().Be("Vårt navn", "only the cases are rolled back");
    }

    [Fact]
    public async Task Reset_to_default_is_refused_for_an_ordinary_plan()
    {
        var project = await ImportApplicationAsync("import-reset-ordinary", "reset-ordinary", "Ordinary.zip");
        await using var db = Context();
        var x = Services(db);
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = project, PlanName = "Vanlig", AllowEmpty = true, CreationRequestId = "reset-ordinary" }, "tester", default);
        (await FluentActions.Awaiting(() => x.Plans.ResetToDefaultAsync(plan.Id, new TestPlanLifecycleRequest(plan.Revision), "tester", default))
            .Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("not-seeded");
    }
}
