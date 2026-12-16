using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14: Infrastructure Review end to end in the browser. Nothing is contacted: every host is example.test and only BirkNext's own API is
/// called.
/// <list type="number">
/// <item>A synthetic shop with Terraform for qa, tt02 and prod is imported (journey-data/infrastructure-workspace/terraform with the overlay in
/// journey-data/infrastructure-review/terraform; zipped in memory, nothing is written to testdata). This browser has a QA Target Environment
/// whose REST address differs from the Terraform, and a Production one that must never be sent or shown.</item>
/// <item>Verktøy holds Infrastructure Review right after Pipeline Review; the page (kit ReviewPage, 2026-12-15) shows the two test environments only
/// in its result line and diagram, readiness never greener than the findings, the link to Source Analysis › Infrastructure.</item>
/// <item>Findings: the API address «Differs» (Medium card), the plain secret is named by its key only — its value is nowhere; Checks › Stated facts
/// holds the matching frontend address; no production name, host or file.</item>
/// <item>Testplan: «Infrastruktur røyktest i QA» is seeded with five cases.</item>
/// <item>The Feature Visibility switch off (the flags the app reads, switched in this browser only) removes the menu entry and the page says so.</item>
/// <item>Stable on open; no horizontal scroll at 1440 and 390 px; screenshots of every step.</item>
/// </list>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class InfrastructureReviewWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string SettingsKey = "birknext:frontend-analysis-settings";
    private const string SecretValue = "SYNTHETIC_TFVARS_SECRET_never_shown";
    private BirkNextWebApplicationFixture _fixture = null!;

    /// <summary>Everything production in the synthetic Terraform and the Production Target Environment: none of it may reach the page.</summary>
    private static readonly string[] Production = ["app-shop-prod", "app-shop-api-prod", "shop-prod.example.test", "kv-shop-prod", "sb-shop-prod", "rg-shop-prod", "kv-shop-edge",
        "prod.tfvars", "infra/prod/", "stshopnonprod", "Shop PROD", "P3v3"];

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    /// <summary>journey-data/&lt;journey&gt;/terraform of the repository (BIRKNEXT_REPOSITORY_ROOT, or found by walking up).</summary>
    private static string TerraformFolder(string journey)
    {
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } repo && Directory.Exists(Path.Combine(repo, "journey-data", journey, "terraform")))
            return Path.Combine(repo, "journey-data", journey, "terraform");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", journey, "terraform"))) return Path.Combine(dir.FullName, "journey-data", journey, "terraform");
        throw new DirectoryNotFoundException($"journey-data/{journey}/terraform not found (set BIRKNEXT_REPOSITORY_ROOT).");
    }

    /// <summary>The shop (GatewayJourneyData) with the workspace Terraform and this journey's overlay (a file of the same path replaces it).</summary>
    private static Dictionary<string, string> Files(string project)
    {
        var files = GatewayJourneyData.Files(project);
        foreach (var journey in new[] { "infrastructure-workspace", "infrastructure-review" })
        {
            var root = TerraformFolder(journey);
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                files[$"{project}/{Path.GetRelativePath(root, file).Replace('\\', '/')}"] = File.ReadAllText(file);
        }
        return files;
    }

    private static async Task ExpectNoProductionAsync(IPage page, string where)
    {
        var html = await page.Locator("[data-testid=ir-page]").InnerHTMLAsync();
        foreach (var value in Production) html.Should().NotContain(value, $"production is never shown ({where})");
        html.Should().NotContain(SecretValue, $"a secret's value is never shown ({where})").And.NotContain("SYNTHETIC_SECRET", where);
    }

    [BrowserFact]
    public async Task Terraform_for_QA_and_TT02_is_checked_against_the_Target_Environments_and_never_shows_production()
    {
        // The QA Target Environment (frontend matches the Terraform, the REST address differs) and a Production one that is never sent.
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('ir-journey-seeded')) {
              localStorage.setItem('{{SettingsKey}}', JSON.stringify({ activeProfileId: 'ir-shop-qa', profiles: [
                { id: 'ir-shop-qa', name: 'Shop QA (stand-in)', environmentType: 'QA', targetUrl: 'https://shop-qa.example.test/', restBaseUrl: 'https://wrong-api.example.test/',
                  authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] },
                { id: 'ir-shop-prod', name: 'Shop PROD', environmentType: 'Production', targetUrl: 'https://shop-prod.example.test/',
                  authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
              sessionStorage.setItem('ir-journey-seeded', '1');
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "ir").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var reviews = new List<string>();
        page.Request += (_, request) => { if (request.Method == "POST" && request.Url.EndsWith("/api/infrastructure-review", StringComparison.Ordinal)) reviews.Add(request.PostData ?? ""); };
        var project = SyntheticProjects.NewName("PwInfra");
        try
        {
            await steps.RunAsync("Import the shop with its Terraform", async () =>
            {
                await SyntheticProjects.ImportAndUseAsync(page, project, AutomatedTestplanToolWorkflowTests.Zip(Files(project)));
                return project;
            });

            await steps.RunAsync("Verktøy has Infrastructure Review right after Pipeline Review", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
                var link = page.Locator("nav a[href$='infrastructure-review']").First;
                await Assertions.Expect(link).ToBeVisibleAsync(new() { Timeout = 120000 });
                var hrefs = await page.Locator("nav a[href$='-review']").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('href'))");
                var order = hrefs.Select(h => h!.TrimStart('/')).Distinct().ToList();
                order.IndexOf("infrastructure-review").Should().Be(order.IndexOf("pipeline-review") + 1, "Infrastructure Review follows Pipeline Review in Verktøy");
                await link.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/infrastructure-review$"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ir-page")).ToHaveAttributeAsync("aria-busy", "false", new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("ir-readiness-card")).ToBeVisibleAsync();
                return string.Join(" → ", order);
            });

            await steps.RunAsync("Overview: two test environments only, readiness never greener than the findings, link to Source Analysis", async () =>
            {
                var headline = page.GetByTestId("ir-result-identity");
                await Assertions.Expect(headline).ToContainTextAsync("2 environments", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("ir-readiness-card")).Not.ToHaveAttributeAsync("data-state", "Ready");
                await Assertions.Expect(page.GetByTestId("ir-summary")).Not.ToHaveAttributeAsync("data-state", "Ready");
                await Assertions.Expect(page.GetByTestId("ir-what-reviewed")).ToBeVisibleAsync();
                var diagramNode = page.GetByTestId("ir-diagram").GetByTestId("ir-diagram-node").First;
                await Assertions.Expect(diagramNode).ToBeAttachedAsync();
                await Assertions.Expect(diagramNode).ToHaveAttributeAsync("data-folded", new Regex("[1-9]"));
                await Assertions.Expect(page.GetByTestId("ir-source-link")).ToHaveAttributeAsync("href", "/source-analysis?area=quality-evidence&view=infrastructure");
                await Assertions.Expect(page.GetByTestId("ir-hidden-envs")).ToHaveAttributeAsync("title", new Regex("never shown"));
                await ExpectNoProductionAsync(page, "Overview");
                reviews.Should().NotBeEmpty();
                reviews.Should().OnlyContain(body => !body.Contains("Shop PROD") && !body.Contains("shop-prod"), "a Production Target Environment never leaves the browser");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ir-overview-1440.png"), FullPage = true });
                return $"«{(await headline.InnerTextAsync()).Trim()}»; readiness {await page.GetByTestId("ir-readiness-card").GetAttributeAsync("data-state")}";
            });

            await steps.RunAsync("Stable on open (no flicker)", async () => (await StableRender.AssertStableAsync(page, "Infrastructure Review overview")).ToString());

            await steps.RunAsync("Findings: the API address differs, the secret is named by its key only", async () =>
            {
                var api = page.Locator("[data-testid=ir-finding][data-finding$=':ir-shop-qa:api']");
                await Assertions.Expect(api).ToHaveAttributeAsync("data-severity", "Medium", new() { Timeout = 60000 });
                await Assertions.Expect(api.GetByTestId("ir-finding-environment")).ToHaveTextAsync("QA");
                await Assertions.Expect(page.Locator("[data-testid=ir-fact][data-id$=':ir-shop-qa:frontend']")).ToHaveAttributeAsync("data-state", "Matches");
                var secret = page.Locator("[data-testid=ir-finding][data-area='Plain-value secrets']", new() { HasText = "db_admin_password" }).First;
                await Assertions.Expect(secret).ToBeVisibleAsync();
                await Assertions.Expect(secret.Locator("[data-ui-source-ref]").First).ToHaveAttributeAsync("data-source-ref", new Regex("qa\\.tfvars:3$"));
                await Assertions.Expect(page.Locator("[data-testid=ir-finding][data-area='HTTPS and TLS']").First).ToBeVisibleAsync();
                await ExpectNoProductionAsync(page, "Checks");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ir-checks-1440.png"), FullPage = true });
                return $"{await page.GetByTestId("ir-finding").CountAsync()} finding cards; API Differs; db_admin_password without its value";
            });

            await steps.RunAsync("Environments: the two test environments, QA matched with the Target Environment", async () =>
            {
                await page.GetByTestId("ir-extra-environments").ClickAsync();
                var envs = page.GetByTestId("ir-env");
                await Assertions.Expect(envs).ToHaveCountAsync(2, new() { Timeout = 60000 });
                (await envs.EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-env'))")).Should().Equal("QA", "TT02");
                await Assertions.Expect(page.Locator("[data-testid=ir-env][data-env=QA] [data-testid=ir-env-targets]")).ToContainTextAsync("Shop QA (stand-in)");
                await ExpectNoProductionAsync(page, "Environments");
                return "QA (Shop QA (stand-in)), TT02";
            });

            await steps.RunAsync("Testplan: «Infrastruktur røyktest i QA» is seeded", async () =>
            {
                await page.GetByTestId("ir-extra-testplan").ClickAsync();
                var plan = page.Locator("[data-testid=ir-plan]", new() { HasText = "Infrastruktur røyktest i QA" });
                await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(plan.GetByTestId("ir-plan-case")).ToHaveCountAsync(5);
                await Assertions.Expect(plan).ToContainTextAsync("Fra BirkNext");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ir-testplan-1440.png"), FullPage = true });
                return $"5 cases, «{(await plan.GetByTestId("ir-plan-case").First.Locator(".ui-check-row-label").TextContentAsync())?.Trim()}» first (folded under «Cases»)";
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var results = new List<string>();
                foreach (var view in new[] { "", "?view=environments", "?view=checks", "?view=testplan" })
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/infrastructure-review{view}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("ir-page")).ToHaveAttributeAsync("aria-busy", "false", new() { Timeout = 120000 });
                    var wide = await steps.NoHorizontalScrollAsync();
                    await page.SetViewportSizeAsync(390, 844);
                    await page.WaitForTimeoutAsync(300);
                    var narrow = await steps.NoHorizontalScrollAsync();
                    await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, $"ir-390{(view.Length == 0 ? "-overview" : view.Replace("?view=", "-"))}.png"), FullPage = true });
                    await page.SetViewportSizeAsync(1440, 900);
                    wide.Should().BeTrue($"no horizontal scroll at 1440 px ({view})");
                    narrow.Should().BeTrue($"no horizontal scroll at 390 px ({view})");
                    results.Add(view.Length == 0 ? "overview" : view[6..]);
                }
                return "no horizontal scroll: " + string.Join(", ", results);
            });

            await steps.RunAsync("The Feature Visibility switch off hides the menu entry and the page says so", async () =>
            {
                // The flags the app reads, switched off in this browser only: the shared test server's settings are never changed.
                await page.RouteAsync("**/api/admin/feature-visibility", async route =>
                {
                    var response = await route.FetchAsync();
                    var json = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!.AsObject();
                    json["infrastructureReview"] = false;
                    await route.FulfillAsync(new() { Response = response, Body = json.ToJsonString(), ContentType = "application/json" });
                });
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.Locator("nav a[href$='pipeline-review']").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("nav a[href$='infrastructure-review']")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/infrastructure-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("ir-hidden")).ToContainTextAsync("Feature Visibility", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("ir-extras")).ToHaveCountAsync(0);
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ir-hidden.png"), FullPage = true });
                await page.UnrouteAsync("**/api/admin/feature-visibility");
                return "no menu entry; the page names Feature Visibility";
            });

            pageErrors.Should().BeEmpty();
            steps.AssertAllPassed();
        }
        finally
        {
            await page.CloseAsync();
        }
    }
}
