using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-13 (Data Quality overhaul; user: «this feature also needs overhauling + UI fixes») on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in
/// like <see cref="FindingDecisionsRealM2lbTests"/>): a tester opens System Settings › Data Quality, sees M2LB by name (never «import:…»), the
/// specification catalog as «Revision N · imported dd.MM.yyyy HH:mm», the three checks as cards, Start check says why it is disabled when no check
/// is chosen, runs all checks, sees progress in the action bar and then the result card (outcome, counts, checks by group, the dashboard figures as
/// the browser shows them) and the run in Recent checks by project name. The page stays still afterwards and has no horizontal scroll at 390 px.
/// Read-only: nothing in the project is changed and nothing leaves the machine.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class DataQualityRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-dq-m2lb-" + Guid.NewGuid().ToString("N")[..8]);
    private static readonly string[] KnownStatuses = ["Pass", "Fail", "Warning", "Inconclusive", "NotVerified"];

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
    private static Task<bool> HorizontalScrollAsync(IPage page) => page.EvaluateAsync<bool>("document.documentElement.scrollWidth > document.documentElement.clientWidth");

    /// <summary>When the page scrolls sideways: the innermost elements past the right edge (outside any scroll box), with their parents, so a
    /// failure names what is too wide.</summary>
    private static async Task<string> TooWideAsync(IPage page) => !await HorizontalScrollAsync(page) ? "" : " — too wide: " + await page.EvaluateAsync<string>("""
        () => {
          const w = document.documentElement.clientWidth, out = [];
          const name = e => e.tagName.toLowerCase() + (e.dataset.testid ? `[${e.dataset.testid}]` : '') + (typeof e.className === 'string' && e.className ? '.' + e.className.trim().split(/\s+/).slice(0, 2).join('.') : '');
          const scrolls = e => { for (let p = e.parentElement; p; p = p.parentElement) { const o = getComputedStyle(p).overflowX; if (o === 'auto' || o === 'scroll' || o === 'hidden') return true; } return false; };
          for (const e of document.querySelectorAll('body *')) {
            const r = e.getBoundingClientRect();
            if (r.width === 0 || r.right <= w + 1 || scrolls(e)) continue;
            if ([...e.children].some(c => c.getBoundingClientRect().right > w + 1)) continue;
            const path = []; for (let p = e; p && p !== document.body && path.length < 5; p = p.parentElement) path.push(name(p));
            out.push(`${path.join(' < ')} (right ${Math.round(r.right)} px, width ${Math.round(r.width)} px)`);
            if (out.length >= 6) break;
          }
          return out.join(' | ');
        }
        """);

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Run_all_Data_Quality_checks_on_M2LB_and_read_the_result_by_project_name()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var step = 0;
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);

            // 1. Open System Settings › Data Quality: nothing runs on open.
            await page.GotoAsync(Url("admin/system-settings?section=data-quality"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("dq-setup")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("dq-purpose")).ToHaveTextAsync("Check that an imported project's numbers and texts are read correctly — nothing is changed.");
            await Assertions.Expect(page.GetByTestId("dq-progress")).ToHaveCountAsync(0);

            // 2. The project is M2LB by name, chosen because it is the open project; the internal key is never shown.
            var picker = page.GetByTestId("dq-project");
            var chosen = await picker.InputValueAsync();
            chosen.Should().NotBeNullOrEmpty("the open project is chosen first");
            var chosenText = (await picker.Locator($"option[value=\"{chosen}\"]").InnerTextAsync()).Trim();
            output.WriteLine($"[DQ{++step}] Project «{chosenText}»");
            chosenText.Should().StartWith("M2LB").And.Contain("imported").And.NotContain("import:");
            (await page.GetByTestId("dq").InnerTextAsync()).Should().NotContain("import:import-", "the internal key is never shown");

            // 3. The catalog is a plain revision and date; the fingerprint is small with its full form in the tooltip.
            var catalog = (await page.Locator("[data-testid=dq-baseline] .ui-fact-row-value").InnerTextAsync()).Trim();
            output.WriteLine($"[DQ{++step}] Catalog «{catalog}»");
            catalog.Should().MatchRegex(@"^Revision \d+ · imported \d\d\.\d\d\.\d{4} \d\d:\d\d$");
            var hash = page.Locator("[data-testid=dq-baseline] .ui-fact-row-secondary");
            if (await hash.CountAsync() > 0) (await hash.GetAttributeAsync("title")).Should().StartWith("Archive fingerprint (SHA-256): ");

            // 4. Three checks as cards; none chosen → Start says why; all chosen → Start is enabled.
            var boxes = page.GetByTestId("dq-category");
            await Assertions.Expect(boxes).ToHaveCountAsync(3);
            await Assertions.Expect(page.GetByTestId("dq-heavier")).ToHaveCountAsync(1);
            await page.GetByTestId("dq-select-none").ClickAsync();
            await Assertions.Expect(page.GetByTestId("dq-start")).ToBeDisabledAsync();
            await Assertions.Expect(page.GetByTestId("dq-start-why")).ToHaveTextAsync("Choose at least one check.");
            await page.GetByTestId("dq-select-all").ClickAsync();
            for (var i = 0; i < 3; i++) await Assertions.Expect(boxes.Nth(i)).ToBeCheckedAsync();
            await Assertions.Expect(page.GetByTestId("dq-start")).ToBeEnabledAsync();
            await Assertions.Expect(page.GetByTestId("dq-start-why")).ToHaveCountAsync(0);
            await Assertions.Expect(page.GetByTestId("dq-workload")).ToContainTextAsync("3 checks on M2LB");
            output.WriteLine($"[DQ{++step}] Summary «{(await page.GetByTestId("dq-workload").InnerTextAsync()).Trim()}»");
            await Shot(page, "dq-01-setup.png");
            await page.SetViewportSizeAsync(390, 844);
            (await HorizontalScrollAsync(page)).Should().BeFalse("the setup fits a 390 px phone" + await TooWideAsync(page));
            await Shot(page, "dq-02-setup-390.png");
            await page.SetViewportSizeAsync(1440, 900);

            // 5. Start: progress shows in the action bar, then the result card.
            await page.GetByTestId("dq-start").ClickAsync();
            await Assertions.Expect(page.GetByTestId("dq-progress")).ToBeVisibleAsync(new() { Timeout = 60000 });
            var outcome = await WaitAnyAsync(page, 900000, "dq-result", "dq-run-error", "dq-error");
            if (outcome != "dq-result") throw new Xunit.Sdk.XunitException($"The check did not finish with a result: {await page.GetByTestId(outcome ?? "dq").InnerTextAsync()}");
            await Assertions.Expect(page.GetByTestId("dq-progress")).ToHaveAttributeAsync("data-state", "Completed");
            await Assertions.Expect(page.GetByTestId("dq-result").Locator(".ui-card-title")).ToContainTextAsync("Result · M2LB");
            await Assertions.Expect(page.GetByTestId("dq-count")).ToHaveCountAsync(5);
            var verdict = (await page.GetByTestId("dq-outcome").InnerTextAsync()).Trim();
            var checks = page.GetByTestId("dq-check");
            var total = await checks.CountAsync();
            total.Should().BeGreaterThan(0, "a full run reports checks");
            var statuses = new List<string>();
            for (var i = 0; i < total; i++) statuses.Add(await checks.Nth(i).GetAttributeAsync("data-status") ?? "");
            statuses.Should().OnlyContain(s => KnownStatuses.Contains(s));
            // 2026-12-13 (status honesty): the outcome pill is never greener than its checks — «Passed» (green) only when every check passed;
            // checks that could not be verified make it amber «Passed with N not verified».
            int Count(string s) => statuses.Count(x => x == s);
            var (expectedText, expectedColor) =
                Count("Fail") > 0 ? ("Failed", "Danger")
                : Count("Warning") + Count("Inconclusive") > 0 ? ("Needs a look", "Warning")
                : Count("Pass") == 0 ? ("Not verified", "Neutral")
                : Count("NotVerified") > 0 ? ($"Passed with {Count("NotVerified")} not verified", "Warning")
                : ("Passed", "Success");
            verdict.Should().Be(expectedText, $"the outcome follows the checks ({string.Join(", ", statuses.GroupBy(s => s).Select(g => $"{g.Key} {g.Count()}"))})");
            await Assertions.Expect(page.GetByTestId("dq-outcome")).ToHaveAttributeAsync("data-color", expectedColor);
            var groups = page.GetByTestId("dq-group");
            (await groups.CountAsync()).Should().BeGreaterThan(0);
            output.WriteLine($"[DQ{++step}] Outcome «{verdict}» · {total} checks in {await groups.CountAsync()} groups · " +
                string.Join(", ", statuses.GroupBy(s => s).Select(g => $"{g.Key} {g.Count()}")));
            (await page.GetByTestId("dq-next").InnerTextAsync()).Trim().Should().NotBeEmpty("the result always says what to do next");

            // 6. The dashboard figures as the browser shows them (only for a Spec Kit catalog: OpenSpec replaces those checks).
            if (await page.GetByTestId("dq-ui").CountAsync() > 0)
            {
                await Assertions.Expect(page.GetByTestId("dq-ui-row").First).ToBeVisibleAsync(new() { Timeout = 180000 });
                output.WriteLine($"[DQ{++step}] Dashboard figures in the browser: {await page.GetByTestId("dq-ui-row").CountAsync()}");
            }

            // 7. A group with a difference is open; opening a check shows what was compared.
            var firstCheck = checks.First;
            var firstGroup = groups.Filter(new() { Has = firstCheck }).First;
            if (await firstGroup.GetAttributeAsync("open") is null) await firstGroup.Locator("summary").First.ClickAsync();
            await firstCheck.GetByTestId("dq-check-toggle").ClickAsync();
            await Assertions.Expect(page.GetByTestId("dq-check-detail").First).ToContainTextAsync("Counting rule:");

            // 8. Recent checks: the run by project name, with its outcome.
            var recent = page.GetByTestId("dq-recent-run").First;
            await Assertions.Expect(recent).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(recent.GetByTestId("dq-recent-project")).ToHaveTextAsync("M2LB");
            output.WriteLine($"[DQ{++step}] Recent «{(await recent.InnerTextAsync()).Replace('\t', ' ').Replace('\n', ' ').Trim()}»");

            // 9. Still, and no horizontal scroll on a phone.
            await StableRender.AssertStableAsync(page, "Data Quality result");
            await Shot(page, "dq-03-result.png");
            await page.SetViewportSizeAsync(390, 844);
            (await HorizontalScrollAsync(page)).Should().BeFalse("the result fits a 390 px phone (wide tables scroll inside their own box)" + await TooWideAsync(page));
            await Shot(page, "dq-04-result-390.png");

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "dq-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url + (pageErrors.Count > 0 ? " · page errors: " + string.Join(" || ", pageErrors) : ""));
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    /// <summary>The first of these test ids to appear, or null after <paramref name="timeoutMs"/>.</summary>
    private static async Task<string?> WaitAnyAsync(IPage page, int timeoutMs, params string[] testIds)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var id in testIds)
                if (await page.GetByTestId(id).CountAsync() > 0 && await page.GetByTestId(id).First.IsVisibleAsync()) return id;
            await page.WaitForTimeoutAsync(1000);
        }
        return null;
    }
}
