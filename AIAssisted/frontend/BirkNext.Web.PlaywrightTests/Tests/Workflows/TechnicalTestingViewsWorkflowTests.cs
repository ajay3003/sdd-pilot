using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// The Technical Testing views no other journey opens, on the test's own synthetic project: the per-area filter for frontend and performance,
/// the old «?area=e2e» link, a figure opened from the overview (?work=), the Discover tabs in technical mode, the Testplaner tabs
/// (Utviklertestgjennomgang, Kildesjekk GraphQL, archived plans, Overfør testplan), the developer-review redirect, a plan's Versjoner and
/// Kildeendringer panels, the old /assess and /verify addresses and the overview's ?area= filter. Each step is screenshotted.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class TechnicalTestingViewsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string path) => $"{BrowserTestServers.FrontendUrl}/{path}";

    private static Task GoAsync(IPage page, string path) => page.GotoAsync(Url(path), new() { WaitUntil = WaitUntilState.DOMContentLoaded });

    private static Task StageReadyAsync(IPage page, string stage) =>
        page.Locator($"[data-testid=tts][data-stage={stage}][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

    private static Task PlansReadyAsync(IPage page) => page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

    private static Task<string[]> AreasAsync(ILocator scope) =>
        scope.Locator("[data-testid=tt-area]").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-area'))");

    private static async Task OpenPanelAsync(IPage page, string stage)
    {
        var panel = page.Locator($"[data-testid=tts][data-stage={stage}]");
        if (!await panel.EvaluateAsync<bool>("e => e.open")) await panel.Locator("> summary").ClickAsync();
    }

    [BrowserFact]
    public async Task Technical_Testing_filters_tabs_panels_and_old_addresses_open_the_right_view()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "tt").Attach();
        var project = SyntheticProjects.NewName("PwTtViews");
        string? planId = null;
        try
        {
            await steps.RunAsync("Import a synthetic project and open Technical Testing", async () =>
            {
                await SyntheticProjects.ImportAndUseAsync(page, project, SyntheticProjects.SpecificationArchive(project));
                await GoAsync(page, "technical-testing");
                await SyntheticProjects.ExpectSelectedProjectAsync(page, project, 240000);
                await StageReadyAsync(page, "verify");
                return $"project {project} selected; overview loaded";
            });

            foreach (var area in new[] { "frontend", "performance" })
            {
                await steps.RunAsync($"Discover area filter {area}", async () =>
                {
                    await GoAsync(page, "technical-testing/discover");
                    await StageReadyAsync(page, "assess");
                    await OpenPanelAsync(page, "assess");
                    await page.Locator($"[data-testid=tt-filter-area][data-area={area}]").ClickAsync();
                    await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex($@"/technical-testing/discover\?area={System.Text.RegularExpressions.Regex.Escape(area)}$"), new() { Timeout = 60000 });
                    await StageReadyAsync(page, "assess");
                    var panel = page.Locator("[data-testid=tts][data-stage=assess]");
                    await Assertions.Expect(panel.Locator("[data-testid=tt-area]")).ToHaveCountAsync(1, new() { Timeout = 30000 });
                    (await AreasAsync(panel)).Should().Equal([area]);
                    await Assertions.Expect(page.Locator($"[data-testid=tt-filter-area][data-area={area}]")).ToHaveAttributeAsync("aria-current", "page");
                    return $"URL ?area={area}; exactly one area card ({area}); filter link aria-current=page";
                });
            }

            await steps.RunAsync("Old link ?area=e2e says UI Test Automation moved and links to it", async () =>
            {
                await GoAsync(page, "technical-testing/discover?area=e2e");
                await StageReadyAsync(page, "assess");
                await Assertions.Expect(page.GetByTestId("tt-critical-e2e-moved")).ToBeVisibleAsync(new() { Timeout = 30000 });
                var link = page.GetByTestId("tt-critical-e2e-link");
                (await link.GetAttributeAsync("href")).Should().Be("ui-test-automation");
                await link.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/ui-test-automation$"), new() { Timeout = 60000 });
                return "notice visible; link opened /ui-test-automation";
            });

            await steps.RunAsync("A figure on the overview opens its work list on Finn og forstå (?work=)", async () =>
            {
                await GoAsync(page, "technical-testing");
                await StageReadyAsync(page, "verify");
                await page.Locator("[data-testid=ttd-next-action], [data-testid=ttd-error], [data-testid=ttd-no-discovery]").First.WaitForAsync(new() { Timeout = 240000 });
                var figures = page.Locator("a[data-testid=ttd-primary-open][href*='work=']");
                string via;
                string work;
                if (await figures.CountAsync() > 0)
                {
                    var href = (await figures.First.GetAttributeAsync("href"))!;
                    work = Uri.UnescapeDataString(Regex.Match(href, "work=([^&#]+)").Groups[1].Value);
                    await figures.First.ClickAsync();
                    via = $"clicked overview figure ttd-primary-open ({href})";
                }
                else
                {
                    // The synthetic project has no figure with a work list on the overview: the address the figures use is opened directly.
                    work = "no-known-test";
                    output.WriteLine("Overview figures: " + string.Join(" | ", await page.GetByTestId("ttd-primary-open").AllInnerTextsAsync()));
                    await GoAsync(page, $"technical-testing/discover?work={work}");
                    via = "no overview figure with ?work= on this project; opened technical-testing/discover?work=no-known-test directly";
                }
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing/discover\\?work="), new() { Timeout = 60000 });
                await StageReadyAsync(page, "assess");
                await Assertions.Expect(page.GetByTestId("tts-work")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator($"[data-testid=twl][data-work='{work}']")).ToHaveCountAsync(1, new() { Timeout = 60000 });
                return via + $"; tts-work visible with twl data-work={work}";
            });

            await steps.RunAsync("Discover tabs scenarios, cases and coverage in technical mode", async () =>
            {
                await GoAsync(page, "technical-testing/discover");
                await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                if (await page.GetByTestId("ssp-module").CountAsync() > 0)
                    await page.GetByTestId("ssp-module").SelectOptionAsync("(all-modules)");
                await SyntheticProjects.ChooseSpecificationAsync(page);
                var seen = new List<string>();
                foreach (var tab in new[] { "cases", "coverage", "scenarios" })
                {
                    var button = page.Locator($"[data-testid=mtd-tab][data-tab={tab}]");
                    await button.ClickAsync(new() { Timeout = 60000 });
                    await Assertions.Expect(button).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 30000 });
                    await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, $"tt-discover-tab-{tab}.png"), FullPage = true });
                    seen.Add(tab);
                }
                await Assertions.Expect(page.GetByTestId("twh-title")).ToHaveTextAsync("Finn og forstå");
                return "module (all-modules) + specification chosen; tabs selected in turn: " + string.Join(", ", seen) + " (shots tt-discover-tab-*.png)";
            });

            await steps.RunAsync("Create a technical plan for the plan views", async () =>
            {
                var name = "Pw tekniske visninger " + Guid.NewGuid().ToString("N")[..6];
                await GoAsync(page, "technical-testing/plans");
                await page.GetByTestId("ttp-new-open-form").ClickAsync(new() { Timeout = 240000 });
                await page.GetByTestId("ttp-new-name").FillAsync(name);
                await page.GetByTestId("ttp-new-create").ClickAsync();
                var done = page.GetByTestId("ttp-new-done");
                await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
                var href = await done.GetByTestId("ttp-new-plan-link").GetAttributeAsync("href");
                planId = Regex.Match(href!, @"draft=([^&]+)").Groups[1].Value;
                await Assertions.Expect(page.Locator($"[data-testid=mt-plan][data-plan='{planId}']")).ToBeVisibleAsync(new() { Timeout = 60000 });
                return $"plan «{name}» = {planId}";
            });

            await steps.RunAsync("Testplaner ?tab=utviklertester shows the developer-test review", async () =>
            {
                await GoAsync(page, "technical-testing/plans?tab=utviklertester");
                await PlansReadyAsync(page);
                await Assertions.Expect(page.Locator("[data-testid=mt-tabpanel][data-tab=utviklertester]")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("mt-devreview-lede")).ToBeVisibleAsync();
                await Assertions.Expect(page.Locator("[data-testid=mt-plans-tab][data-tab=utviklertester]")).ToHaveAttributeAsync("aria-selected", "true");
                await Assertions.Expect(page.Locator("[data-testid=mt-tabpanel][data-tab=testplaner]")).ToBeHiddenAsync();
                return "tabpanel utviklertester visible with mt-devreview-lede; tab selected; Testplaner panel hidden";
            });

            await steps.RunAsync("Testplaner ?tab=kildesjekk-graphql shows the GraphQL source check", async () =>
            {
                await GoAsync(page, "technical-testing/plans?tab=kildesjekk-graphql");
                await PlansReadyAsync(page);
                await Assertions.Expect(page.Locator("[data-testid=mt-tabpanel][data-tab=kildesjekk-graphql]")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=mt-plans-tab][data-tab=kildesjekk-graphql]")).ToHaveAttributeAsync("aria-selected", "true");
                var text = (await page.Locator("[data-testid=mt-tabpanel][data-tab=kildesjekk-graphql]").InnerTextAsync()).Trim();
                text.Should().NotBeEmpty();
                return "tabpanel kildesjekk-graphql visible: «" + text[..Math.Min(120, text.Length)].Replace('\n', ' ') + "»";
            });

            await steps.RunAsync("Testplaner ?plans=archived lists archived plans without the create form", async () =>
            {
                await GoAsync(page, "technical-testing/plans?plans=archived");
                await PlansReadyAsync(page);
                await Assertions.Expect(page.Locator("[data-testid=mt-tabpanel][data-tab=testplaner]")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ttp-new")).ToHaveCountAsync(0);
                await Assertions.Expect(page.Locator($"[data-testid=mt-plan][data-plan='{planId}']")).ToHaveCountAsync(0);
                return "Testplaner panel visible; no «+ Ny testplan» form; the active plan is not in the archived list";
            });

            await steps.RunAsync("Testplaner ?transfer=<id> opens Overfør testplan for the plan", async () =>
            {
                planId.Should().NotBeNullOrEmpty("the plan was created");
                await GoAsync(page, $"technical-testing/plans?transfer={planId}");
                await PlansReadyAsync(page);
                await Assertions.Expect(page.GetByTestId("mt-transfer-panel")).ToBeVisibleAsync(new() { Timeout = 60000 });
                (await page.GetByTestId("mt-transfer-plan").InputValueAsync()).Should().Be(planId);
                await Assertions.Expect(page.GetByTestId("mt-transfer-error")).ToHaveCountAsync(0);
                return "mt-transfer-panel visible; plan picker = the plan";
            });

            await steps.RunAsync("/technical-testing/developer-review without a plan redirects to Testplaner's review tab", async () =>
            {
                await GoAsync(page, "technical-testing/developer-review");
                await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/technical-testing/plans\?tab=utviklertester$"), new() { Timeout = 60000 });
                await PlansReadyAsync(page);
                await Assertions.Expect(page.GetByTestId("mt-devreview-lede")).ToBeVisibleAsync(new() { Timeout = 60000 });
                return "redirected to technical-testing/plans?tab=utviklertester";
            });

            foreach (var panel in new[] { "versions", "changes" })
            {
                await steps.RunAsync($"Plan panel ?panel={panel}", async () =>
                {
                    await GoAsync(page, $"technical-testing/plan?draft={planId}&panel={panel}");
                    await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                    await Assertions.Expect(page.Locator($"[data-testid=mtp-tool][data-tool={panel}]")).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 60000 });
                    await Assertions.Expect(page.Locator("[data-testid=mtp-tool][data-tool=cases]")).ToHaveAttributeAsync("aria-pressed", "false");
                    return $"mtp-tool {panel} pressed, cases not pressed";
                });
            }

            await steps.RunAsync("/technical-testing/assess redirects to Finn og forstå", async () =>
            {
                await GoAsync(page, "technical-testing/assess");
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing/discover(\\?.*)?$"), new() { Timeout = 60000 });
                await StageReadyAsync(page, "assess");
                return "now at " + new Uri(page.Url).PathAndQuery;
            });

            await steps.RunAsync("/technical-testing/verify redirects to the overview", async () =>
            {
                await GoAsync(page, "technical-testing/verify");
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing(\\?.*)?$"), new() { Timeout = 60000 });
                await StageReadyAsync(page, "verify");
                return "now at " + new Uri(page.Url).PathAndQuery;
            });

            await steps.RunAsync("Overview ?area=api shows only the API area's tool results", async () =>
            {
                await GoAsync(page, "technical-testing?area=api");
                await StageReadyAsync(page, "verify");
                await OpenPanelAsync(page, "verify");
                var panel = page.Locator("[data-testid=tts][data-stage=verify]");
                await Assertions.Expect(panel.Locator("[data-testid=tt-area]")).ToHaveCountAsync(1, new() { Timeout = 60000 });
                (await AreasAsync(panel)).Should().Equal(["api"]);
                await Assertions.Expect(panel.Locator("[data-testid=tt-filter-area][data-area=api]")).ToHaveAttributeAsync("aria-current", "page");
                return "verify panel shows exactly the api area; filter api current";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
