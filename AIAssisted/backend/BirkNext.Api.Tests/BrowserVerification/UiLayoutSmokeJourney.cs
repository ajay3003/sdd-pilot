using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// UI-improvement audit 2026-11-30 (UIP-02…05): a layout smoke in real Chromium that bUnit cannot give. For the central working pages × three
/// viewports (wide desktop 1440, laptop 1024, phone 390) it checks what a tester sees, not only that the markup exists:
/// <list type="bullet">
/// <item>no horizontal page overflow (the page is never wider than the window);</item>
/// <item>the page heading is visible in the first screen;</item>
/// <item>the page's primary controls are not covered by a sticky bar, overlay or drawer (hit test at each control's centre);</item>
/// <item>Finn og forstå: the scenario details panel is a stable part of the layout — inside the window, not overlapping the scenario list when docked.</item>
/// </list>
/// Every page and viewport is screenshotted into the run's evidence folder with a manifest (commit, viewport, page, result) for a person to review.
/// Screenshots are never auto-approved as a baseline; there is no pixel diff — a visual change is reviewed, not accepted by a script.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class UiLayoutSmokeJourney(IsolatedBrowserHost host)
{
    private static readonly (string Name, int Width, int Height)[] Viewports = [("desktop", 1440, 1000), ("laptop", 1024, 768), ("phone", 390, 844)];

    /// <summary>Page, route, what proves it rendered, and its primary controls (each must be hittable when visible).</summary>
    private static readonly (string Page, string Route, string Ready, string[] Primary)[] Pages =
    [
        ("dashboard", "", "h1", []),
        ("testoversikt", "manual-testing", "[data-testid=mto-kpis], [data-testid=mto-error], [data-testid=mto-scope-invalid]", ["[data-testid=mto-kpi]"]),
        ("finn-og-forsta", "manual-testing/discover", "[data-testid=mtd]", ["[data-testid=mtd-scenario]"]),
        ("planlegg", "manual-testing/plan", "h1", []),
        ("testplaner", "manual-testing/plans", "[data-testid=mt-new-plan], [data-testid=mt-no-project]", ["[data-testid=mt-new-plan]"]),
        ("teknisk", "technical-testing", "[data-testid=ttd], h1", []),
    ];

    [IsolatedBrowserFact]
    public async Task Central_pages_fit_every_viewport_keep_primary_controls_reachable_and_are_screenshotted_for_review()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        var rows = new List<object>();
        var problems = new List<string>();
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            // The journeys share one isolated host: TestOverviewBrowserJourneys has usually imported «Aurora» already, and a second project of that
            // name cannot be created (the import says so and stays disabled). The layout is checked on Aurora either way.
            try { await s.ImportAsync(F.Aurora); }
            catch (InvalidOperationException e) when (e.Message.Contains("already exists", StringComparison.Ordinal)) { await s.UseAsync(F.Aurora); }
            Directory.CreateDirectory(host.EvidenceDirectory);
            var commit = Commit();
            foreach (var (vp, width, height) in Viewports)
            {
                await s.Page.SetViewportSizeAsync(width, height);
                foreach (var (page, route, ready, primary) in Pages)
                {
                    await s.Page.GotoAsync($"{host.WebUrl}/{route}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                    await s.Page.Locator(ready).First.WaitForAsync(new() { Timeout = 180000 });
                    await s.Page.WaitForTimeoutAsync(1500); // late figures and fonts settle before measuring
                    var where = $"{page} @ {vp} {width}px";
                    var overflow = await s.Page.EvaluateAsync<int>("() => Math.max(document.documentElement.scrollWidth, document.body.scrollWidth) - window.innerWidth");
                    if (overflow > 1)
                    {
                        // Which elements reach past the window (the widest first), so the cause is in the evidence, not guessed.
                        var culprits = await s.Page.EvaluateAsync<string[]>(@"() => [...document.querySelectorAll('body *')]
                            .map(e => ({ e, r: e.getBoundingClientRect() })).filter(x => x.r.right > window.innerWidth + 1 && x.r.width > 0)
                            .sort((a, b) => b.r.right - a.r.right).slice(0, 5)
                            .map(x => `${x.e.tagName.toLowerCase()}${x.e.dataset.testid ? '[' + x.e.dataset.testid + ']' : ''}.${(x.e.className || '').toString().trim().split(/\s+/).slice(0, 3).join('.')} right=${Math.round(x.r.right)} width=${Math.round(x.r.width)}`)");
                        problems.Add($"{where}: the page is {overflow}px wider than the window (horizontal scroll). Widest: {string.Join(" | ", culprits)}");
                    }
                    var heading = s.Page.Locator("h1").First;
                    if (await heading.CountAsync() > 0)
                    {
                        var box = await heading.BoundingBoxAsync();
                        if (box is null || box.Y > height) problems.Add($"{where}: the page heading is not in the first screen.");
                    }
                    var covered = new List<string>();
                    foreach (var selector in primary)
                    {
                        var target = s.Page.Locator(selector).First;
                        if (await target.CountAsync() == 0 || !await target.IsVisibleAsync()) continue;
                        await target.ScrollIntoViewIfNeededAsync();
                        if (!await HitAsync(target)) covered.Add(selector);
                    }
                    foreach (var c in covered) problems.Add($"{where}: {c} is covered by another element at its centre (sticky bar, overlay or drawer).");
                    if (page == "finn-og-forsta") problems.AddRange(await DetailPanelAsync(s.Page, where, width));
                    var shot = $"layout-{page}-{vp}.png";
                    await s.Page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, shot), FullPage = true });
                    rows.Add(new { page, route, viewport = vp, width, height, overflowPx = Math.Max(0, overflow), covered, screenshot = shot });
                }
            }
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "layout-manifest.json"), JsonSerializer.Serialize(new
            {
                commit, browser = "Chromium (Playwright)", generatedAt = DateTimeOffset.UtcNow, approval = "Screenshots are for human review; none is an approved baseline.",
                rows, problems,
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            problems.Should().BeEmpty("see layout-manifest.json and the layout-*.png screenshots");
            s.FailedRequests.Should().BeEmpty();
            host.Violations.Should().BeEmpty();
            failed = false;
        }
        finally { await host.FinishContextAsync(context, "ui-layout-smoke", failed); }
    }

    /// <summary>The element at the control's centre is the control or inside it.</summary>
    private static async Task<bool> HitAsync(ILocator target) =>
        await target.EvaluateAsync<bool>(@"el => { const r = el.getBoundingClientRect(); const x = r.left + r.width / 2, y = r.top + r.height / 2;
            if (x < 0 || y < 0 || x > window.innerWidth || y > window.innerHeight) return true;
            const hit = document.elementFromPoint(x, y); return hit === el || el.contains(hit) || (hit && hit.contains(el)); }");

    /// <summary>Finn og forstå's details panel: when shown (docked or as a drawer) it lies inside the window; docked, it never overlaps the list.</summary>
    private static async Task<List<string>> DetailPanelAsync(IPage page, string where, int width)
    {
        var problems = new List<string>();
        var panel = page.GetByTestId("mtd-detail");
        if (await panel.CountAsync() == 0 || !await panel.IsVisibleAsync()) return problems;
        var box = await panel.BoundingBoxAsync();
        if (box is null) return problems;
        if (box.X < -1 || box.X + box.Width > width + 1) problems.Add($"{where}: the details panel extends outside the window ({box.X:0}…{box.X + box.Width:0} of {width}px).");
        if (await panel.GetAttributeAsync("class") is { } cls && cls.Contains("is-docked", StringComparison.Ordinal))
        {
            var list = page.GetByTestId("mtd-scenario").First;
            if (await list.CountAsync() > 0 && await list.BoundingBoxAsync() is { } row && row.X + row.Width > box.X + 1 && row.X < box.X + box.Width)
                problems.Add($"{where}: the docked details panel overlaps the scenario list (row {row.X:0}…{row.X + row.Width:0}, panel {box.X:0}…{box.X + box.Width:0}).");
        }
        return problems;
    }

    private static string Commit([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        try
        {
            // The test runs from its artifacts folder (outside the repository): ask git about the repository this source file is in.
            using var git = Process.Start(new ProcessStartInfo("git", $"-C \"{Path.GetDirectoryName(here)}\" rev-parse --short HEAD")
                { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
            var sha = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit(5000);
            return sha.Length > 0 ? sha : "unknown";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return "unknown"; }
    }
}
