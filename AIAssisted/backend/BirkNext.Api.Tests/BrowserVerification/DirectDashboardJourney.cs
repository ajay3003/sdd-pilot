using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Dashboard accuracy (2026-11-30) — the tester's DIRECT sequence, which no other journey covers (they open Finn og forstå, which stores the
/// discovery, before any dashboard): import the real M2LB archive → choose NO specification → open Testoversikt → open Teknisk testoversikt →
/// open Finn og forstå → «Alle scenarioer» → Testoversikt again. Every displayed figure is written to <c>direct-dashboard.json</c> with the stored
/// records it should equal (the oracle is computed here from the stored discovery and the shared classification contract, not by the page), and a
/// screenshot per step. The assertions are the contract: a dashboard either shows figures that equal the stored records of its stated scope, or says
/// plainly that they are not computed yet — never a zero for something that was not counted; «Alle scenarioer» lists every scenario it counts.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class DirectDashboardJourney(IsolatedBrowserHost host)
{
    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [M2lbBrowserFact]
    public async Task Import_then_open_the_dashboards_directly_without_a_specification_and_every_figure_is_honest()
    {
        var bytes = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!);
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?> { ["archiveSha256"] = sha, ["archiveSize"] = bytes.LongLength };
        var problems = new List<string>();
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            // Its own project name: the journeys share one isolated host, and M2lbTechnicalImportJourney imports the same archive as «M2LB».
            await s.ImportArchiveAsync("M2LB-direct", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await s.Page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"direct-{name}.png"), FullPage = true });

            // 1. Testoversikt, straight after the import (no specification chosen, Finn og forstå never opened).
            var request = await s.Page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(s.Page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);
            await s.WaitForFiguresAsync();
            await s.Page.WaitForTimeoutAsync(3000); // the E2E band loads after the core figures
            evidence["projectKey"] = key;
            evidence["1-testoversikt"] = await ReadTestoversiktAsync(s);
            await Shot("1-testoversikt");
            var storedBefore = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=manual-e2e");
            evidence["1-stored-discovery"] = storedBefore is null ? "none" : new { storedBefore.DiscoveryId, storedBefore.SelectionScope, total = storedBefore.Population?.Stored };

            // 2. Teknisk testoversikt, still without Finn og forstå.
            await s.Page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await TechnicalDashboardDetails.WaitAsync(s.Page, 300000);
            await Assertions.Expect(s.Page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
            evidence["2-teknisk"] = await ReadTechnicalAsync(s);
            if (((TechRead)evidence["2-teknisk"]!).NoDiscovery is { } nd) problems.Add($"Teknisk testoversikt opened straight after the import says: {nd}");
            await Shot("2-teknisk");

            // 3. Finn og forstå → «Alle scenarioer».
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await s.Page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 300000 });
            await Assertions.Expect(s.Page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 600000 });
            await s.Page.WaitForTimeoutAsync(3000);
            var suggestions = await IntOf(s.Page.GetByTestId("mtd-count-suggestions"));
            await Shot("3a-finn-og-forsta");
            var all = s.Page.Locator("[data-testid=mtd-show-all], [data-testid=mtd-story][data-story='']");
            var allButtons = await all.CountAsync();
            string? allLabel = null;
            if (allButtons > 0)
            {
                allLabel = (await all.First.InnerTextAsync()).Trim();
                await all.First.ClickAsync();
                await s.Page.WaitForTimeoutAsync(3000);
            }
            var rows = await s.Page.GetByTestId("mtd-scenario").CountAsync();
            var empty = await s.Page.GetByTestId("mtd-empty").CountAsync() > 0 ? await s.Page.GetByTestId("mtd-empty").First.InnerTextAsync() : null;
            await Shot("3b-alle-scenarioer");
            var stored = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}");
            evidence["3-finn-og-forsta"] = new { suggestions, allButtons, allLabel, rowsShownAfterAll = rows, empty, storedScope = stored?.SelectionScope, storedTotal = stored?.TotalCandidates, storedSent = stored?.Candidates.Count };
            // Groups start collapsed by design (2026-11-26 blocker fix): «Alle scenarioer» shows its scenarios as rows or as groups that hold them.
            var groups = await s.Page.Locator("[data-testid=mtd-sgroup][data-depth='0'] [data-testid=mtd-sgroup-count]").AllInnerTextsAsync();
            var inGroups = groups.Sum(g => int.TryParse(new string(g.Where(char.IsDigit).ToArray()), out var n) ? n : 0);
            var listed = Math.Max(rows, inGroups);
            evidence["3-alle-listed"] = new { rows, groups = groups.Count, inGroups };
            var cardCount = int.TryParse(new string(((allLabel ?? "").Split('\n').ElementAtOrDefault(1) ?? "").TakeWhile(ch => char.IsDigit(ch) || ch == ' ' || ch == '\u00A0').Where(char.IsDigit).ToArray()), out var cc) ? cc : (int?)null;
            evidence["3-alle-card"] = cardCount;
            if (cardCount is { } promised && listed != promised) problems.Add($"«Alle scenarioer» says {promised} but lists {listed} (DEF-DASH-05).");
            if (suggestions is > 0 && listed == 0) problems.Add($"«Alle scenarioer» lists nothing although the page counts {suggestions} suggestions ({empty ?? "no empty-state text"}).");
            if (await s.Page.GetByTestId("mtd-beyond").CountAsync() > 0 && (await s.Page.GetByTestId("mtd-beyond").InnerTextAsync()).Contains("(0)"))
                problems.Add("«Alle scenarioer» shows «Treff … (0)» above the list (DEF-DASH-03).");

            // 4. Testoversikt again, now that a discovery is stored: the figures that depend on it must now equal the oracle.
            await s.OpenOverviewAsync();
            await s.Page.WaitForTimeoutAsync(3000);
            var after = await ReadTestoversiktAsync(s);
            evidence["4-testoversikt-after-discovery"] = after;
            await Shot("4-testoversikt-after");
            var manualE2E = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=manual-e2e");
            if (manualE2E is not null)
            {
                var m = manualE2E.Candidates.Select(c => (c, w: TestWorkClassifier.Classify(c))).ToList();
                var oracle = new Dictionary<string, int>
                {
                    ["m-e2e-flows"] = m.Where(x => x.w.E2E.IsE2E).Select(x => E2EFlows.KeyOf(x.c)).Distinct().Count(),
                    ["m-e2e-confirmed"] = m.Count(x => x.w.E2E.Status == E2EStatus.Confirmed),
                    ["m-e2e-candidate"] = m.Count(x => x.w.E2E.Status == E2EStatus.Candidate),
                };
                evidence["4-oracle-manual-e2e"] = oracle;
                foreach (var (k, v) in oracle)
                    if (after.E2E.TryGetValue(k, out var shownV) && shownV != v) problems.Add($"Testoversikt {k} shows {shownV}, the stored records give {v}.");
            }
            // Before the discovery existed, a figure that depends on it may say «not computed», but must never show a value that later changes.
            var before = (TestoversiktRead)evidence["1-testoversikt"]!;
            foreach (var (k, v) in before.E2E)
                if (after.E2E.TryGetValue(k, out var later) && later != v) problems.Add($"Testoversikt {k} showed {v} before Finn og forstå was opened and {later} after: a value shown before the discovery existed was not a count.");
            foreach (var (k, v) in before.Kpis)
                if (after.Kpis.TryGetValue(k, out var later) && later != v) problems.Add($"Testoversikt KPI {k} changed from {v} to {later} only because Finn og forstå was opened.");

            // 5. Teknisk testoversikt in the project scope and in the SkoleService module scope against SOURCE-derived oracles: the stored technical
            //    population classified by the shared contract, and — for the module — the work whose own source files lie in «SkoleService/».
            var tech = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=technical");
            if (tech is null) problems.Add("No technical population is stored after the dashboards were opened.");
            else
            {
                var work = tech.Candidates.GroupBy(c => c.SourceIdentity).Select(g => g.First()).Select(c => (c, w: TestWorkClassifier.Classify(c))).ToList();
                Dictionary<string, int> Oracle(IEnumerable<(DiscoveredScenario c, TestWorkClassification w)> rows)
                {
                    var r = rows.ToList();
                    return new()
                    {
                        ["api"] = r.Count(x => x.w.Category == TestWorkCategory.TechnicalApi), ["graphql"] = r.Count(x => x.w.Category == TestWorkCategory.TechnicalGraphQl),
                        ["integration"] = r.Count(x => x.w.Category == TestWorkCategory.TechnicalIntegration),
                        ["e2e-confirmed"] = r.Count(x => x.w.E2E.Status == E2EStatus.Confirmed), ["e2e-candidate"] = r.Count(x => x.w.E2E.Status == E2EStatus.Candidate),
                        ["e2e-flows"] = r.Where(x => x.w.E2E.IsE2E).Select(x => E2EFlows.KeyOf(x.c)).Distinct().Count(),
                    };
                }
                static bool InSkoleService(DiscoveredScenario c) =>
                    c.Story?.SpecificationPath?.StartsWith("SkoleService/", StringComparison.Ordinal) == true
                    || c.Evidence.Any(e => e.Reference.Split(':').Any(p => p.TrimStart().StartsWith("SkoleService/", StringComparison.Ordinal)));
                var projectOracle = Oracle(work);
                var moduleOracle = Oracle(work.Where(x => InSkoleService(x.c)));
                evidence["5-oracle-project"] = projectOracle;
                evidence["5-oracle-skoleservice"] = moduleOracle;
                var techBefore = ((TechRead)evidence["2-teknisk"]!).Kpis;
                foreach (var (k, v) in projectOracle)
                    if (techBefore.TryGetValue(k, out var shownV) && shownV != v) problems.Add($"Teknisk testoversikt (opened first, project) {k} shows {shownV}, the stored records give {v}.");
                await s.OpenOverviewAsync();
                await s.SelectModuleAsync("SkoleService");
                await s.WaitForScopeSavedAsync();
                await s.Page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                await TechnicalDashboardDetails.WaitAsync(s.Page, 300000);
                await Assertions.Expect(s.Page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
                var module = await ReadTechnicalAsync(s);
                evidence["5-teknisk-skoleservice"] = module;
                await Shot("5-teknisk-skoleservice");
                var shownModule = module.Kpis;
                foreach (var (k, v) in moduleOracle)
                    if (shownModule.TryGetValue(k, out var shownV) && shownV != v) problems.Add($"Teknisk testoversikt (SkoleService) {k} shows {shownV}; the work whose own files lie in SkoleService/ gives {v}.");
                var scopeNote = await s.Page.GetByTestId("ttd-application-level").CountAsync() > 0;
                var unplaced = work.Count(x => !x.c.Evidence.Any(e => e.Reference.Contains('/')) && x.c.Story is null);
                if (unplaced > 0 && !scopeNote) problems.Add($"In the SkoleService scope, {unplaced} technical suggestions without a module are left out without saying so.");
                // Leaves the shared host as found: the module choice is stored per source import, and an import id is content-addressed, so
                // M2lbTechnicalImportJourney's project from the same archive would otherwise open in SkoleService (res-final2: manual E2E 3, not 14).
                await s.OpenOverviewAsync();
                await s.SelectModuleAsync(null);
                await s.WaitForScopeSavedAsync();
            }

            evidence["problems"] = problems;
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "direct-dashboard.json"), JsonSerializer.Serialize(evidence, Indented));
            problems.Should().BeEmpty("see direct-dashboard.json and the direct-*.png screenshots");
            s.FailedRequests.Should().BeEmpty("no request may fail with a server error");
            host.Violations.Should().BeEmpty();
            failed = false;
        }
        finally
        {
            if (failed && !evidence.ContainsKey("problems"))
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "direct-dashboard.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "direct-dashboard", failed);
        }
    }

    public sealed record TestoversiktRead(Dictionary<string, int?> Kpis, Dictionary<string, int> E2E, string? Scope, List<string> Notices);

    private static async Task<TestoversiktRead> ReadTestoversiktAsync(TestOverviewBrowserSession s)
    {
        var kpis = new Dictionary<string, int?>();
        foreach (var k in await s.Page.GetByTestId("mto-kpi").AllAsync())
            kpis[(await k.GetAttributeAsync("data-widget")) ?? "?"] = await IntOf(k.Locator(".mto-kpi-v"));
        var e2e = new Dictionary<string, int>();
        foreach (var f in await s.Page.GetByTestId("mto-e2e-figure").AllAsync())
            e2e[(await f.GetAttributeAsync("data-key"))!] = int.Parse((await f.GetAttributeAsync("data-value"))!);
        var notices = new List<string>();
        foreach (var id in new[] { "mto-e2e", "mto-source", "mto-scope-invalid", "mto-scope-error" })
            if (await s.Page.GetByTestId(id).CountAsync() > 0) notices.Add($"{id}: {(await s.Page.GetByTestId(id).First.InnerTextAsync()).Trim()}");
        var scope = await s.Page.GetByTestId("ssp").CountAsync() > 0 ? (await s.Page.GetByTestId("ssp").First.InnerTextAsync()).Trim() : null;
        return new(kpis, e2e, scope, notices);
    }

    public sealed record TechRead(Dictionary<string, int> Kpis, string? NoDiscovery, string? Scope, string? ApplicationLevelNote);

    private static async Task<TechRead> ReadTechnicalAsync(TestOverviewBrowserSession s)
    {
        var kpis = new Dictionary<string, int>();
        foreach (var k in await s.Page.GetByTestId("ttd-kpi").AllAsync())
            kpis[(await k.GetAttributeAsync("data-key"))!] = int.Parse((await k.GetAttributeAsync("data-value"))!);
        var noDiscovery = await s.Page.GetByTestId("ttd-no-discovery").CountAsync() > 0 ? await s.Page.GetByTestId("ttd-no-discovery").InnerTextAsync() : null;
        var scope = await s.Page.GetByTestId("ttd").CountAsync() > 0 ? await s.Page.GetByTestId("ttd").First.GetAttributeAsync("data-scope") : null;
        var note = await s.Page.GetByTestId("ttd-application-level").CountAsync() > 0 ? await s.Page.GetByTestId("ttd-application-level").InnerTextAsync() : null;
        return new(kpis, noDiscovery, scope, note);
    }

    private static async Task<int?> IntOf(ILocator l)
    {
        if (await l.CountAsync() == 0) return null;
        var t = new string((await l.First.InnerTextAsync()).Where(char.IsDigit).ToArray());
        return int.TryParse(t, out var n) ? n : null;
    }

    [GeneratedRegex(@"projectKey=([^&]+)")]
    private static partial Regex KeyRe();
}
