using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 Technical Testing journey C (common pages): from the Technical Testing sidebar, Verktøy lists the ten tools in order and Felles opens
/// All Modules (its Verktøy section lists the same ten tools in the same order) and System Settings; each loads without a page error
/// and the sidebar keeps Technical Testing. 2026-12-13: Logging is System Settings → Logging (no sidebar row), opened from the System Settings
/// menu. 2026-12-13 (user-approved split): Logging holds the log levels only (no tabs) and links to Diagnostics → Live log, which links back;
/// the unattended login trace is «Last run» below «Validate unattended login» (Target Environments → Authentication); the sidebar search finds
/// each by name; a reload keeps each address; the old /logging?view=|tab= addresses redirect to the new places; a changed level is stored
/// (seen after a reload) and then restored. No horizontal scroll at 390 px.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class LoggingAndCommonPagesWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    // 2026-12-14: Infrastructure Review, Gateway Review, Resilience and Messaging Review joined Verktøy (intended order: … Pipeline Review →
    // Infrastructure Review → Gateway Review → Resilience → Messaging Review → Dependency Review). Kept as a literal so the page is checked against
    // the intended order, and the catalog against it too.
    private static readonly string[] Tools = ["api-quality-review", "integration-quality-review", "frontend-quality-review", "performance-test-review", "pipeline-review",
        "infrastructure-review", "gateway-review", "resilience-review", "messaging-review", "dependency-review"];
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";
    private static string LoggingUrl() => Url(LoggingRoutes.LevelsSection());
    private static readonly Regex LevelsAddress = new("admin/system-settings\\?section=logging$");
    private static readonly Regex LiveAddress = new("admin/system-settings\\?section=live-log$");
    private static readonly Regex TraceAddress = new("admin/system-settings\\?section=target-environments&tab=auth&focus=unattended-trace$");

    /// <summary>«Last run» (the unattended login trace) is open below «Validate unattended login» and shows the last run or says none exists.</summary>
    private static async Task ExpectLastRunAsync(IPage page)
    {
        await Assertions.Expect(page.GetByTestId("ba-last-run")).ToBeVisibleAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("ba-last-run")).ToHaveAttributeAsync("open", new Regex(".*"), new() { Timeout = 60000 });
        await Assertions.Expect(page.Locator("[data-testid=ba-last-run] [data-testid=lg-trace-lines], [data-testid=ba-last-run] [data-testid=lg-trace-empty]").First)
            .ToBeVisibleAsync(new() { Timeout = 60000 });
        var below = await page.EvaluateAsync<bool>("() => { const v = document.querySelector('[data-testid=ba-validate]'), r = document.querySelector('[data-testid=ba-last-run]');"
            + " return !!v && !!r && (v.compareDocumentPosition(r) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0; }");
        below.Should().BeTrue("«Last run» is right below «Validate unattended login»");
        // 2026-12-14: next to Validate, «Validate with a visible window» says what it does (or why it cannot run here); a recorded run shows
        // «How BirkNext signed in» and whose run it is (an older run says «not recorded in this run»). Nothing is validated here.
        var visible = page.GetByTestId("ba-validate-visible");
        await Assertions.Expect(visible).ToBeVisibleAsync(new() { Timeout = 60000 });
        (await visible.GetAttributeAsync("title")).Should().NotBeNullOrWhiteSpace("the button has a tooltip, also when disabled");
        if (await page.Locator("[data-testid=ba-last-run] [data-testid=lg-trace-lines]").CountAsync() > 0)
        {
            await Assertions.Expect(page.Locator("[data-testid=ba-last-run] [data-testid=lg-trace-how]")).ToContainTextAsync("How BirkNext signed in");
            await Assertions.Expect(page.Locator("[data-testid=ba-last-run] [data-testid=lg-trace-run-by]")).ToBeVisibleAsync();
        }
    }
    private static Task Shot(IPage page, string name) => page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, name), FullPage = true });

    private static async Task ExpectTechnicalTestingAsync(IPage page, string route)
    {
        await Assertions.Expect(page.GetByTestId("nav-workspace-view").Locator("option:checked")).ToHaveTextAsync("Technical Testing", new() { Timeout = 60000 });
        await Assertions.Expect(page.Locator($"#nav-section-tt-common a.nav-link[href='{route}']")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("nav-outside-view")).ToHaveCountAsync(0);
    }

    [BrowserFact]
    public async Task The_Technical_Testing_common_pages_open_from_the_sidebar_and_System_Settings_Logging_keeps_its_views_and_a_changed_level()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var problems = new List<string>();
        var step = 0;
        string? restoreLevel = null;
        try
        {
            // 1. The Technical Testing workspace: Verktøy lists the ten tools in order; Felles has All Modules and System Settings (no Logging row).
            await page.GotoAsync(Url("technical-testing"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var view = page.GetByTestId("nav-workspace-view");
            await view.WaitForAsync(new() { Timeout = 120000 });
            await view.SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
            await Assertions.Expect(view.Locator("option:checked")).ToHaveTextAsync("Technical Testing");
            foreach (var section in new[] { "tt-tools", "tt-common" })
                if (await page.GetByTestId($"nav-section-{section}").GetAttributeAsync("aria-expanded") == "false") await page.GetByTestId($"nav-section-{section}").ClickAsync();
            var tools = await page.Locator("#nav-section-tt-tools a.nav-link").EvaluateAllAsync<string[]>("as => as.map(a => a.getAttribute('href'))");
            var common = await page.Locator("#nav-section-tt-common a.nav-link").EvaluateAllAsync<string[]>("as => as.map(a => a.getAttribute('href'))");
            output.WriteLine($"[{++step}] Sidebar Verktøy: {string.Join(", ", tools)} · Felles: {string.Join(", ", common)}");
            WorkspaceViews.ToolRoutes.Should().Equal(Tools, "the sidebar's Verktøy order comes from WorkspaceViews.ToolRoutes");
            tools.Should().Equal(Tools);
            common.Should().Equal("all-modules", "admin/system-settings");
            (await page.Locator("nav a.nav-link[href='logging']").CountAsync()).Should().Be(0, "Logging has no sidebar row any more");
            await page.Locator("nav").First.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-common-01-sidebar.png") });

            // 2. All Modules from the sidebar: its Verktøy section is the same ten tools in the same order.
            await page.Locator("#nav-section-tt-common a.nav-link[href='all-modules']").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/all-modules$"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await page.GetByTestId("am").WaitForAsync(new() { Timeout = 120000 });
            await ExpectTechnicalTestingAsync(page, "all-modules");
            await Assertions.Expect(page.GetByTestId("am-workspace")).ToContainTextAsync("Technical Testing");
            var amTools = await page.Locator("[data-testid=am-group][data-group=tools] [data-testid=am-module]").EvaluateAllAsync<string[]>("ms => ms.map(m => m.dataset.route)");
            output.WriteLine($"[{++step}] All Modules: {await page.GetByTestId("am-count").InnerTextAsync()} · Verktøy: {string.Join(", ", amTools)}");
            amTools.Should().Equal(Tools);
            await Shot(page, "c-common-02-all-modules.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "All Modules", problems);

            // 3. System Settings from the sidebar.
            await page.Locator("#nav-section-tt-common a.nav-link[href='admin/system-settings']").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("admin/system-settings"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await Assertions.Expect(page.Locator("main h1").First).ToBeVisibleAsync(new() { Timeout = 120000 });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await ExpectTechnicalTestingAsync(page, "admin/system-settings");
            output.WriteLine($"[{++step}] System Settings: «{(await page.Locator("main h1").First.InnerTextAsync()).Trim()}» · {page.Url}");
            await Shot(page, "c-common-03-system-settings.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "System Settings", problems);

            // 4. System Settings → Logging from the System Settings menu (2026-12-13: no sidebar row any more): the log levels, no tabs.
            await page.Locator(".ss-nav-item", new() { HasTextRegex = new Regex("^\\s*Logging\\s*$") }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(LevelsAddress, new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await Assertions.Expect(page.GetByTestId("ss-logging")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("logging-workspace")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.Locator(".ss-nav-item[aria-current=page]")).ToContainTextAsync("Logging");
            await ExpectTechnicalTestingAsync(page, "admin/system-settings");
            await Assertions.Expect(page.GetByTestId("lg-default-level")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.Locator("[data-testid=ss-logging] [role=tab]")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-testid=lg-live], [data-testid=lg-trace]")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("lg-store")).ToBeVisibleAsync();
            var areas = await page.GetByTestId("lg-area-row").CountAsync();
            output.WriteLine($"[{++step}] Logging (no tabs): default «{await page.GetByTestId("lg-default-level").InputValueAsync()}» · {areas} areas"
                + $" · stored {(await page.GetByTestId("lg-stored").CountAsync() > 0 ? await page.GetByTestId("lg-stored").InnerTextAsync() : "—")}");
            areas.Should().BeGreaterThan(0);
            await Shot(page, "c-common-04-logging-levels.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "Logging levels", problems);

            // 5. «Live log» → System Settings › Diagnostics › Live log; «Change log levels» goes back.
            await page.GetByTestId("ss-logging-live-link").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(LiveAddress, new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("ss-live-log")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("lg-live")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.Locator(".ss-nav-item[aria-current=page]")).ToContainTextAsync("Live log");
            await Assertions.Expect(page.Locator("[data-testid=lg-entries], [data-testid=lg-empty]").First).ToBeVisibleAsync(new() { Timeout = 60000 });
            await ExpectTechnicalTestingAsync(page, "admin/system-settings");
            output.WriteLine($"[{++step}] Live log (Diagnostics): {await page.GetByTestId("lg-entry").CountAsync()} entries shown · source «{await page.GetByTestId("lg-source").InnerTextAsync()}» · {page.Url}");
            await Shot(page, "c-common-05-live-log.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "Live log", problems);
            await page.GetByTestId("ss-live-log-levels-link").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(LevelsAddress, new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("lg-levels")).ToBeVisibleAsync(new() { Timeout = 60000 });
            output.WriteLine($"[{++step}] «Change log levels» → {page.Url}");

            // 6. The sidebar search finds each place by name; the unattended login trace is «Last run» below «Validate unattended login».
            // The search box is in the All Modules view (focused views such as Technical Testing have none), so the view is switched here.
            await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Value = "AllModules" });
            await Assertions.Expect(page.GetByTestId("nav-search")).ToBeVisibleAsync(new() { Timeout = 60000 });
            foreach (var (text, address) in new[] { ("Live log", LiveAddress), ("Unattended login trace", TraceAddress), ("Logging", LevelsAddress) })
            {
                var search = page.GetByTestId("nav-search");
                await search.FillAsync(text);
                var first = page.GetByTestId("nav-search-result").First;
                await Assertions.Expect(first).ToContainTextAsync(text, new() { Timeout = 30000 });
                await first.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(address, new() { Timeout = 60000 });
                output.WriteLine($"[{++step}] sidebar search «{text}» → {page.Url}");
                if (address == TraceAddress)
                {
                    await page.Locator("[data-testid=fa-profile-detail][data-ready=true]").WaitForAsync(new() { Timeout = 120000 });
                    await Assertions.Expect(page.GetByTestId("fa-unattended")).ToBeVisibleAsync(new() { Timeout = 120000 });
                    await ExpectLastRunAsync(page);
                    output.WriteLine($"    Last run: {(await page.GetByTestId("lg-trace-empty").CountAsync() > 0 ? "no run yet" : "a run is shown")}");
                    await Shot(page, "c-common-06-unattended-last-run.png");
                    await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "Unattended login last run", problems);
                }
            }

            // 7. Each address survives a reload; the old addresses redirect to where each part lives now.
            foreach (var (address, check) in new (string, Func<Task>)[]
            {
                (LoggingRoutes.LiveSection(), () => Assertions.Expect(page.GetByTestId("lg-live")).ToBeVisibleAsync(new() { Timeout = 120000 })),
                (LoggingRoutes.TraceSection(), () => ExpectLastRunAsync(page)),
            })
            {
                await page.GotoAsync(Url(address), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await check();
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await check();
                output.WriteLine($"[{++step}] {address} opens it; reload keeps it");
            }
            foreach (var (old, address, check) in new (string, Regex, Func<Task>)[]
            {
                ("logging?view=live", LiveAddress, () => Assertions.Expect(page.GetByTestId("lg-live")).ToBeVisibleAsync(new() { Timeout = 120000 })),
                ("logging?view=trace", TraceAddress, () => ExpectLastRunAsync(page)),
                ("logging", LevelsAddress, () => Assertions.Expect(page.GetByTestId("lg-levels")).ToBeVisibleAsync(new() { Timeout = 120000 })),
            })
            {
                await page.GotoAsync(Url(old), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page).ToHaveURLAsync(address, new() { Timeout = 120000 }); // the old address is redirected inside the app
                await check();
                output.WriteLine($"[{++step}] old /{old} redirects to {page.Url}");
            }

            // 7. A changed default level is stored (seen after a reload), then restored.
            await page.GotoAsync(LoggingUrl(), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var level = page.GetByTestId("lg-default-level");
            await Assertions.Expect(level).ToBeVisibleAsync(new() { Timeout = 120000 });
            var original = await level.InputValueAsync();
            var values = await level.Locator("option").EvaluateAllAsync<string[]>("os => os.map(o => o.value)");
            var changed = values.First(v => v != original && v is "Debug" or "Warning" or "Information");
            await level.SelectOptionAsync(changed);
            await Assertions.Expect(page.GetByTestId("lg-save")).ToBeEnabledAsync();
            await page.GetByTestId("lg-save").ClickAsync();
            restoreLevel = original;
            await Assertions.Expect(page.GetByTestId("lg-levels-saved")).ToBeVisibleAsync(new() { Timeout = 60000 });
            output.WriteLine($"[{++step}] Default level {original} → {changed}: «{await page.GetByTestId("lg-levels-saved").InnerTextAsync()}»");
            await Shot(page, "c-common-07-logging-saved.png");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("lg-default-level")).ToHaveValueAsync(changed, new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("lg-save")).ToBeDisabledAsync();
            output.WriteLine($"    after reload: «{changed}» (stored)");
            await page.GetByTestId("lg-default-level").SelectOptionAsync(original);
            await page.GetByTestId("lg-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("lg-levels-saved")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("lg-default-level")).ToHaveValueAsync(original, new() { Timeout = 120000 });
            restoreLevel = null;
            output.WriteLine($"    restored to «{original}» (after reload)");

            pageErrors.Should().BeEmpty();
            problems.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-common-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url + (problems.Count > 0 ? " · problems: " + string.Join(" || ", problems) : "") + (pageErrors.Count > 0 ? " · page errors: " + string.Join(" || ", pageErrors) : ""));
            throw;
        }
        finally
        {
            try
            {
                if (restoreLevel is not null)
                {
                    await page.GotoAsync(LoggingUrl(), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await page.GetByTestId("lg-default-level").SelectOptionAsync(restoreLevel);
                    await page.GetByTestId("lg-save").ClickAsync();
                }
                await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Manual Testing" });
            }
            catch (PlaywrightException) { }
            await page.CloseAsync();
        }
    }
}
