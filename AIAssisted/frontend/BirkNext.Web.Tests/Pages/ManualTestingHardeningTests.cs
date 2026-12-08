using BirkNext.ProjectImport;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Components.ProjectImport;
using BirkNext.Web.Services;
using BirkNext.Web.Services.ProjectImport;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Manual Testing hardening (2026-11-23): saved-plan management (archive, restore, logical delete with typed confirmation), the explicit application
/// choice at import ("Ny applikasjon" / "Ny versjon av eksisterende applikasjon") and its post-import change summary, and the shared relevance rule
/// for technical user stories and requirements (presentation only; uncertain is never hidden).
/// </summary>
public sealed class ManualTestingHardeningTests : BunitContext
{
    private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111"), B = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static TestPlanDraftSummary Plan(Guid id, string name, int revision = 3, TestPlanLifecycle state = TestPlanLifecycle.Active) =>
        new(id, "project:m2lb", name, null, revision, 5, 2, 1, 0, 0, 0, "anna", DateTimeOffset.UtcNow)
        {
            Lifecycle = state, Scenarios = 3, ProjectName = "M2LB", LifecycleChangedAt = state == TestPlanLifecycle.Archived ? DateTimeOffset.UtcNow : null,
            LifecycleChangedBy = state == TestPlanLifecycle.Archived ? "anna" : null,
        };

    private static TestPlanWorkspace Workspace() => new()
    {
        ProjectKey = "m2lb", CanWrite = true,
        Drafts = [Plan(A, "Regresjon M2LB")], ArchivedDrafts = [Plan(B, "Verifisering m2lb-language", 7, TestPlanLifecycle.Archived)],
        PlanStatus = new() { [A] = new PlanSourceStatus { State = "Må gjennomgås", Message = "1 endret" } },
    };

