using System.Text.RegularExpressions;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-15 (user: «an import template for all explorer pages», «use BirkNext.ui for explorers as well»; AIAssisted/docs/ui-rules.md rule 0):
/// the kit ExplorerPage. One import state, the same on every explorer; no per-page upload; content only when something readable is imported
/// (never an empty or wrong tree); the source badge says which import the explorer reads. G-EX1 and G-EX2 hold every explorer in
/// AIAssisted/docs/explorer-inventory.md to the template and to the kit.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ExplorerPageTests : BunitContext
{
    public ExplorerPageTests()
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

    private IRenderedComponent<ExplorerPage> Page(ExplorerImportState state, Action<ComponentParameterCollectionBuilder<ExplorerPage>>? more = null) =>
        Render<ExplorerPage>(p =>
        {
            p.Add(x => x.Title, "Example explorer").Add(x => x.TestIdPrefix, "ex").Add(x => x.Purpose, "Browse the project's documents.")
             .Add(x => x.GuideHref, "/user-guide#explorers").Add(x => x.ImportState, state)
             .Add(x => x.SourceProject, "Demo").Add(x => x.SourceName, "docs.zip").Add(x => x.ImportedAt, new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero))
             .Add(x => x.Toolbar, Text("toolbar", "Search"))
             .Add(x => x.Navigation, Text("navigation", "Tree"))
             .Add(x => x.ChildContent, Text("content", "Item"))
             .Add(x => x.Details, Text("details", "Provenance"))
             .Add(x => x.SourceLine, Text("source-line", "Demo · 12 documents"));
            more?.Invoke(p);
        });

    [Fact]
    public void Imported_shows_the_source_badge_the_menu_and_toolbar_navigation_content_details_in_order()
    {
        var cut = Page(ExplorerImportState.Imported);
        cut.Find("[data-ui-page-title-row] [data-testid=ex-source-badge]").TextContent.Should().Contain("Demo").And.Contain("docs.zip").And.Contain("imported 14 Dec 2026");
        cut.Find("[data-testid=ex-lead]").TextContent.Should().Be("Browse the project's documents.");
        cut.Find("[data-testid=ex-guide-link]").GetAttribute("href").Should().Be("/user-guide#explorers");
        cut.Find("[data-testid=ex-menu]").Should().NotBeNull("«Import again» sits in the ⋯ menu beside the source line");
        cut.Find("[data-testid=ex-reimport]").TextContent.Should().Contain("Import again");
        cut.FindAll("[data-testid=ex-empty]").Should().BeEmpty();

        var order = cut.FindAll("[data-testid=source-line], [data-testid=toolbar], [data-testid=navigation], [data-testid=content], [data-testid=details]")
            .Select(e => e.GetAttribute("data-testid")).ToList();
        order.Should().Equal("source-line", "toolbar", "navigation", "content", "details");
        cut.Find("[data-ui-slot=navigation] [data-testid=navigation]").Should().NotBeNull("navigation is the left column");
    }

    [Theory]
    [InlineData(ExplorerImportState.NothingImported)]
    [InlineData(ExplorerImportState.Importing)]
    [InlineData(ExplorerImportState.Failed)]
    [InlineData(ExplorerImportState.NotSupported)]
    public void Without_a_readable_import_there_is_no_tree_and_no_content(ExplorerImportState state)
    {
        var cut = Page(state, p => p.Add(x => x.StateReason, "Only Markdown specifications can be read."));
        cut.FindAll("[data-testid=navigation], [data-testid=content], [data-testid=details], [data-testid=toolbar]").Should().BeEmpty($"{state} never shows an empty or wrong tree");
        cut.FindAll("[data-testid=ex-menu]").Should().BeEmpty();
        cut.Find("[data-ui-explorer-page]").GetAttribute("data-import-state").Should().Be(state.ToString());
    }

    [Fact]
    public void Nothing_imported_is_one_empty_state_with_Import_to_the_shared_flow_and_no_source_badge()
    {
        var cut = Page(ExplorerImportState.NothingImported, p => p.Add(x => x.EmptyReason, "NoWorkspace").Add(x => x.EmptyActions, Text("paste", "Paste text")));
        var empty = cut.Find("[data-testid=ex-empty]");
        empty.GetAttribute("data-state").Should().Be("NoWorkspace");
        cut.Find("[data-testid=ex-import]").GetAttribute("href").Should().Be("project-import", "«Import» opens the shared import flow (Project Sources)");
        empty.QuerySelector("[data-testid=paste]").Should().NotBeNull("pasting is a secondary action of the empty state");
        cut.FindAll("[data-testid=ex-source-badge]").Should().BeEmpty("nothing is imported, so there is no source to name");
        cut.FindAll("input[type=file]").Should().BeEmpty("no per-page upload UI");
    }

    [Fact]
    public void Stale_keeps_the_content_under_a_warning_with_the_reason_and_the_fix()
    {
        var cut = Page(ExplorerImportState.Stale, p => p.Add(x => x.StateReason, "The sources changed after the import.").Add(x => x.FixText, "Import again").Add(x => x.FixHref, "project-import"));
        var state = cut.Find("[data-testid=ex-state]");
        state.GetAttribute("data-state").Should().Be("Stale");
        cut.Find("[data-testid=ex-state-reason]").TextContent.Should().Be("The sources changed after the import.");
        cut.Find("[data-testid=ex-fix]").GetAttribute("href").Should().Be("project-import");
        cut.Find("[data-testid=content]").Should().NotBeNull("a stale import stays readable");
    }

    [Fact]
    public void Importing_shows_kit_progress()
    {
        var cut = Page(ExplorerImportState.Importing, p => p.Add(x => x.ImportProgress, 40));
        cut.Find("[data-testid=ex-importing]").Should().NotBeNull();
        cut.FindAll("[role=progressbar]").Should().NotBeEmpty();
    }

    [Fact]
    public void Changed_since_the_previous_import_links_the_change_review_page_and_decides_nothing()
    {
        var cut = Page(ExplorerImportState.Imported, p => p.Add(x => x.ChangedSinceImport, true));
        cut.Find("[data-testid=ex-changed]").TextContent.Should().Contain("Changed since the previous import");
        cut.Find("[data-testid=ex-see-changes]").GetAttribute("href").Should().Be("change-review");
        cut.FindAll("button").Select(b => b.TextContent).Should().NotContain(t => t.Contains("Accept", StringComparison.OrdinalIgnoreCase), "the explorer never accepts a change");
    }

    [Fact]
    public void Norwegian_texts_come_from_the_Language_parameter()
    {
        var cut = Page(ExplorerImportState.NothingImported, p => p.Add(x => x.Language, "nb"));
        cut.Find("[data-testid=ex-import]").TextContent.Trim().Should().Be("Importer");
        cut.Find("[data-testid=ex-guide-link]").TextContent.Should().Contain("Slik gjør du");
    }

    [Fact]
    public void An_embedded_explorer_has_an_h2_title_not_the_pages_h1()
    {
        var cut = Page(ExplorerImportState.Imported, p => p.Add(x => x.Embedded, true));
        cut.FindAll("h1").Should().BeEmpty();
        cut.Find("h2").TextContent.Should().Be("Example explorer");
    }

