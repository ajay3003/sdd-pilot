using Moq;
using BirkNext.ProjectImport;
using BirkNext.Web.Components.ProjectImport;
using BirkNext.Web.Services.ProjectImport;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// System Settings → Target Environments → Project → Project sources (2026-12-09): the project's sources with their ZIP files (found in the folder
/// or not), roles and specification format; everything editable; a removed source is saved without it; a refused save says why.
/// </summary>
public sealed class ProjectSourcesSettingsCardTests : BunitContext
{
    private sealed class FakeApi(ProjectSourcesView view) : IProjectSourcesApiService
    {
        public ProjectSourcesDefinition? Saved { get; private set; }
        public string? Refuse { get; set; }
        public Task<IReadOnlyList<ProjectSourcesView>> AllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ProjectSourcesView>>([view]);
        public Task<(ProjectSourcesView? View, string? Error)> SaveAsync(ProjectSourcesDefinition project, CancellationToken ct = default)
        {
            if (Refuse is { } problem) return Task.FromResult<(ProjectSourcesView?, string?)>((null, problem));
            Saved = project;
            return Task.FromResult<(ProjectSourcesView?, string?)>((view with { Project = project }, null));
        }
        public List<string> SeedCalls { get; } = [];
        public Task<(ProjectSourcesView? View, string? Error)> RestoreSeedAsync(string key, CancellationToken ct = default)
        {
            SeedCalls.Add("restore:" + key);
            return Task.FromResult<(ProjectSourcesView?, string?)>((view with { Project = view.Project with { Sources = [.. view.Project.Sources, new() { Name = "Terraform", Kind = ProjectSourceKind.Infrastructure, ZipFile = "T.zip" }] } }, null));
        }
        public Task<(ProjectSourcesView? View, string? Error)> ResetSeedAsync(string key, CancellationToken ct = default)
        {
            SeedCalls.Add("reset:" + key);
            return Task.FromResult<(ProjectSourcesView?, string?)>((view, null));
        }
        public Task<(byte[]? Bytes, string? Error)> ReadArchiveAsync(string key, string fileName, CancellationToken ct = default) => Task.FromResult<(byte[]?, string?)>((null, "not in this test"));
        public List<string?> Browsed { get; } = [];
        public Task<(ProjectSourcesFolderListing? Listing, string? Error)> BrowseAsync(string? path, CancellationToken ct = default)
        {
            Browsed.Add(path);
            ProjectSourcesFolderListing listing = path switch
            {
                null => new() { Folders = [new(@"C:\", @"C:\", 0), new(@"I:\", @"I:\", 0)] },
                @"I:\" => new() { Path = @"I:\", Folders = [new("Direktoratet", @"I:\Direktoratet", 0)] },
                @"I:\Direktoratet" => new() { Path = @"I:\Direktoratet", Parent = @"I:\", ZipFiles = 0, Folders = [new("LU", @"I:\Direktoratet\LU", 3)] },
                @"I:\Direktoratet\LU" => new() { Path = @"I:\Direktoratet\LU", Parent = @"I:\Direktoratet", ZipFiles = 3 },
                _ => new() { Path = path, Problem = $"{path} was not found. Is the drive connected?" },
            };
            return Task.FromResult<(ProjectSourcesFolderListing?, string?)>((listing, null));
        }
    }

    private static ProjectSourcesView View() => new()
    {
        Project = new()
        {
            Key = "m2lb", ProjectName = "M2LB", Folder = @"I:\Direktoratet\LU\M2LB", SeededFrom = "m2lb",
            Sources =
            [
                new() { Name = "M2LB", Kind = ProjectSourceKind.Project, ZipFile = "M2LB.zip", Roles = ["PrimaryApplicationSource"], SpecFormat = ProjectSourceSpecFormat.SpecKit },
                new() { Name = "Tiltak 2", Kind = ProjectSourceKind.Component, ZipFile = "Tiltak 2.zip", Roles = ["RelatedApplicationSource"] },
            ],
        },
        Files = [new("M2LB.zip", 11_000_000, DateTimeOffset.UnixEpoch)],
    };

    private (IRenderedComponent<ProjectSourcesSettingsCard> Cut, FakeApi Api) RenderCard()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var api = new FakeApi(View());
        Services.AddSingleton<IProjectSourcesApiService>(api);
        return (Render<ProjectSourcesSettingsCard>(), api);
    }

    [Fact]
    public void Each_source_shows_its_kind_zip_state_roles_and_format_and_the_seed_is_marked()
    {
        var (cut, _) = RenderCard();
        var rows = cut.FindAll("[data-testid=psrc-row]");
        rows.Select(r => r.GetAttribute("data-kind")).Should().Equal("Project", "Component");
        rows[0].QuerySelector("[data-testid=psrc-zip-state]")!.TextContent.Should().Be("Found");
        rows[1].QuerySelector("[data-testid=psrc-zip-state]")!.TextContent.Should().Be("File not found");
        rows[0].QuerySelector("[data-testid=psrc-role][data-role=PrimaryApplicationSource]")!.GetAttribute("aria-pressed").Should().Be("true");
        rows[0].QuerySelector("[data-testid=psrc-format]")!.GetAttribute("value").Should().Be("SpecKit");
        cut.Find("[data-testid=psrc-folder-state]").TextContent.Should().Contain("1 ZIP file found").And.Contain("Seeded (m2lb)");
    }

    [Fact]
    public void A_removed_source_and_a_changed_role_are_saved()
    {
        var (cut, api) = RenderCard();
        cut.FindAll("[data-testid=psrc-row]")[1].QuerySelector("[data-testid=psrc-remove]")!.Click();
        cut.Find("[data-testid=psrc-row] [data-testid=psrc-role][data-role=Contracts]").Click();
        cut.Find("[data-testid=psrc-save]").Click();
        api.Saved!.Sources.Should().ContainSingle().Which.Roles.Should().Equal("PrimaryApplicationSource", "Contracts");
        cut.Find("[data-testid=psrc-message]").TextContent.Should().Be("Saved.");
    }

    /// <summary>2026-12-09 (user): one line per source that opens to edit, «Save» at the top and only active when something changed.</summary>
    [Fact]
    public void Sources_are_one_line_each_and_Save_is_on_top_and_active_only_after_a_change()
    {
        var (cut, _) = RenderCard();
        cut.FindAll("[data-testid=psrc-row]").Should().OnlyContain(r => !r.HasAttribute("open"), "every source starts folded");
        cut.Find("[data-testid=psrc-row-summary]").TextContent.Should().Contain("M2LB").And.Contain("M2LB.zip").And.Contain("Spec Kit");
        cut.Find("[data-testid=psrc-actions] [data-testid=psrc-save]").TextContent.Trim().Should().Be("Save");
        cut.Find("[data-testid=psrc-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");
        cut.FindAll("[data-testid=psrc-dirty]").Should().BeEmpty();

        cut.Find("[data-testid=psrc-row] [data-testid=psrc-role][data-role=Contracts]").Click();
        cut.Find("[data-testid=psrc-save]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=psrc-dirty]").TextContent.Should().Be("Unsaved changes");
        cut.Find("[data-testid=psrc-row]").HasAttribute("open").Should().BeTrue("the edited source stays open");
    }

    /// <summary>2026-12-09 (user: «Folder with the ZIP files doesn't have a browse button»): «Browse…» walks the folders the backend sees.</summary>
    [Fact]
    public void Browse_walks_from_the_drives_to_a_folder_and_uses_it()
    {
        var (cut, api) = RenderCard();
        cut.Find("[data-testid=psrc-browse]").Click();
        cut.Find("[data-testid=psrc-browser]").TextContent.Should().Contain("was not found", "the saved folder is not connected: the drives are shown, with the reason");
        cut.FindAll("[data-testid=psrc-browse-folder]").Select(f => f.GetAttribute("data-path")).Should().Equal(@"C:\", @"I:\");
        cut.Find("[data-testid=psrc-browse-use]").HasAttribute("disabled").Should().BeTrue("the drive list is not a folder");
        cut.FindAll("[data-testid=psrc-browse-folder]")[1].Click();
        cut.Find("[data-testid=psrc-browse-folder]").Click();
        cut.Find("[data-testid=psrc-browse-folder]").Click();
        cut.Find("[data-testid=psrc-browse-current]").TextContent.Should().Be(@"I:\Direktoratet\LU");
        cut.Find("[data-testid=psrc-browse-zips]").TextContent.Should().Be("3 ZIP files here");
        cut.Find("[data-testid=psrc-browse-use]").Click();
        cut.FindAll("[data-testid=psrc-browser]").Should().BeEmpty();
        cut.Find("[data-testid=psrc-folder]").GetAttribute("value").Should().Be(@"I:\Direktoratet\LU");
        cut.Find("[data-testid=psrc-save]").HasAttribute("disabled").Should().BeFalse("the new folder is not saved yet");
        api.Browsed.Should().Equal(@"I:\Direktoratet\LU\M2LB", null, @"I:\",@"I:\Direktoratet", @"I:\Direktoratet\LU");
    }

    [Fact]
    public void A_refused_save_says_why_and_keeps_the_edit()
    {
        var (cut, api) = RenderCard();
        api.Refuse = "Give only the file name, not a path.";
        cut.Find("[data-testid=psrc-row] [data-testid=psrc-zip]").Change(@"..\M2LB.zip");
        cut.Find("[data-testid=psrc-save]").Click();
        cut.Find("[data-testid=psrc-error]").TextContent.Should().Be("Give only the file name, not a path.");
        cut.Find("[data-testid=psrc-row] [data-testid=psrc-zip]").GetAttribute("value").Should().Be(@"..\M2LB.zip");
    }

    /// <summary>2026-12-09 (one seeding rule): the seeded project wears the shared seed mark, «Restore seeded sources» only adds, and «Reset to default…»
    /// asks first and keeps the user's own sources (server side).</summary>
    [Fact]
    public void A_seeded_project_has_the_seed_mark_restore_and_reset_to_default_with_tooltips()
    {
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        confirm.Setup(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).ReturnsAsync(true);
        Services.AddSingleton(confirm.Object);
        var (cut, api) = RenderCard();
        var mark = cut.Find("[data-testid=psrc-seeded]");
        mark.ClassList.Should().Contain("ui-seed-tag");
        mark.GetAttribute("title").Should().Contain("Seeded when BirkNext reads the settings");
        cut.Find("[data-testid=psrc-restore-seed]").GetAttribute("title").Should().Contain("Sources you have now are not changed");
        cut.Find("[data-testid=psrc-reset-seed]").GetAttribute("title").Should().Contain("Sources you added yourself are kept");

        cut.Find("[data-testid=psrc-restore-seed]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=psrc-message]").TextContent.Should().Be("1 seeded source restored."));
        cut.Find("[data-testid=psrc-reset-seed]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=psrc-message]").TextContent.Should().Be("Reset to BirkNext's default."));
        api.SeedCalls.Should().Equal("restore:m2lb", "reset:m2lb");
        confirm.Verify(c => c.AskAsync(It.Is<BirkNext.Ui.ConfirmOptions>(o => o.Message!.Contains("Sources you added yourself are kept"))), Times.Once);
    }

    [Fact]
    public void Reset_to_default_does_nothing_when_the_question_is_answered_no()
    {
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        confirm.Setup(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).ReturnsAsync(false);
        Services.AddSingleton(confirm.Object);
        var (cut, api) = RenderCard();
        cut.Find("[data-testid=psrc-reset-seed]").Click();
        api.SeedCalls.Should().BeEmpty();
    }
}
