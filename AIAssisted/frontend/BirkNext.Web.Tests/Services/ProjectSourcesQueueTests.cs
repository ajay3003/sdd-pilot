using BirkNext.ProjectImport;
using BirkNext.Web.Services.ProjectImport;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Project Sources → Import from folder (2026-12-09): the ZIP files of the project's folder are the suggestions of each tab (the seeded source's
/// file first, then the folder's other ZIP files); the chosen ones are imported in one go with the project first; a component already imported
/// gets a new version; nothing is guessed from a file name.
/// </summary>
public sealed class ProjectSourcesQueueTests
{
    private static readonly ProjectSourceDefinition Project = new() { Name = "M2LB", Kind = ProjectSourceKind.Project, ZipFile = "M2LB.zip", Roles = ["PrimaryApplicationSource"], SpecFormat = ProjectSourceSpecFormat.SpecKit };
    private static readonly ProjectSourceDefinition Common = new() { Name = "M2LB.Common", Kind = ProjectSourceKind.Component, ZipFile = "M2LB.Common.zip", Roles = ["SupportingSource"] };
    private static readonly ProjectSourceDefinition Tiltak = new() { Name = "Tiltak 2", Kind = ProjectSourceKind.Component, ZipFile = "Tiltak 2.zip", Roles = ["RelatedApplicationSource", "Contracts"] };
    private static readonly ProjectSourceDefinition Iac = new() { Name = "Terraform iac-m2lb", Kind = ProjectSourceKind.Infrastructure, ZipFile = "Terraform-iac-m2lb.zip", Roles = ["Infrastructure"] };

    private static ProjectSourcesView View(params string[] files) => new()
    {
        Project = new() { Key = "m2lb", ProjectName = "M2LB", Folder = @"I:\Direktoratet\LU\M2LB", Sources = [Project, Common, Tiltak, Iac] },
        Files = [.. files.Select(f => new ProjectSourceFile(f, 1024, DateTimeOffset.UnixEpoch))],
    };

    [Fact]
    public void The_project_is_imported_first_then_components_then_infrastructure_each_in_the_order_chosen()
    {
        var queue = new[] { Iac, Tiltak, Project, Common }.Select(s => new ProjectSourcesQueueItem(s));
        ProjectSourcesQueue.Order(queue).Select(i => i.Source.Name).Should().Equal("M2LB", "Tiltak 2", "M2LB.Common", "Terraform iac-m2lb");
    }

    [Fact]
    public void Each_tab_suggests_its_seeded_files_then_the_folders_other_zip_files()
    {
        var view = View("M2LB.zip", "M2LB.Common.zip", "Terraform-iac-m2lb.zip", "Extra.zip");
        var components = ProjectSourcesQueue.Suggestions(view, ProjectSourceKind.Component);
        components.Select(s => (s.Source.ZipFile, s.Found, s.Seeded)).Should().Equal(
            ("M2LB.Common.zip", true, true), ("Tiltak 2.zip", false, true), ("Extra.zip", true, false));
        components.Last().Source.Kind.Should().Be(ProjectSourceKind.Component, "a ZIP no source names is offered as a source of the tab it is chosen in");
        components.Last().Source.Name.Should().Be("Extra");
        ProjectSourcesQueue.Suggestions(view, ProjectSourceKind.Infrastructure).Last().Source.Roles.Should().Equal("Infrastructure");
        ProjectSourcesQueue.Suggestions(view, ProjectSourceKind.Project).First().Should().Match<ProjectSourceSuggestion>(s => s.Seeded && s.Found && s.Source.ZipFile == "M2LB.zip");
    }

    [Fact]
    public void Components_wait_for_the_project_unless_it_is_already_imported()
    {
        ProjectSourcesQueue.Blocked([], false).Should().Be("Choose at least one ZIP file.");
        ProjectSourcesQueue.Blocked([Common], false).Should().Contain("project's ZIP file first");
        ProjectSourcesQueue.Blocked([Common], projectAlreadyImported: true).Should().BeNull();
        ProjectSourcesQueue.Blocked([Project, Common, Iac], false).Should().BeNull();
    }

    [Fact]
    public void A_component_with_the_same_identity_or_name_gets_a_new_version_otherwise_it_is_new()
    {
        ProjectSourcesQueue.ComponentChoice(null, Common).Mode.Should().Be(ProjectImportApplicationMode.NewApplication);
        var same = new ProjectImportApplicationOptions { SameIdentityAs = "m2lb.common" };
        ProjectSourcesQueue.ComponentChoice(same, Common).Should().Be(new ProjectImportApplicationChoice(ProjectImportApplicationMode.NewVersion, "m2lb.common"));
        var named = new ProjectImportApplicationOptions { Applications = [new KnownApplication { Key = "k-tiltak", Name = "Tiltak 2" }] };
        ProjectSourcesQueue.ComponentChoice(named, Tiltak).Should().Be(new ProjectImportApplicationChoice(ProjectImportApplicationMode.NewVersion, "k-tiltak"));
        ProjectSourcesQueue.ComponentChoice(named, Common).Mode.Should().Be(ProjectImportApplicationMode.NewApplication);
    }

    [Fact]
    public void Roles_and_formats_come_from_the_settings_and_an_unknown_role_is_ignored()
    {
        ProjectSourcesQueue.Roles(Tiltak).Should().Equal(PackageEvidenceRole.RelatedApplicationSource, PackageEvidenceRole.Contracts);
        ProjectSourcesQueue.Roles(Common with { Roles = ["SupportingSource", "Nonsense"] }).Should().Equal(PackageEvidenceRole.SupportingSource);
        ProjectSourcesQueue.ToFormat(ProjectSourceSpecFormat.None).Should().BeNull("a source without a specification keeps what the archive shows");
        ProjectSourcesQueue.ToFormat(ProjectSourceSpecFormat.SpecKit).Should().Be(BirkNext.Specifications.SpecificationFormat.SpecKit);
    }
}
