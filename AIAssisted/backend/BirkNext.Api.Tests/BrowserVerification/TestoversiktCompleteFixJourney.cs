using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Testoversikt complete fix (2026-12-02), on the real M2LB archive in the isolated host: import → Testoversikt directly (no specification chosen) →
/// SkoleService → every primary figure against an oracle read from the ARCHIVE TEXT (SkoleService/specs/001-skoleservice/spec.md parsed here with
/// its own rules: user story headings with «(Priority: Pn)», numbered «Given» items as acceptance scenarios, «- **FR-nnn**» list items as
/// requirements, a requirement without a scenario when no acceptance scenario's text names it) → the «docs» row traced to its document → the
/// «Testgrunnlag» units and priority bars open exactly their records → the E2E plan preview for Manuell / Teknisk / Begge equals the server's
/// counts, and the created Manuell plan holds exactly the manual E2E identities of the stored discovery → Testoversikt shows the new cases →
/// Finn og forstå «Alle scenarioer» → back → narrow layout. Evidence: testoversikt-complete.json and tcf-*.png.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class TestoversiktCompleteFixJourney(IsolatedBrowserHost host)
{
    private static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>The independent oracle of one Spec Kit spec.md: acceptance scenarios per priority and the requirements no scenario names.</summary>
    public sealed record SpecOracle(Dictionary<string, int> AcceptanceByPriority, int Acceptance, List<string> Requirements, List<string> RequirementsWithoutScenario);

    public static SpecOracle ParseSpec(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var byPriority = new Dictionary<string, int>(StringComparer.Ordinal);
        var scenarioTexts = new List<string>();
        string? priority = null; var inStories = false; System.Text.StringBuilder? current = null;
        void Close() { if (current is not null) scenarioTexts.Add(current.ToString()); current = null; }
        foreach (var line in lines)
        {
            if (Regex.Match(line, @"^###\s+User Story\s+\d+.*\(Priority:\s*(P\d+)\)", RegexOptions.IgnoreCase) is { Success: true } story)
            { Close(); priority = story.Groups[1].Value.ToUpperInvariant(); inStories = true; continue; }
            if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal)) { Close(); inStories = false; continue; }
            if (!inStories) continue;
            if (Regex.IsMatch(line, @"^\d+\.\s+\*\*Given\*\*"))
            {
                Close(); current = new(line);
                var key = priority ?? "Ikke prioritert";
                byPriority[key] = byPriority.GetValueOrDefault(key) + 1;
            }
            else if (current is not null && line.Length > 0 && char.IsWhiteSpace(line[0])) current.Append(' ').Append(line.Trim());
            else Close();
        }
        Close();
        var requirements = lines.Select(l => Regex.Match(l, @"^\s*[-*]\s+\*\*(FR-\d+[a-z]?)\*\*")).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToList();
        var named = scenarioTexts.SelectMany(t => Regex.Matches(t, @"(?<![\w-])FR-\d+[a-z]?").Select(m => m.Value)).ToHashSet(StringComparer.Ordinal);
        return new(byPriority, byPriority.Values.Sum(), requirements, [.. requirements.Where(r => !named.Contains(r))]);
    }

    private static string ArchiveText(byte[] archive, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }

    private static bool ArchiveHas(byte[] archive, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        return zip.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
    }

    [M2lbBrowserFact]
    public async Task Testoversikt_figures_equal_the_archive_oracle_and_every_unit_drill_and_plan_preview_is_exact()
    {
        var bytes = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!);
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?> { ["archiveSha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        try
        {
            var oracle = ParseSpec(ArchiveText(bytes, "SkoleService/specs/001-skoleservice/spec.md"));
            evidence["oracle-001-skoleservice"] = new { oracle.AcceptanceByPriority, oracle.Acceptance, requirements = oracle.Requirements.Count, withoutScenario = oracle.RequirementsWithoutScenario.Count };

            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            await s.ImportArchiveAsync("M2LB-testoversikt", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await s.Page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"tcf-{name}.png"), FullPage = true });

            // J1: Testoversikt straight after the import, no specification chosen.
            var request = await s.Page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(s.Page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();
            var project = await ReadAsync(s);
            evidence["1-project"] = project;
            await Shot("1-project");
            Check(project.Total is > 0, "Testoversikt opened directly after the import shows no «Testgrunnlag» total.");
            Check(project.Total == project.Parts.Values.Sum(), $"Project «Testgrunnlag» {project.Total} is not the sum of its units {JsonSerializer.Serialize(project.Parts)}.");
            Check(project.Priority.Values.Sum() == project.Parts.GetValueOrDefault("acceptance") + project.Parts.GetValueOrDefault("documented"),
                $"Project priority groups {JsonSerializer.Serialize(project.Priority)} do not add up to acceptance scenarios + documented tests.");

            // The overview the page read (the server's records) — for the «docs» row and the identities behind the units.
            var overview = await TestOverviewCaseSeeding.GetAsync<ManualTestingOverview>(host, s.Page, $"api/test-plan-suggestions/project/overview?projectKey={Uri.EscapeDataString(key)}");
            var skoleSpecs = overview?.Specifications.Where(x => x.Module == "SkoleService").ToList() ?? [];
            evidence["server-skoleservice-documents"] = skoleSpecs.Select(x => new
            {
                x.Path, x.Title, acceptance = x.Scenarios.Count(sc => !sc.RequirementOnly && !sc.Standalone), documented = x.Scenarios.Count(sc => sc.Standalone),
                requirementOnly = x.Scenarios.Count(sc => sc.RequirementOnly), requirementTitles = x.Scenarios.Where(sc => sc.RequirementOnly).Select(sc => sc.Title.Split(':')[0]).Take(80),
                inArchive = ArchiveHas(bytes, x.Path),
            });

            // J3: SkoleService, all specifications.
            await s.SelectModuleAsync("SkoleService");
            await s.WaitForScopeSavedAsync();
            await s.Page.WaitForTimeoutAsync(3000);
            var skole = await ReadAsync(s);
            evidence["3-skoleservice"] = skole;
            await Shot("3-skoleservice");
            var mainDoc = skoleSpecs.FirstOrDefault(x => x.Path.EndsWith("001-skoleservice/spec.md", StringComparison.OrdinalIgnoreCase));
            var otherRequirements = skoleSpecs.Where(x => x != mainDoc).Sum(x => x.Scenarios.Count(sc => sc.RequirementOnly));
            var documented = skoleSpecs.Sum(x => x.Scenarios.Count(sc => sc.Standalone));
            Check(skole.Parts.GetValueOrDefault("acceptance") == oracle.Acceptance, $"SkoleService acceptance scenarios: shown {skole.Parts.GetValueOrDefault("acceptance")}, archive {oracle.Acceptance}.");
            foreach (var p in new[] { "P1", "P2", "P3" })
                Check(skole.Priority.GetValueOrDefault(p) == oracle.AcceptanceByPriority.GetValueOrDefault(p),
                    $"SkoleService {p}: shown {skole.Priority.GetValueOrDefault(p)}, archive {oracle.AcceptanceByPriority.GetValueOrDefault(p)}.");
            Check(skole.Priority.GetValueOrDefault("Ikke prioritert") == documented, $"SkoleService «Ikke prioritert»: shown {skole.Priority.GetValueOrDefault("Ikke prioritert")}; the archive's scenarios all state a priority and documented tests state none ({documented}).");
            Check(skole.Priority.Values.Sum() == oracle.Acceptance + documented, "SkoleService priority groups do not add up to the eligible scenarios.");
            Check(mainDoc is not null && mainDoc.Scenarios.Count(sc => sc.RequirementOnly) == oracle.RequirementsWithoutScenario.Count,
                $"001-skoleservice requirements without a scenario: server {mainDoc?.Scenarios.Count(sc => sc.RequirementOnly)}, archive {oracle.RequirementsWithoutScenario.Count} ({string.Join(",", oracle.RequirementsWithoutScenario.Take(5))}…).");
            Check(skole.Parts.GetValueOrDefault("requirements") == oracle.RequirementsWithoutScenario.Count + otherRequirements,
                $"SkoleService requirements without a scenario: shown {skole.Parts.GetValueOrDefault("requirements")}, archive {oracle.RequirementsWithoutScenario.Count} + other documents {otherRequirements}.");
            Check(skole.Total == oracle.Acceptance + documented + oracle.RequirementsWithoutScenario.Count + otherRequirements, $"SkoleService total {skole.Total} ≠ acceptance + documented + requirements.");
            Check(skole.NeedsReview is null || skole.NeedsReview <= oracle.Acceptance + documented, "«Scenarioer som trenger gjennomgang» counts more than the eligible scenarios.");
            foreach (var doc in skoleSpecs.Where(x => x != mainDoc))
                Check(ArchiveHas(bytes, doc.Path), $"The SkoleService row «{doc.Title}» ({doc.Path}) has no document in the archive.");
            Check(skole.E2EScope?.Contains("SkoleService", StringComparison.Ordinal) == true, $"The E2E card does not say its figures are for SkoleService: «{skole.E2EScope}».");

            // Module level: rows per document (the «docs» row included) with scenarios and requirements apart.
            var rows = await s.RowsAsync();
            evidence["3-rows"] = rows.ToDictionary(r => r.Key, r => new { r.Value.Scenarios, r.Value.Requirements, r.Value.Key });
            if (mainDoc is not null && rows.Values.FirstOrDefault(r => string.Equals(TestOverviewBrowserSession.Normalize(r.Key), TestOverviewBrowserSession.Normalize(mainDoc.Path), StringComparison.OrdinalIgnoreCase)) is { Key.Length: > 0 } mainRow)
            {
                Check(mainRow.Scenarios == oracle.Acceptance, $"Row 001-skoleservice scenarios {mainRow.Scenarios} ≠ archive {oracle.Acceptance}.");
                Check(mainRow.Requirements == oracle.RequirementsWithoutScenario.Count, $"Row 001-skoleservice requirements {mainRow.Requirements} ≠ archive {oracle.RequirementsWithoutScenario.Count}.");
            }
            else problems.Add("No table row for 001-skoleservice at the SkoleService level.");

            // J5/J6: the units and priority groups open exactly their records (identities in Finn og forstå).
            foreach (var (unit, expected) in new[]
            {
                ("requirements", skoleSpecs.SelectMany(x => x.Scenarios.Where(sc => sc.RequirementOnly).Select(sc => sc.Identity))),
                ("acceptance", skoleSpecs.SelectMany(x => x.Scenarios.Where(sc => !sc.RequirementOnly && !sc.Standalone).Select(sc => sc.Identity))),
            })
            {
                await s.OpenOverviewAsync();
                await s.Page.Locator($"[data-testid=mto-basis-part][data-key={unit}] [data-testid=mto-basis-open]").ClickAsync();
                await s.Page.WaitForURLAsync(u => u.Contains("/manual-testing/discover", StringComparison.Ordinal), new() { Timeout = 60000 });
                var ids = await s.ReadDiscoverIdsAsync();
                var want = expected.ToHashSet(StringComparer.Ordinal);
                evidence[$"5-unit-{unit}"] = new { ids.Found, ids.Wanted, ids.Missing, rows = ids.Ids.Count, expected = want.Count };
                // The banner's «N av M»: M = identities handed over, N = found in Finn og forstå's result (rows carry candidate ids, not identities).
                Check(ids.Wanted == want.Count && ids.Found == want.Count, $"«{unit}» opened {ids.Wanted} identities ({ids.Found} found); the server's records give {want.Count}.");
                Check(!ids.Missing, $"«{unit}»: Finn og forstå says some identities are not in its result.");
            }
            await s.OpenOverviewAsync();
            foreach (var p in new[] { "P1", "P3" })
            {
                var drill = await s.OpenBarAsync("chart.priority", p);
                var n = await TestOverviewBrowserSession.DrillCountAsync(drill);
                Check(n == oracle.AcceptanceByPriority.GetValueOrDefault(p), $"Priority bar {p} lists {n}; archive {oracle.AcceptanceByPriority.GetValueOrDefault(p)}.");
                await s.Page.GetByTestId("mto-drill-close").ClickAsync();
            }
            await Shot("5-drills");

            // J7/J8: E2E plan preview by method equals the server's counts; the created Manuell plan holds exactly the manual E2E identities.
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/plans?create=e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await s.Page.GetByTestId("mt-e2e-panel").WaitForAsync(new() { Timeout = 180000 });
            await Assertions.Expect(s.Page.Locator("[data-testid=mt-e2e-count][data-included]")).ToHaveCountAsync(3, new() { Timeout = 180000 });
            var counts = await TestOverviewCaseSeeding.GetAsync<E2EPlanCounts>(host, s.Page, $"api/test-plan-suggestions/project/e2e-plan-counts?projectKey={Uri.EscapeDataString(key)}");
            var shown = new Dictionary<string, int>();
            foreach (var c in await s.Page.GetByTestId("mt-e2e-count").AllAsync())
                shown[(await c.GetAttributeAsync("data-method"))!] = int.Parse((await c.GetAttributeAsync("data-included"))!);
            evidence["7-e2e-preview"] = new { shown, server = counts?.Methods };
            foreach (var m in counts?.Methods ?? [])
                Check(shown.GetValueOrDefault(m.Method.ToString()) == m.Included, $"E2E method {m.Method}: panel {shown.GetValueOrDefault(m.Method.ToString())}, server {m.Included}.");
            Check(shown.GetValueOrDefault("Both") >= Math.Max(shown.GetValueOrDefault("Manual"), shown.GetValueOrDefault("Technical")), "«Begge» counts fewer than one of its parts.");
            var manualDiscovery = await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, s.Page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=manual-e2e");
            var manualE2E = (manualDiscovery?.Candidates ?? []).Select(c => (c, w: TestWorkClassifier.Classify(c)))
                .Where(x => x.w.ManualDefault && x.w.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate).Select(x => x.c.SourceIdentity).ToHashSet(StringComparer.Ordinal);
            evidence["7-oracle-manual-e2e"] = manualE2E.Count;
            var casesBefore = overview?.Cases.Count ?? 0;
            await Shot("7-e2e-panel");
            await s.Page.GetByTestId("mt-e2e-create").ClickAsync();
            await s.Page.GetByTestId("mt-e2e-result").WaitForAsync(new() { Timeout = 300000 });
            var result = await s.Page.GetByTestId("mt-e2e-result").InnerTextAsync();
            evidence["7-e2e-result"] = result;
            var after = await TestOverviewCaseSeeding.GetAsync<ManualTestingOverview>(host, s.Page, $"api/test-plan-suggestions/project/overview?projectKey={Uri.EscapeDataString(key)}");
            var newPlan = after?.Plans.FirstOrDefault(pl => overview?.Plans.All(o => o.Id != pl.Id) == true);
            var planIdentities = after?.Cases.Where(c => newPlan is not null && c.PlanId == newPlan.Id).Select(c => c.ScenarioIdentity).OfType<string>().ToHashSet(StringComparer.Ordinal) ?? [];
            evidence["7-plan"] = new { newPlan?.Name, identities = planIdentities.Count, missing = manualE2E.Except(planIdentities).Take(10), extra = planIdentities.Except(manualE2E).Take(10) };
            Check(newPlan is not null, "No new plan after «Opprett E2E-testplan».");
            Check(planIdentities.SetEquals(manualE2E), $"The Manuell E2E plan holds {planIdentities.Count} scenario identities; the stored discovery's manual E2E population is {manualE2E.Count}.");
            Check(planIdentities.Count == shown.GetValueOrDefault("Manual"), $"The plan holds {planIdentities.Count} scenarios; the preview promised {shown.GetValueOrDefault("Manual")}.");

            // J9: Testoversikt shows the new cases (fresh read, same scope as before: SkoleService).
            await s.OpenOverviewAsync();
            await s.Page.WaitForTimeoutAsync(3000);
            var refreshed = await ReadAsync(s);
            evidence["9-after-plan"] = refreshed;
            var skoleCases = after?.Cases.Count(c => c.Module == "SkoleService") ?? -1;
            Check(refreshed.Cases == skoleCases, $"Testtilfeller in SkoleService shows {refreshed.Cases}; the server holds {skoleCases} SkoleService cases after the plan was created (before: {casesBefore} in the project).");
            // Every manual E2E scenario of the project now has a case (the plan took all of them): the SkoleService E2E card says none lacks one.
            var missingAfter = s.Page.Locator("[data-testid=mto-e2e-figure][data-key='m-e2e-missing']");
            var missingValue = await missingAfter.CountAsync() > 0 ? int.Parse((await missingAfter.First.GetAttributeAsync("data-value"))!) : 0;
            evidence["9-e2e-missing-after-plan"] = missingValue;
            Check(missingValue == 0 || !planIdentities.SetEquals(manualE2E), $"After the plan holds every manual E2E scenario, the SkoleService E2E card still says {missingValue} lack a case.");
            Check(await s.Page.GetByTestId("mto-e2e-followup").CountAsync() == 0 || !planIdentities.SetEquals(manualE2E), "«Viktig å følge opp» still lists manual E2E scenarios without a case after the plan.");
            await Shot("9-after-plan");

            // J2: Finn og forstå → «Alle scenarioer», then back: figures unchanged.
            await s.Page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await s.Page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 300000 });
            await Assertions.Expect(s.Page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 600000 });
            var all = s.Page.Locator("[data-testid=mtd-show-all], [data-testid=mtd-story][data-story='']");
            if (await all.CountAsync() > 0) { await all.First.ClickAsync(); await s.Page.WaitForTimeoutAsync(2000); }
            await Shot("2-alle-scenarioer");
            await s.OpenOverviewAsync();
            await s.Page.WaitForTimeoutAsync(3000);
            var back = await ReadAsync(s);
            Check(back.Total == refreshed.Total && back.Cases == refreshed.Cases && JsonSerializer.Serialize(back.Priority) == JsonSerializer.Serialize(refreshed.Priority),
                "Testoversikt figures changed only because Finn og forstå was opened.");

            // J11: narrow layout — no horizontal page overflow, the primary cards and their actions visible.
            await s.Page.SetViewportSizeAsync(390, 900);
            await s.Page.WaitForTimeoutAsync(1500);
            var overflow = await s.Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            evidence["11-narrow-overflow-px"] = overflow;
            Check(overflow <= 1, $"Testoversikt at 390 px scrolls horizontally by {overflow} px.");
            Check(await s.Page.GetByTestId("mto-basis-total").IsVisibleAsync(), "«Testgrunnlag» total not visible at 390 px.");
            await Shot("11-narrow");
            await s.Page.SetViewportSizeAsync(1440, 1000);

            // Leave the shared host as found (the module choice is stored per source import).
            await s.SelectModuleAsync(null);
            await s.WaitForScopeSavedAsync();

            evidence["problems"] = problems;
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "testoversikt-complete.json"), JsonSerializer.Serialize(evidence, Indented));
            problems.Should().BeEmpty("see testoversikt-complete.json and the tcf-*.png screenshots");
            s.FailedRequests.Should().BeEmpty("no request may fail with a server error");
            host.Violations.Should().BeEmpty();
            failed = false;
        }
        finally
        {
            if (failed && !evidence.ContainsKey("problems"))
            {
                evidence["problems"] = problems;
                await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "testoversikt-complete.json"), JsonSerializer.Serialize(evidence, Indented));
            }
            await host.FinishContextAsync(context, "testoversikt-complete", failed);
        }
    }

    public sealed record Read(int? Total, Dictionary<string, int> Parts, Dictionary<string, int> Priority, int? NeedsReview, int? Cases, string? E2EScope);

    private static async Task<Read> ReadAsync(TestOverviewBrowserSession s)
    {
        var page = s.Page;
        int? Int(string? t) => int.TryParse(new string((t ?? "").Where(char.IsDigit).ToArray()), out var n) ? n : null;
        var total = await page.GetByTestId("mto-basis-total").CountAsync() > 0 ? Int(await page.GetByTestId("mto-basis-total").InnerTextAsync()) : null;
        var parts = new Dictionary<string, int>();
        foreach (var p in await page.GetByTestId("mto-basis-part").AllAsync())
            parts[(await p.GetAttributeAsync("data-key"))!] = int.Parse((await p.GetAttributeAsync("data-value"))!);
        var priority = new Dictionary<string, int>();
        foreach (var key in new[] { "P1", "P2", "P3", "P4", "P5", "P6", "P7", "Ikke prioritert" })
            if (await s.BarValueAsync("chart.priority", key) is { } v) priority[key] = v;
        var review = page.Locator("[data-testid=mto-readiness][data-key=NeedsAssessment] [data-testid=mto-readiness-count]");
        var needsReview = await review.CountAsync() > 0 ? Int(await review.InnerTextAsync()) : null;
        var cases = await s.KpiAsync("metric.testCases");
        var scope = await page.GetByTestId("mto-e2e-scope").CountAsync() > 0 ? (await page.GetByTestId("mto-e2e-scope").InnerTextAsync()).Trim() : null;
        return new(total, parts, priority, needsReview, cases, scope);
    }
}
