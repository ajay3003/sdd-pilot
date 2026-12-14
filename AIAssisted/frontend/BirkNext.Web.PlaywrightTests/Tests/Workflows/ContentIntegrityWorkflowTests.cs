using System.Globalization;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14 (Content Integrity overhaul, the Explorer Text Coverage model): System Settings › Content Integrity in a real browser, against the
/// local API only (built-in samples, and the acceptance ZIP only when the local API has one configured; no real environment). «How to read»
/// sits above «Run check» and is closed; after the run the headline agrees with the groups (files, failed, status), a group is open exactly
/// when it has a problem, «0 changed or cut off» never sits beside a red summary and «Partial» never appears; a rerun keeps the results on
/// screen; «All files» lists a page at a time; no horizontal scroll at 1440 and 390 px; StableRender after the run. Screenshots at both widths.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ContentIntegrityWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url => $"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=content-integrity";

    /// <summary>The «N files» part of a « · »-separated group line.</summary>
    private const string Files = @"(?:^|· )([\d,]+) files?(?= ·|$)";

    private static int Number(string text, string pattern) =>
        Regex.Match(text, pattern) is { Success: true } m ? int.Parse(m.Groups[1].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture) : 0;

    [BrowserFact]
    public async Task Content_integrity_headline_agrees_with_the_groups_without_horizontal_scroll()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "cint").Attach();
        try
        {
            await steps.RunAsync("Before the run: explanation above the action, nothing pretends to be a result", async () =>
            {
                await page.GotoAsync(Url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=cint]").WaitForAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("[data-testid=cint-headline]")).ToHaveTextAsync("Not run yet");
                (await page.Locator("[data-testid=cint-group]").CountAsync()).Should().Be(0);
                (await page.Locator("[data-testid=cint-how-to-read]").GetAttributeAsync("open")).Should().BeNull("How to read starts closed");
                var above = await page.EvaluateAsync<bool>("""
                    () => !!(document.querySelector('[data-testid=cint-how-to-read]').compareDocumentPosition(document.querySelector('[data-testid=cint-run]'))
                              & Node.DOCUMENT_POSITION_FOLLOWING)
                    """);
                above.Should().BeTrue("setup and explanation go above the action");
                (await page.Locator("[data-testid=cint-run]").GetAttributeAsync("title")).Should().NotBeNullOrWhiteSpace();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "cint-before-run-1440.png"), FullPage = true });
                return "Not run yet; How to read closed and above Run check";
            });

            await steps.RunAsync("Run check: the headline agrees with the groups", async () =>
            {
                await page.Locator("[data-testid=cint-run]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=cint-group]").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("[data-testid=cint-run]")).ToBeEnabledAsync(new() { Timeout = 120000 });
                var headline = (await page.Locator("[data-testid=cint-headline]").InnerTextAsync()).Trim();
                var summaryStatus = await page.Locator("[data-testid=cint-summary]").GetAttributeAsync("data-status");
                var groups = page.Locator("[data-testid=cint-group]");
                var count = await groups.CountAsync();
                var failed = await page.Locator("[data-testid=cint-group][data-status=Failed]").CountAsync();
                var warned = await page.Locator("[data-testid=cint-group][data-status=Warning]").CountAsync();
                var files = 0;
                var wrong = new List<string>();
                for (var i = 0; i < count; i++)
                {
                    var g = groups.Nth(i);
                    files += Number(await g.Locator("[data-testid=cint-group-line]").InnerTextAsync(), Files);
                    var status = await g.GetAttributeAsync("data-status");
                    var open = await g.GetAttributeAsync("open") is not null;
                    if ((status is "Failed" or "Warning") != open) wrong.Add($"{await g.GetAttributeAsync("data-origin")} ({status}) is {(open ? "open" : "closed")}");
                }
                wrong.Should().BeEmpty("a group is open exactly when it has a problem");
                Number(headline, @"([\d,]+) Markdown files? checked").Should().Be(files, "the headline counts the files of the groups");
                Number(await page.Locator("[data-testid=cint-count-files]").InnerTextAsync(), @"^([\d,]+)").Should().Be(files);
                var changedOrCut = Number(await page.Locator("[data-testid=cint-count-failed]").InnerTextAsync(), @"^([\d,]+)");
                if (failed == 0)
                {
                    summaryStatus.Should().Be(warned > 0 ? "Warning" : "Passed", "nothing failed, so the summary is never red");
                    headline.Should().Contain("nothing changed or cut off");
                    changedOrCut.Should().Be(0);
                }
                else
                {
                    summaryStatus.Should().Be("Failed");
                    changedOrCut.Should().BeGreaterThan(0, "a red summary has a non-zero failure count");
                    (headline.Contains("changed by the import") || headline.Contains("not read to the end")).Should().BeTrue("the headline names the problem");
                }
                (await page.Locator("[data-testid=cint]").InnerTextAsync()).Should().NotMatchRegex(@"\bPartial\b|\bNotRun\b|NormalizedEquivalent", "plain words only");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "cint-after-run-1440.png"), FullPage = true });
                return $"«{headline}» ({summaryStatus}); {count} groups, {failed} failed, {warned} partly checked, {files} files";
            });

            await steps.RunAsync("Stable after the run", async () =>
                (await StableRender.AssertStableAsync(page, "Content Integrity after the run")).ToString());

            await steps.RunAsync("A rerun keeps the results on screen", async () =>
            {
                var before = await page.Locator("[data-testid=cint-group]").CountAsync();
                var headline = (await page.Locator("[data-testid=cint-headline]").InnerTextAsync()).Trim();
                await page.Locator("[data-testid=cint-run]").ClickAsync();
                (await page.Locator("[data-testid=cint-group]").CountAsync()).Should().Be(before, "the groups stay while the rerun is busy");
                (await page.Locator("[data-testid=cint-headline]").InnerTextAsync()).Trim().Should().NotBe("Not run yet");
                await Assertions.Expect(page.Locator("[data-testid=cint-run]")).ToBeEnabledAsync(new() { Timeout = 120000 });
                (await page.Locator("[data-testid=cint-group]").CountAsync()).Should().Be(before);
                (await page.Locator("[data-testid=cint-headline]").InnerTextAsync()).Trim().Should().Be(headline, "the same inputs give the same headline");
                return $"{before} groups before, during and after the rerun";
            });

            await steps.RunAsync("All files: one page at a time, stage chains and technical details", async () =>
            {
                await page.Locator("[data-testid=cint-filter]").SelectOptionAsync("all");
                var first = page.Locator("[data-testid=cint-group]").First;
                if (await first.GetAttributeAsync("open") is null) await first.Locator("[data-testid=cint-group-summary]").ClickAsync();
                await Assertions.Expect(first.Locator("[data-testid=cint-file]").First).ToBeVisibleAsync(new() { Timeout = 10000 });
                (await first.Locator("[data-testid=cint-file]").CountAsync()).Should().BeLessThanOrEqualTo(25, "one page of files at a time");
                (await first.Locator("[data-testid=cint-file]").First.Locator("li.ui-stage").CountAsync()).Should().Be(5);
                await first.Locator("[data-testid=cint-file-tech-summary]").First.ClickAsync();
                await Assertions.Expect(first.Locator("details.cint-file-tech").First).ToHaveAttributeAsync("open", "");
                await Assertions.Expect(first.Locator("details.cint-file-tech").First).ToContainTextAsync("SHA-256");
                var pager = await first.Locator("[data-testid=cint-files-pager]").CountAsync();
                return $"{await first.Locator("[data-testid=cint-file]").CountAsync()} rows shown; pager {(pager > 0 ? "shown" : "not needed")}";
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "cint-all-files-1440.png"), FullPage = true });
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "cint-all-files-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                return "no horizontal scroll at 1440/390";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
