using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12 (accept / dismiss findings) on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in like <see cref="DependencyAndPipelineReviewRealM2lbTests"/>):
/// on Dependency Review and on Pipeline Review a tester dismisses one open finding with a reason, sees the open count drop and the finding under
/// «Dismissed» with its reason and who, reloads (still dismissed), reviews again (still dismissed — the finding is unchanged) and undoes it (open
/// again, the count back). Nothing leaves the machine. The «changed content» case (fingerprint differs → open again with «Changed since …») needs a
/// second, edited import and is covered by FindingDecisionStoreTests (xUnit) and the Dependency/Pipeline Review decision bUnit tests.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class FindingDecisionsRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-decisions-m2lb-" + Guid.NewGuid().ToString("N")[..8]);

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
    private static Task Shot(IPage page, string name) => page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, name), FullPage = true });
    private static int Leading(string text) => int.Parse(Regex.Match(text, @"\d+").Value);

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Dismiss_reload_review_again_and_undo_a_finding_on_Dependency_Review_and_Pipeline_Review_of_M2LB()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var step = 0;
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);

            // ── Dependency Review ──
            // 1. Review M2LB's dependencies and open Findings.
            await page.GotoAsync(Url("dependency-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("dr-landing")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("dr-landing-primary")).ToContainTextAsync("M2LB", new() { Timeout = 60000 });
            // The landing opens M2LB's stored review (an earlier class may have made one) and keeps it on screen while «Review again» runs; the
            // new run then replaces it and opens on Summary. So wait for THIS review — a new run id and the button free again — before deciding.
            var landingRun = page.GetByTestId("dr-landing-run");
            await Assertions.Expect(landingRun).ToBeEnabledAsync(new() { Timeout = 240000 });
            var storedRun = await page.GetByTestId("dr-result").CountAsync() > 0 ? await page.GetByTestId("dr-result").GetAttributeAsync("data-run") : null;
            await landingRun.ClickAsync();
            if (storedRun is null) await Assertions.Expect(page.GetByTestId("dr-result")).ToBeVisibleAsync(new() { Timeout = 600000 });
            else await Assertions.Expect(page.GetByTestId("dr-result")).Not.ToHaveAttributeAsync("data-run", storedRun, new() { Timeout = 600000 });
            await Assertions.Expect(landingRun).ToBeEnabledAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("dr-landing-reviewed")).ToBeVisibleAsync(new() { Timeout = 120000 });
            var firstRun = await page.GetByTestId("dr-result").GetAttributeAsync("data-run");
            await page.GetByTestId("dr-findings").ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(page.GetByTestId("dr-decision-filter")).ToBeVisibleAsync(new() { Timeout = 60000 });
            var kpi = page.GetByTestId("dr-findings"); // 2026-12-15 (ReviewPage): the open finding cards; the summary counts the same list
            var before = int.Parse((await kpi.GetAttributeAsync("data-count"))!);
            var countBefore = (await page.GetByTestId("dr-findings-count").InnerTextAsync()).Trim();
            output.WriteLine($"[DR{++step}] Review {firstRun}: KPI «need review» {before} · Findings «{countBefore}» · filter «{(await page.GetByTestId("dr-decision-filter").InnerTextAsync()).Replace('\n', ' ')}»");
            before.Should().BeGreaterThan(0, "the real M2LB review has policy findings to decide on");
            Leading(countBefore).Should().Be(before);

            // 2. Dismiss the first open finding with a reason and a comment.
            var open = page.Locator("[data-testid=dr-decision][data-state=open]").First;
            var key = (await open.GetAttributeAsync("data-key"))!;
            var item = page.Locator("[data-testid=dr-decision-item]").Filter(new() { Has = page.Locator($"[data-testid=dr-decision][data-key=\"{key}\"]") }).First;
            output.WriteLine($"[DR{++step}] Dismiss «{key}» ({(await item.InnerTextAsync()).Split('\n')[0].Trim()})");
            (await open.GetByTestId("dr-decision-accept").GetAttributeAsync("title")).Should().Be("The finding is real and will be followed up. It stays open.");
            await open.GetByTestId("dr-decision-dismiss").ClickAsync();
            var confirm = page.GetByTestId("dr-decision-confirm");
            await Assertions.Expect(confirm).ToBeDisabledAsync();
            (await confirm.GetAttributeAsync("title")).Should().Be("Choose a reason first");
            await page.GetByTestId("dr-decision-reason").SelectOptionAsync("NotRelevant");
            await page.GetByTestId("dr-decision-note").FillAsync("Playwright: reviewed with the team, not relevant for M2LB");
            await Assertions.Expect(confirm).ToBeEnabledAsync();
            await confirm.ClickAsync();
            await Assertions.Expect(kpi).ToHaveAttributeAsync("data-count", (before - 1).ToString(), new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("dr-findings-count")).ToContainTextAsync($"{before - 1} finding");
            await Assertions.Expect(page.GetByTestId("dr-decision-dismissed-count")).ToContainTextAsync("1 dismissed");
            await Assertions.Expect(page.Locator($"[data-testid=dr-decision][data-key=\"{key}\"]")).ToHaveCountAsync(0);
            output.WriteLine($"[DR{++step}] Open count {before} → {before - 1}; «{(await page.GetByTestId("dr-decision-dismissed-count").InnerTextAsync()).Trim()}»");
            await Shot(page, "fd-dr-01-dismissed.png");

            // 3. Under «Dismissed»: reason, comment and who.
            await page.Locator("[data-testid=dr-decision-filter] [data-key=Dismissed]").ClickAsync();
            var dismissed = page.Locator($"[data-testid=dr-decision][data-key=\"{key}\"]");
            await Assertions.Expect(dismissed).ToHaveAttributeAsync("data-state", "dismissed");
            var summary = (await dismissed.GetByTestId("dr-decision-summary").InnerTextAsync()).Trim();
            summary.Should().MatchRegex(@"^Dismissed \(Not relevant\) on \d{4}-\d\d-\d\d \d\d:\d\d UTC by .+");
            await Assertions.Expect(dismissed.GetByTestId("dr-decision-comment")).ToContainTextAsync("not relevant for M2LB");
            output.WriteLine($"[DR{++step}] Dismissed filter: «{summary}»");
            await Shot(page, "fd-dr-02-dismissed-filter.png");

            // 4. Reload: the stored review opens and the finding is still dismissed.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("dr-result")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(kpi).ToHaveAttributeAsync("data-count", (before - 1).ToString(), new() { Timeout = 60000 });
            await page.GetByTestId("dr-findings").ScrollIntoViewIfNeededAsync();
            await page.Locator("[data-testid=dr-decision-filter] [data-key=Dismissed]").ClickAsync();
            await Assertions.Expect(page.Locator($"[data-testid=dr-decision][data-key=\"{key}\"]")).ToHaveAttributeAsync("data-state", "dismissed", new() { Timeout = 60000 });
            output.WriteLine($"[DR{++step}] Reload: KPI {before - 1}, «{key}» still dismissed");

            // 5. Review again (a new run of the same files): the unchanged finding keeps its dismissal.
            await page.GetByTestId("dr-landing-run").ClickAsync();
            await Assertions.Expect(page.GetByTestId("dr-result")).Not.ToHaveAttributeAsync("data-run", firstRun!, new() { Timeout = 600000 });
            var secondRun = await page.GetByTestId("dr-result").GetAttributeAsync("data-run");
            await Assertions.Expect(kpi).ToHaveAttributeAsync("data-count", (before - 1).ToString(), new() { Timeout = 60000 });
            await page.GetByTestId("dr-findings").ScrollIntoViewIfNeededAsync();
            await page.Locator("[data-testid=dr-decision-filter] [data-key=Dismissed]").ClickAsync();
            var again = page.Locator($"[data-testid=dr-decision][data-key=\"{key}\"]");
            await Assertions.Expect(again).ToHaveAttributeAsync("data-state", "dismissed", new() { Timeout = 60000 });
            await Assertions.Expect(again).ToHaveAttributeAsync("data-stale", "false");
            output.WriteLine($"[DR{++step}] Review again ({firstRun} → {secondRun}): KPI {before - 1}, «{key}» still dismissed (unchanged)");

            // 6. Undo: open again, the count back.
            await again.GetByTestId("dr-decision-undo").ClickAsync();
            await Assertions.Expect(kpi).ToHaveTextAsync(before.ToString(), new() { Timeout = 60000 });
            await page.Locator("[data-testid=dr-decision-filter] [data-key=OpenAndAccepted]").ClickAsync();
            await Assertions.Expect(page.Locator($"[data-testid=dr-decision][data-key=\"{key}\"]")).ToHaveAttributeAsync("data-state", "open");
            await Assertions.Expect(page.GetByTestId("dr-decision-dismissed-count")).ToHaveCountAsync(0);
            output.WriteLine($"[DR{++step}] Undo: KPI back to {before}, «{key}» open");
            await Shot(page, "fd-dr-03-undone.png");

            // ── Pipeline Review ──
            step = 0;
            await page.GotoAsync(Url("pipeline-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            var tabs = page.GetByTestId("pr-tabs");
            await Assertions.Expect(tabs).ToBeVisibleAsync(new() { Timeout = 240000 });
            var metric = page.Locator("[data-testid=pr-summary-card][data-key=findings]");
            var metricBefore = Leading(await metric.InnerTextAsync());
            await tabs.Locator("[data-key=gaps]").ClickAsync();
            var openCount = page.GetByTestId("pr-findings-open-count");
            await Assertions.Expect(page.GetByTestId("pr-decision-filter")).ToBeVisibleAsync(new() { Timeout = 60000 });
            var prBefore = Leading(await openCount.InnerTextAsync());
            output.WriteLine($"[PR{++step}] Source «{await page.GetByTestId("pr-source-name").InnerTextAsync()}»: {prBefore} open findings (overview metric {metricBefore})"
                + $" · filter «{(await page.GetByTestId("pr-decision-filter").InnerTextAsync()).Replace('\n', ' ')}»");
            prBefore.Should().BeGreaterThan(0, "the real M2LB pipelines have review findings");
            metricBefore.Should().Be(prBefore);

            // 7. Open the first group and dismiss its first open finding.
            var group = page.GetByTestId("pr-gap-group").First;
            await group.Locator("summary").First.ClickAsync();
            var prOpen = group.Locator("[data-testid=pr-decision][data-state=open]").First;
            await Assertions.Expect(prOpen).ToBeVisibleAsync(new() { Timeout = 30000 });
            var prKey = (await prOpen.GetAttributeAsync("data-key"))!;
            output.WriteLine($"[PR{++step}] Dismiss «{prKey}» in group «{(await group.Locator("summary").First.InnerTextAsync()).Split('\n')[0].Trim()}»");
            await prOpen.GetByTestId("pr-decision-dismiss").ClickAsync();
            await Assertions.Expect(page.GetByTestId("pr-decision-confirm")).ToBeDisabledAsync();
            await page.GetByTestId("pr-decision-reason").SelectOptionAsync("AcceptedRisk");
            await page.GetByTestId("pr-decision-note").FillAsync("Playwright: accepted for now, tracked in the backlog");
            await page.GetByTestId("pr-decision-confirm").ClickAsync();
            await Assertions.Expect(openCount).ToHaveTextAsync((prBefore - 1).ToString(), new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("pr-decision-dismissed-count")).ToContainTextAsync("1 dismissed");
            await Assertions.Expect(page.Locator($"[data-testid=pr-decision][data-key=\"{prKey}\"]")).ToHaveCountAsync(0);
            output.WriteLine($"[PR{++step}] Open count {prBefore} → {prBefore - 1}");
            await Shot(page, "fd-pr-01-dismissed.png");

            // 8. Under «Dismissed»: reason, comment and who; the overview metric leaves it out.
            await page.Locator("[data-testid=pr-decision-filter] [data-key=Dismissed]").ClickAsync();
            var prDismissed = page.Locator($"[data-testid=pr-decision][data-key=\"{prKey}\"]");
            await Assertions.Expect(prDismissed).ToHaveCountAsync(1);
            await Assertions.Expect(prDismissed).ToHaveAttributeAsync("data-state", "dismissed");
            var prSummary = (await prDismissed.GetByTestId("pr-decision-summary").TextContentAsync() ?? "").Trim();
            prSummary.Should().MatchRegex(@"^Dismissed \(Accepted risk\) on \d{4}-\d\d-\d\d \d\d:\d\d UTC by .+");
            (await prDismissed.GetByTestId("pr-decision-comment").TextContentAsync()).Should().Contain("tracked in the backlog");
            output.WriteLine($"[PR{++step}] Dismissed filter: «{prSummary}»");
            await tabs.Locator("[data-key=overview]").ClickAsync();
            await Assertions.Expect(metric).ToContainTextAsync((prBefore - 1).ToString());
            output.WriteLine($"[PR{++step}] Overview «Review findings» {metricBefore} → {prBefore - 1}");

            // 9. Reload (a new visit: Pipeline Review derives the review from the snapshot again) — still dismissed, count still lower.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(metric).ToContainTextAsync((prBefore - 1).ToString(), new() { Timeout = 60000 });
            await tabs.Locator("[data-key=gaps]").ClickAsync();
            await Assertions.Expect(openCount).ToHaveTextAsync((prBefore - 1).ToString(), new() { Timeout = 60000 });
            await page.Locator("[data-testid=pr-decision-filter] [data-key=Dismissed]").ClickAsync();
            var prAgain = page.Locator($"[data-testid=pr-decision][data-key=\"{prKey}\"]");
            await Assertions.Expect(prAgain).ToHaveAttributeAsync("data-state", "dismissed", new() { Timeout = 60000 });
            await Assertions.Expect(prAgain).ToHaveAttributeAsync("data-stale", "false");
            output.WriteLine($"[PR{++step}] Reload / review again: {prBefore - 1} open, «{prKey}» still dismissed (unchanged)");

            // 10. Undo: open again.
            var prGroup = page.GetByTestId("pr-gap-group").Filter(new() { Has = prAgain }).First;
            if (await prGroup.GetAttributeAsync("open") is null) await prGroup.Locator("summary").First.ClickAsync();
            await prAgain.GetByTestId("pr-decision-undo").ClickAsync();
            await Assertions.Expect(openCount).ToHaveTextAsync(prBefore.ToString(), new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("pr-decision-dismissed-count")).ToHaveCountAsync(0);
            await page.Locator("[data-testid=pr-decision-filter] [data-key=OpenAndAccepted]").ClickAsync();
            await Assertions.Expect(page.Locator($"[data-testid=pr-decision][data-key=\"{prKey}\"]")).ToHaveAttributeAsync("data-state", "open");
            output.WriteLine($"[PR{++step}] Undo: {prBefore} open, «{prKey}» open");
            await Shot(page, "fd-pr-02-undone.png");

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(RealM2lb.Shots, "fd-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url + (pageErrors.Count > 0 ? " · page errors: " + string.Join(" || ", pageErrors) : ""));
            throw;
        }
        finally { await page.CloseAsync(); }
    }
}
