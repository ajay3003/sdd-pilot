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
        ProjectSourcesQueue.Blocked([], false).Should().Be("Velg minst én ZIP-fil.");
        ProjectSourcesQueue.Blocked([Common], false).Should().Contain("prosjektets ZIP-fil først");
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

    /// <summary>2026-12-09 bug («Modul combobox shows no components»): after the queue the PROJECT's import is shown again — not the last component
    /// imported — so the module lists read the project with its components.</summary>
    [Fact]
    public void After_the_queue_the_projects_own_import_is_shown_not_the_last_component()
    {
        var t = DateTimeOffset.Parse("2026-12-09T08:00:00Z");
        var lifecycle = new BirkNext.Web.Models.SddLifecycleState
        {
            Applications = [new() { Id = "app", Name = "M2LB" }],
            ProjectImports =
            [
                new() { ImportId = "old-m2lb", ApplicationId = "app", ProjectName = "M2LB", ArchiveFileName = "M2LB.zip", ImportedAt = t.AddDays(-1) },
                new() { ImportId = "m2lb", ApplicationId = "app", ProjectName = "M2LB", ArchiveFileName = "M2LB.zip", ImportedAt = t },
                new() { ImportId = "tiltak", ApplicationId = "app", ProjectName = "Tiltak 2", ArchiveFileName = "Tiltak 2.zip", ImportedAt = t.AddMinutes(2) },
                new() { ImportId = "iac", ApplicationId = "app", ProjectName = "Terraform", ArchiveFileName = "Terraform-iac-m2lb.zip", ImportedAt = t.AddMinutes(4) },
                new() { ImportId = "other", ApplicationId = "other-app", ProjectName = "M2LB", ArchiveFileName = "M2LB.zip", ImportedAt = t.AddMinutes(5) },
            ],
            CurrentProjectImportId = "iac",
        };
        ProjectSourcesQueue.ProjectImportToShow(lifecycle, View()).Should().Be("m2lb", "the newest import of the project's own ZIP in the project");
        ProjectSourcesQueue.ProjectImportToShow(new BirkNext.Web.Models.SddLifecycleState(), View()).Should().BeNull("nothing imported: nothing changes");
    }

    /// <summary>2026-12-13 (full workflow run): the project's ZIP was «Allerede importert» while another version of the project (a smaller cut
    /// imported as the same M2LB.zip) was current. The earlier import with the chosen ZIP's content is shown — also when a component was imported
    /// in the same go, where the newest import with the same file name (the other version) used to win.</summary>
    [Fact]
    public void A_project_zip_already_imported_shows_the_import_with_its_content()
    {
        var t = DateTimeOffset.Parse("2026-12-13T08:00:00Z");
        var lifecycle = new BirkNext.Web.Models.SddLifecycleState
        {
            Applications = [new() { Id = "app", Name = "M2LB" }],
            ProjectImports =
            [
                new() { ImportId = "full", ApplicationId = "app", ProjectName = "M2LB", ArchiveFileName = "M2LB.zip", ImportedAt = t.AddHours(-2) },
                new() { ImportId = "cut", ApplicationId = "app", ProjectName = "M2LB", ArchiveFileName = "M2LB.zip", ImportedAt = t.AddHours(-1) },
                new() { ImportId = "common", ApplicationId = "app", ProjectName = "M2LB.Common", ArchiveFileName = "M2LB.Common.zip", ImportedAt = t },
            ],
            CurrentProjectImportId = "cut",
        };
        ProjectSourcesQueueItem Item(ProjectSourceDefinition s, QueueItemState state, string? existing = null) => new(s) { State = state, ExistingImportId = existing };

        ProjectSourcesQueue.ImportToShowAfter(lifecycle, View(), [Item(Project, QueueItemState.AlreadyImported, "full"), Item(Common, QueueItemState.AlreadyImported, "common")])
            .Should().Be("full", "the content the tester chose, not the version that happened to be current");
        ProjectSourcesQueue.ImportToShowAfter(lifecycle, View(), [Item(Project, QueueItemState.AlreadyImported, "full"), Item(Common, QueueItemState.Imported)])
            .Should().Be("full", "a component imported in the same go does not bring the other version back");
        ProjectSourcesQueue.ImportToShowAfter(lifecycle, View(), [Item(Project, QueueItemState.Imported), Item(Common, QueueItemState.AlreadyImported, "common")])
            .Should().Be("cut", "a new project import: its newest import of the project's own ZIP, as before");
        ProjectSourcesQueue.ImportToShowAfter(lifecycle, View(), [Item(Project, QueueItemState.ImportedWithNotes), Item(Common, QueueItemState.AlreadyImported, "common")])
            .Should().Be("cut", "imported with notes is imported");
        ProjectSourcesQueue.ImportToShowAfter(lifecycle, View(), [Item(Project, QueueItemState.AlreadyImported, "gone"), Item(Common, QueueItemState.AlreadyImported, "common")])
            .Should().BeNull("an earlier import that is not recorded in this workspace cannot be shown: nothing changes");
        ProjectSourcesQueue.ImportToShowAfter(lifecycle, View(), [Item(Common, QueueItemState.AlreadyImported, "common")])
            .Should().BeNull("nothing imported and no project ZIP chosen: nothing changes");
    }

    /// <summary>2026-12-09: each ZIP has its own format (one Spec Kit, one OpenSpec, one without specifications in the same import). An explicit format
    /// wins over what the ZIP looks like, and the queue says so; «Detect from the ZIP» never adds a note.</summary>
    [Fact]
    public void Each_source_keeps_its_own_format_and_a_mismatch_with_the_zip_is_said()
    {
        ProjectSourcesQueue.FormatLabel(ProjectSourceSpecFormat.None).Should().Be("Detect from the ZIP");
        ProjectSourcesQueue.FormatNote(ProjectSourceSpecFormat.SpecKit, BirkNext.Specifications.SpecificationFormatDetectionKind.SpecKit).Should().BeNull();
        ProjectSourcesQueue.FormatNote(ProjectSourceSpecFormat.None, BirkNext.Specifications.SpecificationFormatDetectionKind.OpenSpec).Should().BeNull("detect uses what was found");
        ProjectSourcesQueue.FormatNote(ProjectSourceSpecFormat.Mixed, BirkNext.Specifications.SpecificationFormatDetectionKind.Both).Should().BeNull("per module reads both");
        ProjectSourcesQueue.FormatNote(ProjectSourceSpecFormat.SpecKit, BirkNext.Specifications.SpecificationFormatDetectionKind.None).Should().BeNull("nothing to compare with");
        ProjectSourcesQueue.FormatNote(ProjectSourceSpecFormat.SpecKit, BirkNext.Specifications.SpecificationFormatDetectionKind.OpenSpec)
            .Should().Be("Lest som Spec Kit, slik det er satt for denne kilden; ZIP-en ser ut som OpenSpec.");
    }
}
