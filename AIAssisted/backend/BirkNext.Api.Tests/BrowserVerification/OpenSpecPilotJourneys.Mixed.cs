using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Tests.ProjectImport;
using BirkNext.TestPlanning;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Mixed-format regression (2026-12-01): one application «MyProject» with two Spec Kit modules (A, B) and two OpenSpec modules (C, D, both with a
/// capability «auth»). Import → per-module detection → discovery over all four modules → Testoversikt application scope and module filter
/// (400 → 100 → 400 rule: the module figures add up to the application figure, and clearing the filter returns to it) → Finn og forstå population
/// → one shared plan with a Spec Kit and an OpenSpec case → execution of both → V2 adds OpenSpec module E → identities, plan and history hold.
/// Evidence: <c>openspec-pilot-mixed.json</c>.
/// </summary>
public sealed partial class OpenSpecPilotJourneys
{
    private static byte[] MixedArchive(bool withE)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in ProjectImportSpecificationRoutingTests.MixedModules("MyProject", withE))
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        return buffer.ToArray();
    }

    private static string ModuleLetter(DiscoveredScenario s) => PlanStructure.ModuleOf(s) is { } m && Regex.Match(m, @"(?:^|/)([A-E])$") is { Success: true } x ? x.Groups[1].Value : "?";

    private async Task<ScenarioDiscoveryResult> DiscoveryAsync(IPage page, string key, Func<ScenarioDiscoveryResult, bool> ready)
    {
        await OpenDiscoverAsync(page);
        return (await PollAsync(() => TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}"),
            d => d is not null && ready(d), 120000))!;
    }

    [IsolatedBrowserExecutionFact]
    public async Task MIXED_FORMAT_two_Spec_Kit_and_two_OpenSpec_modules_import_discover_filter_plan_execute_and_V2()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        const string Name = "MyProject";
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportEnvironmentAnchorAsync();

            // ── Import: detected per module; one import, nothing dropped ─────────────────────────────────────────────────────────────────
            (string? Kind, string? Proposed, string Detected, int Required) card = default;
            string? importText = null;
            await s.ImportArchiveAsync(Name, MixedArchive(false), withSource: true,
                beforeImport: async () =>
                {
                    var f = page.GetByTestId("pi-format");
                    await page.GetByTestId("pi-format-detected").WaitForAsync(new() { Timeout = 60000 });
                    card = (await f.GetAttributeAsync("data-kind"), await f.GetAttributeAsync("data-proposed"), await page.GetByTestId("pi-format-detected").InnerTextAsync(),
                        await page.GetByTestId("pi-format-required").CountAsync());
                },
                onResult: async r => importText = await page.Locator("[data-testid=pi-openspec-read], [data-testid=pi-openspec-problem]").First.InnerTextAsync(new() { Timeout = 30000 }));
            Record("MX-01", "Import detects both formats and reads each module in its own (no choice, nothing dropped)", "Both / Mixed; Spec Kit A, B; OpenSpec C, D; no wait",
                $"{card.Kind} / {card.Proposed}; «{card.Detected}»; wait {card.Required}",
                card is { Kind: "Both", Proposed: "Mixed", Required: 0 } && card.Detected.Contains("A, B", StringComparison.Ordinal) && card.Detected.Contains("C, D", StringComparison.Ordinal));
            Record("MX-02", "The import result says the OpenSpec part was read", "an OpenSpec outcome", importText ?? "(none)", importText is not null && importText.Contains("lest", StringComparison.Ordinal));
            var key = await ProjectKeyAsync(page);

            // ── Discovery over all four modules ─────────────────────────────────────────────────────────────────────────────────────────
            var d1 = await DiscoveryAsync(page, key, d => d.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification).Select(ModuleLetter).Distinct().Count() >= 4);
            var spec = d1.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification).ToList();
            var perModule = spec.GroupBy(ModuleLetter).ToDictionary(g => g.Key, g => g.Count());
            Record("MX-03", "Scenarios of all four modules are discovered", "A, B, C, D",
                string.Join(", ", perModule.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}")), new[] { "A", "B", "C", "D" }.All(perModule.ContainsKey));
            Record("MX-04", "No two scenarios share an identity (C and D both have «auth»)", "0 duplicates",
                $"{spec.GroupBy(c => c.SourceIdentity).Count(g => g.Count() > 1)}", spec.GroupBy(c => c.SourceIdentity).All(g => g.Count() == 1));
            var authC = spec.Where(c => ModuleLetter(c) == "C").SelectMany(c => c.RequirementIds).Distinct().ToList();
            var authD = spec.Where(c => ModuleLetter(c) == "D").SelectMany(c => c.RequirementIds).Distinct().ToList();
            Record("MX-05", "The same OpenSpec capability in C and D keeps two identities (Problem B)", "os:…c.openspec~auth/… ≠ os:…d.openspec~auth/…",
                $"{string.Join(" ", authC.Take(2))} | {string.Join(" ", authD.Take(2))}", authC.Count > 0 && authD.Count > 0 && !authC.Intersect(authD).Any());

            // ── Testoversikt: application scope, module filter, back to the application (Problem C) ────────────────────────────────────
            await s.OpenOverviewAsync();
            var all = await s.KpiAsync("metric.scenarios");
            var modules = (await s.OptionsAsync("ssp-module")).Where(o => o.Value.Length > 0 && !o.Text.StartsWith("Alle", StringComparison.Ordinal)).ToList();
            var letters = modules.Select(o => Regex.Match(o.Text, @"\b([A-E])\b").Groups[1].Value).Where(x => x.Length > 0).ToList();
            Record("MX-06", "The module filter offers A, B, C and D", "A, B, C, D", string.Join(" | ", modules.Select(o => o.Text)),
                new[] { "A", "B", "C", "D" }.All(letters.Contains));
            var sum = 0;
            var figures = new List<string>();
            foreach (var m in modules)
            {
                await s.SelectModuleAsync(m.Value);
                await s.WaitForFiguresAsync();
                var n = await s.KpiAsync("metric.scenarios") ?? 0;
                sum += n; figures.Add($"{m.Text.Split('—')[0].Trim()}={n}");
            }
            await s.SelectModuleAsync(null);
            await s.WaitForFiguresAsync();
            var back = await s.KpiAsync("metric.scenarios");
            Record("MX-07", "Module figures add up to the application figure (no module counted twice or lost)", $"sum = {all}", $"{string.Join(", ", figures)} → {sum}", all is { } a && sum == a);
            Record("MX-08", "Clearing the module filter returns to the application figure", $"{all}", $"{back}", back == all);
            await OpenDiscoverAsync(page);
            var visible = await page.GetByTestId("mtd-visible").InnerTextAsync();
            var population = Regex.Match(visible, @"av\s+([\d\s ]+)\s+forslag") is { Success: true } pm ? int.Parse(Regex.Replace(pm.Groups[1].Value, @"\s", "")) : -1;
            Record("MX-09", "Finn og forstå «Alle scenarioer» (application scope) equals Testoversikt", $"{all}", $"{population}", all is { } a2 && population == a2);

            // ── One shared plan with a Spec Kit (A) and an OpenSpec (C) case; both executed ─────────────────────────────────────────────
            var pickA = spec.First(c => ModuleLetter(c) == "A" && !c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal));
            var pickC = spec.First(c => ModuleLetter(c) == "C" && !c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal));
            var draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", "api/test-plan-suggestions/project-drafts", new CreateProjectTestPlanRequest
            {
                ProjectKey = key, DiscoveryId = d1.DiscoveryId, CandidateIds = [pickA.CandidateId, pickC.CandidateId], PlanName = "MyProject – blandet plan", CreationRequestId = "mixed-plan",
            });
            foreach (var c in new[] { pickA, pickC })
                draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", $"api/test-plan-suggestions/drafts/{draft.Id}/review",
                    new ReviewTestCaseRequest(draft.Revision, c.CandidateId, TestCaseReviewState.Accepted, "Mixed"));
            var caseA = draft.Cases.Single(x => x.Source.ScenarioId == pickA.CandidateId).Source.ScenarioId;
            var caseC = draft.Cases.Single(x => x.Source.ScenarioId == pickC.CandidateId).Source.ScenarioId;
            Record("MX-10", "One plan holds a Spec Kit case (A) and an OpenSpec case (C)", "2 cases, both formats",
                $"{draft.Cases.Count} cases: {string.Join(", ", draft.Cases.Select(x => x.Source.ScenarioId[..Math.Min(40, x.Source.ScenarioId.Length)]))}", draft.Cases.Count == 2);
            var bound = await s.BindEnvironmentAsync(Name);
            Record("MX-11", "Bind the environment to MyProject", "bound", bound ? "bound" : "not bound", bound);
            var runs = new List<Guid>();
            if (bound)
            {
                foreach (var (label, id) in new[] { ("A (Spec Kit)", caseA), ("C (OpenSpec)", caseC) })
                {
                    var run = await ExecuteAsync(page, draft.Id, id);
                    var r = await RunAsync(page, key, run);
                    runs.Add(run);
                    Record($"MX-12-{label[0]}", $"Execute the {label} case", "Completed/Passed", $"{r.State}/{r.Outcome}", r.State == ManualRunState.Completed && r.Outcome == ManualRunOutcome.Passed);
                }
            }
            else NotVerified("MX-12", "Execute both cases", "the environment could not be bound");
            var prints = new Dictionary<Guid, string>();
            foreach (var run in runs) prints[run] = Fingerprint(await RunAsync(page, key, run));
            var identitiesV1 = spec.Where(c => c.SourceIdentity.Length > 0).Select(c => (ModuleLetter(c), c.SourceIdentity)).ToHashSet();

            // ── V2: OpenSpec module E added ─────────────────────────────────────────────────────────────────────────────────────────────
            (string? Kind, string? Proposed, int Required) card2 = default;
            await s.ImportArchiveAsync(Name, MixedArchive(true), asNewVersion: true, withSource: true,
                beforeImport: async () =>
                {
                    var f = page.GetByTestId("pi-format");
                    await page.GetByTestId("pi-format-detected").WaitForAsync(new() { Timeout = 60000 });
                    card2 = (await f.GetAttributeAsync("data-kind"), await f.GetAttributeAsync("data-proposed"), await page.GetByTestId("pi-format-required").CountAsync());
                });
            Record("MX-13", "V2 (a new OpenSpec module) is read per module again without a choice", "Both / Mixed, no wait", $"{card2.Kind} / {card2.Proposed}, wait {card2.Required}",
                card2 is { Kind: "Both", Proposed: "Mixed", Required: 0 });
            var key2 = await ProjectKeyAsync(page);
            var d2 = await DiscoveryAsync(page, key2, d => d.Candidates.Any(c => ModuleLetter(c) == "E"));
            var identitiesV2 = d2.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification && c.SourceIdentity.Length > 0).Select(c => (ModuleLetter(c), c.SourceIdentity)).ToHashSet();
            var lost = identitiesV1.Except(identitiesV2).ToList();
            Record("MX-14", "Adding module E reassigns no identity of A, B, C or D", "0 changed", $"{lost.Count} changed {string.Join(", ", lost.Take(3))}", lost.Count == 0);
            Record("MX-15", "Module E is discovered", "E present", identitiesV2.Any(x => x.Item1 == "E") ? "E present" : "E missing", identitiesV2.Any(x => x.Item1 == "E"));
            var workspace = await TestOverviewCaseSeeding.GetAsync<JsonElement>(host, page, $"api/test-plan-suggestions/project?projectKey={Uri.EscapeDataString(key2)}");
            var status = workspace.TryGetProperty("planStatus", out var ps) && ps.ValueKind == JsonValueKind.Object && ps.TryGetProperty(draft.Id.ToString(), out var st) ? st : (JsonElement?)null;
            int N(string p) => status is { } x && x.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : -1;
            Record("MX-16", "The shared plan sees V2: nothing removed, nothing changed in its cases", "removed 0, changed 0",
                status is null ? "(no status)" : $"{status.Value.GetProperty("state").GetString()}: changed {N("changed")}, removed {N("removed")}, new {N("newScenarios")}", N("removed") == 0 && N("changed") == 0);
            var changedRuns = 0;
            foreach (var (run, print) in prints) if (Fingerprint(await RunAsync(page, key, run)) != print) changedRuns++;
            Record("MX-17", "Both executed runs are kept exactly as recorded", "0 changed", $"{changedRuns} changed of {prints.Count}", changedRuns == 0 && prints.Count == runs.Count);
            var settings = await SettingsFormatAsync(page, Name);
            Record("MX-18", "System Settings shows the per-module format", "Active format: Spec Kit + OpenSpec", settings, settings.Contains("Spec Kit + OpenSpec", StringComparison.Ordinal));

            await FinishAsync(s, "openspec-pilot-mixed");
            failed = false;
        }
        finally
        {
            await WriteAsync("openspec-pilot-mixed");
            await host.FinishContextAsync(context, "openspec-pilot-mixed", failed);
        }
    }
}
