using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Sharing protected plans (2026-12-04): «Lagre» on M03/Admin writes the whole plan, in the plan-definition format, to the shared folder (one file per
/// plan and Windows user); a tester's new case gets the next stable id first. The file is imported elsewhere as a fallback: only cases the plan never
/// had are added, nothing existing changes, a removed case stays removed. The folder is never created, and ordinary plans are never written.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private (ProtectedPlanSharing Sharing, string Folder) SharingIn(bool createFolder = true, string user = "Ola Nordmann")
    {
        var folder = Path.Combine(_dir, "delt", "M2LB");
        if (createFolder) Directory.CreateDirectory(folder);
        return (new ProtectedPlanSharing(Path.Combine(_dir, "settings"), folder, () => user), folder);
    }

    private static PermanentTestPlanDefinition M03Definition => PermanentTestPlans.All.Single(d => d.Key == "m03-manuell-integrasjonstest");

    private async Task<TestPlanDraft> M03PlanAsync(Stack x, string importId)
    {
        var project = await ImportApplicationAsync(importId, M2lb, "M2LB.zip");
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        return (await x.Plans.PermanentPlanAsync("m03-manuell-integrasjonstest", default))!;
    }

    /// <summary>Adds a hand-written case to the first group and fills it, through the page's save (shared).</summary>
    private static async Task<TestPlanDraft> AddTesterCaseAsync(Stack x, TestPlanDraft plan, string title, bool complete = true)
    {
        var suite = plan.Suites[0].Id;
        var before = plan.Cases.Select(c => c.Source.ScenarioId).ToHashSet();
        plan = await x.Plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, title, "Formål for " + title, null, TestKind: ScenarioTestKind.Manual, SuiteId: suite), "tester", default);
        var added = plan.Cases.Single(c => !before.Contains(c.Source.ScenarioId));
        var edits = added.Edits with
        {
            Priority = "P2", Preconditions = "• Tilgang til testmiljøet", Steps = ["Send rapporten", "Kontroller kvitteringen"], StepExpected = ["Rapporten mottas", "Kvittering vises"],
            TestDataDescription = complete ? "Testskole 1" : null, ObservationMethod = complete ? "Dokumentasjon: Skjermbilde av kvitteringen" : null, EstimateMinutes = 20,
            Comments = "Notat fra tester",
        };
        return await x.Plans.SaveAndShareAsync(plan.Id, TestPlanSuggestionsTestRequests.Save(plan, added.Source.ScenarioId, edits), "tester", default);
    }

    [Fact]
    public async Task Saving_M03_writes_the_plan_file_and_gives_a_tester_case_the_next_stable_id()
    {
        var (sharing, folder) = SharingIn();
        await using var db = Context();
        var x = Services(db, sharing: sharing);
        var plan = await M03PlanAsync(x, "import-share-1");

        plan = await AddTesterCaseAsync(x, plan, "Rapport med vedlegg", complete: false);

        var status = plan.SharedExport!;
        status.Written.Should().BeTrue(status.Problem);
        status.Path.Should().Be(Path.Combine(folder, "m03-manuell-integrasjonstest.ola-nordmann.json"), "one file per plan and Windows user");
        status.NewIds.Should().Equal("MT-10");
        status.Warnings.Should().ContainSingle().Which.Should().Be("MT-10: mangler testdata", "2026-12-08: «Ta vare på» is optional");
        var mine = plan.Cases.Single(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) == "MT-10");
        mine.Edits.Title.Should().Be("MT-10 Rapport med vedlegg");
        plan.PermanentCases.Should().Contain("MT-10", "a case removed later is not added back by a release");
        var stored = await x.Plans.DraftAsync(plan.Id, default);
        stored.Revision.Should().Be(plan.Revision);
        stored.SharedExport.Should().BeNull("the share status is never stored with the plan");

        var (file, problem) = TestPlanSuggestionService.ParsePlanFile(File.ReadAllText(status.Path!));
        problem.Should().BeNull();
        file!.Key.Should().Be("m03-manuell-integrasjonstest");
        file.Cases.Select(c => c.Id).Should().BeEquivalentTo(["MT-01", "MT-02", "MT-03", "MT-04", "MT-05", "MT-06", "MT-07", "MT-08", "MT-09", "MT-10"]);
        file.Groups[0].Cases.Should().Equal([.. M03Definition.Groups[0].Cases, "MT-10"], "the new case is listed in its group, after the group's cases");
        // The untouched cases come back exactly as the repository's definition has them: the file can replace it, and a diff shows only real changes.
        var json = PermanentTestPlans.WriteJson;
        foreach (var original in M03Definition.Cases)
            JsonSerializer.Serialize(file.Cases.Single(c => c.Id == original.Id), json).Should().Be(JsonSerializer.Serialize(original, json), original.Id);
        file.Groups.Select(g => g.Id).Should().Equal(M03Definition.Groups.Select(g => g.Id));
        (file.ApplicationKey, file.BlockedBy).Should().Be((M03Definition.ApplicationKey, M03Definition.BlockedBy));
        file.SourceMarkers.Should().Equal(M03Definition.SourceMarkers);
        var added = file.Cases.Single(c => c.Id == "MT-10");
        (added.Title, added.Priority, added.EstimateMinutes, added.Comments).Should().Be(("Rapport med vedlegg", "P2", 20, "Notat fra tester"));
        added.Preconditions.Should().Equal("Tilgang til testmiljøet");
        added.Steps.Should().Equal(new PermanentTestStep("Send rapporten", "Rapporten mottas"), new PermanentTestStep("Kontroller kvitteringen", "Kvittering vises"));
        File.ReadAllText(status.Path!).Should().Contain("«").And.Contain("ø", "Norwegian text as written, not escaped");

        // A second save gives no new id and rewrites the same file.
        var again = await x.Plans.SaveAndShareAsync(plan.Id, TestPlanSuggestionsTestRequests.Save(plan, mine.Source.ScenarioId, mine.Edits with { TestDataDescription = "Testskole 2" }), "tester", default);
        again.SharedExport!.NewIds.Should().BeEmpty();
        Directory.GetFiles(folder).Should().ContainSingle();
        TestPlanSuggestionService.ParsePlanFile(File.ReadAllText(status.Path!)).Definition!.Cases.Single(c => c.Id == "MT-10").TestData.Should().Be("Testskole 2");
    }

    [Fact]
    public async Task A_missing_folder_is_reported_never_created_and_ordinary_plans_are_never_written()
    {
        var (sharing, folder) = SharingIn(createFolder: false);
        await using var db = Context();
        var x = Services(db, sharing: sharing);
        var plan = await M03PlanAsync(x, "import-share-2");

        var saved = await x.Plans.SaveAndShareAsync(plan.Id, TestPlanSuggestionsTestRequests.Save(plan, plan.Cases[0].Source.ScenarioId, plan.Cases[0].Edits with { Priority = "P2" }), "tester", default);
        saved.SharedExport!.Written.Should().BeFalse();
        saved.SharedExport.Problem.Should().Contain("finnes ikke").And.Contain("lagret i BirkNext");
        Directory.Exists(folder).Should().BeFalse("BirkNext never creates the shared folder");
        (await x.Plans.DraftAsync(plan.Id, default)).Cases[0].Edits.Priority.Should().Be("P2", "the plan is saved even when it cannot be shared");

        sharing.Save(new SaveProtectedPlanSharingRequest(""), "lead", DateTimeOffset.UtcNow).Should().BeNull();
        var off = await x.Plans.SaveAndShareAsync(saved.Id, TestPlanSuggestionsTestRequests.Save(saved, saved.Cases[0].Source.ScenarioId, saved.Cases[0].Edits), "tester", default);
        off.SharedExport!.Problem.Should().Contain("slått av");

        Directory.CreateDirectory(folder);
        sharing.Save(new SaveProtectedPlanSharingRequest(null), "lead", DateTimeOffset.UtcNow);
        var project = await ImportApplicationAsync("import-share-ordinary", "other-app", "Other.zip");
        var ordinary = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = project, PlanName = "Vanlig plan", AllowEmpty = true }, "tester", default);
        (await x.Plans.SaveAndShareAsync(ordinary.Id, new SaveTestPlanDraftRequest { BaseRevision = ordinary.Revision, PlanName = "Vanlig plan 2", Suites = ordinary.Suites }, "tester", default))
            .SharedExport.Should().BeNull();
        Directory.GetFiles(folder).Should().BeEmpty();
    }

    [Fact]
    public async Task Import_adds_only_cases_the_plan_never_had_and_keeps_everything_else()
    {
        var (sharing, folder) = SharingIn();
        await using var db = Context();
        var x = Services(db, sharing: sharing);
        var plan = await M03PlanAsync(x, "import-share-3");

        // A colleague's file: M03 as released plus MT-10 and MT-11 in a new group.
        PermanentTestCase New(string id, string title) => new()
        {
            Id = id, Title = title, Priority = "P1", Purpose = "Formål " + id, Preconditions = ["Forutsetning"], TestData = "Data", Evidence = "Bevis",
            Steps = [new PermanentTestStep("Gjør noe", "Noe skjer")],
        };
        var colleague = M03Definition with
        {
            Groups = [.. M03Definition.Groups, new PermanentTestGroup("suite:kollega", "6. Fra kollega", ["MT-10", "MT-11"])],
            Cases = [.. M03Definition.Cases, New("MT-10", "Kollegas første test"), New("MT-11", "Kollegas andre test")],
        };
        File.WriteAllText(Path.Combine(folder, "m03-manuell-integrasjonstest.kari.json"), JsonSerializer.Serialize(colleague, PermanentTestPlans.WriteJson));

        // The tester here already has MT-09 removed (2026-12-08: status «Fjernet»; a case of a protected plan is never deleted).
        var mt09 = plan.Cases.Single(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey] == "MT-09").Source.ScenarioId;
        var drop = () => x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
            ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId).Where(id => id != mt09)], Cases = [],
        }, "tester", default);
        (await drop.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("case-not-removable");
        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, mt09, TestCaseReviewState.Excluded, "Dekkes av MT-08"), "tester", default);

        var view = await x.Plans.SharingViewAsync(sharing, default);
        view.Files.Should().ContainSingle().Which.Should().Match<ProtectedPlanShareFile>(f => f.PlanKey == "m03-manuell-integrasjonstest" && f.Cases == 11 && f.Problem == null);

        var preview = await x.Plans.ImportProtectedAsync(new ImportProtectedPlanRequest(null, "m03-manuell-integrasjonstest.kari.json", Apply: false), "tester", default);
        preview.Applied.Should().BeFalse();
        preview.Added.Select(c => c.Id).Should().Equal("MT-10", "MT-11");
        preview.Skipped.Single(s => s.Id == "MT-09").Reason.Should().Contain("fjernet");
        preview.Skipped.Where(s => s.Id != "MT-09").Should().HaveCount(8).And.OnlyContain(s => s.Reason!.StartsWith("Finnes allerede"));
        (await x.Plans.DraftAsync(plan.Id, default)).Revision.Should().Be(plan.Revision, "a preview changes nothing");

        var before = await x.Plans.DraftAsync(plan.Id, default);
        var result = await x.Plans.ImportProtectedAsync(new ImportProtectedPlanRequest(null, "m03-manuell-integrasjonstest.kari.json", Apply: true), "tester", default);
        result.Applied.Should().BeTrue();
        var after = await x.Plans.DraftAsync(plan.Id, default);
        after.Cases.Select(c => c.Edits.TemplateValues![PermanentTestCase.StableIdKey]).Should().Equal("MT-01", "MT-02", "MT-03", "MT-04", "MT-05", "MT-06", "MT-07", "MT-08", "MT-09", "MT-10", "MT-11");
        after.Cases.Single(c => c.Source.ScenarioId == mt09).Review.Should().Be(TestCaseReviewState.Excluded, "the removed case stays removed");
        foreach (var c in before.Cases) after.Cases.Single(a => a.Source.ScenarioId == c.Source.ScenarioId).Edits.Should().BeEquivalentTo(c.Edits, "existing cases are not changed");
        after.Suites.Select(s => s.Name).Should().EndWith("6. Fra kollega");
        var imported = after.Cases.Single(c => c.Edits.Title == "MT-10 Kollegas første test");
        (imported.Edits.Purpose, imported.Edits.TestDataDescription, TestCaseFields.Evidence(imported.Edits), imported.Edits.ObservationMethod).Should().Be(("Formål MT-10", "Data", "Bevis", (string?)null));
        imported.SuiteId.Should().Be("suite:kollega");
        after.PermanentCases.Should().Contain(["MT-10", "MT-11"]);
        File.Exists(Path.Combine(folder, "m03-manuell-integrasjonstest.ola-nordmann.json")).Should().BeTrue("the importer's own file follows the plan");

        // Importing again adds nothing; a file with another MT-10 is not taken in (the reviewer renumbers).
        (await x.Plans.ImportProtectedAsync(new ImportProtectedPlanRequest(null, "m03-manuell-integrasjonstest.kari.json", Apply: true), "tester", default)).Added.Should().BeEmpty();
        var clash = colleague with { Cases = [.. colleague.Cases.Select(c => c.Id == "MT-10" ? c with { Title = "Noe helt annet" } : c)] };
        var clashResult = await x.Plans.ImportProtectedAsync(new ImportProtectedPlanRequest(JsonSerializer.Serialize(clash, PermanentTestPlans.WriteJson), null, Apply: true), "tester", default);
        clashResult.Added.Should().BeEmpty();
        clashResult.Skipped.Single(s => s.Id == "MT-10").Reason.Should().Contain("annen tittel");
    }

    [Fact]
    public void A_plan_file_is_refused_when_it_would_break_the_plan()
    {
        var good = JsonSerializer.Serialize(M03Definition, PermanentTestPlans.WriteJson);
        TestPlanSuggestionService.ParsePlanFile(good).Problem.Should().BeNull();
        TestPlanSuggestionService.ParsePlanFile("{ not json").Problem.Should().Contain("kan ikke leses");
        TestPlanSuggestionService.ParsePlanFile(JsonSerializer.Serialize(M03Definition with { Key = "annen-plan" }, PermanentTestPlans.WriteJson)).Problem.Should().Contain("ikke er en beskyttet testplan");
        TestPlanSuggestionService.ParsePlanFile(JsonSerializer.Serialize(M03Definition with { Groups = [.. M03Definition.Groups.Skip(1)] }, PermanentTestPlans.WriteJson)).Problem.Should().Contain("nøyaktig én gang");
        var badId = M03Definition with { Cases = [.. M03Definition.Cases.Select(c => c.Id == "MT-01" ? c with { Id = "mt 1" } : c)], Groups = [.. M03Definition.Groups.Select(g => g with { Cases = [.. g.Cases.Select(i => i == "MT-01" ? "mt 1" : i)] })] };
        TestPlanSuggestionService.ParsePlanFile(JsonSerializer.Serialize(badId, PermanentTestPlans.WriteJson)).Problem.Should().Contain("er ikke en test-ID");
        var noSteps = M03Definition with { Cases = [.. M03Definition.Cases.Select(c => c.Id == "MT-02" ? c with { Steps = [] } : c)] };
        TestPlanSuggestionService.ParsePlanFile(JsonSerializer.Serialize(noSteps, PermanentTestPlans.WriteJson)).Problem.Should().Be("MT-02 mangler tittel eller teststeg.");
    }

    [Fact]
    public void The_sharing_folder_defaults_to_the_configured_folder_and_only_a_full_path_is_saved()
    {
        var dir = Path.Combine(_dir, "settings-only");
        var sharing = new ProtectedPlanSharing(dir, null);
        sharing.Effective().Should().Be((ProtectedPlanSharing.BuiltInDefaultFolder, "default", (string?)null, (DateTimeOffset?)null));
        ProtectedPlanSharing.BuiltInDefaultFolder.Should().Be(@"I:\Direktoratet\LU\M2LB");

        sharing.Save(new SaveProtectedPlanSharingRequest(@"relativ\mappe"), "lead", DateTimeOffset.UtcNow).Should().Contain("full folder path");
        sharing.Effective().Origin.Should().Be("default", "a refused folder is not saved");
        var full = Path.Combine(_dir, "annen") + Path.DirectorySeparatorChar;
        sharing.Save(new SaveProtectedPlanSharingRequest(full), "lead", DateTimeOffset.UtcNow).Should().BeNull();
        new ProtectedPlanSharing(dir, null).Effective().Should().Match<(string Folder, string Origin, string? By, DateTimeOffset? At)>(e =>
            e.Folder == Path.Combine(_dir, "annen") && e.Origin == "saved" && e.By == "lead", "kept after a restart, without the trailing separator");
        ProtectedPlanSharing.Check(Path.Combine(_dir, "annen")).State.Should().Be("unavailable", "the folder does not exist and is not created");
        sharing.Save(new SaveProtectedPlanSharingRequest(null), "lead", DateTimeOffset.UtcNow);
        sharing.Effective().Origin.Should().Be("default");
        new ProtectedPlanSharing(dir, "").Effective().Folder.Should().BeEmpty("a server can turn sharing off by configuration");
    }
}
