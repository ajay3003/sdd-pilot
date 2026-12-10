using BirkNext.TestData;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using Moq;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Test Data redesign (2026-12-06, docs/test-data-page-audit-2026-12-06.md): the Data tab is the default library with built-in sets grouped and
/// labelled from the backend's set list (never alias prefixes), Approve in the row, Restore per set (group and Maintenance), the delete dialog
/// telling that built-in data can be restored, old <c>?section=</c> links mapped to the new tabs, Requests only when needed, and tab keyboard use.
/// Synthetic placeholders only.
/// </summary>
public sealed class TestDataRedesignTests : BunitContext
{
    private readonly FakeApi _api = new();

    public TestDataRedesignTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ITestDataApiService>(_api);
    }

    private sealed class FakeApi : ITestDataApiService
    {
        public List<TestDataAssetSummary> Assets { get; } =
        [
            Authored("kode67-barn", "Kode 6/7 – syntetiske barn"),
            Authored("kode67-saksbehandlere", "Kode 6/7 – saksbehandlere", TestDataAssetStatus.Approved),
            Authored("my-order", "Min ordre"),
            Authored("old-order", "Gammel ordre", TestDataAssetStatus.Deprecated),
        ];
        public bool SokMissing { get; set; } = true;
        public List<ConsumerTestDataRequirement> Requirements { get; } = [];
        public List<string?> Restored { get; } = [];
        public List<string> Approved { get; } = [];

        public TestDataBuiltInDefaults Defaults => new(SokMissing,
        [
            new("kode67", "Kode 6/7 (M01 – Gradert tilgang)", "authored",
            [
                new("kode67-barn", "Kode 6/7 – syntetiske barn", true, false),
                new("kode67-saksbehandlere", "Kode 6/7 – saksbehandlere", true, true),
                new("kode67-sok-testbarn", "Kode 6/7 – searchBarn på B999-96", !SokMissing, false),
            ], "Seeded when M2LB is imported"),
        ]);

        public Task<(TestDataCatalogView? Catalog, string? Error)> CatalogAsync(CancellationToken ct = default) =>
            Task.FromResult<(TestDataCatalogView?, string?)>((new([.. Assets], [], []), null));
        public Task<(TestDataConsumerView? View, string? Error)> ConsumersAsync(CancellationToken ct = default) =>
            Task.FromResult<(TestDataConsumerView?, string?)>((new([.. Requirements], [], new(1, 0, 2, 1, Requirements.Count, 0, Requirements.Count, 0, 0)), null));
        public Task<TestDataBuiltInDefaults?> BuiltInDefaultsAsync(CancellationToken ct = default) => Task.FromResult<TestDataBuiltInDefaults?>(Defaults);
        public Task<(IReadOnlyList<string>? Restored, string? Error)> RestoreBuiltInDefaultsAsync(string? set = null, CancellationToken ct = default)
        {
            Restored.Add(set);
            var was = SokMissing;
            SokMissing = false;
            if (was) Assets.Add(Authored("kode67-sok-testbarn", "Kode 6/7 – searchBarn på B999-96"));
            return Task.FromResult<(IReadOnlyList<string>?, string?)>((was ? ["kode67-sok-testbarn"] : [], null));
        }
        public List<string?> Reset { get; } = [];
        public Task<(IReadOnlyList<string>? Restored, string? Error)> ResetBuiltInDefaultsAsync(string? set = null, CancellationToken ct = default)
        {
            Reset.Add(set);
            return Task.FromResult<(IReadOnlyList<string>?, string?)>((["kode67-barn", "kode67-saksbehandlere"], null));
        }
        public Task<string?> ApproveAsync(string assetId, CancellationToken ct = default) { Approved.Add(assetId); return Task.FromResult<string?>(null); }
        public Task<(TestDataAssetDetail? Detail, string? Error)> AssetAsync(string id, CancellationToken ct = default) =>
            Task.FromResult<(TestDataAssetDetail?, string?)>((new TestDataAssetDetail(Assets.Single(a => a.Id == id), null, "Sensitive: the value stays in the backend and is never shown."), null));
        public Task<(IReadOnlyList<TestDataAssetUsage>? References, string? Error)> ReferencesAsync(CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<TestDataAssetUsage>?, string?)>(([], null));
    }

    private static TestDataAssetSummary Authored(string alias, string label, TestDataAssetStatus status = TestDataAssetStatus.Draft) => new()
    {
        Id = $"authored:{alias}", Alias = alias, Label = label, Kind = TestDataKind.Structured, MediaType = "application/json", Source = "Added in Test Data", SourceId = "authored",
        Ownership = TestDataOwnership.Authored, Status = status, Approval = status == TestDataAssetStatus.Approved ? TestDataApproval.Approved : TestDataApproval.Unapproved,
        DataType = TestDataDataType.JsonPayload, Sensitivity = TestDataSensitivity.Internal, Reviewable = true,
    };

    private IRenderedComponent<TestDataPage> Page(string url = "test-data")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=td-page]").GetAttribute("aria-busy").Should().Be("false"));
        return page;
    }

    private static List<string?> Aliases(AngleSharp.Dom.IElement group) => [.. group.QuerySelectorAll("[data-testid=td-asset]").Select(r => r.GetAttribute("data-alias"))];

    [Fact]
    public void Built_in_data_is_grouped_and_labelled_from_the_backend_set_list_and_stays_editable_and_deletable()
    {
        var page = Page();
        var groups = page.FindAll("[data-testid=td-group]");
        groups.Select(g => g.GetAttribute("data-group")).Should().Equal("set-kode67", "yours", "deprecated");
        groups[0].QuerySelector("[data-testid=td-group-toggle]")!.TextContent.Should().Contain("Built-in · Kode 6/7 (M01 – Gradert tilgang)");
        Aliases(groups[0]).Should().Equal("kode67-barn", "kode67-saksbehandlere");
        Aliases(groups[1]).Should().Equal("my-order");
        groups[0].QuerySelector("[data-testid=td-group-summary]")!.TextContent.Should().Be("2 items · 1 needs approval · 1 missing · 1 edited");

        var seeded = page.Find("[data-testid=td-asset][data-alias=kode67-saksbehandlere]");
        seeded.QuerySelector("[data-testid=td-builtin]")!.TextContent.Should().Be("Seeded");
        seeded.QuerySelector("[data-testid=td-edited]")!.TextContent.Should().Be("Edited", "the tester changed it after it was added");
        seeded.QuerySelector("[data-testid=td-edit-data]").Should().NotBeNull("built-in data is editable");
        seeded.QuerySelector("[data-testid=td-delete]").Should().NotBeNull("built-in data is deletable");
        page.Find("[data-testid=td-asset][data-alias=kode67-barn]").QuerySelector("[data-testid=td-edited]").Should().BeNull();
        page.Find("[data-testid=td-asset][data-alias=my-order]").QuerySelector("[data-testid=td-builtin]").Should().BeNull("the tester's own data is not built-in");

        // Deprecated items are history: collapsed by default, one click away.
        var deprecatedToggle = groups[2].QuerySelector("[data-testid=td-group-toggle]")!;
        deprecatedToggle.GetAttribute("aria-expanded").Should().Be("false");
        page.Find($"#{deprecatedToggle.GetAttribute("aria-controls")}").HasAttribute("hidden").Should().BeTrue();
        page.Find("[data-testid=td-group][data-group=deprecated] [data-testid=td-group-toggle]").Click();
        page.Find("[data-testid=td-group][data-group=deprecated] .td-group-body").HasAttribute("hidden").Should().BeFalse();
    }

    [Fact]
    public void Details_show_plain_facts_first_and_keep_technical_details_collapsed()
    {
        var page = Page();
        page.Find("[data-testid=td-asset][data-alias=kode67-barn] [data-testid=td-toggle]").Click();
        var detail = page.Find("[data-testid=td-asset][data-alias=kode67-barn]").NextElementSibling!;
        detail.QuerySelector("[data-testid=td-builtin-detail]")!.TextContent.Should().Contain("Comes with BirkNext (Kode 6/7 (M01 – Gradert tilgang))").And.Contain("never changes an edited one");
        detail.QuerySelector("[data-testid=td-status-detail]")!.TextContent.Should().Be("Draft — approve it to let tests use this version.");
        detail.QuerySelector("[data-testid=td-approve]")!.TextContent.Should().Be("Approve kode67-barn");
        var tech = detail.QuerySelector("[data-testid^=td-tech-][data-testid$=-body]")!;
        tech.HasAttribute("hidden").Should().BeTrue("version, provenance, schema and capabilities are collapsed");
        tech.QuerySelector("[data-testid=td-provenance-source]")!.TextContent.Should().Be("Added in Test Data");
    }

    [Fact]
    public void Approve_in_the_row_approves_the_current_version_and_says_so_next_to_the_row()
    {
        var page = Page();
        page.Find("[data-testid=td-asset][data-alias=kode67-saksbehandlere]").QuerySelector("[data-testid=td-row-approve]").Should().BeNull("approved data has nothing to approve");
        page.Find("[data-testid=td-asset][data-alias=my-order] [data-testid=td-row-approve]").Click();

        _api.Approved.Should().Equal("authored:my-order");
        page.Find("[data-testid=td-asset][data-alias=my-order] [data-testid=td-row-status]").TextContent.Should().Be("my-order approved (this version, scope Shared).");
        page.FindAll("[data-testid=td-action-status]").Should().BeEmpty("one announcement, next to the button");
    }

    [Fact]
    public void Approve_all_drafts_approves_every_draft_of_the_group()
    {
        _api.Assets.Add(Authored("my-second", "Min andre"));
        var page = Page();
        page.Find("[data-testid=td-group][data-group=yours] [data-testid=td-group-approve-all]").Click();
        _api.Approved.Should().BeEquivalentTo(["authored:my-order", "authored:my-second"]);
        page.Find("[data-testid=td-action-status]").TextContent.Should().Be("2 of 2 drafts in Your data approved (their current versions).");
    }

    [Fact]
    public void Restore_missing_of_one_set_restores_that_set_and_names_the_items_by_label()
    {
        var page = Page();
        page.Find("[data-testid=td-builtins-removed]").TextContent.Should().Contain("1 item in Kode 6/7 (M01 – Gradert tilgang)");
        var restore = page.Find("[data-testid=td-group][data-group=set-kode67] [data-testid=td-group-restore]");
        restore.TextContent.Should().Be("Restore missing (1)");
        restore.GetAttribute("aria-label").Should().Be("Restore missing items of Kode 6/7 (M01 – Gradert tilgang)");
        restore.Click();

        _api.Restored.Should().Equal("kode67");
        page.WaitForAssertion(() => page.FindAll("[data-testid=td-builtins-removed]").Should().BeEmpty());
        page.Find("[data-testid=td-group-message]").TextContent.Should().Be("Restored: Kode 6/7 – searchBarn på B999-96.");
        Aliases(page.Find("[data-testid=td-group][data-group=set-kode67]")).Should().Contain("kode67-sok-testbarn");
        page.FindAll("[data-testid=td-group-restore]").Should().BeEmpty("nothing is missing any more");
    }

    [Fact]
    public void Maintenance_has_one_card_per_built_in_set_with_restore_always_available()
    {
        var page = Page("test-data?section=maintenance");
        var card = page.Find("[data-testid=td-builtin-set][data-set=kode67]");
        card.QuerySelector("h3")!.TextContent.Should().Be("Kode 6/7 (M01 – Gradert tilgang)");
        card.QuerySelector("[data-testid=td-builtin-set-state]")!.TextContent.Should().Be("1 of 3 missing: Kode 6/7 – searchBarn på B999-96.");
        card.QuerySelector("[data-testid=td-builtin-set-edited]")!.TextContent.Should().Be("1 edited by you — kept as they are when you restore.");
        card.QuerySelector("[data-testid=td-builtin-show]")!.GetAttribute("href").Should().Be("test-data?set=kode67");

        page.Find("[data-testid=td-builtin-restore]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=td-builtin-set-state]").TextContent.Should().Be("Everything is present (3 of 3)."));
        page.Find("[data-testid=td-builtin-restore]").HasAttribute("disabled").Should().BeFalse("Restore stays reachable when nothing is missing");
        page.Find("[data-testid=td-builtin-restore]").Click();
        page.Find("[data-testid=td-builtin-set-message]").TextContent.Should().Be("Nothing was missing in Kode 6/7 (M01 – Gradert tilgang).");
        _api.Restored.Should().Equal("kode67", "kode67");
    }

    [Fact]
    public void Deleting_built_in_data_says_it_can_be_restored()
    {
        var page = Page();
        page.Find("[data-testid=td-asset][data-alias=kode67-barn] [data-testid=td-delete]").Click();
        page.WaitForElement("[data-testid=tda-builtin-note]").TextContent.Should().Contain("This is built-in data (Kode 6/7 (M01 – Gradert tilgang))").And.Contain("Restore missing");
        page.Find("[data-testid=tda-cancel]").Click();

        page.Find("[data-testid=td-asset][data-alias=my-order] [data-testid=td-delete]").Click();
        page.WaitForElement("[data-testid=tda-delete-simple]").TextContent.Should().Be("This cannot be undone.");
        page.FindAll("[data-testid=tda-builtin-note]").Should().BeEmpty("the tester's own data cannot be restored");
    }

    [Theory]
    [InlineData("assets", "data")]
    [InlineData("data", "data")]
    [InlineData("overview", "messages")]
    [InlineData("fixtures", "messages")]
    [InlineData("altinn", "messages")]
    [InlineData("messages", "messages")]
    [InlineData("requests", "requests")]
    [InlineData("maintenance", "maintenance")]
    [InlineData("nonsense", null)]
    [InlineData(null, null)]
    public void Old_and_new_section_names_map_to_the_tabs(string? section, string? tab) => TestDataPage.MapSection(section).Should().Be(tab);

    [Theory]
    [InlineData("test-data?section=assets&asset=kode67-", "data")]
    [InlineData("test-data?section=overview", "messages")]
    [InlineData("test-data?section=fixtures&create=xml", "messages")]
    [InlineData("test-data?role=reporter", "messages")]
    [InlineData("test-data?set=kode67", "data")]
    [InlineData("test-data", "data")]
    public void Old_links_open_the_matching_tab(string url, string tab)
    {
        var page = Page(url);
        page.Find("[role=tab][aria-selected=true]").GetAttribute("data-testid").Should().Be($"td-section-{tab}");
        var panel = page.Find("[role=tabpanel]");
        panel.GetAttribute("id").Should().Be($"td-panel-{tab}");
        panel.GetAttribute("aria-labelledby").Should().Be($"td-tab-{tab}");
        page.Find($"#td-tab-{tab}").GetAttribute("aria-controls").Should().Be($"td-panel-{tab}");
    }

    [Fact]
    public void The_asset_link_from_kode67_prefills_the_search_and_shows_only_the_group()
    {
        var page = Page("test-data?section=assets&asset=kode67-");
        page.Find("[data-testid=td-search]").GetAttribute("value").Should().Be("kode67-");
        page.FindAll("[data-testid=td-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("set-kode67");
    }

    [Fact]
    public void The_set_link_opens_the_group_and_moves_focus_to_it()
    {
        var page = Page("test-data?set=kode67");
        page.Find("[data-testid=td-group][data-group=set-kode67] [data-testid=td-group-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        page.WaitForAssertion(() => JSInterop.Invocations.Where(i => i.Identifier == "birknextFocusElement").Select(i => i.Arguments.Single()).Should().Contain("td-group-set-kode67-toggle"));
    }

    [Fact]
    public void Requests_is_hidden_with_nothing_requested_but_shown_on_a_deep_link_or_a_linked_request()
    {
        Page().FindAll("[data-testid=td-section-requests]").Should().BeEmpty("nothing is requested");

        var deepLink = Page("test-data?consumer=flow-checker&dataType=SimpleValues&variable=id&in=path");
        deepLink.Find("[data-testid=td-section-requests]").GetAttribute("aria-selected").Should().Be("true");
        deepLink.Find("[data-testid=td-request]");

        _api.Requirements.Add(new() { Id = "req-1", Consumer = new() { ConsumerType = "Journey", ConsumerId = "j1", DisplayName = "J1" }, Usage = "Form value", RequestedDataType = TestDataDataType.SimpleValues });
        var linked = Page("test-data");
        linked.Find("[data-testid=td-section-requests]").TextContent.Should().Be("Requests (1 open)");
        linked.Find("[data-testid=td-section-data]").GetAttribute("aria-selected").Should().Be("true", "Data stays the default");
    }

    [Fact]
    public void Tabs_follow_the_tabs_pattern_and_arrow_keys_move_between_them()
    {
        var page = Page();
        page.Find("[data-testid=td-sections]").GetAttribute("role").Should().Be("tablist");
        page.FindAll("[role=tab]").Select(t => t.GetAttribute("tabindex")).Should().Equal("0", "-1", "-1");

        page.Find("[data-testid=td-sections]").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        page.WaitForAssertion(() => page.Find("[data-testid=td-section-messages]").GetAttribute("aria-selected").Should().Be("true"));
        Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("section=messages");
        page.Find("[data-testid=td-sections]").KeyDown(new KeyboardEventArgs { Key = "End" });
        page.WaitForAssertion(() => page.Find("[data-testid=td-section-maintenance]").GetAttribute("aria-selected").Should().Be("true"));
        page.Find("[data-testid=td-sections]").KeyDown(new KeyboardEventArgs { Key = "Home" });
        page.WaitForAssertion(() => page.Find("[data-testid=td-section-data]").GetAttribute("aria-selected").Should().Be("true"));
        page.Find("[data-testid=td-section-maintenance]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=td-builtins]"));
    }

    [Fact]
    public void Quick_filters_have_counts_and_the_other_filters_sit_behind_More_filters()
    {
        // 2026-12-10 (user: «Add pagination and filters to testdata page just like testplan»): chips with counts, as Testplaner.
        var page = Page();
        page.Find("[data-testid=td-quick-approval]").GetAttribute("aria-label").Should().Be("Needs approval (2)");
        page.Find("[data-testid=td-quick-approved]").GetAttribute("aria-label").Should().Be("Approved (1)");
        var toggle = page.Find("[data-testid=td-filters-toggle]");
        toggle.TextContent.Should().Be("More filters");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        page.FindAll("[data-testid=td-filter]").Select(f => f.GetAttribute("data-filter")).Should().BeSubsetOf(["status", "type"], "the rest sit under More filters");

        page.Find("[data-testid=td-quick-approval]").Click();
        page.FindAll("[data-testid=td-asset]").Select(r => r.GetAttribute("data-alias")).Should().BeEquivalentTo(["kode67-barn", "my-order"]);
        page.Find("[data-testid=td-filter-count]").TextContent.Should().Contain("(filtered)");
        page.Find("[data-testid=td-clear-filters]").Click();

        page.Find("[data-testid=td-filters-toggle]").Click();
        page.FindAll("[data-testid=td-filter]").Select(f => f.GetAttribute("data-filter")).Should().Contain("usage");
        page.Find($"[data-testid=td-filter-status-option][data-value={nameof(TestDataAssetStatus.Approved)}]").Click();
        page.Find("[data-testid=td-filters-toggle]").TextContent.Should().Be("Fewer filters (1 chosen)");
        page.FindAll("[data-testid=td-asset]").Select(r => r.GetAttribute("data-alias")).Should().Equal("kode67-saksbehandlere");
    }

    /// <summary>2026-12-09 (one seeding rule): each built-in set shows the seed mark with its trigger, and «Reset to default…» (tooltip: only BirkNext's
    /// items, your rows and data kept) asks first, then resets the set; answered no, nothing is sent.</summary>
    [Fact]
    public void A_built_in_set_shows_its_trigger_and_Reset_to_default_asks_first()
    {
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        confirm.SetupSequence(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).ReturnsAsync(false).ReturnsAsync(true);
        Services.AddSingleton(confirm.Object);
        var page = Page("test-data?section=maintenance");
        var card = page.Find("[data-testid=td-builtin-set][data-set=kode67]");
        var mark = card.QuerySelector("[data-testid=td-builtin-set-trigger]")!;
        (mark.TextContent.Trim(), mark.ClassList.Contains("ui-seed-tag")).Should().Be(("Seeded when M2LB is imported", true));
        page.Find("[data-testid=td-builtin-restore]").GetAttribute("title").Should().Be(BirkNext.Ui.SeedSetPanel.RestoreTitleFor(false));
        page.Find("[data-testid=td-builtin-reset]").GetAttribute("title").Should().Contain("Rows you added to a seeded data set are kept");

        page.Find("[data-testid=td-builtin-reset]").Click();
        _api.Reset.Should().BeEmpty("answered no");
        page.Find("[data-testid=td-builtin-reset]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=td-builtin-set-message]").TextContent.Should().Be("Reset to default: 2 item(s)."));
        _api.Reset.Should().Equal("kode67");
        confirm.Verify(c => c.AskAsync(It.Is<BirkNext.Ui.ConfirmOptions>(o => o.Message!.StartsWith("1 item(s) you edited") && o.Danger)), Times.Exactly(2));
    }

    [Fact]
    public void A_seeded_row_wears_the_seed_mark_with_its_trigger()
    {
        var page = Page();
        var mark = page.Find("[data-testid=td-asset][data-alias=kode67-barn] [data-testid=td-builtin]");
        mark.ClassList.Should().Contain("ui-seed-tag");
        mark.GetAttribute("title").Should().StartWith("Seeded when M2LB is imported.");
        page.FindAll("[data-testid=td-asset][data-alias=my-order] [data-testid=td-builtin]").Should().BeEmpty("the tester's own data has no seed mark");
    }
}
