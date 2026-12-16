using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 Technical Testing journey C (tool pages, every view): Integration Quality Review on the REAL M2LB (opt-in like
/// <see cref="RealM2lbProjectSourcesTests"/>). Review | Setup &amp; evidence | Skolenærvær (the pack tab), the subject selector, readiness,
/// legacy ?view= values and the old Skolenærvær route, reload keeps the view, no horizontal scroll at 390 px, and the read-only review with its
/// report (export, back to setup). Nothing leaves the machine: the review reads the imported source and configuration only.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class IntegrationQualityReviewRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-iqr-m2lb-" + Guid.NewGuid().ToString("N")[..8]);

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Every_view_of_Integration_Quality_Review_works_on_M2LB_and_the_read_only_review_gives_a_report()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var problems = new List<string>();
        var step = 0;
        try
        {
            // 1. The real M2LB is the current project (imported with its components through Project Sources unless it already is).
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);

            // 2. Review (the default view).
            await page.GotoAsync(Url("integration-quality-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var views = page.GetByTestId("iqr-views");
            try { await Assertions.Expect(page.Locator("[data-testid=iqr-views], [data-testid=iqr-error]").First).ToBeVisibleAsync(new() { Timeout = 120000 }); }
            catch (PlaywrightException) { }
            if (await views.CountAsync() == 0)
            {
                // IQR reviews the integrations of the active Target Environment: without one the page says so. A local one (no request is sent).
                var said = await page.GetByTestId("iqr-error").CountAsync() > 0 ? await page.GetByTestId("iqr-error").InnerTextAsync() : "still «Loading the active Target Environment…» after 120 s";
                output.WriteLine($"[{++step}] No active Target Environment: «{said}» → a local one is set (localStorage)");
                await Shot(page, "c-iqr-00-no-target.png");
                var settings = JsonSerializer.Serialize(JsonSerializer.Serialize(new
                {
                    profiles = new[] { new { id = "c-iqr-m2lb-qa", name = "M2LB QA (journey C)", environmentType = "QA", targetUrl = "https://m2lb-qa.example.test/",
                        authentication = new { requiresAuthentication = false, authenticationType = "None" }, integrations = Array.Empty<object>() } },
                    activeProfileId = "c-iqr-m2lb-qa",
                }));
                await page.EvaluateAsync($"() => localStorage.setItem('birknext:frontend-analysis-settings', {settings})");
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            }
            await Assertions.Expect(views).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("iqr-integrations-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("iqr-view-review")).ToHaveAttributeAsync("aria-current", "page");
            await Assertions.Expect(page.GetByTestId("iqr-group-coverage")).ToBeVisibleAsync();
            var tabs = await views.Locator("[data-key]").EvaluateAllAsync<string[]>("ts => ts.map(t => t.dataset.key + '=' + t.textContent.trim())");
            output.WriteLine($"[{++step}] Review: tabs {string.Join(" | ", tabs)}");
            tabs.Select(t => t.Split('=')[0]).Take(2).Should().Equal("review", "setup-evidence");
            var hasPack = tabs.Any(t => t.StartsWith("skolenaervaer="));
            output.WriteLine($"    Skolenærvær tab shown (pack applies to M2LB): {hasPack}");
            await Shot(page, "c-iqr-01-review.png");
            await NoHorizontalScrollAsync(page, "IQR Review", problems);

            // 3. Readiness: review readiness and active-test readiness are separate.
            var readiness = page.GetByTestId("iqr-readiness");
            if (await readiness.CountAsync() > 0)
            {
                output.WriteLine($"[{++step}] Readiness: state={await readiness.GetAttributeAsync("data-state")} · headline={await readiness.GetAttributeAsync("data-headline")}"
                    + $" · review={await page.GetByTestId("iqr-review-readiness").InnerTextAsync()} · active tests={await page.GetByTestId("iqr-active-tests-readiness").InnerTextAsync()}");
                if (await page.GetByTestId("iqr-attention-count").CountAsync() > 0) output.WriteLine("    " + await page.GetByTestId("iqr-attention-count").InnerTextAsync());
            }
            else if (await page.GetByTestId("iqr-zero-integrations").CountAsync() > 0)
                output.WriteLine($"[{++step}] Readiness: no integrations · {await page.GetByTestId("iqr-zero-integrations").InnerTextAsync()}");
            else problems.Add("Review shows neither readiness (iqr-readiness) nor the no-integrations state (iqr-zero-integrations).");
            await page.GetByTestId("iqr-review-landing").ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-iqr-02-readiness.png") });

            // 4. Subject selector: the selection is the scope (?integration=) and survives a reload.
            var selector = page.GetByTestId("iqr-subject-selector");
            if (await selector.CountAsync() > 0)
            {
                var options = await selector.Locator("option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent.trim()])");
                output.WriteLine($"[{++step}] Subject selector: {options.Length} options · {string.Join(" | ", options.Select(o => o[1]))}");
                options.Length.Should().BeGreaterThanOrEqualTo(3, "two or more integrations and «All enabled integrations»");
                var first = await selector.InputValueAsync();
                var other = options.Select(o => o[0]).First(v => v != first && v != "all");
                await selector.SelectOptionAsync(other);
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("integration=" + Regex.Escape(Uri.EscapeDataString(other))), new() { Timeout = 60000 });
                await Assertions.Expect(selector).ToHaveValueAsync(other, new() { Timeout = 60000 });
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("iqr-subject-selector")).ToHaveValueAsync(other, new() { Timeout = 240000 });
                output.WriteLine($"    chose «{options.First(o => o[0] == other)[1]}» → URL {page.Url}; kept after reload");
                await Shot(page, "c-iqr-03-subject.png");
                await page.GetByTestId("iqr-subject-selector").SelectOptionAsync("all");
                await Assertions.Expect(page.GetByTestId("iqr-subject-selector")).ToHaveValueAsync("all", new() { Timeout = 60000 });
                output.WriteLine("    «All enabled integrations» chosen for the run");
            }
            else output.WriteLine($"[{++step}] Subject selector: not shown (fewer than two integrations)");

            // 5. Setup & evidence: the view is in the URL and survives a reload.
            await page.GetByTestId("iqr-view-setup-evidence").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=setup-evidence"), new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("iqr-group-evidence")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("iqr-group-active-tests-view")).ToBeVisibleAsync(new() { Timeout = 120000 });
            var stages = await page.GetByTestId("iqr-stage").EvaluateAllAsync<string[]>("ss => ss.map(s => s.dataset.stage + ':' + (s.querySelector('[data-testid=iqr-stage-status]')?.textContent.trim() ?? '-'))");
            output.WriteLine($"[{++step}] Setup & evidence: stages {string.Join(" | ", stages)} · active execution {await page.GetByTestId("iqr-active-execution-state").InnerTextAsync()}");
            stages.Select(s => s.Split(':')[0]).Should().Contain(new[] { "integration", "binding", "contracts", "runtime" });
            await Shot(page, "c-iqr-04-setup-evidence.png");
            await NoHorizontalScrollAsync(page, "IQR Setup & evidence", problems);
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("iqr-view-setup-evidence")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("iqr-group-evidence")).ToBeVisibleAsync(new() { Timeout = 120000 });
            output.WriteLine("    reload keeps Setup & evidence");

            // 6. Skolenærvær (the pack tab; also opened by its view key when the tab is not listed).
            await page.GotoAsync(Url("integration-quality-review?view=skolenaervaer"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("iqr-extra-skolenaervaer")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("iqr-group-skolenaervaer")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            output.WriteLine($"[{++step}] Skolenærvær: {(await page.GetByTestId("iqr-group-skolenaervaer").InnerTextAsync()).Length} characters of pack content");
            await Shot(page, "c-iqr-05-skolenaervaer.png");
            await NoHorizontalScrollAsync(page, "IQR Skolenærvær", problems);
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("iqr-extra-skolenaervaer")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
            output.WriteLine("    reload keeps Skolenærvær");

            // 7. Older ?view= values open their new view.
            foreach (var (legacy, expected) in new[] { ("overview", "review"), ("coverage", "review"), ("test-verify", "setup-evidence"), ("integrations", "setup-evidence"),
                         ("extensions", "setup-evidence"), ("skolenærvær", "skolenaervaer"), ("no-such-view", "review") })
            {
                await page.GotoAsync(Url($"integration-quality-review?view={Uri.EscapeDataString(legacy)}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId($"iqr-view-{expected}")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
                output.WriteLine($"[{++step}] ?view={legacy} → {expected}");
            }

            // 8. The former Skolenærvær Testing page redirects to the tab and keeps its other query values.
            await page.GotoAsync(Url("extensions/skolenaervaer?tab=historikk"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("integration-quality-review\\?view=skolenaervaer&tab=historikk"), new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("iqr-extra-skolenaervaer")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
            output.WriteLine($"[{++step}] /extensions/skolenaervaer?tab=historikk → {page.Url}");
            await Shot(page, "c-iqr-06-legacy-redirect.png");

            // 9. Run the read-only review and read the report; export it; back to setup.
            await page.GotoAsync(Url("integration-quality-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("iqr-views")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("iqr-integrations-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
            var run = page.GetByTestId("iqr-run");
            if (await run.CountAsync() == 0)
            {
                var why = await page.GetByTestId("iqr-review-landing").InnerTextAsync();
                problems.Add("The review cannot run on M2LB (no «Run review»): " + why[..Math.Min(400, why.Length)]);
                output.WriteLine($"[{++step}] Run: NOT OFFERED");
            }
            else
            {
                output.WriteLine($"[{++step}] Run: «{(await run.InnerTextAsync()).Trim()}»");
                await Assertions.Expect(run).ToBeEnabledAsync(new() { Timeout = 120000 });
                await run.ClickAsync();
                var result = page.GetByTestId("iqr-result");
                await Assertions.Expect(result).ToBeVisibleAsync(new() { Timeout = 600000 });
                output.WriteLine($"    Outcome {await page.GetByTestId("iqr-outcome").InnerTextAsync()} · systems {await page.GetByTestId("iqr-result-systems").InnerTextAsync()}"
                    + $" · topics {await page.GetByTestId("iqr-result-topics").InnerTextAsync()} · domains {await page.GetByTestId("iqr-result-domains").InnerTextAsync()}"
                    + $" · findings {await page.GetByTestId("iqr-result-findings").InnerTextAsync()} · not assessed {await page.GetByTestId("iqr-result-not-assessed").InnerTextAsync()}"
                    + $" · runtime {await page.GetByTestId("iqr-result-runtime").InnerTextAsync()}");
                await Shot(page, "c-iqr-07-report.png");
                await NoHorizontalScrollAsync(page, "IQR report", problems);
                var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("iqr-export").ClickAsync());
                var file = Path.Combine(_folder, download.SuggestedFilename);
                Directory.CreateDirectory(_folder);
                await download.SaveAsAsync(file);
                var html = await File.ReadAllTextAsync(file);
                output.WriteLine($"    Export: {download.SuggestedFilename} · {html.Length} characters");
                download.SuggestedFilename.Should().EndWith(".html");
                html.Should().Contain("Integration");
                await page.GetByTestId("iqr-back").ClickAsync();
                await Assertions.Expect(page.GetByTestId("iqr-views")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("iqr-result")).ToHaveCountAsync(0);
                output.WriteLine("    Back to setup: the views are back");
                await Shot(page, "c-iqr-08-back.png");
            }

            pageErrors.Should().BeEmpty();
            problems.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-iqr-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url + (problems.Count > 0 ? " · problems: " + string.Join(" || ", problems) : "") + (pageErrors.Count > 0 ? " · page errors: " + string.Join(" || ", pageErrors) : ""));
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    private static Task Shot(IPage page, string name) => page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, name), FullPage = true });

    /// <summary>At 390 px the page scrolls only vertically (recorded in <paramref name="problems"/>); the viewport is restored to 1440 × 900.</summary>
    internal static async Task NoHorizontalScrollAsync(IPage page, string what, List<string> problems)
    {
        await page.SetViewportSizeAsync(390, 844);
        await page.WaitForTimeoutAsync(800);
        var widths = await page.EvaluateAsync<int[]>("() => [document.documentElement.scrollWidth, document.documentElement.clientWidth]");
        if (widths[0] > widths[1] + 1)
        {
            var wide = await page.EvaluateAsync<string>("() => [...document.querySelectorAll('main *')].filter(e => e.getBoundingClientRect().right > document.documentElement.clientWidth + 1).slice(0, 5).map(e => e.tagName.toLowerCase() + (e.dataset.testid ? '[' + e.dataset.testid + ']' : '') + '.' + String(e.className).split(' ')[0] + ' ' + Math.round(e.getBoundingClientRect().right)).join(', ')");
            problems.Add($"{what}: horizontal scroll at 390 px (scrollWidth {widths[0]} > {widths[1]}): {wide}");
            await page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "c-390-" + Regex.Replace(what.ToLowerInvariant(), "[^a-z0-9]+", "-") + ".png") });
        }
        await page.SetViewportSizeAsync(1440, 900);
    }
}

