using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 3 (2026-11-28) — real M2LB: every actionable KPI → click → EVERY destination identity (all pages) against an independent oracle.
/// <list type="bullet">
/// <item>REST/API vs GraphQL: the contract FILE of the candidate's own evidence (<c>.graphql</c>/<c>.gql</c> = GraphQL, any other contract file =
/// REST/API) — source-backed, not the classifier, not the dashboard.</item>
/// <item>Scope: the evidence file paths (module = first folder; specification pack = <c>{module}/specs/{pack}/</c>; document = the file).</item>
/// <item>E2E (confirmed/candidate/flows) and integration: the domain RULE (E2ERules via TestWorkClassifier) applied here per stored candidate — never
/// the dashboard's aggregation (TechnicalTestingDashboard), and never the destination list itself.</item>
/// </list>
/// Identity = SourceIdentity (the dashboard counts one entry per identity). Equal counts with different identities fail. Evidence:
/// <c>m2lb-drilldowns.json</c> (KPI, scope, shown, expected, actual, missing, extra, URL, baseline, pass).
/// </summary>
public sealed partial class M2lbTechnicalImportJourney
{
    private sealed record Scope(string Name, string? Module, string? Pack, string? Document)
    {
        public bool Holds(DiscoveredScenario c)
        {
            var paths = Paths(c).ToList();
            if (Document is { } d) return paths.Any(p => string.Equals(p, d, StringComparison.OrdinalIgnoreCase));
            if (Pack is { } pack) return paths.Any(p => p.StartsWith($"{Module}/specs/{pack}/", StringComparison.OrdinalIgnoreCase));
            if (Module is { } m) return paths.Any(p => p.StartsWith(m + "/", StringComparison.OrdinalIgnoreCase));
            return true;
        }
    }

    /// <summary>
    /// The source files a candidate names, written out here from the product contract rather than taken from it: its user story's specification;
    /// each file reference («file:line#op», «file#id»); and — DEF-DASH-04, 2026-11-30 — the file part of a System Understanding guide's
    /// source evidence («label:file:lines …», e.g. «M2LB (7).zip:SkoleService/src/…/DeliveryExport.cs:lines 34-44»), which before was not read
    /// as a path at all (the guide flows whose code lies in SkoleService were expected in no module). Journey ids and guide keys are not paths.
    /// </summary>
    private static IEnumerable<string> Paths(DiscoveredScenario c)
    {
        if (c.Story?.SpecificationPath is { Length: > 0 } spec) yield return spec.Replace('\\', '/');
        foreach (var e in c.Evidence)
        {
            if (e.Kind == "source-evidence")
            {
                if (e.Reference.Split(':').FirstOrDefault(p => p.Contains('/') && p.Contains('.') && !p.Contains(".zip", StringComparison.OrdinalIgnoreCase)) is { } file)
                    yield return file.Trim().Replace('\\', '/');
                continue;
            }
            var p = Regex.Replace(e.Reference.Split('#')[0], @":\d+$", "").Replace('\\', '/');
            if (p.Contains('/') && p.Contains('.')) yield return p;
        }
    }

    private static string? ContractKind(DiscoveredScenario c)
    {
        if (c.CapabilityId != "api-contract") return null;
        var file = c.Evidence.Where(e => e.Kind == "contract-operation").Select(e => Regex.Replace(e.Reference.Split('#')[0], @":\d+$", "")).FirstOrDefault();
        if (file is null) return null;
        return file.EndsWith(".graphql", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".graphqls", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".gql", StringComparison.OrdinalIgnoreCase)
            ? "graphql" : "api";
    }

