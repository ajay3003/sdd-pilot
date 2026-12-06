using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 8 (2026-11-29) — the 5,000-SCENARIO BROWSER JOURNEY in the isolated host (test PostgreSQL, test App_Data, own ports, own browser
/// profile). Round 7's backend fixture shape, imported through the real Project Import page: Alpha/001-intake (stories of 1, 24, 25, 26, 99, 100,
/// 101), Alpha/002-review (2,124), Beta/001-billing (2,000), Gamma/001-archive (500). Every scenario carries a unique token in its text
/// («KEP-R1-2123»); the ORACLE is this generator. Every check compares exact token sets read from the page — never counts alone, never the
/// production filter. Readiness is the page's own state (loading markers, the discover/query response), never a fixed sleep. Evidence (every
/// state transition with its timing, payload sizes, browser memory): <c>large-journey.json</c>.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class LargeDatasetBrowserJourney(IsolatedBrowserHost host)
{
    private const string Name = "Kepler";
    private readonly List<object> _evidence = [];
    private readonly List<string> _saves = [];
    private readonly Dictionary<string, long> _bytes = new(StringComparer.Ordinal);

    // ── The generator (the oracle) ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Part(string Module, string Pack, char Letter, int[] Sizes, string[] Priorities);

    private static readonly Part[] Parts =
    [
        new("Alpha", "001-intake", 'I', [1, 24, 25, 26, 99, 100, 101], ["P1", "P2", "P3", "P1", "P2", "P3", "P1"]),
        new("Alpha", "002-review", 'R', [2124], ["P2"]),
        new("Beta", "001-billing", 'B', [2000], ["P3"]),
        new("Gamma", "001-archive", 'G', [500], ["P1"]),
    ];

    private static string Token(char letter, int story, int i) => $"KEP-{letter}{story}-{i:D4}";

    /// <summary>Requirement by global position (Round 7): the first 2,001 FR-001, the next 1,999 FR-002, the last 1,000 FR-003.</summary>
    private static string Fr(int global) => global < 2001 ? "FR-001" : global < 4000 ? "FR-002" : "FR-003";

    private sealed record Written(string Token, string Module, string Pack, string Priority, string Requirement);

    private static (F.Application App, List<Written> All) Build(string version) => Build(version, Name, Parts, 5000);

    private static (F.Application App, List<Written> All) Build(string version, string name, Part[] parts, int total)
    {
        var all = new List<Written>();
        var specs = new List<F.Spec>();
        var global = 0;
        foreach (var part in parts)
        {
            var stories = new List<F.Story>();
            for (var s = 0; s < part.Sizes.Length; s++)
            {
                var scenarios = new List<F.Scenario>();
                for (var i = 0; i < part.Sizes[s]; i++, global++)
                {
                    var token = Token(part.Letter, s + 1, i);
                    // Version 2 changes ONE expected result (same situation = same identity, new content): a new version, not new scenarios.
                    var then = token == "KEP-G1-0000" && version == "2" ? $"case {token} is archived twice ({Fr(global)})" : $"case {token} is recorded ({Fr(global)})";
                    scenarios.Add(new F.Scenario(token, $"case {token} is open", $"the officer handles case {token}", then, [Fr(global)]));
                    all.Add(new(token, part.Module, part.Pack, part.Priorities[s], Fr(global)));
                }
                stories.Add(new F.Story($"US{s + 1}", $"{part.Module} part {s + 1}", part.Priorities[s], scenarios));
            }
            specs.Add(new($"{part.Module}/specs/{part.Pack}/spec.md", part.Module, part.Pack, $"{part.Module} {part.Pack}", stories, ["FR-001", "FR-002", "FR-003"]));
        }
        all.Should().HaveCount(total, "fixture premise");
        return (new F.Application(name, Wrapped: true, WithSource: true, Specs: specs), all);
    }

    /// <summary>
    /// The same measurements at 2,000 scenarios (the window size: everything is loaded, nothing lies beyond it), for the performance comparison:
    /// import, Testoversikt cold/warm, Finn og forstå, one text filter with exact identities. Its own application («Telescopium» — fixture names are unique across journeys in the shared host: «Corvus» belongs to ScopePersistenceJourneys), its own evidence.
    /// </summary>
    [IsolatedBrowserFact]
    public async Task LARGE_2000_scenario_browser_measurements()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            page.Response += (_, r) => Count(r);
            var (app, all) = Build("1", "Telescopium", [new("Beta", "001-billing", 'B', [2000], ["P3"])], 2000);
            await TimedAsync("2000 A import", () => s.ImportArchiveAsync("Telescopium", F.Archive(app), withSource: true, timeoutMs: 900000));
            await TimedAsync("2000 B Testoversikt cold", s.OpenOverviewAsync);
            (await s.KpiAsync("metric.scenarios")).Should().Be(2000 + Uncovered2000(all));
            await TimedAsync("2000 B Testoversikt warm (reload)", async () => { await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded }); await s.WaitForFiguresAsync(); });
            Step("2000 memory", new { heap = await HeapAsync(page) });
            await TimedAsync("2000 H Finn og forstå", () => OpenDiscoverAsync(page));
            await ChooseAsync(page, "[data-testid=mtd-queue][data-queue=All]");
            await ChooseAsync(page, "[data-testid=mtd-kind-view-option][data-view=All]");
            await ExpectListedAsync(page, "KEP-B1-19", all.Where(w => w.Token.StartsWith("KEP-B1-19", StringComparison.Ordinal)), "2000 H text filter: billing 1900–1999");
            Step("2000 payload bytes", _bytes);
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "large-journey-2000.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            s.FailedRequests.Should().BeEmpty();
            failed = false;
        }
        finally { await host.FinishContextAsync(context, "large-journey-2000", failed); }
    }

    /// <summary>The 2,000 fixture is the billing specification alone: positions 0–1999, all FR-001 (global &lt; 2001) → FR-002/FR-003 uncovered.</summary>
    private static int Uncovered2000(List<Written> all) => 3 - all.Select(w => w.Requirement).Distinct().Count();

    /// <summary>Requirements a specification declares that none of its scenarios names: each its own proposal (Round 7).</summary>
    private static int Uncovered(List<Written> all, string? module = null, string? pack = null) =>
        Parts.Where(p => (module is null || p.Module == module) && (pack is null || p.Pack == pack))
            .Sum(p => 3 - all.Where(w => w.Module == p.Module && w.Pack == p.Pack).Select(w => w.Requirement).Distinct().Count());

    private static string KeyOf(byte[] archive) => "import:import-" + Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant()[..16];

    [GeneratedRegex(@"\bKEP-[IRBG]\d-\d{4}\b")]
    private static partial Regex TokenRe();

    // ── The journey ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [IsolatedBrowserFact]
    public async Task LARGE_5000_scenario_browser_journey_with_exact_identities()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            page.Response += (_, r) => Count(r);
            // Diagnostics only (res-final: a scope choice made after a full page load never reached the backend before the next full load): every
            // workspace save request and every save-related browser log line, timed, go into the evidence. No assertion depends on them.
            var clock0 = Stopwatch.StartNew();
            page.Request += (_, r) =>
            {
                if (r.Url.Contains("/workspace-persistence/", StringComparison.Ordinal) && r.Method != "GET")
                    lock (_saves) _saves.Add($"{clock0.ElapsedMilliseconds} {r.Method} {r.Url[r.Url.IndexOf("/api/", StringComparison.Ordinal)..]}");
            };
            page.Console += (_, m) =>
            {
                if (m.Text.Contains("AutoSave", StringComparison.Ordinal) || m.Text.Contains("save", StringComparison.OrdinalIgnoreCase) && m.Type is "warning" or "error")
                    lock (_saves) _saves.Add($"{clock0.ElapsedMilliseconds} console {m.Type}: {m.Text[..Math.Min(300, m.Text.Length)]}");
            };
            var (v1App, all) = Build("1");
            var v1 = F.Archive(v1App);
            var v2 = F.Archive(Build("2").App);
            KeyOf(v1).Should().NotBe(KeyOf(v2));

            // A. Initial project load: the real import of 5,000 scenarios.
            await TimedAsync("A import 5,000 scenarios (Project Import)", () => s.ImportArchiveAsync(Name, v1, withSource: true, timeoutMs: 900000));

            // B. Manual Testing dashboard (Testoversikt): cold, then warm; KPI and priority bars = the oracle; the request names V1.
            await TimedAsync("B Testoversikt cold", s.OpenOverviewAsync);
            (await s.KpiAsync("metric.scenarios")).Should().Be(5000 + Uncovered(all), "«Scenarioforslag» = 5,000 scenarios + uncovered requirements");
            foreach (var p in new[] { "P1", "P2", "P3" })
                ((await s.BarValueAsync("chart.priority", p)) ?? 0).Should().Be(all.Count(w => w.Priority == p), $"priority bar {p}");
            await TimedAsync("B Testoversikt warm (reload)", async () => { await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded }); await s.WaitForFiguresAsync(); });
            Step("B figures", new { scenarios = await s.KpiAsync("metric.scenarios"), memory = await HeapAsync(page) });

            // G. Module → specification scope and back (hierarchical scope; the KPI follows exactly).
            await TimedAsync("G scope module Gamma", () => s.SelectModuleAsync(v1App.ModuleKey("Gamma")));
            (await s.KpiAsync("metric.scenarios")).Should().Be(500 + Uncovered(all, "Gamma"));
            await TimedAsync("G scope module Alpha", () => s.SelectModuleAsync(v1App.ModuleKey("Alpha")));
            (await s.KpiAsync("metric.scenarios")).Should().Be(2500 + Uncovered(all, "Alpha"));
            await TimedAsync("G scope specification Alpha/002-review", () => s.SelectPackAsync("002-review"));
            (await s.KpiAsync("metric.scenarios")).Should().Be(2124 + Uncovered(all, "Alpha", "002-review"));
            await TimedAsync("O clear scope (project)", () => s.SelectModuleAsync(null));
            (await s.KpiAsync("metric.scenarios")).Should().Be(5000 + Uncovered(all), "back to the complete project population");
            await s.WaitForScopeSavedAsync();

            // H/I/J. Finn og forstå at project scope: every scenario of a filter, also those beyond the 2,000 window, exactly once.
            await TimedAsync("H Finn og forstå (project, 5,006 proposals)", () => OpenDiscoverAsync(page));
            await ChooseAsync(page, "[data-testid=mtd-queue][data-queue=All]");
            await ChooseAsync(page, "[data-testid=mtd-kind-view-option][data-view=All]");
            await ExpectListedAsync(page, "KEP-G1-", all.Where(w => w.Token.StartsWith("KEP-G1-", StringComparison.Ordinal)), "H text filter: Gamma (all beyond the window)");
            await ExpectListedAsync(page, "KEP-R1-2", all.Where(w => w.Token.StartsWith("KEP-R1-2", StringComparison.Ordinal)), "H text filter straddling the window (review 2000–2123)");
            await ExpectListedAsync(page, "KEP-B1-19", all.Where(w => w.Token.StartsWith("KEP-B1-19", StringComparison.Ordinal)), "H text filter: billing 1900–1999");
            // I. Combined: text × priority (P1 keeps Gamma, P2 empties it), on the page's own priority filter.
            await OpenMoreFiltersAsync(page);
            await FilterAsync(page, () => page.GetByTestId("mtd-filter-priority").SelectOptionAsync("P2"));
            await ExpectListedAsync(page, "KEP-G1-", [], "I Gamma × P2 = none");
            await FilterAsync(page, () => page.GetByTestId("mtd-filter-priority").SelectOptionAsync("P1"));
            await ExpectListedAsync(page, "KEP-G1-", all.Where(w => w.Token.StartsWith("KEP-G1-", StringComparison.Ordinal)), "I Gamma × P1 = all of Gamma");
            await FilterAsync(page, () => page.GetByTestId("mtd-filter-priority").SelectOptionAsync(""));
            // Plan status (a filter that reached only the window before round 8): nothing is planned, so «in an active plan» is empty everywhere.
            await FilterAsync(page, () => page.GetByTestId("mtd-filter-plan-status").SelectOptionAsync("inplan"));
            await ExpectListedAsync(page, "KEP-G1-", [], "I plan status «in an active plan» (nothing planned), beyond the window");
            await ExpectListedAsync(page, "KEP-I", [], "I plan status «in an active plan» (nothing planned), in the window");
            await FilterAsync(page, () => page.GetByTestId("mtd-filter-plan-status").SelectOptionAsync("notinplan"));
            await ExpectListedAsync(page, "KEP-G1-04", all.Where(w => w.Token.StartsWith("KEP-G1-04", StringComparison.Ordinal)), "I plan status «not in a plan» × text, beyond the window");
            await FilterAsync(page, () => page.GetByTestId("mtd-filter-plan-status").SelectOptionAsync(""));

            // D/E/F/R. Method choices on the review specification (2,124 + 1 > the window): one Teknisk BEYOND the window, one Begge, one explicit Manuell.
            await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await s.WaitForFiguresAsync();
            await s.SelectModuleAsync(v1App.ModuleKey("Alpha"), wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectPackAsync("002-review", wait: false); await s.WaitForScopeSavedAsync();
            List<string> savesNow; lock (_saves) savesNow = [.. _saves];
            Step("D scope choice saved? (diagnostic)", new
            {
                saves = savesNow, saving = await page.GetByTestId("ssp").First.GetAttributeAsync("data-saving"),
                notes = await page.Locator("[data-testid=ssp] .ssp-note").AllInnerTextsAsync(),
            });
            await TimedAsync("N Finn og forstå on one specification (partial discovery)", () => OpenDiscoverAsync(page));
            await ChooseAsync(page, "[data-testid=mtd-queue][data-queue=All]");
            await ChooseAsync(page, "[data-testid=mtd-kind-view-option][data-view=All]");
            // Round 8 performance diagnostic: the SAME specification scope, warm — in-app navigation (the workspace's own stage links: no full page
            // load, no application restart, the discovery for this scope already stored). Compared with the cold «N» step above.
            await TimedAsync("N-warm Testoversikt via the stage link (in-app)", async () =>
            {
                await page.Locator("[data-testid=twh-stage][data-stage=home]").ClickAsync();
                await AddressAsync(page, u => u.EndsWith("/manual-testing", StringComparison.Ordinal));
                await s.WaitForFiguresAsync();
            });
            await TimedAsync("N-warm Finn og forstå on the same specification via the stage link (in-app)", async () =>
            {
                await page.Locator("[data-testid=twh-stage][data-stage=discover]").ClickAsync();
                await AddressAsync(page, u => u.Contains("/manual-testing/discover", StringComparison.Ordinal));
                await WaitDiscoverAsync(page);
            });
            await ChooseAsync(page, "[data-testid=mtd-queue][data-queue=All]");
            await ChooseAsync(page, "[data-testid=mtd-kind-view-option][data-view=All]");
            var beyondReview = await ExpectListedAsync(page, "KEP-R1-21", all.Where(w => w.Token.StartsWith("KEP-R1-21", StringComparison.Ordinal)), "N review 2100–2123 in the specification scope");
            beyondReview.Beyond.Should().NotBeEmpty("fixture premise: some of these lie beyond the specification's 2,000 window");
            var technical = beyondReview.Beyond.Order(StringComparer.Ordinal).First();
            var both = beyondReview.Window.Count > 0 ? beyondReview.Window.Order(StringComparer.Ordinal).First() : beyondReview.Beyond.Order(StringComparer.Ordinal).Skip(1).First();
            var manual = beyondReview.Beyond.Order(StringComparer.Ordinal).Last();
            await DecideAsync(page, technical, "Technical", beyond: true);
            await DecideAsync(page, both, "Both", beyond: !beyondReview.Window.Contains(both));
            await DecideAsync(page, manual, "Manual", beyond: true);
            Step("D/E/F method choices", new { technical, both, manual });
            async Task ExpectTechnicalViewAsync(string step)
            {
                await ChooseAsync(page, "[data-testid=mtd-queue][data-queue=All]");
                await ChooseAsync(page, "[data-testid=mtd-kind-view-option][data-view=Technical]");
                (await ExpectListedAsync(page, "KEP-R1-", all.Where(w => w.Token == technical || w.Token == both), step)).All.Should().NotContain(manual);
                await ChooseAsync(page, "[data-testid=mtd-kind-view-option][data-view=All]");
            }
            await ExpectTechnicalViewAsync("R Teknisk view = exactly the Teknisk + Begge choices (one beyond the window)");
            // M. Reload keeps the choices.
            await TimedAsync("M reload Finn og forstå", async () => { await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded }); await WaitDiscoverAsync(page); });
            await ExpectTechnicalViewAsync("M after reload");
            // C. Technical Testing: the project's complete technical population holds both technical choices and not the Manuell one.
            var (population, excludedManual) = await TimedAsync("C Technical Testing dashboard", () => TechnicalPopulationAsync(page));
            population.Should().Contain(technical).And.Contain(both);
            // The server's population is complete, not decided (TestScenarioDiscoveryEngine.TechnicalPopulation): a «Manuell» choice is still sent when
            // the scenario's SOURCE makes it technical, and the page applies the choice. Since PD-3 (d3e8feca) this fixture's specification scenarios
            // are technical by source (an API-only source): nothing is manual by source (excludedManual 0), so the Manuell one is sent too. Only when
            // the source leaves manual scenarios out must the Manuell choice be among them. The page's own Teknisk view is checked in R/M/L.
            if (excludedManual > 0) population.Should().NotContain(manual);
            // L. Back to Finn og forstå (browser history), the choices are still there.
            await page.EvaluateAsync("() => history.go(-1)");
            await AddressAsync(page, u => u.Contains("/manual-testing/discover", StringComparison.Ordinal));
            await WaitDiscoverAsync(page);
            await ExpectTechnicalViewAsync("L back from Technical Testing");

            // K. KPI → drill-down on Testoversikt: the review specification's P2 bar opens exactly its scenarios' count.
            await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await s.WaitForFiguresAsync();
            // Oracle: the review specification's 2,124 P2 scenarios minus the one decided «Teknisk» (Testoversikt is the MANUAL view:
            // ManualTestingOverviewPresentation.ForManual leaves Teknisk-only scenarios out; «Begge» and «Manuell» stay).
            var p2 = 2124 - 1;
            (await s.BarValueAsync("chart.priority", "P2")).Should().Be(p2, "the bar counts the manual P2 scenarios of the specification");
            var drill = await TimedAsync("K KPI bar P2 → drill-down", () => s.OpenBarAsync("chart.priority", "P2"));
            (await TestOverviewBrowserSession.DrillCountAsync(drill)).Should().Be(p2, "the drill-down counts exactly what the bar counts, over the complete specification");
            await drill.GetByTestId("mto-drill-close").ClickAsync();
            await s.SelectModuleAsync(null, wait: false); await s.WaitForScopeSavedAsync();

            // P. A new version (V2) as «Ny versjon»: the choices follow by source identity; then the tester shows V1 explicitly.
            await TimedAsync("P import V2 as a new version", () => s.ImportArchiveAsync(Name, v2, asNewVersion: true, withSource: true, timeoutMs: 900000));
            (await ShownKeyAsync(page)).Should().Be(KeyOf(v2));
            await s.SelectModuleAsync(v1App.ModuleKey("Alpha"), wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectPackAsync("002-review", wait: false); await s.WaitForScopeSavedAsync();
            await OpenDiscoverAsync(page);
            await ExpectTechnicalViewAsync("R method choices on V2 (same source identities)");

            // Q. Bind the active environment to Kepler (Target Application), then show V1: V1 is shown and the conflict is stated, never silent.
            var bound = await s.BindEnvironmentAsync(Name);
            Step("Q environment bound to Kepler", new { bound });
            await s.UseImportAsync(Name, newest: false);
            (await ShownKeyAsync(page)).Should().Be(KeyOf(v1), "P the explicitly chosen older version is shown (DEF-V4-R6-02)");
            var conflict = await VersionNoticeAsync(page);
            Step("Q notice with V1 shown", conflict is { } c1 ? new { c1.Kind, c1.Shown, c1.Environment } : null);
            if (bound)
            {
                conflict.Should().NotBeNull("the environment runs another version than the one shown: stated, never silent");
                conflict!.Value.Shown.Should().Be(KeyOf(v1)["import:".Length..]);
            }
            await s.UseImportAsync(Name, newest: true);
            (await ShownKeyAsync(page)).Should().Be(KeyOf(v2));
            var agreed = await VersionNoticeAsync(page);
            Step("Q notice with V2 shown", agreed is { } c2 ? new { c2.Kind, c2.Shown, c2.Environment } : null);

            Step("payload bytes", _bytes);
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "large-journey.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            host.Violations.Should().BeEmpty();
            s.FailedRequests.Should().BeEmpty();
            failed = false;
        }
        finally
        {
            if (failed)
            {
                Directory.CreateDirectory(host.EvidenceDirectory);
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "large-journey-partial.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            }
            await host.FinishContextAsync(context, "large-journey", failed);
        }
    }

    // ── Steps ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private void Step(string name, object? observed) => _evidence.Add(new { step = name, observed });

    private async Task TimedAsync(string name, Func<Task> action)
    {
        var clock = Stopwatch.StartNew();
        await action();
        Step(name, new { ms = clock.ElapsedMilliseconds });
    }

    private async Task<T> TimedAsync<T>(string name, Func<Task<T>> action)
    {
        var clock = Stopwatch.StartNew();
        var result = await action();
        Step(name, new { ms = clock.ElapsedMilliseconds });
        return result;
    }

    private void Count(IResponse r)
    {
        foreach (var key in new[] { "discover/last", "discover/query", "discover/counts", "project/overview", "discover/candidates", "project/work-queues" })
            if (r.Url.Contains(key, StringComparison.Ordinal) && r.Headers.TryGetValue("content-length", out var length) && long.TryParse(length, out var n))
                lock (_bytes) _bytes[key] = Math.Max(_bytes.GetValueOrDefault(key), n);
    }

    private static async Task<object?> HeapAsync(IPage page) =>
        await page.EvaluateAsync<long?>("() => performance.memory ? performance.memory.usedJSHeapSize : null");

    private static async Task AddressAsync(IPage page, Func<string, bool> match, int timeoutMs = 60000)
    {
        var clock = Stopwatch.StartNew();
        while (!match(page.Url))
        {
            if (clock.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"The address stayed {page.Url}.");
            await Task.Delay(100);
        }
    }

    private async Task OpenDiscoverAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await WaitDiscoverAsync(page);
    }

    private static async Task WaitDiscoverAsync(IPage page)
    {
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        // d970608a: Finn og forstå reads nothing until a module or «Alle moduler» is chosen.
        await ModuleFirstSteps.WaitChoosingAllModulesAsync(page, page.GetByTestId("mtd-search"), 300000);
    }

    /// <summary>«Flere filtre» holds the plan-status, area, type … controls (the priority select is always visible, so it proves nothing).</summary>
    private static async Task OpenMoreFiltersAsync(IPage page)
    {
        if (await page.GetByTestId("mtd-filter-plan-status").CountAsync() == 0) await page.GetByTestId("mtd-more-filters").ClickAsync();
        await page.GetByTestId("mtd-filter-plan-status").WaitForAsync(new() { Timeout = 30000 });
    }

    /// <summary>
    /// A choice that changes the filter, completed when the server query for the rest of the population has answered. The ACTION's own failure
    /// always propagates (round 8 first run: a select that was not on the page timed out, and swallowing that hid it); only a missing server
    /// query is tolerated — a population that fits the window asks nothing beyond it.
    /// </summary>
    private static async Task FilterAsync(IPage page, Func<Task> action)
    {
        var answered = page.WaitForResponseAsync(r => r.Url.Contains("discover/query", StringComparison.Ordinal), new() { Timeout = 60000 });
        await action();
        try { await answered; }
        catch (TimeoutException) { }
    }

    private static async Task ChooseAsync(IPage page, string selector)
    {
        var button = page.Locator(selector).First;
        if (await button.CountAsync() == 0) return;
        if (await button.GetAttributeAsync("aria-checked") == "true" || (await button.GetAttributeAsync("class") ?? "").Contains("is-current", StringComparison.Ordinal)) return;
        await FilterAsync(page, () => button.ClickAsync());
    }

    private sealed record Listed(List<string> All, HashSet<string> Window, HashSet<string> Beyond);

    /// <summary>
    /// Types the search words, waits for the page and the server query, then reads EVERY row: the loaded window's list (groups expanded, «vis
    /// flere» pressed) and the matches beyond it («Vis flere» until the total). Asserts 0 missing, 0 extra, 0 duplicate tokens against the oracle.
    /// </summary>
    private async Task<Listed> ExpectListedAsync(IPage page, string words, IEnumerable<Written> expected, string step)
    {
        var clock = Stopwatch.StartNew();
        var search = page.GetByTestId("mtd-search");
        if (await search.InputValueAsync() != words) await FilterAsync(page, () => search.FillAsync(words));
        var window = await WindowTokensAsync(page);
        var beyond = await BeyondTokensAsync(page);
        var listed = window.Concat(beyond).ToList();
        var want = expected.Select(w => w.Token).ToHashSet(StringComparer.Ordinal);
        Step(step, new { ms = clock.ElapsedMilliseconds, expected = want.Count, window = window.Count, beyond = beyond.Count,
            missing = want.Except(listed).Take(10), extra = listed.Except(want).Take(10), duplicates = listed.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).Take(10) });
        listed.Should().OnlyHaveUniqueItems($"{step}: 0 duplicate identities");
        listed.Except(want).Should().BeEmpty($"{step}: 0 extra identities");
        want.Except(listed).Should().BeEmpty($"{step}: 0 missing identities");
        return new(listed, [.. window], [.. beyond]);
    }

    private static async Task<List<string>> WindowTokensAsync(IPage page)
    {
        var expand = page.GetByTestId("mtd-groups-expand");
        if (await expand.CountAsync() > 0 && await expand.First.IsVisibleAsync()) await expand.First.DispatchEventAsync("click");
        for (var i = 0; i < 400; i++)
        {
            var more = page.Locator("[data-testid=mtd-more] button, button[data-testid=mtd-more], [data-testid=mtd-sgroup-more] button, button[data-testid=mtd-sgroup-more]");
            var clicked = false;
            for (var m = 0; m < await more.CountAsync(); m++) if (await more.Nth(m).IsVisibleAsync()) { await more.Nth(m).DispatchEventAsync("click"); clicked = true; break; }
            if (!clicked) break;
        }
        return [.. (await page.GetByTestId("mtd-scenario").AllInnerTextsAsync()).SelectMany(t => TokenRe().Matches(t).Select(m => m.Value).Distinct())];
    }

    private static async Task<List<string>> BeyondTokensAsync(IPage page)
    {
        // DEF-DASH-03 (2026-11-30): the list's data-beyond carries the server's total once the query has answered ("pending" before); the
        // «Treff …» section itself is shown only when there are matches (or an error).
        var list = page.GetByTestId("mtd-scenarios");
        if (await list.CountAsync() == 0) return [];
        var clock = Stopwatch.StartNew();
        string state;
        while ((state = await list.GetAttributeAsync("data-beyond") ?? "pending") == "pending")
        {
            if (clock.ElapsedMilliseconds > 120000) throw new TimeoutException("The server query beyond the window never answered.");
            await Task.Delay(100);
        }
        if (state == "error") throw new InvalidOperationException(await page.GetByTestId("mtd-beyond-error").InnerTextAsync());
        var want = int.Parse(state);
        if (want == 0) return [];
        var section = page.GetByTestId("mtd-beyond");
        await section.WaitForAsync(new() { Timeout = 60000 });
        for (var i = 0; i < 400 && await page.GetByTestId("mtd-beyond-row").CountAsync() < want; i++)
        {
            var before = await page.GetByTestId("mtd-beyond-row").CountAsync();
            await page.GetByTestId("mtd-beyond-more").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtd-beyond-row")).Not.ToHaveCountAsync(before, new() { Timeout = 120000 });
        }
        var tokens = (await page.GetByTestId("mtd-beyond-row").AllInnerTextsAsync()).SelectMany(t => TokenRe().Matches(t).Select(m => m.Value).Distinct()).ToList();
        tokens.Should().HaveCount(want, "every match the server's total names is listed");
        return tokens;
    }

    /// <summary>Opens the scenario (from the window list or from the matches beyond it) and records a Manuell/Teknisk/Begge choice.</summary>
    private async Task DecideAsync(IPage page, string token, string kind, bool beyond)
    {
        await ExpectListedAsync(page, token, [new(token, "", "", "", "")], $"open {token}");
        // The previous scenario's detail drawer lies over the list (the isolated host's viewport): the list control is pressed directly, as the
        // other journeys do (TestOverviewBrowserSession.ReadDiscoverAsync), not through the drawer.
        if (beyond) await page.GetByTestId("mtd-beyond-row").Filter(new() { HasTextString = token }).GetByTestId("mtd-beyond-open").DispatchEventAsync("click");
        else await page.GetByTestId("mtd-scenario").Filter(new() { HasTextString = token }).First.GetByTestId("mtd-show-details").DispatchEventAsync("click"); // details open only from «Vis detaljer» (2026-12-01)
        await Assertions.Expect(page.GetByTestId("mtd-detail-title")).ToContainTextAsync(token, new() { Timeout = 60000 });
        var secondary = page.GetByTestId("mtd-detail-secondary");
        await secondary.WaitForAsync(new() { Timeout = 60000 });
        if (await secondary.GetAttributeAsync("open") is null) await secondary.Locator("summary").First.ClickAsync();
        var option = page.Locator($"[data-testid=mtd-kind-option][data-kind={kind}]");
        await Assertions.Expect(option).ToBeEnabledAsync(new() { Timeout = 60000 });
        await option.ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtd-kind")).ToHaveAttributeAsync("data-decided", "true", new() { Timeout = 60000 });
        // «Lukk» closes the detail drawer (narrower than three columns it lies over the list and the view switch), as a person does.
        var close = page.GetByTestId("mtd-drawer-close");
        if (await close.CountAsync() > 0 && await close.IsVisibleAsync()) await close.ClickAsync();
        Step($"decided {token} = {kind}", new { beyond });
    }

    /// <summary>Technical Testing's complete technical population (focus=technical) as the dashboard receives it: the tokens it holds.</summary>
    private async Task<(HashSet<string> Tokens, int ExcludedManual)> TechnicalPopulationAsync(IPage page)
    {
        var response = await page.RunAndWaitForResponseAsync(
            () => page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded }),
            r => r.Url.Contains("discover/last", StringComparison.Ordinal) && r.Url.Contains("focus=technical", StringComparison.Ordinal) && r.Status == 200, new() { Timeout = 240000 });
        var body = await response.TextAsync();
        var excluded = System.Text.Json.JsonDocument.Parse(body).RootElement.TryGetProperty("population", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Object
            && p.TryGetProperty("excludedManual", out var e) ? e.GetInt32() : 0;
        return ([.. TokenRe().Matches(body).Select(m => m.Value)], excluded);
    }

    /// <summary>The project key Testoversikt sends (the shown import), read from the request itself.</summary>
    private async Task<string> ShownKeyAsync(IPage page)
    {
        var request = await page.RunAndWaitForRequestAsync(
            () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
            r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 240000 });
        return Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
    }

    /// <summary>The testing header's version notice on Testoversikt (null when the shown version and the environment's agree).</summary>
    private async Task<(string Kind, string? Shown, string? Environment)?> VersionNoticeAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("twh").WaitForAsync(new() { Timeout = 120000 });
        await ModuleFirstSteps.WaitChoosingAllModulesAsync(page, page.GetByTestId("mto-kpis").Or(page.GetByTestId("mto-error")), 240000);
        var conflict = page.GetByTestId("twh-version-conflict");
        if (await conflict.CountAsync() > 0)
            return ("conflict", await conflict.GetAttributeAsync("data-shown-import"), await conflict.GetAttributeAsync("data-environment-import"));
        var unknown = page.GetByTestId("twh-version-unknown");
        if (await unknown.CountAsync() > 0) return ("unknown", await unknown.GetAttributeAsync("data-shown-import"), null);
        return null;
    }
}
