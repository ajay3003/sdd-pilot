using BirkNext.Web.Components;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-06 (user: «I think we should have shared combobox»; «default filters selection should give the best user experience»): one module combobox
/// for the testing pages, the explorers and every page's module filter — the same choices and words everywhere, in the page's language, and a
/// page's own filter starting on the module the person already works in.
/// </summary>
public sealed class ModuleComboboxTests : BunitContext
{
    private static readonly IReadOnlyList<ModuleCombobox.Choice> Modules = ModuleCombobox.Of(["AutorisasjonService", "SkoleService"]);

    private static ArtifactExplorerState State(string module) =>
        new(WorkspaceArtifactType.Specification, ExplorerArtifactStatus.Loaded, "p", "P", [], Module: module);

    private static IEnumerable<string> Texts(IRenderedComponent<ModuleCombobox> cut) => cut.FindAll("option").Select(o => o.TextContent);

    [Fact]
    public void Norwegian_with_choose_first_and_cross_module_reads_as_the_testing_pages()
    {
        var cut = Render<ModuleCombobox>(p => p.Add(x => x.Modules, Modules).Add(x => x.Language, "nb").Add(x => x.ChooseFirst, true).Add(x => x.AllowCrossModule, true).Add(x => x.TestId, "m"));
        Texts(cut).Should().Equal("Velg modul", "Alle moduler", "På tvers av moduler", "AutorisasjonService", "SkoleService");
        cut.Find("select").GetAttribute("aria-label").Should().Be("Modul");
    }

    [Fact]
    public void English_without_all_reads_as_the_explorers_and_reports_the_choice()
    {
        string? chosen = null;
        var cut = Render<ModuleCombobox>(p => p.Add(x => x.Modules, Modules).Add(x => x.AllowAll, false).Add(x => x.ValueChanged, v => chosen = v));
        Texts(cut).Should().Equal("AutorisasjonService", "SkoleService");
        cut.Find("select").Change("SkoleService");
        chosen.Should().Be("SkoleService");
    }

    [Fact]
    public void A_pages_filter_starts_on_the_workspace_module_when_it_is_one_of_its_modules()
    {
        var explorer = new Mock<IArtifactExplorerContext>();
        explorer.Setup(e => e.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(State("skoleservice"));
        Services.AddSingleton(explorer.Object);
        string? chosen = null;
        Render<ModuleCombobox>(p => p.Add(x => x.Modules, Modules).Add(x => x.FollowWorkspace, true).Add(x => x.Value, "").Add(x => x.ValueChanged, v => chosen = v));
        chosen.Should().Be("SkoleService", "the module the person already works in (case is not significant)");
    }

    [Fact]
    public void A_filter_already_narrowed_or_without_the_workspace_module_is_left_as_it_is()
    {
        var explorer = new Mock<IArtifactExplorerContext>();
        explorer.Setup(e => e.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(State("HendelseService"));
        Services.AddSingleton(explorer.Object);
        string? chosen = null;
        Render<ModuleCombobox>(p => p.Add(x => x.Modules, Modules).Add(x => x.FollowWorkspace, true).Add(x => x.Value, "").Add(x => x.ValueChanged, v => chosen = v));
        Render<ModuleCombobox>(p => p.Add(x => x.Modules, Modules).Add(x => x.FollowWorkspace, true).Add(x => x.Value, "AutorisasjonService").Add(x => x.ValueChanged, v => chosen = v));
        chosen.Should().BeNull();
    }
}
