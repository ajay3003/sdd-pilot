using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-13 (Diagnostics overhaul; user: long service names ran over their values, «Warning» beside «Warnings 0», red buttons on top):
/// System Settings › Diagnostics › Runtime Diagnostics and System Diagnostics in a real browser. The headline never says «warning» without a
/// warning count; groups are full width, healthy ones closed; in Runtime services the name and the value of every row never overlap (bounding
/// boxes) at 1440 and at 390 px; no horizontal scroll; Developer actions come last and closed, and «Reset workspace» asks in the kit dialog
/// (answered Cancel: nothing is reset). Screenshots at both widths. Read-only.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class RuntimeDiagnosticsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string section) => $"{BrowserTestServers.FrontendUrl}/admin/system-settings?section={section}";

    /// <summary>Rows of the open group whose label and value boxes intersect (empty = none).</summary>
    private static Task<string[]> OverlapsAsync(ILocator group) => group.EvaluateAsync<string[]>("""
        g => [...g.querySelectorAll('.ui-check-row')].flatMap(row => {
            const a = row.querySelector('.ui-check-row-name')?.getBoundingClientRect();
            const b = row.querySelector('.ui-check-row-value')?.getBoundingClientRect();
            const s = row.querySelector('.ui-check-row-status')?.getBoundingClientRect();
            const hit = (x, y) => x && y && x.width > 0 && y.width > 0 && x.left < y.right - 0.5 && y.left < x.right - 0.5 && x.top < y.bottom - 0.5 && y.top < x.bottom - 0.5;
            const name = row.querySelector('.ui-check-row-label')?.textContent?.trim();
            return [hit(a, b) ? `${name}: name/value` : null, hit(b, s) ? `${name}: value/status` : null, hit(a, s) ? `${name}: name/status` : null].filter(Boolean);
        })
        """);

    private static async Task<ILocator> OpenGroupAsync(IPage page, string title)
    {
        var group = page.Locator($"[data-testid=diag-group][data-group='{title}']");
        await group.WaitForAsync(new() { Timeout = 60000 });
        if (await group.GetAttributeAsync("open") is null) await group.Locator("[data-testid=diag-group-summary]").ClickAsync();
        await Assertions.Expect(group).ToHaveAttributeAsync("open", "", new() { Timeout = 10000 });
        return group;
    }

    [BrowserFact]
    public async Task Runtime_diagnostics_reads_plainly_without_overlap_and_keeps_developer_actions_last()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "diag").Attach();
        try
        {
            await steps.RunAsync("Runtime Diagnostics: the headline matches the counts", async () =>
            {
                await page.GotoAsync(Url("ui-migration"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=diag-summary]").WaitForAsync(new() { Timeout = 120000 });
                var headline = (await page.Locator("[data-testid=diag-headline]").InnerTextAsync()).Trim();
                var hasWarnings = await page.Locator("[data-testid=diag-warning-count]").CountAsync() > 0;
                var hasFailures = await page.Locator("[data-testid=diag-summary] [data-testid=diag-fail-count][data-status=Failed]").CountAsync() > 0;
                if (!hasWarnings) headline.Should().NotContainEquivalentOf("warning", "no warning is counted");
                if (!hasFailures) headline.Should().NotContainEquivalentOf(" failed,").And.NotMatchRegex("^[1-9][0-9]* failed");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "diag-runtime-after-1440.png"), FullPage = true });
                return $"«{headline}»; warnings counted: {hasWarnings}; failures counted: {hasFailures}";
            });

            await steps.RunAsync("Groups are full width; healthy groups are closed", async () =>
            {
                var groups = page.Locator("[data-testid=diag-group]");
                var count = await groups.CountAsync();
                count.Should().BeGreaterThan(2);
                var page_ = await page.Locator("[data-testid=diag-page]").BoundingBoxAsync();
                var wrong = new List<string>();
                for (var i = 0; i < count; i++)
                {
                    var g = groups.Nth(i);
                    var box = await g.BoundingBoxAsync();
                    var status = await g.GetAttributeAsync("data-status");
                    var open = await g.GetAttributeAsync("open") is not null;
                    if (box!.Width < page_!.Width * 0.8) wrong.Add($"{await g.GetAttributeAsync("data-group")} is {box.Width:0}px of {page_.Width:0}px");
                    if (status is "Passed" or "Info" or "NotRun" && open) wrong.Add($"{await g.GetAttributeAsync("data-group")} ({status}) is open");
                    if (status is "Failed" or "Warning" or "Unavailable" && !open) wrong.Add($"{await g.GetAttributeAsync("data-group")} ({status}) is closed");
                }
                wrong.Should().BeEmpty();
                return $"{count} groups, each full width; open only with a problem";
            });

            await steps.RunAsync("Runtime services: name and value never overlap at 1440 and 390 px", async () =>
            {
                var group = await OpenGroupAsync(page, "Runtime services");
                await Assertions.Expect(group.Locator(".ui-check-row-id", new() { HasText = "WorkspaceArtifactRepository" })).ToBeVisibleAsync();
                var wide = await OverlapsAsync(group);
                (await steps.NoHorizontalScrollAsync()).Should().BeTrue("no horizontal scroll at 1440 px");
                await group.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "diag-runtime-services-1440.png") });
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await OverlapsAsync(group);
                var noScroll = await steps.NoHorizontalScrollAsync();
                await group.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "diag-runtime-services-390.png") });
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "diag-runtime-after-390.png"), FullPage = true });
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeEmpty("nothing overlaps at 1440 px");
                narrow.Should().BeEmpty("nothing overlaps at 390 px");
                noScroll.Should().BeTrue("no horizontal scroll at 390 px");
                return $"{await group.Locator(".ui-check-row").CountAsync()} rows, no overlap at 1440/390, no horizontal scroll";
            });

            await steps.RunAsync("Developer actions come last, closed, and Reset workspace asks first", async () =>
            {
                var actions = page.Locator("[data-testid=runtime-dev-actions]");
                (await actions.GetAttributeAsync("open")).Should().BeNull("developer actions start closed");
                var last = await page.EvaluateAsync<bool>("""
                    () => { const a = document.querySelector('[data-testid=runtime-dev-actions]'); const gs = [...document.querySelectorAll('[data-testid=diag-group]')];
                            return gs.every(g => g.compareDocumentPosition(a) & Node.DOCUMENT_POSITION_FOLLOWING); }
                    """);
                last.Should().BeTrue("developer actions come after every group of checks");
                await page.Locator("[data-testid=runtime-dev-actions-summary]").ClickAsync();
                await page.Locator("[data-testid=runtime-reset-workspace]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=ui-confirm]")).ToBeVisibleAsync(new() { Timeout = 10000 });
                await page.Locator("[data-testid=ui-confirm-cancel]").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=ui-confirm]")).ToHaveCountAsync(0);
                await Assertions.Expect(page.Locator("[data-testid=diag-message]")).ToHaveCountAsync(0);
                return (await StableRender.AssertStableAsync(page, "Runtime Diagnostics after Cancel")).ToString();
            });

            await steps.RunAsync("System Diagnostics uses the same summary and rows", async () =>
            {
                await page.GotoAsync(Url("diagnostics"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=diag-summary]").WaitForAsync(new() { Timeout = 120000 });
                var headline = (await page.Locator("[data-testid=diag-headline]").InnerTextAsync()).Trim();
                if (await page.Locator("[data-testid=diag-warning-count]").CountAsync() == 0) headline.Should().NotContainEquivalentOf("warning");
                (await page.Locator(".ss-health-sev").CountAsync()).Should().Be(0, "the old all-caps badges are gone");
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var noScroll = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(1440, 900);
                noScroll.Should().BeTrue("no horizontal scroll at 390 px");
                return $"«{headline}»";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
