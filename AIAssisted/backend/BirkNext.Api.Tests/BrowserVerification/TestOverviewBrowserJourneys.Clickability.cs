using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// B25 (2026-12-02, user report: «Testoversikt sometimes becomes non-clickable, particularly when I use a Testoversikt figure link and go to the next
/// stage»). For every kind of figure link on Testoversikt: click it ONCE, go on to the next stage in the stage header, come back (header link, or the
/// browser's back), and then probe the page the way a tester meets it: Blazor's error bar, elements covered by something else at their centre, figure
/// buttons left disabled, and whether ONE click on a link leaves the page. Every symptom is recorded (clickability.json) before the journey fails.
/// </summary>
public sealed partial class TestOverviewBrowserJourneys
{
    /// <summary>Figure links of Testoversikt, one of each kind (those absent in the fixture's scope are skipped and recorded).</summary>
    private static readonly (string Name, string Selector)[] FigureLinks =
    [
        ("testgrunnlag-title", "[data-testid=mto-basis-link]"),
        ("testgrunnlag-unit", "[data-testid=mto-basis-open]"),
        ("kpi-tile", "[data-testid=mto-tile-open]:not([disabled])"),
        ("priority-bar", "[data-testid=mto-bar-open]"),
        ("follow-up", "[data-testid=mto-attention-open]"),
        ("readiness", "[data-testid=mto-readiness-open]"),
        ("e2e-figure", "[data-testid=mto-e2e-open]"),
        ("test-cases-kpi", "a[data-widget='metric.testCases']"),
        ("test-plans-kpi", "[data-widget='metric.testPlans'] a"),
        ("next-step", "[data-testid=mto-next-go]"),
        ("module-row", "[data-testid=mto-row-open]"),
    ];

    private sealed record ClickProbe(string Link, string Return, string Destination, string? NextStage, int ClicksToLeave, bool ErrorBar,
        List<string> Covered, List<string> DisabledFigureButtons, int ClicksToLeaveAfter, List<string> Console);

