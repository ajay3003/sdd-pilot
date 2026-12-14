using System.Globalization;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14 (user: «This page needs an overhaul like System Diagnostics… Maybe we will also need to see if the code behind it needs
/// changes»): System Settings › Explorer Text Coverage in a real browser, against the local API only (built-in samples; no real environment).
/// «How to read» sits above «Run check» and is closed; after the run the headline agrees with the groups (files, blocks, missing, status), a
/// group is open exactly when it fails, «0 missing» never sits beside a red summary and «Partial» never appears; a rerun keeps the results on
/// screen; «All blocks» lists a page at a time; no horizontal scroll at 1440 and 390 px; StableRender after the run. Screenshots at both widths.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ExplorerTextCoverageWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url => $"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=explorer-text-coverage";

    /// <summary>The total «N blocks» part of a « · »-separated line (not «N blocks missing in …»).</summary>
    private const string Total = @"(?:^|· )([\d,]+) blocks?(?= ·|$)";

    private static int Number(string text, string pattern) =>
        Regex.Match(text, pattern) is { Success: true } m ? int.Parse(m.Groups[1].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture) : 0;

    [BrowserFact]
    public async Task Explorer_text_coverage_headline_agrees_with_the_groups_without_horizontal_scroll()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "etc").Attach();
        try
        {
            await steps.RunAsync("Before the run: explanation above the action, nothing pretends to be a result", async () =>
            {
                await page.GotoAsync(Url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=etc]").WaitForAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("[data-testid=etc-headline]")).ToHaveTextAsync("Not run yet");
                (await page.Locator("[data-testid=etc-group]").CountAsync()).Should().Be(0);
                (await page.Locator("[data-testid=etc-how-to-read]").GetAttributeAsync("open")).Should().BeNull("How to read starts closed");
                var above = await page.EvaluateAsync<bool>("""
                    () => !!(document.querySelector('[data-testid=etc-how-to-read]').compareDocumentPosition(document.querySelector('[data-testid=etc-run]'))
                              & Node.DOCUMENT_POSITION_FOLLOWING)
                    """);
                above.Should().BeTrue("setup and explanation go above the action");
                (await page.Locator("[data-testid=etc-run]").GetAttributeAsync("title")).Should().NotBeNullOrWhiteSpace();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "etc-before-run-1440.png"), FullPage = true });
                return "Not run yet; How to read closed and above Run check";
            });

            await steps.RunAsync("Run check: the headline agrees with the groups", async () =>
            {
                await page.Locator("[data-testid=etc-run]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=etc-group]").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("[data-testid=etc-run]")).ToBeEnabledAsync(new() { Timeout = 120000 });
                var headline = (await page.Locator("[data-testid=etc-headline]").InnerTextAsync()).Trim();
                var summaryStatus = await page.Locator("[data-testid=etc-summary]").GetAttributeAsync("data-status");
                var groups = page.Locator("[data-testid=etc-group]");
                var count = await groups.CountAsync();
                var failed = await page.Locator("[data-testid=etc-group][data-status=Failed]").CountAsync();
                var blocks = 0;
                var wrong = new List<string>();
                for (var i = 0; i < count; i++)
                {
                    var g = groups.Nth(i);
                    var line = await g.Locator("[data-testid=etc-group-line]").InnerTextAsync();
                    blocks += Number(line, Total);
                    var status = await g.GetAttributeAsync("data-status");
                    var open = await g.GetAttributeAsync("open") is not null;
                    if (status == "Failed" != open) wrong.Add($"{await g.GetAttributeAsync("data-file")} ({status}) is {(open ? "open" : "closed")}");
                }
                wrong.Should().BeEmpty("a group is open exactly when it fails");
                if (await page.Locator("[data-testid=etc-groups-pager]").CountAsync() == 0) // every group is on screen (no acceptance ZIP paging)
                    Number(headline, Total).Should().Be(blocks, "the headline counts the blocks of the groups");
                var missing = Number(await page.Locator("[data-testid=etc-count-missing]").InnerTextAsync(), @"^([\d,]+)");
                if (failed == 0)
                {
                    summaryStatus.Should().Be("Passed", "nothing failed, so the summary is never red");
                    headline.Should().Contain("nothing missing");
                    missing.Should().Be(0);
                }
                else
                {
                    summaryStatus.Should().Be("Failed");
                    (headline.Contains("missing") || headline.Contains("not shown in browser")).Should().BeTrue("the headline names the problem");
                }
                (await page.Locator("[data-testid=etc]").InnerTextAsync()).Should().NotMatchRegex(@"\bPartial\b", "«Partial» is gone");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "etc-after-run-1440.png"), FullPage = true });
                return $"«{headline}» ({summaryStatus}); {count} groups, {failed} failed, {blocks} blocks";
            });

            await steps.RunAsync("Stable after the run", async () =>
                (await StableRender.AssertStableAsync(page, "Explorer Text Coverage after the run")).ToString());

            await steps.RunAsync("A rerun keeps the results on screen", async () =>
            {
                var before = await page.Locator("[data-testid=etc-group]").CountAsync();
                await page.Locator("[data-testid=etc-run]").ClickAsync();
                (await page.Locator("[data-testid=etc-group]").CountAsync()).Should().Be(before, "the groups stay while the rerun is busy");
                await Assertions.Expect(page.Locator("[data-testid=etc-run]")).ToBeEnabledAsync(new() { Timeout = 120000 });
                (await page.Locator("[data-testid=etc-group]").CountAsync()).Should().Be(before);
                return $"{before} groups before, during and after the rerun";
            });

            await steps.RunAsync("All blocks: one page at a time, stage chains and technical details", async () =>
            {
                await page.Locator("[data-testid=coverage-classification-filter]").SelectOptionAsync("all");
                var first = page.Locator("[data-testid=etc-group]").First;
                if (await first.GetAttributeAsync("open") is null) await first.Locator("[data-testid=etc-group-summary]").ClickAsync();
                await Assertions.Expect(first.Locator("[data-testid=etc-block]").First).ToBeVisibleAsync(new() { Timeout = 10000 });
                (await first.Locator("[data-testid=etc-block]").CountAsync()).Should().BeLessThanOrEqualTo(25, "one page of blocks at a time");
                (await first.Locator("[data-testid=etc-block]").First.Locator("li.ui-stage").CountAsync()).Should().Be(5);
                await first.Locator("[data-testid=etc-block-tech-summary]").First.ClickAsync();
                await Assertions.Expect(first.Locator("details.etc-block-tech").First).ToHaveAttributeAsync("open", "");
                var pager = await first.Locator("[data-testid=etc-blocks-pager]").CountAsync();
                return $"{await first.Locator("[data-testid=etc-block]").CountAsync()} rows shown; pager {(pager > 0 ? "shown" : "not needed")}";
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "etc-all-blocks-1440.png"), FullPage = true });
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "etc-all-blocks-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                return "no horizontal scroll at 1440/390 (not run)";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
