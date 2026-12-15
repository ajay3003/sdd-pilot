using System.Text.RegularExpressions;
using AngleSharp.Dom;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-15 (user: «dashboards like Testoversikt etc. should have a common template in BirkNext.ui»; AIAssisted/docs/ui-rules.md rule 0): the kit
/// DashboardPage. Title row with scope badges, «Updated» and refresh; one purpose line; KPI tiles (number, short label, kit tone, tooltip,
/// click-through) that keep their size while loading; the status bars; at most five «needs attention» items; the sections; the empty state.
/// G-DB1, G-DB2 and G-DB3 hold every dashboard in AIAssisted/docs/dashboard-inventory.md to the template, to the kit and to its own numbers.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class DashboardPageTests : BunitContext
{
    public DashboardPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    private static RenderFragment Text(string testId, string text) => b =>
    {
        b.OpenElement(0, "p");
        b.AddAttribute(1, "data-testid", testId);
        b.AddContent(2, text);
        b.CloseElement();
    };

    private static readonly IReadOnlyList<DashboardTile> Tiles =
    [
        new("cases", "Test cases", 3, UiColor.Accent, "Every test case of the testplans.", "/cases"),
        new("failed", "Failed", 1, UiColor.Danger, "Latest result failed.") { Clickable = true },
    ];

    private static IReadOnlyList<DashboardAttention> Attention(int n) =>
        [.. Enumerable.Range(1, n).Select(i => new DashboardAttention($"a{i}", $"Item {i}", "Failed", UiColor.Danger, "Open", $"/item/{i}"))];

    private IRenderedComponent<DashboardPage> Page(Action<ComponentParameterCollectionBuilder<DashboardPage>>? more = null,
        IReadOnlyList<DashboardTile>? tiles = null, IReadOnlyList<DashboardAttention>? attention = null) =>
        Render<DashboardPage>(p =>
        {
            p.Add(x => x.Title, "Example overview").Add(x => x.TestIdPrefix, "db").Add(x => x.Purpose, "What is tested and what to do next.")
             .Add(x => x.GuideHref, "/user-guide#dashboards").Add(x => x.Scope, ["Whole project"]).Add(x => x.Tiles, tiles ?? Tiles)
             .Add(x => x.Status, Text("status", "bar")).Add(x => x.Attention, attention ?? Attention(2)).Add(x => x.Sections, Text("sections", "cards"))
             .Add(x => x.Filters, Text("filters", "module")).Add(x => x.ChildContent, Text("more", "editor"));
            more?.Invoke(p);
        });

    [Fact]
    public void The_layout_is_title_purpose_filters_kpis_status_attention_sections_in_that_order()
    {
        var cut = Page();
        cut.Find("[data-ui-page-title-row] h1").TextContent.Should().Be("Example overview");
        cut.Find("[data-ui-page-title-row] [data-testid=db-scope]").TextContent.Should().Contain("Whole project");
        cut.Find("[data-testid=db-lead]").TextContent.Should().Be("What is tested and what to do next.");
        cut.Find("[data-testid=db-guide-link]").GetAttribute("href").Should().Be("/user-guide#dashboards");
        var order = cut.FindAll("[data-testid=db-lead], [data-testid=filters], [data-testid=db-kpis], [data-testid=status], [data-testid=db-attention], [data-testid=sections], [data-testid=more]")
            .Select(e => e.GetAttribute("data-testid")).ToList();
        order.Should().Equal("db-lead", "filters", "db-kpis", "status", "db-attention", "sections", "more");
        cut.Find("[data-ui-slot=sections]").ClassList.Should().Contain("ui-dashboard-grid", "the sections sit in a responsive grid");
    }

    [Fact]
    public void A_tile_is_a_number_a_label_a_kit_tone_a_tooltip_and_a_click_through()
    {
        DashboardTile? opened = null;
        var cut = Page(p => p.Add(x => x.OnTileClick, (DashboardTile t) => opened = t));
        var cases = cut.Find("[data-testid=db-tile-cases]");
        cases.GetAttribute("title").Should().Be("Every test case of the testplans.");
        cases.GetAttribute("data-count").Should().Be("3");
        cases.ClassList.Should().Contain("ui-color-accent", "the tone is a kit colour, never a hand-made one");
        cases.QuerySelector("dt")!.TextContent.Should().Be("Test cases");
        cut.Find("[data-testid=db-tile-cases-open]").GetAttribute("href").Should().Be("/cases");
        cut.Find("[data-testid=db-tile-failed-open]").Click();
        opened!.Key.Should().Be("failed");
    }

    [Fact]
    public void While_loading_the_tiles_keep_their_size_and_nothing_else_shows()
    {
        var cut = Page(p => p.Add(x => x.Loading, true).Add(x => x.SkeletonTiles, 3), tiles: []);
        cut.FindAll("[data-testid=db-tile-loading]").Should().HaveCount(3);
        cut.FindAll(".ui-skeleton").Should().HaveCount(3);
        cut.FindAll("[data-testid=status], [data-testid=db-attention], [data-testid=sections]").Should().BeEmpty();
        cut.Find("[data-ui-dashboard-page]").GetAttribute("aria-busy").Should().Be("true");
    }

    [Fact]
    public void A_tile_without_a_number_yet_shows_a_skeleton_never_a_zero()
    {
        var cut = Page(tiles: [new DashboardTile("x", "Unknown", null)]);
        var tile = cut.Find("[data-testid=db-tile-x]");
        tile.QuerySelector(".ui-skeleton").Should().NotBeNull();
        tile.TextContent.Should().NotContain("0");
    }

    [Fact]
    public void Needs_attention_shows_at_most_five_items_with_one_action_each_and_Show_all()
    {
        var cut = Page(p => p.Add(x => x.AttentionAllHref, "/all"), attention: Attention(7));
        var items = cut.FindAll("[data-testid=db-attention-item]");
        items.Should().HaveCount(DashboardPage.AttentionMax);
        foreach (var item in items) item.QuerySelectorAll("[data-testid=db-attention-action]").Should().ContainSingle();
        cut.Find("[data-testid=db-attention-all]").GetAttribute("href").Should().Be("/all");
        cut.Find("[data-testid=db-attention]").GetAttribute("data-count").Should().Be("7");
    }

    [Fact]
    public void Empty_replaces_the_figures_and_keeps_the_title_and_purpose()
    {
        var cut = Page(p => p.Add(x => x.Empty, Text("empty", "Make the first testplan")));
        cut.Find("[data-ui-slot=empty] [data-testid=empty]").Should().NotBeNull();
        cut.FindAll("[data-testid=db-kpis], [data-testid=status], [data-testid=db-attention], [data-testid=sections]").Should().BeEmpty();
        cut.Find("[data-testid=db-lead]").Should().NotBeNull();
    }

    [Fact]
    public void Refresh_is_an_icon_button_with_a_name_and_Updated_says_when()
    {
        var refreshed = 0;
        var cut = Page(p => p.Add(x => x.OnRefresh, () => refreshed++).Add(x => x.UpdatedAt, new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero)));
        var button = cut.Find("[data-testid=db-refresh]");
        button.GetAttribute("aria-label").Should().Be("Refresh the figures");
        button.Click();
        refreshed.Should().Be(1);
        cut.Find("[data-testid=db-updated]").TextContent.Should().StartWith("Updated");
    }

    [Fact]
    public void Norwegian_texts_come_from_the_Language_parameter()
    {
        var cut = Page(p => p.Add(x => x.Language, "nb").Add(x => x.OnRefresh, () => { }));
        cut.Find("[data-testid=db-guide-link]").TextContent.Should().Contain("Slik gjør du");
        cut.Find("[data-testid=db-attention] h2").TextContent.Should().Contain("Trenger oppmerksomhet");
        cut.Find("[data-testid=db-refresh]").GetAttribute("aria-label").Should().Be("Oppdater tallene");
    }

    [Fact]
    public void An_embedded_dashboard_has_an_h2_title()
    {
        var cut = Page(p => p.Add(x => x.Embedded, true));
        cut.FindAll("h1").Should().BeEmpty();
        cut.Find("h2.ui-dashboard-title").TextContent.Should().Be("Example overview");
    }

    [Fact]
    public void A_section_has_a_heading_a_count_Show_all_and_folds_long_content()
    {
        var cut = Render<DashboardSection>(p => p.Add(x => x.Title, "Recent runs").Add(x => x.Count, 4).Add(x => x.AllHref, "/runs").Add(x => x.Folded, true)
            .Add(x => x.TestId, "runs").Add(x => x.Language, "nb").Add(x => x.ChildContent, Text("rows", "Run 1")));
        cut.Find("h2").TextContent.Should().Contain("Recent runs");
        cut.Find("[data-testid=runs-all]").GetAttribute("href").Should().Be("/runs");
        cut.Find("[data-testid=runs-all]").TextContent.Should().Contain("Vis alle");
        cut.Find("details").HasAttribute("open").Should().BeFalse("a long section starts folded");
    }

    [Fact]
    public void The_bar_chart_has_kit_tones_drill_down_rows_and_a_text_alternative()
    {
        string? chosen = null;
        var cut = Render<BarChart>(p => p.Add(x => x.Bars, [new BarChartItem("a", "Barnehage", 8, UiColor.Success, "8 cases"), new BarChartItem("b", "Skole", 0)])
            .Add(x => x.Label, "Cases per module").Add(x => x.TestId, "bar").Add(x => x.OnSelect, (string k) => chosen = k));
        cut.FindAll("rect.ui-barchart-bar.ui-color-success").Should().ContainSingle();
        cut.FindAll("[data-testid=bar-open]")[0].Click();
        chosen.Should().Be("a");
        cut.Find("table caption").TextContent.Should().Be("Cases per module");
        Render<BarChart>(p => p.Add(x => x.Bars, []).Add(x => x.TestId, "none")).Find("[data-testid=none-empty]").Should().NotBeNull("no bars is said, never a chart of zeros");
        BarChart.NiceMax(842).Should().Be(1000);
        BarChart.Ticks(1000).Should().Equal(0, 250, 500, 750, 1000);
    }