#if DEBUG
    [Fact]
    public void A_purpose_longer_than_the_text_budget_is_a_developer_error()
    {
        var act = () => Render<ExplorerPage>(p => p.Add(x => x.Title, "x").Add(x => x.Purpose, string.Join(' ', Enumerable.Repeat("word", 16))));
        act.Should().Throw<InvalidOperationException>().WithMessage("*at most 15*");
    }
#endif

    [Fact]
    public void The_tree_has_tree_semantics_and_an_accessible_expand_button()
    {
        var cut = Render<Tree>(p => p.Add(x => x.Label, "Docs").AddChildContent<TreeItem>(i => i.Add(x => x.Text, "Plan").Add(x => x.Expanded, false)
            .Add(x => x.ToggleTestId, "toggle").AddChildContent<TreeItem>(c => c.Add(x => x.Text, "Phase 1").Add(x => x.Level, 2))));
        cut.Find("[role=tree]").GetAttribute("aria-label").Should().Be("Docs");
        var item = cut.Find("[role=treeitem]");
        item.GetAttribute("aria-expanded").Should().Be("false");
        cut.Find("[data-testid=toggle]").GetAttribute("aria-label").Should().Be("Expand Plan");
        cut.Find("[data-testid=toggle]").Click();
        cut.Find("[role=treeitem]").GetAttribute("aria-expanded").Should().Be("true");
        cut.FindAll("[role=group] [role=treeitem]").Should().ContainSingle().Which.TextContent.Should().Contain("Phase 1");
    }

    // ── G-EX1 / G-EX2: the explorer inventory ────────────────────────────────────────────────────────────────────────────────────

    internal static string InventoryPath => Path.Combine(UiTemplatePaths.RepositoryRoot, "AIAssisted", "docs", "explorer-inventory.md");

    internal sealed record ExplorerRow(string Explorer, string Source, string Files, string Status);

    /// <summary>The rows of explorer-inventory.md (columns: Explorer · Source · Kit files · Status).</summary>
    internal static IReadOnlyList<ExplorerRow> Inventory() =>
        [.. File.ReadAllLines(InventoryPath).Where(l => l.StartsWith('|'))
            .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())
            .Where(c => c.Length >= 4 && Regex.IsMatch(c[1], "`[^`]+`"))
            .Select(c => new ExplorerRow(c[0], Regex.Match(c[1], "`([^`]+)`").Groups[1].Value, c[2], c[3]))];

    /// <summary>The Web adapter that renders the kit ExplorerPage for the document explorers.</summary>
    internal const string Adapter = "Components/Explorers/ArtifactExplorerHost.razor";

    private static bool RendersExplorerPage(string text) => Regex.IsMatch(text, @"<(?:ExplorerPage|ArtifactExplorerHost)\b");

    [Fact]
    public void G_EX1_every_explorer_in_the_inventory_renders_through_ExplorerPage()
    {
        File.ReadAllText(Path.Combine(UiTemplatePaths.Web, Adapter)).Should().Contain("<ExplorerPage ", "the document explorers' adapter renders the kit template");
        var rows = Inventory();
        rows.Should().HaveCountGreaterThanOrEqualTo(10);
        foreach (var row in rows.Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, row.Source));
            RendersExplorerPage(text).Should().BeTrue($"«{row.Explorer}» ({row.Source}) is marked migrated, so it renders <ExplorerPage> (or the adapter)");
            Regex.Matches(text, @"<ExplorerPage\b").Count.Should().BeLessThanOrEqualTo(1, $"«{row.Explorer}» has one import state, so one ExplorerPage");
        }
    }

    [Fact]
    public void G_EX1_a_new_explorer_must_be_in_the_inventory()
    {
        var listed = Inventory().Select(r => r.Source).ToHashSet(StringComparer.Ordinal);
        var explorers = Directory.EnumerateFiles(UiTemplatePaths.Web, "*Explorer.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(f => Path.GetRelativePath(UiTemplatePaths.Web, f).Replace('\\', '/'))
            .Where(f => f.StartsWith("Pages/", StringComparison.Ordinal) || Regex.IsMatch(File.ReadAllText(Path.Combine(UiTemplatePaths.Web, f)), @"<(?:ExplorerPage|ArtifactExplorerHost)\b"))
            .ToList();
        explorers.Should().NotBeEmpty();
        explorers.Where(f => !listed.Contains(f)).Should().BeEmpty("every explorer page is listed in AIAssisted/docs/explorer-inventory.md and renders through ExplorerPage");
        foreach (var row in Inventory())
            row.Status.Should().MatchRegex(@"^(?:migrated|next)\b", $"«{row.Explorer}»: migrated, or next (with the job)");
    }

    [Fact]
    public void G_EX2_the_migrated_explorers_files_hold_no_old_school_UI()
    {
        var baseline = UiTemplateSourceScanTests.Scan();
        foreach (var row in Inventory().Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)))
            foreach (var file in Regex.Matches(row.Files + " `" + row.Source + "`", "`([^`]+)`").Select(m => m.Groups[1].Value).Distinct())
                foreach (var (rule, files) in baseline)
                    files.GetValueOrDefault(file).Should().Be(0, $"{file} ({row.Explorer}) is on the kit: {rule} stays at 0");
    }
}
