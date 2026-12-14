using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// Integration testing after Technical Testing → Integrasjonstesting was retired (2026-12-06): the old address lands on the Technical Testing
/// overview, Technical Testing's Integration area hands off to Integration Journeys, a journey defined from typed steps is saved with its exact
/// (reordered) chain and is still there after a reload, and «Prepare test suite» opens Integration Test Suites with the journey selected and its
/// requirements panel. No integration is executed.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class IntegrationTestingWorkflowTests : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    private static Task ReadyAsync(IPage page, string testId) =>
        page.Locator($"[data-testid={testId}][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

    [BrowserFact]
    public async Task Old_address_redirects_handoff_and_a_journey_saved_with_its_exact_chain_is_prepared_in_suites()
    {
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwIntegration");
        var journey = $"PW journey {project}";
        try
        {
            await SyntheticProjects.ImportAndUseAsync(page, project, SyntheticProjects.SpecificationArchive(project));

            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/integrations?stage=define", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/technical-testing/?(\?[^#]*)?(#.*)?$"), new() { Timeout = 60000 });

            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/discover?area=integration", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=tts][aria-busy=false]").WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 240000 });
            await Assertions.Expect(page.Locator("[data-testid=tt-area-link][href^='technical-testing/integrations']")).ToHaveCountAsync(0);
            await page.Locator("[data-testid=tt-area-link][href='integration-journeys']").First.ClickAsync();
            await ReadyAsync(page, "ijl-page");

            // Define a journey from typed steps, reorder, save, reload.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/integration-journeys/declare", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await ReadyAsync(page, "ijd-page");
            await page.GetByTestId("ijd-components").FillAsync("Pw.Producer\npw-topic\nPw.Consumer");
            await Assertions.Expect(page.GetByTestId("ijd-step")).ToHaveCountAsync(3);
            await page.GetByTestId("ijd-step-down").First.ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=ijd-step] > span").First).ToHaveTextAsync("1. pw-topic");
            await page.GetByTestId("ijd-name").FillAsync(journey);
            await page.GetByTestId("ijd-declared-by").FillAsync("Playwright tester");
            await page.GetByTestId("ijd-save").ClickAsync();
            var row = page.GetByTestId("ijd-journey").Filter(new() { HasText = journey });
            await Assertions.Expect(row).ToHaveCountAsync(1, new() { Timeout = 60000 });
            await Assertions.Expect(row.GetByTestId("ijd-journey-chain")).ToHaveTextAsync("pw-topic → Pw.Producer → Pw.Consumer");
            var journeyId = await row.GetAttributeAsync("data-id");

            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await ReadyAsync(page, "ijd-page");
            var persisted = page.Locator($"[data-testid=ijd-journey][data-id=\"{journeyId}\"]");
            await Assertions.Expect(persisted).ToHaveCountAsync(1);
            await Assertions.Expect(persisted.GetByTestId("ijd-journey-chain")).ToHaveTextAsync("pw-topic → Pw.Producer → Pw.Consumer");

            // «Prepare test suite» opens Integration Test Suites with the journey selected, with the requirements it verifies.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/integration-journeys", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await ReadyAsync(page, "ijl-page");
            await page.GetByTestId("ijl-journey").Filter(new() { HasText = journey }).GetByTestId("ijl-prepare").ClickAsync();
            await ReadyAsync(page, "its-page");
            await Assertions.Expect(page.GetByTestId("its-journey-context")).ToContainTextAsync(journey);
            await page.Locator("[data-testid=itx-req][aria-busy=false]").WaitForAsync(new() { Timeout = 60000 });
            pageErrors.Should().BeEmpty();
        }
        finally { await page.CloseAsync(); }
    }
}
