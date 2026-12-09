using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.ProjectEvidence;
using BirkNext.Web.Services.ProjectImport;
using BirkNext.Web.Tests.Pages;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// V4 round 8 — DEF-V4-R6-02 (product rule 2026-11-29): the tester's explicit source-version selection decides which version is shown; the active
/// Target Environment decides where tests run and never silently overrides the selection. Versions are import ids (keys), never package names:
/// every version here has the same package name on purpose.
/// </summary>
public sealed class EnvironmentVersionSelectionTests
{
    private readonly WorkspaceArtifactRepository _repository = new();
    private readonly MockSampleProjectDocumentResolver _samples = new();
    private readonly ActiveTargetEnvironmentTests.Storage _js = new();
    private readonly FrontendAnalysisSettingsService _settings = new();
    private readonly ArtifactExplorerContext _explorers;

    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 8, 0, 0, TimeSpan.Zero);
    private const string App = "app-vela";

    public EnvironmentVersionSelectionTests()
    {
        _samples.Repository = _repository;
        _settings.LoadAsync(_js).GetAwaiter().GetResult();
        _settings.Settings.Profiles.Add(new FrontendAnalysisProfile { Id = "r8-qa", Name = "R8 QA" });
        _settings.SelectActiveProfile("dev");
        _explorers = new ArtifactExplorerContext(_repository, _samples, _samples, environments: _settings);
        _repository.SddLifecycle.Applications.Add(new SddApplicationContext { Id = App, Name = "Vela", CreatedAt = T0 });
        _repository.SddLifecycle.Applications.Add(new SddApplicationContext { Id = "app-lyra", Name = "Lyra", CreatedAt = T0 });
        _repository.SddLifecycle.CurrentApplicationId = App;
    }

    private FrontendAnalysisProfile Profile(string id) => _settings.Settings.Profiles.Single(p => p.Id == id);

    private static string Spec(string version) => $"# Feature Specification: Core\n\n## Requirements\n\n- **FR-001**: The result of version {version} is recorded.\n";

    /// <summary>One import of «Vela.zip» (same name for every version) with its own specification text.</summary>
    private SddProjectImportRecord Import(string id, int day, string? supersedes = null, ImportRelation? relation = null, string application = App, string? line = "vela")
    {
        var record = new SddProjectImportRecord
        {
            ImportId = id, ProjectName = "Vela", ArchiveFileName = "Vela.zip", ArchiveSha256 = "sha-" + id, ImportedAt = T0.AddDays(day),
            ArtifactDocumentCount = 1, ApplicationId = application, SourceLineKey = line, Relation = relation, SupersedesImportId = supersedes,
        };
        _repository.SddLifecycle.ProjectImports.Add(record);
        _repository.AddArtifactRevision(WorkspaceArtifactType.Specification, Spec(id), "Core/specs/001-core/spec.md", "Core/specs/001-core/spec.md", "import:" + id, "ProjectImport", select: true);
        return record;
    }

    /// <summary>V1, then V2 as an explicit «Ny versjon» of V1. The environment <paramref name="profile"/> is bound to <paramref name="bound"/>.</summary>
    private void TwoVersions(string bound = "v2", string profile = "dev")
    {
        Import("v1", 0);
        Import("v2", 1, supersedes: "v1", relation: ImportRelation.NewVersion);
        Bind(profile, bound);
    }

    private void Bind(string profile, string importId)
    {
        var record = _repository.SddLifecycle.ProjectImports.Single(i => i.ImportId == importId);
        Profile(profile).Project = new EnvironmentProject { ProjectName = "Vela", ProjectImportId = record.ImportId, ArchiveSha256 = record.ArchiveSha256 };
    }

    private void Show(string importId) => _repository.SddLifecycle.CurrentProjectImportId = importId;

    /// <summary>The import(s) the shown specification documents come from (one document per version, same path in every version).</summary>
    private async Task<string> ShownSpecAsync()
    {
        var state = await _explorers.GetStateAsync(WorkspaceArtifactType.Specification);
        var scope = ProjectImportScope.ImportIdOf(_explorers.CurrentScope);
        return string.Join(",", state.Artifacts.Select(a => "version " + (a.EvidenceImportId ?? scope)).OrderBy(x => x, StringComparer.Ordinal));
    }

    /// <summary>2026-12-09 (Project Sources: «import M2LB as main application and components and see all are included in modules combobox»).</summary>
    private void Component(string id, int day, string line = "vela.common", string name = "Vela.Common")
    {
        var record = Import(id, day, line: line);
        record.SourceLineName = name;
        record.ProjectName = name;
    }

    [Fact]
    public async Task Without_an_environment_the_applications_component_is_a_module_of_the_shown_project()
    {
        _settings.Settings.Profiles.Clear();
        Import("main", 0);
        Component("common", 1);
        Show("main");

        var overview = await _explorers.GetModuleOverviewAsync();
        overview.HasModules.Should().BeTrue("the component imported for the same application is a module, without any Target Environment");
        overview.Modules.Should().Contain(m => m.StartsWith("[Vela.Common]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_environment_bound_elsewhere_still_shows_the_component_as_a_module()
    {
        Import("main", 0);
        Component("common", 1);
        Import("other", 2, application: "app-lyra", line: "lyra");
        Bind("dev", "other");
        Show("main");

        var overview = await _explorers.GetModuleOverviewAsync();
        overview.Modules.Should().Contain(m => m.StartsWith("[Vela.Common]", StringComparison.Ordinal));
        overview.Modules.Should().NotContain(m => m.Contains("lyra", StringComparison.OrdinalIgnoreCase), "another application never joins");
    }

    [Fact]
    public void A_code_only_component_is_still_one_of_the_projects_components()
    {
        _settings.Settings.Profiles.Clear();
        Import("main", 0);
        // M2LB.Common: code only — no document at all, so it is no module; «Modul» lists it as «— ingen spesifikasjon» from this list.
        _repository.SddLifecycle.ProjectImports.Add(new SddProjectImportRecord
        {
            ImportId = "common", ProjectName = "Vela.Common", ArchiveFileName = "Vela.Common.zip", ImportedAt = T0.AddDays(1), ApplicationId = App,
            SourceLineKey = "vela.common", SourceLineName = "Vela.Common",
        });
        Show("main");

        _explorers.ComponentsOfCurrentScope.Should().Equal("Vela.Common");
    }

    [Fact]
    public async Task Only_the_newest_import_of_a_component_and_never_another_version_of_the_project_is_a_module()
    {
        _settings.Settings.Profiles.Clear();
        Import("main", 0);
        Import("main-v2", 1, supersedes: "main", relation: ImportRelation.NewVersion);
        Component("common-1", 2);
        Component("common-2", 3);
        Show("main-v2");

        var overview = await _explorers.GetModuleOverviewAsync();
        overview.Modules.Count(m => m.StartsWith("[Vela.Common]", StringComparison.Ordinal)).Should().Be(1);
        overview.Modules.Should().NotContain(m => m.StartsWith("[Vela]", StringComparison.Ordinal), "another version of the shown project is not a component");
    }

    [Fact]
    public async Task An_explicitly_chosen_older_version_is_shown_and_the_environment_bound_to_the_newer_one_blocks_execution()
    {
        TwoVersions(bound: "v2");
        Show("v1");

        _explorers.CurrentScope.Should().Be("import:v1", "the tester's explicit version selection decides what is shown");
        (await ShownSpecAsync()).Should().Be("version v1", "the other version of the same source line contributes nothing");
        var conflict = _explorers.EnvironmentVersionConflict!;
        conflict.SelectionShown.Should().BeTrue();
        conflict.BlocksExecution.Should().BeTrue("tests run in Dev would test v2 while the tester sees v1");
        (conflict.ShownImportId, conflict.EnvironmentImportId, conflict.EnvironmentName).Should().Be(("v1", "v2", Profile("dev").Name));
        conflict.ShownVersion.Should().Contain("(v1)").And.NotBe(conflict.EnvironmentVersion, "same package name, told apart by the import id");
    }

    [Fact]
    public async Task The_explicitly_chosen_current_version_matching_the_environment_has_no_conflict()
    {
        TwoVersions(bound: "v2");
        Show("v2");

        _explorers.CurrentScope.Should().Be("import:v2");
        (await ShownSpecAsync()).Should().Be("version v2");
        _explorers.EnvironmentVersionConflict.Should().BeNull();
    }

    [Fact]
    public async Task An_environment_bound_to_the_chosen_older_version_is_compatible()
    {
        TwoVersions(bound: "v1");
        Show("v1");

        _explorers.CurrentScope.Should().Be("import:v1");
        (await ShownSpecAsync()).Should().Be("version v1");
        _explorers.EnvironmentVersionConflict.Should().BeNull();
    }

    [Fact]
    public void A_newer_version_chosen_while_the_environment_still_runs_the_older_one_is_shown_and_blocks_execution()
    {
        TwoVersions(bound: "v1");
        Show("v2");

        _explorers.CurrentScope.Should().Be("import:v2", "the selection wins in both directions of the version line");
        _explorers.EnvironmentVersionConflict!.BlocksExecution.Should().BeTrue();
        _explorers.EnvironmentVersionConflict!.EnvironmentImportId.Should().Be("v1");
    }

    [Fact]
    public void Switching_environment_never_switches_the_shown_version()
    {
        TwoVersions(bound: "v2", profile: "dev");
        Bind("r8-qa", "v1");
        Show("v1");
        _explorers.EnvironmentVersionConflict!.BlocksExecution.Should().BeTrue();

        _settings.SelectActiveProfile("r8-qa"); // an environment that runs v1
        _explorers.CurrentScope.Should().Be("import:v1");
        _explorers.EnvironmentVersionConflict.Should().BeNull("QA runs the version the tester sees");

        Profile("r8-qa").Project = null; // an environment without a project
        _explorers.CurrentScope.Should().Be("import:v1");
        _explorers.EnvironmentVersionConflict.Should().BeNull();

        _settings.SelectActiveProfile("dev");
        _explorers.CurrentScope.Should().Be("import:v1", "back to Dev: still the tester's version, with the warning again");
        _explorers.EnvironmentVersionConflict!.BlocksExecution.Should().BeTrue();
    }

    [Fact]
    public void Switching_application_follows_the_application_and_names_the_environment_bound_elsewhere_not_a_version_conflict()
    {
        TwoVersions(bound: "v2");
        Import("l1", 2, application: "app-lyra", line: "lyra");
        _repository.SddLifecycle.CurrentApplicationId = "app-lyra";
        Show("l1");

        _explorers.CurrentScope.Should().Be("import:l1");
        _explorers.EnvironmentBoundElsewhere.Should().NotBeNull();
        _explorers.EnvironmentVersionConflict.Should().BeNull("another application is reported as such, not as another version");

        _repository.SddLifecycle.CurrentApplicationId = App;
        Show("v1");
        _explorers.CurrentScope.Should().Be("import:v1", "back to Vela: the chosen version is still decisive");
    }

    [Fact]
    public async Task A_package_whose_relation_is_unknown_is_never_read_as_a_version_and_the_page_is_told()
    {
        Import("v1", 0);
        Import("v2", 1); // imported without an explicit choice: relation unknown (V4 round 6)
        Bind("dev", "v2");
        Show("v1");

        _explorers.CurrentScope.Should().Be("import:v2", "an unknown relation keeps today's behaviour (round 6 requirement)");
        (await ShownSpecAsync()).Should().Be("version v2");
        var notice = _explorers.EnvironmentVersionConflict!;
        notice.SelectionShown.Should().BeFalse();
        notice.BlocksExecution.Should().BeFalse("what is shown is what the environment runs");
        (notice.ChosenImportId, notice.ShownImportId).Should().Be(("v1", "v2"), "the override is never silent");
    }

    [Fact]
    public void A_supplementary_source_chosen_is_part_of_the_project_and_needs_no_notice()
    {
        TwoVersions(bound: "v2");
        Import("docs", 2, relation: ImportRelation.Supplementary, line: "vela-docs");
        Show("docs");

        _explorers.CurrentScope.Should().Be("import:v2");
        _explorers.EnvironmentVersionConflict.Should().BeNull();
    }

    [Fact]
    public void A_single_source_view_or_a_sample_project_is_not_the_project_view_and_has_no_conflict()
    {
        TwoVersions(bound: "v2");
        Show("v1");
        _explorers.SelectSource("v2");
        _explorers.CurrentScope.Should().Be("import:v2");
        _explorers.EnvironmentVersionConflict.Should().BeNull();
    }

    [Fact]
    public void Reading_the_selection_changes_no_data()
    {
        TwoVersions(bound: "v2");
        Show("v1");
        var before = System.Text.Json.JsonSerializer.Serialize(_repository.SddLifecycle);
        var project = System.Text.Json.JsonSerializer.Serialize(Profile("dev").Project);

        _ = _explorers.CurrentScope;
        _ = _explorers.EnvironmentVersionConflict;

        System.Text.Json.JsonSerializer.Serialize(_repository.SddLifecycle).Should().Be(before, "imports, relations, current import and history are untouched");
        System.Text.Json.JsonSerializer.Serialize(Profile("dev").Project).Should().Be(project, "the environment's binding is never changed");
        _repository.SddLifecycle.CurrentProjectImportId.Should().Be("v1");
    }

    [Fact]
    public void UseAsCurrent_of_an_older_version_makes_it_the_shown_version_and_survives_a_saved_workspace_round_trip()
    {
        TwoVersions(bound: "v2");
        Show("v2");
        new ProjectImportActivation(_repository).UseAsCurrent("v1").Should().BeTrue();
        _explorers.CurrentScope.Should().Be("import:v1");

        // Reload: the workspace is persisted as JSON and read back (the persistence rule for the current import).
        var saved = System.Text.Json.JsonSerializer.Serialize(_repository.SddLifecycle);
        var restored = System.Text.Json.JsonSerializer.Deserialize<SddLifecycleState>(saved)!;
        restored.CurrentProjectImportId.Should().Be("v1");
        restored.ProjectImports.Single(i => i.ImportId == "v2").SupersedesImportId.Should().Be("v1");
        ImportVersioning.VersionLine(restored, "v2").Should().Contain("v1");
    }
}
