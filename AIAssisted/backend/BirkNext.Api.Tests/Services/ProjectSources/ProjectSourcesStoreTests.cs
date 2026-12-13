using BirkNext.Api.Services.ProjectSources;
using BirkNext.ProjectImport;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.ProjectSources;

/// <summary>
/// Project Sources (2026-12-09): the M2LB seed (project, components, infrastructure with their ZIP files in I:\Direktoratet\LU\M2LB\Test-packages) is applied
/// once and only adds what is missing; everything stays editable and a removed source never comes back. The folder is only read: its ZIP files
/// are listed, and one is opened by its plain file name — never a path, never a file outside the folder or over the limit.
/// </summary>
public sealed class ProjectSourcesStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-project-sources-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Folder(params string[] zips)
    {
        var folder = Path.Combine(_dir, "share", "M2LB");
        Directory.CreateDirectory(folder);
        foreach (var zip in zips) File.WriteAllBytes(Path.Combine(folder, zip), [0x50, 0x4b, 5, 6]);
        return folder;
    }

    private static ProjectSourcesDefinition Seed(string folder) => new()
    {
        Key = "m2lb", ProjectName = "M2LB", Folder = folder, SeededFrom = "m2lb",
        Sources =
        [
            new() { Name = "M2LB", Kind = ProjectSourceKind.Project, ZipFile = "M2LB.zip", Roles = ["PrimaryApplicationSource"], SpecFormat = ProjectSourceSpecFormat.SpecKit },
            new() { Name = "Tiltak 2", Kind = ProjectSourceKind.Component, ZipFile = "Tiltak 2.zip", Roles = ["RelatedApplicationSource"] },
            new() { Name = "Terraform iac-m2lb", Kind = ProjectSourceKind.Infrastructure, ZipFile = "Terraform-iac-m2lb.zip", Roles = ["Infrastructure"] },
        ],
    };

    private ProjectSourcesStore Store(params ProjectSourcesDefinition[] seeds) => new(Path.Combine(_dir, "settings"), seeds);

    [Fact]
    public void The_embedded_M2LB_seed_has_one_project_its_components_and_its_infrastructure_in_the_shared_folder()
    {
        var seed = ProjectSourcesStore.EmbeddedSeeds().Should().ContainSingle(s => s.Key == "m2lb").Subject;
        seed.ProjectName.Should().Be("M2LB");
        seed.Folder.Should().Be(@"I:\Direktoratet\LU\M2LB\Test-packages");
        seed.Sources.Should().ContainSingle(s => s.Kind == ProjectSourceKind.Project).Which.Should().Match<ProjectSourceDefinition>(s =>
            s.ZipFile == "M2LB.zip" && s.SpecFormat == ProjectSourceSpecFormat.SpecKit && s.Roles.Contains("PrimaryApplicationSource"));
        seed.Sources.Where(s => s.Kind == ProjectSourceKind.Component).Select(s => s.ZipFile).Should().BeEquivalentTo("M2LB.Common.zip", "Tiltak 2 - Sikkert digitalt økosystem.zip");
        seed.Sources.Where(s => s.Kind == ProjectSourceKind.Infrastructure).Should().HaveCount(5).And.OnlyContain(s => s.Roles.Contains("Infrastructure"));
        ProjectSourcesStore.Validate(seed).Should().BeNull();
    }

    [Fact]
    public void A_seed_is_applied_once_stays_editable_and_a_removed_source_is_never_added_back()
    {
        var folder = Folder();
        var store = Store(Seed(folder));
        store.All().Should().ContainSingle().Which.Sources.Should().HaveCount(3);

        var edited = store.Find("m2lb")! with { Sources = [.. store.Find("m2lb")!.Sources.Where(s => s.Kind != ProjectSourceKind.Infrastructure)] };
        edited = edited with { Sources = [.. edited.Sources.Select(s => s.Kind == ProjectSourceKind.Component ? s with { ZipFile = "Tiltak 2 v2.zip" } : s)] };
        store.Save(edited).Should().BeNull();

        var again = Store(Seed(folder));                                 // a restart: the seed is read again
        var sources = again.Find("m2lb")!.Sources;
        sources.Should().HaveCount(2, "the removed infrastructure source is not added back");
        sources.Single(s => s.Kind == ProjectSourceKind.Component).ZipFile.Should().Be("Tiltak 2 v2.zip", "the user's edit is kept");
        again.Find("m2lb")!.SeededFrom.Should().Be("m2lb");
    }

    [Fact]
    public void A_newer_seed_adds_only_its_new_sources()
    {
        var folder = Folder();
        Store(Seed(folder)).All();
        var newer = Seed(folder) with { Sources = [.. Seed(folder).Sources, new() { Name = "M2LB.Common", Kind = ProjectSourceKind.Component, ZipFile = "M2LB.Common.zip" }] };
        Store(newer).Find("m2lb")!.Sources.Select(s => s.Name).Should().Equal("M2LB", "Tiltak 2", "Terraform iac-m2lb", "M2LB.Common");
    }

    [Fact]
    public void The_view_lists_the_folder_zip_files_and_says_when_the_folder_is_not_there()
    {
        var folder = Folder("M2LB.zip", "Other.zip");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");
        var view = Store(Seed(folder)).View("m2lb")!;
        view.FolderState.Should().Be("ok");
        view.Files.Select(f => f.FileName).Should().BeEquivalentTo("M2LB.zip", "Other.zip");

        var missing = new ProjectSourcesStore(Path.Combine(_dir, "settings-other"), [Seed(Path.Combine(_dir, "not-connected"))]).View("m2lb")!;
        missing.FolderState.Should().Be("missing");
        missing.FolderProblem.Should().Contain("was not found");
        missing.Files.Should().BeEmpty();
    }

    [Theory]
    [InlineData(@"..\secret.zip")]
    [InlineData(@"sub\M2LB.zip")]
    [InlineData("../M2LB.zip")]
    [InlineData(@"C:\Windows\win.zip")]
    [InlineData("M2LB.exe")]
    [InlineData("")]
    public void Only_a_plain_zip_file_name_in_the_folder_is_opened(string file)
    {
        var store = Store(Seed(Folder("M2LB.zip")));
        var (stream, problem) = store.Open("m2lb", file, 1024);
        stream.Should().BeNull();
        problem.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void A_zip_in_the_folder_is_opened_for_reading_and_a_missing_or_too_large_one_is_refused()
    {
        var store = Store(Seed(Folder("M2LB.zip")));
        var (stream, problem) = store.Open("m2lb", "M2LB.zip", 1024);
        problem.Should().BeNull();
        using (stream) stream!.CanWrite.Should().BeFalse();
        store.Open("m2lb", "Gone.zip", 1024).Problem.Should().Contain("was not found");
        store.Open("m2lb", "M2LB.zip", 2).Problem.Should().Contain("larger than");
        store.Open("unknown", "M2LB.zip", 1024).Problem.Should().Contain("not set up");
    }

    /// <summary>2026-12-10: the folder I:\Direktoratet\LU\M2LB also finds the packages in I:\Direktoratet\LU\M2LB\Test-packages.</summary>
    [Fact]
    public void Zip_files_in_subfolders_are_found_and_opened_and_the_nearest_copy_of_a_name_wins()
    {
        var folder = Folder("M2LB.zip");
        var packages = Path.Combine(folder, "Test-packages");
        Directory.CreateDirectory(Path.Combine(packages, "old"));
        File.WriteAllBytes(Path.Combine(packages, "Terraform-iac-m2lb.zip"), [0x50, 0x4b, 5, 6]);
        File.WriteAllBytes(Path.Combine(packages, "M2LB.zip"), [0x50, 0x4b, 5, 6, 0, 0, 0, 0]);
        File.WriteAllBytes(Path.Combine(packages, "old", "Tiltak 2.zip"), [0x50, 0x4b, 5, 6]);
        var store = Store(Seed(folder));

        store.View("m2lb")!.Files.Select(f => f.FileName).Should().BeEquivalentTo(["M2LB.zip", "Terraform-iac-m2lb.zip", "Tiltak 2.zip"]);
        ProjectSourcesStore.ZipFiles(folder).Single(f => f.Name == "M2LB.zip").DirectoryName.Should().Be(folder, "the copy in the folder itself is nearest");
        var (stream, problem) = store.Open("m2lb", "Tiltak 2.zip", 1024);
        problem.Should().BeNull();
        using (stream) stream!.Name.Should().Be(Path.Combine(packages, "old", "Tiltak 2.zip"));
    }

    /// <summary>2026-12-13 (user: «M2LB-storystatus-v1.zip» offered next to M2LB.zip): a folder with the .birknext-ignore marker — journey and
    /// test-only ZIPs — is left out with its subfolders, while real sources at the top and in ordinary subfolders are still found.</summary>
    [Fact]
    public void Zip_files_in_a_folder_marked_birknext_ignore_and_its_subfolders_are_not_suggested_or_opened()
    {
        var folder = Folder("M2LB.zip", "M2LB.Common.zip");
        var packages = Directory.CreateDirectory(Path.Combine(folder, "Test-packages")).FullName;
        File.WriteAllBytes(Path.Combine(packages, "Terraform-iac-m2lb.zip"), [0x50, 0x4b, 5, 6]);
        var journey = Directory.CreateDirectory(Path.Combine(folder, "journey-data", "story-status")).FullName;
        File.WriteAllText(Path.Combine(folder, "journey-data", ProjectSourcesStore.IgnoreMarker), "");
        File.WriteAllBytes(Path.Combine(journey, "M2LB-storystatus-v1.zip"), [0x50, 0x4b, 5, 6]);
        File.WriteAllBytes(Path.Combine(journey, "M2LB-storystatus-v2.zip"), [0x50, 0x4b, 5, 6]);
        var marked = Directory.CreateDirectory(Path.Combine(packages, "fixtures")).FullName;
        File.WriteAllText(Path.Combine(marked, ProjectSourcesStore.IgnoreMarker), "");
        File.WriteAllBytes(Path.Combine(marked, "Fixture.zip"), [0x50, 0x4b, 5, 6]);
        var store = Store(Seed(folder));

        store.View("m2lb")!.Files.Select(f => f.FileName).Should().BeEquivalentTo(["M2LB.zip", "M2LB.Common.zip", "Terraform-iac-m2lb.zip"]);
        store.Open("m2lb", "M2LB-storystatus-v1.zip", 1024).Problem.Should().Contain("was not found");
        store.Open("m2lb", "Fixture.zip", 1024).Problem.Should().Contain("was not found");
    }

    [Fact]
    public void Saving_refuses_two_project_sources_a_path_as_file_name_and_a_relative_folder()
    {
        var store = Store(Seed(Folder()));
        var seed = store.Find("m2lb")!;
        store.Save(seed with { Sources = [.. seed.Sources, new() { Name = "Second", Kind = ProjectSourceKind.Project, ZipFile = "Second.zip" }] })
            .Should().Contain("one project source");
        store.Save(seed with { Sources = [new() { Name = "M2LB", Kind = ProjectSourceKind.Project, ZipFile = @"..\M2LB.zip" }] })
            .Should().Contain("not a path");
        store.Save(seed with { Folder = @"relative\folder" }).Should().Contain("full folder path");
        store.Save(seed with { Sources = [.. seed.Sources, seed.Sources[1] with { ZipFile = "x.zip" }] }).Should().Contain("Two sources are named");
    }

    /// <summary>2026-12-09 «Browse…»: folder names (hidden ones left out) with their ZIP counts, the drives without a path, and a reason for a path
    /// that is not a usable folder. Nothing is written.</summary>
    [Fact]
    public void Browse_lists_folders_with_their_zip_counts_and_says_why_a_path_cannot_be_listed()
    {
        var root = Path.Combine(_dir, "browse");
        Directory.CreateDirectory(Path.Combine(root, "M2LB"));
        Directory.CreateDirectory(Path.Combine(root, "Empty"));
        var hidden = Directory.CreateDirectory(Path.Combine(root, ".git"));
        hidden.Attributes |= FileAttributes.Hidden;
        File.WriteAllBytes(Path.Combine(root, "M2LB", "M2LB.zip"), [1]);
        File.WriteAllBytes(Path.Combine(root, "M2LB", "Tiltak 2.zip"), [1]);
        File.WriteAllBytes(Path.Combine(root, "top.zip"), [1]);

        var listing = ProjectSourcesStore.Browse(root);
        listing.Problem.Should().BeNull();
        listing.Path.Should().Be(root);
        listing.ZipFiles.Should().Be(1);
        listing.Folders.Select(f => (f.Name, f.ZipFiles)).Should().Equal(("Empty", 0), ("M2LB", 2));
        listing.Parent.Should().Be(_dir);

        ProjectSourcesStore.Browse(null).Folders.Should().NotBeEmpty("the drives");
        ProjectSourcesStore.Browse(@"relative\folder").Problem.Should().Contain("full folder path");
        ProjectSourcesStore.Browse(Path.Combine(root, "missing")).Problem.Should().Contain("was not found");
    }

    /// <summary>2026-12-09: Restore seeded sources only adds what was removed; Reset to default rolls back the seeded sources and the folder and keeps
    /// the sources the user added.</summary>
    [Fact]
    public void Restore_adds_only_removed_seeded_sources_and_reset_keeps_the_users_own_sources()
    {
        var folder = Folder();
        var store = Store(Seed(folder));
        var project = store.Find("m2lb")!;
        var own = new ProjectSourceDefinition { Name = "Egen", Kind = ProjectSourceKind.Component, ZipFile = "Egen.zip" };
        store.Save(project with
        {
            Folder = Path.Combine(_dir, "other"),
            Sources = [project.Sources[0] with { SpecFormat = ProjectSourceSpecFormat.OpenSpec }, project.Sources[1], own],
        }).Should().BeNull();
        store.Find("m2lb")!.Sources.Select(s => s.Name).Should().Equal("M2LB", "Tiltak 2", "Egen");

        store.RestoreSeed("m2lb").Should().Equal("Terraform iac-m2lb");
        var restored = store.Find("m2lb")!;
        restored.Sources.Single(s => s.Name == "M2LB").SpecFormat.Should().Be(ProjectSourceSpecFormat.OpenSpec, "Restore never changes a kept source");
        restored.Sources.Should().Contain(s => s.Name == "Egen");

        store.ResetSeed("m2lb").Should().BeTrue();
        var reset = store.Find("m2lb")!;
        reset.Folder.Should().Be(folder);
        reset.Sources.Single(s => s.Name == "M2LB").SpecFormat.Should().Be(ProjectSourceSpecFormat.SpecKit, "the seeded source is rolled back");
        reset.Sources.Select(s => s.Name).Should().Equal("M2LB", "Tiltak 2", "Terraform iac-m2lb", "Egen");
        store.RestoreSeed("nope").Should().BeNull();
        store.ResetSeed("nope").Should().BeFalse();
    }
}
