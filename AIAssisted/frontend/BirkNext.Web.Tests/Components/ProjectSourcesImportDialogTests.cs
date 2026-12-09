using BirkNext.ProjectImport;
using BirkNext.Web.Components.ProjectImport;
using BirkNext.Web.Services;
using BirkNext.Web.Services.ProjectImport;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-09 (user: «Bug, I have already chosen Project zip, why button is disabled»): the project's ZIP is preselected, and clicking its chip
/// used to unselect it, so «Import» stayed disabled. While the project is not imported, the project ZIP is a single required choice; the blocked
/// footer offers the fix in one click.
/// </summary>
public sealed class ProjectSourcesImportDialogTests : BunitContext
{
    private static readonly ProjectSourcesView View = new()
    {
        Project = new ProjectSourcesDefinition
        {
            Key = "m2lb", ProjectName = "M2LB", Folder = @"C:\zips",
            Sources =
            [
                new() { Name = "M2LB", Kind = ProjectSourceKind.Project, ZipFile = "M2LB.zip" },
                new() { Name = "M2LB.Common", Kind = ProjectSourceKind.Component, ZipFile = "M2LB.Common.zip" },
            ],
        },
        Files = [new("M2LB.zip", 1000, DateTimeOffset.UnixEpoch), new("M2LB.Common.zip", 1000, DateTimeOffset.UnixEpoch)],
    };

    public ProjectSourcesImportDialogTests()
    {
        var repository = new WorkspaceArtifactRepository();
        var sources = new Mock<IProjectSourcesApiService>();
        sources.Setup(s => s.AllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([View]);
        Services.AddSingleton(sources.Object);
        Services.AddSingleton(repository);
        Services.AddSingleton(new ProjectImportActivation(repository));
        Services.AddSingleton(Mock.Of<IProjectImportApiService>());
        Services.AddSingleton(Mock.Of<IWorkspaceAutoSaveService>());
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        Services.AddScoped<BirkNext.Web.Services.Operations.BackgroundOperationService>(_ => new BirkNext.Web.Services.Operations.BackgroundOperationService());
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new BirkNext.Web.Models.FrontendAnalysisContext { ActiveProfile = new BirkNext.Web.Models.FrontendAnalysisProfile { Id = "dev", Name = "M2LB" } });
        Services.AddSingleton(context.Object);
        Services.AddSingleton(Mock.Of<ITechnologyCoverageApiService>());
        Services.AddSingleton(Mock.Of<IFrontendAnalysisSettingsService>());
        Services.AddScoped<ProjectApplicabilityState>();
        Services.AddScoped<ProjectImportSession>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static bool Disabled(IRenderedComponent<ProjectSourcesImportDialog> cut) => cut.Find("[data-testid=psi-import]").HasAttribute("disabled");

    [Fact]
    public void Clicking_the_preselected_project_ZIP_keeps_it_chosen()
    {
        var cut = Render<ProjectSourcesImportDialog>();
        var chip = cut.WaitForElement("[data-testid=psi-chip][data-file='M2LB.zip']");
        chip.GetAttribute("aria-pressed").Should().Be("true", "the project's ZIP is preselected");
        Disabled(cut).Should().BeFalse();

        chip.Click();

        cut.Find("[data-testid=psi-chip][data-file='M2LB.zip']").GetAttribute("aria-pressed").Should().Be("true", "a required single choice is not a toggle");
        Disabled(cut).Should().BeFalse();
        cut.Find("[data-testid=psi-import]").TextContent.Should().Contain("Importer 1 kilde");
    }

    [Fact]
    public void Adding_a_component_keeps_the_project_and_the_import_enabled()
    {
        var cut = Render<ProjectSourcesImportDialog>();
        cut.WaitForElement("[data-testid=psi-chip][data-file='M2LB.zip']");
        cut.FindAll("[data-testid=psi-tabs] [role=tab]")[1].Click();
        cut.Find("[data-testid=psi-chip][data-file='M2LB.Common.zip']").Click();
        Disabled(cut).Should().BeFalse();
        cut.Find("[data-testid=psi-import]").TextContent.Should().Contain("Importer 2 kilder");
        cut.FindAll("[data-testid=psi-use-project]").Should().BeEmpty("nothing to fix while the project is chosen");
    }
}
