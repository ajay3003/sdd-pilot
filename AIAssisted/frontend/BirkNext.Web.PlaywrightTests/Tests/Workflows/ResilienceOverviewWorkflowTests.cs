using System.IO.Compression;
using System.Text.Json;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14 Resilience overview (Verktøy → Resilience: «what happens when service X is slow or down?»), in a real browser. The journey
/// imports a synthetic multi-service source (journey-data/resilience-overview/source: OrderService → PaymentService → BankService and
/// StockService → BankService, with a custom pipeline, the standard handler, Polly v7, a client without resilience and a production
/// appsettings; example.test hosts; zipped in memory, never into testdata) through the Source Analysis upload, then: the table per service
/// with QA values first, the paths with their worst-case wait or «can't compute», the findings (stacked retries, timeout order, no timeout,
/// retried POST), the Gateway layer read from Gateway Review (2026-12-14: the Proxy's routes, so whole paths are computed), Messaging read from Messaging Review, production never on the page, no horizontal scroll at 1440 and
/// 390 px, no flicker, screenshots. No environment is contacted: only BirkNext's own API is called.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ResilienceOverviewWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private const string Journey = "resilience-overview";

    /// <summary>Everything production in the synthetic source: none of it may reach the page.</summary>
    private static readonly string[] Production = ["payment.prod.example.test", "appsettings.Production.json", "Production"];

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    /// <summary>journey-data/resilience-overview/source of the repository (BIRKNEXT_REPOSITORY_ROOT, or found by walking up).</summary>
    private static string SourceFolder()
    {
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } repo && Directory.Exists(Path.Combine(repo, "journey-data", Journey, "source")))
            return Path.Combine(repo, "journey-data", Journey, "source");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", Journey, "source"))) return Path.Combine(dir.FullName, "journey-data", Journey, "source");
        throw new DirectoryNotFoundException($"journey-data/{Journey}/source not found (set BIRKNEXT_REPOSITORY_ROOT).");
    }

    /// <summary>The synthetic source as a ZIP, built in memory (the same files build-resilience-zip.ps1 zips).</summary>
    private static byte[] Zip()
    {
        var root = SourceFolder();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                zip.CreateEntryFromFile(file, Path.GetRelativePath(root, file).Replace('\\', '/'));
        return buffer.ToArray();
    }

    [BrowserFact]
    public async Task A_tester_sees_what_happens_when_a_service_is_slow_or_down_and_never_sees_production()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "resilience").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            await steps.RunAsync("Import the synthetic shop source and open Resilience", async () =>
            {
                var form = _fixture.Context.APIRequest.CreateFormData();
                form.Set("file", new FilePayload { Name = "Shop-resilience-synthetic.zip", MimeType = "application/zip", Buffer = Zip() });
                var upload = await _fixture.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/source-analysis/snapshots", new()
                {
                    Multipart = form,
                    Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" },
                });
                var body = await upload.TextAsync();
                upload.Ok.Should().BeTrue(body);
                using var json = JsonDocument.Parse(body);
                var id = json.RootElement.GetProperty("id").GetString();

                var review = await _fixture.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/resilience-review?snapshotId={id}",
                    new() { Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" } });
                var reviewBody = await review.TextAsync();
                review.Ok.Should().BeTrue(reviewBody);
                foreach (var value in Production) reviewBody.Should().NotContain(value, "the API never sends production");

                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/resilience-review?snapshot={id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.Locator("[data-testid=rs-page]")).ToHaveAttributeAsync("data-state", "ready", new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("select[data-testid=rs-environment]")).ToHaveValueAsync("QA");
                var headline = (await page.Locator("[data-testid=rs-headline]").InnerTextAsync()).Trim();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "resilience-services-1440.png"), FullPage = true });
                return $"«{headline}»; {(await StableRender.AssertStableAsync(page, "Resilience after load"))}";
            });

            await steps.RunAsync("The table shows each call with QA values and a plain sentence", async () =>
            {
                var payment = page.Locator("[data-testid=rs-service][data-service=OrderService] [data-testid=rs-dependency][data-dependency=PaymentService]");
                await Assertions.Expect(payment.Locator("[data-testid=rs-retries]")).ToContainTextAsync("3");
                await Assertions.Expect(payment.Locator("[data-testid=rs-timeout]")).ToContainTextAsync("8 s");
                await Assertions.Expect(payment.Locator("[data-testid=rs-sentence]")).ToContainTextAsync("PaymentService");
                var stock = page.Locator("[data-testid=rs-service][data-service=OrderService] [data-testid=rs-dependency][data-dependency=StockService]");
                await Assertions.Expect(stock.Locator("[data-testid=rs-timeout]")).ToContainTextAsync("not configured here");
                var bank = page.Locator("[data-testid=rs-service][data-service=PaymentService] [data-testid=rs-dependency][data-dependency=BankService]");
                await Assertions.Expect(bank.Locator("[data-testid=rs-breaker]")).ToContainTextAsync("standard handler, defaults not shown");
                // 2026-12-14: the gateway layer comes from Gateway Review (the Proxy's two routes); its link works while Gateway Review is visible.
                await Assertions.Expect(page.Locator("[data-testid=rs-layer][data-layer=Gateway]")).ToHaveAttributeAsync("data-state", "Reviewed");
                await Assertions.Expect(page.Locator("[data-testid=rs-layer][data-layer=Gateway] [data-testid=rs-layer-link]")).Not.ToHaveAttributeAsync("data-available", "false");
                // Messaging comes from Messaging Review: this shop has no messaging, so the layer is read and says so; its link works.
                await Assertions.Expect(page.Locator("[data-testid=rs-layer][data-layer=Messaging]")).ToContainTextAsync("No messaging framework was found");
                await Assertions.Expect(page.Locator("[data-testid=rs-layer][data-layer=Messaging] [data-testid=rs-layer-link]")).Not.ToHaveAttributeAsync("data-available", "false");
                await Assertions.Expect(page.Locator("[data-testid=rs-readiness-pill]")).ToContainTextAsync("limits");
                return "OrderService → PaymentService 3 retries, 8 s per try (QA); StockService not configured; BankService standard defaults not shown";
            });

            await steps.RunAsync("Production is not shown, and the page says so", async () =>
            {
                await Assertions.Expect(page.Locator("[data-testid=rs-production-note]")).ToBeVisibleAsync();
                await Assertions.Expect(page.Locator("[data-testid=rs-production-hidden]")).ToContainTextAsync("left out");
                (await page.Locator("select[data-testid=rs-environment] option").AllInnerTextsAsync()).Should().NotContain(o => o.Contains("Prod"));
                foreach (var view in new[] { "services", "paths", "findings" })
                {
                    await page.Locator($"[data-testid=rs-tab-{view}]").ClickAsync();
                    var html = await page.Locator("[data-testid=rs-page]").InnerHTMLAsync();
                    html.Should().NotContain("payment.prod.example.test").And.NotContain("appsettings.Production.json");
                }
                await page.Locator("[data-testid=rs-tab-services]").ClickAsync();
                return "no production host, file or environment on any view";
            });

            await steps.RunAsync("The paths show the worst-case wait, or what is unknown", async () =>
            {
                await page.Locator("[data-testid=rs-tab-paths]").ClickAsync();
                var chains = page.Locator("[data-testid=rs-chain]");
                await Assertions.Expect(chains.First).ToBeVisibleAsync(new() { Timeout = 10000 });
                // 2026-12-14: with Gateway Review the paths start at the Proxy's routes and the whole wait is computed: the orders route's 30 s
                // timeout bounds every path through OrderService; the stock route has none, so YARP's 100 s activity default bounds it.
                await Assertions.Expect(page.Locator("[data-testid=rs-paths-assumed]")).ToHaveCountAsync(0);
                await Assertions.Expect(page.Locator("[data-testid=rs-chain][data-computed=true]", new() { HasText = "OrderService" }).First)
                    .ToContainTextAsync("Worst case the user waits");
                await Assertions.Expect(page.Locator("[data-testid=rs-chain][data-computed=true]", new() { HasText = "StockService" }).First)
                    .ToContainTextAsync("Worst case the user waits");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "resilience-paths-1440.png"), FullPage = true });
                return $"{await chains.CountAsync()} paths; {(await StableRender.AssertStableAsync(page, "Resilience paths"))}";
            });

            await steps.RunAsync("The findings name stacked retries, timeout order, no timeout and the retried POST", async () =>
            {
                await page.Locator("[data-testid=rs-tab-findings]").ClickAsync();
                var kinds = await page.Locator("[data-testid=rs-finding]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.kind)");
                kinds.Should().Contain(["RetryAmplification", "TimeoutOrder", "NoTimeout", "RetryOnPost"]);
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "resilience-findings-1440.png"), FullPage = true });
                return string.Join(", ", kinds.Distinct());
            });

            await steps.RunAsync("Switching to Default rebuilds the table from the base configuration", async () =>
            {
                await page.Locator("[data-testid=rs-tab-services]").ClickAsync();
                await page.Locator("select[data-testid=rs-environment]").SelectOptionAsync("Default");
                var payment = page.Locator("[data-testid=rs-service][data-service=OrderService] [data-testid=rs-dependency][data-dependency=PaymentService]");
                await Assertions.Expect(payment.Locator("[data-testid=rs-retries]")).ToContainTextAsync("2");
                await page.Locator("select[data-testid=rs-environment]").SelectOptionAsync("QA");
                return $"Default: 2 retries; back to QA; {(await StableRender.AssertStableAsync(page, "Resilience after switching environment"))}";
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "resilience-services-390.png"), FullPage = true });
                await page.Locator("[data-testid=rs-tab-paths]").ClickAsync();
                var narrowPaths = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "resilience-paths-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("the table stacks at 390 px");
                narrowPaths.Should().BeTrue("the paths wrap at 390 px");
                return "1440 and 390 px fit";
            });

            pageErrors.Should().BeEmpty();
        }
        finally
        {
            await page.CloseAsync();
        }
    }
}
