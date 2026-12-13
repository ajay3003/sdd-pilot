using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-13 (user: «This page also needs an overhaul like System Diagnostics… maybe Frontend Testing Capabilities can have a similar
/// UI?»): System Settings › Frontend Testing Capabilities in a real browser. The headline agrees with the count tags and the row statuses;
/// groups are full width, open only with a problem; in every row the name, value and status never overlap (bounding boxes) at 1440 and at
/// 390 px; no horizontal scroll; «Refresh local capabilities» sits beside the summary; the browser automation diagnostic is last and closed.
/// Screenshots at both widths. Read-only: nothing is refreshed, switched or run.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class FrontendCapabilitiesWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url => $"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=frontend-quality-engines";

    /// <summary>Rows whose name, value and status boxes intersect (empty = none). Only rendered (open) rows have a size.</summary>
    private static Task<string[]> OverlapsAsync(IPage page) => page.EvaluateAsync<string[]>("""
        () => [...document.querySelectorAll('[data-testid=ftc] .ui-check-row')].flatMap(row => {
            const a = row.querySelector('.ui-check-row-name')?.getBoundingClientRect();
            const b = row.querySelector('.ui-check-row-value')?.getBoundingClientRect();
            const s = row.querySelector('.ui-check-row-status')?.getBoundingClientRect();
            const hit = (x, y) => x && y && x.width > 0 && y.width > 0 && x.left < y.right - 0.5 && y.left < x.right - 0.5 && x.top < y.bottom - 0.5 && y.top < x.bottom - 0.5;
            const name = row.querySelector('.ui-check-row-label')?.textContent?.trim();
            return [hit(a, b) ? `${name}: name/value` : null, hit(b, s) ? `${name}: value/status` : null, hit(a, s) ? `${name}: name/status` : null].filter(Boolean);
        })
        """);

    /// <summary>Opens every capability group so each row is measured.</summary>
    private static async Task OpenAllGroupsAsync(IPage page)
    {
        var groups = page.Locator("[data-testid=ftc-group]");
        for (var i = 0; i < await groups.CountAsync(); i++)
        {
            var g = groups.Nth(i);
            if (await g.GetAttributeAsync("open") is null) await g.Locator("[data-testid=ftc-group-summary]").ClickAsync();
            await Assertions.Expect(g).ToHaveAttributeAsync("open", "", new() { Timeout = 10000 });
        }
    }

    private static int Leading(string text) => Regex.Match(text, @"^\d+") is { Success: true } m ? int.Parse(m.Value) : 0;

    [BrowserFact]
    public async Task Frontend_testing_capabilities_reads_like_diagnostics_without_overlap_or_horizontal_scroll()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "ftc").Attach();
        try
        {
            await steps.RunAsync("The headline agrees with the count tags and the rows", async () =>
            {
                await page.GotoAsync(Url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=ftc]").WaitForAsync(new() { Timeout = 120000 });
                // Lighthouse readiness starts Node and Chromium (~17 s with the runner installed).
                await Assertions.Expect(page.Locator("[data-testid=ftc-headline]")).Not.ToContainTextAsync("Checking local capabilities", new() { Timeout = 120000 });
                var headline = (await page.Locator("[data-testid=ftc-headline]").InnerTextAsync()).Trim();
                var summaryStatus = await page.Locator("[data-testid=ftc-summary]").GetAttributeAsync("data-status");

                var available = Leading(await page.Locator("[data-testid=ftc-count-available]").InnerTextAsync());
                var green = await page.Locator("[data-testid=ftc-capability][data-status=Passed]").CountAsync();
                var warnings = await page.Locator("[data-testid=ftc-capability][data-status=Warning]").CountAsync();
                var failed = await page.Locator("[data-testid=ftc-capability][data-status=Failed]").CountAsync();
                var notConfigured = await page.Locator("[data-testid=ftc-count-not-configured]").CountAsync() > 0
                    ? Leading(await page.Locator("[data-testid=ftc-count-not-configured]").InnerTextAsync()) : 0;
                available.Should().Be(green + notConfigured, "the «available» tag counts the green rows plus those only qualified by the target");
                if (warnings == 0 && failed == 0 && await page.Locator("[data-testid=ftc-capability][data-status=Unavailable]").CountAsync() == 0)
                {
                    headline.Should().StartWith("All ").And.Contain("local capabilities available");
                    summaryStatus.Should().Be("Passed");
                }
                else
                {
                    headline.Should().MatchRegex($"^{available} of \\d+ local capabilities available — ");
                    if (warnings > 0) headline.Should().Contain("setup");
                    if (failed > 0) { headline.Should().Contain("unavailable"); summaryStatus.Should().Be("Failed"); }
                }
                var perTarget = await page.Locator("[data-testid=ftc-capability][data-capability=authenticated], [data-testid=ftc-capability][data-capability=companion]").CountAsync();
                if (perTarget > 0) headline.Should().Contain($"{perTarget} set up per target");

                // Refresh sits with the summary, not on its own at the far right of the card.
                var summary = await page.Locator("[data-testid=ftc-summary] .ui-status-summary-text").BoundingBoxAsync();
                var refresh = await page.Locator("[data-testid=ftc-refresh]").BoundingBoxAsync();
                (refresh!.X >= summary!.X - 0.5 && refresh.X + refresh.Width <= summary.X + summary.Width + 0.5).Should().BeTrue("Refresh is inside the summary text column");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ftc-after-1440.png"), FullPage = true });
                return $"«{headline}» ({summaryStatus}); {green} green, {warnings} needs setup, {failed} unavailable, {notConfigured} not configured for the target";
            });

            await steps.RunAsync("Groups are full width; open only with a problem", async () =>
            {
                var groups = page.Locator("[data-testid=ftc-group]");
                var count = await groups.CountAsync();
                count.Should().BeGreaterThan(3);
                var card = await page.Locator("[data-testid=ftc]").BoundingBoxAsync();
                var wrong = new List<string>();
                for (var i = 0; i < count; i++)
                {
                    var g = groups.Nth(i);
                    var name = await g.GetAttributeAsync("data-group");
                    var box = await g.BoundingBoxAsync();
                    var status = await g.GetAttributeAsync("data-status");
                    var open = await g.GetAttributeAsync("open") is not null;
                    if (box!.Width < card!.Width * 0.8) wrong.Add($"{name} is {box.Width:0}px of {card.Width:0}px");
                    if (status is "Passed" or "Info" or "NotRun" && open) wrong.Add($"{name} ({status}) is open");
                    if (status is "Failed" or "Warning" or "Unavailable" && !open) wrong.Add($"{name} ({status}) is closed");
                }
                wrong.Should().BeEmpty();
                return (await StableRender.AssertStableAsync(page, "Frontend Testing Capabilities after load")).ToString();
            });

            await steps.RunAsync("No overlap and no horizontal scroll at 1440 and 390 px", async () =>
            {
                await OpenAllGroupsAsync(page);
                var wide = await OverlapsAsync(page);
                var wideNoScroll = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ftc-groups-open-1440.png"), FullPage = true });
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await OverlapsAsync(page);
                var narrowNoScroll = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ftc-groups-open-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeEmpty("nothing overlaps at 1440 px");
                narrow.Should().BeEmpty("nothing overlaps at 390 px");
                wideNoScroll.Should().BeTrue("no horizontal scroll at 1440 px");
                narrowNoScroll.Should().BeTrue("no horizontal scroll at 390 px");
                return $"{await page.Locator("[data-testid=ftc] .ui-check-row").CountAsync()} rows, no overlap at 1440/390, no horizontal scroll";
            });

            await steps.RunAsync("The developer diagnostic is last and closed", async () =>
            {
                var developer = page.Locator("[data-testid=ftc-developer-diagnostic]");
                (await developer.GetAttributeAsync("open")).Should().BeNull("the separate tool starts closed");
                var last = await page.EvaluateAsync<bool>("""
                    () => { const d = document.querySelector('[data-testid=ftc-developer-diagnostic]');
                            return d.parentElement.lastElementChild === d
                                && [...document.querySelectorAll('[data-testid=ftc-group], [data-testid=ftc-how-to-read], [data-testid=ftc-technical]')]
                                     .every(x => x.compareDocumentPosition(d) & Node.DOCUMENT_POSITION_FOLLOWING); }
                    """);
                last.Should().BeTrue("the developer diagnostic comes after every group, How to read and Technical details");
                await page.Locator("[data-testid=ftc-developer-diagnostic-summary]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=browser-automation-diagnostic]")).ToBeVisibleAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var noScroll = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ftc-developer-diagnostic-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "ftc-developer-diagnostic-1440.png"), FullPage = true });
                noScroll.Should().BeTrue("no horizontal scroll at 390 px with the diagnostic open");
                return "closed by default, last, opens without horizontal scroll (not run)";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
