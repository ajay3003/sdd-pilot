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
        // 2026-12-01 (blocker screenshot: the page shifted left with «Foreslått testplan» open): the suggested-plan form, open, with its presets.
        ("testplaner-forslag", "manual-testing/plans?create=suggested", "[data-testid=sgp-presets], [data-testid=sgp-no-presets], [data-testid=sgp-error], [data-testid=mt-no-project]", ["[data-testid=mt-e2e-plan]"]),
        ("teknisk", "technical-testing", "[data-testid=ttd-primary-row], [data-testid=ttd-error], [data-testid=ttd-no-discovery], [data-testid=ttd-scope-invalid]", []), // 2026-12-01: the dashboard itself, not only its frame (res-fc4-full measured «Leser scenarioforslagene …»)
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
                    if (page == "teknisk")
                    {
                        // The redesigned Teknisk testoversikt folds its detailed figures under «Vis flere detaljer»: opened, the page must still fit.
                        var (expandedOverflow, expandedProblems) = await ExpandedDetailsAsync(s.Page, where, width);
                        problems.AddRange(expandedProblems);
                        var expandedShot = $"layout-teknisk-expanded-{vp}.png";
                        await s.Page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, expandedShot), FullPage = true });
                        rows.Add(new { page = "teknisk-expanded", route, viewport = vp, width, height, overflowPx = expandedOverflow, covered = new List<string>(), screenshot = expandedShot });
                    }
                }
                problems.AddRange(await SidebarAsync(s.Page, $"sidebar @ {vp} {width}px", width, height, full: vp == "desktop"));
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
        // 2026-12-01 (user screenshots): a long title kept on one line pushed the status and «Vis detaljer» past the list's right edge, where
        // the shell clipped them. Every row's button must lie inside its row and the main column.
        var clipped = await page.EvaluateAsync<string[]>(@"() => [...document.querySelectorAll('[data-testid=mtd-scenario]')].slice(0, 300).flatMap(row => {
            const btn = row.querySelector('[data-testid=mtd-show-details]'); if (!btn) return [];
            const main = row.closest('.mtw-main') || row.parentElement; const b = btn.getBoundingClientRect(), r = row.getBoundingClientRect(), m = main.getBoundingClientRect();
            return b.right > r.right + 1 || b.right > m.right + 1 || r.right > m.right + 1 ? [row.getAttribute('data-id') + ' button ' + Math.round(b.right) + ' row ' + Math.round(r.right) + ' column ' + Math.round(m.right)] : [];
        })");
        if (clipped.Length > 0) problems.Add($"{where}: {clipped.Length} scenario row(s) reach past the list, «Vis detaljer» cut off: {string.Join("; ", clipped.Take(5))}.");
        var panel = page.GetByTestId("mtd-detail");
        // 2026-12-01: the details open only from «Vis detaljer» — opened here as a person would, so the open layout is what gets measured.
        var show = page.GetByTestId("mtd-show-details").First;
        if (await panel.CountAsync() > 0 && !await panel.IsVisibleAsync() && await show.CountAsync() > 0 && await show.IsVisibleAsync())
        {
            await show.ClickAsync();
            await panel.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 30000 });
            await page.WaitForTimeoutAsync(500);
        }
        if (await panel.CountAsync() == 0 || !await panel.IsVisibleAsync()) return problems;
        // Nothing of the scenario list may lie under a docked panel: every visible row ends before the panel begins (res 2026-12-01 screenshot:
        // rows' «Foreslått / Vis detaljer» and «Velg alle» were painted under and beside «Scenariodetaljer»).
        if (await panel.GetAttributeAsync("class") is { } docked && docked.Contains("is-docked", StringComparison.Ordinal) && await panel.BoundingBoxAsync() is { } pb)
        {
            var reaching = await page.EvaluateAsync<int>(@"left => [...document.querySelectorAll('[data-testid=mtd-scenario], [data-testid=mtd-sgroup]')]
                .filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && r.right > left + 1; }).length", pb.X);
            if (reaching > 0) problems.Add($"{where}: {reaching} scenario rows or groups reach under the docked details panel (panel starts at {pb.X:0}px).");
        }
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

    /// <summary>
    /// Opens «Vis flere detaljer» on Teknisk testoversikt and measures again: no horizontal overflow, every detailed figure («ttd-kpi») lies inside
    /// the window with a real size (not clipped), and no two figures overlap. Returns the overflow and the problems found.
    /// </summary>
    private static async Task<(int Overflow, List<string> Problems)> ExpandedDetailsAsync(IPage page, string where, int width)
    {
        var problems = new List<string>();
        if (await page.GetByTestId("ttd-more").CountAsync() == 0)
        {
            problems.Add($"{where}: «Vis flere detaljer» is not on Teknisk testoversikt, so the expanded layout could not be checked.");
            return (0, problems);
        }
        await TechnicalDashboardDetails.KpisVisibleAsync(page, 120000);
        await page.WaitForTimeoutAsync(800);
        var overflow = await page.EvaluateAsync<int>("() => Math.max(document.documentElement.scrollWidth, document.body.scrollWidth) - window.innerWidth");
        if (overflow > 1) problems.Add($"{where} (details open): the page is {overflow}px wider than the window.");
        var boxes = new List<(string Key, LocatorBoundingBoxResult Box)>();
        foreach (var kpi in await page.Locator("[data-testid=ttd-kpi]:visible").AllAsync())
        {
            var key = await kpi.GetAttributeAsync("data-key") ?? "?";
            if (await kpi.BoundingBoxAsync() is not { } box || box.Width < 40 || box.Height < 20) { problems.Add($"{where} (details open): figure {key} has no usable size."); continue; }
            if (box.X < -1 || box.X + box.Width > width + 1) problems.Add($"{where} (details open): figure {key} is clipped by the window ({box.X:0}…{box.X + box.Width:0} of {width}px).");
            // Content wider than its card is clipped too (an ellipsis-free overflow inside the card).
            if (await kpi.EvaluateAsync<bool>("el => el.scrollWidth > el.clientWidth + 1")) problems.Add($"{where} (details open): figure {key}'s content is wider than its card.");
            boxes.Add((key, box));
        }
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i].Box, boxes[j].Box);
                var overlapX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
                var overlapY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
                if (overlapX > 1 && overlapY > 1) problems.Add($"{where} (details open): figures {boxes[i].Key} and {boxes[j].Key} overlap.");
            }
        if (boxes.Count == 0) problems.Add($"{where} (details open): no detailed figure is visible.");
        return (Math.Max(0, overflow), problems);
    }

    /// <summary>The sidebar rows each focused workspace must list: its own pages, then All Modules and System Settings (final sidebar 2026-11-30).</summary>
    private static readonly (string View, string[] Routes)[] Sidebars =
    [
        ("TechnicalTester", ["technical-testing", "technical-testing/discover", "technical-testing/plan", "technical-testing/plans",
            "technical-testing/integrations",
            // 6f09842b (2026-12-04): the tools technical testing is done with («Verktøy»).
            "api-quality-review", "frontend-quality-review", "api-quality-review/contracts", "integration-quality-review", "performance-test-review",
            "all-modules", "admin/system-settings"]),
        ("ManualTesting", ["manual-testing", "manual-testing/discover", "manual-testing/plan", "manual-testing/plans", "all-modules", "admin/system-settings"]),
    ];

    /// <summary>
    /// The sidebar is usable at this width: it (or its drawer, opened by its toggle) lies inside the window and its first control is not covered.
    /// At desktop width also: each focused workspace lists exactly its rows (Technical Testing five pages since 2026-12-01, Manual Testing four, each plus All Modules
    /// and System Settings). Ends in Manual Testing, the default, so later journeys see what they expect.
    /// </summary>
    private static async Task<List<string>> SidebarAsync(IPage page, string where, int width, int height, bool full)
    {
        var problems = new List<string>();
        await page.GotoAsync(page.Url, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("nav-panel").WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        var toggle = page.GetByTestId("nav-drawer-toggle");
        var drawer = await toggle.CountAsync() > 0 && await toggle.IsVisibleAsync();
        if (drawer) { await toggle.ClickAsync(); await page.WaitForTimeoutAsync(500); }
        var control = page.Locator("#nav-panel select[data-testid=nav-workspace-view]:visible, #nav-panel a.nav-link:visible, #nav-panel .nav-rail-btn:visible").First;
        if (await control.CountAsync() == 0) problems.Add($"{where}: no sidebar control is visible{(drawer ? " after opening the drawer" : "")}.");
        else
        {
            if (await control.BoundingBoxAsync() is { } box && (box.X < -1 || box.X + box.Width > width + 1 || box.Y + box.Height > height + 1 && !drawer))
                problems.Add($"{where}: the sidebar's first control lies outside the window ({box.X:0},{box.Y:0}).");
            if (!await HitAsync(control)) problems.Add($"{where}: the sidebar's first control is covered by another element.");
        }
        if (full)
        {
            var select = page.GetByTestId("nav-workspace-view");
            if (await select.CountAsync() == 0 || !await select.IsVisibleAsync()) problems.Add($"{where}: the workspace selector is not visible.");
            else
                foreach (var (view, routes) in Sidebars)
                {
                    await select.SelectOptionAsync(view);
                    await page.WaitForTimeoutAsync(800);
                    var shown = (await page.EvaluateAsync<string[]>("() => [...document.querySelectorAll('#nav-groups .nav-item:not([data-outside]) a.nav-link')].map(a => a.getAttribute('href') || '')"))
                        .Select(h => h.TrimStart('/')).ToArray();
                    // 2026-12-01 (approved): Prosjektutvidelser — Technical Testing adds the selected project's extensions only when they apply
                    // (Skolenærvær, M01); Manual Testing never lists them.
                    var extensions = shown.Where(h => h is "extensions/skolenaervaer" or "security-classification-review").ToArray();
                    if (view == "ManualTesting" && extensions.Length > 0) problems.Add($"{where}: Manual Testing lists project extensions [{string.Join(", ", extensions)}].");
                    if (view == "TechnicalTester") shown = [.. shown.Except(extensions)];
                    if (shown.Length != routes.Length || !shown.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(routes))
                        problems.Add($"{where}: workspace {view} lists [{string.Join(", ", shown)}]; expected exactly [{string.Join(", ", routes)}].");
                }
        }
        if (drawer && await page.GetByTestId("nav-drawer-close").IsVisibleAsync()) await page.GetByTestId("nav-drawer-close").ClickAsync();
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
