using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (user: «Also Integration Testing and Skolenærvær journeys»): the integration catalog of a Target Environment. On the M2LB DEV
/// environment the setup template is offered with a review of exactly what it adds (nothing overwritten) → applied, its records are seeded
/// content → a deleted seeded integration is missing and «Restore missing» brings it back → a platform an integration uses is not deleted (the
/// reason is shown). The template is never offered for Production. Nothing is called: the catalog is configuration only.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class IntegrationCatalogSeedWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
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
    public async Task M2lb_dev_template_is_reviewed_applied_restored_and_a_used_platform_is_kept()
    {
        Directory.CreateDirectory(Shots);
        var id = "pw-ip-" + Guid.NewGuid().ToString("N")[..6];
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('{{id}}')) {
              sessionStorage.setItem('{{id}}', '1');
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{id}}', profiles: [
                { id: '{{id}}', name: 'PW M2LB DEV', environmentType: 'Development', targetUrl: 'https://m2lbdev.bufetat.no/',
                  authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] },
                { id: '{{id}}-prod', name: 'PW M2LB PROD', environmentType: 'Production', targetUrl: 'https://m2lbdev.bufetat.no/',
                  authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 1000);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 1. The template, reviewed before anything is added.
            await TargetEnvironmentSettingsPage.OpenAsync(page, "tab=integrations");
            var template = page.GetByTestId("ip-template");
            await Assertions.Expect(template).ToBeVisibleAsync(new() { Timeout = 120000 });
            output.WriteLine("Template: " + await page.GetByTestId("ip-template-name").InnerTextAsync());
            await page.GetByTestId("ip-template-review").ClickAsync();
            var items = page.GetByTestId("ip-template-item");
            await Assertions.Expect(items.First).ToBeVisibleAsync(new() { Timeout = 30000 });
            (await items.CountAsync()).Should().BeGreaterThan(0);
            await Assertions.Expect(page.GetByTestId("ip-template-overwritten")).ToContainTextAsync("0 existing values overwritten");

            // 2. Applied: the records are there and marked as seeded content.
            await page.GetByTestId("ip-template-apply").ClickAsync();
            await Assertions.Expect(page.GetByTestId("ip-template-applied")).ToBeVisibleAsync(new() { Timeout = 60000 });
            var rows = page.GetByTestId("ip-row");
            await Assertions.Expect(rows.First).ToBeVisibleAsync(new() { Timeout = 60000 });
            var count = await rows.CountAsync();
            output.WriteLine($"Integrations after applying: {count}");
            var seedSet = page.GetByTestId("ip-seed-set");
            await Assertions.Expect(seedSet).ToHaveAttributeAsync("data-missing", "0", new() { Timeout = 60000 });
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "ip-applied.png"), FullPage = true });

            // 3. A seeded integration of THIS template deleted → missing → «Restore missing» brings it back (add-missing only). The catalog
            // also holds records seeded by other sources (Skolenærvær's «Altinn report intake», seeded when the environment is ensured), which
            // count in their own seed set, so the row is one of the template's BIRK CDC integrations (ids dev:eventhub:birk-cdc:dbo.<table>).
            var templateRow = page.Locator("[data-testid=ip-row][data-integration-id*=\":eventhub:birk-cdc:\"]").First;
            await Assertions.Expect(templateRow).ToBeVisibleAsync(new() { Timeout = 30000 });
            output.WriteLine($"Deleting template record {await templateRow.GetAttributeAsync("data-integration-id")}");
            await templateRow.GetByTestId("ip-row-view").ClickAsync(); // «Delete» is in the row's details
            await page.GetByTestId("ip-row-detail").GetByTestId("ip-row-delete").ClickAsync();
            await page.GetByTestId("ip-row-delete-confirm").ClickAsync();
            await Assertions.Expect(rows).ToHaveCountAsync(count - 1, new() { Timeout = 30000 });
            await Assertions.Expect(seedSet).ToHaveAttributeAsync("data-missing", "1", new() { Timeout = 60000 });
            await page.GetByTestId("ip-seed-restore").ClickAsync();
            await Assertions.Expect(rows).ToHaveCountAsync(count, new() { Timeout = 60000 });
            await Assertions.Expect(seedSet).ToHaveAttributeAsync("data-missing", "0", new() { Timeout = 60000 });

            // 4. A platform that integrations use is not deleted; the reason is shown.
            if (await page.GetByTestId("ip-advanced-body").CountAsync() == 0) await page.GetByTestId("ip-advanced-toggle").ClickAsync();
            var platform = page.GetByTestId("ip-platform").First;
            if (await platform.CountAsync() > 0)
            {
                await platform.GetByTestId("ip-platform-delete").ClickAsync(); await page.GetByTestId("ui-confirm-ok").ClickAsync(); // «Delete platform?» asks first
                await Assertions.Expect(page.GetByTestId("ip-save-status")).ToContainTextAsync("Not deleted", new() { Timeout = 30000 });
                output.WriteLine(await page.GetByTestId("ip-save-status").InnerTextAsync());
                await Assertions.Expect(page.GetByTestId("ip-platform").First).ToBeVisibleAsync();
            }
            else output.WriteLine("The template adds no platform: the platform-delete guard is not exercised here.");

            // 5. Production never gets the template.
            await page.EvaluateAsync($$"""() => { const s = JSON.parse(localStorage.getItem('birknext:frontend-analysis-settings')); s.activeProfileId = '{{id}}-prod'; localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify(s)); }""");
            await TargetEnvironmentSettingsPage.OpenAsync(page, "tab=integrations");
            await Assertions.Expect(page.Locator(".fa-detail-name")).ToHaveTextAsync("PW M2LB PROD", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("ip-template")).ToHaveCountAsync(0, new() { Timeout = 30000 });

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "ip-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally { await page.CloseAsync(); }
    }
}
