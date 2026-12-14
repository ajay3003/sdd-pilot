using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11: the technical tester's main path on REAL data. Opt-in: BIRKNEXT_M2LB_MANUAL_ARCHIVE (M2LB ZIP) and BIRKNEXT_M2LB_COMPONENT_ARCHIVES
/// (M2LB.Common). Import M2LB + components through Project Sources → switch the workspace to Technical Testing → Teknisk testoversikt (next action,
/// no horizontal scroll at 390 px) → Finn og forstå (four areas, coverage, area filter keeps the stage, «Modul» lists M2LB's modules) → Planlegg og
/// klargjør (a new technical testplan, a scenario added and prepared as a test case, readiness checklist, specialist link) → Testplaner: a seeded
/// plan and the new one run (result per case), a new test round, the Testrapport shows the recorded results, a reload keeps them.
/// Report: AIAssisted\docs\testing\technical-testing-journeys\A-import-to-run.md.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class TechnicalTestingRealM2lbJourneyTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly string[] Areas = ["frontend", "api", "integration", "performance"];
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private static readonly Dictionary<string, string> Headers = new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-tt-m2lb-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<string> _pageErrors = [];

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private void Log(string line) => output.WriteLine("[TT-A] " + line);

    private async Task StepDoneAsync(IPage page, string shot)
    {
        await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, shot), FullPage = true });
        Log($"screenshot {shot} · url {page.Url} · page errors so far {_pageErrors.Count}");
        _pageErrors.Should().BeEmpty($"no page errors up to {shot}");
    }

    private static Task StageReadyAsync(IPage page, string stage) =>
        page.Locator($"[data-testid=tts][data-stage={stage}][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

    private static Task<string[]> AreasAsync(IPage page) =>
        page.GetByTestId("tt-area").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-area'))");

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Technical_tester_imports_real_M2LB_discovers_plans_runs_and_reports()
    {
        var archive = Environment.GetEnvironmentVariable(RealM2lbManualTestingTests.ArchiveVariable)!;
        var components = Environment.GetEnvironmentVariable(RealM2lbProjectSourcesTests.ComponentsVariable)!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        File.Exists(archive).Should().BeTrue();
        components.Should().OnlyContain(c => File.Exists(c));
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(Shots);
        File.Copy(archive, Path.Combine(_folder, "M2LB.zip"));
        var componentNames = new List<string>();
        foreach (var c in components)
        {
            var name = Regex.Replace(Path.GetFileNameWithoutExtension(c), @"\s*\(\d+\)$", "");
            componentNames.Add(name);
            File.Copy(c, Path.Combine(_folder, name + ".zip"));
        }

        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.PageError += (_, error) => _pageErrors.Add(error);
        var step = "start";
        try
        {
            // ---- Step 1: import M2LB + components through Project Sources (as RealM2lbProjectSourcesTests). ----
            step = "1-import";
            var definition = new
            {
                project = new
                {
                    key = "m2lb", projectName = "M2LB", folder = _folder,
                    sources = new object[] { new { name = "M2LB", kind = "Project", zipFile = "M2LB.zip", roles = new[] { "PrimaryApplicationSource" }, specFormat = "SpecKit" } }
                        .Concat(componentNames.Select(n => (object)new { name = n, kind = "Component", zipFile = n + ".zip", roles = new[] { "SupportingSource" }, specFormat = "SpecKit" })).ToArray(),
                },
            };
            var saved = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/project-sources/m2lb", new()
            {
                DataString = JsonSerializer.Serialize(definition), Headers = new Dictionary<string, string>(Headers) { ["Content-Type"] = "application/json" },
            });
            saved.Ok.Should().BeTrue(await saved.TextAsync());
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("pi-header-folder").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync("m2lb");
            // M2LB is preselected on a fresh database; when M2LB is already the current import (an earlier test), the tester chooses it.
            var projectChip = page.Locator("[data-testid=psi-chip][data-file='M2LB.zip']");
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
            if (await projectChip.GetAttributeAsync("aria-pressed") != "true") { Log("M2LB.zip was not preselected: chosen by the tester."); await projectChip.ClickAsync(); }
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 30000 });
            await page.Locator("[data-testid=psi-tabs] [data-key=Component]").ClickAsync();
            foreach (var n in componentNames)
            {
                var chip = page.Locator($"[data-testid=psi-chip][data-file='{n}.zip']");
                await Assertions.Expect(chip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
                if (await chip.GetAttributeAsync("aria-pressed") != "true") await chip.ClickAsync();
            }
            await page.GetByTestId("psi-import").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 1200000 });
            var states = await page.GetByTestId("psi-queue-item").EvaluateAllAsync<string[]>("is => is.map(i => i.dataset.file + '=' + i.dataset.state)");
            Log("Import queue: " + string.Join(" | ", states));
            states.Should().HaveCount(1 + componentNames.Count);
            states[0].Should().StartWith("M2LB.zip=");
            states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=ImportedWithNotes") || s.EndsWith("=AlreadyImported"), "imported (a real ZIP may carry notes, 2026-12-13 status honesty) or already imported");
            await page.GetByTestId("psi-close").ClickAsync();
            await RealM2lbImport.MakeCurrentAsync(page);
            await RealM2lbImport.UseAsAnalysisBaselineAsync(page); // another class may have imported another version of M2LB as the current one
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("pi-current-application")).ToContainTextAsync("M2LB", new() { Timeout = 120000 });
            Log("Current application: " + (await page.GetByTestId("pi-current-application").InnerTextAsync()).Replace('\n', ' '));
            await StepDoneAsync(page, "tt-a-1-import.png");

            // ---- Step 2: switch the workspace to Technical Testing; Teknisk testoversikt. ----
            step = "2-overview";
            var view = page.GetByTestId("nav-workspace-view");
            await view.WaitForAsync(new() { Timeout = 120000 });
            await view.SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
            await Assertions.Expect(view.Locator("option:checked")).ToHaveTextAsync("Technical Testing", new() { Timeout = 60000 });
            var navLink = page.Locator("#nav-groups a.nav-link[href='technical-testing']");
            if (await navLink.CountAsync() > 0) { await navLink.First.ClickAsync(); Log("Opened Teknisk testoversikt from the sidebar."); }
            else { await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded }); Log("No sidebar link «technical-testing»: opened by address."); }
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing$"), new() { Timeout = 60000 });
            // A multi-module project: the overview asks for a module first («Velg modul»), as a tester would choose one.
            var overviewModule = page.GetByTestId("ssp-module");
            await overviewModule.WaitForAsync(new() { Timeout = 240000 });
            var overviewOptions = await overviewModule.Locator("option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent.trim()])");
            Log($"Overview «Modul» ({overviewOptions.Length} options): " + string.Join(" | ", overviewOptions.Select(o => o[1])));
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "tt-a-2-overview-choose-module.png"), FullPage = true });
            await overviewModule.SelectOptionAsync(overviewOptions.First(o => o[1].Contains("SkoleService"))[0]);
            await SyntheticProjects.ChooseSpecificationAsync(page);
            await page.Locator("[data-testid=ttd-next-action], [data-testid=ttd-error], [data-testid=ttd-no-discovery]").First.WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("ttd-next-action")).ToBeVisibleAsync(new() { Timeout = 240000 });
            Log("Next action: " + (await page.GetByTestId("ttd-next-action").InnerTextAsync()).Replace('\n', ' '));
            // 2026-12-12 (final hardening, coverage gap): an overview figure is CLICKED on real data (before, only the synthetic project was used and
            // it fell back to opening ?work= by address). The figure's number is the size of the work list it opens, in the same scope.
            var figure = page.Locator("a[data-testid=ttd-primary-open][href*='work=']").First;
            await Assertions.Expect(figure).ToBeVisibleAsync(new() { Timeout = 120000 });
            var figureHref = (await figure.GetAttributeAsync("href"))!;
            var figureValue = int.Parse((await figure.InnerTextAsync()).Trim());
            var work = Uri.UnescapeDataString(Regex.Match(figureHref, "work=([^&#]+)").Groups[1].Value);
            await figure.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing/discover\\?work="), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            var workList = page.Locator($"[data-testid=twl][data-work='{work}']");
            await Assertions.Expect(workList).ToHaveCountAsync(1, new() { Timeout = 120000 });
            await Assertions.Expect(workList.GetByTestId("twl-total")).ToHaveAttributeAsync("data-total", figureValue.ToString(), new() { Timeout = 240000 });
            (await workList.GetByTestId("twl-item").CountAsync()).Should().BeGreaterThan(0, "the figure opens the work behind it");
            Log($"Overview figure {figureValue} ({figureHref}) → work list «{(await workList.GetByTestId("twl-total").InnerTextAsync()).Replace('\n', ' ')}», {await workList.GetByTestId("twl-item").CountAsync()} items");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "tt-a-2-figure-work-list.png"), FullPage = true });
            await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("ttd-next-action")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await page.SetViewportSizeAsync(390, 844);
            var noScroll = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth + 1");
            Log($"390 px: scrollWidth {await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")} · no horizontal scroll {noScroll}");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "tt-a-2-overview-390.png"), FullPage = true });
            noScroll.Should().BeTrue("no horizontal scroll at 390 px");
            await page.SetViewportSizeAsync(1440, 900);
            await StepDoneAsync(page, "tt-a-2-overview.png");

            // ---- Step 3: Finn og forstå. ----
            step = "3-discover";
            await page.Locator("[data-testid=twh-stage][data-stage=discover]").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing/discover$"), new() { Timeout = 60000 });
            await StageReadyAsync(page, "assess");
            await Assertions.Expect(page.GetByTestId("twh-title")).ToHaveTextAsync("Finn og forstå");
            await page.GetByTestId("tts-summary").ClickAsync();
            (await AreasAsync(page)).Should().Equal(Areas);
            await Assertions.Expect(page.GetByTestId("tt-coverage")).ToHaveCountAsync(4);
            // 2026-12-12 (final hardening, A-1): with SkoleService and its specification chosen, «Hva finnes» counts the module's technical work
            // (contract operations cite contract files, never the specification) — before, every area said «Ingenting funnet i kilden».
            var apiFound = page.Locator("[data-testid=tt-area][data-area=api] [data-testid=tt-found-item]");
            await Assertions.Expect(apiFound.First).ToBeVisibleAsync(new() { Timeout = 240000 });
            Log("API found: " + string.Join(" | ", await apiFound.AllInnerTextsAsync()));
            await Assertions.Expect(page.Locator("[data-testid=tt-area][data-area=performance] [data-testid=tt-found-not-counted]")).ToBeVisibleAsync(new() { Timeout = 60000 });
            Log("Coverage: " + string.Join(" | ", (await page.GetByTestId("tt-coverage").AllInnerTextsAsync()).Select(t => t.Replace('\n', ' '))));
            var module = page.GetByTestId("ssp-module");
            await Assertions.Expect(module).ToBeVisibleAsync(new() { Timeout = 300000 });
            var options = await module.Locator("option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent.trim()])");
            Log("Modul: " + string.Join(" | ", options.Select(o => $"{o[1]} [{o[0]}]")));
            var real = options.Where(o => o[0] is { Length: > 0 } v && !v.StartsWith('(')).ToList();
            real.Count.Should().BeGreaterThanOrEqualTo(6, "M2LB's services each have their specifications");
            foreach (var service in new[] { "SkoleService", "AutorisasjonService", "Frontend" })
                real.Should().Contain(o => o[1].Contains(service), $"{service} is one of M2LB's modules");
            await StepDoneAsync(page, "tt-a-3-discover.png");
            await page.Locator("[data-testid=tt-filter-area][data-area=api]").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing/discover\\?area=api$"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await StageReadyAsync(page, "assess");
            (await AreasAsync(page)).Should().Equal(["api"]);
            await StepDoneAsync(page, "tt-a-3-discover-area-api.png");

            // ---- Step 4: Planlegg og klargjør — a new technical testplan, a real scenario added and prepared as a test case. ----
            step = "4-plan";
            var planName = "PW TT M2LB " + DateTime.Now.ToString("HHmmss");
            var planId = await NewTechnicalPlanAsync(page, planName);
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            var skole = (await page.Locator("[data-testid=ssp-module] option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent.trim()])"))
                .First(o => o[1].Contains("SkoleService"));
            await page.GetByTestId("ssp-module").SelectOptionAsync(skole[0]);
            await SyntheticProjects.ChooseSpecificationAsync(page);
            await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 300000 });
            // A parameter change can start discovery just after the page briefly reports idle; the visible
            // count is rendered only when the selected module/specification's scenario fetch has completed.
            await Assertions.Expect(page.GetByTestId("mtd-visible")).ToBeVisibleAsync(new() { Timeout = 300000 });
            Log($"Technical scenarios ({skole[1]}): " + await page.GetByTestId("mtd-visible").InnerTextAsync());
            await page.Locator("[data-testid=mtd-kind-view-option][data-view=All]").ClickAsync();
            Log("All scenarios: " + await page.GetByTestId("mtd-visible").InnerTextAsync());
            await page.GetByTestId("mtd-story").First.WaitForAsync(new() { Timeout = 240000 });
            var firstScenario = page.GetByTestId("mtd-scenario").First;
            if (!await firstScenario.IsVisibleAsync()) await page.GetByTestId("mtd-story").First.ClickAsync();
            if (!await firstScenario.IsVisibleAsync() && await page.GetByTestId("mtd-groups-expand").CountAsync() > 0) await page.GetByTestId("mtd-groups-expand").ClickAsync();
            await firstScenario.WaitForAsync(new() { Timeout = 120000 });
            var scenarioText = (await firstScenario.InnerTextAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
            Log($"Scenario chosen: «{scenarioText}» (id {await firstScenario.GetAttributeAsync("data-id")})");
            await firstScenario.GetByTestId("mtd-select").CheckAsync();
            await page.GetByTestId("mtd-add-plan").SelectOptionAsync(planId);
            await page.GetByTestId("mtd-add-to-plan").ClickAsync();
            await Assertions.Expect(page.GetByTestId("asp-dialog")).ToBeVisibleAsync(new() { Timeout = 30000 });
            await page.GetByTestId("asp-add").ClickAsync();
            await Assertions.Expect(page.GetByTestId("asp-notice")).ToContainTextAsync("lagt til", new() { Timeout = 60000 });
            Log("Add: " + await page.GetByTestId("asp-notice").InnerTextAsync());
            await page.GetByTestId("asp-close").ClickAsync();
            await StepDoneAsync(page, "tt-a-4-scenario-added.png");

            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan?draft={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            var planned = page.GetByTestId("mtp-planned-item").First;
            await Assertions.Expect(planned).ToBeVisibleAsync(new() { Timeout = 60000 });
            await planned.GetByTestId("mtp-planned-prepare").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Testtilfellet er forberedt", new() { Timeout = 60000 });
            var caseTitle = "PW TT Kall SkoleService";
            await (await FieldAsync(page, "title")).First.FillAsync(caseTitle);
            var editor = page.GetByTestId("mtp-editor");
            if (await editor.GetByTestId("mtp-step").CountAsync() == 0) await editor.GetByTestId("mtp-step-add").ClickAsync();
            await (await FieldAsync(page, "step-action")).First.FillAsync("Kall endepunktet med gyldig token");
            await (await FieldAsync(page, "step-expected")).First.FillAsync("Svaret er 200 med forventet innhold");
            if (await (await FieldAsync(page, "expected")).CountAsync() > 0) await (await FieldAsync(page, "expected")).First.FillAsync("Svaret er 200 med forventet innhold");
            await page.GetByTestId("mtp-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Lagret", new() { Timeout = 60000 });
            await StatusAsync(page, "mtp-ready", "UnderReview");
            await StatusAsync(page, "mtp-approve", "Accepted");
            await Assertions.Expect(page.GetByTestId("mtp-status")).ToContainTextAsync("Godkjent for kjøring");
            await StepDoneAsync(page, "tt-a-4-case-approved.png");

            // Readiness checklist per area and a specialist link (the stage panel on Planlegg og klargjør).
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan?area=api", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await StageReadyAsync(page, "configure");
            await Assertions.Expect(page.Locator("[data-testid=tt-check][data-check=binding]")).ToHaveCountAsync(1);
            Log("Readiness (api): " + (await page.GetByTestId("tt-readiness").AllInnerTextsAsync()).FirstOrDefault()?.Replace('\n', ' '));
            Log("Checks (api): " + string.Join(" | ", await page.GetByTestId("tt-check").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('data-check') + ': ' + e.textContent.trim().replace(/\\s+/g, ' '))")));
            var specialist = page.Locator("[data-testid=tt-area-link][href='api-quality-review']");
            await Assertions.Expect(specialist).ToHaveCountAsync(1);
            await StepDoneAsync(page, "tt-a-4-readiness-api.png");
            await specialist.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("/api-quality-review$"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await page.GoBackAsync();
            await StageReadyAsync(page, "configure");
            page.Url.Should().EndWith("technical-testing/plan?area=api");
            foreach (var area in new[] { "frontend", "integration", "performance" })
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan?area={area}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await StageReadyAsync(page, "configure");
                (await AreasAsync(page)).Should().Equal([area]);
                var checks = await page.GetByTestId("tt-check").CountAsync();
                Log($"Readiness ({area}): {(await page.GetByTestId("tt-readiness").AllInnerTextsAsync()).FirstOrDefault()?.Replace('\n', ' ')} · {checks} checks · links {string.Join(",", await page.GetByTestId("tt-area-link").EvaluateAllAsync<string[]>("els => els.map(e => e.getAttribute('href'))"))}");
                checks.Should().BeGreaterThan(0, $"{area} has a readiness checklist");
            }
            await StepDoneAsync(page, "tt-a-4-readiness-performance.png");

            // ---- Step 5: Testplaner → run the seeded plan and the new plan, Testrapport, reload. ----
            step = "5-plans";
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            // The list is progressively revealed in batches; find the seeded M2LB plan across the full list.
            var seeded = page.Locator("[data-testid=mt-plan]", new() { HasText = "Skolenærvær – API-kall ende til ende" }).First;
            for (var batch = 0; batch < 20 && await seeded.CountAsync() == 0; batch++)
            {
                var more = page.GetByTestId("mt-plans-more");
                await Assertions.Expect(more).ToBeVisibleAsync(new() { Timeout = 30000 });
                await more.ClickAsync();
            }
            await Assertions.Expect(seeded).ToBeVisibleAsync(new() { Timeout = 300000 });
            var planRows = await page.GetByTestId("mt-plan").EvaluateAllAsync<string[]>("els => els.map(e => (e.querySelector('.msb-plan-name')?.textContent ?? '').trim() + ' — ' + (e.querySelector('[data-testid=mt-plan-facts]')?.textContent ?? '').trim())");
            Log($"Technical plans ({planRows.Length}): " + string.Join(" | ", planRows));
            await Assertions.Expect(page.Locator($"[data-testid=mt-plan][data-plan='{planId}']")).ToBeVisibleAsync();
            await StepDoneAsync(page, "tt-a-5-plans.png");
            var seededId = (await seeded.GetAttributeAsync("data-plan"))!;

            // 5a. The seeded plan: open it, then run its first case.
            await seeded.GetByTestId("mt-plan-open").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex($"technical-testing/plan\\?draft={seededId}"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await StepDoneAsync(page, "tt-a-5a-seeded-plan.png");
            await BindActiveEnvironmentAsync(page, seededId);
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={seededId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtx-summary]").WaitForAsync(new() { Timeout = 240000 });
            Log("Seeded plan counts: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
            var seededRow = page.GetByTestId("mtx-row").First;
            await seededRow.GetByTestId("mtx-row-open").ClickAsync();
            var seededCase = seededRow.GetByTestId("mtx-case").First;
            var seededTitle = await seededCase.CountAsync() > 0 ? await seededCase.GetByTestId("mtx-case-title").InnerTextAsync() : await seededRow.Locator(".mtx-title").InnerTextAsync();
            Log($"Seeded plan: running «{seededTitle}»");
            var seededScope = await seededCase.CountAsync() > 0 ? seededCase : seededRow;
            await seededScope.Locator("[data-testid=mtx-choice][data-status=Failed]").First.Locator("xpath=..").ClickAsync();
            await seededScope.GetByTestId("mtx-comment").First.FillAsync("Feilet i Playwright-reisen (TT-A)");
            await seededScope.GetByTestId("mtx-save").First.ClickAsync();
            try { await Assertions.Expect(seededScope).ToHaveAttributeAsync("data-status", "Failed", new() { Timeout = 60000 }); }
            catch (PlaywrightException) { Log("Seeded save refused: " + string.Join(" | ", await page.GetByTestId("mtx-error").AllInnerTextsAsync())); throw; }
            Log("Seeded plan after run: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
            await StepDoneAsync(page, "tt-a-5a-seeded-run.png");

            // 5b. The new plan: the approved case passes.
            await BindActiveEnvironmentAsync(page, planId);
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await page.Locator($"[data-testid=mt-plan][data-plan='{planId}'] [data-testid=mt-plan-execute]").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex($"plan-execution\\?plan={planId}"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
            await page.Locator("[data-testid=mtx-summary]").WaitForAsync(new() { Timeout = 240000 });
            var row = page.GetByTestId("mtx-row").First;
            await row.GetByTestId("mtx-row-open").ClickAsync();
            var runCase = page.Locator("[data-testid=mtx-case]", new() { HasText = caseTitle }).First;
            await runCase.Locator("[data-testid=mtx-choice][data-status=Passed]").Locator("xpath=..").ClickAsync();
            await runCase.GetByTestId("mtx-comment").FillAsync("Bestått i Playwright-reisen (TT-A)");
            await runCase.GetByTestId("mtx-save").ClickAsync();
            try { await Assertions.Expect(runCase).ToHaveAttributeAsync("data-status", "Passed", new() { Timeout = 60000 }); }
            catch (PlaywrightException) { Log("Save refused: " + string.Join(" | ", await page.GetByTestId("mtx-error").AllInnerTextsAsync())); throw; }
            var counts = await page.GetByTestId("mtx-counts").InnerTextAsync();
            Log("New plan after run: " + counts + " · " + await page.GetByTestId("mtx-executed").InnerTextAsync());
            counts.Should().Contain("1 bestått");
            await StepDoneAsync(page, "tt-a-5b-new-plan-run.png");

            // Reload keeps the result.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtx-summary]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("1 bestått", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtx-row").First).ToHaveAttributeAsync("data-status", "Passed");

            // 5c. Testrapport for round 1 shows the recorded result.
            await page.GetByTestId("mtx-report-link").ClickAsync();
            await page.GetByTestId("mtr-body").WaitForAsync(new() { Timeout = 120000 });
            var reportText = await page.GetByTestId("mtr-body").InnerTextAsync();
            // 2026-12-12 (final hardening, A-1): «Miljø» tells the project's testmiljø from how the result came about — a manually registered
            // result is never presented as a test BirkNext ran in QA, and «Ikke oppgitt» is gone when QA is bound to the project.
            reportText.Should().Contain("Testmiljø knyttet til prosjektet:").And.Contain("registrert manuelt").And.NotContain("Ikke oppgitt").And.NotContain("kjørt i QA");
            Log("Report (first 600): " + reportText[..Math.Min(600, reportText.Length)].Replace('\n', ' '));
            reportText.Should().Contain(caseTitle);
            reportText.Should().Contain("Bestått");
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("mtr-download-json").ClickAsync());
            var file = Path.Combine(Path.GetTempPath(), "tt-a-" + download.SuggestedFilename);
            await download.SaveAsAsync(file);
            using (var report = JsonDocument.Parse(await File.ReadAllTextAsync(file)))
            {
                var results = report.RootElement.GetProperty("resultater").EnumerateArray().ToList();
                Log($"Report JSON {download.SuggestedFilename}: {results.Count} results: " + string.Join(" | ", results.Select(r => r.GetProperty("testtilfelle").GetString() + "=" + r.GetProperty("resultatKode").GetString())));
                results.Should().Contain(r => r.GetProperty("testtilfelle").GetString()!.Contains(caseTitle) && r.GetProperty("resultatKode").GetString() == "Passed");
            }
            await StepDoneAsync(page, "tt-a-5c-report.png");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mtr-body").WaitForAsync(new() { Timeout = 120000 });
            (await page.GetByTestId("mtr-body").InnerTextAsync()).Should().Contain(caseTitle, "the report is the same after a reload");

            // 5d. A new test round: every case «Ikke kjørt» again, round 1 kept.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtx-summary]").WaitForAsync(new() { Timeout = 240000 });
            await page.GetByTestId("mtx-new-round").ClickAsync();
            await page.GetByTestId("mtx-round-name").FillAsync("PW runde 2");
            await page.GetByTestId("mtx-round-start").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtx-round")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("0 bestått", new() { Timeout = 60000 });
            Log("Round 2: " + await page.GetByTestId("mtx-counts").InnerTextAsync() + " · rounds: " + string.Join(" | ", await page.Locator("[data-testid=mtx-round] option").AllInnerTextsAsync()));
            await page.GetByTestId("mtx-round").SelectOptionAsync("1");
            await Assertions.Expect(page.GetByTestId("mtx-earlier-round")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("1 bestått", new() { Timeout = 60000 });
            await StepDoneAsync(page, "tt-a-5d-rounds.png");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtx-summary]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("mtx-round")).ToBeVisibleAsync(new() { Timeout = 60000 });
            Log("After reload: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
            await StepDoneAsync(page, "tt-a-5e-reload.png");

            // The plans list shows the runs.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            // 2026-12-12 (final hardening, A-1): the seeded plan's row shows its run (1 case Feilet), counted per scenario, after the overview loads.
            await page.Locator("[data-overview-loaded=true]").First.WaitForAsync(new() { Timeout = 240000 });
            var seededChip = page.Locator($"[data-testid=mt-plan][data-plan='{seededId}'] [data-testid=mt-plan-run]");
            await Assertions.Expect(seededChip).ToContainTextAsync(new Regex(@"Kjørt 1 av \d+ scenarioer"), new() { Timeout = 120000 });
            await Assertions.Expect(seededChip).ToContainTextAsync("1 feilet");
            Log("Seeded row run chip: " + await seededChip.InnerTextAsync());
            await StepDoneAsync(page, "tt-a-5f-plans-after.png");
            _pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "tt-a-failure.png"), FullPage = true });
            Log($"FAILED in step {step} at {page.Url} · page errors: {string.Join(" | ", _pageErrors)}");
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    /// <summary>Technical Testing → Testplaner → «+ Ny testplan» (as CoreTesterJourneyWorkflowTests).</summary>
    private async Task<string> NewTechnicalPlanAsync(IPage page, string name)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("ttp-new-open-form").ClickAsync(new() { Timeout = 240000 });
        await page.GetByTestId("ttp-new-name").FillAsync(name);
        await page.GetByTestId("ttp-new-create").ClickAsync();
        var done = page.GetByTestId("ttp-new-done");
        await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
        var href = await done.GetByTestId("ttp-new-plan-link").GetAttributeAsync("href");
        var id = Regex.Match(href!, @"draft=([^&]+)").Groups[1].Value;
        await Assertions.Expect(page.Locator($"[data-testid=mt-plan][data-plan='{id}']")).ToBeVisibleAsync(new() { Timeout = 60000 });
        Log($"New technical plan «{name}» = {id}");
        return id;
    }

    /// <summary>Binds the active Target Environment to the plan's imported source version (as CoreTesterJourneyWorkflowTests).</summary>
    private async Task BindActiveEnvironmentAsync(IPage page, string planId)
    {
        var settings = await page.EvaluateAsync<string?>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
        if (settings is null) { Log("No saved environments: nothing to bind."); return; }
        var root = JsonDocument.Parse(settings).RootElement;
        if (!root.TryGetProperty("activeProfileId", out var active) || active.GetString() is not { Length: > 0 } environmentId) { Log("No active environment: nothing to bind."); return; }
        var name = root.TryGetProperty("profiles", out var profiles)
            ? profiles.EnumerateArray().Where(p => p.GetProperty("id").GetString() == environmentId).Select(p => p.TryGetProperty("name", out var n) ? n.GetString() : null).FirstOrDefault()
            : null;
        var draft = await _fixture.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/test-plan-suggestions/drafts/{planId}", new() { Headers = Headers });
        draft.Ok.Should().BeTrue($"the plan is readable ({draft.Status})");
        var projectKey = JsonDocument.Parse(await draft.TextAsync()).RootElement.GetProperty("projectKey").GetString();
        if (projectKey is null || !projectKey.StartsWith("import:", StringComparison.Ordinal)) { Log($"Plan project {projectKey}: no import to bind."); return; }
        var bind = await _fixture.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/test-environment-bindings/{environmentId}",
            new() { Headers = Headers, DataObject = new { environmentName = name ?? environmentId, importId = projectKey["import:".Length..] } });
        var answer = await bind.TextAsync();
        bind.Ok.Should().BeTrue($"binding {environmentId} answered {bind.Status}: {answer[..Math.Min(answer.Length, 300)]}");
        Log($"Bound {name ?? environmentId} to {projectKey}.");
    }

    private static async Task<ILocator> FieldAsync(IPage page, string name)
    {
        var original = page.GetByTestId("mtp-editor").GetByTestId($"mtp-{name}");
        return await original.CountAsync() > 0 ? original : page.GetByTestId("mtp-editor").GetByTestId($"mtp-tr-{name}");
    }

    private static async Task StatusAsync(IPage page, string testId, string? expectState)
    {
        var button = page.GetByTestId(testId);
        if (await button.CountAsync() == 0 || !await button.First.IsVisibleAsync())
        {
            await page.GetByTestId("mtp-status").ClickAsync();
            await page.GetByTestId("mtp-status-menu").WaitForAsync(new() { Timeout = 10000 });
        }
        await page.GetByTestId(testId).First.ClickAsync();
        if (await page.GetByTestId("mtp-approve-anyway").CountAsync() > 0) await page.GetByTestId("mtp-approve-anyway").ClickAsync();
        if (expectState is not null)
            await Assertions.Expect(page.GetByTestId("mtp-status")).ToHaveAttributeAsync("data-state", expectState, new() { Timeout = 30000 });
    }
}
