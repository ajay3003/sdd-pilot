using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Shared test plans (2026-12-04): A shares an ordinary plan (every save writes it to the folder); B imports it into one of B's projects as a
/// read-only copy («Delt av …»), executes it, and takes newer versions — B's results stay. The import window says which projects hold the plan's
/// scenarios, what comes with it and what not, and for an update what is replaced and what is kept. Scenarios B's source version lacks are imported
/// and said to be missing in B's project. Another installation is simulated with a file whose key, plan id and owner are another tester's.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    /// <summary>A's plan as another tester's file: another share key, plan id and owner (as if written by another BirkNext).</summary>
    private static string AsColleague(string json, string owner = "Kari", Func<TestPlanDraft, TestPlanDraft>? change = null, int? revision = null)
    {
        var (file, problem) = TestPlanSuggestionService.ParseSharedFile(json);
        problem.Should().BeNull();
        var plan = file!.Plan! with { Id = Guid.Parse("11111111-2222-3333-4444-555555555555") };
        return JsonSerializer.Serialize(file with
        {
            ShareKey = "aaaabbbbccccddddeeeeffff00001111", Owner = owner, Revision = revision ?? file.Revision, Plan = change is null ? plan : change(plan),
        }, TestPlanSuggestionEngine.Json);
    }

    [Fact]
    public async Task A_shared_plan_is_imported_read_only_into_a_chosen_project_and_updated_with_B_s_results_kept()
    {
        var (sharing, folder) = SharingIn(user: "Anna");
        var s1 = await ImportAsync("imp1", "m2lb.zip", "content-1", Spec(A, B, C), DateTimeOffset.UtcNow.AddMinutes(-5));
        await using var db = Context();
        var x = Services(db, sharing: sharing);
        var d1 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:imp1", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:imp1", PlanName = "Sprint 12", DiscoveryId = d1.DiscoveryId, CandidateIds = [.. Scenarios(d1).Select(c => c.CandidateId)] }, "anna", default);

        // A shares: the whole plan is written at once, named after the plan.
        var shared = await x.Plans.SetSharingAsync(plan.Id, new ShareTestPlanRequest(plan.Revision, true), "anna", default);
        shared.Published!.Owner.Should().Be("Anna");
        shared.SharedExport!.Written.Should().BeTrue(shared.SharedExport.Problem);
        Path.GetFileName(shared.SharedExport.Path!).Should().StartWith("testplan-sprint-12-");
        var ownFile = File.ReadAllText(shared.SharedExport.Path!);
        (await x.Plans.SharingViewAsync(sharing, default)).Files.Single().LocalState.Should().Be("own");
        var refusedOwn = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(ownFile, null, null, Apply: true), "anna", default);
        refusedOwn.Problem.Should().Contain("din egen delte testplan");

        // B's BirkNext: an import of the same application without scenario C.
        await ImportAsync("imp2", "m2lb-b.zip", "content-2", Spec(A, B), DateTimeOffset.UtcNow);
        var colleague = AsColleague(ownFile);
        var preview = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(colleague, null, null, Apply: false), "bjorn", default);
        preview.Problem.Should().BeNull();
        (preview.Owner, preview.PlanName, preview.Cases, preview.ExistingPlanId).Should().Be(("Kari", "Sprint 12", 3, (Guid?)null));
        preview.Projects.Select(p => (p.ProjectKey, p.ScenariosFound, p.ScenariosTotal, p.SameApplication)).Should().BeEquivalentTo(
            [("import:imp2", (int?)2, 3, true), ("import:imp1", (int?)3, 3, true)], "matched by scenario identity, whatever the archive is called");
        preview.Imported.Should().Contain(l => l.Contains("3 scenarioer med testtilfeller")).And.Contain(l => l.Contains("Status og statushistorikk"));
        preview.NotImported.Should().Contain(l => l.Contains("Testresultatene til Kari")).And.Contain(l => l.Contains("Skjermbilder")).And.Contain(l => l.Contains("kan ikke endres her"));
        preview.NotImported.Should().Contain(l => l.Contains("1 av testplanens scenarioer finnes ikke i"), "the recommended project lacks scenario C");
        (await db.TestPlanDrafts.CountAsync()).Should().Be(1, "a preview creates nothing");

        var applied = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(colleague, "testplan-kari.json", "import:imp2", Apply: true), "bjorn", default);
        applied.Applied.Should().BeTrue();
        var copy = await x.Plans.DraftAsync(applied.PlanId!.Value, default);
        (copy.ProjectKey, copy.SharedFrom!.Owner, copy.SharedFrom.Revision, copy.Published, copy.Cases.Count).Should().Be(("import:imp2", "Kari", shared.Revision, (PlanSharing?)null, 3));

        // Read-only here: content changes are refused; executing works.
        var save = () => x.Plans.SaveAndShareAsync(copy.Id, TestPlanSuggestionsTestRequests.Save(copy, copy.Cases[0].Source.ScenarioId, copy.Cases[0].Edits with { Priority = "P3" }), "bjorn", default);
        (await save.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("plan-shared");
        var execution = await x.Plans.ExecutionAsync(copy.Id, default);
        var occurrence = execution.Occurrences.First();
        await x.Plans.RecordResultAsync(copy.Id, new RecordScenarioResultRequest(occurrence.Key, ScenarioExecutionStatus.Passed, "OK hos Bjørn", null, null), "bjorn", default);

        // In B's project, the scenario B's source lacks is said to be missing there (not «removed»).
        var s2 = (await db.IqrSourceSnapshots.AsNoTracking().OrderByDescending(r => r.AnalyzedAt).FirstAsync()).Id;
        // One database stands for both installations here: B's own version is chosen as the analysis baseline, as B's BirkNext has only it.
        await x.Baselines.SelectBaselineAsync(Repository, s2, "bjorn", "B sin versjon", default);
        await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:imp2", SnapshotId = s2, MemberSnapshotIds = [s2] }, default);
        var flagged = await x.Plans.DraftAsync(copy.Id, default);
        flagged.Cases.Should().ContainSingle(c => c.SourceState == CaseSourceState.Removed, string.Join(" | ", flagged.Cases.Select(c => $"{c.SourceState}: {c.SourceStateReason}"))).Which.SourceStateReason.Should().StartWith("Finnes ikke i prosjektet ditt: Kari har dette scenarioet");

        // Kari saves a newer version: one case retitled, one removed. The preview says what changes and what stays; B's result stays.
        var retitled = copy.Cases[0].Source.ScenarioId;
        var gone = copy.Cases[2].Source.ScenarioId;
        var newer = AsColleague(ownFile, revision: shared.Revision + 4, change: p => p with
        {
            Cases = [.. p.Cases.Where(c => c.Source.ScenarioId != gone).Select(c => c.Source.ScenarioId == retitled ? c with { Edits = c.Edits with { Title = "Ny tittel fra Kari" } } : c)],
        });
        var update = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(newer, null, null, Apply: false), "bjorn", default);
        (update.ExistingPlanId, update.ExistingRevision, update.Unchanged).Should().Be((copy.Id, shared.Revision, 1));
        update.Changed.Should().ContainSingle().Which.Fields.Should().Contain("tittel");
        update.Removed.Should().ContainSingle().Which.CaseId.Should().Be(gone);
        update.Overwritten.Should().Contain(l => l.Contains($"versjon {shared.Revision + 4}"));
        update.Kept.Should().Contain(l => l.Contains("Testresultatene dine"));
        var updated = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(newer, null, null, Apply: true), "bjorn", default);
        updated.PlanId.Should().Be(copy.Id, "the same copy is updated, never a second one");
        var after = await x.Plans.DraftAsync(copy.Id, default);
        (after.SharedFrom!.Revision, after.Cases.Count, after.ProjectKey).Should().Be((shared.Revision + 4, 2, "import:imp2"));
        after.Cases.Single(c => c.Source.ScenarioId == retitled).EffectiveTitle.Should().Be("Ny tittel fra Kari");
        (await x.Plans.ExecutionAsync(copy.Id, default)).Occurrences.Single(o => o.Key == occurrence.Key).Latest!.Comment.Should().Be("OK hos Bjørn");

        // An older file is not taken in; a copy is the copier's own, editable plan.
        (await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(colleague, null, null, Apply: true), "bjorn", default)).Problem.Should().Contain("du har allerede versjon");
        var own = await x.Plans.DuplicateAsync(copy.Id, new DuplicatePlanRequest("Min kopi"), "bjorn", default);
        (own.SharedFrom, own.Published).Should().Be(((SharedPlanOrigin?)null, (PlanSharing?)null));

        // The folder listing tells B the state of each file.
        File.WriteAllText(Path.Combine(folder, "testplan-kari.json"), newer);
        var listing = (await x.Plans.SharingViewAsync(sharing, default)).Files;
        listing.Single(f => f.Name == "testplan-kari.json").Should().Match<ProtectedPlanShareFile>(f => f.Kind == "shared" && f.Owner == "Kari" && f.LocalState == "imported" && f.LocalPlanId == copy.Id);

        // A stops sharing: A's own file is removed; B's copy stays.
        var stopped = await x.Plans.SetSharingAsync(plan.Id, new ShareTestPlanRequest((await x.Plans.DraftAsync(plan.Id, default)).Revision, false), "anna", default);
        stopped.Published.Should().BeNull();
        File.Exists(shared.SharedExport.Path!).Should().BeFalse();
        (await x.Plans.DraftAsync(copy.Id, default)).SharedFrom.Should().NotBeNull();
    }

    [Fact]
    public async Task Testoversikt_shows_shared_copies_newer_versions_and_scenarios_missing_here()
    {
        var (sharing, folder) = SharingIn(user: "Anna");
        var s1 = await ImportAsync("imp1", "m2lb.zip", "content-1", Spec(A, B, C), DateTimeOffset.UtcNow.AddMinutes(-5));
        await using var db = Context();
        var x = Services(db, sharing: sharing);
        var d1 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:imp1", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = "import:imp1", PlanName = "Sprint 12", DiscoveryId = d1.DiscoveryId, CandidateIds = [.. Scenarios(d1).Select(c => c.CandidateId)] }, "anna", default);
        var shared = await x.Plans.SetSharingAsync(plan.Id, new ShareTestPlanRequest(plan.Revision, true), "anna", default);
        var ownFile = File.ReadAllText(shared.SharedExport!.Path!);
        await ImportAsync("imp2", "m2lb-b.zip", "content-2", Spec(A, B), DateTimeOffset.UtcNow);
        var colleague = AsColleague(ownFile);
        File.WriteAllText(Path.Combine(folder, "testplan-kari.json"), colleague);
        var copyId = (await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(null, "testplan-kari.json", "import:imp2", Apply: true), "bjorn", default)).PlanId!.Value;

        var overview = await x.Plans.OverviewAsync("import:imp2", default);
        var copy = overview.Plans.Single(p => p.Id == copyId);
        (copy.SharedBy, copy.SharedRevision, copy.NewerSharedRevision, copy.SharedMissing).Should().Be(("Kari", shared.Revision, (int?)null, (int?)1));
        overview.Plans.Single(p => p.Id == plan.Id).Published.Should().BeTrue("A's own plan of the same application, shared by A");

        File.WriteAllText(Path.Combine(folder, "testplan-kari.json"), AsColleague(ownFile, revision: shared.Revision + 2));
        (await x.Plans.OverviewAsync("import:imp2", default)).Plans.Single(p => p.Id == copyId).NewerSharedRevision.Should().Be(shared.Revision + 2);
        ManualTestingDashboard.Widgets.Select(w => w.Id).Should().Contain(["metric.sharedPlans", "metric.sharedUpdates", "metric.sharedMissing"]);
    }
}
