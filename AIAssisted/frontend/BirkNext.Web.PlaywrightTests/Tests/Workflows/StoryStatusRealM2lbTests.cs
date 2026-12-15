using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12 (user decision): «Brukerhistorier» on Testoversikt after a new import, on REAL data — two small cuts of the real M2LB.zip
/// (journey-data/story-status/build-storystatus-zips.ps1, written next to it; the ZIPs are git-ignored and run-workflow-tests.ps1 builds them):
/// <list type="bullet">
/// <item>M2LB-storystatus-v1.zip: Frontend 002 and 009, Proxy 001 and the Proxy source, with their real, mixed task status.</item>
/// <item>M2LB-storystatus-v2.zip: the next version — 009 US1 and US4 and Proxy US1 have every task ticked, and 009 US6 and Proxy US4 are new.</item>
/// </list>
/// Both are imported as M2LB.zip through Project Sources (with M2LB.Common.zip), so the second import is the next version of the same application.
/// On BOTH boards (Manual Testing: Frontend; Technical Testing: Proxy, Teknisk by M2LB's classification rule «Proxy/specs/*»): the banner, the
/// «Fullført nå»/«Ny» rows, «Bare endret siden forrige import», «Test nå» → Finn og forstå → Klargjør AC, results after a Bestått and a Feilet on
/// the cases of one story (red: tasks completed and a failure), a row opening its cases, and the System Settings switch hiding and showing the
/// section, also after a reload. Nothing external is contacted.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class StoryStatusRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    public const string BuildScript = "journey-data/story-status/build-storystatus-zips.ps1";
    private const string V1 = "M2LB-storystatus-v1.zip", V2 = "M2LB-storystatus-v2.zip";
    private const string Overview009 = "009-school-overview-page", Proxy001 = "001-proxy-initial-setup";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private static readonly Dictionary<string, string> Headers = new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
    private static readonly string[] ChangedKinds = ["CompletedNow", "New", "Progressing", "Regressed", "Removed"];
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-sto-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<string> _pageErrors = [];
    private readonly string _stamp = DateTime.Now.ToString("HHmmss") + Guid.NewGuid().ToString("N")[..3];

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
        Directory.CreateDirectory(Shots);
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void Log(string line) => output.WriteLine("[STO] " + line);

    /// <summary>The two small ZIPs: next to the archive the runner names (-M2lbArchive), or in the repository's journey-data/story-status/
    /// (BIRKNEXT_REPOSITORY_ROOT, or the first such folder walking up from the working directory and the test's folder). Missing → a clear failure
    /// that names the build script (never a skip: the class was asked to run). 2026-12-13: never under AIAssisted/testdata, where Prosjektkilder
    /// looks for project sources.</summary>
    private static (string V1, string V2) Archives()
    {
        var named = Path.GetFullPath(Environment.GetEnvironmentVariable(RealM2lbImport.ArchiveVariable)!);
        var folders = new List<string> { Path.GetDirectoryName(named)! };
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } repo) folders.Add(Path.Combine(repo, "journey-data", "story-status"));
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", "story-status"))) { folders.Add(Path.Combine(dir.FullName, "journey-data", "story-status")); break; }
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            if (File.Exists(Path.Combine(folder, V1)) && File.Exists(Path.Combine(folder, V2))) return (Path.Combine(folder, V1), Path.Combine(folder, V2));
        throw new Xunit.Sdk.XunitException($"{V1} and {V2} were not found in {string.Join(" or ", folders.Distinct(StringComparer.OrdinalIgnoreCase))}. " +
            $"Build them from the real M2LB.zip with {BuildScript} (it writes them next to itself), or run scripts\\run-workflow-tests.ps1 -M2lbArchive <path>\\M2LB.zip, " +
            "which builds them when they are missing or older than M2LB.zip.");
    }

    private async Task ShotAsync(IPage page, string name)
    {
        var file = Path.Combine(Shots, $"sto-{name}.png");
        await page.ScreenshotAsync(new() { Path = file, FullPage = true });
        Log($"screenshot {file} · {page.Url}");
    }

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = Headers, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text) ?? new JsonObject();
    }

    // ── The boards ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static ILocator Section(IPage page) => page.Locator("[data-testid=sto]");
    private static ILocator Row(IPage page, string spec, string story) => page.Locator($"[data-testid=sto] [data-testid=sto-row][data-story={story}][data-key*='{spec}']");

    private static async Task OpenManualBoardAsync(IPage page, bool reload = false)
    {
        if (reload) await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        else await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 300000 });
        await page.Locator("[data-testid=mto-kpis], [data-testid=mto-choose-module]").First.WaitForAsync(new() { Timeout = 300000 });
        await ChooseAllModulesAsync(page, "mto-choose-module");
        await page.GetByTestId("mto-kpis").WaitForAsync(new() { Timeout = 300000 });
    }

    /// <summary>
    /// M2LB has several modules, so a freshly imported project opens on «Velg modul» (the shared scope Finn og forstå uses). The stories of this
    /// journey live in two modules (Frontend spec 009, Proxy spec 001), so the tester chooses «Alle moduler», as the prompt suggests.
    /// </summary>
    private static async Task ChooseAllModulesAsync(IPage page, string promptTestId)
    {
        if (await page.GetByTestId(promptTestId).CountAsync() == 0) return;
        var module = page.GetByTestId("ssp-module");
        await module.WaitForAsync(new() { Timeout = 120000 });
        await module.SelectOptionAsync("(all-modules)");
        await Assertions.Expect(page.GetByTestId(promptTestId)).ToHaveCountAsync(0, new() { Timeout = 300000 });
    }

    private static async Task OpenTechnicalBoardAsync(IPage page, bool reload = false)
    {
        if (reload) await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        else await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("ttd").WaitForAsync(new() { Timeout = 300000 });
        await page.Locator("[data-testid=ttd-primary], [data-testid=ttd-no-discovery], [data-testid=ttd-stories], [data-testid=ttd-choose-module]").First.WaitForAsync(new() { Timeout = 300000 });
        await ChooseAllModulesAsync(page, "ttd-choose-module");
        await page.Locator("[data-testid=ttd-primary], [data-testid=ttd-no-discovery], [data-testid=ttd-stories]").First.WaitForAsync(new() { Timeout = 300000 });
    }

    private async Task LogRowsAsync(IPage page, string when)
    {
        var rows = await page.GetByTestId("sto-row").EvaluateAllAsync<string[]>(
            "rs => rs.map(r => [r.dataset.key, r.dataset.tone, r.dataset.change ?? '—', r.querySelector('[data-testid=sto-status]')?.dataset.status ?? '—', " +
            "(d => d.scenarios + ' scenarios · ' + d.withCase + ' with case · ' + d.passed + '/' + d.failed + '/' + d.blocked + '/' + d.notRun + ' · ' + d.uncovered + ' uncovered')(r.querySelector('[data-testid=sto-results]').dataset), " +
            "r.querySelector('[data-testid=sto-next]')?.innerText.trim()].join(' · '))");
        Log($"{when}: {rows.Length} rows shown of {await page.GetByTestId("sto-tools").GetAttributeAsync("data-shown")} · {(await page.GetByTestId("sto-pg-page").CountAsync() > 0 ? await page.GetByTestId("sto-pg-page").InnerTextAsync() : "one page")}");
        foreach (var r in rows) Log("  " + r);
        if (await page.GetByTestId("sto-banner-text").CountAsync() > 0) Log($"{when} banner: {await page.GetByTestId("sto-banner-text").InnerTextAsync()}");
    }

    /// <summary>A figure of a row (2026-12-13: the figures are drawn as the results bar, the kit StatusBar; the results cell keeps each figure as
    /// data-* — scenarios, with-case, passed, failed, blocked, not-run, uncovered — «—» when not available).</summary>
    private static async Task<int> FigureAsync(ILocator row, string figure) => int.Parse((await Figure(row, figure)).Trim());

    private static async Task<string> Figure(ILocator row, string figure) => (await row.GetByTestId("sto-results").GetAttributeAsync("data-" + figure))!;

    private static Task ExpectFigureAsync(ILocator row, string figure, string value, float timeout = 5000) =>
        Assertions.Expect(row.GetByTestId("sto-results")).ToHaveAttributeAsync("data-" + figure, value, new() { Timeout = timeout });

    /// <summary>The section's search (2026-12-13): narrows the list to one specification so its rows are on the first page whatever the paging.</summary>
    private static async Task SearchAsync(IPage page, string text)
    {
        await page.GetByTestId("sto-search").FillAsync(text);
        await Assertions.Expect(page.GetByTestId("sto-search")).ToHaveValueAsync(text);
        if (text.Length > 0)
            await Assertions.Expect(page.Locator("[data-testid=sto-row]").First).ToHaveAttributeAsync("data-key", new Regex(Regex.Escape(text)), new() { Timeout = 30000 });
    }

    private static async Task<int> ShownAsync(IPage page) => int.Parse((await page.GetByTestId("sto-tools").GetAttributeAsync("data-shown"))!);

    /// <summary>The banner names this board's completed and new stories and how many of their scenarios still have no test case.</summary>
    private async Task AssertBannerAsync(IPage page, int completed, int fresh, ILocator[] storiesInBanner)
    {
        var banner = page.GetByTestId("sto-banner");
        await Assertions.Expect(banner).ToBeVisibleAsync(new() { Timeout = 60000 });
        (await banner.GetAttributeAsync("data-completed")).Should().Be(completed.ToString());
        (await banner.GetAttributeAsync("data-new")).Should().Be(fresh.ToString());
        (await banner.GetAttributeAsync("data-regressed")).Should().Be("0");
        var scenarios = 0;
        foreach (var r in storiesInBanner) scenarios += await FigureAsync(r, "scenarios");
        var uncovered = int.Parse((await banner.GetAttributeAsync("data-uncovered"))!);
        var text = await page.GetByTestId("sto-banner-text").InnerTextAsync();
        text.Should().MatchRegex(@"^M2LB \(import \d\d\.\d\d\): ");
        text.Should().Contain($"{completed} {(completed == 1 ? "brukerhistorie" : "brukerhistorier")} fullført siden forrige versjon · {fresh} {(fresh == 1 ? "ny" : "nye")} · 0 tilbakegang.");
        text.Should().Contain($"{uncovered} av {scenarios} scenarioer i dem har ikke testtilfelle ennå.");
    }

    /// <summary>«Bare endret siden forrige import»: only the changed stories remain (the closing row has no change); off again shows all.</summary>
    private async Task AssertOnlyChangedAsync(IPage page, string[] expectedKeysContaining)
    {
        var all = await ShownAsync(page);
        all.Should().BeLessThanOrEqualTo(10, "the journey narrows to one specification first, so every row is on page 1");
        await page.GetByTestId("sto-only-changed").ClickAsync();
        await Assertions.Expect(page.GetByTestId("sto-only-changed")).ToHaveAttributeAsync("aria-pressed", "true");
        var changes = await page.GetByTestId("sto-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.change ?? '')");
        Log($"Only changed: {changes.Length} of {all} rows ({string.Join(", ", changes)})");
        changes.Should().NotBeEmpty().And.OnlyContain(c => ChangedKinds.Contains(c));
        var keys = await page.GetByTestId("sto-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.key)");
        foreach (var k in expectedKeysContaining) keys.Should().Contain(x => x.Contains(k, StringComparison.Ordinal), $"«{k}» changed");
        changes.Length.Should().BeLessThan(all, "unchanged stories are left out");
        await page.GetByTestId("sto-only-changed").ClickAsync();
        await Assertions.Expect(page.GetByTestId("sto-tools")).ToHaveAttributeAsync("data-shown", all.ToString());
        await Assertions.Expect(page.GetByTestId("sto-row")).ToHaveCountAsync(all);
    }

    /// <summary>«Test nå» on a story without test cases: Finn og forstå opens with exactly its scenarios without a case; the first opens with «Klargjør AC».
    /// Returns the number of scenarios shown.</summary>
    private async Task<int> TestNowAsync(IPage page, ILocator row, string storyId, bool technical)
    {
        var expected = await FigureAsync(row, "scenarios") - await FigureAsync(row, "with-case");
        await row.GetByTestId("sto-test-now").ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex(technical ? "technical-testing/discover" : "manual-testing/discover"), new() { Timeout = 60000 });
        await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 300000 });
        var selection = page.GetByTestId("mtd-overview-selection");
        await Assertions.Expect(selection).ToContainTextAsync($"{storyId}: scenarioer uten testtilfelle · {expected} av {expected} scenario", new() { Timeout = 240000 });
        if (await page.GetByTestId("mtd-overview-selection-show").CountAsync() > 0) await page.GetByTestId("mtd-overview-selection-show").ClickAsync();
        Log($"Test nå → {page.Url} · {(await selection.InnerTextAsync()).Replace('\n', ' ')}");
        var scenarios = page.GetByTestId("mtd-scenario");
        if (await scenarios.CountAsync() == 0 && await page.GetByTestId("mtd-story").CountAsync() > 0) await page.GetByTestId("mtd-story").First.ClickAsync();
        if (await scenarios.CountAsync() < expected && await page.GetByTestId("mtd-groups-expand").CountAsync() > 0) await page.GetByTestId("mtd-groups-expand").ClickAsync();
        await Assertions.Expect(scenarios).ToHaveCountAsync(expected, new() { Timeout = 120000 });
        // A row click only selects; «Vis detaljer» opens Scenariodetaljer (product decision 2026-12-01).
        await scenarios.First.GetByTestId("mtd-show-details").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtd-detail")).ToHaveAttributeAsync("data-open", "true", new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("spp").First).ToBeVisibleAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.Locator(".spp-title").First).ToContainTextAsync("Klargjør AC");
        // The drawer lies over the selection bar; the tester closes it before choosing scenarios for a testplan.
        await page.GetByTestId("mtd-drawer-close").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtd-detail")).ToHaveAttributeAsync("data-open", "false", new() { Timeout = 30000 });
        return expected;
    }

    /// <summary>Selects the first <paramref name="count"/> scenarios shown and adds them to the testplan <paramref name="planId"/>.</summary>
    private async Task AddShownScenariosAsync(IPage page, string planId, int count)
    {
        for (var i = 0; i < count; i++) await page.GetByTestId("mtd-scenario").Nth(i).GetByTestId("mtd-select").CheckAsync();
        await page.GetByTestId("mtd-add-plan").SelectOptionAsync(planId);
        await page.GetByTestId("mtd-add-to-plan").ClickAsync();
        await Assertions.Expect(page.GetByTestId("asp-dialog")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await page.GetByTestId("asp-add").ClickAsync();
        await Assertions.Expect(page.GetByTestId("asp-notice")).ToContainTextAsync("lagt til", new() { Timeout = 60000 });
        Log("Add: " + await page.GetByTestId("asp-notice").InnerTextAsync());
        await page.GetByTestId("asp-close").ClickAsync();
    }

    /// <summary>Planlegg og klargjør: every planned scenario of the testplan is prepared as a test case.</summary>
    private async Task PrepareAllAsync(IPage page, string planId, bool technical)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{(technical ? "technical-testing" : "manual-testing")}/plan?draft={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("mtp-planned-item").First).ToBeVisibleAsync(new() { Timeout = 60000 });
        for (var i = 0; i < 10 && await page.GetByTestId("mtp-planned-item").CountAsync() > 0; i++)
        {
            var before = await page.GetByTestId("mtp-planned-item").CountAsync();
            await page.GetByTestId("mtp-planned-item").First.GetByTestId("mtp-planned-prepare").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("forberedt", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtp-planned-item")).ToHaveCountAsync(before - 1, new() { Timeout = 60000 });
        }
        var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
        Log($"Plan {planId}: {plan["cases"]!.AsArray().Count} cases");
    }

    /// <summary>Testgjennomføring: Bestått on the first scenario, Feilet (with a comment) on the second.</summary>
    private async Task RecordPassedAndFailedAsync(IPage page, string planId, bool technical)
    {
        await BindActiveEnvironmentAsync(page, planId);
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{(technical ? "technical-testing" : "manual-testing")}/plan-execution?plan={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("mtx-summary").WaitForAsync(new() { Timeout = 240000 });
        await RecordAsync(page, 0, "Passed", null);
        await RecordAsync(page, 1, "Failed", "PW: brukerhistorien er fullført, men dette feilet");
        await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("1 bestått · 1 feilet", new() { Timeout = 60000 });
        Log("Execution: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
    }

    /// <summary>
    /// A result is only saved when the active Target Environment is linked to an imported source version (R9/R10). As in
    /// TesterJourneysRealM2lbTests, the active environment is bound to the plan's import, as «Knytt testmiljøet til denne versjonen» does.
    /// </summary>
    private async Task BindActiveEnvironmentAsync(IPage page, string planId)
    {
        var settings = await page.EvaluateAsync<string?>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
        if (settings is null) { Log("No saved environments: nothing to bind."); return; }
        var root = JsonDocument.Parse(settings).RootElement;
        if (!root.TryGetProperty("activeProfileId", out var active) || active.GetString() is not { Length: > 0 } environmentId) { Log("No active environment: nothing to bind."); return; }
        var name = root.TryGetProperty("profiles", out var profiles)
            ? profiles.EnumerateArray().Where(p => p.GetProperty("id").GetString() == environmentId).Select(p => p.TryGetProperty("name", out var n) ? n.GetString() : null).FirstOrDefault()
            : null;
        var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
        var projectKey = plan["projectKey"]?.GetValue<string>();
        if (projectKey is null || !projectKey.StartsWith("import:", StringComparison.Ordinal)) { Log($"Plan project {projectKey}: no import to bind."); return; }
        await ApiAsync("PUT", $"/api/test-environment-bindings/{environmentId}", new { environmentName = name ?? environmentId, importId = projectKey["import:".Length..] });
        Log($"Bound {name ?? environmentId} to {projectKey}.");
    }

    /// <summary>Records a result on the first case of the <paramref name="index"/>th scenario (as TesterJourneysRealM2lbTests).</summary>
    private async Task RecordAsync(IPage page, int index, string status, string? comment)
    {
        var row = page.GetByTestId("mtx-row").Nth(index);
        await row.GetByTestId("mtx-row-open").ClickAsync();
        await Assertions.Expect(row.GetByTestId("mtx-detail")).ToBeVisibleAsync(new() { Timeout = 30000 });
        var caseItem = row.GetByTestId("mtx-case").First;
        var hasCase = await caseItem.CountAsync() > 0 && await caseItem.GetByTestId("mtx-case-title").CountAsync() > 0;
        var scope = hasCase ? caseItem : row;
        await scope.Locator($"[data-testid=mtx-choice][data-status={status}]").First.Locator("xpath=..").ClickAsync();
        if (comment is not null) await scope.GetByTestId("mtx-comment").First.FillAsync(comment);
        await scope.GetByTestId("mtx-save").First.ClickAsync();
        try { await Assertions.Expect(scope).ToHaveAttributeAsync("data-status", status, new() { Timeout = 60000 }); }
        catch (PlaywrightException) { Log("Save refused: " + string.Join(" | ", await page.GetByTestId("mtx-error").AllInnerTextsAsync())); throw; }
        Log($"Recorded {status} on scenario {index + 1}");
    }

    /// <summary>
    /// A row's case figures before this journey adds its own: real M2LB's seeded testplans may already cover a scenario of the story (009 US1 has one
    /// seeded case, not run). With no case the result figures are «—» (missing, never 0); with cases they are real counts that add up.
    /// </summary>
    private sealed record Baseline(int WithCase, int NotRun);

    private static async Task<Baseline> BaselineAsync(ILocator row)
    {
        var withCase = await FigureAsync(row, "with-case");
        if (withCase == 0)
        {
            foreach (var id in new[] { "passed", "failed", "blocked", "not-run" }) await ExpectFigureAsync(row, id, "—");
            return new(0, 0);
        }
        var counts = new List<int>();
        foreach (var id in new[] { "passed", "failed", "blocked", "not-run" }) counts.Add(await FigureAsync(row, id));
        counts.Sum().Should().BeGreaterThanOrEqualTo(withCase, "every covered scenario has at least one case, and each case has one result figure");
        return new(withCase, counts[3]);
    }

    /// <summary>The row of a completed story with one Bestått and one Feilet: the figures, the red tone, «Følg opp 1 feilet».</summary>
    private async Task AssertResultsAsync(IPage page, ILocator row, int cases, Baseline before)
    {
        await ExpectFigureAsync(row, "passed", "1", 60000);
        await ExpectFigureAsync(row, "failed", "1");
        await ExpectFigureAsync(row, "blocked", "0");
        var notRun = before.NotRun + cases - 2;
        await ExpectFigureAsync(row, "not-run", notRun.ToString());
        // The results bar (kit StatusBar): the same figures in its accessible name and tooltip, a green and a red segment, «1/n bestått» beside it.
        var bar = row.Locator("[data-testid=sto-bar] .ui-statusbar-track");
        var uncovered = await FigureAsync(row, "uncovered");
        var label = $"Bestått 1 · Feilet 1 · Blokkert 0 · Ikke kjørt {notRun} · Uten testtilfelle {uncovered} av {await FigureAsync(row, "scenarios")} scenarioer";
        await Assertions.Expect(bar).ToHaveAttributeAsync("aria-label", label);
        await Assertions.Expect(bar).ToHaveAttributeAsync("title", label);
        await Assertions.Expect(bar.Locator(".ui-statusbar-seg[data-status=Passed]")).ToHaveAttributeAsync("data-count", "1");
        await Assertions.Expect(bar.Locator(".ui-statusbar-seg[data-status=Failed]")).ToHaveAttributeAsync("data-count", "1");
        await Assertions.Expect(row.Locator("[data-testid=sto-bar] .ui-statusbar-caption")).ToHaveTextAsync($"1/{2 + notRun} bestått");
        await Assertions.Expect(row).ToHaveAttributeAsync("data-tone", "Red");
        await Assertions.Expect(row.GetByTestId("sto-tone")).ToHaveTextAsync("Må følges opp");
        await Assertions.Expect(row.GetByTestId("sto-next")).ToContainTextAsync("Følg opp 1 feilet", new() { Timeout = 5000 });
        await Assertions.Expect(row.GetByTestId("sto-test-now")).ToBeVisibleAsync(new() { Timeout = 5000 }); // its other scenarios still have no case
        (await page.GetByTestId("sto-row").First.GetAttributeAsync("data-key")).Should().Be(await row.GetAttributeAsync("data-key"), "the most urgent row first");
    }

    /// <summary>System Settings → Test Planning → (Technical) Testoversikt: the «Brukerhistorier» switch.</summary>
    private async Task SetSectionAsync(IPage page, string tab, string widget, bool on)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=manual-testing&tab={tab}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var toggle = page.Locator($"[data-testid=mtds-toggle][data-widget='{widget}']");
        await toggle.WaitForAsync(new() { Timeout = 120000, State = WaitForSelectorState.Attached });
        if (await toggle.IsCheckedAsync() == on) { Log($"{widget} already {(on ? "on" : "off")}"); return; }
        await toggle.SetCheckedAsync(on, new() { Force = true });
        await page.GetByTestId("mtds-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtds-notice")).ToContainTextAsync("Saved", new() { Timeout = 60000 });
        Log($"System Settings: {widget} {(on ? "on" : "off")}");
    }

    private async Task AssertSwitchAsync(IPage page, string tab, string widget, Func<IPage, bool, Task> openBoard, string sectionTestId)
    {
        await SetSectionAsync(page, tab, widget, false);
        await openBoard(page, false);
        await page.WaitForTimeoutAsync(1500);
        await Assertions.Expect(page.GetByTestId(sectionTestId)).ToHaveCountAsync(0);
        await openBoard(page, true);
        await page.WaitForTimeoutAsync(1500);
        await Assertions.Expect(page.GetByTestId(sectionTestId)).ToHaveCountAsync(0, new() { Timeout = 10000 });
        await ShotAsync(page, $"{tab}-switched-off");
        await SetSectionAsync(page, tab, widget, true);
        await openBoard(page, false);
        await Assertions.Expect(page.GetByTestId(sectionTestId)).ToBeVisibleAsync(new() { Timeout = 120000 });
        await openBoard(page, true);
        await Assertions.Expect(page.GetByTestId(sectionTestId)).ToBeVisibleAsync(new() { Timeout = 120000 });
    }

    // ── Import ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The M2LB project source pointed at a folder with <paramref name="archive"/> as M2LB.zip (and the component ZIPs), imported through
    /// Project Sources (as TesterJourneysRealM2lbTests' «Kilden er endret» journey). Returns the queue states and whether M2LB already had an
    /// import before this one: the dialog preselects the project's own ZIP only while the project is not imported (ProjectSourcesImportDialog).</summary>
    private static async Task<(string[] States, bool HadImport)> ImportArchiveAsync(IPage page, string folder, string archive)
    {
        var components = (Environment.GetEnvironmentVariable(RealM2lbImport.ComponentsVariable) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Directory.CreateDirectory(folder);
        File.Copy(archive, Path.Combine(folder, "M2LB.zip"), true);
        var names = new List<string>();
        foreach (var c in components)
        {
            var name = Regex.Replace(Path.GetFileNameWithoutExtension(c), @"\s*\(\d+\)$", "");
            names.Add(name);
            File.Copy(c, Path.Combine(folder, name + ".zip"), true);
        }
        var definition = new
        {
            project = new
            {
                key = "m2lb", projectName = "M2LB", folder,
                sources = new object[] { new { name = "M2LB", kind = "Project", zipFile = "M2LB.zip", roles = new[] { "PrimaryApplicationSource" }, specFormat = "SpecKit" } }
                    .Concat(names.Select(n => (object)new { name = n, kind = "Component", zipFile = n + ".zip", roles = new[] { "SupportingSource" }, specFormat = "SpecKit" })).ToArray(),
            },
        };
        var saved = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/project-sources/m2lb", new()
        {
            DataString = JsonSerializer.Serialize(definition), Headers = new Dictionary<string, string>(Headers) { ["Content-Type"] = "application/json" },
        });
        saved.Ok.Should().BeTrue(await saved.TextAsync());
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("pi-header-folder").ClickAsync();
        await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
        if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync("m2lb");
        var m2lbChip = page.Locator("[data-testid=psi-chip][data-file='M2LB.zip']");
        await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
        await page.WaitForTimeoutAsync(1000);
        var hadImport = await m2lbChip.GetAttributeAsync("aria-pressed") != "true";
        if (hadImport) await m2lbChip.ClickAsync();
        await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 30000 });
        if (names.Count > 0)
        {
            await page.Locator("[data-testid=psi-tabs] [data-key=Component]").ClickAsync();
            foreach (var n in names)
            {
                var chip = page.Locator($"[data-testid=psi-chip][data-file='{n}.zip']");
                await Assertions.Expect(chip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
                if (await chip.GetAttributeAsync("aria-pressed") != "true") await chip.ClickAsync();
            }
        }
        await page.GetByTestId("psi-import").ClickAsync();
        await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 1200000 });
        var states = await page.GetByTestId("psi-queue-item").EvaluateAllAsync<string[]>("is => is.map(i => i.dataset.file + '=' + i.dataset.state)");
        states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=ImportedWithNotes") || s.EndsWith("=AlreadyImported"), "imported (a real ZIP may carry notes, 2026-12-13 status honesty) or already imported");
        await page.GetByTestId("psi-close").ClickAsync();
        await RealM2lbImport.MakeCurrentAsync(page);
        return (states, hadImport);
    }

    private async Task<string> NewManualPlanAsync(IPage page, string name)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plans?create=new", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("mt-new-plan-form")).ToBeVisibleAsync(new() { Timeout = 240000 });
        await page.GetByTestId("mt-new-plan-name").FillAsync(name);
        await page.GetByTestId("mt-new-plan-empty").CheckAsync();
        await page.GetByTestId("mt-new-plan-create").ClickAsync();
        var done = page.GetByTestId("mt-new-plan-done");
        await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
        var id = Regex.Match((await done.GetByTestId("mt-new-plan-open").GetAttributeAsync("href"))!, @"draft=([^&]+)").Groups[1].Value;
        Log($"Manual plan «{name}» = {id}");
        return id;
    }

    private async Task<string> NewTechnicalPlanAsync(IPage page, string name)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("ttp-new-open-form").ClickAsync(new() { Timeout = 240000 });
        await page.GetByTestId("ttp-new-name").FillAsync(name);
        await page.GetByTestId("ttp-new-create").ClickAsync();
        var done = page.GetByTestId("ttp-new-done");
        await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
        var id = Regex.Match((await done.GetByTestId("ttp-new-plan-link").GetAttributeAsync("href"))!, @"draft=([^&]+)").Groups[1].Value;
        Log($"Technical plan «{name}» = {id}");
        return id;
    }

    // ── The journey ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task After_the_next_M2LB_import_both_boards_show_completed_and_new_stories_their_results_and_the_section_follows_its_switch()
    {
        var (v1, v2) = Archives();
        Log($"v1 {v1} ({new FileInfo(v1).Length} B) · v2 {v2} ({new FileInfo(v2).Length} B)");
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.PageError += (_, error) => _pageErrors.Add(error);
        var step = "start";
        try
        {
            // ── 1. First import (v1): the section is there with the real task status; nothing to compare with yet. ──
            step = "1-import-v1";
            var (v1States, hadImport) = await ImportArchiveAsync(page, Path.Combine(_folder, "v1"), v1);
            Log("Import v1: " + string.Join(" | ", v1States) + (hadImport ? " (M2LB was imported before: v1 is its next version)" : " (the first import of M2LB)"));
            await OpenManualBoardAsync(page);
            await Assertions.Expect(Section(page)).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("sto-row").First).ToBeVisibleAsync(new() { Timeout = 120000 });
            await LogRowsAsync(page, "Manual Testing after v1 (page 1)");
            await SearchAsync(page, Overview009); // 2026-12-13: 10 rows per page; the search keeps 009's stories on page 1
            await Assertions.Expect(Row(page, Overview009, "US1")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await LogRowsAsync(page, "Manual Testing after v1, 009");
            (await Row(page, Overview009, "US1").GetByTestId("sto-status").GetAttributeAsync("data-status")).Should().NotBe("TasksCompleted", "US1 has open tasks in v1");
            (await Row(page, Overview009, "US4").GetByTestId("sto-status").GetAttributeAsync("data-status")).Should().NotBe("TasksCompleted", "US4 has open tasks in v1");
            if (!hadImport)
            {
                await Assertions.Expect(page.GetByTestId("sto-banner")).ToHaveCountAsync(0);
                await Assertions.Expect(Row(page, Overview009, "US1").GetByTestId("sto-change")).ToHaveTextAsync("—");
                (await page.GetByTestId("sto-only-changed").IsDisabledAsync()).Should().BeTrue("no previous import: the filter is off and says why");
            }
            else
            {
                // 2026-12-13 (full run): the workflow suite shares one database, and earlier classes import the real M2LB, so v1 is M2LB's NEXT
                // version and the board compares it with that version, as it must: the banner is there, the filter is on, and 009 US1 (open tasks
                // in v1) is never «Fullført nå» nor a regression. Step 2 then compares v2 with v1 exactly as on a fresh database.
                var banner = page.GetByTestId("sto-banner");
                await Assertions.Expect(banner).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(banner).ToHaveAttributeAsync("data-regressed", "0");
                await Assertions.Expect(page.GetByTestId("sto-banner-text")).ToHaveTextAsync(new Regex(@"^M2LB \(import \d\d\.\d\d\): \d+ brukerhistorier? fullført siden forrige versjon · "));
                await Assertions.Expect(Row(page, Overview009, "US1")).ToHaveAttributeAsync("data-change", new Regex("^(Unchanged|New)$"));
                (await page.GetByTestId("sto-only-changed").IsDisabledAsync()).Should().BeFalse("a previous import exists: the filter can be used");
            }
            await Assertions.Expect(Row(page, Overview009, "US6")).ToHaveCountAsync(0);
            // 2026-12-13 (user: «What is this orange box?»): the classification rules are never a tile among the key figures; when they need a look,
            // a compact notice stands directly after «Neste steg» in plain words.
            await Assertions.Expect(page.Locator("[data-testid=mto-kpis-secondary] [data-widget='metric.classificationRules'], [data-testid=mto-kpis] [data-widget='metric.classificationRules']")).ToHaveCountAsync(0);
            // 2026-12-15 (kit DashboardPage): a page-wide notice on Testoversikt, never inside «Trenger oppmerksomhet».
            var rulesNotice = page.Locator("[data-testid=mto-page] [data-widget='metric.classificationRules']");
            var anyNotice = await page.Locator("[data-widget='metric.classificationRules']").CountAsync();
            (await rulesNotice.CountAsync()).Should().Be(anyNotice, "a notice shown is one of Testoversikt's page notices");
            (await page.Locator("[data-testid=mto-attention] [data-widget='metric.classificationRules']").CountAsync()).Should().Be(0);
            if (anyNotice > 0)
            {
                await Assertions.Expect(rulesNotice.GetByTestId("mto-rules-text")).ToHaveTextAsync(new Regex(@"^(\d+ (regel|regler) sorterer scenarioer mellom Manuell og Teknisk testing\.|Klassifiseringsreglene er av: .+)$"));
                Log($"Classification notice ({await rulesNotice.GetAttributeAsync("data-state")}): {await rulesNotice.InnerTextAsync()}");
            }
            else Log("Classification notice: none (the rules need no attention)");
            await ShotAsync(page, "1-manual-v1");

            // ── 2. Next import (v2): «Fullført nå» and «Ny» on Manual Testing's board, the banner and the filter. ──
            step = "2-import-v2";
            Log("Import v2: " + string.Join(" | ", (await ImportArchiveAsync(page, Path.Combine(_folder, "v2"), v2)).States));
            await OpenManualBoardAsync(page);
            await Assertions.Expect(Section(page)).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("sto-row").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            await SearchAsync(page, Overview009);
            await Assertions.Expect(Row(page, Overview009, "US6")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await LogRowsAsync(page, "Manual Testing after v2, 009");
            var us1 = Row(page, Overview009, "US1");
            var us4 = Row(page, Overview009, "US4");
            var us6 = Row(page, Overview009, "US6");
            foreach (var (row, change, label) in new[] { (us1, "CompletedNow", "Fullført nå"), (us4, "CompletedNow", "Fullført nå"), (us6, "New", "Ny") })
            {
                await Assertions.Expect(row).ToHaveAttributeAsync("data-change", change);
                await Assertions.Expect(row.GetByTestId("sto-change")).ToHaveTextAsync(label);
            }
            await Assertions.Expect(us1.GetByTestId("sto-status")).ToHaveAttributeAsync("data-status", "TasksCompleted");
            await Assertions.Expect(us1.GetByTestId("sto-status")).ToContainTextAsync("US-oppgaver fullført");
            await ExpectFigureAsync(us1, "scenarios", "6");
            // Real M2LB: a seeded testplan already has one (not run) case for a US1 scenario, so US1's figures are real counts (0 passed, 1 not run);
            // US4 has no case, so its figures are «—», never 0.
            await ExpectFigureAsync(us1, "with-case", "1");
            await ExpectFigureAsync(us1, "passed", "0");
            await ExpectFigureAsync(us1, "not-run", "1");
            await ExpectFigureAsync(us4, "with-case", "0");
            await ExpectFigureAsync(us4, "passed", "—");
            // The results bar says it in text (not colour alone): US4's scenarios have no test case yet.
            var us4Scenarios = await FigureAsync(us4, "scenarios");
            await Assertions.Expect(us4.Locator("[data-testid=sto-bar] .ui-statusbar-track")).ToHaveAttributeAsync("aria-label",
                $"Bestått 0 · Feilet 0 · Blokkert 0 · Ikke kjørt 0 · Uten testtilfelle {us4Scenarios} av {us4Scenarios} {(us4Scenarios == 1 ? "scenario" : "scenarioer")}");
            await Assertions.Expect(us4.Locator("[data-testid=sto-bar] .ui-statusbar-caption")).ToHaveTextAsync("ikke testet");
            // 2026-12-13 (status honesty): tasks completed and nothing run yet is grey «Ikke vurdert» (red «Må følges opp» is only for a real
            // failure, step 3), and the story is still in the «Må følges opp» filter, which also keeps completed stories with no pass.
            await Assertions.Expect(us1).ToHaveAttributeAsync("data-tone", "Neutral");
            await Assertions.Expect(us1.GetByTestId("sto-tone")).ToHaveTextAsync("Ikke vurdert");
            await page.Locator("[data-testid=sto-filter][data-filter=FollowUp]").ClickAsync();
            await Assertions.Expect(us1).ToBeVisibleAsync();
            await Assertions.Expect(us4).ToBeVisibleAsync();
            await page.Locator("[data-testid=sto-filter][data-filter=All]").ClickAsync();
            await Assertions.Expect(us6).ToBeVisibleAsync();
            var us1Before = await BaselineAsync(us1);
            await AssertBannerAsync(page, 2, 1, [us1, us4, us6]);
            await AssertOnlyChangedAsync(page, [Overview009]);
            await ShotAsync(page, "2-manual-v2");
            await SearchAsync(page, "002-child-search-profile");
            await Assertions.Expect(Row(page, "002-child-search-profile", "US1")).ToHaveAttributeAsync("data-change", "Unchanged");

            // ── 2b. (2026-12-13) More than 10 stories (Frontend 002, 008 and 009): 10 rows per page with the kit pager, what needs attention on
            //    page 1, page 2 works, a status chip narrows to its count and goes back to page 1, the summary bar, the short specification chip. ──
            step = "2b-pagination";
            await SearchAsync(page, "");
            var total = await ShownAsync(page);
            total.Should().BeGreaterThan(10, "Frontend 002, 008 and 009 have 13 stories on Manual Testing's board");
            var pages = (total + 9) / 10;
            await Assertions.Expect(page.GetByTestId("sto-row")).ToHaveCountAsync(10);
            await Assertions.Expect(page.GetByTestId("sto-pg-page")).ToHaveTextAsync($"Viser 1–10 av {total} brukerhistorier · side 1 av {pages}");
            await LogRowsAsync(page, "Manual Testing after v2, page 1");
            // What needs attention first: 009 US1 (P1) and US4 (P2) are completed since the previous import and not tested yet.
            var firstRow = page.GetByTestId("sto-row").Nth(0);
            var secondRow = page.GetByTestId("sto-row").Nth(1);
            (await firstRow.GetAttributeAsync("data-story"), await secondRow.GetAttributeAsync("data-story")).Should().Be(("US1", "US4"));
            (await firstRow.GetAttributeAsync("data-key")).Should().Contain(Overview009);
            (await secondRow.GetAttributeAsync("data-key")).Should().Contain(Overview009);
            var pageOne = await page.GetByTestId("sto-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.key)");
            var spec = firstRow.GetByTestId("sto-spec");
            await Assertions.Expect(spec).ToHaveTextAsync(Overview009); // short; module, name and path are its tooltip
            await Assertions.Expect(spec).ToHaveAttributeAsync("title", new Regex($"Frontend · Frontend / {Overview009} — Frontend/specs/{Overview009}/spec\\.md$"));
            (await firstRow.GetByTestId("sto-open").GetAttributeAsync("title")).Should().StartWith("US1 ");
            // 2026-12-13: the summary stands before the search and filters with a plain caption; its bar is drawn once a test case has a result.
            await Assertions.Expect(page.Locator("[data-testid=sto-summary] .ui-statusbar-heading")).ToHaveTextAsync(new Regex($"^Til sammen for {total} brukerhistorier: .+\\.$"));
            (await page.Locator("[data-testid=sto] [data-testid=sto-summary] ~ [data-testid=sto-tools]").CountAsync()).Should().Be(1, "the summary comes before the filters");
            if (await page.GetByTestId("sto-summary").GetAttributeAsync("data-tested") == "true")
                await Assertions.Expect(page.Locator("[data-testid=sto-summary] .ui-statusbar-track")).ToHaveAttributeAsync("aria-label",
                    new Regex($"^Til sammen for {total} brukerhistorier: Bestått \\d+ · Feilet \\d+ · Blokkert \\d+ · Ikke kjørt \\d+ · Uten testtilfelle \\d+$"));
            else
            {
                await Assertions.Expect(page.Locator("[data-testid=sto-summary] .ui-statusbar-heading")).ToContainTextAsync("ingen scenarioer testet ennå");
                await Assertions.Expect(page.Locator("[data-testid=sto-summary] .ui-statusbar-track")).ToHaveCountAsync(0);
            }
            Log($"Summary: {await page.Locator("[data-testid=sto-summary] .ui-statusbar-heading").InnerTextAsync()}");
            await ShotAsync(page, "2b-manual-page-1");
            await page.GetByTestId("sto-pg-next").ClickAsync();
            await Assertions.Expect(page.GetByTestId("sto-pg-page")).ToHaveTextAsync($"Viser 11–{Math.Min(20, total)} av {total} brukerhistorier · side 2 av {pages}");
            await Assertions.Expect(page.GetByTestId("sto-row")).ToHaveCountAsync(Math.Min(10, total - 10));
            var pageTwo = await page.GetByTestId("sto-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.key)");
            pageTwo.Should().NotIntersectWith(pageOne, "page 2 shows the next stories");
            await ShotAsync(page, "2b-manual-page-2");
            var needsTest = page.Locator("[data-testid=sto-filter][data-filter=NeedsTest]");
            var needs = int.Parse(Regex.Match((await needsTest.GetAttributeAsync("aria-label"))!, @"^Trenger test \((\d+)\)$").Groups[1].Value);
            needs.Should().BeGreaterThan(0, "009 US4 and US6 have scenarios without a test case");
            await needsTest.ClickAsync();
            await Assertions.Expect(page.GetByTestId("sto-tools")).ToHaveAttributeAsync("data-shown", needs.ToString());
            if (needs > 10) await Assertions.Expect(page.GetByTestId("sto-pg-page")).ToContainTextAsync("side 1 av", new() { Timeout = 5000 });
            else await Assertions.Expect(page.GetByTestId("sto-pg-pager")).ToHaveCountAsync(0);
            Log($"Trenger test: {needs} of {total}");
            await page.Locator("[data-testid=sto-filter][data-filter=All]").ClickAsync();
            await Assertions.Expect(page.GetByTestId("sto-pg-page")).ToHaveTextAsync($"Viser 1–10 av {total} brukerhistorier · side 1 av {pages}");

            // ── 3. «Test nå» on US1 → Finn og forstå → Klargjør AC; two scenarios into a testplan; Bestått and Feilet; the row is red. ──
            step = "3-manual-results";
            var manualPlan = await NewManualPlanAsync(page, $"PW Brukerhistorier 009 US1 {_stamp}");
            await OpenManualBoardAsync(page);
            await Assertions.Expect(page.GetByTestId("sto-row").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            await SearchAsync(page, Overview009);
            await TestNowAsync(page, Row(page, Overview009, "US1"), "US1", technical: false);
            await ShotAsync(page, "3-manual-test-now");
            await AddShownScenariosAsync(page, manualPlan, 2);
            await PrepareAllAsync(page, manualPlan, technical: false);
            await RecordPassedAndFailedAsync(page, manualPlan, technical: false);
            await OpenManualBoardAsync(page);
            await Assertions.Expect(page.GetByTestId("sto-row").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            await SearchAsync(page, Overview009);
            us1 = Row(page, Overview009, "US1");
            await ExpectFigureAsync(us1, "with-case", (us1Before.WithCase + 2).ToString(), 120000);
            await LogRowsAsync(page, "Manual Testing after results");
            var manualCases = (await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{manualPlan}"))["cases"]!.AsArray().Count;
            await AssertResultsAsync(page, us1, manualCases, us1Before);
            await ShotAsync(page, "3-manual-red");
            // The row opens its cases in Testplaner.
            await us1.GetByTestId("sto-open").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex($"manual-testing/plan\\?draft={manualPlan}&cases=1"), new() { Timeout = 60000 });

            // ── 4. Technical Testing's board: Proxy 001 (Teknisk by rule) — the same checks on its own part. ──
            step = "4-technical";
            var technicalPlan = await NewTechnicalPlanAsync(page, $"PW Brukerhistorier Proxy US1 {_stamp}");
            await OpenTechnicalBoardAsync(page);
            // «Test nå» in step 3 narrowed the shared scope to Frontend / 009 (the same choice Finn og forstå uses); the Proxy stories are in
            // another module, so the tester switches back to «Alle moduler».
            var moduleChoice = page.GetByTestId("ssp-module");
            await moduleChoice.WaitForAsync(new() { Timeout = 120000 });
            if (await moduleChoice.InputValueAsync() != "(all-modules)") await moduleChoice.SelectOptionAsync("(all-modules)");
            await Assertions.Expect(page.GetByTestId("ssp-module")).ToHaveValueAsync("(all-modules)", new() { Timeout = 60000 });
            await Assertions.Expect(page.Locator("[data-testid=ttd-stories] [data-testid=sto]")).ToBeVisibleAsync(new() { Timeout = 240000 });
            var proxyUs1 = Row(page, Proxy001, "US1");
            var proxyUs4 = Row(page, Proxy001, "US4");
            await Assertions.Expect(proxyUs1).ToBeVisibleAsync(new() { Timeout = 120000 });
            await LogRowsAsync(page, "Technical Testing after v2");
            // The same shared section (2026-12-13): status chips, search, summary bar; Proxy's few stories fit on one page, so no pager.
            (await ShownAsync(page)).Should().BeLessThanOrEqualTo(10);
            await Assertions.Expect(page.GetByTestId("sto-pg-pager")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-testid=ttd-stories] [data-testid=sto-filter]")).ToHaveCountAsync(4);
            await Assertions.Expect(page.Locator("[data-testid=ttd-stories] [data-testid=sto-summary]")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("[data-testid=ttd-stories] [data-testid=sto-search]")).ToBeVisibleAsync();
            await Assertions.Expect(proxyUs1).ToHaveAttributeAsync("data-change", "CompletedNow");
            await Assertions.Expect(proxyUs1.GetByTestId("sto-change")).ToHaveTextAsync("Fullført nå");
            await Assertions.Expect(proxyUs4).ToHaveAttributeAsync("data-change", "New");
            await Assertions.Expect(proxyUs4.GetByTestId("sto-change")).ToHaveTextAsync("Ny");
            await Assertions.Expect(Row(page, Overview009, "US1")).ToHaveCountAsync(0, new() { Timeout = 5000 });
            await AssertBannerAsync(page, 1, 1, [proxyUs1, proxyUs4]);
            await AssertOnlyChangedAsync(page, [Proxy001]);
            await ShotAsync(page, "4-technical-v2");
            var proxyUs1Before = await BaselineAsync(proxyUs1);
            await TestNowAsync(page, proxyUs1, "US1", technical: true);
            await ShotAsync(page, "4-technical-test-now");
            await AddShownScenariosAsync(page, technicalPlan, 2);
            await PrepareAllAsync(page, technicalPlan, technical: true);
            await RecordPassedAndFailedAsync(page, technicalPlan, technical: true);
            await OpenTechnicalBoardAsync(page);
            proxyUs1 = Row(page, Proxy001, "US1");
            await ExpectFigureAsync(proxyUs1, "with-case", (proxyUs1Before.WithCase + 2).ToString(), 120000);
            await LogRowsAsync(page, "Technical Testing after results");
            var technicalCases = (await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{technicalPlan}"))["cases"]!.AsArray().Count;
            await AssertResultsAsync(page, proxyUs1, technicalCases, proxyUs1Before);
            await ShotAsync(page, "4-technical-red");

            // ── 5. The setup: the switch hides and shows the section on each board, also after a reload. ──
            step = "5-setup";
            await AssertSwitchAsync(page, "overview", "panel.stories", (p, reload) => OpenManualBoardAsync(p, reload), "sto");
            await AssertSwitchAsync(page, "technical-overview", "tt.stories", (p, reload) => OpenTechnicalBoardAsync(p, reload), "ttd-stories");

            _pageErrors.Should().BeEmpty("no page errors during the journey");
        }
        catch
        {
            try { await ShotAsync(page, step + "-failure"); } catch (PlaywrightException) { }
            Log($"FAILED at step {step} · {page.Url} · page errors: {string.Join(" | ", _pageErrors)}");
            throw;
        }
        finally { await page.CloseAsync(); }
    }
}
