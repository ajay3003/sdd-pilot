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
        public Task<(byte[]? Bytes, string? Error)> ReadArchiveAsync(string key, string fileName, CancellationToken ct = default) => Task.FromResult<(byte[]?, string?)>((null, "not in this test"));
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
        cut.Find("[data-testid=psrc-folder-state]").TextContent.Should().Contain("1 ZIP file found").And.Contain("From BirkNext (m2lb)");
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
}
