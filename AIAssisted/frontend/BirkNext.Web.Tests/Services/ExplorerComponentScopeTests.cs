using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.ProjectImport;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-07 (component as module): in a project's corpus, an import of another source line than the main import is a component, read
/// under its source line's name — the name the server states at import, so the explorers, the picker and discovery use the same paths.</summary>
public sealed class ExplorerComponentScopeTests
{
    private static SddProjectImportRecord Record(string id, string? line, string? name = null) =>
        new() { ImportId = id, ProjectName = "zip-" + id, SourceLineKey = line, SourceLineName = name };

    [Fact]
    public void Another_source_line_is_a_component_named_as_the_server_names_it()
    {
        var main = Record("main", "m2lb", "M2LB");
        ArtifactExplorerContext.ComponentOf(Record("t2", "tiltak2", "Tiltak 2"), main).Should().Be("Tiltak 2");
        ArtifactExplorerContext.ComponentOf(Record("t2", "tiltak2"), main).Should().Be("tiltak2", "without a recorded name: the source line key, as the server does");
        ArtifactExplorerContext.ComponentOf(Record("v2", "m2lb", "M2LB"), main).Should().BeNull("another version of the main application is not a component");
        ArtifactExplorerContext.ComponentOf(main, main).Should().BeNull();
        ArtifactExplorerContext.ComponentOf(Record("docs", null), main).Should().BeNull("an import without a known source line keeps its paths");
    }

    [Fact]
    public void Teknisk_testoversikt_places_a_components_source_scenario_in_the_component()
    {
        var api = new BirkNext.TestPlanning.DiscoveredScenario
        {
            CandidateId = "a", CapabilityId = BirkNext.TestPlanning.ScenarioOwnership.ApiContract, SourceIdentity = "tss-a", Component = "Tiltak 2",
            Evidence = [new("contract-operation", "src/Api/openapi.yaml#GET /items")],
        };
        BirkNext.Web.Services.TechnicalTestingDashboard.Classify([api]).Single().Modules.Should().Equal("[Tiltak 2]");
        BirkNext.Web.Services.TechnicalTestingDashboard.Classify([api with { Component = null }]).Single().Modules.Should().NotContain("[Tiltak 2]");
        BirkNext.TestPlanning.ModuleStructure.DisplayName("[Tiltak 2]").Should().Be("Tiltak 2");
    }

    [Fact]
    public void The_import_records_its_source_lines_name()
    {
        var lifecycle = new SddLifecycleState();
        var record = Record("t2", null);
        lifecycle.ProjectImports.Add(record);
        ImportVersioning.Record(lifecycle, record, new ProjectImportApplicationOutcome { ApplicationKey = "tiltak2", ApplicationName = "Tiltak 2" }, joinedExistingProject: true);
        record.SourceLineKey.Should().Be("tiltak2");
        record.SourceLineName.Should().Be("Tiltak 2");
    }
}
