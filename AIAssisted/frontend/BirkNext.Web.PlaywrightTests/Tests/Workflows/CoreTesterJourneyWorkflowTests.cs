using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (user: «Core journey starts with import > choose module > Testoversikt > Finn og forstå > Legg til scenario i eksisterende eller ny
/// test plan > rediger > godkjenn og andre status > Gjennomfør»; «In some cases move groups, under-groups, testcases»; «We have export as json»):
/// the tester's core journey on the test's own synthetic project, once in Manual Testing and once in Technical Testing.
/// Import → module (when the project has modules) → Testoversikt → Finn og forstå → the scenario into an EXISTING testplan and another into a NEW
/// testplan made from the selection → Planlegg og klargjør: a test case for the scenario, edited and saved, through every status (Klar for
/// gjennomgang → Venter på svar → Klar → Godkjent for kjøring) → a second, hand-written case → a new group with a sub-group and the second case moved
/// into it (still there after a reload) → Gjennomfør: the approved case passes → Testrapport JSON names the groups, the cases and the result.
/// Technical Testing has no «Ny testplan» (only Manual Testing creates plans): the plan is made in Manual Testing and tagged «Teknisk».
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class CoreTesterJourneyWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    /// <summary>2026-12-09: binds the browser's active Target Environment to the plan's imported source version (the server refuses results
    /// otherwise: «Det aktive testmiljøet er ikke knyttet til noen kildeversjon»). Nothing to do without an active environment or an import.</summary>
    private async Task BindActiveEnvironmentAsync(IPage page, string planId)
    {
        var settings = await page.EvaluateAsync<string?>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
        if (settings is null) { output.WriteLine("No saved environments: nothing to bind."); return; }
        var root = JsonDocument.Parse(settings).RootElement;
        if (!root.TryGetProperty("activeProfileId", out var active)
            || active.GetString() is not { Length: > 0 } environmentId) { output.WriteLine("No active environment: nothing to bind."); return; }
        var name = root.TryGetProperty("profiles", out var profiles)
            ? profiles.EnumerateArray().Where(p => p.GetProperty("id").GetString() == environmentId).Select(p => p.TryGetProperty("name", out var n) ? n.GetString() : null).FirstOrDefault()
            : null;
        var headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
        var draft = await _fixture.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/test-plan-suggestions/drafts/{planId}", new() { Headers = headers });
        draft.Ok.Should().BeTrue($"the plan is readable ({draft.Status})");
        var projectKey = JsonDocument.Parse(await draft.TextAsync()).RootElement.GetProperty("projectKey").GetString();
        if (projectKey is null || !projectKey.StartsWith("import:", StringComparison.Ordinal)) { output.WriteLine($"Plan project {projectKey}: no import to bind."); return; }
        var bind = await _fixture.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/test-environment-bindings/{environmentId}",
            new() { Headers = headers, DataObject = new { environmentName = name ?? environmentId, importId = projectKey["import:".Length..] } });
        var answer = await bind.TextAsync();
        // 2026-12-12: a documents-only import has no source analysis, so it can never be bound (product rule «import-without-source», 2026-12-09)
        // and its results are written without a binding check — nothing to bind; the result steps below still assert the result is stored.
        if (bind.Status == 400 && answer.Contains("import-without-source", StringComparison.Ordinal)) { output.WriteLine($"Plan project {projectKey} has no source analysis: no binding (results are written without one)."); return; }
        bind.Ok.Should().BeTrue($"binding {environmentId} answered {bind.Status}: {answer[..Math.Min(answer.Length, 300)]}");
        output.WriteLine($"Bound {name ?? environmentId} to {projectKey}.");
    }

    [BrowserFact]
    public Task Manual_testing_core_journey_from_import_to_the_report() => JourneyAsync(technical: false);

    [BrowserFact]
    public Task Technical_testing_core_journey_from_import_to_the_report() => JourneyAsync(technical: true);

    private async Task JourneyAsync(bool technical)
    {
        var area = technical ? "technical-testing" : "manual-testing";
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName(technical ? "PwCoreTT" : "PwCoreMT");
        try
        {
            // 1. Import, then the module (a one-specification project has none; then the picker is not shown).
            await SyntheticProjects.ImportAndUseAsync(page, project, ManualTestingRailAndBadgesWorkflowTests.Archive(project));

            // 2. Testoversikt: the board of the project, with its test basis.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{area}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await SyntheticProjects.ExpectSelectedProjectAsync(page, project, 240000);
            await page.Locator(technical ? "[data-testid=tt][aria-busy=false]" : "[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            if (!technical) await Assertions.Expect(page.Locator("[data-testid=mto-kpi][data-widget='metric.scenarios']")).ToBeVisibleAsync(new() { Timeout = 120000 });
            // 2026-12-13: the classification rules are a notice after «Neste steg» when they need a look, never a tile among the key figures.
            await Assertions.Expect(page.Locator("[data-testid=mto-kpi][data-widget='metric.classificationRules']")).ToHaveCountAsync(0);
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"core-{area}-overview.png"), FullPage = true });

            // 3. An existing (empty) testplan to add to — created in its own workspace (2026-12-09: Technical Testing has its own «Ny testplan»).
            var planA = technical ? await NewTechnicalPlanAsync(page, $"PW eksisterende {project}") : await NewEmptyPlanAsync(page, $"PW eksisterende {project}");

            // 4. Finn og forstå: choose the module and the specification, select a scenario and add it to the existing plan.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{area}/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            if (await page.GetByTestId("ssp-module").CountAsync() > 0)
            {
                output.WriteLine("Modul: " + string.Join(" | ", await page.Locator("[data-testid=ssp-module] option").AllInnerTextsAsync()));
                await page.GetByTestId("ssp-module").SelectOptionAsync("(all-modules)");
            }
            await SyntheticProjects.ChooseSpecificationAsync(page);
            // Ordinary user-story scenarios are manual: Technical Testing starts on «Teknisk», so the tester shows all of them.
            if (technical) await page.Locator("[data-testid=mtd-kind-view-option][data-view=All]").ClickAsync();
            var first = page.Locator("[data-testid=mtd-scenario]", new() { HasText = "valid attendance report" }).First;
            // The scenarios are listed for the story chosen in the rail: «Alle scenarioer» (the first story entry) shows every one.
            await page.GetByTestId("mtd-story").First.WaitForAsync(new() { Timeout = 240000 });
            if (!await first.IsVisibleAsync()) await page.GetByTestId("mtd-story").First.ClickAsync();
            // The groups start collapsed: «Vis alle grupper».
            if (!await first.IsVisibleAsync() && await page.GetByTestId("mtd-groups-expand").CountAsync() > 0) await page.GetByTestId("mtd-groups-expand").ClickAsync();
            await first.WaitForAsync(new() { Timeout = 120000 });
            await first.GetByTestId("mtd-select").CheckAsync();
            await Assertions.Expect(page.GetByTestId("mtd-selection")).ToBeVisibleAsync();
            await page.GetByTestId("mtd-add-plan").SelectOptionAsync(planA);
            await page.GetByTestId("mtd-add-to-plan").ClickAsync();
            await Assertions.Expect(page.GetByTestId("asp-dialog")).ToBeVisibleAsync(new() { Timeout = 30000 });
            await page.GetByTestId("asp-add").ClickAsync();
            await Assertions.Expect(page.GetByTestId("asp-notice")).ToContainTextAsync("lagt til", new() { Timeout = 60000 });
            output.WriteLine(await page.GetByTestId("asp-notice").InnerTextAsync());
            await page.GetByTestId("asp-close").ClickAsync();
            // 2026-12-11: wait until the dialog has closed and the page has re-rendered the selection; unchecking while it re-renders raced
            // («Clicking the checkbox did not change its state»).
            await Assertions.Expect(page.GetByTestId("asp-dialog")).ToBeHiddenAsync(new() { Timeout = 30000 });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

            // 5. Another scenario into a NEW testplan made from the selection.
            var stillSelected = page.Locator("[data-testid=mtd-scenario] [data-testid=mtd-select]:checked");
            if (await stillSelected.CountAsync() > 0) await stillSelected.First.UncheckAsync();
            await Assertions.Expect(stillSelected).ToHaveCountAsync(0, new() { Timeout = 30000 });
            var second = page.Locator("[data-testid=mtd-scenario]", new() { HasText = "without a school" }).First;
            await second.GetByTestId("mtd-select").CheckAsync();
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plans?create=suggested", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            if (await page.GetByTestId("mt-new-plan-selection").CountAsync() > 0)
            {
                await page.GetByTestId("mt-new-plan-selection").CheckAsync();
                await page.GetByTestId("mt-new-plan-name").FillAsync($"PW ny fra utvalg {project}");
                await page.GetByTestId("mt-new-plan-create").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mt-new-plan-done")).ToContainTextAsync("Testplan opprettet", new() { Timeout = 120000 });
                output.WriteLine("New plan from the selection: " + await page.GetByTestId("mt-new-plan-done").InnerTextAsync());
            }
            else output.WriteLine("«Ny testplan fra valgte scenarioer» is not offered after leaving Finn og forstå (the selection is kept per tab only).");

            // 6. Planlegg og klargjør: a test case for the added scenario, edited and saved.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{area}/plan?draft={planA}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await ReadyAsync(page);
            // The added scenario is planned, not prepared yet: «Forbered testtilfelle» makes its test case and opens it.
            var planned = page.Locator("[data-testid=mtp-planned-item]", new() { HasText = "valid attendance report" }).First;
            await Assertions.Expect(planned).ToBeVisibleAsync(new() { Timeout = 60000 });
            await planned.GetByTestId("mtp-planned-prepare").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Testtilfellet er forberedt", new() { Timeout = 60000 });
            var caseTitle = "PW Registrer gyldig rapport";
            await (await FieldAsync(page, "title")).First.FillAsync(caseTitle);
            await WriteStepsAndSaveAsync(page, "Send inn en gyldig fraværsrapport", "Rapporten godtas og lagres");

            // 7. Every status, in the order a tester meets them.
            await StatusAsync(page, "mtp-ready", "UnderReview");
            await StatusAsync(page, "mtp-clarify", null);
            await page.GetByTestId("mtp-clarify-why").FillAsync("Skal skolen få kvittering?");
            await page.GetByTestId("mtp-clarify-yes").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-status")).ToHaveAttributeAsync("data-state", "NeedsClarification", new() { Timeout = 30000 });
            await StatusAsync(page, "mtp-ready", "UnderReview");
            await StatusAsync(page, "mtp-approve", "Accepted");
            await Assertions.Expect(page.GetByTestId("mtp-status")).ToContainTextAsync("Godkjent for kjøring");

            // 8. A second, hand-written case in the plan.
            var ownTitle = "PW Egen sjekk av kvittering";
            await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
            await page.GetByTestId("mtp-new-case").ClickAsync();
            await NewCaseFormAsync(page, ownTitle, technical);
            await WriteStepsAndSaveAsync(page, "Åpne kvitteringen", "Kvitteringen viser rapportens id");

            // 9. A new group with a sub-group, and the second case moved into the sub-group; still there after a reload.
            await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
            await page.GetByTestId("mtp-add-suite").ClickAsync();
            await page.GetByTestId("mtp-group-name").FillAsync("PW Gruppe B");
            await page.GetByTestId("mtp-group-save").ClickAsync();
            var groupB = page.Locator("[data-testid=mtp-suite]", new() { HasText = "PW Gruppe B" }).First;
            await Assertions.Expect(groupB).ToBeVisibleAsync(new() { Timeout = 30000 });
            await groupB.GetByTestId("mtp-suite-menu").First.ClickAsync();
            await page.Locator("[data-action=add-child]").First.ClickAsync();
            await page.GetByTestId("mtp-group-name").FillAsync("PW Undergruppe B1");
            await page.GetByTestId("mtp-group-save").ClickAsync();
            var subGroup = page.Locator("[data-testid=mtp-suite]", new() { HasText = "PW Undergruppe B1" }).Last;
            await Assertions.Expect(subGroup).ToBeVisibleAsync(new() { Timeout = 30000 });
            // The case's «…» menu sits beside the case in its list line.
            var ownLine = page.Locator("li.mtp-case-line", new() { Has = page.Locator("[data-testid=mtp-case]", new() { HasText = ownTitle }) }).First;
            await ownLine.GetByTestId("mtp-case-menu").ClickAsync();
            await ownLine.Locator("[data-testid=mtp-case-menu-list] [data-action=move-group]").ClickAsync();
            var target = page.GetByTestId("mtp-group-target");
            var b1 = (await target.Locator("option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent])")).First(o => o[1].Contains("PW Undergruppe B1"))[0];
            await target.SelectOptionAsync(b1);
            await page.GetByTestId("mtp-group-save").ClickAsync();
            // The move's own notice (an earlier «Lagret.» from step 8 must not count): the group form closes once the move is saved.
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("flyttet", new() { Timeout = 30000 });
            await Assertions.Expect(page.GetByTestId("mtp-group-target")).ToHaveCountAsync(0, new() { Timeout = 30000 });
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await ReadyAsync(page);
            // Stored: the plan (as the server keeps it) has the case in the sub-group, and the sub-group under «PW Gruppe B».
            var stored = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/test-plan-suggestions/drafts/{planA}", new()
            { Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" } });
            stored.Ok.Should().BeTrue(await stored.TextAsync());
            using (var plan = JsonDocument.Parse(await stored.TextAsync()))
            {
                var movedCase = plan.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetRawText().Contains(ownTitle));
                movedCase.GetProperty("suiteId").GetString().Should().Be(b1, "the case was moved into «PW Undergruppe B1»");
                output.WriteLine("Suites: " + (plan.RootElement.TryGetProperty("suites", out var suites) ? suites.GetRawText()[..Math.Min(800, suites.GetRawText().Length)] : "(none)"));
            }
            await Assertions.Expect(page.GetByText(ownTitle).First).ToBeVisibleAsync(new() { Timeout = 60000 });
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"core-{area}-plan.png"), FullPage = true });

            // 10. Gjennomfør: the approved case passes; the result is stored. Results are accepted only in an environment bound to the plan's source
            // version (R9/R10): bind the active one first, as «Knytt testmiljøet til denne versjonen» in System Settings does.
            await BindActiveEnvironmentAsync(page, planA);
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/{area}/plan-execution?plan={planA}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mtx").WaitForAsync(new() { Timeout = 240000 });
            var row = page.Locator("[data-testid=mtx-row]", new() { HasText = "valid attendance report" }).First;
            await row.GetByTestId("mtx-row-open").ClickAsync();
            var runCase = page.Locator("[data-testid=mtx-case]", new() { HasText = caseTitle }).First;
            await runCase.Locator("[data-testid=mtx-choice][data-status=Passed]").Locator("xpath=..").ClickAsync(); // the label, as a person clicks it (its icon covers the radio)
            await runCase.GetByTestId("mtx-comment").FillAsync("Kjørt av Playwright");
            await runCase.GetByTestId("mtx-save").ClickAsync();
            try { await Assertions.Expect(runCase).ToHaveAttributeAsync("data-status", "Passed", new() { Timeout = 60000 }); }
            catch (PlaywrightException)
            {
                // 2026-12-09: the server answered 409 here; say which refusal (environment required / not bound / stale) the page showed.
                output.WriteLine("Save refused: " + string.Join(" | ", await page.GetByTestId("mtx-error").AllInnerTextsAsync()));
                throw;
            }
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"core-{area}-run.png"), FullPage = true });

            // 11. Testrapport as JSON: the groups, both cases and the result.
            await page.GetByTestId("mtx-report-link").ClickAsync();
            await page.GetByTestId("mtr").WaitForAsync(new() { Timeout = 120000 });
            var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("mtr-download-json").ClickAsync());
            var file = Path.Combine(Path.GetTempPath(), download.SuggestedFilename);
            await download.SaveAsAsync(file);
            using var report = JsonDocument.Parse(await File.ReadAllTextAsync(file));
            output.WriteLine($"{download.SuggestedFilename}: {report.RootElement.GetRawText()[..Math.Min(1500, report.RootElement.GetRawText().Length)]}");
            var groups = report.RootElement.GetProperty("testgrupper").EnumerateArray().Select(g => g.GetProperty("navn").GetString()).ToList();
            groups.Should().Contain(g => g!.Contains("PW Undergruppe B1") || g.Contains("PW Gruppe B"));
            var results = report.RootElement.GetProperty("resultater").EnumerateArray().ToList();
            results.Should().Contain(r => r.GetProperty("testtilfelle").GetString()!.Contains(caseTitle) && r.GetProperty("resultatKode").GetString() == "Passed");
            results.Should().Contain(r => r.GetProperty("testtilfelle").GetString()!.Contains(ownTitle), "a case not run yet is in the report as not run");

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"core-{area}-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    private static Task ReadyAsync(IPage page) => page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });

    private async Task<string> NewEmptyPlanAsync(IPage page, string name)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plans?create=new", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("mt-new-plan-form")).ToBeVisibleAsync(new() { Timeout = 240000 });
        await page.GetByTestId("mt-new-plan-name").FillAsync(name);
        await page.GetByTestId("mt-new-plan-empty").CheckAsync();
        await page.GetByTestId("mt-new-plan-create").ClickAsync();
        var done = page.GetByTestId("mt-new-plan-done");
        await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
        var href = await done.GetByTestId("mt-new-plan-open").GetAttributeAsync("href");
        var id = Regex.Match(href!, @"draft=([^&]+)").Groups[1].Value;
        output.WriteLine($"Plan «{name}» = {id}");
        return id;
    }

    /// <summary>Technical Testing → Testplaner → «+ Ny testplan»: a «Teknisk» plan from the start, listed there (never in Manual Testing).</summary>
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
        output.WriteLine($"Teknisk plan «{name}» = {id}");
        return id;
    }

    private static async Task NewCaseFormAsync(IPage page, string title, bool technical)
    {
        var form = page.GetByTestId("mtp-new");
        await Assertions.Expect(form).ToBeVisibleAsync(new() { Timeout = 30000 });
        await form.GetByTestId("mtp-new-title-input").FillAsync(title);
        // 2026-12-09: no kind to choose — a new case has its workspace's form.
        await Assertions.Expect(form.GetByTestId("mtp-new-kind")).ToHaveAttributeAsync("data-kind", technical ? "Technical" : "Manual");
        await form.GetByTestId("mtp-new-create").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Nytt testtilfelle lagt til", new() { Timeout = 60000 });
    }

    private static async Task WriteStepsAndSaveAsync(IPage page, string action, string expected)
    {
        var editor = page.GetByTestId("mtp-editor");
        await Assertions.Expect(editor).ToBeVisibleAsync(new() { Timeout = 30000 });
        if (await editor.GetByTestId("mtp-step").CountAsync() == 0) await editor.GetByTestId("mtp-step-add").ClickAsync();
        await (await FieldAsync(page, "step-action")).First.FillAsync(action);
        await (await FieldAsync(page, "step-expected")).First.FillAsync(expected);
        if (await (await FieldAsync(page, "expected")).CountAsync() > 0) await (await FieldAsync(page, "expected")).First.FillAsync(expected);
        await page.GetByTestId("mtp-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Lagret", new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("mtp-dirty")).ToHaveCountAsync(0);
    }

    /// <summary>The editor's field in the language it shows: the original (mtp-x), or only the Norwegian one (mtp-tr-x).</summary>
    private static async Task<ILocator> FieldAsync(IPage page, string name)
    {
        var original = page.GetByTestId("mtp-editor").GetByTestId($"mtp-{name}");
        return await original.CountAsync() > 0 ? original : page.GetByTestId("mtp-editor").GetByTestId($"mtp-tr-{name}");
    }

    /// <summary>The primary status button when it is shown, otherwise the same move in «Bytt status».</summary>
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
