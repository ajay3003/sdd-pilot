using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Regression (2026-12-12, StoryStatusRealM2lbTests on real M2LB): «Test nå» on Teknisk testoversikt opened Finn og forstå in Technical Testing on the
/// right specification but without the story's scenarios: the drill-through wrote the filter under Manual Testing's key while Technical Testing's
/// Finn og forstå reads its own («technical|project»). Every drill-through writes the filter for the workspace it opens.
/// </summary>
public sealed class ManualTestingDrillNavigationTests : BunitContext
{
    private const string Path = "Proxy/specs/001-proxy-initial-setup/spec.md";

    private (NavigationManager Nav, IJSRuntime Js) Host(string page)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var spec = new ExplorerArtifact("a-proxy", WorkspaceArtifactType.Specification, "001-proxy-initial-setup", "spec.md", Path,
            ExplorerArtifactSource.Workspace, "ProjectImport", 1, 1, "Draft", ExplorerArtifactCurrentness.Current, null, Module: "Proxy");
        var explorer = new Mock<IArtifactExplorerContext>();
        explorer.Setup(e => e.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(
            new ArtifactExplorerState(WorkspaceArtifactType.Specification, ExplorerArtifactStatus.Loaded, "p", "P", [spec], spec, Module: "Proxy"));
        Services.AddSingleton(explorer.Object);
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(page);
        return (nav, Services.GetRequiredService<IJSRuntime>());
    }

    private ScenarioBrowserPresentation.Filter Written(string key)
    {
        var call = JSInterop.Invocations.Where(i => i.Identifier == "sessionStorage.setItem" && (string)i.Arguments[0]! == key).Should().ContainSingle(
            $"the filter is written under «{key}»").Subject;
        return System.Text.Json.JsonSerializer.Deserialize<ScenarioBrowserPresentation.Filter>((string)call.Arguments[1]!)!;
    }

    [Theory]
    [InlineData("technical-testing", true, "technical-testing/discover")]
    [InlineData("manual-testing", false, "manual-testing/discover")]
    public async Task Test_now_hands_the_story_scenarios_to_Finn_og_forsta_of_the_same_workspace(string page, bool technical, string opened)
    {
        var (nav, js) = Host(page);

        var refused = await ManualTestingDrillNavigation.OpenScenariosAsync(Services, js, nav, "p", "Proxy", Path, ["tss-1", "tss-2"], "US1: scenarioer uten testtilfelle");

        refused.Should().BeNull();
        nav.Uri.Should().EndWith(opened);
        var filter = Written(TabDraftStore.DiscoverFilterKey("p", technical));
        filter.Identities.Should().Equal("tss-1", "tss-2");
        filter.Selection.Should().Be("US1: scenarioer uten testtilfelle");
        JSInterop.Invocations.Count(i => i.Identifier == "sessionStorage.setItem" && (string)i.Arguments[0]! == TabDraftStore.DiscoverFilterKey("p", !technical))
            .Should().Be(0, "the other workspace's search and filters are left alone");
    }

    [Theory]
    [InlineData("technical-testing", true)]
    [InlineData("manual-testing", false)]
    public async Task A_figure_and_a_story_open_Finn_og_forsta_of_the_same_workspace_with_their_filter(string page, bool technical)
    {
        var (nav, js) = Host(page);

        await ManualTestingDrillNavigation.OpenFilteredAsync(js, nav, "p", new ScenarioBrowserPresentation.Filter(All: true, Story: "s#US2"));
        (await ManualTestingDrillNavigation.OpenStoriesAsync(Services, js, nav, "p", "Proxy", Path, "s#US1", null)).Should().BeNull();

        var written = JSInterop.Invocations.Where(i => i.Identifier == "sessionStorage.setItem" && ((string)i.Arguments[0]!).Contains("mtd-filter.", StringComparison.Ordinal))
            .Select(i => (string)i.Arguments[0]!).ToList();
        written.Should().Equal(TabDraftStore.DiscoverFilterKey("p", technical), TabDraftStore.DiscoverFilterKey("p", technical));
    }

    [Fact]
    public void Each_workspace_keeps_its_own_filter_key()
    {
        TabDraftStore.DiscoverFilterKey("p", technical: false).Should().Be(TabDraftStore.DiscoverFilterKey("p"));
        TabDraftStore.DiscoverFilterKey("p", technical: true).Should().Be(TabDraftStore.DiscoverFilterKey("technical|p"));
    }
}
