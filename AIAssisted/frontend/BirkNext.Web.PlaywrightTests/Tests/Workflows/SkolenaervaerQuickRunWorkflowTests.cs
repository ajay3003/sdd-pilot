using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (user: «Also Integration Testing and Skolenærvær journeys»): Skolenærvær med ett klikk. On a Development Target Environment the
/// default setup is seeded (and shown as seeded content), «Kjør alle tester» stores a dry run of every scenario with a reason for each one that is
/// not ready, a second run is kept beside the first, real sending stays off without Local Tester trust, and «Rydd opp» removes the stored runs.
/// On Production nothing is seeded (the default setup is refused), while a dry run, which sends nothing, still works.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class SkolenaervaerQuickRunWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    [BrowserFact]
    public async Task Development_environment_seeds_the_setup_runs_every_scenario_dry_and_cleans_up()
    {
        var id = "pw-snt-dev-" + Guid.NewGuid().ToString("N")[..6];
        var page = await OpenAsync(id, "PW Skolenærvær DEV", "Development");
        try
        {
            await Assertions.Expect(page.GetByTestId("snt-default-setup")).ToContainTextAsync("Connected Systems → Altinn", new() { Timeout = 60000 }); // 2026-12-11: applied by the seed engine, owners named
            output.WriteLine(await page.GetByTestId("snt-default-setup").InnerTextAsync());
            await Assertions.Expect(page.Locator("[data-testid^=snt-seed]").First).ToBeVisibleAsync(new() { Timeout = 30000 });

            // Kjør alle tester: every scenario, ready or with its reason.
            await page.GetByTestId("snt-run-all").ClickAsync();
            var run = page.GetByTestId("snt-dry-run");
            await Assertions.Expect(run).ToBeVisibleAsync(new() { Timeout = 120000 });
            var ready = int.Parse(await run.GetAttributeAsync("data-ready") ?? "0");
            var blocked = int.Parse(await run.GetAttributeAsync("data-blocked") ?? "0");
            output.WriteLine($"Dry run: {ready} klare, {blocked} mangler — {await run.Locator("strong").First.InnerTextAsync()}");
            (ready + blocked).Should().BeGreaterThan(0);
            var rows = run.GetByTestId("snt-dry-run-scenario");
            (await rows.CountAsync()).Should().Be(ready + blocked);
            foreach (var row in await rows.AllAsync())
            {
                var text = await row.InnerTextAsync();
                output.WriteLine("  " + text.ReplaceLineEndings(" "));
                if (await row.GetAttributeAsync("data-ready") == "false")
                    (await row.Locator(".snt-quickrun-why").CountAsync()).Should().Be(1, $"a scenario that is not ready says why: {text}");
            }
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "snt-dry-run.png"), FullPage = true });

            // A second run is stored beside the first; DEV is trusted for real sending (Local Tester trust covers Local, DEV and QA).
            await page.GetByTestId("snt-run-all").ClickAsync();
            await Assertions.Expect(page.GetByTestId("snt-dry-run-count")).ToContainTextAsync("2 lagrede kjøringer", new() { Timeout = 120000 });
            if (await page.GetByTestId("snt-trust").CountAsync() > 0) output.WriteLine(await page.GetByTestId("snt-trust").InnerTextAsync());
            (await page.GetByTestId("snt-real-calls-aqr").GetAttributeAsync("href")).Should().Contain("m2lb-skolenaervaer-api-ende-til-ende");

            // Rydd opp: the stored runs are removed, also after a reload.
            await page.GetByTestId("snt-cleanup").ClickAsync();
            await Assertions.Expect(page.GetByTestId("snt-quickrun-message")).ToContainTextAsync("Ryddet: 2 tørrkjøringer", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("snt-dry-run")).ToHaveCountAsync(0);
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("snt-quickrun")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("snt-dry-run")).ToHaveCountAsync(0);
        }
        finally { await page.CloseAsync(); }
    }

    [BrowserFact]
    public async Task Production_environment_is_never_seeded_but_a_dry_run_still_sends_nothing()
    {
        var id = "pw-snt-prod-" + Guid.NewGuid().ToString("N")[..6];
        var page = await OpenAsync(id, "PW Skolenærvær PROD", "Production");
        try
        {
            await Assertions.Expect(page.GetByTestId("snt-default-setup")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-testid^=snt-seed]")).ToHaveCountAsync(0);
            // Real sending is never trusted in Production.
            if (await page.GetByTestId("snt-trust").CountAsync() > 0)
                await Assertions.Expect(page.GetByTestId("snt-trust")).ToHaveAttributeAsync("data-trusted", "false");
            await page.GetByTestId("snt-run-all").ClickAsync();
            await Assertions.Expect(page.GetByTestId("snt-dry-run")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("snt-period-lock")).ToHaveCountAsync(0, new() { Timeout = 5000 });
            await page.GetByTestId("snt-cleanup").ClickAsync();
            await Assertions.Expect(page.GetByTestId("snt-quickrun-message")).ToContainTextAsync("Ryddet: 1 tørrkjøringer", new() { Timeout = 60000 });
        }
        finally { await page.CloseAsync(); }
    }

    private async Task<IPage> OpenAsync(string id, string name, string type)
    {
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-snt-{{id}}')) {
              sessionStorage.setItem('pw-snt-{{id}}', '1');
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{id}}', profiles: [{ id: '{{id}}',
                name: '{{name}}', environmentType: '{{type}}', targetUrl: 'https://skole.invalid/',
                authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        // 2026-12-11: Skolenærvær Testing is Integration Quality Review → Skolenærvær (the old address redirects).
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/integration-quality-review?view=skolenaervaer", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("snt-target")).ToHaveTextAsync(name, new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("snt-quickrun")).ToBeVisibleAsync(new() { Timeout = 60000 });
        return page;
    }
}
