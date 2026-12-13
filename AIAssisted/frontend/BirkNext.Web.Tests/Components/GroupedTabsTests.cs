using BirkNext.Ui;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Integration;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Component = BirkNext.Web.Components.FrontendAnalysisSettings;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-13: grouped kit Tabs are framed boxes with a readable caption (optional icon and tooltip), the group holding the selected tab is
/// marked, every tab is described by its group caption, and the arrow keys still move across the whole tablist. The Target Environment
/// sections use it with the same tab ids, panel and deep-link (&amp;tab=) behaviour.
/// </summary>
public sealed class GroupedTabsTests : BunitContext
{
    private static readonly Tabs.TabItem[] Items =
    [
        new("overview", "Overview"),
        new("scenario", "Scenario", Group: "Define", Note: "1", NoteColor: UiColor.Warning, NoteLabel: "1 invalid"),
        new("thresholds", "Thresholds", Group: "Define"),
        new("run", "Run", Group: "Execute"),
        new("history", "History", Group: "Analyze", Count: 4),
    ];

    private static readonly Tabs.TabGroup[] Groups =
    [
        new("Define", IconName.Pencil, "What the test does."),
        new("Execute", IconName.Play),
    ];

    private IRenderedComponent<Tabs> RenderTabs(string selected, Action<string>? picked = null) =>
        Render<Tabs>(p => p.Add(t => t.Label, "Sections").Add(t => t.Items, Items).Add(t => t.Groups, Groups).Add(t => t.Selected, selected)
            .Add(t => t.IdPrefix, "s-").Add(t => t.PanelId, "s-panel").Add(t => t.GroupTestId, "s-group")
            .Add(t => t.SelectedChanged, v => picked?.Invoke(v)));

    [Fact]
    public void Groups_are_framed_with_readable_captions_icons_and_tooltips_and_stay_one_tablist()
    {
        var cut = RenderTabs("thresholds");

        cut.FindAll("[role=tablist]").Should().ContainSingle().Which.GetAttribute("aria-label").Should().Be("Sections");
        cut.FindAll("[role=tab]").Select(t => t.GetAttribute("data-key")).Should().Equal("overview", "scenario", "thresholds", "run", "history");
        var groups = cut.FindAll("[data-testid=s-group]");
        groups.Select(g => g.GetAttribute("data-group")).Should().Equal("Define", "Execute", "Analyze");
        groups.Select(g => g.QuerySelector(".ui-tab-group-caption")!.TextContent).Should().Equal("Define", "Execute", "Analyze");
        groups.Should().OnlyContain(g => g.GetAttribute("role") == "presentation", "a tablist may only own tabs");
        groups.Select(g => g.QuerySelector(".ui-tab-group-header")!.GetAttribute("aria-hidden")).Should().AllBe("true");

        groups[0].QuerySelector(".ui-tab-group-header svg").Should().NotBeNull("Define has an icon");
        groups[0].QuerySelector(".ui-tab-group-header")!.GetAttribute("title").Should().Be("What the test does.");
        groups[1].QuerySelector(".ui-tab-group-header svg").Should().NotBeNull();
        groups[1].QuerySelector(".ui-tab-group-header")!.GetAttribute("title").Should().BeNull("no tooltip given");
        groups[2].QuerySelector(".ui-tab-group-header svg").Should().BeNull("a group without details shows its name only");

        cut.Find("#s-overview").ParentElement!.GetAttribute("role").Should().Be("tablist", "an ungrouped tab sits outside the boxes");
        cut.Find("#s-history .ui-badge").Should().NotBeNull("counts still render");
        cut.Find("#s-scenario [data-testid=ui-tab-note]").TextContent.Should().Contain("1 invalid");
    }

    [Fact]
    public void The_selected_tabs_group_is_marked_and_each_tab_is_described_by_its_group()
    {
        var cut = RenderTabs("thresholds");
        var groups = cut.FindAll("[data-testid=s-group]");
        groups.Select(g => g.GetAttribute("data-active")).Should().Equal("true", "false", "false");
        groups[0].ClassList.Should().Contain("is-active");
        groups[1].ClassList.Should().NotContain("is-active");

        var thresholds = cut.Find("#s-thresholds");
        thresholds.GetAttribute("aria-selected").Should().Be("true");
        thresholds.GetAttribute("tabindex").Should().Be("0");
        thresholds.GetAttribute("aria-controls").Should().Be("s-panel");
        thresholds.GetAttribute("aria-describedby").Should().Be("s-group-0 s-group-0-tip");
        cut.Find("#s-group-0").TextContent.Should().Be("Define");
        cut.Find("#s-group-0-tip").TextContent.Should().Be("What the test does.");
        cut.Find("#s-run").GetAttribute("aria-describedby").Should().Be("s-group-1");
        cut.Find("#s-run").GetAttribute("tabindex").Should().Be("-1", "roving tabindex: only the selected tab is in the tab order");
        cut.Find("#s-overview").HasAttribute("aria-describedby").Should().BeFalse();
    }