    // ── Saved plans ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void V12_a_plans_structure_shows_nested_test_groups_scenario_occurrences_and_their_optional_cases_on_demand()
    {
        // MT-4: Plan → Testgruppe (nested) → Scenarioforekomst → valgfritt Testtilfelle, read only when the tester opens it.
        var api = new Mock<ITestPlanSuggestionsApiService>();
        var plan = new TestPlanDraft
        {
            Id = A, ProjectKey = "m2lb", PlanName = "Regresjon M2LB", Revision = 3,
            Suites = [new("e2e", "Ende til ende", "template", null), new("rap", "Rapportering", "manual", null) { ParentId = "e2e" }],
            PlannedScenarios = [new PlannedScenario { ScenarioId = "s1", Title = "Rapport leveres", SuiteId = "rap", StoryId = "US1", NumberInStory = 2 },
                                new PlannedScenario { ScenarioId = "s2", Title = "Periodelås", SuiteId = "e2e" }],
        };
        api.Setup(x => x.DraftAsync(A, It.IsAny<CancellationToken>())).ReturnsAsync((plan, (string?)null));
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api.Object));
        api.Verify(x => x.DraftAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never, "the list stays light: nothing is read before the tester asks");

        cut.Find("[data-testid=mt-plan][data-plan='" + A + "'] [data-testid=mt-plan-structure-toggle]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plan-structure]"));
        cut.FindAll("[data-testid=mt-plan-structure-group]").Select(g => g.GetAttribute("data-depth")).Should().Equal("0", "1");
        cut.FindAll("[data-testid=mt-plan-structure-count]").Select(c => c.TextContent).Should().Equal("1 scenario (+1 i undergrupper)", "1 scenario");
        // 2026-12-02: the tree opens as a compact summary — groups with counts and status, scenarios collapsed.
        cut.Find("[data-testid=mt-plan-structure-summary]").TextContent.Should().StartWith("2 scenarioer i planen · 2 uten testtilfelle · 2 testgrupper");
        cut.FindAll("[data-testid=mt-plan-structure-item]").Should().BeEmpty("groups start collapsed");
        cut.FindAll("[data-testid=mt-plan-structure-without]").Select(t => t.TextContent).Should().Equal("1 uten testtilfelle", "1 uten testtilfelle");
        var toggles = cut.FindAll("[data-testid=mt-plan-structure-group-toggle]");
        toggles.Should().HaveCount(2).And.OnlyContain(t => t.TagName == "BUTTON" && t.GetAttribute("aria-expanded") == "false" && t.GetAttribute("type") == "button",
            "a native button: reachable with Tab, opened with Enter or Space");
        // One group opens on its own; the other stays closed.
        cut.FindAll("[data-testid=mt-plan-structure-group-toggle]")[1].Click();
        cut.FindAll("[data-testid=mt-plan-structure-group]").Select(g => g.GetAttribute("data-expanded")).Should().Equal("false", "true");
        cut.FindAll("[data-testid=mt-plan-structure-group-toggle]")[1].GetAttribute("aria-expanded").Should().Be("true");
        cut.Find($"#{cut.FindAll("[data-testid=mt-plan-structure-group-toggle]")[1].GetAttribute("aria-controls")}").Should().NotBeNull("aria-controls names the opened list");
        cut.FindAll("[data-testid=mt-plan-structure-item]").Should().ContainSingle();
        // «Vis alle»: every scenario, in the plan's own order.
        cut.Find("[data-testid=mt-plan-structure-expand-all]").Click();
        cut.FindAll("[data-testid=mt-plan-structure-item]").Select(i => System.Text.RegularExpressions.Regex.Replace(i.TextContent, @"\s+", " ").Trim())
            .Should().Equal("Periodelås uten testtilfelle", "US1 · AC 2 — Rapport leveres uten testtilfelle");
        cut.Find("[data-testid=mt-plan-structure-expand-all]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mt-plan-structure-collapse-all]").Click();
        cut.FindAll("[data-testid=mt-plan-structure-item]").Should().BeEmpty();
        api.Verify(x => x.DraftAsync(A, It.IsAny<CancellationToken>()), Times.Once(), "opening and closing groups reads nothing again (display only)");
        cut.Find("[data-testid=mt-plan-structure-toggle]").TextContent.Should().Be("Skjul struktur");
    }

    [Fact]
    public void A_test_group_named_after_a_specification_file_is_shown_as_module_and_specification()
    {
        // 2026-12-01 (ordinary plan): «SkoleService/specs/001-skoleservice/spec.md» as the group heading.
        PlanStructure.SuiteDisplayName("SkoleService/specs/001-skoleservice/spec.md").Should().Be("SkoleService · 001-skoleservice");
        PlanStructure.SuiteDisplayName(@"Kepler\Alpha\specs\002-review\spec.md").Should().Be("Alpha · 002-review", "the module folder holds specs/");
        PlanStructure.SuiteDisplayName("Lyra/openspec/specs/checkout/spec.md").Should().Be("Lyra · checkout", "OpenSpec: the module is above openspec/");
        PlanStructure.SuiteDisplayName("specs/001-shared/spec.md").Should().Be("Prosjektet · 001-shared", "root specs/ is the project level");
        PlanStructure.SuiteDisplayName("Periodeavslutning").Should().Be("Periodeavslutning", "an ordinary name is unchanged");
        PlanStructure.SuiteDisplayName("docs/readme.md").Should().Be("docs/readme.md", "a document outside specs/ is unchanged");
    }

    [Fact]
    public void The_structure_never_repeats_the_group_name_before_a_title()
    {
        // 2026-12-01 (suggested Skolenærvær plan): «Periodeavslutning · Close valid period» under the group «Periodeavslutning».
        SavedPlans.WithoutGroup("Periodeavslutning · Close valid period", "Periodeavslutning").Should().Be("Close valid period");
        SavedPlans.WithoutGroup("Rapportmottak · E2E-07 · Correction", "Rapportmottak").Should().Be("E2E-07 · Correction");
        SavedPlans.WithoutGroup("Close valid period", "Periodeavslutning").Should().Be("Close valid period", "another group's title stays whole");
        SavedPlans.WithoutGroup("Periodeavslutning", "Periodeavslutning").Should().Be("Periodeavslutning", "a title that IS the group name stays");
    }

    [Fact]
    public void Saved_plans_show_what_a_tester_needs_and_archived_plans_are_apart()
    {
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object));

        var row = cut.Find("[data-testid=mt-plan]");
        row.TextContent.Should().Contain("Regresjon M2LB");
        cut.Find("[data-testid=mt-plan-facts]").TextContent.Should().Contain("M2LB").And.Contain("3 scenarioer").And.Contain("5 testtilfeller").And.Contain("2 godkjent").And.Contain("1 venter på svar");
        cut.Find("[data-testid=mt-plan-source]").TextContent.Should().Be("Må gjennomgås");
        cut.Find("[data-testid=mt-plan-open]").GetAttribute("href").Should().Be($"manual-testing/plan?draft={A}");
        cut.Markup.Should().NotContain("Verifisering m2lb-language", "archived plans are not in the active list");

        cut.Find("[data-testid=mt-plans-archived]").Click();
        cut.Find("[data-testid=mt-plan]").TextContent.Should().Contain("Verifisering m2lb-language").And.Contain("arkivert");
        cut.FindAll("[data-testid=mt-plan-archive]").Should().BeEmpty();
    }

    [Fact]
    public void V1_an_unchanged_source_is_never_shown_as_a_bare_Klar_beside_the_readiness_counts()
    {
        // v1.0 acceptance (2026-11-25): the badge is the plan's SOURCE status; a bare «Klar» read as «the test plan is ready» next to «Ikke klar til kjøring».
        var ws = Workspace() with { PlanStatus = new() { [A] = new PlanSourceStatus { State = "Klar", Message = "Kilden er uendret." } } };
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, ws).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object));

        var badge = cut.Find("[data-testid=mt-plan-source]");
        badge.TextContent.Should().Be("Kilde uendret");
        badge.GetAttribute("data-state").Should().Be("Klar");
        badge.GetAttribute("title").Should().Be("Kilden er uendret.");
    }

    [Fact]
    public void Archive_and_restore_use_the_revision_shown_and_reload_the_list()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.ArchiveAsync(A, It.IsAny<TestPlanLifecycleRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((Plan(A, "Regresjon M2LB", 4, TestPlanLifecycle.Archived), (string?)null));
        api.Setup(x => x.UnarchiveAsync(B, It.IsAny<TestPlanLifecycleRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((Plan(B, "Verifisering m2lb-language", 8), (string?)null));
        var changed = 0;
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api.Object).Add(x => x.Changed, () => changed++));

        cut.Find("[data-testid=mt-plan-archive]").Click();
        api.Verify(x => x.ArchiveAsync(A, new TestPlanLifecycleRequest(3, null), It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=mt-plans-message]").TextContent.Should().Contain("arkivert");
        cut.Find("[data-testid=mt-plans-archived]").Click();
        cut.Find("[data-testid=mt-plan-unarchive]").Click();
        api.Verify(x => x.UnarchiveAsync(B, new TestPlanLifecycleRequest(7, null), It.IsAny<CancellationToken>()));
        changed.Should().Be(2);
    }

    [Fact]
    public void Delete_is_only_for_an_archived_plan_and_only_after_typing_its_exact_name()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.DeleteAsync(B, It.IsAny<DeleteTestPlanRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api.Object).Add(x => x.ShowArchived, true));

        cut.Find("[data-testid=mt-plan-delete]").Click();
        cut.Find("[data-testid=mt-plan-delete-confirm]").TextContent.Should().Contain("Versjonene og eksporterte øyeblikksbilder beholdes");
        cut.Find("[data-testid=mt-plan-delete-yes]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mt-plan-delete-name]").Input("Verifisering");
        cut.Find("[data-testid=mt-plan-delete-yes]").HasAttribute("disabled").Should().BeTrue("a partial name never confirms");
        cut.Find("[data-testid=mt-plan-delete-name]").Input("Verifisering m2lb-language");
        cut.Find("[data-testid=mt-plan-delete-yes]").Click();

        api.Verify(x => x.DeleteAsync(B, new DeleteTestPlanRequest(7, "Verifisering m2lb-language"), It.IsAny<CancellationToken>()), Times.Once);
        api.Verify(x => x.DeleteAsync(A, It.IsAny<DeleteTestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never, "nothing else is touched");
    }

    [Fact]
    public void Arkiverte_offers_Hent_på_nytt_fra_BirkNext_for_a_deleted_seeded_testplan_only()
    {
        // 2026-12-04: a deleted seeded testplan is not seeded again on its own; Arkiverte lists it with «Hent på nytt fra BirkNext».
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.SeededPlansAsync("m2lb", It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<SeededPlanState>?)
        [
            new("m2lb-iterasjon-14", "M2LB – Iterasjon 14", "Iterasjon 14", 15, SeededPlanLifecycle.Deleted),
            new("m2lb-common-renovate", "M2LB.Common – Renovate", null, 11, SeededPlanLifecycle.Active),
        ], (string?)null));
        api.Setup(x => x.RefetchSeededPlanAsync("m2lb", "m2lb-iterasjon-14", It.IsAny<CancellationToken>())).ReturnsAsync(((TestPlanDraft?)new TestPlanDraft { Id = Guid.NewGuid(), PlanName = "M2LB – Iterasjon 14" }, (string?)null));
        var changed = 0;
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api.Object).Add(x => x.Changed, () => changed++));

        cut.FindAll("[data-testid=mt-seeded-refetch]").Should().BeEmpty("only under Arkiverte");
        cut.Find("[data-testid=mt-plans-archived]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-seeded-deleted]").Should().ContainSingle());
        var row = cut.Find("[data-testid=mt-seeded-deleted]");
        row.GetAttribute("data-seed").Should().Be("m2lb-iterasjon-14", "an active seeded testplan is not offered");
        row.TextContent.Should().Contain("M2LB – Iterasjon 14").And.Contain("15 testtilfeller").And.Contain("Fra BirkNext");

        cut.Find("[data-testid=mt-seeded-refetch-button]").Click();
        api.Verify(x => x.RefetchSeededPlanAsync("m2lb", "m2lb-iterasjon-14", It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("[data-testid=mt-plans-message]").TextContent.Should().Contain("hentet på nytt fra BirkNext");
        changed.Should().Be(1);
    }

    [Fact]
    public void A_reader_without_write_access_sees_plans_but_no_lifecycle_actions()
    {
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace() with { CanWrite = false }).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object));
        cut.FindAll("[data-testid=mt-plan-archive]").Should().BeEmpty();
        cut.Find("[data-testid=mt-plans-archived]").Click();
        cut.FindAll("[data-testid=mt-plan-delete]").Should().BeEmpty();
        cut.FindAll("[data-testid=mt-plan-unarchive]").Should().BeEmpty();
    }

    // ── Application choice at import ─────────────────────────────────────────────────────────────────────────

    private static readonly Guid Staging = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static ProjectImportApplicationOptions Options(bool known = true, string? same = null) => new()
    {
        ArchiveKey = "m2lb-language", ArchiveName = "M2LB-language", ArchiveBasis = "Archive file name", SameIdentityAs = same,
        Applications = known ? [new KnownApplication { Key = "m2lb", Name = "M2LB", LatestArchive = "M2LB.zip", LatestImportedAt = DateTimeOffset.UtcNow, Imports = 1 }] : [],
    };

    [Fact]
    public void With_applications_imported_nothing_is_preselected_and_the_import_waits_for_the_choice()
    {
        var api = new Mock<IProjectImportApiService>();
        api.Setup(x => x.ApplicationOptionsAsync(Staging, It.IsAny<CancellationToken>())).ReturnsAsync(Options());
        api.Setup(x => x.ChooseApplicationAsync(Staging, It.IsAny<ProjectImportApplicationChoice>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ProjectImportApplicationChoice c, CancellationToken _) => (c with { ApplicationName = "M2LB", Warning = "«M2LB-language.zip» shares no project with the last import of M2LB (M2LB.zip)." }, (string?)null));
        var required = new List<bool>();
        var cut = Render<ImportApplicationChoice>(p => p.Add(x => x.StagingId, Staging).Add(x => x.Api, api.Object).Add(x => x.ChoiceRequiredChanged, v => required.Add(v)));

        required.Last().Should().BeTrue("no exact identity match: nothing is inferred from the file name");
        cut.Find("[data-testid=pi-app-new-info]").TextContent.Should().Contain("New component").And.Contain("has not seen this ZIP before");
        cut.FindAll("[data-testid=pi-app-suggested]").Should().BeEmpty();
        cut.Find("[data-testid=pi-app-new]").HasAttribute("checked").Should().BeFalse();
        cut.Find("[data-testid=pi-app-version]").HasAttribute("checked").Should().BeFalse();
        cut.Find("[data-testid=pi-app-version]").Change(true);
        required.Last().Should().BeTrue("a version needs its application");
        cut.Find("[data-testid=pi-app-select]").Change("m2lb");

        api.Verify(x => x.ChooseApplicationAsync(Staging, new ProjectImportApplicationChoice(ProjectImportApplicationMode.NewVersion, "m2lb", true), It.IsAny<CancellationToken>()));
        required.Last().Should().BeFalse();
        cut.Find("[data-testid=pi-app-chosen]").TextContent.Should().Contain("new version of M2LB").And.Contain("current source");
        cut.Find("[data-testid=pi-app-warning]").TextContent.Should().Contain("shares no project", "a warning, never a refusal");
        cut.Markup.Should().Contain("New component").And.Contain("New version of an imported component"); // 2026-12-08: the Import page is English
    }

    /// <summary>V4 round 6 (C11, found in the isolated browser run): while the imported applications are still loading, the import must wait.
    /// Before, the page kept «no choice required» during the load, so «Import project» was enabled for a moment and then disabled again when the
    /// choice appeared — a click in that moment imported without the required answer.</summary>
    [Fact]
    public void C11_the_import_waits_while_the_applications_are_loading_and_is_released_only_by_the_answer()
    {
        var api = new Mock<IProjectImportApiService>();
        var loading = new TaskCompletionSource<ProjectImportApplicationOptions?>();
        api.Setup(x => x.ApplicationOptionsAsync(Staging, It.IsAny<CancellationToken>())).Returns(loading.Task);
        var required = new List<bool>();
        var cut = Render<ImportApplicationChoice>(p => p.Add(x => x.StagingId, Staging).Add(x => x.Api, api.Object).Add(x => x.ChoiceRequiredChanged, v => required.Add(v)));

        required.Should().Equal([true], "until the server answers, a choice may be required: the import waits");
        cut.Markup.Should().Contain("Reading imported components"); // 2026-12-08: English, like the rest of Import Project

        loading.SetResult(Options());
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=pi-app-new]").Should().NotBeEmpty());
        required.Last().Should().BeTrue("applications exist and nothing is chosen yet");

        var first = new Mock<IProjectImportApiService>();
        var firstLoading = new TaskCompletionSource<ProjectImportApplicationOptions?>();
        first.Setup(x => x.ApplicationOptionsAsync(Staging, It.IsAny<CancellationToken>())).Returns(firstLoading.Task);
        var firstRequired = new List<bool>();
        var cut2 = Render<ImportApplicationChoice>(p => p.Add(x => x.StagingId, Staging).Add(x => x.Api, first.Object).Add(x => x.ChoiceRequiredChanged, v => firstRequired.Add(v)));
        firstRequired.Should().Equal([true]);
        firstLoading.SetResult(Options(known: false));
        cut2.WaitForAssertion(() => firstRequired.Last().Should().BeFalse("the first application needs no choice: released once the server said so"));
    }

    [Fact]
    public void The_first_application_needs_no_choice_and_a_taken_name_is_explained()
    {
        var api = new Mock<IProjectImportApiService>();
        api.Setup(x => x.ApplicationOptionsAsync(Staging, It.IsAny<CancellationToken>())).ReturnsAsync(Options(known: false));
        var required = new List<bool>();
        var cut = Render<ImportApplicationChoice>(p => p.Add(x => x.StagingId, Staging).Add(x => x.Api, api.Object).Add(x => x.ChoiceRequiredChanged, v => required.Add(v)));
        cut.Find("[data-testid=pi-app-first]").TextContent.Should().Contain("M2LB-language");
        required.Last().Should().BeFalse();

        var same = new Mock<IProjectImportApiService>();
        same.Setup(x => x.ApplicationOptionsAsync(Staging, It.IsAny<CancellationToken>())).ReturnsAsync(Options(same: "m2lb") with { ArchiveKey = "m2lb", ArchiveName = "M2LB" });
        same.Setup(x => x.ChooseApplicationAsync(Staging, It.IsAny<ProjectImportApplicationChoice>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ProjectImportApplicationChoice c, CancellationToken _) => (c with { ApplicationName = "M2LB" }, (string?)null));
        ProjectImportApplicationOptions? loaded = null;
        var sameRequired = new List<bool>();
        var cut2 = Render<ImportApplicationChoice>(p => p.Add(x => x.StagingId, Staging).Add(x => x.Api, same.Object)
            .Add(x => x.ChoiceRequiredChanged, v => sameRequired.Add(v)).Add(x => x.OptionsLoaded, o => loaded = o));
        // 2026-12-08 (R1/R2): the exact identity of exactly one component preselects «New version of M2LB», with the reason; still editable.
        cut2.Find("[data-testid=pi-app-version]").HasAttribute("checked").Should().BeTrue();
        cut2.Find("[data-testid=pi-app-suggested]").TextContent.Should().Contain("Suggested").And.Contain("New version of").And.Contain("M2LB").And.Contain("same archive name «M2LB»");
        same.Verify(x => x.ChooseApplicationAsync(Staging, new ProjectImportApplicationChoice(ProjectImportApplicationMode.NewVersion, "m2lb", true), It.IsAny<CancellationToken>()), Times.Once);
        sameRequired.Last().Should().BeFalse("the preselection is recorded like a click");
        loaded!.SameIdentityAs.Should().Be("m2lb", "the page gets the options to suggest the project and roles");
        cut2.Find("[data-testid=pi-app-new]").Change(true);
        cut2.FindAll("[data-testid=pi-app-suggested]").Should().BeEmpty("the tester's own choice replaces the suggestion");
    }

    [Fact]
    public void The_post_import_summary_shows_only_computed_changes_and_plans_to_review()
    {
        var planning = new Mock<ITestPlanSuggestionsApiService>();
        planning.Setup(x => x.ChangesAsync(It.Is<ScenarioDiscoveryRequest>(r => r.ProjectKey == "import:import-abc" && r.SnapshotId == Staging), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ScenarioChangeSummary { ApplicationKey = "m2lb", Compared = true, PreviousArchives = ["M2LB.zip"], New = 4, Changed = 2, Removed = 1, Unchanged = 900, Conflicts = 0 }, (string?)null));
        planning.Setup(x => x.ProjectAsync("import:import-abc", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { PlanStatus = new() { [A] = new PlanSourceStatus { State = "Må gjennomgås" }, [B] = new PlanSourceStatus { State = "Klar" } } }, (string?)null));
        var outcome = new ProjectImportApplicationOutcome
        {
            Mode = ProjectImportApplicationMode.NewVersion, ApplicationKey = "m2lb", ApplicationName = "M2LB", ArchiveKey = "m2lb-language", ArchiveName = "M2LB-language", BaselineSelected = true, Explicit = true,
        };
        var cut = Render<ImportApplicationSummary>(p => p.Add(x => x.Outcome, outcome).Add(x => x.ImportId, "import-abc").Add(x => x.SnapshotId, Staging).Add(x => x.Planning, planning.Object));

        cut.Find("[data-testid=pi-app-result]").TextContent.Should().Be("M2LB (new version)");
        cut.Find("[data-testid=pi-app-archive]").TextContent.Should().Be("M2LB-language");
        cut.FindAll("[data-testid=pi-app-changes]").Should().BeEmpty("discovery runs only when asked");
        cut.Find("[data-testid=pi-app-compare]").Click();
        cut.Find("[data-testid=pi-changes-new]").TextContent.Should().Be("4");
        cut.Find("[data-testid=pi-changes-changed]").TextContent.Should().Be("2");
        cut.Find("[data-testid=pi-changes-removed]").TextContent.Should().Be("1");
        cut.Find("[data-testid=pi-changes-plans]").TextContent.Should().Be("1");
        cut.FindAll("[data-testid=pi-changes-not-compared]").Should().BeEmpty("only shown when something could not be compared");
    }

    // ── Technical relevance (shared rule) ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("User Story 1 – Translate Non-Domain Identifiers to English (Priority: P1)", true)]
    [InlineData("User Story 3 – All Tests Pass After Translation (Priority: P3)", true)]
    [InlineData("User Story 2 - Developers read the code without Norwegian knowledge (Priority: P1)", true)]
    [InlineData("User Story 3 - Storage, configuration and telemetry names are English (Priority: P2)", true)]
    [InlineData("User Story 4 - Governing documents match the new rule (Priority: P2)", true)]
    [InlineData("User Story 1 – User Activated When Assigned to M2LB in Entra (Priority: P1)", false)]
    [InlineData("Brukerhistorie 1 – Overblikk ved innlogging (Prioritet: P1)", false)]
    [InlineData("User Story 1 - Consumers see no contract change (Priority: P1)", false)]
    public void Technical_user_stories_are_about_the_code_base_and_say_nothing_observable(string title, bool technical) =>
        (ManualTestingRelevance.StoryReason(new CoverageUserStory { Key = "k", Title = title }) is not null).Should().Be(technical);

    [Theory]
    [InlineData("System MUST rename all non-domain identifiers to English.", true)]
    [InlineData("The CI pipeline MUST run the unit tests on every commit.", true)]
    [InlineData("System MUST reject a report for a closed period with status 400.", false)]
    [InlineData("The API MUST return 403 when the user lacks the role.", false, "technical-looking, but it defines behaviour a tester observes")]
    [InlineData("System MUST store a valid attendance report.", false)]
    [InlineData(null, false)]
    public void Technical_requirements_are_classified_by_relevance_not_by_words_like_API(string? text, bool technical, string because = "") =>
        (ManualTestingRelevance.RequirementReason(text) is not null).Should().Be(technical, because);

    [Fact]
    public void Requirements_are_filtered_for_the_tester_view_only_when_technical_content_is_hidden()
    {
        List<ProjectRequirementOption> reqs = [new("FR-001", "System MUST store a valid attendance report.", "spec.md"), new("FR-009", "System MUST rename all non-domain identifiers to English.", "spec.md")];
        var none = new Dictionary<string, PreparedRequirementTrace>(StringComparer.OrdinalIgnoreCase);
        ManualTestingPresentation.FilterRequirements(reqs, none, ManualTestingPresentation.AllRequirements, null, showTechnical: false).Select(r => r.RequirementId).Should().Equal("FR-001");
        ManualTestingPresentation.FilterRequirements(reqs, none, ManualTestingPresentation.AllRequirements, null).Should().HaveCount(2, "technical requirements stay available");
    }

    [Fact]
    public void A_scenario_under_a_technical_story_is_hidden_by_default_unless_its_sources_disagree()
    {
        var story = new CoverageUserStory { Key = "s", StoryId = "US1", Title = "User Story 1 – Translate Non-Domain Identifiers to English (Priority: P1)" };
        var plain = new DiscoveredScenario { CandidateId = "c1", CapabilityId = ScenarioOwnership.Specification, CanonicalKey = "scenario:x", Title = "Identifiers are English", Story = story };
        var conflicting = plain with { CandidateId = "c2", Conflicts = [new ScenarioConflict()] };
        S.RelevanceOf(plain, ScenarioOwnership.Of(plain)).Should().Be(S.Relevance.Technical);
        S.RelevanceOf(conflicting, ScenarioOwnership.Of(conflicting)).Should().Be(S.Relevance.Manual, "contradicting sources need a person");
        var business = plain with { CandidateId = "c3", Story = story with { Title = "User Story 1 – User Activated When Assigned to M2LB in Entra (Priority: P1)" }, Title = "User is activated" };
        S.RelevanceOf(business, ScenarioOwnership.Of(business)).Should().Be(S.Relevance.Manual);
    }
}

/// <summary>Old Test Plan Suggestions links land on the canonical pages (the page itself redirects before loading anything).</summary>
public sealed class LegacyPlanLinkRedirectTests : BunitContext
{
    [Theory]
    [InlineData("test-plan-suggestions?area=prepare", "manual-testing/plan")]
    [InlineData("test-plan-suggestions", "manual-testing/plan")]
    [InlineData("test-plan-suggestions?area=choose", "manual-testing/discover")]
    [InlineData("test-plan-suggestions?draft=44444444-4444-4444-4444-444444444444&area=export", "manual-testing/plans?transfer=44444444-4444-4444-4444-444444444444")]
    public void An_ordinary_link_is_redirected(string from, string to)
    {
        Services.AddSingleton(new Mock<ITestPlanSuggestionsApiService>().Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(from);
        var cut = Render<BirkNext.Web.Pages.TestPlanSuggestions>();
        cut.WaitForAssertion(() => nav.Uri.Should().Be(nav.BaseUri + to));
    }
}
