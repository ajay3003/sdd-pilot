using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using T = BirkNext.Api.Tests.BrowserVerification.TechnicalTestingFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Technical Testing V3 (2026-11-28) — Teknisk testoversikt in the isolated host against the technical fixture (<see cref="TechnicalTestingFixture"/>).
/// Expectations come from the fixture's declared operations (the oracle), never from the page code. Destination identities are compared as SETS
/// (operation names and source identities), never only counts. Evidence: <c>tech-journeys.json</c> (every step: shown figures, identities, URL).
/// One browser context, one test, sequential steps (memory-safe: one browser instance).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class TechnicalTestingBrowserJourneys(IsolatedBrowserHost host)
{
    private readonly List<object> _evidence = [];

    [IsolatedBrowserFact]
    public async Task TECH_B_technical_population_scope_drilldown_method_choice_continuity_and_navigation()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;

            // Fixture: the other application first, then Eridanus (current). Both through the real Project Import page.
            await s.ImportArchiveAsync(T.Other.Name, T.Archive(T.Other));
            var otherKey = await DiscoverAsync(page);
            await s.ImportArchiveAsync(T.Name, T.Archive(T.App), withSource: true);
            var key = await DiscoverAsync(page);
            key.Should().NotBe(otherKey);

            // TECH-B01 SOURCE → IMPORT (contracts): every declared operation became exactly one candidate of its contract file.
            var population = await TechnicalAsync(page, key);
            var ops = population.Candidates.Where(c => c.CapabilityId == "api-contract").ToList();
            Match(ops, T.Rest.Concat(T.GraphQl)).Should().BeEmpty("every declared operation is one candidate, nothing else (no auth variants declared)");
            population.Population.Should().NotBeNull("DEF-V3-01: the complete technical population, never a window");
            population.NotKept.Should().BeNull();
            var restIds = Identities(ops, T.Rest);
            var graphIds = Identities(ops, T.GraphQl);
            Step("TECH-B01 source→import", new { restIds, graphIds, population.Population });

            // TECH-B02 dashboard, project scope: REST and GraphQL figures equal the declared operations.
            await OpenDashboardAsync(page);
            var kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, T.GraphQl.Count));
            (await page.GetByTestId("ttd-partial").CountAsync()).Should().Be(0);
            (await page.GetByTestId("ttd-population").GetAttributeAsync("data-included")).Should().Be(population.Population!.Included.ToString());
            Step("TECH-B02 dashboard project", kpi);

            // TECH-B03/B04 drill-down: the REST figure opens Finn og analyser with EXACTLY the three Ordering operations (identity set), GraphQL likewise.
            foreach (var (figure, expected) in new[] { ("api", restIds), ("graphql", graphIds) })
            {
                await OpenDashboardAsync(page);
                await TechnicalDashboardDetails.OpenAsync(page);
                await page.Locator($"[data-testid=ttd-kpi][data-key={figure}] [data-testid=ttd-open]").ClickAsync();
                await page.WaitForURLAsync(u => u.Contains("/technical-testing/discover", StringComparison.Ordinal) && u.Contains($"work={figure}", StringComparison.Ordinal), new() { Timeout = 60000 });
                var shown = await ItemsAsync(page);
                shown.Should().BeEquivalentTo(expected, $"the {figure} figure opens exactly its operations");
                Step($"TECH-B0{(figure == "api" ? 3 : 4)} drill {figure}", new { url = page.Url, shown });
            }

            // TECH-B05/B06/B07 module scope and clearing: each module shows only its own contract; clearing restores the project figures.
            await OpenDashboardAsync(page);
            await s.SelectModuleAsync(T.App.ModuleKey("Ordering"), wait: false);
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, 0), "Ordering holds only the REST contract");
            Step("TECH-B05 module Ordering", kpi);
            await s.SelectModuleAsync(T.App.ModuleKey("Shipping"), wait: false);
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((0, T.GraphQl.Count), "Shipping holds only the GraphQL schema");
            Step("TECH-B06 module Shipping", kpi);
            await s.SelectModuleAsync(null, wait: false);
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, T.GraphQl.Count));
            Step("TECH-B07 scope cleared", kpi);

            // TECH-B08 reload: the same figures after a full browser reload.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, T.GraphQl.Count));
            Step("TECH-B08 reload", kpi);

            // TECH-B09 back/forward: dashboard → drill-down → back (dashboard, same figures) → forward (the same drill-down identities).
            await TechnicalDashboardDetails.OpenAsync(page);
            await page.Locator("[data-testid=ttd-kpi][data-key=api] [data-testid=ttd-open]").ClickAsync();
            await page.WaitForURLAsync(u => u.Contains("work=api", StringComparison.Ordinal), new() { Timeout = 60000 });
            await page.EvaluateAsync("() => history.go(-1)");
            await page.WaitForURLAsync(u => u.EndsWith("/technical-testing", StringComparison.Ordinal), new() { Timeout = 60000 });
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, T.GraphQl.Count));
            await page.EvaluateAsync("() => history.go(1)");
            await page.WaitForURLAsync(u => u.Contains("work=api", StringComparison.Ordinal), new() { Timeout = 60000 });
            (await ItemsAsync(page)).Should().BeEquivalentTo(restIds);
            Step("TECH-B09 back/forward", new { url = page.Url });

            // TECH-B10 Teknisk choice on a specification scenario (Finn og forstå's supported API): it joins the technical population.
            var spec = $"{T.Name}/{T.App.Specs[0].Path}";
            var scenario = population.Candidates.Concat((await LastAsync(page, key)).Candidates).First(c => c.Title.Contains("ERI-ORD1-US1-S1", StringComparison.Ordinal));
            await DecideAsync(page, key, scenario.Story?.SpecificationPath ?? spec, scenario.CandidateId, ScenarioTestKind.Technical);
            var chosen = await TechnicalAsync(page, key);
            chosen.Candidates.Select(c => c.SourceIdentity).Should().Contain(scenario.SourceIdentity);
            chosen.Population!.IncludedByChoice.Should().Be(1);
            Step("TECH-B10 Teknisk choice", new { scenario.CandidateId, scenario.SourceIdentity, chosen.Population });

            // TECH-B11 application switching: Fornax has no contracts — no REST/GraphQL figure; back to Eridanus restores them.
            await s.UseAsync(T.Other.Name);
            await OpenDashboardAsync(page, allowNoDiscovery: true);
            var otherKpi = await KpisAsync(page, allowNone: true);
            (otherKpi.GetValueOrDefault("api"), otherKpi.GetValueOrDefault("graphql")).Should().Be((0, 0), "Fornax declares no contract");
            await s.UseAsync(T.Name);
            await OpenDashboardAsync(page);
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, T.GraphQl.Count));
            Step("TECH-B11 application switch", new { otherKpi, kpi });

            // TECH-B12 import continuity: a newer import of the same application carries the Teknisk choice by source identity (no stored copy).
            await s.ImportArchiveAsync(T.Name, T.Archive(T.AppV2), asNewVersion: true, withSource: true);
            var key2 = await DiscoverAsync(page, previous: key);
            key2.Should().NotBe(key, "a newer import is a new project key");
            // DEF-V4-02: exactly the V2 import is shown (oracle: ProjectImportService.ImportIdFor of the archive bytes this test built).
            key2.Should().Be("import:import-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(T.Archive(T.AppV2))).ToLowerInvariant()[..16]);
            var carried = await TechnicalAsync(page, key2);
            carried.Candidates.Select(c => c.SourceIdentity).Should().Contain(scenario.SourceIdentity, "the choice continues into the newer import");
            carried.Population!.IncludedByChoice.Should().Be(1);
            var v2Scenario = (await LastAsync(page, key2)).Candidates.Single(c => c.SourceIdentity == scenario.SourceIdentity);
            v2Scenario.ExpectedBehaviour.Should().Contain("e-mail", "fixture premise: the expected result changed in v2");
            v2Scenario.CandidateId.Should().NotBe(scenario.CandidateId, "fixture premise: candidate ids are import-specific");
            var grouping = await TestOverviewCaseSeeding.GetAsync<StoryGroupingDocument>(host, page,
                $"api/test-plan-suggestions/story-grouping?projectKey={Uri.EscapeDataString(key2)}&specificationPath={Uri.EscapeDataString(v2Scenario.Story?.SpecificationPath ?? spec)}");
            StoryGroupingEngine.TestKindDecision(grouping!, v2Scenario.CandidateId).Should().Match<ScenarioTestKindDecision>(d => d.Kind == ScenarioTestKind.Technical && d.InheritedFrom == key);
            Identities(carried.Candidates.Where(c => c.CapabilityId == "api-contract").ToList(), T.Rest).Should().BeEquivalentTo(restIds, "contract identities are stable across imports");
            await OpenDashboardAsync(page);
            kpi = await KpisAsync(page);
            (kpi["api"], kpi["graphql"]).Should().Be((T.Rest.Count, T.GraphQl.Count));
            Step("TECH-B12 continuity", new { key2, carried.Population, kpi });

            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "tech-journeys.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            host.Violations.Should().BeEmpty("the browser may reach only the isolated host");
            s.FailedRequests.Should().BeEmpty("no request may fail with a server error");
            failed = false;
        }
        finally
        {
            if (failed)
            {
                Directory.CreateDirectory(host.EvidenceDirectory);
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "tech-journeys-partial.json"), JsonSerializer.Serialize(_evidence, new JsonSerializerOptions { WriteIndented = true }));
            }
            await host.FinishContextAsync(context, "tech-journeys", failed);
        }
    }

    private void Step(string name, object observed) => _evidence.Add(new { step = name, observed });

    /// <summary>Operations of the oracle that do not match exactly one candidate, and candidates that match no operation.</summary>
    private static List<string> Match(IReadOnlyList<DiscoveredScenario> candidates, IEnumerable<T.Operation> operations)
    {
        var problems = new List<string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in operations)
        {
            var hits = candidates.Where(c => Is(c, op)).ToList();
            if (hits.Count != 1) problems.Add($"{op.Names[0]}: {hits.Count} candidates");
            used.UnionWith(hits.Select(h => h.CandidateId));
        }
        problems.AddRange(candidates.Where(c => !used.Contains(c.CandidateId)).Select(c => $"unexpected candidate «{c.Title}»"));
        return problems;
    }

    private static bool Is(DiscoveredScenario c, T.Operation op) =>
        c.Evidence.Any(e => e.Reference.Contains(op.File, StringComparison.Ordinal))
        && op.Names.Any(n => Regex.IsMatch(c.Title, $@"(^|[^\w/{{}}]){Regex.Escape(n)}($|[^\w/{{}}])"));

    private static HashSet<string> Identities(IReadOnlyList<DiscoveredScenario> candidates, IEnumerable<T.Operation> operations) =>
        [.. operations.Select(op => candidates.Single(c => Is(c, op)).SourceIdentity!)];

    private async Task<string> DiscoverAsync(IPage page, string? previous = null)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var key = await DiscoverOnceAsync(page);
            if (key != previous) return key;
            await page.WaitForTimeoutAsync(3000); // the workspace switch to the new import is still being saved
        }
        throw new InvalidOperationException($"The workspace still shows {previous} after the import.");
    }

    private async Task<string> DiscoverOnceAsync(IPage page)
    {
        var request = await page.RunAndWaitForRequestAsync(
            () => page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
            r => r.Url.Contains("projectKey=", StringComparison.Ordinal) && r.Url.Contains("/api/", StringComparison.Ordinal), new() { Timeout = 180000 });
        var key = Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 300000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        // 2026-12-06 (d970608a): Finn og forstå discovers nothing until a module is chosen; this journey discovers the whole project.
        if (await ModuleFirstSteps.ChooseAllModulesIfAskedAsync(page))
            await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
        for (var attempt = 0; attempt < 60; attempt++)
        {
            if (await LastAsync(page, key) is { Candidates.Count: > 0 }) return key;
            await page.WaitForTimeoutAsync(2000);
        }
        throw new InvalidOperationException($"No discovery was stored for {key}.");
    }

    private Task<ScenarioDiscoveryResult> LastAsync(IPage page, string key) =>
        TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}")!;

    private async Task<ScenarioDiscoveryResult> TechnicalAsync(IPage page, string key) =>
        (await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=technical"))!;

    private async Task DecideAsync(IPage page, string key, string specPath, string scenarioId, ScenarioTestKind kind)
    {
        var q = $"projectKey={Uri.EscapeDataString(key)}&specificationPath={Uri.EscapeDataString(specPath)}";
        var doc = await TestOverviewCaseSeeding.GetAsync<StoryGroupingDocument>(host, page, $"api/test-plan-suggestions/story-grouping?{q}");
        await TestOverviewCaseSeeding.SendAsync<StoryGroupingDocument>(host, page, "POST", $"api/test-plan-suggestions/story-grouping?{q}", new StoryGroupingChangeRequest
        {
            ExpectedRevision = doc!.Revision,
            Operations = [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = scenarioId, TestKind = kind, DisplayId = scenarioId }],
        });
    }

    private async Task OpenDashboardAsync(IPage page, bool allowNoDiscovery = false)
    {
        await page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await TechnicalDashboardDetails.WaitAsync(page, 180000);
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
        (await page.GetByTestId("ttd-error").CountAsync()).Should().Be(0);
        if (!allowNoDiscovery) (await page.GetByTestId("ttd-no-discovery").CountAsync()).Should().Be(0);
    }

    private static async Task<Dictionary<string, int>> KpisAsync(IPage page, bool allowNone = false)
    {
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
        if (!allowNone) await TechnicalDashboardDetails.KpisVisibleAsync(page);
        var shown = new Dictionary<string, int>();
        foreach (var k in await page.GetByTestId("ttd-kpi").AllAsync())
            shown[(await k.GetAttributeAsync("data-key"))!] = int.Parse((await k.GetAttributeAsync("data-value"))!);
        return shown;
    }

    private static async Task<HashSet<string>> ItemsAsync(IPage page)
    {
        await page.GetByTestId("twl-item").First.WaitForAsync(new() { Timeout = 180000 });
        while (await page.GetByTestId("twl-more").CountAsync() > 0) await page.GetByTestId("twl-more").ClickAsync();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in await page.GetByTestId("twl-item").AllAsync()) ids.Add((await item.GetAttributeAsync("data-identity"))!);
        return ids;
    }

    [GeneratedRegex(@"projectKey=([^&]+)")]
    private static partial Regex KeyRe();
}
