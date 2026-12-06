using BirkNext.TestData;
using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Test Data rows (2026-12-06): Duplicate, Deprecate and Delete are in a «…» menu per row (WAI-ARIA menu button: aria-haspopup="menu",
/// aria-expanded, arrow keys, Escape returns focus to the button, a click outside closes, one menu open at a time; a protected item has no
/// Delete), and Details → «Used by» lists the testplan cases of the selected project that name the alias, linked to the case in the workspace
/// that lists the testplan. Synthetic placeholders only.
/// </summary>
public sealed class TestDataRowMenuTests : BunitContext
{
    private static readonly Guid TechnicalPlan = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid ManualPlan = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private readonly FakeApi _api = new();

    public TestDataRowMenuTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ITestDataApiService>(_api);
        Services.AddScoped<OverflowMenuCoordinator>();
    }

    private sealed class FakeApi : ITestDataApiService
    {
        public List<TestDataAssetSummary> Assets { get; } =
        [
            Authored("kode67-barn", "Kode 6/7 – syntetiske barn"),
            Authored("kode67-saksbehandlere", "Kode 6/7 – saksbehandlere", TestDataAssetStatus.Approved),
            new()
            {
                Id = "protected:child-default", Alias = "child-default", Label = "Default child", Kind = TestDataKind.Scalar, Source = "Protected defaults", SourceId = "protected",
                Ownership = TestDataOwnership.ProtectedDefault, Status = TestDataAssetStatus.Approved, Approval = TestDataApproval.Approved,
                DataType = TestDataDataType.SimpleValues, Sensitivity = TestDataSensitivity.Internal, Reviewable = true,
            },
        ];
        public List<string> Projects { get; } = [];
        public List<(string Alias, string NewAlias)> Duplicated { get; } = [];
        public List<string> Deprecated { get; } = [];
        public TestDataTestPlanUsages? Usages { get; set; }

        public Task<(TestDataCatalogView? Catalog, string? Error)> CatalogAsync(CancellationToken ct = default) =>
            Task.FromResult<(TestDataCatalogView?, string?)>((new([.. Assets], [], []), null));
        public Task<(TestDataAssetDetail? Detail, string? Error)> AssetAsync(string id, CancellationToken ct = default) =>
            Task.FromResult<(TestDataAssetDetail?, string?)>((new TestDataAssetDetail(Assets.Single(a => a.Id == id), null, "Sensitive: the value stays in the backend and is never shown."), null));
        public Task<(IReadOnlyList<TestDataAssetUsage>? References, string? Error)> ReferencesAsync(CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<TestDataAssetUsage>?, string?)>(([], null));
        public Task<(TestDataResourceSaveResult? Result, string? Error)> DuplicateResourceAsync(string alias, string newAlias, CancellationToken ct = default)
        {
            Duplicated.Add((alias, newAlias));
            return Task.FromResult<(TestDataResourceSaveResult?, string?)>((new TestDataResourceSaveResult(true, null, new([]), null), null));
        }
        public Task<string?> DeprecateAsync(string assetId, CancellationToken ct = default) { Deprecated.Add(assetId); return Task.FromResult<string?>(null); }
        public Task<(TestDataTestPlanUsages? Usages, string? Error)> TestPlanUsagesAsync(string projectKey, CancellationToken ct = default)
        {
            Projects.Add(projectKey);
            return Task.FromResult<(TestDataTestPlanUsages?, string?)>((Usages, Usages is null ? "The backend is not reachable." : null));
        }
    }

    private static TestDataAssetSummary Authored(string alias, string label, TestDataAssetStatus status = TestDataAssetStatus.Draft) => new()
    {
        Id = $"authored:{alias}", Alias = alias, Label = label, Kind = TestDataKind.Structured, MediaType = "application/json", Source = "Added in Test Data", SourceId = "authored",
        Ownership = TestDataOwnership.Authored, Status = status, Approval = status == TestDataAssetStatus.Approved ? TestDataApproval.Approved : TestDataApproval.Unapproved,
        DataType = TestDataDataType.JsonPayload, Sensitivity = TestDataSensitivity.Internal, Reviewable = true,
    };

    private IRenderedComponent<TestDataPage> Page()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("test-data");
        var page = Render<TestDataPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=td-page]").GetAttribute("aria-busy").Should().Be("false"));
        return page;
    }

    private static string Row(string alias) => $"[data-testid=td-asset][data-alias={alias}]";
    private static string MenuButton(string alias) => $"{Row(alias)} [data-testid=td-row-menu]";
    private static string MenuList(string alias) => $"{Row(alias)} [role=menu]";

    private static string Wrap(string alias) => $"{Row(alias)} [data-testid=td-row-menu-wrap]";

    private IReadOnlyList<string> Focused() =>
        [.. JSInterop.Invocations.Where(i => i.Identifier == "birknextFocusElement").Select(i => i.Arguments.Single()?.ToString() ?? "")];

    /// <summary>The shared menu's focus moves: "{menu id}:{first|last|next|previous}".</summary>
    private IReadOnlyList<string> Moves() =>
        [.. JSInterop.Invocations.Where(i => i.Identifier == "birknextMenuMove").Select(i => $"{i.Arguments[0]}:{i.Arguments[1]}")];

    [Fact]
    public void Duplicate_and_Delete_are_in_a_closed_menu_button_named_after_the_row()
    {
        var page = Page();
        var button = page.Find(MenuButton("kode67-saksbehandlere"));
        button.GetAttribute("aria-haspopup").Should().Be("menu");
        button.GetAttribute("aria-expanded").Should().Be("false");
        button.GetAttribute("aria-label").Should().Be("More actions for Kode 6/7 – saksbehandlere");
        button.Id.Should().Be("td-more-authored-kode67-saksbehandlere");
        var menu = page.Find(MenuList("kode67-saksbehandlere"));
        menu.Id.Should().Be(button.GetAttribute("aria-controls"));
        menu.HasAttribute("hidden").Should().BeTrue("the menu is closed until asked for");
        menu.QuerySelectorAll("[role=menuitem]").Select(i => i.GetAttribute("data-testid")).Should().Equal("td-duplicate", "td-row-deprecate", "td-delete");
        page.Find(Row("kode67-saksbehandlere")).QuerySelectorAll(".td-row-actions > button").Select(b => b.TextContent.Trim()).Should().Equal(["Details", "Edit"],
            "Edit (and Approve for a draft) stay in the row; the rest is in the menu");
        page.Find(Row("kode67-barn")).QuerySelector("[data-testid=td-row-approve]").Should().NotBeNull("Approve stays visible in the row");
    }

    [Fact]
    public void Clicking_opens_the_menu_with_focus_on_the_first_item_only_one_menu_is_open_and_a_click_outside_closes_it()
    {
        var page = Page();
        page.Find(MenuButton("kode67-barn")).Click();
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("true");
        page.Find(MenuList("kode67-barn")).HasAttribute("hidden").Should().BeFalse();
        var menuId = page.Find(MenuList("kode67-barn")).Id;
        page.WaitForAssertion(() => Moves().Should().Contain($"{menuId}:first", "focus moves to the first item"));

        page.Find(MenuButton("kode67-saksbehandlere")).Click();
        page.Find(MenuButton("kode67-saksbehandlere")).GetAttribute("aria-expanded").Should().Be("true");
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("false", "opening another row's menu closes this one");
        page.FindAll("[role=menu]:not([hidden])").Should().HaveCount(1);

        page.Find($"{Row("kode67-saksbehandlere")} [data-testid=td-row-menu-wrap-backdrop]").Click();
        page.Find(MenuButton("kode67-saksbehandlere")).GetAttribute("aria-expanded").Should().Be("false");
        page.FindAll("[role=menu]:not([hidden])").Should().BeEmpty();
    }

    [Fact]
    public void Arrow_keys_open_and_move_in_the_menu_and_Escape_closes_it_and_returns_focus_to_the_button()
    {
        var page = Page();
        var menuId = page.Find(MenuList("kode67-barn")).Id;
        page.Find(Wrap("kode67-barn")).KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("true");
        page.WaitForAssertion(() => Moves().Last().Should().Be($"{menuId}:first"));

        foreach (var (key, where) in new[] { ("ArrowDown", "next"), ("End", "last"), ("ArrowUp", "previous"), ("Home", "first") })
        {
            page.Find(Wrap("kode67-barn")).KeyDown(new KeyboardEventArgs { Key = key });
            Moves().Last().Should().Be($"{menuId}:{where}", key);
        }
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("true", "moving never closes the menu");

        page.Find(Wrap("kode67-barn")).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("false");
        page.Find(MenuList("kode67-barn")).HasAttribute("hidden").Should().BeTrue();
        Focused().Last().Should().Be("td-more-authored-kode67-barn", "Escape returns focus to the menu button");

        page.Find(Wrap("kode67-barn")).KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        page.WaitForAssertion(() => Moves().Last().Should().Be($"{menuId}:last", "ArrowUp opens on the last item"));

        var focusCalls = Focused().Count;
        page.Find(Wrap("kode67-barn")).KeyDown(new KeyboardEventArgs { Key = "Tab" });
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("false", "Tab closes the menu");
        Focused().Count.Should().Be(focusCalls, "Tab moves on; focus is not pulled back (no trap)");
    }

    [Fact]
    public void A_protected_item_has_no_Delete_in_its_menu()
    {
        var page = Page();
        var row = page.Find(Row("child-default"));
        row.QuerySelector("[data-testid=td-not-deletable]")!.TextContent.Should().Contain("Protected");
        row.QuerySelector("[data-testid=td-delete]").Should().BeNull("a protected item is never deletable");
        row.QuerySelector("[data-testid=td-duplicate]").Should().BeNull("only data added in Test Data can be duplicated");
        row.QuerySelectorAll("[role=menuitem]").Select(i => i.GetAttribute("data-testid")).Should().Equal("td-row-deprecate");
    }

    [Fact]
    public void Duplicate_and_Deprecate_from_the_menu_still_work()
    {
        var page = Page();
        page.Find(MenuButton("kode67-barn")).Click();
        page.Find($"{Row("kode67-barn")} [data-testid=td-duplicate]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=td-action-status]").TextContent.Should().Contain("kode67-barn duplicated as kode67-barn-copy"));
        _api.Duplicated.Should().Equal([("kode67-barn", "kode67-barn-copy")]);
        page.Find(MenuButton("kode67-barn")).GetAttribute("aria-expanded").Should().Be("false", "a choice closes the menu");
        Focused().Should().Contain("td-more-authored-kode67-barn", "focus goes back to the menu button");

        page.Find(MenuButton("kode67-saksbehandlere")).Click();
        page.Find($"{Row("kode67-saksbehandlere")} [data-testid=td-row-deprecate]").Click();
        page.WaitForAssertion(() => _api.Deprecated.Should().Equal("authored:kode67-saksbehandlere"));
    }

    [Fact]
    public void Delete_from_the_menu_opens_the_dialog_and_cancelling_returns_focus_to_the_menu_button()
    {
        var page = Page();
        page.Find(MenuButton("kode67-barn")).Click();
        page.Find($"{Row("kode67-barn")} [data-testid=td-delete]").Click();
        page.WaitForElement("[data-testid=tda-cancel]").Click();
        page.WaitForAssertion(() => Focused().Last().Should().Be("td-more-authored-kode67-barn"));
    }

    private void SelectProject(string? project) =>
        Services.AddSingleton(WorkspaceSnapshots.Projection(project is null ? CurrentWorkspaceSnapshot.None() : WorkspaceSnapshots.Loaded("Workspace", project, "M2LB")).Object);

    private static TestDataTestPlanUsages UsagesFor(string project) => new(project, 3,
    [
        new("kode67-barn", TechnicalPlan, "Kode 6/7 – API-kall ende til ende", ScenarioTestKind.Technical, "case-k67-api-01",
            "K67-API-01 searchBarn som saksbehandler A viser alle fire testbarna", ["Preconditions", "Test data"]) { FromBirkNext = true },
        new("kode67-barn", ManualPlan, "Kode 6/7 – manuell test", null, "case-k67-m-01", "K67-01 Saksbehandler uten tilgang ser ikke barnet", ["Test data"]),
    ], false);

    [Fact]
    public void Used_by_lists_the_testplan_cases_that_name_the_alias_with_a_link_to_each_case()
    {
        SelectProject("m2lb");
        _api.Usages = UsagesFor("m2lb");
        var page = Page();
        _api.Projects.Should().ContainSingle("one read per page load").Which.Should().Be("m2lb");
        page.Find($"{Row("kode67-barn")} [data-testid=td-used-count]").TextContent.Should().Be("2 testplan cases", "consumers and testplan cases are counted, and the text says which");
        page.Find($"{Row("kode67-saksbehandlere")} [data-testid=td-used-count]").TextContent.Should().Be("Unused");
        page.Find("[data-testid=td-quick-unused]").ParentElement!.TextContent.Should().Contain("Not used (2)", "a testplan case is a use");
        page.FindAll("[data-testid=td-used-by-note]").Should().BeEmpty();

        page.Find($"{Row("kode67-barn")} [data-testid=td-toggle]").Click();
        var rows = page.WaitForElements("[data-testid=td-testplan-usage]");
        rows.Should().HaveCount(2);
        rows[0].TextContent.Should().StartWith("Testplan «Kode 6/7 – API-kall ende til ende» – case «K67-API-01 searchBarn som saksbehandler A viser alle fire testbarna»")
            .And.Contain("(in preconditions, test data)");
        rows[0].QuerySelector("a")!.GetAttribute("href").Should().Be($"{TechnicalTestingPresentation.PlanRoute}?draft={TechnicalPlan}&case=case-k67-api-01",
            "a technical testplan opens in Technical Testing");
        rows[1].QuerySelector("a")!.GetAttribute("href").Should().Be($"{ManualTestingPresentation.PlanRoute}?draft={ManualPlan}&case=case-k67-m-01",
            "an untagged testplan opens in Manual Testing");
        page.FindAll("[data-testid=td-detail]").First(d => d.QuerySelector("[data-testid=td-testplan-usage]") is not null)
            .TextContent.Should().NotContain("No consumer references this yet", "a testplan case uses it");

        page.Find($"{Row("kode67-saksbehandlere")} [data-testid=td-toggle]").Click();
        page.WaitForAssertion(() => page.Find($"#td-detail-authored-kode67-saksbehandlere [data-testid=td-testplan-usage-none]").TextContent
            .Should().Be("No testplan case in this project names kode67-saksbehandlere."));
    }

    [Fact]
    public void Without_a_selected_project_Used_by_says_so_and_no_testplans_are_read()
    {
        SelectProject(null);
        var page = Page();
        page.Find($"{Row("kode67-barn")} [data-testid=td-toggle]").Click();
        page.WaitForElement("[data-testid=td-testplan-usage-no-project]").TextContent.Should().StartWith("No project is selected, so testplans are not checked.");
        page.Find("[data-testid=td-used-by-note]").TextContent.Should().Be("«Used by» counts consumers only: no project is selected, so testplans are not checked.");
        page.Find($"{Row("kode67-barn")} [data-testid=td-used-count]").TextContent.Should().Be("No consumers");
        _api.Projects.Should().BeEmpty();
    }

    [Fact]
    public void A_testplan_read_that_fails_is_said_plainly()
    {
        SelectProject("m2lb");
        var page = Page();
        page.Find($"{Row("kode67-barn")} [data-testid=td-toggle]").Click();
        page.WaitForElement("[data-testid=td-testplan-usage-error]").TextContent.Should().Be("Testplans could not be checked: The backend is not reachable.");
    }
}
