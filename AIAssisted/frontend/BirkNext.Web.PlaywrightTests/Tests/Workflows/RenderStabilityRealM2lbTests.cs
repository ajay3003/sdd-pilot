using System.Text.RegularExpressions;
using FluentAssertions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-13 (user: «flickering in Pipeline Review › Flow › aspire-validation — check other areas as well»), on the REAL M2LB (M2LB.zip +
/// M2LB.Common.zip, opt-in like <see cref="RealM2lbProjectSourcesTests"/>). Cause: the browser fires «toggle» for every change of a details
/// element's open attribute, also the ones a render makes; the kit's Details reported each as «!Open», so opening a second pipeline made the
/// page re-open the first, close the second, and so on for ever. Every view of Pipeline Review, the Flow disclosures (aspire-validation,
/// switching pipelines, returning to the tab, filtering) and the sibling tool pages must go idle: no DOM mutation and no toggle event in a
/// 3 s window once loaded (<see cref="StableRender"/>). Read-only: nothing is run, sent or recorded. Every step runs and is screenshotted.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class RenderStabilityRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-stable-m2lb-" + Guid.NewGuid().ToString("N")[..8]);

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";

    private async Task<IPage> OpenAsync()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.Dialog += async (_, dialog) => await dialog.DismissAsync();
        page.Console += (_, message) => { if (message.Type == "error") output.WriteLine($"[console error] {page.Url}: {message.Text}"); };
        return page;
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Pipeline_Review_flow_and_every_view_stay_still_once_loaded()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "stable-pr").Attach();
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);
            var tabs = page.GetByTestId("pr-tabs");
            var pipelines = page.GetByTestId("pr-flow-pipeline");
            var open = page.Locator("[data-testid=pr-flow-pipeline][open]");
            ILocator Pipeline(string name) => pipelines.Filter(new() { Has = page.Locator(".prv-pipeline-name", new() { HasTextRegex = new Regex($"^\\s*{Regex.Escape(name)}\\s*$") }) });
            async Task OpenTabAsync(string key)
            {
                await tabs.Locator($"[data-key={key}]").ClickAsync();
                await Assertions.Expect(tabs.Locator($"[data-key={key}]")).ToHaveAttributeAsync("aria-selected", "true");
            }
            async Task<string> OnlyOpenAsync(string name)
            {
                await Assertions.Expect(open).ToHaveCountAsync(1);
                await Assertions.Expect(open.Locator(".prv-pipeline-name")).ToHaveTextAsync(new Regex($"^\\s*{Regex.Escape(name)}\\s*$"));
                return (await StableRender.AssertStableAsync(page, $"Flow with «{name}» open")).ToString();
            }

            await steps.RunAsync("Pipeline Review loads M2LB's review and then stays still", async () =>
            {
                await page.GotoAsync(Url("pipeline-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(tabs).ToBeVisibleAsync(new() { Timeout = 240000 });
                // Pipeline Review opens the NEWEST snapshot; a class that ran before (e.g. Kode67StandInTests) may have imported a newer
                // synthetic one. Like a tester, choose M2LB's snapshot in «Reviewed snapshot».
                if (!(await page.GetByTestId("pr-source-name").InnerTextAsync()).Contains("M2LB", StringComparison.Ordinal))
                {
                    var select = page.GetByTestId("pr-snapshot");
                    var m2lb = await select.EvaluateAsync<string?>("s => { const o = [...s.options].find(o => /\\bM2LB\\b/.test(o.text) && !/Common/i.test(o.text)); return o ? o.value : null; }");
                    m2lb.Should().NotBeNull("M2LB's snapshot is one of the reviewed snapshots");
                    await select.SelectOptionAsync(m2lb!);
                    await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                }
                await Assertions.Expect(page.GetByTestId("pr-source-name")).ToContainTextAsync("M2LB", new() { Timeout = 60000 });
                return (await StableRender.AssertStableAsync(page, "Pipeline Review › Overview")).ToString();
            });

            await steps.RunAsync("Flow › open aspire-validation: it opens once and nothing changes afterwards", async () =>
            {
                await OpenTabAsync("flow");
                await Assertions.Expect(Pipeline("aspire-validation")).ToHaveCountAsync(1);
                await StableRender.AssertStableAsync(page, "Flow before anything is opened");
                await Pipeline("aspire-validation").Locator("summary").First.ClickAsync();
                await Assertions.Expect(Pipeline("aspire-validation").Locator("[data-testid=pr-step-flow], .pr-map").First).ToBeVisibleAsync();
                return await OnlyOpenAsync("aspire-validation");
            });

            await steps.RunAsync("Flow › open person-dev while aspire-validation is open: one pipeline open, no ping-pong", async () =>
            {
                await Pipeline("person-dev").Locator("summary").First.ClickAsync();
                return await OnlyOpenAsync("person-dev");
            });

            await steps.RunAsync("Flow › back to aspire-validation: person-dev closes, no ping-pong", async () =>
            {
                await Pipeline("aspire-validation").Locator("summary").First.ClickAsync();
                return await OnlyOpenAsync("aspire-validation");
            });

            await steps.RunAsync("Flow › leave the tab and come back: aspire-validation is still open and still", async () =>
            {
                await OpenTabAsync("overview");
                await StableRender.AssertStableAsync(page, "Overview after Flow");
                await OpenTabAsync("flow");
                return await OnlyOpenAsync("aspire-validation");
            });

            await steps.RunAsync("Flow › filter by «aspire», then clear: rows re-used, no disclosure toggles by itself", async () =>
            {
                await page.GetByTestId("pr-flow-search").FillAsync("aspire");
                await Assertions.Expect(page.GetByTestId("pr-flow-count")).ToContainTextAsync(new Regex(@"Showing [1-9]\d* of \d+ pipelines"));
                var filtered = await StableRender.AssertStableAsync(page, "Flow filtered");
                await page.GetByTestId("pr-flow-search").FillAsync("");
                await Assertions.Expect(page.GetByTestId("pr-flow-count")).ToContainTextAsync(new Regex(@"Showing (\d+) of \1 pipelines"));
                var cleared = await OnlyOpenAsync("aspire-validation");
                await Pipeline("aspire-validation").Locator("summary").First.ClickAsync();
                await Assertions.Expect(open).ToHaveCountAsync(0);
                await StableRender.AssertStableAsync(page, "Flow with everything closed");
                return $"filtered: {filtered} · cleared: {cleared} · closed again";
            });

            foreach (var (key, label) in new[] { ("gaps", "Findings"), ("tests", "Tests"), ("security", "Security"), ("environments", "Environments"), ("dependencies", "Dependencies"), ("changes", "Changes"), ("overview", "Overview") })
            {
                await steps.RunAsync($"Pipeline Review › {label} stays still once shown", async () =>
                {
                    await OpenTabAsync(key);
                    return (await StableRender.AssertStableAsync(page, $"Pipeline Review › {label}")).ToString();
                });
            }

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    /// <summary>
    /// 2026-12-13 (flicker rule: «every journey asserts pages stay still»): the pages of the main tester journeys, each opened by address with
    /// the real M2LB current, must go idle and then show no DOM change and no toggle for 2 s (cheap: ≤ 3 s per page after it settles).
    /// Manual Testing (Testoversikt, Finn og forstå, Planlegg og klargjør, Testplaner), the Technical Testing equivalents, System Settings
    /// (Feature Visibility, every Target Environments tab, Logging, Live log), Import and the User Guide. Read-only: nothing is run or saved.
    /// </summary>
    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Main_journey_pages_stay_still_once_loaded()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "stable-journeys").Attach();
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);
            var pages = new List<(string Name, string Route, string Ready)>
            {
                ("Manual Testing › Testoversikt", "manual-testing", "[data-testid=mt][aria-busy=false]"),
                ("Manual Testing › Finn og forstå", "manual-testing/discover", "[data-testid=mtd][aria-busy=false]"),
                ("Manual Testing › Planlegg og klargjør", "manual-testing/plan", "[data-testid=mtp][aria-busy=false]"),
                ("Manual Testing › Testplaner", "manual-testing/plans", "[data-testid=mt][aria-busy=false] .msb-plans[data-overview-loaded=true]"),
                ("Technical Testing › Testoversikt", "technical-testing", "[data-testid=tt][aria-busy=false]"),
                ("Technical Testing › Finn og forstå", "technical-testing/discover", "[data-testid=mtd][aria-busy=false]"),
                ("Technical Testing › Planlegg og klargjør", "technical-testing/plan", "[data-testid=mtp][aria-busy=false]"),
                ("Technical Testing › Testplaner", "technical-testing/plans", "[data-testid=ttp][aria-busy=false] .msb-plans[data-overview-loaded=true]"),
                ("System Settings › Feature Visibility", "admin/system-settings?section=feature-visibility", ".ss-content"),
                ("System Settings › Logging", "admin/system-settings?section=logging", ".ss-content"),
                ("System Settings › Live log", "admin/system-settings?section=live-log", ".ss-content"),
                ("Import", "project-import", "[data-testid=pi-header-import]"),
                ("User Guide", "user-guide", "[data-testid=ug-page]"),
            };
            foreach (var tab in BirkNext.Web.Services.DocumentationCatalog.TargetEnvironmentTabDefinitions)
                pages.Add(($"System Settings › Target Environments › {tab.Label}", $"admin/system-settings?section=target-environments&tab={tab.Key}",
                    $"[data-testid=fa-profile-detail][data-ready=true] .fa-section-tabs [data-key='{tab.Key}'][aria-selected=true]"));
            foreach (var (name, route, ready) in pages)
            {
                await steps.RunAsync($"{name} stays still once loaded", async () =>
                {
                    await page.GotoAsync(Url(route), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.Locator(ready).First).ToBeVisibleAsync(new() { Timeout = 240000 });
                    var paused = "";
                    if (route.EndsWith("live-log", StringComparison.Ordinal))
                    {
                        // The live log is MEANT to change while entries arrive (every 2 s). Paused, it must be still like any page.
                        var auto = page.GetByTestId("lg-auto"); // the kit Switch puts its attributes on the checkbox itself
                        if (await auto.IsCheckedAsync())
                        {
                            // The checkbox is transparent under the switch's track (which takes the pointer): click the switch as a tester does.
                            await page.Locator("label.ui-switch", new() { Has = auto }).ClickAsync();
                            await Assertions.Expect(auto).Not.ToBeCheckedAsync(new() { Timeout = 10000 });
                            paused = " (auto-refresh paused)";
                        }
                    }
                    // Idle 2 s first: a page that loads in parts (several reads) is loading, not flickering; then 2 s must stay unchanged.
                    return (await StableRender.AssertStableAsync(page, name, idleMs: 2000, windowMs: 2000, maxWaitMs: 60000)) + paused;
                });
            }
            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Sibling_tool_pages_and_workspaces_stay_still_once_loaded()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "stable-tools").Attach();
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);
            // Each page with the element that says it has loaded; the stability check then waits for the rest (background reads) to finish.
            var pages = new (string Name, string Route, string Ready)[]
            {
                ("Dependency Review", "dependency-review", "[data-testid=dr-landing], [data-testid=dr-result]"),
                ("API Quality Review", "api-quality-review", "[data-testid=aqr-page-views]"),
                ("API Quality Review › Contract checks", "api-quality-review?view=contracts", "[data-testid=ct-page][aria-busy=false]"),
                ("Integration Quality Review", "integration-quality-review", "[data-testid=iqr-views], [data-testid=iqr-error]"),
                ("Frontend Quality Review", "frontend-quality-review", ".fqr-page"),
                ("Performance Test Review", "performance-test-review", "[data-testid=pt-page][aria-busy=false]"),
                ("Manual Testing", "manual-testing", "[data-testid=mt][aria-busy=false]"),
                ("Technical Testing", "technical-testing", "[data-testid=tt][aria-busy=false]"),
            };
            foreach (var (name, route, ready) in pages)
            {
                await steps.RunAsync($"{name} stays still once loaded", async () =>
                {
                    await page.GotoAsync(Url(route), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.Locator(ready).First).ToBeVisibleAsync(new() { Timeout = 240000 });
                    return (await StableRender.AssertStableAsync(page, name, idleMs: 2000, maxWaitMs: 60000)).ToString();
                });
            }

            await steps.RunAsync("Dependency Review › every source section stays still", async () =>
            {
                await page.GotoAsync(Url("dependency-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("dr-landing")).ToBeVisibleAsync(new() { Timeout = 240000 });
                if (await page.GetByTestId("dr-landing-reviewed").CountAsync() == 0)
                {
                    await page.GetByTestId("dr-landing-run").ClickAsync();
                    await Assertions.Expect(page.GetByTestId("dr-landing-reviewed")).ToBeVisibleAsync(new() { Timeout = 600000 });
                }
                await Assertions.Expect(page.GetByTestId("dr-result")).ToBeVisibleAsync(new() { Timeout = 240000 });
                var sections = await page.GetByTestId("dr-section").EvaluateAllAsync<string[]>("bs => bs.map(b => b.dataset.section)");
                var seen = new List<string>();
                foreach (var section in sections)
                {
                    await page.Locator($"[data-testid=dr-section][data-section={section}]").ClickAsync();
                    await Assertions.Expect(page.Locator($"[data-testid=dr-section][data-section={section}]")).ToHaveAttributeAsync("aria-current", "true");
                    await StableRender.AssertStableAsync(page, $"Dependency Review › {section}", idleMs: 1500, windowMs: 2000);
                    seen.Add(section);
                }
                return $"{seen.Count} sections still: {string.Join(", ", seen)}";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
