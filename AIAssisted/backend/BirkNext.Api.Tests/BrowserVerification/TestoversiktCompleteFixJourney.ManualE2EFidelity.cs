using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Tests.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Manual E2E fidelity follow-up (2026-12-02), real M2LB in the isolated host. Expected identities come from the INDEPENDENT oracle
/// (<see cref="E2EPlanFidelityAuditTests.Oracle"/>: the raw guide JSON and the archive's test specification text), mapped to source identities
/// through the server's complete technical population. Journeys: Lag E2E-testplan counts per method → Manuell, Teknisk and Begge plans created and
/// their stored identities → a saved method choice → reload, the saved-plan tree (collapsed, keyboard, 390 px) → the first plan unchanged.
/// Evidence: manual-e2e-fidelity.json and mef-*.png.
/// </summary>
public sealed partial class TestoversiktCompleteFixJourney
{
    private async Task<(Guid Id, HashSet<string> Identities)> CreateE2EPlanAsync(TestOverviewBrowserSession s, string key, string method)
    {
        await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/plans?create=e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await s.Page.GetByTestId("mt-e2e-panel").WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(s.Page.Locator("[data-testid=mt-e2e-count][data-included]")).ToHaveCountAsync(3, new() { Timeout = 180000 });
        if (method != "Manual") await s.Page.Locator($"[data-testid=mt-e2e-method][data-method={method}] input").CheckAsync();
        await Assertions.Expect(s.Page.GetByTestId("mt-e2e-panel")).ToHaveAttributeAsync("data-method", method);
        await Assertions.Expect(s.Page.GetByTestId("mt-e2e-create")).ToBeEnabledAsync(new() { Timeout = 180000 });
        var before = await TestOverviewCaseSeeding.GetAsync<ManualTestingOverview>(host, s.Page, $"api/test-plan-suggestions/project/overview?projectKey={Uri.EscapeDataString(key)}");
        await s.Page.GetByTestId("mt-e2e-create").ClickAsync();
        await s.Page.GetByTestId("mt-e2e-result").WaitForAsync(new() { Timeout = 300000 });
        var after = await TestOverviewCaseSeeding.GetAsync<ManualTestingOverview>(host, s.Page, $"api/test-plan-suggestions/project/overview?projectKey={Uri.EscapeDataString(key)}");
        var plan = after!.Plans.Single(p => before!.Plans.All(o => o.Id != p.Id));
        var draft = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, s.Page, $"api/test-plan-suggestions/drafts/{plan.Id}");
        var identities = draft!.Cases.Select(c => c.Generated.SourceIdentity).Concat((draft.PlannedScenarios ?? []).Select(p => p.SourceIdentity))
            .OfType<string>().Where(i => i.Length > 0).ToHashSet(StringComparer.Ordinal);
        return (plan.Id, identities);
    }

    private async Task<Dictionary<string, int>> E2ECountsAsync(TestOverviewBrowserSession s)
    {
        await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/plans?create=e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await s.Page.GetByTestId("mt-e2e-panel").WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(s.Page.Locator("[data-testid=mt-e2e-count][data-included]")).ToHaveCountAsync(3, new() { Timeout = 180000 });
        var shown = new Dictionary<string, int>();
        foreach (var c in await s.Page.GetByTestId("mt-e2e-count").AllAsync())
            shown[(await c.GetAttributeAsync("data-method"))!] = int.Parse((await c.GetAttributeAsync("data-included"))!);
        return shown;
    }

    [M2lbBrowserFact]
    public async Task MEF_manual_technical_and_both_E2E_plans_equal_the_independent_oracle_and_existing_plans_are_preserved()
    {
        var archive = Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!;
        var bytes = await File.ReadAllBytesAsync(archive);
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?> { ["archiveSha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        try
        {
            var (guideKeys, _, documentedKeys) = E2EPlanFidelityAuditTests.Oracle(archive);
            var pack = Services.TestPlanning.E2EOwnershipMeasurementTests.Pack();
            var packKeys = pack.Journeys.SelectMany(j => j.Scenarios.Select(x => $"journey:{pack.PackId}:{j.JourneyId}:{x.ScenarioId}")).ToHashSet(StringComparer.Ordinal);
            var allKeys = guideKeys.Concat(documentedKeys).Concat(packKeys).ToHashSet(StringComparer.Ordinal);
            evidence["oracle"] = new { guide = guideKeys.Count, documented = documentedKeys.Count, pack = packKeys.Count };

            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            await s.ImportArchiveAsync("M2LB-mef", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await s.Page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"mef-{name}.png"), FullPage = true });
            var request = await s.Page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(s.Page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();

            // The oracle's keys → source identities, through the server's COMPLETE technical population (every E2E item is technical work).
            var technical = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=technical");
            var byKey = (technical?.Candidates ?? []).GroupBy(c => c.CanonicalKey).ToDictionary(g => g.Key, g => g.First().SourceIdentity, StringComparer.Ordinal);
            var unmapped = allKeys.Where(k => !byKey.ContainsKey(k)).ToList();
            Check(unmapped.Count == 0, $"Oracle keys not in the server's technical population: {string.Join(", ", unmapped.Take(10))}");
            var guideIds = guideKeys.Where(byKey.ContainsKey).Select(k => byKey[k]).ToHashSet(StringComparer.Ordinal);
            var allIds = allKeys.Where(byKey.ContainsKey).Select(k => byKey[k]).ToHashSet(StringComparer.Ordinal);
            // The frontend specifications stay functional UI scenarios (manual), never E2E — the screens calling services do not make them E2E.
            var manualFocus = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=manual-e2e");
            var frontendE2E = (manualFocus?.Candidates ?? []).Where(c => c.Evidence.Any(e => e.Reference.StartsWith("Frontend/", StringComparison.Ordinal))).Select(c => c.Title).ToList();
            Check(frontendE2E.Count == 0, $"Frontend scenarios in the manual E2E population: {string.Join(", ", frontendE2E.Take(5))}");

            // 1. Counts per method = the oracle.
            var shown = await E2ECountsAsync(s);
            evidence["1-counts"] = shown;
            await Shot("1-counts");
            Check(shown.GetValueOrDefault("Manual") == guideKeys.Count, $"Manuell E2E shows {shown.GetValueOrDefault("Manual")}; oracle {guideKeys.Count}.");
            Check(shown.GetValueOrDefault("Technical") == allKeys.Count, $"Teknisk E2E shows {shown.GetValueOrDefault("Technical")}; oracle {allKeys.Count}.");
            Check(shown.GetValueOrDefault("Both") == allKeys.Count, $"Begge shows {shown.GetValueOrDefault("Both")}; oracle {allKeys.Count}.");

            // 2. The three plans hold exactly the oracle's identities.
            var manual = await CreateE2EPlanAsync(s, key, "Manual");
            Check(manual.Identities.SetEquals(guideIds), $"Manuell plan: {manual.Identities.Count} identities, oracle {guideIds.Count}; extra {string.Join(",", manual.Identities.Except(guideIds).Take(5))}");
            var firstPlan = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, s.Page, $"api/test-plan-suggestions/drafts/{manual.Id}");
            var technicalPlan = await CreateE2EPlanAsync(s, key, "Technical");
            Check(technicalPlan.Identities.SetEquals(allIds), $"Teknisk plan: {technicalPlan.Identities.Count} identities, oracle {allIds.Count}.");
            var bothPlan = await CreateE2EPlanAsync(s, key, "Both");
            Check(bothPlan.Identities.SetEquals(allIds), $"Begge plan: {bothPlan.Identities.Count} identities, oracle {allIds.Count}.");
            evidence["2-plans"] = new { manual = manual.Identities.Count, technical = technicalPlan.Identities.Count, both = bothPlan.Identities.Count };

            // 3. A saved method choice decides. No page offers the choice for a story-less item (a pack, guide or TEST-E item — reported); it is
            //    stored through the same story-grouping API the page uses, on a specification of the project, by the scenario's stable identity.
            var packItem = technical!.Candidates.First(c => c.CanonicalKey == $"journey:{pack.PackId}:{pack.Journeys.First(j => j.Scenarios.Count > 1).JourneyId}:{pack.Journeys.First(j => j.Scenarios.Count > 1).Scenarios[0].ScenarioId}");
            const string spec = "SkoleService/specs/001-skoleservice/spec.md";
            async Task Decide(ScenarioTestKind? kind)
            {
                var q = $"projectKey={Uri.EscapeDataString(key)}&specificationPath={Uri.EscapeDataString(spec)}";
                var doc = await TestOverviewCaseSeeding.GetAsync<StoryGroupingDocument>(host, s.Page, $"api/test-plan-suggestions/story-grouping?{q}");
                await TestOverviewCaseSeeding.SendAsync<StoryGroupingDocument>(host, s.Page, "POST", $"api/test-plan-suggestions/story-grouping?{q}", new StoryGroupingChangeRequest
                {
                    ExpectedRevision = doc!.Revision,
                    Operations = [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = packItem.CandidateId, SourceIdentity = packItem.SourceIdentity, TestKind = kind, DisplayId = packItem.Title }],
                });
            }
            await Decide(ScenarioTestKind.Manual);
            var decided = await E2ECountsAsync(s);
            evidence["3-decided-manual"] = decided;
            Check(decided.GetValueOrDefault("Manual") == guideKeys.Count + 1, $"After «Manuell» for {packItem.Title}: Manuell E2E {decided.GetValueOrDefault("Manual")}, expected {guideKeys.Count + 1}.");
            Check(decided.GetValueOrDefault("Technical") == allKeys.Count - 1, $"After «Manuell»: Teknisk E2E {decided.GetValueOrDefault("Technical")}, expected {allKeys.Count - 1}.");
            await Decide(null);
            var reset = await E2ECountsAsync(s);
            evidence["3-reset"] = reset;
            Check(reset.GetValueOrDefault("Manual") == guideKeys.Count && reset.GetValueOrDefault("Technical") == allKeys.Count, $"Back to the proposal: {JsonSerializer.Serialize(reset)}.");

            // 4. Reload: the plans are listed; the Manuell plan's cases are «Begge», not «technical»; the tree opens collapsed and a group opens with the keyboard.
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await s.Page.GetByTestId("mt-plans").WaitForAsync(new() { Timeout = 180000 });
            foreach (var id in new[] { manual.Id, technicalPlan.Id, bothPlan.Id })
                Check(await s.Page.Locator($"[data-testid=mt-plan][data-plan='{id}']").CountAsync() == 1, $"Plan {id} is not listed after a reload.");
            var line = s.Page.Locator($"[data-testid=mt-plan][data-plan='{manual.Id}'] [data-testid=mt-plan-technical]");
            if (await line.CountAsync() > 0)
            {
                await Assertions.Expect(line).ToHaveAttributeAsync("data-technical", "0", new() { Timeout = 60000 });
                evidence["4-manual-plan-line"] = await line.InnerTextAsync();
            }
            var planRow = s.Page.Locator($"[data-testid=mt-plan][data-plan='{technicalPlan.Id}']");
            await planRow.GetByTestId("mt-plan-more-toggle").ClickAsync(); // «Flere handlinger» (2026-12-02)
            await planRow.GetByTestId("mt-plan-structure-toggle").ClickAsync();
            await planRow.GetByTestId("mt-plan-structure").WaitForAsync(new() { Timeout = 120000 });
            Check(await planRow.GetByTestId("mt-plan-structure-item").CountAsync() == 0, "The plan tree does not open collapsed.");
            var toggle = planRow.GetByTestId("mt-plan-structure-group-toggle").First;
            await toggle.FocusAsync();
            await s.Page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true", new() { Timeout = 30000 });
            Check(await planRow.GetByTestId("mt-plan-structure-item").CountAsync() > 0, "Enter on a group did not show its scenarios.");
            await s.Page.Keyboard.PressAsync("Space");
            await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false", new() { Timeout = 30000 });
            evidence["4-tree"] = new { groups = await planRow.GetByTestId("mt-plan-structure-group").CountAsync(), summary = await planRow.GetByTestId("mt-plan-structure-summary").InnerTextAsync() };
            await Shot("4-tree-collapsed");
            await s.Page.SetViewportSizeAsync(390, 900);
            await s.Page.WaitForTimeoutAsync(1000);
            var overflow = await s.Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            evidence["4-narrow-overflow-px"] = overflow;
            Check(overflow <= 1, $"Testplaner with an open tree at 390 px scrolls horizontally by {overflow} px.");
            await Shot("4-tree-narrow");
            await s.Page.SetViewportSizeAsync(1440, 900);

            // 5. The first plan is unchanged by everything after it (revision, cases, planned scenarios).
            var firstAgain = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, s.Page, $"api/test-plan-suggestions/drafts/{manual.Id}");
            Check(firstAgain!.Revision == firstPlan!.Revision, $"The Manuell plan's revision changed: {firstPlan.Revision} → {firstAgain.Revision}.");
            Check(firstAgain.Cases.Select(c => c.Source.Key).SequenceEqual(firstPlan.Cases.Select(c => c.Source.Key)), "The Manuell plan's cases changed.");
            Check((firstAgain.PlannedScenarios ?? []).Select(p => p.ScenarioId).SequenceEqual((firstPlan.PlannedScenarios ?? []).Select(p => p.ScenarioId)), "The Manuell plan's planned scenarios changed.");
            evidence["5-first-plan"] = new { firstPlan.Revision, cases = firstPlan.Cases.Count };

            evidence["problems"] = problems;
            failed = problems.Count > 0;
            problems.Should().BeEmpty();
        }
        finally
        {
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "manual-e2e-fidelity.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "manual-e2e-fidelity", failed);
        }
    }
}