    [Fact]
    public void Arrow_keys_move_across_group_boundaries_and_home_end_wrap_the_whole_tablist()
    {
        string? picked = null;
        var cut = RenderTabs("thresholds", v => picked = v);

        cut.Find("#s-thresholds").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        picked.Should().Be("run", "the next tab is in the next group");
        cut.Find("#s-scenario").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        picked.Should().Be("overview");
        cut.Find("#s-run").KeyDown(new KeyboardEventArgs { Key = "End" });
        picked.Should().Be("history");
        cut.Find("#s-run").KeyDown(new KeyboardEventArgs { Key = "Home" });
        picked.Should().Be("overview");
        cut.Find("#s-history").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        picked.Should().Be("overview", "wraps");
    }

    [Fact]
    public void Without_an_id_prefix_caption_ids_are_still_unique_per_instance()
    {
        var a = Render<Tabs>(p => p.Add(t => t.Label, "A").Add(t => t.Items, Items).Add(t => t.Selected, "run"));
        var b = Render<Tabs>(p => p.Add(t => t.Label, "B").Add(t => t.Items, Items).Add(t => t.Selected, "run"));
        var idA = a.Find("[data-key=run]").GetAttribute("aria-describedby");
        var idB = b.Find("[data-key=run]").GetAttribute("aria-describedby");
        idA.Should().NotBeNullOrEmpty().And.NotBe(idB);
        a.Find($"[id='{idA}']").TextContent.Should().Be("Execute");
    }

    // ── Target Environment sections ──

    private IRenderedComponent<Component> OpenTargetEnvironment(string? initialTab = null)
    {
        Services.AddSingleton<IFrontendAnalysisSettingsService>(new FrontendAnalysisSettingsService());
        Services.AddSingleton(new Mock<ITargetEnvironmentDetectionApiService>().Object);
        Services.AddSingleton<IEndpointDiscoveryService, EndpointDiscoveryService>();
        Services.AddSingleton<IIntegrationCatalogApiService>(new FakeIntegrationCatalogApi { Catalog = M2lbFixture.Catalog() });
        Services.AddSingleton(new IntegrationMappingEvidenceSession());
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("birkNextStorage.getItem", _ => true).SetResult("""
        {"activeProfileId":"qa","profiles":[{"id":"qa","name":"M2LB QA","environmentType":"QA","targetUrl":"https://m2lbqa.example.test/"}]}
        """);
        if (initialTab is not null) return Render<Component>(p => p.Add(c => c.InitialProfileId, "qa").Add(c => c.InitialTab, initialTab));
        var cut = Render<Component>();
        cut.SelectProfileChip(b => b.TextContent.Contains("M2LB QA"));
        return cut;
    }

    private static string? ActiveGroup(IRenderedComponent<Component> cut) =>
        cut.FindAll("[data-testid=te-tab-group]").SingleOrDefault(g => g.GetAttribute("data-active") == "true")?.GetAttribute("data-group");

    [Fact]
    public void Target_environment_tabs_render_four_framed_groups_with_icons_and_keep_their_ids()
    {
        var cut = OpenTargetEnvironment();

        var groups = cut.FindAll("[data-testid=te-tab-group]");
        groups.Select(g => g.GetAttribute("data-group")).Should().Equal("General", "Discovery", "Quality settings", "Systems & integrations");
        groups.Should().OnlyContain(g => g.QuerySelector(".ui-tab-group-header svg") != null && !string.IsNullOrEmpty(g.QuerySelector(".ui-tab-group-header")!.GetAttribute("title")));
        groups.Select(g => g.QuerySelectorAll("[role=tab]").Select(t => t.Id).ToArray()).Should().BeEquivalentTo(
            Component.TabGroups.Select(g => g.Keys.Select(k => "target-tab-" + k).ToArray()), o => o.WithStrictOrdering());
        Component.SectionTabGroups.Select(g => g.Name).Should().Equal(Component.TabGroups.Select(g => g.Group), "every group has its icon and tooltip");
        cut.FindAll("[role=tab]").Should().OnlyContain(t => t.GetAttribute("aria-controls") == "target-section-panel");
        ActiveGroup(cut).Should().Be("General");
    }

    [Fact]
    public void Switching_tabs_moves_the_marked_group_and_the_panel_follows()
    {
        var cut = OpenTargetEnvironment();

        cut.Find("#target-tab-performance").Click();
        cut.Find("#target-tab-performance").GetAttribute("aria-selected").Should().Be("true");
        cut.Find("[role=tabpanel]").GetAttribute("aria-labelledby").Should().Be("target-tab-performance");
        ActiveGroup(cut).Should().Be("Quality settings");

        cut.Find("#target-tab-auth").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        cut.Find("#target-tab-endpoint").GetAttribute("aria-selected").Should().Be("true", "the arrow key crosses from General into Discovery");
        ActiveGroup(cut).Should().Be("Discovery");
    }

    [Fact]
    public void A_deep_linked_tab_opens_inside_its_group()
    {
        var cut = OpenTargetEnvironment(initialTab: "auth");
        cut.Find("#target-tab-auth").GetAttribute("aria-selected").Should().Be("true");
        ActiveGroup(cut).Should().Be("General");

        var integrations = OpenTargetEnvironmentAgain("integrations");
        integrations.Find("#target-tab-integrations").GetAttribute("aria-selected").Should().Be("true");
        ActiveGroup(integrations).Should().Be("Systems & integrations");
    }

    private IRenderedComponent<Component> OpenTargetEnvironmentAgain(string tab) => Render<Component>(p => p.Add(c => c.InitialProfileId, "qa").Add(c => c.InitialTab, tab));
}
