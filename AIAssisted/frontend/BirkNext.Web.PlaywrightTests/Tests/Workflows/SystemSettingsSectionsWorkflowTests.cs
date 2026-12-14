using BirkNext.Web.PlaywrightTests.Fixtures;
using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// Read-only smoke of System Settings: every section in the menu (DocumentationCatalog.SettingsGroups) opened by its address, and every Target
/// Environments tab (?section=target-environments&amp;tab=…): the menu marks it, the content names it, no page error, and no horizontal scroll at
/// 1440 px and at 390 px. The retired «authentication» section opens Target Environments → Authentication; an unknown section opens General.
/// The only interaction is the menu search (filter, then cleared): no setting is changed.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class SystemSettingsSectionsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string query) => $"{BrowserTestServers.FrontendUrl}/admin/system-settings?{query}";

    /// <summary>A «**/path?query» address as an anchored pattern for ToHaveURLAsync (Playwright 1.48 has no glob there): the path and query exactly.</summary>
    private static System.Text.RegularExpressions.Regex GlobUrl(string glob) =>
        new("/" + System.Text.RegularExpressions.Regex.Escape(glob.StartsWith("**/", StringComparison.Ordinal) ? glob[3..] : glob) + "$");

    /// <summary>The heading a section's content shows: its menu label, except where the section opens on its own first tab.</summary>
    private static string HeadingOf(string id, string label) => id switch
    {
        "logging" => "Log levels",                                // Logging holds the «Log levels» card (2026-12-13: no tabs)
        "manual-testing" => "Manual Testing · Testoversikt",      // 2026-12-14: Test Planning opens on its «Manual dashboard» tab, headed «Manual Testing · Testoversikt»
        "platform" => "Azure DevOps",
        _ => label,
    };

    private static async Task<string> ActiveNavAsync(IPage page)
    {
        var active = page.Locator(".ss-nav-item[aria-current=page]");
        await active.WaitForAsync(new() { Timeout = 120000 });
        return (await active.InnerTextAsync()).Trim();
    }

    /// <summary>Checks the current page at 1440 and at 390 px; returns the observed widths.</summary>
    private static async Task<string> NoHorizontalScrollBothWidthsAsync(IPage page, JourneySteps steps)
    {
        await page.SetViewportSizeAsync(1440, 900);
        var wide = await steps.NoHorizontalScrollAsync();
        var wideWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        await page.SetViewportSizeAsync(390, 844);
        await page.WaitForTimeoutAsync(300);
        var narrow = await steps.NoHorizontalScrollAsync();
        var narrowWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        var culprits = narrow ? "" : await OverflowingElementsAsync(page);
        await page.SetViewportSizeAsync(1440, 900);
        wide.Should().BeTrue($"no horizontal scroll at 1440 px (scrollWidth {wideWidth})");
        narrow.Should().BeTrue($"no horizontal scroll at 390 px (scrollWidth {narrowWidth}; past the right edge: {culprits})");
        return $"scrollWidth 1440→{wideWidth}, 390→{narrowWidth}";
    }

    /// <summary>The innermost elements that reach past the viewport's right edge (tag, test id or class, width), so a failure names its cause.</summary>
    private static Task<string> OverflowingElementsAsync(IPage page) => page.EvaluateAsync<string>("""
        () => {
            const w = window.innerWidth + 1;
            const out = [...document.querySelectorAll('body *')].filter(e => e.getBoundingClientRect().right > w && ![...e.children].some(c => c.getBoundingClientRect().right > w));
            return out.slice(0, 6).map(e => `${e.tagName.toLowerCase()}${e.dataset.testid ? '[' + e.dataset.testid + ']' : e.className ? '.' + String(e.className).split(' ')[0] : ''} ${Math.round(e.getBoundingClientRect().width)}px`).join(', ') || 'none found';
        }
        """);

    /// <summary>A section whose card loads its own data is measured once it has loaded (before, the 390 px check raced the Specification format
    /// card: measured while «Reading the settings …», it passed; measured after, the application select and the «Active format» pill could
    /// make the page 401 px wide).</summary>
    private static string? LoadedMarker(string id) => id switch
    {
        "specification-format" => "[data-testid=sfx-application], [data-testid=sfx-empty], [data-testid=sfx-retry]",
        "translation" => "[data-testid=trx-settings], [data-testid=trx-retry]",
        _ => null,
    };

    /// <summary>
    /// 2026-12-13 (System Settings froze after builds rewrote the files the open tab was served from): the build this tab booted with is the boot
    /// manifest's hash. A rebuilt BirkNext (simulated: the served blazor.boot.json carries another hash, for this page only) is announced once with
    /// a Reload, never reloaded by itself, and Reload starts the new build (the notice is gone). A start that fails because the files changed while
    /// loading (an assembly that does not match the manifest) shows a plain «rebuilt while loading — reload», never an endless spinner.
    /// </summary>
    [BrowserFact]
    public async Task A_rebuilt_BirkNext_offers_a_reload_and_a_start_against_mixed_files_says_so()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "ss-build").Attach();
        const string rebuilt = "sha256-rebuilt-by-the-workflow-test";
        var serveRebuilt = false;
        await page.RouteAsync("**/_framework/blazor.boot.json", async route =>
        {
            if (!serveRebuilt) { await route.ContinueAsync(); return; }
            var response = await route.FetchAsync();
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
            manifest["resources"]!["hash"] = rebuilt;
            await route.FulfillAsync(new() { Response = response, Body = manifest.ToJsonString(), ContentType = "application/json" });
        });
        async Task<(string? Running, string? Served)> IdsAsync()
        {
            var ids = await page.EvaluateAsync<System.Text.Json.JsonElement>("() => window.birknextBuild.check()");
            return (ids.GetProperty("running").GetString(), ids.GetProperty("served").GetString());
        }
        try
        {
            await steps.RunAsync("Feature visibility opens; the tab knows the build it booted with", async () =>
            {
                await page.GotoAsync(Url("section=feature-visibility"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator(".ss-content").WaitForAsync(new() { Timeout = 120000 });
                var (running, served) = await IdsAsync();
                running.Should().StartWith("sha256-", "captured while Blazor loaded the boot manifest");
                served.Should().Be(running);
                await Assertions.Expect(page.GetByTestId("build-update-notice")).ToHaveCountAsync(0);
                return $"running = served = {running}; no notice";
            });

            await steps.RunAsync("The server now serves another build: «BirkNext was updated» with Reload, once", async () =>
            {
                serveRebuilt = true;
                await page.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))"); // the focus check (the minute poll does the same)
                var notice = page.GetByTestId("build-update-notice");
                await Assertions.Expect(notice).ToBeVisibleAsync(new() { Timeout = 30000 });
                await Assertions.Expect(notice).ToHaveAttributeAsync("data-build", rebuilt);
                await Assertions.Expect(notice).ToContainTextAsync("BirkNext was updated");
                await Assertions.Expect(notice.GetByTestId("build-update-reload")).ToBeVisibleAsync();
                await Assertions.Expect(page.GetByTestId("build-update-notice")).ToHaveCountAsync(1);
                page.Url.Should().Contain("section=feature-visibility", "nothing reloads by itself");
                return "notice shown for the new build, with Reload; the page stayed where it was";
            });

            await steps.RunAsync("Reload starts the new build and the notice is gone", async () =>
            {
                await page.GetByTestId("build-update-reload").ClickAsync();
                await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
                await page.Locator(".ss-content").WaitForAsync(new() { Timeout = 120000 });
                var (running, served) = await IdsAsync();
                running.Should().Be(rebuilt, "the reloaded tab booted with the new manifest");
                served.Should().Be(rebuilt);
                await page.EvaluateAsync("() => window.dispatchEvent(new Event('focus'))");
                await page.WaitForTimeoutAsync(1000);
                await Assertions.Expect(page.GetByTestId("build-update-notice")).ToHaveCountAsync(0);
                page.Url.Should().Contain("section=feature-visibility");
                return $"after Reload running = served = {running}; no notice";
            });

            await steps.RunAsync("A start against files from another build says «rebuilt while loading — reload»", async () =>
            {
                // Its own page (not this journey's): the failed start is the expected outcome here. The manifest names another BirkNext.Web
                // than the one served — what a build rewriting the files while the tab loads produces — so the browser refuses the assembly.
                var mixed = await _fixture.Context.NewPageAsync();
                try
                {
                    await mixed.RouteAsync("**/_framework/blazor.boot.json", async route =>
                    {
                        var response = await route.FetchAsync();
                        var manifest = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!;
                        var assemblies = manifest["resources"]!["assembly"]!.AsObject();
                        var web = assemblies.Select(a => a.Key).First(k => k.StartsWith("BirkNext.Web.", StringComparison.Ordinal));
                        assemblies[web] = "sha256-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
                        manifest["resources"]!["hash"] = "sha256-mixed-build";
                        await route.FulfillAsync(new() { Response = response, Body = manifest.ToJsonString(), ContentType = "application/json" });
                    });
                    await mixed.GotoAsync(Url("section=feature-visibility"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    var error = mixed.Locator("#blazor-error-ui");
                    await Assertions.Expect(error).ToBeVisibleAsync(new() { Timeout = 60000 });
                    await Assertions.Expect(error).ToContainTextAsync("BirkNext was rebuilt while loading");
                    await Assertions.Expect(error.Locator("a.reload")).ToBeVisibleAsync();
                    await mixed.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ss-build-mixed-start.png"), FullPage = true });
                    return $"error bar: «{(await error.InnerTextAsync()).Split('\n')[0].Trim()}»";
                }
                finally { await mixed.CloseAsync(); }
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    [BrowserFact]
    public async Task Every_System_Settings_section_and_Target_Environments_tab_opens_by_address()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "ss").Attach();
        try
        {
            foreach (var item in DocumentationCatalog.SettingsGroups.SelectMany(g => g.Items))
            {
                await steps.RunAsync($"Section {item.Id}", async () =>
                {
                    await page.GotoAsync(Url($"section={item.Id}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await page.Locator(".ss-content").WaitForAsync(new() { Timeout = 120000 });
                    var nav = await ActiveNavAsync(page);
                    // A developer-only section is shown only on a Development host (the test servers are not one): elsewhere its address
                    // opens General, like an unknown section (2026-12-11: before, a blank page with no menu item active).
                    var developerOnlyHidden = item.DeveloperOnly && nav == "General";
                    nav.Should().StartWith(developerOnlyHidden ? "General" : item.Label, "the menu marks the opened section");
                    page.Url.Should().Contain($"section={item.Id}");
                    var content = page.Locator(".ss-content");
                    var heading = developerOnlyHidden ? "General" : HeadingOf(item.Id, item.Label);
                    await Assertions.Expect(content).ToContainTextAsync(heading, new() { IgnoreCase = true, Timeout = 60000 });
                    if (!developerOnlyHidden && LoadedMarker(item.Id) is { } loaded) await page.Locator(loaded).First.WaitForAsync(new() { Timeout = 60000 });
                    var widths = await NoHorizontalScrollBothWidthsAsync(page, steps);
                    return $"menu «{nav}»; content shows «{heading}»{(developerOnlyHidden ? " (developer-only section outside Development → General)" : "")}; {widths}";
                });
            }

            foreach (var tab in DocumentationCatalog.TargetEnvironmentTabDefinitions)
            {
                await steps.RunAsync($"Target Environments tab {tab.Key}", async () =>
                {
                    await page.GotoAsync(Url($"section=target-environments&tab={tab.Key}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await page.Locator("[data-testid=fa-profile-detail][data-ready=true]").WaitForAsync(new() { Timeout = 120000 });
                    var selected = page.Locator($".fa-section-tabs [data-key='{tab.Key}']");
                    await Assertions.Expect(selected).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 30000 });
                    await Assertions.Expect(selected).ToContainTextAsync(tab.Label);
                    // 2026-12-13 framed tab groups: exactly one group is marked, and it is the one holding the selected tab.
                    var activeGroup = page.Locator(".fa-section-tabs [data-testid=te-tab-group][data-active=true]");
                    await Assertions.Expect(activeGroup).ToHaveCountAsync(1);
                    await Assertions.Expect(activeGroup.Locator($"[data-key='{tab.Key}']")).ToHaveCountAsync(1);
                    var groupName = await activeGroup.GetAttributeAsync("data-group");
                    (await ActiveNavAsync(page)).Should().StartWith("Target Environments");
                    var widths = await NoHorizontalScrollBothWidthsAsync(page, steps);
                    if (tab.Key is "auth" or "performance")
                    {
                        var tabs = page.Locator(".fa-section-tabs");
                        await tabs.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, $"ss-te-tab-groups-{tab.Key}-1440.png") });
                        await page.SetViewportSizeAsync(390, 844);
                        await page.WaitForTimeoutAsync(300);
                        await tabs.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, $"ss-te-tab-groups-{tab.Key}-390.png") });
                        await page.SetViewportSizeAsync(1440, 900);
                    }
                    return $"tab «{tab.Label}» selected in group «{groupName}»; {widths}";
                });
            }

            await steps.RunAsync("Target Environments tabs: click and arrow keys move across groups", async () =>
            {
                await page.GotoAsync(Url("section=target-environments&tab=auth"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=fa-profile-detail][data-ready=true]").WaitForAsync(new() { Timeout = 120000 });
                var activeGroup = page.Locator(".fa-section-tabs [data-testid=te-tab-group][data-active=true]");
                await Assertions.Expect(activeGroup).ToHaveAttributeAsync("data-group", "General");
                await page.Locator(".fa-section-tabs [data-key='auth']").FocusAsync();
                await page.Keyboard.PressAsync("ArrowRight");
                await Assertions.Expect(page.Locator(".fa-section-tabs [data-key='endpoint']")).ToHaveAttributeAsync("aria-selected", "true");
                await Assertions.Expect(page.Locator(".fa-section-tabs [data-key='endpoint']")).ToBeFocusedAsync();
                await Assertions.Expect(activeGroup).ToHaveAttributeAsync("data-group", "Discovery");
                await page.Locator(".fa-section-tabs [data-key='integrations']").ClickAsync();
                await Assertions.Expect(activeGroup).ToHaveAttributeAsync("data-group", "Systems & integrations");
                await Assertions.Expect(page.Locator("#target-section-panel")).ToHaveAttributeAsync("aria-labelledby", "target-tab-integrations");
                return "auth (General) → ArrowRight → endpoint (Discovery, focused) → click → integrations (Systems & integrations)";
            });

            // 2026-12-13 (user-approved split of Logging): Logging has no tabs any more; every old Logging address opens where its part lives now —
            // live → Diagnostics → Live log, trace → the unattended login's «Last run», levels (or none) → Logging.
            const string live = "**/admin/system-settings?section=live-log", trace = "**/admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace";
            foreach (var (old, expected, testId) in new[]
            {
                ("admin/system-settings?section=logging&tab=live", live, "lg-live"),
                ("admin/system-settings?section=logging&tab=trace", trace, "ba-last-run"),
                ("admin/system-settings?section=logging&tab=levels", "**/admin/system-settings?section=logging&tab=levels", "lg-levels"),
                ("logging?view=live", live, "lg-live"),
                ("logging?tab=live", live, "lg-live"),
                ("logging?view=trace", trace, "ba-last-run"),
                ("logging?tab=trace", trace, "ba-last-run"),
                ("logging?view=levels", "**/admin/system-settings?section=logging", "lg-levels"),
                ("logging", "**/admin/system-settings?section=logging", "lg-levels"),
            })
            {
                await steps.RunAsync($"Old address /{old}", async () =>
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{old}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page).ToHaveURLAsync(GlobUrl(expected), new() { Timeout = 120000 });
                    await Assertions.Expect(page.GetByTestId(testId)).ToBeVisibleAsync(new() { Timeout = 120000 });
                    if (testId == "ba-last-run") await Assertions.Expect(page.GetByTestId(testId)).ToHaveAttributeAsync("open", new System.Text.RegularExpressions.Regex(".*"), new() { Timeout = 60000 });
                    var nav = await ActiveNavAsync(page);
                    nav.Should().StartWith(testId switch { "lg-live" => "Live log", "ba-last-run" => "Target Environments", _ => "Logging" });
                    await Assertions.Expect(page.Locator("[data-testid^=lg-tab-]")).ToHaveCountAsync(0);
                    return $"→ {page.Url.Replace(BrowserTestServers.FrontendUrl, "")}; menu «{nav}»; {testId} visible";
                });
            }

            await steps.RunAsync("Retired section=authentication opens Target Environments → Authentication", async () =>
            {
                await page.GotoAsync(Url("section=authentication"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/admin/system-settings\?section=target-environments&tab=auth$"), new() { Timeout = 60000 });
                await page.Locator("[data-testid=fa-profile-detail][data-ready=true]").WaitForAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator(".fa-section-tabs [data-key='auth']")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 30000 });
                return "redirected to section=target-environments&tab=auth; Authentication tab selected";
            });

            await steps.RunAsync("Unknown section opens General", async () =>
            {
                await page.GotoAsync(Url("section=no-such-section"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                (await ActiveNavAsync(page)).Should().Be("General");
                await Assertions.Expect(page.GetByTestId("ss-general")).ToBeVisibleAsync(new() { Timeout = 60000 });
                return "menu «General» active; ss-general visible";
            });

            await steps.RunAsync("Menu search filters the sections and clearing restores them (changes no setting)", async () =>
            {
                await page.GotoAsync(Url("section=general"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await ActiveNavAsync(page);
                var all = await page.Locator(".ss-nav-item").CountAsync();
                var search = page.Locator(".ss-nav-search-input");
                await search.FillAsync("Logging");
                await Assertions.Expect(page.Locator(".ss-nav-item")).ToHaveCountAsync(1, new() { Timeout = 10000 });
                await Assertions.Expect(page.Locator(".ss-nav-item")).ToContainTextAsync("Logging");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ss-nav-search-filtered.png"), FullPage = true });
                await search.FillAsync("");
                await Assertions.Expect(page.Locator(".ss-nav-item")).ToHaveCountAsync(all, new() { Timeout = 10000 });
                return $"{all} menu items → 1 («Logging») → {all} after clearing";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
