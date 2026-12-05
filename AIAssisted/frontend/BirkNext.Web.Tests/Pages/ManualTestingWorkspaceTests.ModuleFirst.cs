using Bunit;
using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-06 («In Manual Testing show empty Module as default. Now it shows Alle moduler which takes a lot of time»): with no module chosen,
/// Testoversikt and Finn og forstå show an empty «Velg modul» and read nothing for the whole project. Choosing a module, or «Alle moduler»
/// explicitly, loads it.
/// </summary>
public sealed partial class ManualTestingWorkspaceTests
{
    private ArtifactExplorerState _moduleState = null!;

    private void SetupModules()
    {
        var skole = new ExplorerArtifact("school-spec", WorkspaceArtifactType.Specification, "Skole", "spec.md", Skole,
            ExplorerArtifactSource.Workspace, "ProjectImport", 1, 1, "Draft", ExplorerArtifactCurrentness.Current, null, Module: "SkoleService");
        var front = new ExplorerArtifact("front-spec", WorkspaceArtifactType.Specification, "Frontend", "spec.md", Front,
            ExplorerArtifactSource.Workspace, "ProjectImport", 1, 1, "Draft", ExplorerArtifactCurrentness.Current, null, Module: "Frontend");
        IReadOnlyList<ArtifactModuleRoleState> modules = [new("Frontend", 1, null, null), new("SkoleService", 1, null, null)];
        ArtifactExplorerState State(string? module) => new(WorkspaceArtifactType.Specification, ExplorerArtifactStatus.SelectionRequired, "library", "Library",
            module switch { "Frontend" => [front], "SkoleService" => [skole], _ => [front, skole] }, null, Modules: modules, Module: module);
        _moduleState = State(null);
        var explorer = new Mock<IArtifactExplorerContext>();
        explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => _moduleState);
        explorer.Setup(x => x.ClearSelectionAsync(It.IsAny<WorkspaceArtifactType>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        explorer.Setup(x => x.SelectModuleAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string? module, CancellationToken _) => _moduleState = State(module)).Returns(Task.CompletedTask);
        Services.AddSingleton(explorer.Object);
        Services.AddSingleton(new ScopeSaveTracker());
    }

    [Fact]
    public void Testoversikt_waits_for_a_module_instead_of_reading_the_whole_project()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        SetupModules();

        var cut = Open<ManualTesting>("manual-testing");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-choose-module]").TextContent.Should().Contain("Velg en modul"));
        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("");
        cut.FindAll("[data-testid=mto-kpi]").Should().BeEmpty();
        _plans.Verify(x => x.OverviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is read for the whole project");

        cut.Find("[data-testid=ssp-module]").Change("SkoleService");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] .mto-kpi-v").TextContent.Should().Be("3"));
        cut.FindAll("[data-testid=mto-choose-module]").Should().BeEmpty();
    }

    [Fact]
    public void Testoversikt_reads_the_whole_project_after_Alle_moduler_is_chosen()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        SetupModules();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-choose-module]"));

        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] .mto-kpi-v").TextContent.Should().Be("4"));
        cut.Find("[data-testid=ssp-module]").GetAttribute("value").Should().Be("(all-modules)");
    }

    [Fact]
    public void Finn_og_forsta_waits_for_a_module_before_it_reads_scenarios()
    {
        Setup([Summary()], Discovery(3));
        SetupModules();

        var cut = Open<ManualTestingDiscover>("manual-testing/discover");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtd-choose-module]").TextContent.Should().Contain("Velg en modul"));
        _plans.Verify(x => x.LastDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "no discovery is read for the whole project");

        cut.Find("[data-testid=ssp-module]").Change("SkoleService");

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mtd-choose-module]").Should().BeEmpty());
        _plans.Verify(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }
}