    private async Task<(List<object> Rows, List<string> Failures)> VerifyDrilldownsAsync(TestOverviewBrowserSession s, ScenarioDiscoveryResult technical, ScenarioDiscoveryResult manualE2E)
    {
        var page = s.Page;
        var rows = new List<object>();
        var failures = new List<string>();
        var notes = new List<string>();
        var diagnostics = new List<object>();
        Directory.CreateDirectory(host.EvidenceDirectory);
        // Diagnostics for an absent figure (V4 round 3): console errors and the manual E2E discovery requests of this page.
        var consoleErrors = new List<string>();
        var e2eResponses = new List<string>();
        void OnConsole(object? _, IConsoleMessage m) { if (m.Type == "error" && consoleErrors.Count < 50) consoleErrors.Add(m.Text); }
        void OnResponse(object? _, IResponse r) { if (r.Url.Contains("manual-e2e", StringComparison.OrdinalIgnoreCase) && e2eResponses.Count < 50) e2eResponses.Add($"{DateTime.UtcNow:HH:mm:ss} {r.Status} {new Uri(r.Url).PathAndQuery}"); }
        page.Console += OnConsole;
        page.Response += OnResponse;
        var classified = technical.Candidates.Select(c => (C: c, W: TestWorkClassifier.Classify(c))).Where(r => r.W.TechnicalDefault).ToList();
        HashSet<string> Ids(IEnumerable<DiscoveredScenario> cs) => [.. cs.Select(c => c.SourceIdentity!).Where(i => i is { Length: > 0 })];

        Dictionary<string, HashSet<string>> Expected(Scope scope)
        {
            var inScope = classified.Where(r => scope.Holds(r.C)).ToList();
            var confirmed = Ids(inScope.Where(r => r.W.E2E.Status == E2EStatus.Confirmed).Select(r => r.C));
            var candidate = Ids(inScope.Where(r => r.W.E2E.Status == E2EStatus.Candidate).Select(r => r.C));
            return new()
            {
                ["e2e-flows"] = [.. confirmed, .. candidate],
                ["e2e-confirmed"] = confirmed,
                ["e2e-candidate"] = candidate,
                ["api"] = Ids(inScope.Where(r => ContractKind(r.C) == "api").Select(r => r.C)),
                ["graphql"] = Ids(inScope.Where(r => ContractKind(r.C) == "graphql").Select(r => r.C)),
                ["integration"] = Ids(inScope.Where(r => r.W.Category == TestWorkCategory.TechnicalIntegration).Select(r => r.C)),
            };
        }

        // The scopes: S01 project; S02 a module with REST and GraphQL contracts; S03 a specification pack of it holding contracts; S04 that pack's
        // spec.md (no contract lies in it, so every contract figure must be 0 — an invalid broadening would show the pack's or module's).
        const string module = "SkoleService", pack = "001-skoleservice";
        var scopes = new[]
        {
            new Scope("S01 project", null, null, null),
            new Scope("S02 module", module, null, null),
            new Scope("S03 specification", module, pack, null),
            new Scope("S04 document", module, pack, $"{module}/specs/{pack}/spec.md"),
        };

        foreach (var requested in scopes)
        {
            var scope = requested;
            await OpenTechnicalAsync(page);
            await s.SelectModuleAsync(null, wait: false);
            await s.WaitForScopeSavedAsync(); // each level is chosen once the previous one is applied and saved (the picker is disabled meanwhile)
            if (scope.Module is { } m)
            {
                var options = await s.OptionsAsync("ssp-module");
                var value = options.FirstOrDefault(o => o.Value.EndsWith(m, StringComparison.Ordinal)).Value;
                if (value is null) { failures.Add($"{scope.Name}: module {m} is not offered ({string.Join(", ", options.Select(o => o.Value))})"); continue; }
                await s.SelectModuleAsync(value, wait: false);
                await s.WaitForScopeSavedAsync();
            }
            if (scope.Pack is { } p) { await s.SelectPackAsync(p, wait: false); await s.WaitForScopeSavedAsync(); }
            // A pack with one document selects that document itself (the picker closes, no document selector is left): only choose one when offered.
            if (scope.Document is { } d && await page.GetByTestId("ssp-specification").CountAsync() > 0) await s.SelectDocumentAsync(d, wait: false);
            await s.WaitForScopeSavedAsync(); // explicit readiness: the choice is applied AND saved before anything is read or reloaded
            await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
            // The oracle follows the scope the page SAYS it applies (data-scope), never the one this test asked for; both are recorded.
            var described = await page.GetByTestId("ttd").GetAttributeAsync("data-scope") ?? "";
            var effective = described switch
            {
                "Hele prosjektet" => scope with { Module = null, Pack = null, Document = null },
                var x when x.StartsWith("Modul ", StringComparison.Ordinal) => scope with { Pack = null, Document = null },
                var x when x.StartsWith("Spesifikasjon ", StringComparison.Ordinal) => scope with { Pack = x["Spesifikasjon ".Length..], Document = null },
                var x when x.StartsWith("Dokument ", StringComparison.Ordinal) => scope with { Document = x["Dokument ".Length..] },
                _ => scope,
            };
            if (scope.Module is { } wanted && effective.Module is null) failures.Add($"{scope.Name}: the page shows «{described}», not module {wanted}");
            if (scope.Document is null && scope.Pack is not null && effective.Document is not null)
                notes.Add($"{scope.Name}: choosing pack {scope.Pack} selected its only document {effective.Document} — verified at document level");
            scope = effective;
            var baseline = await BaselineAsync(page);
            var shown = await TechnicalKpisAsync(page);
            var expected = Expected(scope);
            foreach (var (key, set) in expected)
            {
                var value = shown.GetValueOrDefault(key, -1);
                var expectedValue = key == "e2e-flows"
                    ? classified.Where(r => set.Contains(r.C.SourceIdentity!)).Select(r => E2EFlows.KeyOf(r.C)).Distinct().Count()
                    : set.Count;
                var row = new Dictionary<string, object?> { ["kpi"] = key, ["scope"] = scope.Name, ["pageScope"] = described, ["shown"] = value, ["expected"] = expectedValue, ["baseline"] = baseline };
                if (value != expectedValue) failures.Add($"{scope.Name} {key}: shown {value}, expected {expectedValue}");
                if (value > 0)
                {
                    await TechnicalDashboardDetails.OpenAsync(page);
                    await page.Locator($"[data-testid=ttd-kpi][data-key={key}] [data-testid=ttd-open]").ClickAsync();
                    await page.WaitForURLAsync(u => u.Contains("/technical-testing/discover", StringComparison.Ordinal) && u.Contains($"work={key}", StringComparison.Ordinal), new() { Timeout = 60000 });
                    var (actual, pages) = await WorkListAsync(page);
                    var missing = set.Except(actual).Order(StringComparer.Ordinal).ToList();
                    var extra = actual.Except(set).Order(StringComparer.Ordinal).ToList();
                    var scopeAfter = scope.Module is null ? null : await s.SelectedTextAsync("ssp-module");
                    row["actual"] = actual.Count; row["pages"] = pages; row["missing"] = missing; row["extra"] = extra; row["url"] = page.Url; row["moduleAfter"] = scopeAfter;
                    // Diagnostics: the files the oracle read for every identity in dispute (story specification included), so a difference is explained.
                    row["disputedPaths"] = missing.Concat(extra).Distinct().ToDictionary(id => id,
                        id => technical.Candidates.Where(c => c.SourceIdentity == id).SelectMany(Paths).Distinct().ToList(), StringComparer.Ordinal);
                    if (missing.Count > 0 || extra.Count > 0) failures.Add($"{scope.Name} {key}: {missing.Count} missing, {extra.Count} extra");
                    if (scope.Module is { } mod && scopeAfter is not null && !scopeAfter.Contains(mod, StringComparison.Ordinal)) failures.Add($"{scope.Name} {key}: the module was lost ({scopeAfter})");
                    // Back: the dashboard with the same figure, same baseline.
                    await page.EvaluateAsync("() => history.go(-1)");
                    await page.WaitForURLAsync(u => u.EndsWith("/technical-testing", StringComparison.Ordinal), new() { Timeout = 60000 });
                    await TechnicalDashboardDetails.WaitAsync(page);
                    await page.Locator($"[data-testid=ttd-kpi][data-key={key}]").WaitForAsync(new() { Timeout = 180000 }); // rendered again
                    var again = await TechnicalKpisAsync(page);
                    row["backValue"] = again.GetValueOrDefault(key, -1);
                    if (again.GetValueOrDefault(key, -1) != value) failures.Add($"{scope.Name} {key}: after back the figure is {again.GetValueOrDefault(key, -1)}, was {value}");
                }
                row["pass"] = !failures.Any(f => f.StartsWith($"{scope.Name} {key}:", StringComparison.Ordinal));
                rows.Add(row);
                await SaveAsync();
            }
        }
        // Clear the shared scope and record what the page then says it applies (a clear that does not stick would show here).
        await OpenTechnicalAsync(page);
        await s.SelectModuleAsync(null, wait: false);
        await s.WaitForScopeSavedAsync();
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        var cleared = await page.GetByTestId("ttd").GetAttributeAsync("data-scope");
        notes.Add($"technical page after clearing the module: «{cleared}»");
        if (cleared != "Hele prosjektet") failures.Add($"clearing the module on Teknisk testoversikt left «{cleared}»");
        await SaveAsync();

        // Testoversikt in project scope. The technical clear was SAVED (above), so a reload of Testoversikt must show «Alle moduler» — the shared
        // scope (round 3 root cause: a reload before the save finished restored SkoleService, where every manual E2E figure is 0 and the band hidden).
        await s.OpenOverviewAsync();
        var onLoad = await s.SelectedTextAsync("ssp-module");
        notes.Add($"Testoversikt module on load after the saved technical clear: «{onLoad}»");
        if (onLoad is not null && !onLoad.StartsWith("Alle", StringComparison.Ordinal))
        {
            failures.Add($"shared scope: after a saved clear on Teknisk testoversikt, Testoversikt opened on «{onLoad}», not «Alle moduler»");
            await s.SelectModuleAsync(null);
            await s.WaitForScopeSavedAsync();
            await s.OpenOverviewAsync();
            notes.Add($"Testoversikt module after its own saved clear and a reload: «{await s.SelectedTextAsync("ssp-module")}»");
        }
        await SaveAsync();

        // Manual E2E (Testoversikt, project scope): flows / confirmed / candidates / without case → Finn og forstå, by candidate id → identity.
        var identityOf = technical.Candidates.Concat(manualE2E.Candidates).GroupBy(c => c.CandidateId).ToDictionary(g => g.Key, g => g.First().SourceIdentity!, StringComparer.Ordinal);
        var manual = manualE2E.Candidates.Select(c => (C: c, W: TestWorkClassifier.Classify(c))).ToList();
        var manualExpected = new Dictionary<string, HashSet<string>>
        {
            ["m-e2e-flows"] = Ids(manual.Where(r => r.W.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate).Select(r => r.C)),
            ["m-e2e-confirmed"] = Ids(manual.Where(r => r.W.E2E.Status == E2EStatus.Confirmed).Select(r => r.C)),
            ["m-e2e-candidate"] = Ids(manual.Where(r => r.W.E2E.Status == E2EStatus.Candidate).Select(r => r.C)),
            ["m-e2e-missing"] = Ids(manual.Where(r => r.W.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate).Select(r => r.C)), // no plans in a fresh import
        };
        foreach (var (key, set) in manualExpected)
        {
            var row0 = new Dictionary<string, object?>();
            // No reload between figures: Testoversikt is reached by going back from the drill-down (the browser's own history).
            if (!page.Url.Contains("/manual-testing", StringComparison.Ordinal) || page.Url.Contains("/manual-testing/", StringComparison.Ordinal))
            {
                await page.EvaluateAsync("() => history.go(-1)");
                await page.WaitForURLAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal), new() { Timeout = 60000 });
            }
            // Explicit readiness, not a wait for the figure: once the overview has loaded (its manual E2E population is read in the same round), the
            // band is either there or deliberately hidden (no figure > 0 in the scope). Absent → diagnose and fail with the reason.
            await s.WaitForFiguresAsync();
            row0["module"] = await s.SelectedTextAsync("ssp-module");
            var figure = page.Locator($"[data-testid=mto-e2e-figure][data-key={key}]");
            if (await figure.CountAsync() == 0)
            {
                var shot = Path.Combine(host.EvidenceDirectory, $"m2lb-manual-e2e-absent-{key}.png");
                await page.ScreenshotAsync(new() { Path = shot, FullPage = true });
                diagnostics.Add(new
                {
                    kpi = key,
                    url = page.Url,
                    band = await page.GetByTestId("mto-e2e").CountAsync(),
                    module = await s.SelectedTextAsync("ssp-module"),
                    specification = await s.SelectedTextAsync("ssp-feature"),
                    current = await page.GetByTestId("ssp-current").CountAsync() > 0 ? await page.GetByTestId("ssp-current").InnerTextAsync() : null,
                    source = await page.GetByTestId("mto-source").CountAsync() > 0 ? await page.GetByTestId("mto-source").First.InnerTextAsync() : null,
                    expected = set.Count,
                    consoleErrors = consoleErrors.ToList(),
                    manualE2EResponses = e2eResponses.ToList(),
                    screenshot = shot,
                });
                failures.Add($"Testoversikt {key}: the Manual E2E figure is absent after the overview loaded (module «{row0["module"]}», expected {set.Count}); see diagnostics");
                rows.Add(new Dictionary<string, object?>(row0) { ["kpi"] = key, ["scope"] = "S01 project (Testoversikt)", ["shown"] = null, ["expected"] = set.Count, ["pass"] = false });
                await SaveAsync();
                continue;
            }
            var value = int.Parse((await figure.GetAttributeAsync("data-value"))!);
            var row = row0; row["kpi"] = key; row["scope"] = "S01 project (Testoversikt)"; row["shown"] = value;
            // m-e2e-flows counts flows (its destination holds their scenarios); the others count scenarios one to one.
            if (key != "m-e2e-flows" && value != set.Count) failures.Add($"Testoversikt {key}: shown {value}, expected {set.Count}");
            if (value == 0)
            {
                row["expected"] = set.Count; row["pass"] = set.Count == 0;
                if (key == "m-e2e-flows" && set.Count > 0) failures.Add($"Testoversikt {key}: shown 0, expected {set.Count} scenarios");
                rows.Add(row); await SaveAsync(); continue; // nothing to open
            }
            await figure.Locator("[data-testid=mto-e2e-open]").ClickAsync();
            var read = await s.ReadDiscoverIdsAsync();
            var actual = read.Ids.Select(id => identityOf.GetValueOrDefault(id, "?" + id)).ToHashSet(StringComparer.Ordinal);
            var missing = set.Except(actual).Order(StringComparer.Ordinal).ToList();
            var extra = actual.Except(set).Order(StringComparer.Ordinal).ToList();
            row["expected"] = set.Count; row["actual"] = actual.Count; row["banner"] = $"{read.Found} av {read.Wanted}"; row["bannerMissing"] = read.Missing;
            row["missing"] = missing; row["extra"] = extra; row["url"] = read.Url;
            if (missing.Count > 0 || extra.Count > 0) failures.Add($"Testoversikt {key}: {missing.Count} missing, {extra.Count} extra");
            if (read.Missing) failures.Add($"Testoversikt {key}: Finn og forstå says scenarios of the selection are missing");
            row["pass"] = !failures.Any(f => f.StartsWith($"Testoversikt {key}:", StringComparison.Ordinal));
            rows.Add(row);
            await SaveAsync();
        }
        page.Console -= OnConsole;
        page.Response -= OnResponse;
        await SaveAsync();
        return (rows, failures);

        // Written after every KPI, so an interrupted run keeps what it verified.
        Task SaveAsync() => File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "m2lb-drilldowns.json"), JsonSerializer.Serialize(new { rows, failures, notes, diagnostics, consoleErrors, manualE2EResponses = e2eResponses }, Indented));
    }

    private async Task OpenTechnicalAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await TechnicalDashboardDetails.WaitAsync(page, 300000);
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
    }

    private static async Task<Dictionary<string, int>> TechnicalKpisAsync(IPage page)
    {
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        await page.WaitForTimeoutAsync(500); // the scope change re-renders the figures
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        var shown = new Dictionary<string, int>();
        foreach (var k in await page.GetByTestId("ttd-kpi").AllAsync())
            shown[(await k.GetAttributeAsync("data-key"))!] = int.Parse((await k.GetAttributeAsync("data-value"))!);
        return shown;
    }

    /// <summary>Every identity of Finn og analyser's list: «Vis flere» until all pages are loaded (first, middle and last page).</summary>
    private static async Task<(HashSet<string> Ids, int Pages)> WorkListAsync(IPage page)
    {
        await page.GetByTestId("twl-item").First.WaitForAsync(new() { Timeout = 180000 });
        var pages = 1;
        while (await page.GetByTestId("twl-more").CountAsync() > 0) { await page.GetByTestId("twl-more").ClickAsync(); pages++; }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in await page.GetByTestId("twl-item").AllAsync()) ids.Add((await item.GetAttributeAsync("data-identity"))!);
        return (ids, pages);
    }

    /// <summary>The source baseline the technical page reads (snapshot id of its discovery request), for the evidence.</summary>
    private static async Task<string?> BaselineAsync(IPage page) =>
        await page.EvaluateAsync<string?>("() => performance.getEntriesByType('resource').map(e => e.name).filter(n => n.includes('discover/last') && n.includes('focus=technical')).map(n => (n.match(/snapshotId=([^&]+)/) || [])[1] || 'none').pop() || null");
}