/// <summary>The real M2LB (with its components) as the current project, for the journey C classes (imported once per installation).</summary>
internal static class RealM2lb
{
    public static string Shots
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } d ? d : Path.Combine(Path.GetTempPath(), "birknext-shots");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static async Task EnsureCurrentAsync(IPage page, string folder, ITestOutputHelper output)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        try
        {
            // The import itself (named M2LB), not only its application: synthetic imports of M2LB's folders belong to application M2LB too.
            await Assertions.Expect(page.GetByTestId("pi-current-name")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^\\s*M2LB\\s*$"), new() { Timeout = 45000 });
            output.WriteLine("[setup] M2LB is already the current project");
            // Earlier journeys can leave a cut or changed M2LB snapshot as the analysis baseline while the
            // project name remains M2LB. Real-data reviews must explicitly restore the archive under test.
            await RealM2lbImport.UseAsAnalysisBaselineAsync(page);
            return;
        }
        catch (PlaywrightException) { }

        // 2026-12-12 (final hardening): the shared import (RealM2lbImport) chooses the M2LB chip when another project is current — the chip is then
        // not preselected («Bruk M2LB.zip som prosjektet» is offered); this helper expected it preselected and failed after other classes had
        // imported synthetic projects into the same database.
        var started = DateTime.UtcNow;
        var states = await RealM2lbImport.ImportAsync(page, folder);
        output.WriteLine($"[setup] Project Sources import ({(DateTime.UtcNow - started).TotalSeconds:0} s): {string.Join(" | ", states)}");
        await WorkspaceSavedAsync(page);
    }

    /// <summary>2026-12-13: after an import the workspace saves its documents («Saving workspace…»). Leaving the page while that save runs makes
    /// the save guard ask «Leave page?», which a browser under test dismisses, so the next page never opens (net::ERR_ABORTED, seen in
    /// IqrLocalVerificationTests under load). Wait, as a tester would, until nothing is unsaved.</summary>
    public static Task WorkspaceSavedAsync(IPage page) =>
        Assertions.Expect(page.GetByTestId("workspace-save-status")).ToHaveAttributeAsync("data-unsaved", "false", new() { Timeout = 120000 });
}