#if DEBUG
    [Fact]
    public void A_purpose_longer_than_the_text_budget_or_a_long_tile_label_is_a_developer_error()
    {
        var purpose = () => Render<DashboardPage>(p => p.Add(x => x.Title, "x").Add(x => x.Purpose, string.Join(' ', Enumerable.Repeat("word", 16))));
        purpose.Should().Throw<InvalidOperationException>().WithMessage("*at most 15*");
        var tile = () => Render<DashboardPage>(p => p.Add(x => x.Title, "x").Add(x => x.Tiles, [new DashboardTile("k", "one two three four", 1)]));
        tile.Should().Throw<InvalidOperationException>().WithMessage("*at most 3*");
    }
#endif

    // ── G-DB1 / G-DB2 / G-DB3: the dashboard inventory ──────────────────────────────────────────────────────────────────────────────

    internal static string InventoryPath => Path.Combine(UiTemplatePaths.RepositoryRoot, "AIAssisted", "docs", "dashboard-inventory.md");

    internal sealed record DashboardRow(string Dashboard, string Source, string Files, string Layout, string Status);

    /// <summary>The rows of dashboard-inventory.md (columns: Dashboard · Source · Kit files · Layout today · Status).</summary>
    internal static IReadOnlyList<DashboardRow> Inventory() =>
        [.. File.ReadAllLines(InventoryPath).Where(l => l.StartsWith('|'))
            .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())
            .Where(c => c.Length >= 5 && Regex.IsMatch(c[1], "`[^`]+`"))
            .Select(c => new DashboardRow(c[0], Regex.Match(c[1], "`([^`]+)`").Groups[1].Value, c[2], c[3], c[4]))];

    private static IEnumerable<string> FilesOf(DashboardRow row) =>
        Regex.Matches(row.Files + " `" + row.Source + "`", "`([^`]+)`").Select(m => m.Groups[1].Value).Distinct();

    private static int Templates(string text) => Regex.Matches(text, @"<DashboardPage\b").Count;

    [Fact]
    public void G_DB1_every_dashboard_in_the_inventory_renders_through_DashboardPage()
    {
        var rows = Inventory();
        rows.Count(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)).Should().BeGreaterThanOrEqualTo(6);
        foreach (var row in rows.Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)))
        {
            var count = FilesOf(row).Sum(f => Templates(File.ReadAllText(Path.Combine(UiTemplatePaths.Web, f))));
            count.Should().BeGreaterThan(0, $"«{row.Dashboard}» ({row.Source}) is marked migrated, so it renders <DashboardPage>");
        }
        foreach (var row in rows)
        {
            File.Exists(Path.Combine(UiTemplatePaths.Web, row.Source)).Should().BeTrue($"«{row.Dashboard}» names an existing file ({row.Source})");
            row.Status.Should().MatchRegex(@"^(?:migrated|not a dashboard: .{10,})", $"«{row.Dashboard}»: migrated, or «not a dashboard: <the reason>»");
        }
    }

    [Fact]
    public void G_DB1_a_new_dashboard_must_be_in_the_inventory()
    {
        var listed = Inventory().SelectMany(FilesOf).ToHashSet(StringComparer.Ordinal);
        var sep = Path.DirectorySeparatorChar;
        var rendering = Directory.EnumerateFiles(UiTemplatePaths.Web, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}") && Templates(File.ReadAllText(f)) > 0)
            .Select(f => Path.GetRelativePath(UiTemplatePaths.Web, f).Replace('\\', '/')).ToList();
        rendering.Where(f => !listed.Contains(f)).Should().BeEmpty("every page that renders DashboardPage is listed in AIAssisted/docs/dashboard-inventory.md");
        // A page the readiness-page inventory sends to the DashboardPage template is a dashboard row here.
        var sources = Inventory().Select(r => r.Source).ToHashSet(StringComparer.Ordinal);
        UiRulesGuardTests.Inventory().Where(r => r.Template.Contains("DashboardPage", StringComparison.Ordinal) && r.Template.StartsWith("other", StringComparison.Ordinal))
            .Select(r => r.Source).Where(s => !sources.Contains(s)).Should().BeEmpty("a page marked «other: DashboardPage» in readiness-page-inventory.md is in the dashboard inventory");
    }

    [Fact]
    public void G_DB2_the_migrated_dashboards_files_hold_no_old_school_UI()
    {
        var baseline = UiTemplateSourceScanTests.Scan();
        foreach (var row in Inventory().Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)))
            foreach (var file in FilesOf(row))
                foreach (var (rule, files) in baseline)
                    files.GetValueOrDefault(file).Should().Be(0, $"{file} ({row.Dashboard}) is on the kit: {rule} stays at 0");
    }

    /// <summary>G-DB3 for a rendered dashboard: every tile (a kit Metric with class ui-dashboard-tile, data-key and data-count) equals the number
    /// of detail items its key maps to. Called from each migrated dashboard's render fixture with cut.Find("[data-ui-dashboard-page]").</summary>
    internal static void TilesEqualDetails(IElement page, IReadOnlyDictionary<string, string> detailSelectorPerTile)
    {
        detailSelectorPerTile.Should().NotBeEmpty();
        foreach (var (key, selector) in detailSelectorPerTile)
        {
            var tile = page.QuerySelector($".ui-dashboard-tile[data-key='{key}']");
            tile.Should().NotBeNull($"the tile «{key}» is shown");
            var count = int.Parse(tile!.GetAttribute("data-count")!, System.Globalization.CultureInfo.InvariantCulture);
            page.QuerySelectorAll(selector).Length.Should().Be(count, $"the tile «{key}» says {count}, so its detail list ({selector}) holds {count}: status is never greener than its details");
        }
    }

    [Fact]
    public void G_DB3_the_template_fixture_tiles_equal_their_details()
    {
        var cut = Render<DashboardPage>(p => p.Add(x => x.Title, "Example").Add(x => x.Tiles, [new DashboardTile("passed", "Passed", 2), new DashboardTile("failed", "Failed", 1)])
            .Add(x => x.Sections, b =>
            {
                foreach (var (status, i) in new[] { "passed", "passed", "failed" }.Select((s, i) => (s, i)))
                {
                    b.OpenElement(i * 2, "p"); b.AddAttribute(i * 2 + 1, "data-status", status); b.CloseElement();
                }
            }));
        TilesEqualDetails(cut.Find("[data-ui-dashboard-page]"), new Dictionary<string, string> { ["passed"] = "[data-status=passed]", ["failed"] = "[data-status=failed]" });
    }
}