    [IsolatedBrowserFact]
    public async Task B25_Testoversikt_stays_clickable_after_a_figure_link_and_the_next_stage()
    {
        _name = "B25";
        var page = _s.Page;
        var overview = $"{host.WebUrl}/manual-testing";
        var probes = new List<ClickProbe>();
        var skipped = new List<string>();
        var round = 0;
        foreach (var (name, selector) in FigureLinks)
        {
            foreach (var viaHistory in new[] { false, true })
            {
                round++;
                if (!page.Url.EndsWith("/manual-testing", StringComparison.Ordinal)) await _s.OpenOverviewAsync(); else await _s.WaitForFiguresAsync();
                // Alternate the scope so the round also starts right after a scope change (B23's observation) on every other round.
                if (round % 2 == 0) await _s.SelectModuleAsync(A.ModuleKey("Billing")); else await _s.SelectModuleAsync(null);
                var link = page.Locator(selector).First;
                if (await page.Locator(selector).CountAsync() == 0) { skipped.Add($"{name} (scope {(round % 2 == 0 ? "Billing" : "all")})"); continue; }
                _s.ConsoleErrors.Clear();

                // 1. The figure link, clicked ONCE (a tester does not click three times).
                var clicks = await ClicksToLeaveAsync(link, page.Url);
                var destination = new Uri(page.Url).AbsolutePath;
                // 2. The next stage in the stage header (after the current one).
                string? next = null;
                if (clicks > 0)
                {
                    await page.WaitForTimeoutAsync(1500);
                    var stages = page.Locator("[data-testid=twh-stage]");
                    var ids = new List<string>();
                    for (var i = 0; i < await stages.CountAsync(); i++) ids.Add(await stages.Nth(i).GetAttributeAsync("data-stage") ?? "");
                    var current = await page.Locator("[data-testid=twh-stage][aria-current=page]").CountAsync() > 0
                        ? await page.Locator("[data-testid=twh-stage][aria-current=page]").First.GetAttributeAsync("data-stage") : null;
                    var at = current is null ? -1 : ids.IndexOf(current);
                    if (at >= 0 && at + 1 < ids.Count)
                    {
                        next = ids[at + 1];
                        var nextClicks = await ClicksToLeaveAsync(page.Locator($"[data-testid=twh-stage][data-stage='{next}']"), page.Url);
                        if (nextClicks != 1) next += $" (took {nextClicks} click(s))";
                        await page.WaitForTimeoutAsync(1500);
                    }
                }
                // 3. Back to Testoversikt.
                if (viaHistory)
                {
                    await page.EvaluateAsync($"() => history.go(-{(next is null ? 1 : 2)})");
                    await AddressAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal));
                }
                else
                {
                    var home = page.Locator("[data-testid=twh-stage][data-stage=home]");
                    if (!page.Url.EndsWith("/manual-testing", StringComparison.Ordinal)) await ClicksToLeaveAsync(home, page.Url);
                    await AddressAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal));
                }
                await _s.WaitForFiguresAsync();
                await page.WaitForTimeoutAsync(1000);

                // 4. Probe the page as the tester meets it.
                var errorBar = await page.EvaluateAsync<bool>("() => { const e = document.getElementById('blazor-error-ui'); return !!e && getComputedStyle(e).display !== 'none'; }");
                var covered = await page.EvaluateAsync<string[]>(@"() => {
                    const out = [];
                    const all = document.querySelectorAll('.mto-page a[href], .mto-page button:not([disabled])');
                    for (const el of all) {
                        const r = el.getBoundingClientRect();
                        if (r.width < 2 || r.height < 2 || r.bottom < 0 || r.top > innerHeight || r.right < 0 || r.left > innerWidth) continue;
                        const x = Math.min(innerWidth - 1, Math.max(0, r.left + r.width / 2)), y = Math.min(innerHeight - 1, Math.max(0, r.top + r.height / 2));
                        const hit = document.elementFromPoint(x, y);
                        if (!hit || el === hit || el.contains(hit)) continue;
                        if (getComputedStyle(el).pointerEvents === 'none') { out.push((el.dataset.testid || el.tagName) + ' pointer-events:none'); continue; }
                        out.push((el.dataset.testid || el.tagName) + ' under ' + (hit.dataset?.testid || hit.className || hit.tagName));
                        if (out.length > 20) break;
                    }
                    return out; }");
                var disabled = await page.EvaluateAsync<string[]>(
                    "() => [...document.querySelectorAll('.mto-page button[disabled]')].map(b => b.dataset.testid || b.textContent.trim()).filter(t => /^mto-(basis-open|bar-open|attention-open|readiness-open|tile-open|e2e-open|next-go)$/.test(t)).slice(0, 20)");
                // Functional: ONE click on the Testgrunnlag title must leave the page.
                var after = await ClicksToLeaveAsync(page.Locator("[data-testid=mto-basis-link]").First, page.Url);
                if (after > 0) { await page.EvaluateAsync("() => history.go(-1)"); await AddressAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal)); }
                List<string> console;
                lock (_s.ConsoleErrors) console = [.. _s.ConsoleErrors];
                probes.Add(new(name, viaHistory ? "history" : "header", destination, next, clicks, errorBar, [.. covered], [.. disabled], after, console));
            }
        }

        var evidence = Path.Combine(host.EvidenceDirectory, "clickability.json");
        Directory.CreateDirectory(host.EvidenceDirectory);
        await File.WriteAllTextAsync(evidence, JsonSerializer.Serialize(new { probes, skipped }, new JsonSerializerOptions { WriteIndented = true }));
        var problems = probes.Where(p => p.ClicksToLeave != 1 || p.ErrorBar || p.Covered.Count > 0 || p.DisabledFigureButtons.Count > 0 || p.ClicksToLeaveAfter != 1
            || p.Console.Count > 0 || p.NextStage?.Contains("took", StringComparison.Ordinal) == true).ToList();
        problems.Should().BeEmpty($"every figure link leaves with one click and Testoversikt stays clickable afterwards (details: {evidence})");
        probes.Should().NotBeEmpty();
        Clean();
    }

    /// <summary>Clicks <paramref name="link"/> until the address leaves <paramref name="from"/> (at most 3 clicks, 8 s each); 0 when it never did.</summary>
    private async Task<int> ClicksToLeaveAsync(ILocator link, string from)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try { await link.ClickAsync(new() { Timeout = 8000 }); }
            catch (TimeoutException) { continue; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 8000)
            {
                if (_s.Page.Url != from) return attempt;
                await Task.Delay(100);
            }
        }
        return 0;
    }
}
