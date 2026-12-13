using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-13 (tool readiness): every page under Verktøy shows its readiness the same way — a kit ReadinessCard above Run, computed read-only
/// on open, and a ReadinessPill in the title row. One step per tool: after open the card shows a state other than «Checking», the title pill
/// and the card agree (state, tooltip = the card's line), a click on the pill brings focus to the card, and the page renders stably. The
/// Target Environment is a local stand-in (<see cref="ContractStandIn"/>); nothing real is contacted and no review, check or load test runs.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ToolReadinessWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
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

    /// <summary>The Verktøy pages (NavigationCatalog «tools» / WorkspaceViews.ToolRoutes) and their readiness test-id prefix.</summary>
    public static readonly (string Route, string Prefix, string Name)[] Tools =
    [
        ("api-quality-review", "aqr", "API Quality Review"),
        ("integration-quality-review", "iqr", "Integration Quality Review"),
        ("frontend-quality-review", "fqr", "Frontend Quality Review"),
        ("performance-test-review", "pt", "Performance Test Review"),
        ("pipeline-review", "pr", "Pipeline Review"),
        ("dependency-review", "dr", "Dependency Review"),
    ];

    private List<string> Requests() { lock (_api.Requests) return [.. _api.Requests]; }

    [BrowserFact]
    public async Task Every_tool_shows_its_readiness_card_after_open_and_the_title_pill_agrees()
    {
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-own-settings'))
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'readiness-standin', profiles: [{ id: 'readiness-standin',
              name: 'Readiness stand-in (Development)', environmentType: 'Development', targetUrl: '{{_api.Url}}/',
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "readiness").Attach();
        var standInCallsBefore = Requests();

        foreach (var (route, prefix, name) in Tools)
        {
            await steps.RunAsync($"{name}: readiness card after open, title pill agrees", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{route}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var pill = page.GetByTestId($"{prefix}-readiness-pill");
                var card = page.GetByTestId($"{prefix}-readiness-card").First;
                await pill.WaitForAsync(new() { Timeout = 120000 });
                await card.WaitForAsync(new() { Timeout = 120000 });
                // The read-only check ends by itself; «Checking» is never the final word.
                await Assertions.Expect(card).Not.ToHaveAttributeAsync("data-state", "Checking", new() { Timeout = 120000 });
                await StableRender.AssertStableAsync(page, $"{name} readiness");

                var state = await card.GetAttributeAsync("data-state");
                (await pill.GetAttributeAsync("data-state")).Should().Be(state, "the title pill and the card never disagree");
                var line = (await page.GetByTestId($"{prefix}-readiness-card-line").First.InnerTextAsync()).Trim();
                (await pill.GetAttributeAsync("title")).Should().Be(line, "the pill's tooltip is the readiness line");
                (await pill.InnerTextAsync()).Should().StartWith("Readiness: ");
                (await pill.Locator("xpath=ancestor::*[@data-ui-page-status]").CountAsync()).Should().Be(1, "the pill is in the title row");

                await pill.ClickAsync();
                await Assertions.Expect(card).ToBeFocusedAsync(new() { Timeout = 10000 });
                if (await card.Locator("details").CountAsync() > 0)
                    await Assertions.Expect(card.Locator("details").First).ToHaveAttributeAsync("open", "", new() { Timeout = 10000 });
                return $"{state} · «{line}» · pill click focused the card";
            });
        }

        await steps.RunAsync("Opening the tools contacted nothing", () =>
        {
            // The stand-in is the Target Environment: a read-only readiness on open never sends it a request.
            Requests().Skip(standInCallsBefore.Count).Should().BeEmpty("readiness on open never calls the target");
            return Task.FromResult("no request reached the target stand-in");
        });
    }
}
