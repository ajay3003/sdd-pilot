using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// The tool views no other journey opens: Frontend Quality Review's page views and «Automated testplans» (?view=testplans); Performance Test
/// Review's load-test list with a saved definition, «Real calls» and «Automated testplans»; API Quality Review → Contract checks' workspace
/// modes (?view=contracts&amp;mode=…) and a contract's Chains, Coverage and Lifecycle views (&amp;cview=…). The Target Environment and the
/// contract come from a local stand-in (<see cref="ContractStandIn"/>); no load is run and nothing external is contacted.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ToolViewsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly ContractStandIn _api = new();

    public async Task InitializeAsync()
    {
        _api.Start();
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        await _api.DisposeAsync();
    }

    private static Task GoAsync(IPage page, string path) =>
        page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{path}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

    private static async Task SetAsync(IPage page, string testId, string value)
    {
        var field = page.GetByTestId(testId).First;
        await field.FillAsync(value);
        await field.DispatchEventAsync("change");
    }

    [BrowserFact]
    public async Task Frontend_Performance_and_Contract_check_views_open_by_address()
    {
        // 2026-12-12: the settings are written on every page load unless a step keeps its own (sessionStorage pw-own-settings).
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-own-settings'))
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'views-standin', profiles: [{ id: 'views-standin',
              name: 'Views stand-in (Development)', environmentType: 'Development', targetUrl: '{{_api.Url}}/',
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var steps = new JourneySteps(page, output, "tool").Attach();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var loadTest = $"Views load test {suffix}";
        string? contract = null;
        try
        {
            // ── Frontend Quality Review ────────────────────────────────────────────────────────────────────────────────────────────────
            await steps.RunAsync("FQR page views: Review is current", async () =>
            {
                await GoAsync(page, "frontend-quality-review");
                var views = page.GetByTestId("fqr-page-views");
                await views.WaitForAsync(new() { Timeout = 120000 });
                (await views.Locator("[data-key]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.key)")).Should().Equal(["review", "testplans"]);
                await Assertions.Expect(views.Locator("[data-key=review]")).ToHaveAttributeAsync("aria-current", "page");
                await Assertions.Expect(page.GetByTestId("fqr-testplans")).ToHaveCountAsync(0);
                return "fqr-page-views = [review, testplans]; review current; no testplans panel";
            });

            await steps.RunAsync("FQR ?view=testplans shows Automated testplans", async () =>
            {
                await page.GetByTestId("fqr-page-views").Locator("[data-key=testplans]").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/frontend-quality-review\?view=testplans$"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("fqr-testplans")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("fqr-page-views").Locator("[data-key=testplans]")).ToHaveAttributeAsync("aria-current", "page");
                await Assertions.Expect(page.Locator("#fqt-heading")).ToContainTextAsync("Automated testplans");
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("fqr-testplans")).ToBeVisibleAsync(new() { Timeout = 120000 });
                return "clicked the tab: URL ?view=testplans, fqr-testplans visible with «Automated testplans»; still shown after reload";
            });

            // ── Performance Test Review ────────────────────────────────────────────────────────────────────────────────────────────────
            await steps.RunAsync("PTR: save a load test definition (no run)", async () =>
            {
                await GoAsync(page, "performance-test-review");
                await page.Locator("[data-testid=pt-empty-new], [data-testid=pt-home-new], [data-testid=pt-tab-scenario]").First.WaitForAsync(new() { Timeout = 120000 });
                var start = await page.GetByTestId("pt-empty-new").CountAsync() > 0 ? "pt-empty-new" : "pt-home-new";
                await page.GetByTestId(start).ClickAsync();
                await page.GetByTestId("pt-tab-scenario").WaitForAsync(new() { Timeout = 30000 });
                await SetAsync(page, "pt-name", loadTest);
                await page.GetByTestId("pt-tab-scenario").ClickAsync();
                await SetAsync(page, "pt-scenario-name", "List children");
                await page.GetByTestId("pt-add-step").ClickAsync();
                await SetAsync(page, "pt-step-path", "/api/children");
                await page.GetByTestId("pt-save").ClickAsync();
                await Assertions.Expect(page.GetByTestId("pt-save-state")).ToContainTextAsync("Saved", new() { Timeout = 30000 });
                return $"started from {start}; «{loadTest}» saved";
            });

            await steps.RunAsync("PTR list shows the saved definition and both New buttons", async () =>
            {
                await GoAsync(page, "performance-test-review");
                var home = page.GetByTestId("pt-home");
                await home.WaitForAsync(new() { Timeout = 120000 });
                var row = page.Locator("[data-testid=pt-home-row]", new() { HasText = loadTest });
                await Assertions.Expect(row).ToHaveCountAsync(1, new() { Timeout = 30000 });
                await Assertions.Expect(page.GetByTestId("pt-home-new")).ToBeVisibleAsync();
                await Assertions.Expect(page.GetByTestId("pt-home-new-graphql")).ToBeVisibleAsync();
                await Assertions.Expect(page.GetByTestId("pt-page-views").Locator("[data-key=tests]")).ToHaveAttributeAsync("aria-current", "page");
                var rows = await page.GetByTestId("pt-home-row").CountAsync();
                return $"pt-home with {rows} row(s) incl. «{loadTest}» (REST, Saved v1); pt-home-new + pt-home-new-graphql visible";
            });

            await steps.RunAsync("PTR ?view=real-calls shows the Real calls workspace", async () =>
            {
                await page.GetByTestId("pt-page-views").Locator("[data-key=real-calls]").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/performance-test-review\?view=real-calls$"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("pt-real-calls")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("pt-real-calls-no-target")).ToHaveCountAsync(0);
                await Assertions.Expect(page.GetByTestId("pt-page-views").Locator("[data-key=real-calls]")).ToHaveAttributeAsync("aria-current", "page");
                return "pt-real-calls visible (a Target Environment is active, so no pt-real-calls-no-target)";
            });

            // 2026-12-12 (final hardening, coverage gap): PTR without an active Target Environment says so and offers no calls.
            await steps.RunAsync("PTR ?view=real-calls without an active Target Environment shows «No Target Environment»", async () =>
            {
                await page.EvaluateAsync("""
                    () => { sessionStorage.setItem('pw-own-settings', '1'); const key = 'birknext:frontend-analysis-settings';
                      const s = JSON.parse(localStorage.getItem(key)); s.activeProfileId = null; localStorage.setItem(key, JSON.stringify(s)); }
                    """);
                try
                {
                    await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    var none = page.GetByTestId("pt-real-calls-no-target");
                    await Assertions.Expect(none).ToBeVisibleAsync(new() { Timeout = 120000 });
                    await Assertions.Expect(none).ToContainTextAsync("No Target Environment");
                    await Assertions.Expect(page.GetByTestId("pt-real-calls")).ToHaveCountAsync(0);
                    var shots = Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
                    Directory.CreateDirectory(shots);
                    await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "tool-ptr-no-target.png"), FullPage = true });
                    return "pt-real-calls-no-target: «" + (await none.InnerTextAsync()).Replace('\n', ' ') + "»; no pt-real-calls";
                }
                finally
                {
                    await page.EvaluateAsync("""
                        () => { const key = 'birknext:frontend-analysis-settings'; const s = JSON.parse(localStorage.getItem(key)); s.activeProfileId = 'views-standin';
                          localStorage.setItem(key, JSON.stringify(s)); sessionStorage.removeItem('pw-own-settings'); }
                        """);
                    await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("pt-real-calls")).ToBeVisibleAsync(new() { Timeout = 120000 });
                }
            });

            await steps.RunAsync("PTR ?view=testplans shows Automated testplans", async () =>
            {
                await GoAsync(page, "performance-test-review?view=testplans");
                await Assertions.Expect(page.GetByTestId("pt-testplans")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("#ptp-heading")).ToContainTextAsync("Automated testplans");
                await Assertions.Expect(page.GetByTestId("pt-page-views").Locator("[data-key=testplans]")).ToHaveAttributeAsync("aria-current", "page");
                await Assertions.Expect(page.GetByTestId("pt-home")).ToHaveCountAsync(0);
                return "pt-testplans visible; load-test list not shown";
            });

            // ── API Quality Review → Contract checks ───────────────────────────────────────────────────────────────────────────────────
            foreach (var mode in new[] { "import", "configure", "coverage", "review" })
            {
                await steps.RunAsync($"AQR Contract checks mode={mode}", async () =>
                {
                    await GoAsync(page, $"api-quality-review?view=contracts&mode={mode}");
                    await page.Locator("[data-testid=ct-page][aria-busy=false]").WaitForAsync(new() { Timeout = 120000 });
                    await Assertions.Expect(page.GetByTestId($"ct-mode-{mode}")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 30000 });
                    var others = await page.Locator(".ct-mode[aria-current=page]").CountAsync();
                    others.Should().Be(1, "only one workspace mode is current");
                    return $"ct-mode-{mode} aria-current=page (one current mode)";
                });
            }

            await steps.RunAsync("Import the stand-in's OpenAPI contract by URL", async () =>
            {
                await GoAsync(page, "api-quality-review/contracts");
                await page.GetByTestId("ct-open-import").ClickAsync(new() { Timeout = 120000 });
                await page.GetByTestId("ct-import-url-mode").CheckAsync();
                await page.GetByTestId("ct-import-url").FillAsync($"{_api.Url}/openapi.json");
                await page.GetByTestId("ct-import-name").FillAsync($"Views REST {suffix}");
                await page.GetByTestId("ct-import-submit").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ct-detail")).ToContainTextAsync($"Views REST {suffix}", new() { Timeout = 60000 });
                contract = new Uri(page.Url).Query.TrimStart('?').Split('&').First(p => p.StartsWith("contract=", StringComparison.Ordinal))["contract=".Length..];
                return $"contract key {contract}";
            });

            foreach (var view in new[] { "chains", "coverage", "lifecycle" })
            {
                await steps.RunAsync($"AQR contract cview={view}", async () =>
                {
                    contract.Should().NotBeNullOrEmpty("the contract was imported");
                    await GoAsync(page, $"api-quality-review?view=contracts&contract={contract}&cview={view}");
                    await page.Locator("[data-testid=ct-page][aria-busy=false]").WaitForAsync(new() { Timeout = 120000 });
                    await Assertions.Expect(page.GetByTestId($"ct-tab-{view}")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 60000 });
                    (await page.Locator(".ct-tab[aria-selected=true]").CountAsync()).Should().Be(1);
                    return $"ct-tab-{view} selected (the only selected contract view)";
                });
            }

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
