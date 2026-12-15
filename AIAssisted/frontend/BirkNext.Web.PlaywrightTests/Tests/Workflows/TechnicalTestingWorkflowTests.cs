using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// Technical Testing on the test's own project: home → Discover &amp; assess (four areas, area filter keeps the stage) → Configure &amp; prepare →
/// a specialist module and Back to the same stage and area with the same project → Verify &amp; investigate. A project with no recorded runs must
/// say so for every area — static evidence is never shown as a runtime result — and a reload keeps the stage.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class TechnicalTestingWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    // UI Test Automation is a module of its own since 2026-11-30, not a Technical Testing area.
    private static readonly string[] Areas = ["frontend", "api", "integration", "performance"];
    private BirkNextWebApplicationFixture _fixture = null!;

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    private static Task StageReadyAsync(IPage page, string stage) =>
        page.Locator($"[data-testid=tts][data-stage={stage}][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

    private static Task<string[]> AreasAsync(IPage page) =>
        page.GetByTestId("tt-area").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-area'))");

    [BrowserFact]
    public async Task Stages_keep_project_and_area_and_verify_never_reports_a_run_that_did_not_happen()
    {
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwTechnical");
        try
        {
            await SyntheticProjects.ImportAndUseAsync(page, project, SyntheticProjects.SpecificationArchive(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await SyntheticProjects.ExpectSelectedProjectAsync(page, project, 240000);
            // 2026-12-06 (workflow correction): the overview is a landing page — five separate populations, one next step, the three workflow steps
            // with what is known and what blocks; no copy of the area cards.
            await page.Locator("[data-testid=ttd-next-action], [data-testid=ttd-error], [data-testid=ttd-no-discovery]").First.WaitForAsync(new() { Timeout = 240000 });
            // 2026-12-06 (user decision, b4bd0749): no «Arbeidsflyt» section — the stages are the tabs.
            await Assertions.Expect(page.GetByTestId("tt-flow")).ToHaveCountAsync(0);
            // 2026-12-06 (e0ddc791): the tools' results per area sit on the overview, under «Resultater fra verktøyene per område» — the only area cards here.
            await Assertions.Expect(page.Locator("[data-testid=tt-area]:not([data-testid=ttd-tool-results] [data-testid=tt-area])")).ToHaveCountAsync(0);
            (await page.GetByTestId("tt-environment-notice").AllInnerTextsAsync()).Should().NotContain(t => t.Contains("Target Environment \""), "no raw English diagnostic");
            await page.SetViewportSizeAsync(390, 844);
            (await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth + 1")).Should().BeTrue("no horizontal scroll at 390 px");
            await page.SetViewportSizeAsync(1440, 900);

            // 2026-12-06: the three stages are Manual Testing's pages in technical mode, with the per-area views as a panel inside each.
            await page.Locator("[data-testid=twh-stage][data-stage=discover]").ClickAsync();
            try { await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/technical-testing/discover$"), new() { Timeout = 60000 }); } // polls: the client-side navigation may finish before a wait starts
            catch (PlaywrightException)
            {
                output.WriteLine("URL after clicking Finn og forstå: " + page.Url + " · href=" + await page.Locator("[data-testid=twh-stage][data-stage=discover]").GetAttributeAsync("href"));
                await page.ScreenshotAsync(new() { Path = Path.Combine(Path.GetTempPath(), "birknext-shots", "tt-discover-timeout.png"), FullPage = true });
                throw;
            }
            await StageReadyAsync(page, "assess");
            await Assertions.Expect(page.GetByTestId("twh-title")).ToHaveTextAsync("Finn og forstå");
            await page.GetByTestId("tts-summary").ClickAsync();                       // the coverage panel is folded above the scenarios
            (await AreasAsync(page)).Should().Equal(Areas);
            await Assertions.Expect(page.GetByTestId("tt-coverage")).ToHaveCountAsync(4);
            await Assertions.Expect(page.GetByTestId("tt-area-next")).ToHaveCountAsync(4);
            await page.Locator("[data-testid=tt-filter-area][data-area=integration]").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/technical-testing/discover\?area=integration$"), new() { Timeout = 60000 });
            await StageReadyAsync(page, "assess");
            (await AreasAsync(page)).Should().Equal(["integration"]);

            // The former address still works: it opens Planlegg og klargjør with its query, and the readiness checklist is open there.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/configure?area=api", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/technical-testing/plan\?area=api$"), new() { Timeout = 60000 });
            await StageReadyAsync(page, "configure");
            await Assertions.Expect(page.Locator("[data-testid=tt-check][data-check=binding]")).ToHaveCountAsync(1);
            (await page.GetByTestId("tt-readiness").InnerTextAsync()).Should().NotBe("Satt opp");
            var specialist = page.Locator("[data-testid=tt-area-link][href='api-quality-review']");
            await Assertions.Expect(specialist).ToHaveCountAsync(1);
            await specialist.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/api-quality-review$"), new() { Timeout = 60000 });
            await page.GoBackAsync();
            await StageReadyAsync(page, "configure");
            page.Url.Should().EndWith("technical-testing/plan?area=api");
            (await AreasAsync(page)).Should().Equal(["api"]);
            await SyntheticProjects.ExpectSelectedProjectAsync(page, project);

            // Testplaner: the plans tagged Teknisk, and the developer-test review as its second tab. 2026-12-06 (user approved, e0ddc791): the tools'
            // results per area are no longer here — they are on Teknisk testoversikt.
            await page.Locator("[data-testid=twh-stage][data-stage=plans]").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/technical-testing/plans$"), new() { Timeout = 60000 });
            await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.Locator("[data-testid^=mt-plans-tab-]")).ToHaveCountAsync(3); // + «Kildesjekk GraphQL» (63feb8bf, US 52854)
            await Assertions.Expect(page.GetByTestId("tts")).ToHaveCountAsync(0);
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

            // Teknisk testoversikt: the tools' results per area, folded — «no run» is never a run.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await StageReadyAsync(page, "verify");
            // Opened once loading is done: a click while the overview is still reading can be undone by its re-render.
            var verifyPanel = page.Locator("[data-testid=tts][data-stage=verify]");
            // 2026-12-12 (final run): opened once loading is done. A specification-only project without a Target Environment has no area in
            // scope (each is «not supported by the project's source»): the stage then says so (tt-none + the hidden areas with their reason)
            // instead of showing cards — and, either way, it never reports a run that did not happen.
            await StageReadyAsync(page, "verify");
            if (!await verifyPanel.EvaluateAsync<bool>("e => e.open")) await verifyPanel.Locator("> summary").ClickAsync();
            await Assertions.Expect(verifyPanel.Locator("[data-testid=tt-area], [data-testid=tt-none]").First).ToBeAttachedAsync(new() { Timeout = 60000 });
            var verifyAreas = await AreasAsync(page);
            output.WriteLine("Verify areas: " + (verifyAreas.Length == 0 ? "(none in scope) " + await verifyPanel.InnerTextAsync() : string.Join(", ", verifyAreas)));
            if (verifyAreas.Length == 0)
            {
                await Assertions.Expect(verifyPanel.GetByTestId("tt-none")).ToBeVisibleAsync();
                var hidden = verifyPanel.GetByTestId("tt-hidden-areas");
                await Assertions.Expect(hidden).ToBeVisibleAsync();
                foreach (var title in new[] { "Frontend", "API", "Integra", "Performance" })
                    (await hidden.InnerTextAsync()).Should().Contain(title, "every area not shown is named with its reason");
            }
            else
            {
                await Assertions.Expect(page.GetByTestId("tt-runs-none")).ToHaveCountAsync(verifyAreas.Length);
                await Assertions.Expect(page.GetByTestId("tt-source-tests")).ToHaveCountAsync(verifyAreas.Length);
            }
            // No run is claimed: nothing ran in this project.
            (await verifyPanel.InnerTextAsync()).Should().NotMatchRegex(@"\b[1-9]\d* (bestått|feilet)\b", "no run happened in this project");
            pageErrors.Should().BeEmpty();
        }
        finally { await page.CloseAsync(); }
    }
}
