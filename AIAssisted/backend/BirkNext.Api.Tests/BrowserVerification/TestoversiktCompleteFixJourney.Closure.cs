using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Manual Testing closure (2026-12-02), real M2LB in the isolated host (offline translation bundle, no internet):
/// CLS — the pack scenario «Rapportmottak · Altinn instance evidence (read-only)» from discovery to export: its declared read-only precondition
/// and read-only steps, the glossary-aware Norwegian machine translation («Rapportmottak» kept, never «badet»; the read-only restriction kept),
/// discard, save + reload, a person-edited translation kept by «Oversett maskinoversettelser på nytt», review, approval, preview and the
/// Azure DevOps CSV export. Evidence: closure-read-only.json and cls-*.png.
/// PERF — the timings separated: cold browser load, warm reload, navigation to Testplaner, opening an existing plan, switching plans, selecting
/// a case, returning to Finn og forstå; each repeated, with the API requests of each step. Evidence: closure-performance.json.
/// </summary>
public sealed partial class TestoversiktCompleteFixJourney
{
    private const string ReadOnlyScenario = "Altinn instance evidence";

    [M2lbBrowserFact]
    public async Task CLS_read_only_pack_scenario_keeps_its_restriction_and_names_from_discovery_through_translation_to_export()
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
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportArchiveAsync("M2LB-cls", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"cls-{name}.png"), FullPage = false });
            var request = await page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();

            // 1. Discovery: the scenario is found in Finn og forstå and its source-declared preconditions say read-only.
            await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
            // A tester looking for a technical scenario: «Alle» (manual and technical) and «Alle scenarioer», then the search.
            foreach (var choice in new[] { "[data-testid=mtd-kind-view-option][data-view=All]", "[data-testid=mtd-queue][data-queue=All]" })
                if (await page.Locator(choice).CountAsync() > 0) { await page.Locator(choice).First.ClickAsync(); await page.WaitForTimeoutAsync(500); }
            await page.GetByTestId("mtd-search").FillAsync(ReadOnlyScenario);
            var found = page.Locator("[data-testid=mtd-scenario]").Filter(new() { HasText = ReadOnlyScenario }).First;
            await found.WaitForAsync(new() { Timeout = 120000 });
            // The details open from the row's «Vis detaljer» (a row click only makes it the current row).
            await found.GetByTestId("mtd-show-details").ClickAsync();
            await page.GetByTestId("mtd-detail").WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 60000 });
            // The source facts are under «Mer om scenarioet» in the details panel.
            var more = page.GetByTestId("mtd-detail").GetByTestId("mtd-detail-more");
            if (await more.CountAsync() > 0 && await more.GetAttributeAsync("open") is null) await more.Locator("summary").ClickAsync();
            var preLocator = page.GetByTestId("mtd-detail").GetByTestId("mtd-detail-preconditions");
            try { await Assertions.Expect(preLocator).ToContainTextAsync("Read-only", new() { Timeout = 30000 }); } catch (PlaywrightException) { }
            var discoverPre = await preLocator.CountAsync() > 0 ? await preLocator.InnerTextAsync() : "";
            evidence["1-discover-preconditions"] = discoverPre;
            evidence["1-discover-title"] = await page.GetByTestId("mtd-detail").Locator("h2, h3, .mtw-detail-title").First.InnerTextAsync();
            if (discoverPre.Length == 0 && await more.CountAsync() > 0) evidence["1-discover-more"] = (await more.InnerTextAsync()).Trim()[..Math.Min(600, (await more.InnerTextAsync()).Trim().Length)];
            Check(discoverPre.Contains("Read-only", StringComparison.Ordinal), "Finn og forstå does not show the pack's read-only precondition.");
            await Shot("1-discover");

            // 2. Preparation: the Teknisk E2E plan holds the scenario (a pack journey); its case shows the precondition and read-only steps.
            var plan = await CreateE2EPlanAsync(s, key, "Technical");
            evidence["2-plan"] = new { plan.Id, scenarios = plan.Identities.Count };
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plan?draft={plan.Id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            async Task<ILocator> OpenCaseAsync()
            {
                await page.GetByTestId("mtp-search").WaitForAsync(new() { Timeout = 240000 });
                await page.GetByTestId("mtp-search").FillAsync(ReadOnlyScenario);
                var row = page.Locator("[data-testid=mtp-scenario]").Filter(new() { HasText = ReadOnlyScenario }).First;
                try { await row.WaitForAsync(new() { Timeout = 15000 }); }
                catch (TimeoutException) { await page.GetByTestId("mtp-suites-expand").First.ClickAsync(); await row.WaitForAsync(new() { Timeout = 60000 }); }
                await row.GetByTestId("mtp-case").First.ClickAsync();
                await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 120000 });
                return row;
            }
            await OpenCaseAsync(); // fails when the plan does not hold the scenario
            evidence["2-in-plan"] = true;
            await page.Locator("[data-testid=mtp-lang-option][data-lang=Original]").ClickAsync();
            var originalPre = await page.GetByTestId("mtp-preconditions").InputValueAsync();
            evidence["2-original-preconditions"] = originalPre;
            Check(originalPre.Contains("Read-only: the scenario does not change data in the target system.", StringComparison.Ordinal), "The case does not carry the read-only precondition.");
            var steps = await page.GetByTestId("mtp-step-action").EvaluateAllAsync<string[]>("els => els.map(e => e.value ?? e.textContent)");
            evidence["2-original-steps"] = steps;
            Check(steps.Length > 0 && steps.All(x => x.StartsWith("Check only, do not perform (read-only): ", StringComparison.Ordinal)),
                "A step of the read-only scenario tells the tester to perform an action (create, store, submit).");
            await Shot("2-original");

            // 3. Norwegian: the machine translation made when the plan opened keeps the application's names and the read-only restriction.
            await page.Locator("[data-testid=mtp-lang-option][data-lang=Norwegian]").ClickAsync();
            var nbTitle = page.GetByTestId("mtp-tr-title");
            var sw = Stopwatch.StartNew();
            // The automatic translation runs when the plan opens; until it has made this case's Norwegian text the view says «Ingen norsk
            // oversettelse finnes ennå … Oversetter …» and has no Norwegian fields.
            while (sw.Elapsed < TimeSpan.FromMinutes(15) && (await nbTitle.CountAsync() == 0 || string.IsNullOrWhiteSpace(await nbTitle.InputValueAsync()))) await page.WaitForTimeoutAsync(3000);
            evidence["3-translation-wait-ms"] = sw.ElapsedMilliseconds;
            var nb = new
            {
                title = await nbTitle.CountAsync() > 0 ? await nbTitle.InputValueAsync() : "",
                preconditions = await page.GetByTestId("mtp-tr-preconditions").CountAsync() > 0 ? await page.GetByTestId("mtp-tr-preconditions").InputValueAsync() : "",
                state = await page.GetByTestId("mtp-translation-state").CountAsync() > 0 ? await page.GetByTestId("mtp-translation-state").InnerTextAsync() : null,
            };
            evidence["3-norwegian"] = nb;
            Check(nb.title.Length > 0, "No Norwegian translation was made within 15 minutes.");
            if (nb.title.Length == 0) { failed = true; problems.Should().BeEmpty(); }
            Check(nb.title.Contains("Rapportmottak", StringComparison.Ordinal) && nb.title.Contains("Altinn", StringComparison.Ordinal),
                $"The Norwegian title does not keep the application's names: «{nb.title}».");
            Check(!nb.title.Contains("badet", StringComparison.OrdinalIgnoreCase), $"«Rapportmottak» was translated: «{nb.title}».");
            // The restriction must survive: the Norwegian precondition still says that nothing is changed (a negation), or keeps the term.
            Check(Regex.IsMatch(nb.preconditions, @"\b(ikke|skrivebeskytt|kun lese|bare lese|Read-only)", RegexOptions.IgnoreCase),
                $"The Norwegian precondition lost the read-only restriction: «{nb.preconditions}».");
            await Shot("3-norwegian");

            // 4. Forkast endringer restores the saved Norwegian text.
            var pre = page.GetByTestId("mtp-tr-preconditions");
            await pre.FillAsync(nb.preconditions + " ENDRET");
            await page.GetByTestId("mtp-discard").ClickAsync();
            await Assertions.Expect(pre).ToHaveValueAsync(nb.preconditions, new() { Timeout = 30000 });
            evidence["4-discard"] = "restored";

            // 5. Save a person's correction of the Norwegian title; reload; it is kept, protected, and the precondition is unchanged.
            var edited = nb.title + " – kontrollert";
            await nbTitle.FillAsync(edited);
            // «Lagre» is disabled while the save is in flight too: wait for the server's answer before reloading (r77 reloaded mid-request).
            var saved = await page.RunAndWaitForResponseAsync(() => page.GetByTestId("mtp-save").ClickAsync(),
                r => r.Request.Method == "PUT" && r.Url.Contains($"/drafts/{plan.Id}", StringComparison.Ordinal), new() { Timeout = 300000 });
            evidence["5-save-status"] = saved.Status;
            Check(saved.Ok, $"Saving the Norwegian correction answered {saved.Status}.");
            await Assertions.Expect(page.GetByTestId("mtp-save")).ToBeDisabledAsync(new() { Timeout = 60000 });
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await OpenCaseAsync();
            await page.Locator("[data-testid=mtp-lang-option][data-lang=Norwegian]").ClickAsync();
            await Assertions.Expect(nbTitle).ToHaveValueAsync(edited, new() { Timeout = 60000 });
            Check(await page.GetByTestId("mtp-tr-preconditions").InputValueAsync() == nb.preconditions, "The Norwegian precondition changed after save and reload.");
            Check(await page.GetByTestId("mtp-translation-protected").CountAsync() > 0, "A person-edited translation is not marked as kept on a new machine translation.");
            evidence["5-saved"] = edited;

            // 6. «Oversett maskinoversettelser på nytt»: machine translations are made again with the terminology; the person's text is kept.
            var retranslate = page.GetByTestId("mtp-retranslate-machine");
            if (await retranslate.CountAsync() > 0)
            {
                evidence["6-machine-before"] = await retranslate.GetAttributeAsync("data-count");
                // The button lives in the case's context panel, which starts folded.
                if (!await retranslate.IsVisibleAsync() && await page.GetByTestId("mtp-context-toggle").CountAsync() > 0) await page.GetByTestId("mtp-context-toggle").First.ClickAsync();
                await retranslate.ClickAsync();
                sw.Restart();
                while (sw.Elapsed < TimeSpan.FromMinutes(15) && await retranslate.CountAsync() > 0 && await retranslate.IsDisabledAsync()) await page.WaitForTimeoutAsync(2000);
                evidence["6-retranslate-ms"] = sw.ElapsedMilliseconds;
                await Assertions.Expect(nbTitle).ToHaveValueAsync(edited, new() { Timeout = 60000 });
                evidence["6-person-text-kept"] = true;
            }
            else evidence["6-machine-before"] = "button not shown";

            // 7. Review and approval.
            await page.GetByTestId("mtp-ready").ClickAsync();
            await page.WaitForTimeoutAsync(1000);
            await page.GetByTestId("mtp-approve").ClickAsync();
            if (await page.GetByTestId("mtp-approve-anyway").IsVisibleAsync()) await page.GetByTestId("mtp-approve-anyway").ClickAsync();
            var row7 = page.Locator("[data-testid=mtp-scenario]").Filter(new() { HasText = ReadOnlyScenario }).First;
            await Assertions.Expect(row7.GetByTestId("mtp-case-state").First).ToHaveTextAsync(new Regex("Godkjent"), new() { Timeout = 60000 });
            evidence["7-review"] = await row7.GetByTestId("mtp-case-state").First.InnerTextAsync();

            // 8. Preview shows the read-only precondition.
            await page.GetByTestId("mtp-preview-open").ClickAsync();
            await page.GetByTestId("mtp-preview-preconditions").WaitForAsync(new() { Timeout = 30000 });
            var previewPre = await page.GetByTestId("mtp-preview-preconditions").InnerTextAsync();
            evidence["8-preview-preconditions"] = previewPre;
            static string Flat(string v) => Regex.Replace(v, @"\s+", " ").Trim();
            Check(previewPre.Trim().Length > 0 && (Flat(previewPre) == Flat(nb.preconditions) || previewPre.Contains("Read-only", StringComparison.Ordinal)), $"The preview does not show the precondition: «{previewPre}».");
            await Shot("8-preview");
            await page.GetByTestId("mtp-preview-close").ClickAsync();

            // 9. Export: exactly the selected case, in Norwegian, with the person-approved title and the read-only precondition (as the first step);
            //    no case that was not selected.
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plans?transfer={plan.Id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("adx").WaitForAsync(new() { Timeout = 180000 });
            if (await page.GetByTestId("adx-language").CountAsync() > 0 && await page.Locator("[data-testid=adx-language] option[value=nb]").CountAsync() > 0)
                await page.GetByTestId("adx-language").SelectOptionAsync("nb");
            // «Endre felter»'s open state is re-rendered by the wizard while it re-validates (language, fields), so a click can close it again (r85,
            // r87): wait for the language check to settle, then SET it open (never toggle) and wait for the field.
            try { await Assertions.Expect(page.GetByTestId("adx-language-summary")).ToContainTextAsync("Norwegian", new() { Timeout = 60000 }); }
            catch (PlaywrightException) { evidence["9-language-summary"] = "not shown"; }
            for (var attempt = 0; attempt < 5 && !await page.GetByTestId("adx-area").IsVisibleAsync(); attempt++)
            {
                await page.GetByTestId("adx-fields-edit").EvaluateAsync("d => { d.open = true; }");
                await page.WaitForTimeoutAsync(800);
            }
            await page.GetByTestId("adx-area").FillAsync(@"M2LB\Lukking");
            await page.GetByTestId("adx-area").PressAsync("Tab");
            await page.GetByTestId("adx-preconditions").SelectOptionAsync("FirstStep");
            // A changed field re-validates the export: wait for it, then select only this case and see that the box shows what is sent.
            await Assertions.Expect(page.GetByTestId("adx-fields-summary")).ToContainTextAsync(@"M2LB\Lukking", new() { Timeout = 60000 });
            await page.WaitForTimeoutAsync(1500);
            await page.GetByTestId("adx-select-none").ClickAsync();
            var ticked = await page.Locator("[data-testid=adx-case-select]:checked").CountAsync();
            evidence["9-ticked-after-select-none"] = ticked;
            Check(ticked == 0, $"After «Velg ingen» {ticked} case(s) still show as selected.");
            var choose = page.Locator("[data-testid=adx-case]").Filter(new() { HasText = ReadOnlyScenario }).First.GetByTestId("adx-case-select");
            await choose.CheckAsync();
            await Assertions.Expect(choose).ToBeCheckedAsync(new() { Timeout = 30000 });
            evidence["9-ticked-after-choosing"] = await page.Locator("[data-testid=adx-case-select]:checked").CountAsync();
            await Assertions.Expect(page.GetByTestId("adx-can-download")).ToContainTextAsync("Klar for eksport", new() { Timeout = 120000 });
            evidence["9-ready"] = await page.GetByTestId("adx-can-download").InnerTextAsync();
            Check((await page.GetByTestId("adx-can-download").InnerTextAsync()).Contains("1 testtilfelle", StringComparison.Ordinal), "The export is not exactly the one selected case.");
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("adx-download-csv").ClickAsync());
            var csvPath = Path.Combine(host.EvidenceDirectory, "cls-export.csv");
            await download.SaveAsAsync(csvPath);
            var csv = await File.ReadAllTextAsync(csvPath, Encoding.UTF8);
            string[] notSelected = ["Duplicate report", "Bufdata receives dataset", "Message verification", "Valid report", "Gyldig rapport", "TEST-E-01"];
            var firstPrecondition = nb.preconditions.Split('\n')[0].Trim();
            evidence["9-export"] = new
            {
                bytes = csv.Length, approvedTitle = csv.Contains(edited, StringComparison.Ordinal), hasRapportmottak = csv.Contains("Rapportmottak", StringComparison.Ordinal),
                hasBadet = csv.Contains("badet", StringComparison.OrdinalIgnoreCase), norwegianPrecondition = csv.Contains(firstPrecondition, StringComparison.Ordinal),
                unselectedFound = notSelected.Where(t => csv.Contains(t, StringComparison.Ordinal)).ToList(),
            };
            Check(csv.Contains(edited, StringComparison.Ordinal), $"The export does not carry the person-approved Norwegian title «{edited}».");
            Check(csv.Contains("Rapportmottak", StringComparison.Ordinal) && !csv.Contains("badet", StringComparison.OrdinalIgnoreCase), "The export does not keep «Rapportmottak».");
            Check(csv.Contains(firstPrecondition, StringComparison.Ordinal), $"The export lost the read-only precondition «{firstPrecondition}».");
            Check(!notSelected.Any(t => csv.Contains(t, StringComparison.Ordinal)), $"The export holds cases that were not selected: {string.Join(", ", notSelected.Where(t => csv.Contains(t, StringComparison.Ordinal)))}.");
            await Shot("9-export");

            evidence["problems"] = problems;
            failed = problems.Count > 0;
            problems.Should().BeEmpty();
        }
        finally
        {
            evidence["problems"] = problems;
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "closure-read-only.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "closure-read-only", failed);
        }
    }

    [M2lbBrowserFact]
    public async Task PERF_manual_testing_timings_separate_cold_load_warm_reload_navigation_plan_open_switch_and_selection()
    {
        const int Repeats = 3;
        var archive = Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!;
        var bytes = await File.ReadAllBytesAsync(archive);
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?> { ["archiveSha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), ["repeats"] = Repeats };
        var samples = new Dictionary<string, List<long>>();
        var requests = new Dictionary<string, object>();
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportArchiveAsync("M2LB-perf", bytes, timeoutMs: 900000);
            var first = await page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(first.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();
            var technical = await CreateE2EPlanAsync(s, key, "Technical");
            var manual = await CreateE2EPlanAsync(s, key, "Manual");

            // The API requests of one step: count, bytes and the slowest, so a slow step names its cause.
            async Task<long> MeasureAsync(string step, IPage p, Func<Task> action)
            {
                var seen = new List<(string Url, double Ms, long Bytes)>();
                var started = new Dictionary<IRequest, DateTime>();
                void OnRequest(object? _, IRequest r) { if (r.Url.Contains("/api/", StringComparison.Ordinal)) lock (started) started[r] = DateTime.UtcNow; }
                async void OnFinished(object? _, IRequest r)
                {
                    DateTime t0; lock (started) { if (!started.Remove(r, out t0)) return; }
                    long size = 0;
                    try { size = (await r.SizesAsync()).ResponseBodySize; } catch (PlaywrightException) { }
                    lock (seen) seen.Add((Regex.Replace(r.Url, @"^https?://[^/]+", ""), (DateTime.UtcNow - t0).TotalMilliseconds, size));
                }
                p.Request += OnRequest; p.RequestFinished += OnFinished;
                var sw = Stopwatch.StartNew();
                await action();
                var ms = sw.ElapsedMilliseconds;
                await p.WaitForTimeoutAsync(300);
                p.Request -= OnRequest; p.RequestFinished -= OnFinished;
                (samples.TryGetValue(step, out var list) ? list : samples[step] = []).Add(ms);
                List<(string Url, double Ms, long Bytes)> copy; lock (seen) copy = [.. seen];
                requests[$"{step}#{samples[step].Count}"] = new
                {
                    ms, apiRequests = copy.Count, apiBytes = copy.Sum(x => x.Bytes),
                    translation = copy.Count(x => x.Url.Contains("translat", StringComparison.OrdinalIgnoreCase)),
                    slowest = copy.OrderByDescending(x => x.Ms).Take(5).Select(x => new { url = x.Url.Length > 140 ? x.Url[..140] : x.Url, ms = (long)x.Ms, x.Bytes }),
                };
                return ms;
            }

            for (var i = 0; i < Repeats; i++)
            {
                // Cold browser load: a fresh context (no cache, no WASM) until Testoversikt shows its figures.
                var cold = await host.NewContextAsync();
                try
                {
                    var cs = await TestOverviewBrowserSession.OpenAsync(host, cold);
                    await MeasureAsync("cold-load-testoversikt", cs.Page, async () =>
                    {
                        await cs.Page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 180000 });
                        await cs.WaitForFiguresAsync();
                    });
                }
                finally { await cold.CloseAsync(); }

                // Warm reload of the same page (cached WASM).
                await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                await s.WaitForFiguresAsync();
                await MeasureAsync("warm-reload-testoversikt", page, async () =>
                {
                    await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await s.WaitForFiguresAsync();
                });

                // In-app navigation to Testplaner until the plan rows are listed.
                await MeasureAsync("navigate-testplaner", page, async () =>
                {
                    await page.Locator("a[href$='manual-testing/plans']").First.ClickAsync();
                    await page.Locator($"[data-testid=mt-plan][data-plan='{technical.Id}']").WaitForAsync(new() { Timeout = 180000 });
                });

                // Opening an existing plan from its row until the first case is listed.
                await MeasureAsync("open-plan", page, async () =>
                {
                    await page.Locator($"[data-testid=mt-plan][data-plan='{technical.Id}'] [data-testid=mt-plan-open]").ClickAsync();
                    await page.GetByTestId("mtp-case").First.WaitForAsync(new() { Timeout = 180000 });
                });

                // Selecting a case until its editor shows.
                await MeasureAsync("select-case", page, async () =>
                {
                    await page.GetByTestId("mtp-case").Nth(i).ClickAsync();
                    await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 120000 });
                });

                // Switching to the other plan in the plan selector until its cases are listed.
                var target = i % 2 == 0 ? manual.Id : technical.Id;
                await MeasureAsync("switch-plan", page, async () =>
                {
                    await page.GetByTestId("mtp-plan-select").SelectOptionAsync(target.ToString());
                    await Assertions.Expect(page.GetByTestId("mtp-plan-select")).ToHaveValueAsync(target.ToString(), new() { Timeout = 60000 });
                    await page.GetByTestId("mtp-case").First.WaitForAsync(new() { Timeout = 180000 });
                });

                // Back to Finn og forstå until its list is ready.
                await MeasureAsync("return-finn-og-forsta", page, async () =>
                {
                    await page.Locator("a[href$='manual-testing/discover']").First.ClickAsync();
                    await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 240000 });
                    await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
                    await page.GetByTestId("mtd-search").WaitForAsync(new() { Timeout = 120000 });
                });
            }

            evidence["median-ms"] = samples.ToDictionary(x => x.Key, x => x.Value.OrderBy(v => v).ElementAt(x.Value.Count / 2));
            evidence["samples-ms"] = samples;
            evidence["requests"] = requests;
            failed = false;
            samples.Should().NotBeEmpty();
        }
        finally
        {
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "closure-performance.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "closure-performance", failed);
        }
    }
}
