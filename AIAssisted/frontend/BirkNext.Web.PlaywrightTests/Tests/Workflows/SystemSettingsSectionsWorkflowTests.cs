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
        await page.SetViewportSizeAsync(1440, 900);
        wide.Should().BeTrue($"no horizontal scroll at 1440 px (scrollWidth {wideWidth})");
        narrow.Should().BeTrue($"no horizontal scroll at 390 px (scrollWidth {narrowWidth})");
        return $"scrollWidth 1440→{wideWidth}, 390→{narrowWidth}";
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
                    string nav;
                    if (item.DeveloperOnly && await page.Locator(".ss-nav-item[aria-current=page]").CountAsync() == 0)
                    {
                        // Developer-only: the menu item is hidden outside developer diagnostics; the address must still not break the page.
                        await page.WaitForTimeoutAsync(1500);
                        nav = "(developer-only, no menu item shown)";
                    }
                    else
                    {
                        nav = await ActiveNavAsync(page);
                        nav.Should().StartWith(item.Label, "the menu marks the opened section");
                    }
                    page.Url.Should().Contain($"section={item.Id}");
                    var content = page.Locator(".ss-content");
                    await Assertions.Expect(content).ToContainTextAsync(item.Label.Replace(" (Change Traceability)", ""), new() { IgnoreCase = true, Timeout = 60000 });
                    var widths = await NoHorizontalScrollBothWidthsAsync(page, steps);
                    return $"menu «{nav}»; content names «{item.Label}»; {widths}";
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
                    (await ActiveNavAsync(page)).Should().StartWith("Target Environments");
                    var widths = await NoHorizontalScrollBothWidthsAsync(page, steps);
                    return $"tab «{tab.Label}» selected; {widths}";
                });
            }

            await steps.RunAsync("Retired section=authentication opens Target Environments → Authentication", async () =>
            {
                await page.GotoAsync(Url("section=authentication"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.WaitForURLAsync("**/admin/system-settings?section=target-environments&tab=auth", new() { Timeout = 60000 });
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
