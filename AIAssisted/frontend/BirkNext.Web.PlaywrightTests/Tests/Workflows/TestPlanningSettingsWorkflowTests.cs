using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-13 (System Settings › Test Planning overhaul: «See the long tab names. Too much text.»), end to end in the browser on the real M2LB
/// import: the short tabs with tooltips; a dashboard part switched off; a card of the top row moved one place up with the KEYBOARD (Arrow Up on its
/// handle — the kit ReorderList); Save in the sticky ActionBar; Testoversikt then shows the new order without the part; no horizontal scroll at
/// 390 px; screenshots of each step. Everything changed is put back by the test (the setup is installation-wide).
/// Not run by the agent that wrote it («Don't wait for tests»): the first run is the user's.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class TestPlanningSettingsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private const string Settings = "/admin/system-settings?section=manual-testing&tab=overview";
    /// <summary>The key figure switched off: a core card of the top row, off-able, on by default.</summary>
    private const string Hidden = "metric.approved";
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly List<string> _pageErrors = [];

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private void Log(string line) => output.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");

    private async Task ShotAsync(IPage page, string name) =>
        await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"test-planning-settings-{name}.png"), FullPage = true });

    private static async Task OpenSettingsAsync(IPage page)
    {
        await page.GotoAsync(BrowserTestServers.FrontendUrl + Settings, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("mtds-preview")).ToBeVisibleAsync(new() { Timeout = 120000 });
    }

    private static async Task<string[]> TopRowAsync(IPage page) =>
        await page.GetByTestId("mtds-kpi-item").EvaluateAllAsync<string[]>("items => items.map(i => i.dataset.id)");

    private static async Task OpenTopRowOrderAsync(IPage page)
    {
        var toggle = page.GetByTestId("mtds-kpi-order-toggle");
        if (await page.Locator("[data-testid=mtds-kpi-order]").IsVisibleAsync()) return;
        await toggle.ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtds-kpi-order")).ToBeVisibleAsync();
    }

    private static async Task SaveAsync(IPage page)
    {
        await Assertions.Expect(page.GetByTestId("mtds-save")).ToBeEnabledAsync();
        await page.GetByTestId("mtds-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtds-notice")).ToContainTextAsync("Saved", new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("mtds-save-why")).ToContainTextAsync("Nothing to save");
    }

    private static async Task AssertNoHorizontalScrollAsync(IPage page, string where) =>
        (await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth")).Should().BeFalse($"no horizontal scroll at 390 px ({where})");

    /// <summary>Testoversikt's top row (the shown cards, in order), after choosing all modules when M2LB asks for a module first.</summary>
    private static async Task<string[]> BoardTopRowAsync(IPage page)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 300000 });
        await page.Locator("[data-testid=mto-kpis], [data-testid=mto-choose-module]").First.WaitForAsync(new() { Timeout = 300000 });
        if (await page.GetByTestId("mto-choose-module").CountAsync() > 0)
        {
            await page.GetByTestId("ssp-module").SelectOptionAsync("(all-modules)");
            await Assertions.Expect(page.GetByTestId("mto-choose-module")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        }
        await page.GetByTestId("mto-kpis").WaitForAsync(new() { Timeout = 300000 });
        return await page.Locator("[data-testid=mto-kpis] .mto-kpi-slot").EvaluateAllAsync<string[]>("slots => slots.map(s => s.dataset.slot)");
    }

    [BrowserFact(RealM2lbImport.ArchiveVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_tester_switches_a_part_off_moves_a_card_by_keyboard_saves_and_sees_it_on_Testoversikt()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.PageError += (_, error) => _pageErrors.Add(error);
        string[]? original = null;
        var step = "import";
        try
        {
            // 0. The real M2LB import, so Testoversikt has figures to show.
            var states = await RealM2lbImport.ImportAsync(page, Path.Combine(Path.GetTempPath(), "birknext-tpset-" + Guid.NewGuid().ToString("N")[..6]));
            Log("Import: " + string.Join(" | ", states));

            // 1. Short tabs, each with its tooltip.
            step = "tabs";
            await OpenSettingsAsync(page);
            var tabs = page.Locator("[data-testid=mt-settings-tabs] [role=tab]");
            (await tabs.AllInnerTextsAsync()).Select(t => t.Trim()).Should().Equal("Manual dashboard", "Technical dashboard", "Grouping & templates", "Shared plans", "Classification rules");
            foreach (var tab in await tabs.AllAsync()) (await tab.GetAttributeAsync("title")).Should().NotBeNullOrWhiteSpace("the details are in the tooltip");
            await Assertions.Expect(page.GetByTestId("mtds-intro")).ToHaveTextAsync("Choose what Manual Testing's Testoversikt shows, and in what order.");
            await Assertions.Expect(page.Locator("[data-testid=mtds-row] .ui-switch-description")).ToHaveCountAsync(0); // no description inline
            await ShotAsync(page, "1-overview");

            // 2. Switch a key figure off: the preview and the save bar follow at once.
            step = "toggle";
            var toggle = page.Locator($"[data-testid=mtds-toggle][data-widget='{Hidden}']");
            if (!await toggle.IsCheckedAsync())
            {
                Log($"{Hidden} was off: switched on first so the journey starts from the default");
                await toggle.SetCheckedAsync(true, new() { Force = true });
                await SaveAsync(page);
            }
            var headlineBefore = await page.GetByTestId("mtds-preview-headline").InnerTextAsync();
            await toggle.SetCheckedAsync(false, new() { Force = true });
            await Assertions.Expect(page.GetByTestId("mtds-preview-headline")).Not.ToHaveTextAsync(headlineBefore);
            await Assertions.Expect(page.GetByTestId("mtds-unsaved")).ToHaveTextAsync("1 unsaved change");

            // 3. Move the third card of the top row one place up with the keyboard (focus its handle, Arrow Up).
            step = "reorder";
            await OpenTopRowOrderAsync(page);
            original = await TopRowAsync(page);
            Log("Top row before: " + string.Join(", ", original));
            var handle = page.GetByTestId("mtds-kpi-handle").Nth(2);
            await handle.FocusAsync();
            await page.Keyboard.PressAsync("ArrowUp");
            var expected = original.ToArray();
            (expected[1], expected[2]) = (expected[2], expected[1]);
            await Assertions.Expect(page.GetByTestId("mtds-kpi-item").Nth(1)).ToHaveAttributeAsync("data-id", expected[1]);
            (await TopRowAsync(page)).Should().Equal(expected);
            await Assertions.Expect(page.GetByTestId("mtds-kpi-announce")).ToContainTextAsync("position 2 of");
            (await page.EvaluateAsync<string?>("document.activeElement?.getAttribute('data-testid')")).Should().Be("mtds-kpi-handle", "focus stays on the moved row's handle");
            await Assertions.Expect(page.GetByTestId("mtds-unsaved-detail")).ToContainTextAsync("top-row order");
            await ShotAsync(page, "2-changed");

            // 4. Save in the sticky ActionBar.
            step = "save";
            await SaveAsync(page);
            await ShotAsync(page, "3-saved");

            // 5. Testoversikt: the moved card in its new place, the switched-off card gone.
            step = "board";
            var board = await BoardTopRowAsync(page);
            Log("Testoversikt top row: " + string.Join(", ", board));
            board.Should().NotContain(Hidden);
            board.Should().Equal(expected.Where(id => id != Hidden && board.Contains(id)), "Testoversikt shows the saved order");
            await ShotAsync(page, "4-testoversikt");

            // 6. 390 px: the settings page and its groups fit without horizontal scroll.
            step = "390";
            await page.SetViewportSizeAsync(390, 844);
            await OpenSettingsAsync(page);
            await AssertNoHorizontalScrollAsync(page, "Manual dashboard");
            await OpenTopRowOrderAsync(page);
            await page.Locator("[data-testid=mtds-group][data-group='Grafer'] [data-testid=mtds-group-summary]").ClickAsync();
            await AssertNoHorizontalScrollAsync(page, "groups open");
            await page.Locator("[data-testid=mtds-group][data-group='Grafer'] [data-testid=mtds-group-menu]").ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=mtds-group][data-group='Grafer'] [data-testid=mtds-group-all-on]")).ToBeVisibleAsync();
            await AssertNoHorizontalScrollAsync(page, "group menu open");
            await ShotAsync(page, "5-390px");
            await page.Keyboard.PressAsync("Escape");
            foreach (var tab in new[] { "technical-overview", "plans", "sharing", "classification" })
            {
                await page.GetByTestId("mt-settings-tab-" + tab).ClickAsync();
                await page.WaitForTimeoutAsync(1000);
                await AssertNoHorizontalScrollAsync(page, tab);
                await ShotAsync(page, "6-390px-" + tab);
            }
            _pageErrors.Should().BeEmpty();
        }
        catch (Exception e)
        {
            Log($"Failed at «{step}»: {e.Message}");
            await ShotAsync(page, "failed-" + step);
            throw;
        }
        finally
        {
            // Put the setup back: the part on again and the original order (the setup is shared by the whole run).
            try
            {
                await page.SetViewportSizeAsync(1440, 900);
                await OpenSettingsAsync(page);
                var toggle = page.Locator($"[data-testid=mtds-toggle][data-widget='{Hidden}']");
                if (!await toggle.IsCheckedAsync()) await toggle.SetCheckedAsync(true, new() { Force = true });
                if (original is not null)
                {
                    await OpenTopRowOrderAsync(page);
                    if (!(await TopRowAsync(page)).SequenceEqual(original))
                    {
                        await page.GetByTestId("mtds-kpi-handle").Nth(1).FocusAsync();
                        await page.Keyboard.PressAsync("ArrowDown");
                    }
                }
                if (await page.GetByTestId("mtds-save").IsEnabledAsync()) await SaveAsync(page);
            }
            catch (Exception e) { Log("Clean-up: " + e.Message); }
        }
    }
}
