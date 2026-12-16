using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14: Gateway Review end to end in the browser, against a stand-in gateway on localhost (never QA, TT02, Azure or ADO):
/// <list type="number">
/// <item>A synthetic shop with a YARP proxy is imported (journey-data/gateway-review; the files are built in the test, nothing is written to testdata).
/// The Target Environment is a Local stand-in with an environment API key.</item>
/// <item>Verktøy holds Gateway Review; the title names the gateway («Shop Proxy (YARP)»).</item>
/// <item>Routes: Local and Qa only — the production-only route is never shown; findings and file:line evidence.</item>
/// <item>Checks: run against the stand-in — 401 anonymous, 200 signed in, 502 for the route whose backend is down, 404 unknown, the correlation id
/// echoed; only safe GET calls reach the stand-in.</item>
/// <item>Testplans: «Record in testplans» writes the run on «Proxy røyktest».</item>
/// <item>No horizontal scroll at 1440 and 390 px; the page is stable (no flicker); screenshots of every step.</item>
/// </list>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class GatewayReviewWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string EnvironmentId = "pw-gateway-standin";
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly GatewayStandIn _gateway = new();

    public async ValueTask InitializeAsync()
    {
        _gateway.Start();
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        await _gateway.DisposeAsync();
    }

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" }, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text is { Length: > 0 } ? text : "{}") ?? new JsonObject();
    }

    [BrowserFact]
    public async Task Routes_checks_against_the_stand_in_and_record_in_Proxy_roeyktest()
    {
        // The Local stand-in environment: its API gateway is the stand-in; the API key is the environment's own credential (ApiKey = 3).
        await _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{EnvironmentId}}', profiles: [{ id: '{{EnvironmentId}}',
              name: 'Gateway stand-in', environmentType: 'Local', targetUrl: '{{_gateway.Url}}/', restBaseUrl: '{{_gateway.Url}}/', expectedApiGateway: '{{_gateway.Url}}',
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        await ApiAsync("PUT", "/api/contract-testing/credentials", new { environmentId = EnvironmentId, kind = 3, headerName = "X-Api-Key", secret = GatewayStandIn.Key });

        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "gw").Attach();
        var project = SyntheticProjects.NewName("PwGw");
        try
        {
            await steps.RunAsync("Import the shop with its YARP proxy", async () =>
            {
                await SyntheticProjects.ImportAndUseAsync(page, project, AutomatedTestplanToolWorkflowTests.Zip(GatewayJourneyData.Files(project)));
                return project;
            });

            await steps.RunAsync("Verktøy has Gateway Review and the title names the gateway", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
                var link = page.Locator("nav a[href$='gateway-review']").First;
                await Assertions.Expect(link).ToBeVisibleAsync(new() { Timeout = 120000 });
                await link.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/gateway-review$"), new() { Timeout = 60000 });
                // 2026-12-15 (ui-rules.md rule 5): a generic title; the detected gateway is an evidence badge.
                await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Gateway Review", new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("gw-evidence")).ToContainTextAsync("YARP", new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("gw-readiness-card")).ToBeVisibleAsync();
                return await page.Locator("h1").InnerTextAsync();
            });

            await steps.RunAsync("Routes: Local and QA, production never shown, findings with their source", async () =>
            {
                await Assertions.Expect(page.GetByTestId("gw-route").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var routes = await page.GetByTestId("gw-route").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-route'))");
                routes.Should().BeEquivalentTo(["orders", "people", "health"]);
                (await page.ContentAsync()).Should().NotContain(GatewayJourneyData.ProductionOnlyRoute, "production is never shown");
                await Assertions.Expect(page.GetByTestId("gw-hidden-envs")).ToContainTextAsync("1 environment not shown");
                // 2026-12-15 (ReviewPage redesign): a route is a card; its source is folded under «Where this comes from».
                await page.Locator("[data-testid=gw-route][data-route=orders] [data-testid=gw-route-source] summary").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=gw-route][data-route=orders] .ui-source-ref").First).ToContainTextAsync("appsettings");
                // The «Environment filter» is the kit EnvironmentPicker (a menu; QA upper case).
                await page.GetByTestId("gw-env-trigger").ClickAsync();
                await page.GetByTestId("gw-env-option").Filter(new() { HasText = "QA" }).ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=gw-finding][data-finding^=http-destination]").First).ToBeVisibleAsync(new() { Timeout = 30000 });
                return $"routes {string.Join(", ", routes)}; QA shows the http destination finding";
            });

            await steps.RunAsync("Stable on open (no flicker)", async () => (await StableRender.AssertStableAsync(page, "Gateway Review routes")).ToString());

            await steps.RunAsync("Checks against the stand-in: setup above Run, results below, safe GET only", async () =>
            {
                await page.GetByTestId("gw-extras").GetByText("Checks").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("gateway-review\\?view=checks"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("gw-base-url")).ToContainTextAsync(_gateway.Url);
                var run = page.GetByTestId("gw-run");
                await Assertions.Expect(run).ToBeEnabledAsync(new() { Timeout = 60000 });
                await run.ClickAsync();
                await Assertions.Expect(page.GetByTestId("gw-result").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                async Task Outcome(string kind, string route, string outcome) =>
                    await Assertions.Expect(page.Locator($"[data-testid=gw-result][data-kind={kind}]", new() { HasText = route }).First).ToHaveAttributeAsync("data-outcome", outcome);
                await Outcome("Anonymous", "orders", "Passed");
                await Outcome("SignedIn", "orders", "Passed");
                await Outcome("SignedIn", "people", "Failed");
                await Outcome("Robustness", "people", "Passed");
                await Outcome("Anonymous", "health", "Passed");
                await Assertions.Expect(page.Locator("[data-testid=gw-result][data-kind=UnknownPath]")).ToHaveAttributeAsync("data-outcome", "Passed");
                await Assertions.Expect(page.Locator("[data-testid=gw-result][data-kind=Correlation]").First).ToHaveAttributeAsync("data-outcome", "Passed");
                // The anonymous check of the signed-in route «orders» (checks run in route order: health, orders, people — the first
                // anonymous result is the anonymous route «health», which answers 200 on purpose).
                await page.Locator("[data-testid=gw-result][data-kind=Anonymous]", new() { HasText = "orders" }).First.GetByTestId("gw-result-calls").ClickAsync();
                await Assertions.Expect(page.GetByTestId("gw-call")).ToContainTextAsync("/api/orders");
                await Assertions.Expect(page.GetByTestId("gw-call")).ToContainTextAsync("401");
                _gateway.Unsafe.Should().Be(0, "Gateway Review sends only GET, HEAD and OPTIONS");
                return $"{_gateway.Calls} calls to the stand-in; {await page.GetByTestId("gw-count-failed").InnerTextAsync()}";
            });

            await steps.RunAsync("Record in Proxy røyktest", async () =>
            {
                var testplansTab = page.GetByTestId("gw-extra-testplans");
                await testplansTab.ClickAsync();
                await Assertions.Expect(testplansTab).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("gw-page")).ToHaveAttributeAsync("data-view", "testplans", new() { Timeout = 60000 });
                var plan = page.Locator("[data-testid=gwt-plan]", new() { HasText = "Proxy røyktest" });
                await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(plan.Locator("[data-testid=gwt-case]", new() { HasText = "GW-01" })).ToHaveAttributeAsync("data-now", "Passed", new() { Timeout = 60000 });
                await page.GetByTestId("gwt-record").ClickAsync();
                await Assertions.Expect(page.GetByTestId("gwt-notice")).ToContainTextAsync("Recorded", new() { Timeout = 60000 });
                await Assertions.Expect(plan.Locator("[data-testid=gwt-case]", new() { HasText = "GW-01" }).GetByTestId("gwt-case-recorded")).ToHaveTextAsync("Passed");
                await Assertions.Expect(plan.Locator("[data-testid=gwt-case]", new() { HasText = "GW-03" }).GetByTestId("gwt-case-recorded")).ToHaveTextAsync("Failed");
                return await page.GetByTestId("gwt-notice").InnerTextAsync();
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var results = new List<string>();
                foreach (var view in new[] { "", "?view=checks", "?view=testplans" })
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/gateway-review{view}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("gw-page")).ToHaveAttributeAsync("aria-busy", "false", new() { Timeout = 120000 });
                    var wide = await steps.NoHorizontalScrollAsync();
                    await page.SetViewportSizeAsync(390, 844);
                    await page.WaitForTimeoutAsync(300);
                    var narrow = await steps.NoHorizontalScrollAsync();
                    await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, $"gw-390{view.Replace("?view=", "-")}.png"), FullPage = true });
                    await page.SetViewportSizeAsync(1440, 900);
                    wide.Should().BeTrue($"no horizontal scroll at 1440 px ({view})");
                    narrow.Should().BeTrue($"no horizontal scroll at 390 px ({view})");
                    results.Add(view.Length == 0 ? "routes" : view[6..]);
                }
                return "no horizontal scroll: " + string.Join(", ", results);
            });

            steps.AssertAllPassed();
        }
        finally
        {
            try { await ApiAsync("DELETE", $"/api/contract-testing/credentials/{EnvironmentId}"); } catch (Exception e) { output.WriteLine("cleanup: " + e.Message); }
            await page.CloseAsync();
        }
    }
}
