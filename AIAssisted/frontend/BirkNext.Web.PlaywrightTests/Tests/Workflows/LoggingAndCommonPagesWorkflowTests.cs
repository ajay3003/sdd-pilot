using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 Technical Testing journey C (common pages): from the Technical Testing sidebar, Verktøy lists the six tools in order and Felles opens
/// All Modules (its Verktøy section lists the same six tools in the same order) and System Settings; each loads without a page error
/// and the sidebar keeps Technical Testing. 2026-12-13: Logging is System Settings → Logging (no sidebar row): opened from the System Settings
/// menu, Log levels, Live log and Unattended login trace by tab (each kept in the address, &amp;tab=) and by address, a reload keeps a linked view,
/// the old /logging?view= address redirects to the same section and tab, and a changed level is stored (seen after a reload) and then restored.
/// No horizontal scroll at 390 px.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class LoggingAndCommonPagesWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly string[] Tools = ["api-quality-review", "integration-quality-review", "frontend-quality-review", "performance-test-review", "pipeline-review", "dependency-review"];
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";
    private static string LoggingUrl(string tab) => Url($"admin/system-settings?section=logging&tab={tab}");
    private static Regex LoggingAddress(string tab) => new($"admin/system-settings\\?section=logging&tab={tab}$");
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
            // 1. The Technical Testing workspace: Verktøy lists the six tools in order; Felles has All Modules and System Settings (no Logging row).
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
            tools.Should().Equal(Tools);
            common.Should().Equal("all-modules", "admin/system-settings");
            (await page.Locator("nav a.nav-link[href='logging']").CountAsync()).Should().Be(0, "Logging has no sidebar row any more");
            await page.Locator("nav").First.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-common-01-sidebar.png") });

            // 2. All Modules from the sidebar: its Verktøy section is the same six tools in the same order.
            await page.Locator("#nav-section-tt-common a.nav-link[href='all-modules']").ClickAsync();
            await page.WaitForURLAsync("**/all-modules", new() { Timeout = 60000 });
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
            await page.WaitForURLAsync(new Regex("admin/system-settings"), new() { Timeout = 60000 });
            await Assertions.Expect(page.Locator("main h1").First).ToBeVisibleAsync(new() { Timeout = 120000 });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await ExpectTechnicalTestingAsync(page, "admin/system-settings");
            output.WriteLine($"[{++step}] System Settings: «{(await page.Locator("main h1").First.InnerTextAsync()).Trim()}» · {page.Url}");
            await Shot(page, "c-common-03-system-settings.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "System Settings", problems);

            // 4. System Settings → Logging from the System Settings menu (2026-12-13: no sidebar row any more): Log levels first.
            await page.Locator(".ss-nav-item", new() { HasTextRegex = new Regex("^\\s*Logging\\s*$") }).ClickAsync();
            await page.WaitForURLAsync(new Regex("admin/system-settings\\?section=logging"), new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("ss-logging")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("logging-workspace")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.Locator(".ss-nav-item[aria-current=page]")).ToContainTextAsync("Logging");
            await ExpectTechnicalTestingAsync(page, "admin/system-settings");
            await Assertions.Expect(page.GetByTestId("lg-tab-levels")).ToHaveAttributeAsync("aria-selected", "true");
            await Assertions.Expect(page.GetByTestId("lg-default-level")).ToBeVisibleAsync(new() { Timeout = 60000 });
            var areas = await page.GetByTestId("lg-area-row").CountAsync();
            output.WriteLine($"[{++step}] Logging → Log levels: default «{await page.GetByTestId("lg-default-level").InputValueAsync()}» · {areas} areas"
                + $" · stored {(await page.GetByTestId("lg-stored").CountAsync() > 0 ? await page.GetByTestId("lg-stored").InnerTextAsync() : "—")}");
            areas.Should().BeGreaterThan(0);
            await Shot(page, "c-common-04-logging-levels.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "Logging levels", problems);

            // 5. Live log and Unattended login trace by tab; each tab is kept in the address (&tab=).
            await page.GetByTestId("lg-tab-live").ClickAsync();
            await Assertions.Expect(page.GetByTestId("lg-live")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page).ToHaveURLAsync(LoggingAddress("live"), new() { Timeout = 30000 });
            await Assertions.Expect(page.Locator("[data-testid=lg-entries], [data-testid=lg-empty]").First).ToBeVisibleAsync(new() { Timeout = 60000 });
            output.WriteLine($"[{++step}] Live log: {await page.GetByTestId("lg-entry").CountAsync()} entries shown · source «{await page.GetByTestId("lg-source").InnerTextAsync()}»");
            await Shot(page, "c-common-05-logging-live.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "Logging live", problems);
            await page.GetByTestId("lg-tab-trace").ClickAsync();
            await Assertions.Expect(page.GetByTestId("lg-trace")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page).ToHaveURLAsync(LoggingAddress("trace"), new() { Timeout = 30000 });
            await Assertions.Expect(page.Locator("[data-testid=lg-trace-lines], [data-testid=lg-trace-empty]").First).ToBeVisibleAsync(new() { Timeout = 60000 });
            output.WriteLine($"[{++step}] Unattended login trace: {(await page.GetByTestId("lg-trace-empty").CountAsync() > 0 ? "no run yet" : "a run is shown")} · {page.Url}");
            await Shot(page, "c-common-06-logging-trace.png");
            await IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, "Logging trace", problems);
            await page.GetByTestId("lg-tab-levels").ClickAsync();
            await Assertions.Expect(page.GetByTestId("lg-levels")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page).ToHaveURLAsync(LoggingAddress("levels"), new() { Timeout = 30000 });
            output.WriteLine($"[{++step}] Back to Log levels by tab · {page.Url}");

            // 6. The address opens a view and a reload keeps it; the old /logging?view= address redirects to the same section and tab.
            foreach (var key in new[] { "live", "trace" })
            {
                await page.GotoAsync(LoggingUrl(key), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId($"lg-tab-{key}")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId($"lg-{key}")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId($"lg-{key}")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await ExpectTechnicalTestingAsync(page, "admin/system-settings");
                output.WriteLine($"[{++step}] &tab={key} opens it; reload keeps it");

                await page.GotoAsync(Url($"logging?view={key}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.WaitForURLAsync(LoggingAddress(key), new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId($"lg-tab-{key}")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId($"lg-{key}")).ToBeVisibleAsync(new() { Timeout = 60000 });
                output.WriteLine($"[{++step}] old /logging?view={key} redirects to {page.Url}");
            }
            await page.GotoAsync(Url("logging"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForURLAsync(LoggingAddress("levels"), new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("lg-levels")).ToBeVisibleAsync(new() { Timeout = 60000 });
            output.WriteLine($"[{++step}] old /logging redirects to {page.Url}");

            // 7. A changed default level is stored (seen after a reload), then restored.
            await page.GotoAsync(LoggingUrl("levels"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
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
                    await page.GotoAsync(LoggingUrl("levels"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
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
