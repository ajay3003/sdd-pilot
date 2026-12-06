using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Testoversikt correction (2026-12-03) on the real M2LB archive in the isolated host, reproducing the reported screenshot (M2LB → SkoleService →
/// Alle spesifikasjoner) and its follow-up: import → SkoleService → the figures and texts as a tester reads them (the next step names acceptance
/// scenarios and requirements apart; the «docs» source is its own group with «Ikke relevant»; no number glued to its word anywhere on the page) →
/// a manual E2E plan for the whole project (the screenshot's «3 E2E-testtilfeller · 0 klare») → the E2E card's labelled fractions → no horizontal
/// overflow at 1280, 900 and 390 px. The measured values are written as evidence (testoversikt-correction.json, tco-*.png); nothing is hardcoded
/// from the screenshot except as the expectation the oracle confirms.
/// </summary>
public sealed partial class TestoversiktCompleteFixJourney
{
    /// <summary>A number directly followed by a letter, not part of a word like «E2E» or «P1» (the reported defect: «2kildebekreftede»).</summary>
    private static readonly Regex Glued = new(@"(?<![\p{L}\d])\d+\p{L}", RegexOptions.Compiled);

    [M2lbBrowserFact]
    public async Task TCO_Testoversikt_SkoleService_reads_correctly_with_separated_numbers_labelled_fractions_and_no_overflow()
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
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportArchiveAsync("M2LB-tco", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name, bool full = true) => await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"tco-{name}.png"), FullPage = full });
            async Task<string> Text(string testId) => Regex.Replace(await page.GetByTestId(testId).First.InnerTextAsync(), @"\s+", " ").Trim();
            async Task<List<string>> GluedOnPage() => [.. Glued.Matches(await page.Locator("[data-testid=mt]").InnerTextAsync()).Select(m => m.Value).Distinct()];

            var request = await page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();

            // 1. SkoleService, all specifications (the screenshot's selection), before any test case.
            await s.SelectModuleAsync("SkoleService");
            await s.WaitForScopeSavedAsync();
            await page.WaitForTimeoutAsync(3000);
            await page.GetByTestId("mto-e2e").WaitForAsync(new() { Timeout = 180000 });
            var skole = await ReadAsync(s);
            evidence["1-skoleservice"] = skole;
            var next = await Text("mto-next-text");
            evidence["1-next-step"] = next;
            evidence["1-scope-line"] = await Text("mto-scope-line");
            evidence["1-e2e-card"] = await Text("mto-e2e");
            evidence["1-table-title"] = await Text("mto-table-title");
            await Shot("1-skoleservice");
            var acceptance = skole.Parts.GetValueOrDefault("acceptance");
            var requirements = skole.Parts.GetValueOrDefault("requirements");
            Check(acceptance == oracle.Acceptance, $"Acceptance scenarios shown {acceptance}, archive {oracle.Acceptance}.");
            Check(next.StartsWith($"{acceptance} akseptansescenarioer er funnet.", StringComparison.Ordinal) && next.Contains($"I tillegg finnes {requirements} krav uten scenario.", StringComparison.Ordinal),
                $"The next step does not name the acceptance scenarios and the requirements apart: «{next}».");
            Check(!next.Contains($"{skole.Total} scenarioer", StringComparison.Ordinal), $"The next step calls all {skole.Total} suggestions scenarios: «{next}».");

            // The «docs» source: its own group, its path as the label, «Ikke relevant» for the share, its requirements kept in the totals.
            var docs = page.Locator("[data-testid=mto-row][data-documentation=true]");
            evidence["1-documentation-rows"] = await docs.EvaluateAllAsync<object[]>(
                "rows => rows.map(r => ({ key: r.dataset.key, label: r.querySelector('.mto-row-title')?.innerText, requirements: r.querySelector('[data-testid=mto-row-requirements]')?.innerText, share: r.querySelector('[data-testid=mto-row-share]')?.innerText }))");
            Check(await docs.CountAsync() >= 1, "No documentation-source row at the SkoleService level (the «docs» document).");
            Check(await page.GetByTestId("mto-documentation-sources").CountAsync() == 1, "The «Øvrig dokumentasjonsgrunnlag» group heading is missing.");
            if (await docs.CountAsync() > 0)
            {
                Check(await docs.First.Locator("[data-testid=mto-row-share]").InnerTextAsync() == "Ikke relevant", "The documentation row shows a share for a population without scenarios.");
                Check((await docs.First.Locator(".mto-row-title").InnerTextAsync()).Contains('/'), "The documentation row is labelled by a bare folder name, not its path.");
            }
            var glued = await GluedOnPage();
            evidence["1-glued"] = glued;
            Check(glued.Count == 0, $"Numbers glued to words on Testoversikt: {string.Join(", ", glued)}.");

            // §18: a table count opens exactly its records in Finn og forstå (the documentation source's requirements, the specification's scenarios);
            // Back returns to Testoversikt with the same selection.
            var rows = await s.RowsAsync();
            evidence["1-rows"] = rows.ToDictionary(r => r.Key, r => $"{r.Value.Scenarios}/{r.Value.Requirements}");
            foreach (var (row, cell) in new[] { ("[data-testid=mto-row][data-documentation=true]", "mto-row-requirements"), ("[data-testid=mto-row][data-documentation=false]", "mto-row-scenarios") })
            {
                await s.RowsAsync();
                var target = page.Locator(row).First;
                if (await target.CountAsync() == 0) { Check(false, $"No row {row}."); continue; }
                var shown = int.Parse((await target.GetByTestId(cell).InnerTextAsync()).Trim());
                await target.GetByTestId(cell).GetByTestId("mto-row-count-open").ClickAsync();
                var found = await s.ReadDiscoverIdsAsync();
                evidence[$"1-drill-{cell}-{shown}"] = new { found.Found, found.Wanted, found.Missing, ids = found.Ids.Count };
                Check(found.Wanted == shown && found.Found == shown && !found.Missing && found.Ids.Count == shown,
                    $"The table count {shown} ({cell}) opened {found.Found} of {found.Wanted} in Finn og forstå ({found.Ids.Count} rows, missing {found.Missing}).");
                await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
                await page.WaitForURLAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal) || u.Contains("/manual-testing?", StringComparison.Ordinal), new() { Timeout = 60000 });
                await s.WaitForFiguresAsync();
                var back = await Text("mto-scope-line");
                Check(back.Contains("SkoleService", StringComparison.Ordinal), $"Back from Finn og forstå lost the selection: «{back}».");
            }

            // 2. A manual E2E plan for the whole project (the screenshot's later state: cases exist, none ready).
            var manual = await CreateE2EPlanAsync(s, key, "Manual");
            evidence["2-manual-e2e-plan"] = new { manual.Id, scenarios = manual.Identities.Count };
            await s.OpenOverviewAsync();
            await s.WaitForFiguresAsync();
            await page.GetByTestId("mto-e2e-readiness").WaitForAsync(new() { Timeout = 180000 });
            var card = await Text("mto-e2e");
            evidence["2-e2e-card"] = card;
            evidence["2-e2e-prep"] = await Text("mto-e2e-prep-value");
            evidence["2-e2e-ready"] = await Text("mto-e2e-ready-value");
            evidence["2-scope-rule"] = await page.GetByTestId("mto-e2e-scope-rule").CountAsync() > 0 ? await Text("mto-e2e-scope-rule") : null;
            Check(Regex.IsMatch((string)evidence["2-e2e-ready"]!, @"^Klare til kjøring: \d+ av \d+ E2E-testtilfel"), $"Readiness is not a labelled fraction: «{evidence["2-e2e-ready"]}».");
            Check(!card.Contains("100 %", StringComparison.Ordinal), "The E2E card shows a bare «100 %».");
            Check(card.Contains("logisk", StringComparison.Ordinal), "The big E2E figure has no unit next to it.");
            glued = await GluedOnPage();
            evidence["2-glued"] = glued;
            Check(glued.Count == 0, $"Numbers glued to words after the E2E plan: {string.Join(", ", glued)}.");
            await Shot("2-e2e-cases");
            await page.GetByTestId("mto-kpi").Filter(new() { Has = page.GetByTestId("mto-e2e") }).ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "tco-2-e2e-card.png") });

            // 3. Widths: desktop, medium, phone — no horizontal page scroll; the E2E card is captured at each.
            foreach (var (w, h) in new[] { (1280, 900), (900, 900), (390, 900) })
            {
                await page.SetViewportSizeAsync(w, h);
                await page.WaitForTimeoutAsync(800);
                var overflow = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
                evidence[$"3-overflow-{w}"] = overflow;
                Check(overflow <= 1, $"Testoversikt scrolls horizontally by {overflow} px at {w} px.");
                await page.GetByTestId("mto-kpi").Filter(new() { Has = page.GetByTestId("mto-e2e") }).ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"tco-3-e2e-{w}.png") });
            }
            await page.SetViewportSizeAsync(1366, 768);

            evidence["problems"] = problems;
            failed = problems.Count > 0;
            problems.Should().BeEmpty();
        }
        finally
        {
            evidence["problems"] = problems;
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "testoversikt-correction.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "testoversikt-correction", failed);
        }
    }
}
