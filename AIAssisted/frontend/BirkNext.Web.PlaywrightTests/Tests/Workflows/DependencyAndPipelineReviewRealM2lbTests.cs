using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 Technical Testing journey C (tool pages, every view) on the REAL M2LB (opt-in like <see cref="RealM2lbProjectSourcesTests"/>):
/// Dependency Review reviews M2LB's newest snapshot and every result section, KPI and the HTML export work; Pipeline Review shows every section
/// tab of the review and the Testplans view, and a reload keeps the view. No horizontal scroll at 390 px. Nothing leaves the machine.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class DependencyAndPipelineReviewRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-drpr-m2lb-" + Guid.NewGuid().ToString("N")[..8]);

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";
    private static Task Shot(IPage page, string name) => page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, name), FullPage = true });

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Dependency_Review_and_Pipeline_Review_show_every_section_and_view_on_M2LB()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var problems = new List<string>();
        var step = 0;
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);

            // ── Dependency Review ──
            // 1. The landing names M2LB's newest snapshot and what the review reads.
            await page.GotoAsync(Url("dependency-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var landing = page.GetByTestId("dr-landing");
            await Assertions.Expect(landing).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("dr-landing-primary")).ToContainTextAsync("M2LB", new() { Timeout = 60000 });
            var included = await page.GetByTestId("dr-landing-included").EvaluateAllAsync<string[]>("ts => ts.map(t => t.dataset.repository + (t.dataset.pending === 'true' ? ' (pending)' : ''))");
            var offered = await page.Locator("[data-testid=dr-landing-include], [data-testid=dr-landing-include-infra]").EvaluateAllAsync<string[]>("bs => bs.map(b => b.dataset.repository)");
            output.WriteLine($"[DR{++step}] Landing: snapshot {await landing.GetAttributeAsync("data-snapshot")} · primary «{(await page.GetByTestId("dr-landing-primary").InnerTextAsync()).Trim()}»"
                + $" · included [{string.Join(", ", included)}] · offered [{string.Join(", ", offered)}] · state «{(await page.Locator("[data-testid=dr-landing-reviewed], [data-testid=dr-landing-not-reviewed]").First.InnerTextAsync()).Trim()}»");
            await Shot(page, "c-dr-01-landing.png");

            // 2. Review M2LB's dependencies (a stored, read-only review of the imported files).
            var runButton = page.GetByTestId("dr-landing-run");
            await Assertions.Expect(runButton).ToBeEnabledAsync(new() { Timeout = 240000 });
            output.WriteLine($"[DR{++step}] Run: «{(await runButton.InnerTextAsync()).Trim()}»");
            var result = page.GetByTestId("dr-result");
            // A stored review stays on screen while «Review again» runs: wait for THIS review (a new run id, the button free again).
            var storedRun = await result.CountAsync() > 0 ? await result.GetAttributeAsync("data-run") : null;
            var started = DateTime.UtcNow;
            await runButton.ClickAsync();
            if (storedRun is null) await Assertions.Expect(result).ToBeVisibleAsync(new() { Timeout = 600000 });
            else await Assertions.Expect(result).Not.ToHaveAttributeAsync("data-run", storedRun, new() { Timeout = 600000 });
            await Assertions.Expect(runButton).ToBeEnabledAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("dr-landing-reviewed")).ToBeVisibleAsync(new() { Timeout = 120000 });
            var kpis = (await page.GetByTestId("dr-kpis").InnerTextAsync()).Replace('\n', ' ');
            output.WriteLine($"    reviewed in {(DateTime.UtcNow - started).TotalSeconds:0} s · {await page.GetByTestId("dr-result-identity").InnerTextAsync()} · KPIs: {kpis}");
            await Shot(page, "c-dr-02-result.png");

            // 3. The KPIs open their sections.
            await page.GetByTestId("dr-kpi-rules").ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=dr-section][data-section=rules]")).ToHaveAttributeAsync("aria-current", "true");
            await page.GetByTestId("dr-kpi-findings").ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=dr-section][data-section=findings]")).ToHaveAttributeAsync("aria-current", "true");
            output.WriteLine($"[DR{++step}] KPI «Renovate rules» → rules, KPI «need review» → findings");

            // 4. Every section (including Automation) opens and shows its content.
            var sections = await page.GetByTestId("dr-section").EvaluateAllAsync<string[][]>("bs => bs.map(b => [b.dataset.section, b.textContent.trim()])");
            output.WriteLine($"[DR{++step}] Sections: {string.Join(" | ", sections.Select(s => s[1]))}");
            sections.Select(s => s[0]).Should().Equal("summary", "automation", "rules", "findings", "mapping", "simulation", "usage", "versions", "supply-chain", "policy", "scope", "technical", "history");
            foreach (var section in sections)
            {
                var before = pageErrors.Count;
                var tab = page.Locator($"[data-testid=dr-section][data-section={section[0]}]");
                await tab.ClickAsync();
                await Assertions.Expect(tab).ToHaveAttributeAsync("aria-current", "true");
                await page.WaitForTimeoutAsync(300);
                var text = await result.InnerTextAsync();
                output.WriteLine($"    {section[0]}: {text.Length} characters in the result{(pageErrors.Count > before ? " · PAGE ERROR" : "")}");
                if (section[0] == "automation") await Assertions.Expect(page.GetByTestId("dr-automation")).ToBeVisibleAsync(new() { Timeout = 60000 });
                if (section[0] == "summary") await Assertions.Expect(page.GetByTestId("dr-summary")).ToBeVisibleAsync();
                await Shot(page, $"c-dr-03-section-{section[0]}.png");
            }
            await page.Locator("[data-testid=dr-section][data-section=summary]").ClickAsync();
            await RealM2lbChecks.NoHorizontalScrollAsync(page, "Dependency Review result", problems);

            // 5. Export the review as HTML.
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("dr-export").ClickAsync());
            Directory.CreateDirectory(_folder);
            var file = Path.Combine(_folder, download.SuggestedFilename);
            await download.SaveAsAsync(file);
            var html = await File.ReadAllTextAsync(file);
            output.WriteLine($"[DR{++step}] Export: {download.SuggestedFilename} · {html.Length} characters");
            download.SuggestedFilename.Should().StartWith("dependency-review-").And.EndWith(".html");
            html.Should().Contain("M2LB");

            // 6. A deep link opens a section; a reload shows the stored review again.
            await page.GotoAsync(Url("dependency-review?section=automation"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("[data-testid=dr-section][data-section=automation]")).ToHaveAttributeAsync("aria-current", "true", new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("dr-automation")).ToBeVisibleAsync(new() { Timeout = 60000 });
            output.WriteLine($"[DR{++step}] ?section=automation opens Automation on the stored review");

            // ── Pipeline Review ──
            // 7. Review view: M2LB's snapshot with pipelines is reviewed.
            step = 0;
            await page.GotoAsync(Url("pipeline-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.Locator("[data-testid=pr-page-views] [data-key=review]")).ToHaveAttributeAsync("aria-current", "page");
            var prTabs = page.GetByTestId("pr-tabs");
            await Assertions.Expect(prTabs).ToBeVisibleAsync(new() { Timeout = 240000 });
            output.WriteLine($"[PR{++step}] Review: source «{await page.GetByTestId("pr-source-name").InnerTextAsync()}» · status «{(await page.GetByTestId("pr-status").InnerTextAsync()).Trim()}»"
                + $" · readiness «{(await page.GetByTestId("pr-review-readiness").InnerTextAsync()).Trim()}» · providers «{await page.GetByTestId("pr-provider-fact").InnerTextAsync()}»");
            await Shot(page, "c-pr-01-review.png");
            await RealM2lbChecks.NoHorizontalScrollAsync(page, "Pipeline Review overview", problems);

            // 8. Every section tab.
            var keys = await prTabs.Locator("[data-key]").EvaluateAllAsync<string[]>("ts => ts.map(t => t.dataset.key)");
            output.WriteLine($"[PR{++step}] Section tabs: {string.Join(", ", keys)}");
            keys.Should().Equal("overview", "flow", "gaps", "tests", "security", "environments", "dependencies", "changes");
            foreach (var key in keys)
            {
                var before = pageErrors.Count;
                var tab = prTabs.Locator($"[data-key={key}]");
                await tab.ClickAsync();
                await Assertions.Expect(tab).ToHaveAttributeAsync("aria-selected", "true");
                await page.WaitForTimeoutAsync(300);
                if (key == "security") await Assertions.Expect(page.GetByTestId("pr-security")).ToBeVisibleAsync(new() { Timeout = 60000 });
                var main = await page.GetByTestId("pr-page").InnerTextAsync();
                var placeholder = await page.GetByTestId("pr-placeholder").CountAsync();
                output.WriteLine($"    {key}: {main.Length} characters{(placeholder > 0 ? " · placeholder" : "")}{(pageErrors.Count > before ? " · PAGE ERROR" : "")}");
                if (placeholder > 0) problems.Add($"Pipeline Review «{key}» shows a placeholder on a reviewed M2LB snapshot");
                await Shot(page, $"c-pr-02-tab-{key}.png");
            }

            // 9. Export menu offers the report.
            await page.GetByTestId("pr-export-toggle").ClickAsync();
            var exportItems = await page.Locator("[data-testid=pr-export] .export-menu-item").EvaluateAllAsync<string[]>("is => is.map(i => i.textContent.trim())");
            output.WriteLine($"[PR{++step}] Export menu: {string.Join(" | ", exportItems)}");
            exportItems.Should().NotBeEmpty();
            await page.GetByTestId("pr-export-toggle").ClickAsync();

            // 10. ?view=security opens the review on Security.
            await page.GotoAsync(Url("pipeline-review?view=security"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("[data-testid=pr-tabs] [data-key=security]")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 240000 });
            output.WriteLine($"[PR{++step}] ?view=security → Security tab · {await page.GetByTestId("pr-security-check").CountAsync()} checks");

            // 11. Testplans view, kept after a reload.
            await page.Locator("[data-testid=pr-page-views] [data-key=testplans]").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("pipeline-review\\?view=testplans"), new() { Timeout = 60000 });
            await Assertions.Expect(page.Locator("[data-testid=pr-page-views] [data-key=testplans]")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("pr-tabs")).ToHaveCountAsync(0);
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await Assertions.Expect(page.Locator("[data-testid=prt-plan], [data-testid=prt-record], [data-testid=prt-empty], [data-testid=prt-none], [data-testid=prt-refresh]").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            var plans = await page.GetByTestId("prt-plan").EvaluateAllAsync<string[]>("ps => ps.map(p => p.textContent.trim().split('\\n')[0])");
            output.WriteLine($"[PR{++step}] Testplans: {plans.Length} plan(s) {string.Join(" | ", plans)} · {await page.GetByTestId("prt-case").CountAsync()} case(s)");
            await Shot(page, "c-pr-03-testplans.png");
            await RealM2lbChecks.NoHorizontalScrollAsync(page, "Pipeline Review testplans", problems);
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("[data-testid=pr-page-views] [data-key=testplans]")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
            await Assertions.Expect(page.Locator("[data-testid=prt-plan], [data-testid=prt-record], [data-testid=prt-empty], [data-testid=prt-none], [data-testid=prt-refresh]").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            output.WriteLine($"[PR{++step}] reload keeps Testplans");

            // 12. Back to Review by its tab.
            await page.Locator("[data-testid=pr-page-views] [data-key=review]").ClickAsync();
            await Assertions.Expect(page.GetByTestId("pr-tabs")).ToBeVisibleAsync(new() { Timeout = 240000 });
            output.WriteLine($"[PR{++step}] Review tab → the review again ({page.Url})");

            pageErrors.Should().BeEmpty();
            problems.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-drpr-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url + (problems.Count > 0 ? " · problems: " + string.Join(" || ", problems) : "") + (pageErrors.Count > 0 ? " · page errors: " + string.Join(" || ", pageErrors) : ""));
            throw;
        }
        finally { await page.CloseAsync(); }
    }
}

/// <summary>Shared checks of the journey C classes.</summary>
internal static class RealM2lbChecks
{
    public static Task NoHorizontalScrollAsync(IPage page, string what, List<string> problems) =>
        IntegrationQualityReviewRealM2lbTests.NoHorizontalScrollAsync(page, what, problems);
}
