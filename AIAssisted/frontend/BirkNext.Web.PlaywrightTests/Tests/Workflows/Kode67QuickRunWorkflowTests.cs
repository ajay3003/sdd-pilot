using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (user: «K6/7 missing parts»; «Make sure that seeded testplan with testdata runs … »): «Kjør alle Kode 6/7-tester» with its gates.
/// Production is refused (never tested); in QA with the Person endpoint and the seeded Test Data every step is ready and the run waits for both
/// tokens; deleted Test Data blocks the run with the reason and the way back (restore); a run whose calls answer 401 is stored, and none of its
/// checks is counted as passed. The links lead to Test Data and to the «Kode 6/7 – API-kall ende til ende» testplan in API Quality Review.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class Kode67QuickRunWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly Kode67StandIn _person = new();

    public async Task InitializeAsync()
    {
        _person.Start();
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        await _person.DisposeAsync();
    }

    [BrowserFact]
    public async Task Quick_run_is_gated_by_environment_and_test_data_and_never_passes_a_401()
    {
        Directory.CreateDirectory(Shots);
        // Two environments: Production (active first) and QA with the stand-in Person endpoint (not loopback-local DEV: tokens are asked for).
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-k67q')) {
              sessionStorage.setItem('pw-k67q', '1');
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'pw-k67-prod', profiles: [
                { id: 'pw-k67-prod', name: 'PW Kode67 PROD', environmentType: 'Production', targetUrl: 'https://prod.invalid/', graphQlEndpoint: '{{_person.Endpoint}}',
                  authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] },
                { id: 'pw-k67-qa', name: 'PW Kode67 QA', environmentType: 'QA', targetUrl: '{{_person.Url}}/', graphQlEndpoint: '{{_person.Endpoint}}',
                  authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            await RestoreKode67DataAsync(page);

            // 1. Production: refused, the run cannot start.
            await OpenAsync(page);
            await Assertions.Expect(Step(page, "miljo")).ToHaveAttributeAsync("data-state", "Mangler", new() { Timeout = 60000 });
            await Assertions.Expect(Step(page, "miljo")).ToContainTextAsync("aldri i produksjon");
            await Assertions.Expect(page.GetByTestId("k67-quickrun-state")).ToHaveTextAsync("Mangler oppsett");
            await Assertions.Expect(page.GetByTestId("k67-run-all")).ToBeDisabledAsync();

            // 2. QA: every prerequisite ready; the run waits for both tokens; approval is asked for on the button.
            await page.EvaluateAsync("""() => { const s = JSON.parse(localStorage.getItem('birknext:frontend-analysis-settings')); s.activeProfileId = 'pw-k67-qa'; localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify(s)); }""");
            await OpenAsync(page);
            foreach (var key in new[] { "miljo", "endepunkt", "barn", "saksbehandlere" })
                await Assertions.Expect(Step(page, key)).ToHaveAttributeAsync("data-state", "Klar", new() { Timeout = 60000 });
            output.WriteLine(await page.GetByTestId("k67-quickrun-steps").InnerTextAsync());
            await Assertions.Expect(page.GetByTestId("k67-quickrun-state")).ToHaveTextAsync("Klar til kjøring");
            await Assertions.Expect(page.GetByTestId("k67-run-all")).ToBeDisabledAsync();
            await Assertions.Expect(page.GetByTestId("k67-run-all")).ToHaveTextAsync("Godkjenn og kjør");
            await Assertions.Expect(page.GetByTestId("k67-approval-note")).ToBeVisibleAsync();
            (await page.GetByTestId("k67-edit-data").GetAttributeAsync("href")).Should().Contain("test-data?set=kode67");
            (await page.GetByTestId("k67-real-calls-aqr").GetAttributeAsync("href")).Should().Contain("m2lb-kode67-api-ende-til-ende");

            // 3. Tokens the service rejects (401): the run is stored, and nothing in it is counted as passed.
            await page.GetByTestId("k67-token-a").FillAsync("pw-unknown-token-a");
            await page.GetByTestId("k67-token-b").FillAsync("pw-unknown-token-b");
            await page.GetByTestId("k67-token-b").PressAsync("Tab");
            await Assertions.Expect(page.GetByTestId("k67-run-all")).ToBeEnabledAsync();
            await page.GetByTestId("k67-run-all").ClickAsync();
            var result = page.GetByTestId("k67-quickrun-result");
            await Assertions.Expect(result).Not.ToContainTextAsync("Kjører", new() { Timeout = 180000 });
            var text = await result.InnerTextAsync();
            output.WriteLine("401 run: " + text);
            text.Should().NotMatchRegex(@"[1-9]\d* bestått", "a 401 is never a pass");
            // The run either called the stand-in (and got 401s) or was refused before any call (e.g. without Local Tester trust): never a pass.
            output.WriteLine($"Calls to the stand-in: {_person.Requests.Count}");
            _person.Requests.Should().OnlyContain(r => !r.KnownToken);
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "k67-quickrun-401.png"), FullPage = true });

            // 4. The seeded test children deleted: the run is blocked with the reason and the way back.
            await DeleteAsync(page, "kode67-barn");
            await OpenAsync(page);
            await Assertions.Expect(Step(page, "barn")).ToHaveAttributeAsync("data-state", "Mangler", new() { Timeout = 60000 });
            await Assertions.Expect(Step(page, "barn")).ToContainTextAsync("Gjenopprett");
            await Assertions.Expect(page.GetByTestId("k67-run-all")).ToBeDisabledAsync();

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "k67-quickrun-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            try { await RestoreKode67DataAsync(page); } catch (Exception e) { output.WriteLine("Restore after the test: " + e.Message); }
            await page.CloseAsync();
        }
    }

    private static ILocator Step(IPage page, string key) => page.Locator($"[data-testid=k67-quickrun-step][data-key='{key}']");

    private static async Task OpenAsync(IPage page)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/security-classification-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("k67-quickrun-steps")).ToBeVisibleAsync(new() { Timeout = 240000 });
    }

    private static async Task RestoreKode67DataAsync(IPage page)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data?section=maintenance", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var setCard = page.Locator("[data-testid=td-builtin-set][data-set=kode67]");
        await setCard.WaitForAsync(new() { Timeout = 120000 });
        await setCard.GetByTestId("td-builtin-restore").ClickAsync();
        await Assertions.Expect(setCard.GetByTestId("td-builtin-set-state")).ToContainTextAsync("Everything is present", new() { Timeout = 30000 });
    }

    private static async Task DeleteAsync(IPage page, string alias)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = page.Locator($"[data-testid=td-asset][data-alias='{alias}']");
        await row.WaitForAsync(new() { Timeout = 120000 });
        await row.GetByTestId("td-row-menu").ClickAsync();
        await row.GetByTestId("td-delete").ClickAsync();
        await page.GetByTestId("tda-delete").Or(page.GetByTestId("tda-delete-unresolved")).ClickAsync();
        await Assertions.Expect(row).ToHaveCountAsync(0, new() { Timeout = 30000 });
    }
}
