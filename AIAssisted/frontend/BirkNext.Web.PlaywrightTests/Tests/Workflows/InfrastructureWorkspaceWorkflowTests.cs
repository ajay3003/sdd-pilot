using System.IO.Compression;
using System.Text.Json;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14 Infrastructure overhaul (user: «Show QA related information, URLs, other details etc., using BirkNext.Ui») and «Don't show
/// production infrastructure», in a real browser. The journey imports synthetic Terraform (journey-data/infrastructure-workspace/terraform:
/// qa, tt02 and prod; «shop», example.test hosts; zipped at test time into a temporary folder, never into testdata) through the Source
/// Analysis upload, then: «Per environment» opens on QA; nothing from production is on any tab; the stand-in QA Target Environment is
/// «Not configured»; «Use as QA URL…» asks first — Cancel saves nothing, Use saves and the comparison turns «Matches»; an old deep link
/// (tab=identity) opens «Access &amp; network»; no horizontal scroll at 1440 and 390 px; no flicker; screenshots. No environment is contacted:
/// the addresses are example.test and only BirkNext's own API is called.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class InfrastructureWorkspaceWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private const string SettingsKey = "birknext:frontend-analysis-settings";
    private const string Journey = "infrastructure-workspace";

    /// <summary>Everything production in the synthetic Terraform: none of it may reach the page.</summary>
    private static readonly string[] Production = ["app-shop-prod", "shop-prod.example.test", "kv-shop-prod", "sb-shop-prod", "rg-shop-prod", "kv-shop-edge", "prod.tfvars", "infra/prod/", "stshopnonprod"];

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    /// <summary>journey-data/infrastructure-workspace/terraform of the repository (BIRKNEXT_REPOSITORY_ROOT, or found by walking up).</summary>
    private static string TerraformFolder()
    {
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } repo && Directory.Exists(Path.Combine(repo, "journey-data", Journey, "terraform")))
            return Path.Combine(repo, "journey-data", Journey, "terraform");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", Journey, "terraform"))) return Path.Combine(dir.FullName, "journey-data", Journey, "terraform");
        throw new DirectoryNotFoundException($"journey-data/{Journey}/terraform not found (set BIRKNEXT_REPOSITORY_ROOT).");
    }

    /// <summary>The synthetic Terraform as a ZIP, built in memory (the same files build-infrastructure-zip.ps1 zips).</summary>
    private static byte[] Zip()
    {
        var root = TerraformFolder();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                zip.CreateEntryFromFile(file, Path.GetRelativePath(root, file).Replace('\\', '/'));
        return buffer.ToArray();
    }

    private async Task<string> SettingsAsync(IPage page) => await page.EvaluateAsync<string?>($"() => localStorage.getItem('{SettingsKey}')") ?? "";

    [BrowserFact]
    public async Task A_tester_finds_the_QA_addresses_compares_them_and_never_sees_production()
    {
        // One stand-in QA Target Environment without a Frontend URL, seeded once per tab (a reload keeps what the page saved).
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('infra-journey-seeded')) {
              localStorage.setItem('{{SettingsKey}}', JSON.stringify({ activeProfileId: 'infra-qa-standin', profiles: [{ id: 'infra-qa-standin',
                name: 'Shop QA (stand-in)', environmentType: 'QA', targetUrl: '',
                authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
              sessionStorage.setItem('infra-journey-seeded', '1');
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "infra").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        string url = "";
        try
        {
            await steps.RunAsync("Import the synthetic Terraform and open Per environment", async () =>
            {
                var form = _fixture.Context.APIRequest.CreateFormData();
                form.Set("file", new FilePayload { Name = "Terraform-shop-synthetic.zip", MimeType = "application/zip", Buffer = Zip() });
                var upload = await _fixture.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/source-analysis/snapshots", new()
                {
                    Multipart = form,
                    Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" },
                });
                var body = await upload.TextAsync();
                upload.Ok.Should().BeTrue(body);
                using var json = JsonDocument.Parse(body);
                var infrastructure = json.RootElement.GetProperty("evidenceDomains").GetProperty("infrastructure").GetRawText();
                foreach (var value in Production) infrastructure.Should().NotContain(value, "the API never sends production infrastructure");
                var id = json.RootElement.GetProperty("id").GetString();
                url = $"{BrowserTestServers.FrontendUrl}/source-analysis?area=quality-evidence&view=infrastructure&snapshot={id}";
                await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var workspace = page.Locator("[data-testid=infrastructure-workspace]");
                await Assertions.Expect(workspace).ToHaveAttributeAsync("data-tab", "environments", new() { Timeout = 120000 });
                var first = page.Locator("[data-testid=sd-infra-env]").First;
                await Assertions.Expect(first).ToHaveAttributeAsync("data-env", "qa-qa", new() { Timeout = 30000 });
                await Assertions.Expect(first).ToHaveAttributeAsync("open", "");
                await Assertions.Expect(page.Locator("[data-testid=sd-infra-env]").Nth(1)).ToHaveAttributeAsync("data-env", "test-tt02");
                await Assertions.Expect(first).ToContainTextAsync("shop-qa.example.test");
                await Assertions.Expect(first.Locator("[data-testid=sd-infra-env-section][data-section=reachability]")).ToContainTextAsync("office network or VPN");
                var headline = (await page.Locator("[data-testid=sd-infra-headline]").InnerTextAsync()).Trim();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "infra-per-environment-1440.png"), FullPage = true });
                return $"«{headline}»; {(await StableRender.AssertStableAsync(page, "Infrastructure after load"))}";
            });

            await steps.RunAsync("Production is not shown on any tab, and the page says so", async () =>
            {
                await Assertions.Expect(page.Locator("[data-testid=sd-infra-production-note]")).ToContainTextAsync("Production is not shown.");
                await Assertions.Expect(page.Locator("[data-testid=sd-infra-production-hidden]")).ToContainTextAsync("hidden because they may belong to production");
                foreach (var tab in new[] { "environments", "resources", "access", "evidence" })
                {
                    await page.Locator($"[data-testid=sd-infra-tab-{tab}]").ClickAsync();
                    await Assertions.Expect(page.Locator("[data-testid=infrastructure-workspace]")).ToHaveAttributeAsync("data-tab", tab);
                    var html = await page.Locator("[data-testid=infrastructure-workspace]").InnerHTMLAsync();
                    foreach (var value in Production) html.Should().NotContain(value, $"production never reaches the {tab} tab");
                    html.Should().NotContain("SYNTHETIC_SECRET", "secret values are never shown");
                }
                await page.Locator("[data-testid=sd-infra-tab-environments]").ClickAsync();
                return "no production name, host, Key Vault or file on Per environment, Resources, Access & network, Evidence & changes";
            });

            await steps.RunAsync("Use as QA URL… asks first; Cancel saves nothing, Use saves and it matches", async () =>
            {
                var qa = page.Locator("[data-testid=sd-infra-env][data-env=qa-qa]");
                var compare = qa.Locator("[data-testid=sd-infra-compare-row][data-field=frontend]");
                await Assertions.Expect(compare).ToHaveAttributeAsync("data-state", "NotConfigured", new() { Timeout = 30000 });
                var use = qa.Locator("[data-testid=sd-infra-fact][data-state=Declared]", new() { HasText = "shop-qa.example.test" }).Locator("[data-testid=sd-infra-use-url]");
                var before = await SettingsAsync(page);

                await use.ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=ui-confirm]")).ToBeVisibleAsync(new() { Timeout = 10000 });
                await Assertions.Expect(page.Locator("[data-testid=ui-confirm-message]")).ToContainTextAsync("https://shop-qa.example.test");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "infra-use-as-qa-confirm.png") });
                await page.Locator("[data-testid=ui-confirm-cancel]").ClickAsync();
                (await SettingsAsync(page)).Should().Be(before, "Cancel saves nothing");

                await use.ClickAsync();
                await page.Locator("[data-testid=ui-confirm-ok]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=sd-infra-use-message]")).ToContainTextAsync("Saved", new() { Timeout = 10000 });
                await Assertions.Expect(compare).ToHaveAttributeAsync("data-state", "Matches", new() { Timeout = 10000 });
                (await SettingsAsync(page)).Should().Contain("https://shop-qa.example.test");
                return "Not configured → asked → Cancel (unchanged) → Use → Saved → Matches";
            });

            await steps.RunAsync("An old deep link opens the new tab and group", async () =>
            {
                await page.GotoAsync(url + "&tab=identity", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.Locator("[data-testid=infrastructure-workspace]")).ToHaveAttributeAsync("data-tab", "access", new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("[data-testid=sd-infra-access]")).ToHaveAttributeAsync("open", "");
                await Assertions.Expect(page.Locator("[data-testid=sd-infra-access-row]").First).ToContainTextAsync("Azure Service Bus Data Sender");
                await page.Locator("[data-testid=sd-infra-tab-environments]").ClickAsync();
                return "tab=identity → Access & network, assignments open";
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "infra-per-environment-390.png"), FullPage = true });
                await page.Locator("[data-testid=sd-infra-tab-resources]").ClickAsync();
                var narrowResources = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "infra-resources-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                narrowResources.Should().BeTrue("tables scroll inside their own wrapper at 390 px");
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
