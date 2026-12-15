using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12: the User Guide's tester journeys («Slik tester du manuelt» 3, 7, 8, 9, 11, 12 and «Slik tester du teknisk» 7) that no browser journey
/// covered yet, on REAL data: the real M2LB import (M2LB.zip + M2LB.Common.zip through Project Sources, <see cref="RealM2lbImport"/>), BirkNext's
/// seeded testplan «Kode 6/7 – manuell test i M2LB» and the seeded Test Data rows of the Anand children (B022-0059 ordinary, B022-0108 Kode 6).
/// Nothing external is contacted: M2LB QA is never called (the API Quality Review journey answers through an in-test stand-in, as
/// <see cref="AqrRealCallsWorkflowTests"/> does). Each test makes its own copy of the seeded plan, so the tests do not depend on each other.
/// <list type="number">
/// <item>Kopier testplan → Eksporter som JSON → Importer testplan (as an own plan) → Arkiver → Gjenopprett.</item>
/// <item>«Flytt til teknisk testplan» on a case: BirkNext asks first; the case is «Fjernet» here and is in the twin plan in Technical Testing.</item>
/// <item>Testgjennomføring: Bestått and Feilet (with a comment), «Start ny testrunde» (all «Ikke kjørt», round 1 readable), Testrapport.</item>
/// <item>API Quality Review: «Edit and resend» of a GraphQL read call for B022-0059 changed to B022-0108; the difference is shown and «Save the
/// changed call» keeps an «edited copy».</item>
/// <item>«Del testplan» to a temporary sharing folder: another tester imports a read-only «Delt av …» copy (changed by «Kopier testplan»),
/// «Slutt å dele testplanen» removes the file; the folder setting is put back afterwards.</item>
/// <item>A changed version (a temp copy of the real M2LB.zip with one SkoleService scenario changed) is imported: the case is marked, the new text
/// is a proposal in Kildeendringer that changes nothing until «Oppdater planen fra gjeldende kilde».</item>
/// </list>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class TesterJourneysRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string SeededPlan = "Kode 6/7 – manuell test i M2LB";
    private const string SearchCase = "Barnesøk som saksbehandler A viser graderte barn, som B ikke";
    private const string AuditCase = "Revisjonsloggen viser oppslag på det graderte barnet";
    private const string OrdinaryChild = "B022-0059";
    private const string Kode6Child = "B022-0108";
    private const string AqrProfileId = "pw-tester-journeys-aqr";
    private const string AqrHost = "m2lbqa.standin.invalid";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private static readonly Dictionary<string, string> Headers = new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-tj-m2lb-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<string> _pageErrors = [];
    private readonly string _stamp = DateTime.Now.ToString("HHmmss") + Guid.NewGuid().ToString("N")[..3];

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
        Directory.CreateDirectory(Shots);
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void Log(string line) => output.WriteLine("[TJ] " + line);

    private async Task ShotAsync(IPage page, string name)
    {
        var file = Path.Combine(Shots, $"tj-{name}.png");
        await page.ScreenshotAsync(new() { Path = file, FullPage = true });
        Log($"screenshot {file} · {page.Url}");
    }

    private async Task<IPage> NewPageAsync()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.PageError += (_, error) => _pageErrors.Add(error);
        return page;
    }

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = Headers, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text) ?? new JsonObject();
    }

    /// <summary>Runs a journey; on failure a screenshot and the page errors are logged before the failure is rethrown.</summary>
    private async Task JourneyAsync(IPage page, string name, Func<Task> body)
    {
        try
        {
            await body();
            _pageErrors.Should().BeEmpty("no page errors during the journey");
            _defects.Should().BeEmpty("every confirmation a tester should see is shown");
        }
        catch
        {
            try { await ShotAsync(page, name + "-failure"); } catch (PlaywrightException) { }
            Log($"FAILED at {page.Url} · page errors: {string.Join(" | ", _pageErrors)}");
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    // ── Manual Testing → Testplaner ────────────────────────────────────────────────────────────────────────────────────────────────────

    private static ILocator PlanRow(IPage page, string id) => page.Locator($"[data-testid=mt-plan][data-plan='{id}']");

    private static async Task OpenPlansAsync(IPage page)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 240000 });
    }

    /// <summary>«Søk i testplaner»: only the plans whose name holds <paramref name="text"/> are listed.</summary>
    private static async Task SearchPlansAsync(IPage page, string text)
    {
        // Workspace filters are saved in local storage and shared across journeys in this browser context.
        // Clear a previous journey's filters so this search tests the named plan, not unrelated filter state.
        var clear = page.GetByTestId("mt-plans-filters-clear");
        if (await clear.CountAsync() > 0) await clear.ClickAsync();
        var search = page.GetByTestId("mt-plans-search");
        await search.FillAsync(text);
        await Assertions.Expect(page.GetByTestId("mt-plans-filter-count")).ToContainTextAsync("(filtrert)", new() { Timeout = 30000 });
    }

    private static async Task MenuAsync(IPage page, string planId, string item)
    {
        await PlanRow(page, planId).GetByTestId("mt-plan-more-toggle").ClickAsync();
        await PlanRow(page, planId).GetByTestId(item).ClickAsync();
    }

    /// <summary>
    /// The Testplaner list's confirmation («… er opprettet», «… er arkivert …»). 2026-12-12 (first run): it is not shown after an action that reloads
    /// the list — ManualTesting.razor passes <c>Changed="LoadAsync"</c>, LoadAsync sets <c>_loading</c>, the page swaps SavedPlans for the spinner,
    /// and the remounted SavedPlans has lost <c>_message</c>. A missing confirmation is recorded as a defect (the test fails at the end of the journey)
    /// and the journey goes on, so the action's effect is still verified in the list.
    /// </summary>
    private async Task MessageAsync(IPage page, string text)
    {
        await page.Locator("[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        try { await Assertions.Expect(page.GetByTestId("mt-plans-message")).ToContainTextAsync(text, new() { Timeout = 20000 }); }
        catch (PlaywrightException)
        {
            var shown = await page.GetByTestId("mt-plans-message").CountAsync() > 0 ? await page.GetByTestId("mt-plans-message").InnerTextAsync() : "(no mt-plans-message)";
            _defects.Add($"Testplaner did not confirm «{text}»; shown: {shown}");
            Log($"DEFECT: Testplaner did not confirm «{text}»; shown: {shown}");
        }
    }

    private readonly List<string> _defects = [];

    /// <summary>
    /// The Importer testplan panel's confirmation («… er importert …»). 2026-12-12 (second run): lost the same way as <see cref="MessageAsync"/> —
    /// ManualTesting.razor passes <c>Imported="LoadAsync"</c> to TestPlanImportPanel, the page shows the spinner, and the remounted panel has lost
    /// <c>_notice</c>. Recorded as a defect (the test fails at the end); the import's effect is verified in the list afterwards.
    /// </summary>
    private async Task ImportNoticeAsync(IPage page, string text)
    {
        await page.Locator("[data-testid=mt][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        var notice = page.GetByTestId("tpi").GetByTestId("tpi-notice");
        try { await Assertions.Expect(notice).ToContainTextAsync(text, new() { Timeout = 20000 }); Log("Import: " + await notice.InnerTextAsync()); }
        catch (PlaywrightException)
        {
            var shown = await notice.CountAsync() > 0 ? await notice.InnerTextAsync() : "(no tpi-notice)";
            _defects.Add($"Importer testplan did not confirm «{text}»; shown: {shown}");
            Log($"DEFECT: Importer testplan did not confirm «{text}»; shown: {shown}");
        }
    }

    /// <summary>The seeded «Kode 6/7 – manuell test i M2LB» on Manual Testing → Testplaner (marked «Fra BirkNext»).</summary>
    private async Task<string> SeededPlanIdAsync(IPage page)
    {
        await OpenPlansAsync(page);
        await SearchPlansAsync(page, SeededPlan);
        var row = page.Locator("[data-testid=mt-plan]", new() { Has = page.Locator(".msb-plan-name", new() { HasTextString = SeededPlan }) })
            .Filter(new() { Has = page.GetByTestId("mt-plan-seeded") }).First;
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 120000 });
        var id = (await row.GetAttributeAsync("data-plan"))!;
        Log($"Seeded «{SeededPlan}» = {id} · {(await row.GetByTestId("mt-plan-facts").InnerTextAsync()).Trim()}");
        return id;
    }

    /// <summary>«Kopier testplan» on the seeded plan: the dialog says what is copied and that results are not; the copy is an own plan.</summary>
    private async Task<(string Id, string Name, int Cases)> CopySeededPlanAsync(IPage page, string name)
    {
        var seededId = await SeededPlanIdAsync(page);
        await MenuAsync(page, seededId, "mt-plan-copy");
        var dialog = PlanRow(page, seededId).GetByTestId("mt-plan-copy-dialog");
        await Assertions.Expect(dialog).ToBeVisibleAsync(new() { Timeout = 30000 });
        await Assertions.Expect(dialog.GetByTestId("mt-plan-copy-preview")).ToContainTextAsync($"Fra «{SeededPlan}»", new() { Timeout = 60000 });
        await Assertions.Expect(dialog.GetByTestId("mt-plan-copy-reset")).ToContainTextAsync("Testresultater kopieres ikke. Alle scenarioer starter som Ikke kjørt.");
        var preview = await dialog.GetByTestId("mt-plan-copy-preview").InnerTextAsync();
        var cases = int.Parse(Regex.Match(preview, @"(\d+) testtilfeller").Groups[1].Value);
        cases.Should().BeGreaterThan(1, "the seeded plan has several cases");
        Log("Copy preview: " + preview);
        await dialog.GetByTestId("mt-plan-copy-name").FillAsync(name);
        await dialog.GetByTestId("mt-plan-copy-confirm").ClickAsync();
        await MessageAsync(page, $"«{name}» er opprettet. Alle scenarioer er Ikke kjørt.");
        await SearchPlansAsync(page, name);
        var row = page.Locator("[data-testid=mt-plan]", new() { Has = page.Locator(".msb-plan-name", new() { HasTextString = name }) });
        await Assertions.Expect(row).ToHaveCountAsync(1, new() { Timeout = 60000 });
        await Assertions.Expect(row.GetByTestId("mt-plan-seeded")).ToHaveCountAsync(0); // a copy is the tester's own plan, never «Fra BirkNext»
        await Assertions.Expect(row.GetByTestId("mt-plan-facts")).ToContainTextAsync($"{cases} testtilfeller");
        var id = (await row.GetAttributeAsync("data-plan"))!;
        Log($"Own copy «{name}» = {id} ({cases} cases)");
        return (id, name, cases);
    }

    private async Task<string> ImportM2lbAsync(IPage page)
    {
        var states = await RealM2lbImport.ImportAsync(page, _folder);
        Log("Import queue: " + string.Join(" | ", states));
        // The pages' «Prosjekt» is M2LB (a journey that imports another project leaves that one selected).
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        // 2026-12-15: the project is chosen in the header context bar («Prosjekt: X ▾»), the same on every page.
        var trigger = page.GetByTestId("context-bar-project-trigger");
        await trigger.WaitForAsync(new() { Timeout = 240000 });
        var selected = ProjectName(await trigger.InnerTextAsync());
        if (selected != "M2LB")
        {
            await trigger.ClickAsync();
            var options = page.GetByTestId("context-bar-project-option");
            Log($"Prosjekt was «{selected}»; choosing M2LB among: " + string.Join(", ", (await options.AllInnerTextsAsync()).Select(t => t.Trim())));
            await options.Filter(new() { HasTextRegex = new Regex("^\\s*M2LB\\s*$") }).Last.ClickAsync();
            await Assertions.Expect(trigger).ToHaveTextAsync(new Regex(":\\s*M2LB\\s*$"), new() { Timeout = 240000 });
        }
        return string.Join(" | ", states);
    }

    /// <summary>The case of the plan (as the server keeps it) whose title holds <paramref name="title"/>: its id and the whole case.</summary>
    private async Task<(string Id, JsonNode Case)> CaseAsync(string planId, string title)
    {
        var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
        var match = plan["cases"]!.AsArray().FirstOrDefault(c => c!.ToJsonString().Contains(JsonEncodedText.Encode(title).ToString(), StringComparison.Ordinal) || c.ToJsonString().Contains(title, StringComparison.Ordinal));
        match.Should().NotBeNull($"the plan {planId} has the case «{title}»");
        return (match!["source"]!["scenarioId"]!.GetValue<string>(), match);
    }

    /// <summary>Binds the active Target Environment to the plan's imported source version (as TechnicalTestingRealM2lbJourneyTests).</summary>
    private async Task BindActiveEnvironmentAsync(IPage page, string planId)
    {
        var settings = await page.EvaluateAsync<string?>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
        if (settings is null) { Log("No saved environments: nothing to bind."); return; }
        var root = JsonDocument.Parse(settings).RootElement;
        if (!root.TryGetProperty("activeProfileId", out var active) || active.GetString() is not { Length: > 0 } environmentId) { Log("No active environment: nothing to bind."); return; }
        var name = root.TryGetProperty("profiles", out var profiles)
            ? profiles.EnumerateArray().Where(p => p.GetProperty("id").GetString() == environmentId).Select(p => p.TryGetProperty("name", out var n) ? n.GetString() : null).FirstOrDefault()
            : null;
        var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
        var projectKey = plan["projectKey"]?.GetValue<string>();
        if (projectKey is null || !projectKey.StartsWith("import:", StringComparison.Ordinal)) { Log($"Plan project {projectKey}: no import to bind."); return; }
        await ApiAsync("PUT", $"/api/test-environment-bindings/{environmentId}", new { environmentName = name ?? environmentId, importId = projectKey["import:".Length..] });
        Log($"Bound {name ?? environmentId} to {projectKey}.");
    }

    // ── 1. Copy, export JSON, import JSON, archive and restore ────────────────────────────────────────────────────────────────────────

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Seeded_Kode67_plan_is_copied_exported_as_JSON_imported_as_an_own_plan_archived_and_restored()
    {
        var page = await NewPageAsync();
        await JourneyAsync(page, "1-lifecycle", async () =>
        {
            await ImportM2lbAsync(page);

            // Kopier testplan: the seeded plan becomes the tester's own copy.
            var copy = await CopySeededPlanAsync(page, $"PW Kode 6/7 – manuell test i M2LB {_stamp}");
            await ShotAsync(page, "1-copied");

            // Eksporter som JSON: a file with the plan's cases, their Test Data references and the Anand search, no results.
            await page.GetByTestId("mt-plans-search").FillAsync(copy.Name); // the list was re-rendered after the copy; keep the filter on the copy
            var download = await page.RunAndWaitForDownloadAsync(() => MenuAsync(page, copy.Id, "mt-plan-export-json"));
            var file = Path.Combine(_folder, "export-" + download.SuggestedFilename);
            await download.SaveAsAsync(file);
            await MessageAsync(page, $"«{copy.Name}» er lastet ned som {download.SuggestedFilename}. Les den inn med «Importer testplan».");
            var json = await File.ReadAllTextAsync(file);
            Log($"Exported {download.SuggestedFilename}: {json.Length} chars");
            using (var exported = JsonDocument.Parse(json))
                exported.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
            json.Should().Contain(SearchCase, "the file carries the plan's cases")
                .And.Contain("Anand", "the search case refers to the Anand test children")
                .And.Contain("kode67-barn", "the cases refer to the seeded Test Data rows, never to typed identities")
                .And.Contain(copy.Name);

            // Importer testplan → the file from the PC → «Importer som egen testplan (kan endres)».
            await page.GetByTestId("mt-import-plan").ClickAsync();
            var panel = page.GetByTestId("tpi");
            await Assertions.Expect(panel.GetByTestId("tpi-folder")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await panel.GetByTestId("tpi-upload").SetInputFilesAsync(file);
            var shared = panel.GetByTestId("tpi-shared");
            await Assertions.Expect(shared).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(shared.GetByTestId("tpi-shared-summary")).ToContainTextAsync($"{copy.Cases} testtilfeller");
            await Assertions.Expect(shared.GetByTestId("tpi-shared-apply")).ToHaveCountAsync(0); // an exported file only becomes an own plan
            await Assertions.Expect(shared.Locator("[data-testid=tpi-project] input:checked")).ToHaveCountAsync(1); // a project is chosen for the tester
            Log("Import preview: " + (await shared.InnerTextAsync()).Replace('\n', ' '));
            await ShotAsync(page, "1-import-preview");
            await shared.GetByTestId("tpi-own-apply").ClickAsync();
            await ImportNoticeAsync(page, "er importert som din egen testplan");
            await panel.GetByTestId("tpi-close").ClickAsync();

            // The imported plan is a second own plan with the same cases (an editable plan, not a shared copy).
            await SearchPlansAsync(page, _stamp);
            var rows = page.Locator("[data-testid=mt-plan]", new() { Has = page.Locator(".msb-plan-name", new() { HasTextString = _stamp }) });
            await Assertions.Expect(rows).ToHaveCountAsync(2, new() { Timeout = 60000 });
            var ids = await rows.EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.plan)");
            var importedId = ids.Single(i => i != copy.Id);
            var imported = PlanRow(page, importedId);
            await Assertions.Expect(imported.GetByTestId("mt-plan-shared")).ToHaveCountAsync(0);
            await Assertions.Expect(imported.GetByTestId("mt-plan-seeded")).ToHaveCountAsync(0);
            await Assertions.Expect(imported.GetByTestId("mt-plan-facts")).ToContainTextAsync($"{copy.Cases} testtilfeller");
            (await CaseAsync(importedId, SearchCase)).Case["review"]!.ToString().Should().NotBe("Accepted", "an import never approves a case");
            Log($"Imported plan = {importedId}: {(await imported.GetByTestId("mt-plan-facts").InnerTextAsync()).Trim()}");
            await ShotAsync(page, "1-imported");

            // Arkiver the copy: gone from Aktive, listed under Arkiverte; Gjenopprett brings it back.
            await MenuAsync(page, copy.Id, "mt-plan-archive");
            await MessageAsync(page, $"«{copy.Name}» er arkivert. Du finner den under Arkiverte.");
            await Assertions.Expect(PlanRow(page, copy.Id)).ToHaveCountAsync(0, new() { Timeout = 30000 });
            await page.GetByTestId("mt-plans-archived").ClickAsync();
            for (var i = 0; i < 20 && await PlanRow(page, copy.Id).CountAsync() == 0 && await page.GetByTestId("mt-plans-more").CountAsync() > 0; i++)
                await page.GetByTestId("mt-plans-more").ClickAsync();
            await Assertions.Expect(PlanRow(page, copy.Id)).ToContainTextAsync("Arkivert", new() { Timeout = 30000 });
            await Assertions.Expect(PlanRow(page, copy.Id).GetByTestId("mt-plan-open")).ToHaveTextAsync("Vis");
            await ShotAsync(page, "1-archived");
            await MenuAsync(page, copy.Id, "mt-plan-unarchive");
            await MessageAsync(page, $"«{copy.Name}» er gjenopprettet.");
            await page.GetByTestId("mt-plans-active").ClickAsync();
            await SearchPlansAsync(page, copy.Name);
            await Assertions.Expect(PlanRow(page, copy.Id)).ToBeVisibleAsync(new() { Timeout = 30000 });
            await Assertions.Expect(PlanRow(page, copy.Id).GetByTestId("mt-plan-open")).ToHaveTextAsync("Åpne testplan");
            await ShotAsync(page, "1-restored");
        });
    }

    // ── 2. Move a case to the technical twin ──────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_case_of_the_own_Kode67_copy_moves_to_the_technical_twin_after_asking_and_is_Fjernet_here()
    {
        var page = await NewPageAsync();
        await JourneyAsync(page, "2-move-twin", async () =>
        {
            await ImportM2lbAsync(page);
            var copy = await CopySeededPlanAsync(page, $"PW Kode 6/7 – manuell test i M2LB {_stamp}");
            var twinName = $"PW Kode 6/7 – teknisk test i M2LB {_stamp}"; // «manuell» reads «teknisk» in the twin's name
            var (caseId, _) = await CaseAsync(copy.Id, AuditCase);

            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={copy.Id}&case={Uri.EscapeDataString(caseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            var menu = page.Locator($"[data-testid=mtp-case-menu][data-case='{caseId}']");
            await Assertions.Expect(menu).ToBeVisibleAsync(new() { Timeout = 60000 });
            await menu.ClickAsync();
            var item = page.Locator("[data-testid=mtp-case-menu-list] [data-action=move-twin]");
            await Assertions.Expect(item).ToHaveTextAsync("Flytt til teknisk testplan");
            await item.ClickAsync();

            // BirkNext asks first, and says where the case goes.
            var confirm = page.GetByTestId("ui-confirm");
            await Assertions.Expect(confirm).ToBeVisibleAsync(new() { Timeout = 30000 });
            await Assertions.Expect(confirm).ToContainTextAsync("Flytte testtilfellet til Teknisk testing?");
            await Assertions.Expect(page.GetByTestId("ui-confirm-message")).ToContainTextAsync($"{AuditCase}» fjernes fra denne testplanen og legges i testplanen «{twinName}» i Teknisk testing");
            await ShotAsync(page, "2-asks-first");
            await page.GetByTestId("ui-confirm-ok").ClickAsync();
            await Assertions.Expect(confirm).ToHaveCountAsync(0, new() { Timeout = 30000 });

            // Here: «Fjernet», with where it went (and a link to the twin).
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync($"{AuditCase}» er flyttet til den nye testplanen «{twinName}» i Teknisk testing.", new() { Timeout = 120000 });
            var twinLink = page.GetByTestId("mtp-moved-open");
            await Assertions.Expect(twinLink).ToHaveTextAsync("Åpne den tekniske testplanen");
            var twinId = Regex.Match((await twinLink.GetAttributeAsync("href"))!, @"draft=([0-9a-fA-F-]+)").Groups[1].Value;
            var state = page.Locator($"[data-testid=mtp-case][data-case='{caseId}'] [data-testid=mtp-case-state]");
            await Assertions.Expect(state).ToHaveAttributeAsync("data-state", "Excluded", new() { Timeout = 30000 });
            await Assertions.Expect(state).ToHaveTextAsync("Fjernet");
            await ShotAsync(page, "2-fjernet");
            var (_, moved) = await CaseAsync(copy.Id, AuditCase);
            moved["review"]!.ToString().Should().Be("Excluded");
            moved["reviewHistory"]!.AsArray().Last()!["rationale"]!.GetValue<string>().Should().Be($"Flyttet til «{twinName}» i Teknisk testing.");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(state).ToHaveTextAsync("Fjernet", new() { Timeout = 60000 }); // kept after a reload

            // The twin exists in Technical Testing → Testplaner and holds the case, with where it came from.
            var listedTwinId = await RealM2lbImport.TechnicalPlanIdAsync(page, twinName);
            listedTwinId.Should().Be(twinId, "the notice's link opens the twin listed in Technical Testing");
            var (_, twinCase) = await CaseAsync(twinId, AuditCase);
            twinCase["review"]!.ToString().Should().NotBe("Excluded");
            twinCase.ToJsonString().Should().Contain(JsonEncodedText.Encode($"Flyttet fra «{copy.Name}» (Manuell testing).").ToString());
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan?draft={twinId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByText(AuditCase).First).ToBeAttachedAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.Locator("[data-testid=mtp-case-state][data-state=Excluded]")).ToHaveCountAsync(0);
            await ShotAsync(page, "2-twin");
        });
    }

    // ── 3. Test rounds and Testrapport ────────────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Own_Kode67_copy_is_run_Bestatt_and_Feilet_a_new_round_starts_Ikke_kjort_and_the_report_shows_round_1()
    {
        var page = await NewPageAsync();
        await JourneyAsync(page, "3-rounds", async () =>
        {
            await ImportM2lbAsync(page);
            var copy = await CopySeededPlanAsync(page, $"PW Kode 6/7 – manuell test i M2LB {_stamp}");
            await BindActiveEnvironmentAsync(page, copy.Id);

            await PlanRow(page, copy.Id).GetByTestId("mt-plan-execute").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex($"manual-testing/plan-execution\\?plan={copy.Id}"), new() { Timeout = 60000 });
            await page.GetByTestId("mtx-summary").WaitForAsync(new() { Timeout = 240000 });
            Log("Before: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("0 bestått · 0 feilet");

            var passed = await RecordAsync(page, 0, "Passed", null);
            var failed = await RecordAsync(page, 1, "Failed", "PW: saksbehandler B fikk se M2LB K2 Anand i søket");
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("1 bestått · 1 feilet", new() { Timeout = 60000 });
            Log("Round 1: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
            await ShotAsync(page, "3-round-1");

            // Start ny testrunde: every scenario «Ikke kjørt» again.
            await page.GetByTestId("mtx-new-round").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtx-round-form")).ToContainTextAsync("Alle testtilfellene blir «Ikke kjørt» i den nye testrunden.");
            await page.GetByTestId("mtx-round-name").FillAsync("Retest etter fiks");
            await page.GetByTestId("mtx-round-start").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtx-round")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("0 bestått · 0 feilet · 0 blokkert", new() { Timeout = 60000 });
            var statuses = await page.GetByTestId("mtx-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.status)");
            statuses.Should().NotBeEmpty().And.OnlyContain(s => s == "NotRun", "a new round starts with every scenario «Ikke kjørt»");
            await Assertions.Expect(page.GetByTestId("mtx-status").First).ToHaveTextAsync("Ikke kjørt");
            Log("Round 2: " + await page.GetByTestId("mtx-counts").InnerTextAsync() + " · rounds: " + string.Join(" | ", await page.Locator("[data-testid=mtx-round] option").AllInnerTextsAsync()));
            (await page.Locator("[data-testid=mtx-round] option").AllInnerTextsAsync()).Should().Contain(o => o.Contains("Retest etter fiks"));
            await ShotAsync(page, "3-round-2");

            // The earlier round is kept and read-only.
            await page.GetByTestId("mtx-round").SelectOptionAsync("1");
            await Assertions.Expect(page.GetByTestId("mtx-earlier-round")).ToContainTextAsync("en tidligere testrunde. Resultatene kan ikke endres her.", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtx-counts")).ToContainTextAsync("1 bestått · 1 feilet", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mtx-result")).ToHaveCountAsync(0); // no result form in an earlier round
            await ShotAsync(page, "3-round-1-readable");

            // Testrapport for round 1: both results, the failure with its comment.
            await page.GetByTestId("mtx-report-link").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("round=1"), new() { Timeout = 60000 });
            await page.GetByTestId("mtr-body").WaitForAsync(new() { Timeout = 120000 });
            var report = await page.GetByTestId("mtr-body").InnerTextAsync();
            Log("Report (first 800): " + report[..Math.Min(800, report.Length)].Replace('\n', ' '));
            report.Should().Contain(passed).And.Contain(failed).And.Contain("Bestått").And.Contain("Feilet")
                .And.Contain("PW: saksbehandler B fikk se M2LB K2 Anand i søket").And.Contain("registrert manuelt");
            await ShotAsync(page, "3-report");
        });
    }

    /// <summary>Records a result on the first case of the <paramref name="index"/>th scenario; returns the case's (or scenario's) title.</summary>
    private async Task<string> RecordAsync(IPage page, int index, string status, string? comment)
    {
        var row = page.GetByTestId("mtx-row").Nth(index);
        await row.GetByTestId("mtx-row-open").ClickAsync();
        await Assertions.Expect(row.GetByTestId("mtx-detail")).ToBeVisibleAsync(new() { Timeout = 30000 });
        var caseItem = row.GetByTestId("mtx-case").First;
        var hasCase = await caseItem.CountAsync() > 0 && await caseItem.GetByTestId("mtx-case-title").CountAsync() > 0;
        var scope = hasCase ? caseItem : row;
        var title = hasCase ? (await caseItem.GetByTestId("mtx-case-title").InnerTextAsync()).Trim() : (await row.Locator(".mtx-title").InnerTextAsync()).Trim();
        await scope.Locator($"[data-testid=mtx-choice][data-status={status}]").First.Locator("xpath=..").ClickAsync();
        if (comment is not null) await scope.GetByTestId("mtx-comment").First.FillAsync(comment);
        await scope.GetByTestId("mtx-save").First.ClickAsync();
        try { await Assertions.Expect(scope).ToHaveAttributeAsync("data-status", status, new() { Timeout = 60000 }); }
        catch (PlaywrightException) { Log("Save refused: " + string.Join(" | ", await page.GetByTestId("mtx-error").AllInnerTextsAsync())); throw; }
        Log($"Recorded {status} on «{title}»");
        return title;
    }

    // ── 4. API Quality Review: edit and resend with real Anand BirkIds ────────────────────────────────────────────────────────────────

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Edit_and_resend_of_a_GraphQL_barn_call_from_B022_0059_to_B022_0108_shows_the_hidden_child_and_saves_an_edited_copy()
    {
        var proxy = new ProxyStandIn();
        await _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{AqrProfileId}}', profiles: [{ id: '{{AqrProfileId}}',
              name: 'M2LB stand-in (QA)', environmentType: 'QA', targetUrl: 'https://{{AqrHost}}/',
              restBaseUrl: 'https://{{AqrHost}}', authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        await _fixture.Context.RouteAsync("**/api/local-https-proxy/**", proxy.HandleAsync);

        var page = await NewPageAsync();
        await JourneyAsync(page, "4-edit-resend", async () =>
        {
            // The BirkIds are the seeded Test Data rows (Kode 6/7 – testbarn) of the M2LB project, read from BirkNext, not typed into the test.
            await ImportM2lbAsync(page);
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data?set=kode67", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=td-group][data-group=set-kode67]").WaitForAsync(new() { Timeout = 120000 });
            var catalog = await ApiAsync("GET", "/api/test-data");
            var assets = catalog["assets"]?.AsArray() ?? [];
            Log($"Test Data catalog: {assets.Count} assets; kode67: " + string.Join(", ", assets.Select(a => a?["alias"]?.ToString()).Where(a => a?.StartsWith("kode67") == true)));
            var asset = assets.FirstOrDefault(a => a?["alias"]?.ToString() == "kode67-barn");
            asset.Should().NotBeNull("the seeded Test Data «kode67-barn» exists");
            var detail = (await ApiAsync("GET", $"/api/test-data/assets/{Uri.EscapeDataString(asset!["id"]!.GetValue<string>())}")).ToJsonString();
            Log("kode67-barn detail (first 600): " + detail[..Math.Min(600, detail.Length)]);
            foreach (var expected in new[] { OrdinaryChild, "M2LB Ajaybarn Anand", Kode6Child, "M2LB K2 Anand", "Kode6" })
                detail.Should().Contain(expected, "the seeded row is the source of the call's data");

            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("rcw").WaitForAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("rcw-refresh")).ToBeEnabledAsync(new() { Timeout = 60000 });
            await page.GetByTestId("rcw-show-all").CheckAsync(new() { Force = true });
            var call = page.Locator("[data-testid=rcw-call][data-call=getbarn]");
            await Assertions.Expect(call).ToBeVisibleAsync(new() { Timeout = 30000 });
            await call.GetByTestId("rcw-open").ClickAsync();
            await Assertions.Expect(page.GetByTestId("rcw-call-detail")).ToContainTextAsync(OrdinaryChild, new() { Timeout = 30000 });

            await page.GetByTestId("rcw-edit").ClickAsync(new() { Timeout = 30000 });
            await Assertions.Expect(page.GetByTestId("rcw-edit-query")).ToHaveValueAsync(new Regex("query getBarn"));
            await Assertions.Expect(page.GetByTestId("rcw-edit-variables")).ToHaveValueAsync(new Regex(OrdinaryChild));
            await page.GetByTestId("rcw-edit-variables").FillAsync($"{{\"birkId\":\"{Kode6Child}\"}}");
            await page.GetByTestId("rcw-edit-variables").BlurAsync();
            await page.GetByTestId("rcw-edit-send").ClickAsync();
            await Assertions.Expect(page.GetByTestId("rcw-edit-message")).ToContainTextAsync("Sent", new() { Timeout = 30000 });
            JsonNode.Parse(proxy.LastResend!["graphQlVariablesJson"]!.GetValue<string>())!["birkId"]!.GetValue<string>().Should().Be(Kode6Child);

            // The difference: what was asked (the BirkId), and the answer (the ordinary child's data vs. a hidden child).
            var compare = page.GetByTestId("rcw-compare");
            await Assertions.Expect(compare).ToContainTextAsync("What differs", new() { Timeout = 30000 });
            await Assertions.Expect(compare).ToContainTextAsync("request $.birkId");
            await Assertions.Expect(compare).ToContainTextAsync(OrdinaryChild);
            await Assertions.Expect(compare).ToContainTextAsync(Kode6Child);
            await Assertions.Expect(compare).ToContainTextAsync("M2LB Ajaybarn Anand");
            await Assertions.Expect(compare).ToContainTextAsync(ProxyStandIn.HiddenMessage);
            Log("Comparison: " + (await compare.InnerTextAsync()).Replace('\n', ' '));
            await ShotAsync(page, "4-compare");

            await page.GetByTestId("rcw-edit-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("rcw-message")).ToContainTextAsync("Saved 1 call", new() { Timeout = 30000 });
            await page.GetByTestId("rcw-view").Locator("[data-key=saved]").ClickAsync();
            var saved = page.GetByTestId("rcw-saved-call");
            await Assertions.Expect(saved).ToHaveCountAsync(1, new() { Timeout = 30000 });
            await Assertions.Expect(saved).ToContainTextAsync("edited copy");
            proxy.Saved.Should().ContainSingle().Which.Edited.Should().BeTrue();
            proxy.Saved[0].Call.GraphQlVariables!.Text.Should().Contain(Kode6Child, "the saved call is the changed one");
            await ShotAsync(page, "4-saved-edited-copy");
        });
    }

    /// <summary>
    /// The Local HTTPS proxy's captured and saved calls as BirkNext's backend would answer them (as in <see cref="AqrRealCallsWorkflowTests"/>):
    /// one captured GraphQL read call «getBarn» for the ordinary Anand child; a resend for the Kode 6 child answers as M2LB does for a child the
    /// signed-in case handler may not see (no data, an error), so nothing reaches M2LB QA.
    /// </summary>
    private sealed class ProxyStandIn
    {
        public const string HiddenMessage = "Barnet finnes ikke eller er skjult for deg";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow.AddMinutes(-5);
        private const string Query = "query getBarn($birkId: String!) { barn(birkId: $birkId) { birkId navn sikkerhetsnivaa } }";
        public List<SavedCall> Saved { get; } = [];
        public JsonObject? LastResend { get; private set; }
        private readonly List<ObservedCall> _captured = [Barn("getbarn", OrdinaryChild, resent: false)];

        private static ObservedBody Body(string text) => new() { Kind = ObservedBodyKind.Json, Text = text, ValuesShown = true };

        private static ObservedCall Barn(string id, string birkId, bool resent) => new()
        {
            Id = id, Method = "POST", Host = AqrHost, Port = 443, Path = "/api/person/graphql", Url = $"https://{AqrHost}/api/person/graphql", StatusCode = 200,
            ObservedAt = resent ? DateTimeOffset.UtcNow : T0, ValuesShown = true, PagePath = "/barn", Resent = resent,
            GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "getBarn", GraphQlQuery = Query,
            GraphQlVariables = Body($"{{\"birkId\":\"{birkId}\"}}"),
            ResponseBody = Body(birkId == OrdinaryChild
                ? $"{{\"data\":{{\"barn\":{{\"birkId\":\"{OrdinaryChild}\",\"navn\":\"M2LB Ajaybarn Anand\",\"sikkerhetsnivaa\":\"Ingen\"}}}}}}"
                : $"{{\"data\":{{\"barn\":null}},\"errors\":[{{\"message\":\"{HiddenMessage}\",\"path\":[\"barn\"]}}]}}"),
        };

        public async Task HandleAsync(IRoute route)
        {
            var request = route.Request;
            var path = new Uri(request.Url).AbsolutePath;
            JsonObject? body = request.PostData is { Length: > 0 } data ? JsonNode.Parse(data) as JsonObject : null;
            object? answer = (request.Method, path) switch
            {
                ("GET", "/api/local-https-proxy/runtime") => new LocalHttpsProxyStatus { SessionId = "pw-session", ProfileId = AqrProfileId, ContextFingerprint = "pw-fp", ShowValues = true, ProxyListening = true },
                ("POST", "/api/local-https-proxy/observed-calls/all") => new ObservedCallsSnapshot { SessionActive = true, ShowValues = true, Calls = [.. _captured] },
                ("POST", "/api/local-https-proxy/observed-calls") => _captured.Where(c => c.Path == body?["path"]?.GetValue<string>()).ToList(),
                ("POST", "/api/local-https-proxy/observed-calls/resend") => Resend(body!),
                ("GET", "/api/local-https-proxy/saved-calls") => Saved,
                ("POST", "/api/local-https-proxy/saved-calls") => Save(body!),
                ("POST", "/api/local-https-proxy/observed-calls/case-runs") => new List<object>(),
                _ => Unhandled,
            };
            if (ReferenceEquals(answer, Unhandled)) { await route.ContinueAsync(); return; }
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(answer, answer!.GetType(), Json) });
        }

        private static readonly object Unhandled = new();

        private ObservedCallResendResult Resend(JsonObject body)
        {
            LastResend = body;
            var birkId = JsonNode.Parse(body["graphQlVariablesJson"]!.GetValue<string>())!["birkId"]!.GetValue<string>();
            var sent = Barn("resent-" + (_captured.Count + 1), birkId, resent: true);
            _captured.Add(sent);
            return new ObservedCallResendResult(true, "Sent. The server answered HTTP 200.", sent);
        }

        private SaveCallsResult Save(JsonObject body)
        {
            var added = new List<SavedCall>();
            foreach (var id in body["callIds"]!.AsArray().Select(n => n!.GetValue<string>()))
                if (_captured.FirstOrDefault(c => c.Id == id) is { } c && Saved.All(s => s.Call.Id != id))
                {
                    var (group, sub) = RealCallGrouping.For(c);
                    var s = new SavedCall { Id = "s-" + id, ProfileId = AqrProfileId, Name = c.GraphQlOperationName ?? c.Path, Call = c, Edited = c.Resent, SavedAt = DateTimeOffset.UtcNow, Group = group, SubGroup = sub };
                    Saved.Add(s); added.Add(s);
                }
            return new SaveCallsResult(added.Count, $"Saved {added.Count} {(added.Count == 1 ? "call" : "calls")}.", added);
        }
    }

    // ── 5. Share with another tester ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// «Del testplan» writes the own copy to a temporary sharing folder; another tester imports it with «Importer testplan» and gets a read-only copy
    /// marked «Delt av …», which is changed by copying it; «Slutt å dele testplanen» removes the file. One isolated BirkNext has one tester: whatever
    /// it shares is «Din egen delte testplan» to itself (the server matches the plan id and share key). The other tester's file is therefore the file
    /// this tester shared, as another BirkNext installation would have written it: the same content under the other tester's name, with that
    /// installation's own plan id and share key. Nothing else in it is changed.
    /// </summary>
    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Del_testplan_another_tester_imports_a_read_only_Delt_av_copy_and_Slutt_a_dele_removes_the_file()
    {
        // The sharing folder is a setting of this isolated BirkNext: a unique folder under %TEMP% for this run, put back afterwards.
        var before = await ApiAsync("GET", "/api/test-plan-suggestions/protected-plans/sharing");
        var (origin, previousFolder) = (before["origin"]!.GetValue<string>(), before["folder"]!.GetValue<string>());
        Log($"Sharing folder before: «{previousFolder}» ({origin})");
        var shareFolder = Path.Combine(Path.GetTempPath(), "birknext-pw-share-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shareFolder);
        const string OtherTester = "PW Annen Tester";
        var page = await NewPageAsync();
        try
        {
            await JourneyAsync(page, "5-share", async () =>
            {
                await ImportM2lbAsync(page);

                // System Settings → Manual Testing → Sharing: the temporary folder, reachable.
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=manual-testing&tab=sharing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.GetByTestId("ppsh-folder").FillAsync(shareFolder, new() { Timeout = 120000 });
                await page.GetByTestId("ppsh-save").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ppsh-notice")).ToContainTextAsync($"Saved. Protected and shared plans are written to {shareFolder}", new() { Timeout = 30000 });
                await Assertions.Expect(page.GetByTestId("ppsh-state")).ToHaveTextAsync("Reachable");
                await ShotAsync(page, "5-sharing-folder");

                // Del testplan on the own copy: the «Delt» badge, and the file in the folder.
                var copy = await CopySeededPlanAsync(page, $"PW Kode 6/7 – manuell test i M2LB {_stamp}");
                await MenuAsync(page, copy.Id, "mt-plan-share");
                await MessageAsync(page, $"«{copy.Name}» deles nå.");
                var mine = PlanRow(page, copy.Id).GetByTestId("mt-plan-shared");
                await Assertions.Expect(mine).ToHaveTextAsync("Delt", new() { Timeout = 30000 });
                await Assertions.Expect(mine).ToHaveAttributeAsync("data-shared", "mine");
                var files = Directory.GetFiles(shareFolder);
                Log("Sharing folder: " + string.Join(" | ", files.Select(Path.GetFileName)));
                files.Should().ContainSingle("one plan file per plan and Windows user");
                var mineFile = files[0];
                var sharedText = await File.ReadAllTextAsync(mineFile);
                sharedText.Should().Contain(SearchCase);
                await ShotAsync(page, "5-shared");

                // The other tester's file (see the summary): the shared file as the other installation writes it.
                var other = JsonNode.Parse(sharedText)!.AsObject();
                var shareKey = other["shareKey"]!.GetValue<string>();
                var otherKey = Guid.NewGuid().ToString("N");
                other["shareKey"] = otherKey;
                other["owner"] = OtherTester;
                other["plan"]!["id"] = Guid.NewGuid().ToString();
                var otherName = Path.GetFileName(mineFile).Replace("-" + shareKey[..8] + ".json", "-" + otherKey[..8] + ".json", StringComparison.Ordinal);
                otherName.Should().NotBe(Path.GetFileName(mineFile), "the file name carries the share key");
                await File.WriteAllTextAsync(Path.Combine(shareFolder, otherName), other.ToJsonString());

                // Importer testplan: the own file is «Din egen delte testplan»; the other tester's is «Ikke importert» → «Importer …».
                await page.GetByTestId("mt-import-plan").ClickAsync();
                var panel = page.GetByTestId("tpi");
                await Assertions.Expect(panel.GetByTestId("tpi-folder")).ToContainTextAsync($"Delingsmappe: {shareFolder}", new() { Timeout = 60000 });
                var own = panel.Locator($"[data-testid=tpi-file][data-name='{Path.GetFileName(mineFile)}']");
                await Assertions.Expect(own).ToHaveAttributeAsync("data-state", "own");
                await Assertions.Expect(own.GetByTestId("tpi-file-state")).ToHaveTextAsync("Din egen delte testplan");
                var theirs = panel.Locator($"[data-testid=tpi-file][data-name='{otherName}']");
                await Assertions.Expect(theirs).ToHaveAttributeAsync("data-state", "new");
                await Assertions.Expect(theirs).ToContainTextAsync($"delt av {OtherTester}");
                await Assertions.Expect(theirs.GetByTestId("tpi-file-state")).ToHaveTextAsync("Ikke importert");
                await ShotAsync(page, "5-import-list");
                await theirs.GetByTestId("tpi-file-shared").ClickAsync();
                var preview = panel.GetByTestId("tpi-shared");
                await Assertions.Expect(preview).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(preview.GetByTestId("tpi-shared-summary")).ToContainTextAsync($"Delt av {OtherTester}");
                await Assertions.Expect(preview.GetByTestId("tpi-shared-problem")).ToHaveCountAsync(0);
                await Assertions.Expect(preview.GetByTestId("tpi-own-apply")).ToHaveCountAsync(0); // a folder file becomes a copy that follows it
                await Assertions.Expect(preview.Locator("[data-testid=tpi-project] input:checked")).ToHaveCountAsync(1);
                Log("Shared import preview: " + (await preview.InnerTextAsync()).Replace('\n', ' '));
                await ShotAsync(page, "5-import-preview");
                await Assertions.Expect(preview.GetByTestId("tpi-shared-apply")).ToHaveTextAsync("Importer som kopi (kan ikke endres)");
                await preview.GetByTestId("tpi-shared-apply").ClickAsync();
                await ImportNoticeAsync(page, $"(versjon {other["revision"]} fra {OtherTester}) er importert som en kopi som ikke kan endres");
                await Assertions.Expect(theirs.GetByTestId("tpi-file-state")).ToContainTextAsync("Importert (versjon");
                await panel.GetByTestId("tpi-close").ClickAsync();

                // The copy: «Delt av PW Annen Tester»; it offers «Kopier testplan», not sharing, export or editing.
                await SearchPlansAsync(page, _stamp);
                var rows = page.Locator("[data-testid=mt-plan]", new() { Has = page.Locator(".msb-plan-name", new() { HasTextString = _stamp }) });
                await Assertions.Expect(rows).ToHaveCountAsync(2, new() { Timeout = 60000 });
                var copyOfTheirs = (await rows.EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.plan)")).Single(i => i != copy.Id);
                var badge = PlanRow(page, copyOfTheirs).GetByTestId("mt-plan-shared");
                await Assertions.Expect(badge).ToHaveTextAsync($"Delt av {OtherTester}");
                await Assertions.Expect(badge).ToHaveAttributeAsync("data-shared", "copy");
                await PlanRow(page, copyOfTheirs).GetByTestId("mt-plan-more-toggle").ClickAsync();
                await Assertions.Expect(PlanRow(page, copyOfTheirs).GetByTestId("mt-plan-copy")).ToBeVisibleAsync();
                await Assertions.Expect(PlanRow(page, copyOfTheirs).GetByTestId("mt-plan-share")).ToHaveCountAsync(0);
                await Assertions.Expect(PlanRow(page, copyOfTheirs).GetByTestId("mt-plan-export-json")).ToHaveCountAsync(0);
                await ShotAsync(page, "5-delt-av-row"); // the open menu closes when the page changes

                var (caseId, _) = await CaseAsync(copyOfTheirs, SearchCase);
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={copyOfTheirs}&case={Uri.EscapeDataString(caseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("mtp-shared-copy")).ToContainTextAsync($"Delt testplan fra {OtherTester}", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("mtp-shared-copy")).ToContainTextAsync("Den kan ikke endres her.");
                await Assertions.Expect(page.GetByTestId("mtp-shared-copy")).ToContainTextAsync("lage en kopi");
                await Assertions.Expect(page.GetByTestId("mtp-plan-shared")).ToHaveTextAsync($"Delt av {OtherTester}");
                await Assertions.Expect(page.GetByTestId("mtp-save")).ToHaveCountAsync(0); // the case is shown read-only: no Lagre
                await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mtp-new-case")).ToHaveAttributeAsync("aria-disabled", "true");
                await Assertions.Expect(page.GetByTestId("mtp-add-suite")).ToHaveAttributeAsync("aria-disabled", "true");
                await ShotAsync(page, "5-read-only");

                // To change it: «Kopier testplan» → an own plan without the «Delt av» mark.
                await OpenPlansAsync(page);
                await SearchPlansAsync(page, _stamp);
                await MenuAsync(page, copyOfTheirs, "mt-plan-copy");
                var dialog = PlanRow(page, copyOfTheirs).GetByTestId("mt-plan-copy-dialog");
                var editable = $"PW Endret kopi {_stamp}";
                await dialog.GetByTestId("mt-plan-copy-name").FillAsync(editable);
                await dialog.GetByTestId("mt-plan-copy-confirm").ClickAsync();
                await MessageAsync(page, $"«{editable}» er opprettet.");
                await SearchPlansAsync(page, editable);
                var editableRow = page.Locator("[data-testid=mt-plan]", new() { Has = page.Locator(".msb-plan-name", new() { HasTextString = editable }) });
                await Assertions.Expect(editableRow).ToHaveCountAsync(1, new() { Timeout = 60000 });
                await Assertions.Expect(editableRow.GetByTestId("mt-plan-shared")).ToHaveCountAsync(0);
                var editableId = (await editableRow.GetAttributeAsync("data-plan"))!;
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={editableId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("mtp-shared-copy")).ToHaveCountAsync(0);
                await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mtp-new-case")).Not.ToHaveAttributeAsync("aria-disabled", "true");
                await ShotAsync(page, "5-copy-is-editable");

                // Slutt å dele testplanen: the own file is removed; the plan stays (and the other tester's copy stays theirs).
                await OpenPlansAsync(page);
                await SearchPlansAsync(page, copy.Name);
                await PlanRow(page, copy.Id).GetByTestId("mt-plan-more-toggle").ClickAsync();
                await Assertions.Expect(PlanRow(page, copy.Id).GetByTestId("mt-plan-share")).ToContainTextAsync("Slutt å dele testplanen");
                await PlanRow(page, copy.Id).GetByTestId("mt-plan-share").ClickAsync();
                await MessageAsync(page, "er fjernet fra delingsmappen");
                await Assertions.Expect(PlanRow(page, copy.Id).GetByTestId("mt-plan-shared")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                File.Exists(mineFile).Should().BeFalse("«Slutt å dele» removes the plan's file");
                await ShotAsync(page, "5-unshared");
            });
        }
        finally
        {
            var restored = await ApiAsync("PUT", "/api/test-plan-suggestions/protected-plans/sharing", new { folder = origin == "saved" ? previousFolder : null });
            Log($"Sharing folder restored: «{restored["folder"]}» ({restored["origin"]})");
            try { Directory.Delete(shareFolder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── 6. «Kilden er endret» after a changed version ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Acceptance scenario 7 of SkoleService's specification (User Story 1) in the real M2LB.zip, and the same scenario in the changed version.</summary>
    private const string ScenarioBefore = "7. **Given** a report without a child identifier, **When** it arrives, **Then** it is rejected\n   with reason \"missing identifier\".";
    private const string ChangedReason = "missing child identifier (PW changed version)";
    private const string ScenarioAfter = "7. **Given** a report without a child identifier, **When** it arrives, **Then** it is rejected\n   with reason \"" + ChangedReason + "\".";
    private const string SkoleSpec = "SkoleService/specs/001-skoleservice/spec.md";

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_changed_scenario_in_a_new_M2LB_version_marks_the_case_and_its_new_text_is_a_proposal_until_accepted()
    {
        var page = await NewPageAsync();
        var changedFolder = Path.Combine(Path.GetTempPath(), "birknext-pw-tj-changed-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await JourneyAsync(page, "6-source-changed", async () =>
            {
                await ImportM2lbAsync(page);

                // An own plan with the SkoleService scenario «… without a child identifier … missing identifier», prepared as a case.
                var planName = $"PW Kildeendring SkoleService {_stamp}";
                var planId = await NewEmptyPlanAsync(page, planName);
                var scenario = await DiscoverSkoleServiceScenarioAsync(page);
                Log("Scenario: " + (await scenario.InnerTextAsync()).Replace('\n', ' '));
                await scenario.GetByTestId("mtd-select").CheckAsync();
                await page.GetByTestId("mtd-add-plan").SelectOptionAsync(planId);
                await page.GetByTestId("mtd-add-to-plan").ClickAsync();
                await Assertions.Expect(page.GetByTestId("asp-dialog")).ToBeVisibleAsync(new() { Timeout = 30000 });
                await page.GetByTestId("asp-add").ClickAsync();
                await Assertions.Expect(page.GetByTestId("asp-notice")).ToContainTextAsync("lagt til", new() { Timeout = 60000 });
                await page.GetByTestId("asp-close").ClickAsync();

                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                var planned = page.GetByTestId("mtp-planned-item").First;
                await Assertions.Expect(planned).ToBeVisibleAsync(new() { Timeout = 60000 });
                await planned.GetByTestId("mtp-planned-prepare").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Testtilfellet er forberedt", new() { Timeout = 60000 });
                var (caseId, prepared) = await CaseAsync(planId, "missing identifier");
                var expectedBefore = prepared["generated"]!["expectedResult"]?.ToString();
                Log($"Case {caseId}: expected «{expectedBefore}»");
                expectedBefore.Should().Contain("missing identifier").And.NotContain(ChangedReason);
                var revisionBefore = (await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}"))["revision"]!.GetValue<int>();
                await ShotAsync(page, "6-case-prepared");

                // A changed version: a copy of the real M2LB.zip with this one scenario's text changed (the original is untouched).
                var archive = Environment.GetEnvironmentVariable(RealM2lbImport.ArchiveVariable)!;
                var originalHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(archive)));
                Directory.CreateDirectory(changedFolder);
                var changedZip = Path.Combine(changedFolder, "M2LB-changed.zip");
                File.Copy(archive, changedZip);
                using (var zip = System.IO.Compression.ZipFile.Open(changedZip, System.IO.Compression.ZipArchiveMode.Update))
                {
                    var entry = zip.GetEntry(SkoleSpec);
                    entry.Should().NotBeNull();
                    string text;
                    using (var reader = new StreamReader(entry!.Open())) text = await reader.ReadToEndAsync();
                    Regex.Matches(text, Regex.Escape(ScenarioBefore)).Count.Should().Be(1, "scenario 7 is in the real specification once");
                    entry.Delete();
                    var replaced = zip.CreateEntry(SkoleSpec);
                    await using var writer = new StreamWriter(replaced.Open(), new System.Text.UTF8Encoding(false));
                    await writer.WriteAsync(text.Replace(ScenarioBefore, ScenarioAfter, StringComparison.Ordinal));
                }

                // Import it as a new version of the same M2LB project (Project Sources, as RealM2lbImport).
                var states = await ImportArchiveAsync(page, Path.Combine(changedFolder, "source"), changedZip);
                Log("Changed version import: " + string.Join(" | ", states));
                // 2026-12-14 (status honesty): a real M2LB ZIP may be imported «med merknader»; what matters is that it IS imported as a new version,
                // never «AlreadyImported».
                states.Should().Contain(s => s == "M2LB.zip=Imported" || s == "M2LB.zip=ImportedWithNotes", "the changed archive is a new version");

                // The plan says a new source version is imported; the tester reads it in Finn og forstå (as the chip's text says).
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("mtp-source-changed")).ToBeVisibleAsync(new() { Timeout = 120000 });
                Log("Chip after import: " + await page.GetByTestId("mtp-source-changed").GetAttributeAsync("title"));
                var rediscovered = await DiscoverSkoleServiceScenarioAsync(page);
                Log("Scenario in the new version: " + (await rediscovered.InnerTextAsync()).Replace('\n', ' '));

                // The plan: «Kildegrunnlaget er endret»; Kildeendringer shows the case with the old and the new text.
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={planId}&case={Uri.EscapeDataString(caseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("mtp-source-changed")).ToContainTextAsync("Kildegrunnlaget er endret", new() { Timeout = 120000 });
                Log("Chip after reading the new version: " + await page.GetByTestId("mtp-source-changed").GetAttributeAsync("title"));
                await ShotAsync(page, "6-source-changed-chip");
                await page.GetByTestId("mtp-source-changed").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=mtp-tool][data-tool=changes]")).ToHaveAttributeAsync("aria-pressed", "true");
                var change = page.Locator($"[data-testid=mtp-change][data-case='{caseId}']");
                await Assertions.Expect(change).ToHaveCountAsync(1, new() { Timeout = 120000 });
                Log("Kildeendringer: " + (await page.GetByTestId("mtp-changes").InnerTextAsync()).Replace('\n', ' '));
                await change.Locator("summary").ClickAsync();
                await Assertions.Expect(change.Locator("ins").Filter(new() { HasTextString = ChangedReason })).Not.ToHaveCountAsync(0, new() { Timeout = 30000 });
                await Assertions.Expect(change.Locator("del").Filter(new() { HasTextString = "missing identifier" })).Not.ToHaveCountAsync(0);
                await Assertions.Expect(page.GetByTestId("mtp-refresh")).ToHaveTextAsync("Oppdater planen fra gjeldende kilde");
                await ShotAsync(page, "6-proposal");

                // A proposal: nothing in the plan has changed yet.
                var untouched = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
                untouched["revision"]!.GetValue<int>().Should().Be(revisionBefore, "showing the change does not change the plan");
                (await CaseAsync(planId, "missing identifier")).Case["generated"]!["expectedResult"]!.ToString().Should().Be(expectedBefore);

                // Accept: the plan follows the current source, and the case has the new text.
                await page.GetByTestId("mtp-refresh").ClickAsync();
                await Assertions.Expect(page.Locator($"[data-testid=mtp-change][data-case='{caseId}']")).ToHaveCountAsync(0, new() { Timeout = 120000 });
                var accepted = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
                accepted["revision"]!.GetValue<int>().Should().BeGreaterThan(revisionBefore);
                var (newCaseId, after) = await CaseAsync(planId, ChangedReason);
                Log($"Case after accepting: {caseId} → {newCaseId} · expected «{after["generated"]!["expectedResult"]}» · review {after["review"]}");
                Log("Planned scenarios after accepting: " + string.Join(", ", (accepted["plannedScenarios"]?.AsArray() ?? new JsonArray()).Select(x => x?["scenarioId"]?.ToString())));
                after["generated"]!["expectedResult"]!.ToString().Should().Contain(ChangedReason);
                // The case follows the scenario of the new import (its id is the new scenario's id); the link to it uses that id.
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plan?draft={planId}&case={Uri.EscapeDataString(newCaseId)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("mtp-editor").GetByTestId("mtp-expected")).ToHaveValueAsync(new Regex(Regex.Escape(ChangedReason)), new() { Timeout = 60000 });
                await ShotAsync(page, "6-accepted");
                // The plan still has one scenario with its case: the accepted scenario is not shown again as «Planlagt – ikke klargjort».
                var counts = (await page.GetByTestId("mtp-plan-counts").InnerTextAsync()).Trim();
                var unprepared = await page.GetByTestId("mtp-planned-item").AllInnerTextsAsync();
                Log($"After accepting: «{counts}» · planned, not prepared: {string.Join(" | ", unprepared.Select(t => t.Replace('\n', ' ')))}");
                if (!counts.StartsWith("1 scenario ·", StringComparison.Ordinal) || unprepared.Count > 0)
                    _defects.Add($"After «Oppdater planen fra gjeldende kilde» the plan shows «{counts}» and {unprepared.Count} «Planlagt – ikke klargjort» item(s) for a scenario whose case was just updated (before: 1 scenario · 1 testtilfelle)");

                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(archive))).Should().Be(originalHash, "the real M2LB.zip is untouched");
            });
        }
        finally { try { Directory.Delete(changedFolder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>Finn og forstå → module SkoleService → its specification → scenario AC 7 · US1 («… without a child identifier»). Discovery runs
    /// for the project's current source version, so after a new import this is also how a tester reads the new version.</summary>
    private static async Task<ILocator> DiscoverSkoleServiceScenarioAsync(IPage page)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        var skole = (await page.Locator("[data-testid=ssp-module] option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent.trim()])"))
            .First(o => o[1].Contains("SkoleService"));
        await page.GetByTestId("ssp-module").SelectOptionAsync(skole[0]);
        await SyntheticProjects.ChooseSpecificationAsync(page);
        await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 300000 });
        var allKinds = page.Locator("[data-testid=mtd-kind-view-option][data-view=All]");
        if (await allKinds.CountAsync() > 0 && await allKinds.GetAttributeAsync("aria-checked") != "true")
            await allKinds.ClickAsync();
        if (await allKinds.CountAsync() > 0)
            await Assertions.Expect(allKinds).ToHaveAttributeAsync("aria-checked", "true", new() { Timeout = 60000 });
        await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        await page.GetByTestId("mtd-story").First.WaitForAsync(new() { Timeout = 240000 });
        var scenario = page.Locator("[data-testid=mtd-scenario]", new() { HasText = "It arrives when a report without a child identifier" }).First; // AC 7 · US1
        if (!await scenario.IsVisibleAsync()) await page.GetByTestId("mtd-story").First.ClickAsync();
        if (!await scenario.IsVisibleAsync() && await page.GetByTestId("mtd-groups-expand").CountAsync() > 0) await page.GetByTestId("mtd-groups-expand").ClickAsync();
        await scenario.WaitForAsync(new() { Timeout = 120000 });
        return scenario;
    }

    /// <summary>Manual Testing → Testplaner → «+ Ny testplan» → empty (as CoreTesterJourneyWorkflowTests).</summary>
    private async Task<string> NewEmptyPlanAsync(IPage page, string name)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plans?create=new", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("mt-new-plan-form")).ToBeVisibleAsync(new() { Timeout = 240000 });
        await page.GetByTestId("mt-new-plan-name").FillAsync(name);
        await page.GetByTestId("mt-new-plan-empty").CheckAsync();
        await page.GetByTestId("mt-new-plan-create").ClickAsync();
        var done = page.GetByTestId("mt-new-plan-done");
        await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
        var id = Regex.Match((await done.GetByTestId("mt-new-plan-open").GetAttributeAsync("href"))!, @"draft=([^&]+)").Groups[1].Value;
        Log($"Plan «{name}» = {id}");
        return id;
    }

    /// <summary>The M2LB project source pointed at <paramref name="folder"/> with <paramref name="archive"/> as M2LB.zip (and the component ZIPs),
    /// imported through Project Sources as <see cref="RealM2lbImport.ImportAsync"/> does. Returns the queue states.</summary>
    private static async Task<string[]> ImportArchiveAsync(IPage page, string folder, string archive)
    {
        var components = (Environment.GetEnvironmentVariable(RealM2lbImport.ComponentsVariable) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Directory.CreateDirectory(folder);
        File.Copy(archive, Path.Combine(folder, "M2LB.zip"), true);
        var names = new List<string>();
        foreach (var c in components)
        {
            var name = Regex.Replace(Path.GetFileNameWithoutExtension(c), @"\s*\(\d+\)$", "");
            names.Add(name);
            File.Copy(c, Path.Combine(folder, name + ".zip"), true);
        }
        var definition = new
        {
            project = new
            {
                key = "m2lb", projectName = "M2LB", folder,
                sources = new object[] { new { name = "M2LB", kind = "Project", zipFile = "M2LB.zip", roles = new[] { "PrimaryApplicationSource" }, specFormat = "SpecKit" } }
                    .Concat(names.Select(n => (object)new { name = n, kind = "Component", zipFile = n + ".zip", roles = new[] { "SupportingSource" }, specFormat = "SpecKit" })).ToArray(),
            },
        };
        var saved = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/project-sources/m2lb", new()
        {
            DataString = JsonSerializer.Serialize(definition), Headers = new Dictionary<string, string>(Headers) { ["Content-Type"] = "application/json" },
        });
        saved.Ok.Should().BeTrue(await saved.TextAsync());
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("pi-header-folder").ClickAsync();
        await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
        if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync("m2lb");
        var m2lbChip = page.Locator("[data-testid=psi-chip][data-file='M2LB.zip']");
        await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
        await page.WaitForTimeoutAsync(1000);
        if (await m2lbChip.GetAttributeAsync("aria-pressed") != "true") await m2lbChip.ClickAsync();
        await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 30000 });
        if (names.Count > 0)
        {
            await page.Locator("[data-testid=psi-tabs] [data-key=Component]").ClickAsync();
            foreach (var n in names)
            {
                var chip = page.Locator($"[data-testid=psi-chip][data-file='{n}.zip']");
                await Assertions.Expect(chip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
                if (await chip.GetAttributeAsync("aria-pressed") != "true") await chip.ClickAsync();
            }
        }
        await page.GetByTestId("psi-import").ClickAsync();
        await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 1200000 });
        var states = await page.GetByTestId("psi-queue-item").EvaluateAllAsync<string[]>("is => is.map(i => i.dataset.file + '=' + i.dataset.state)");
        states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=ImportedWithNotes") || s.EndsWith("=AlreadyImported"), "imported (a real ZIP may carry notes, 2026-12-13 status honesty) or already imported");
        await page.GetByTestId("psi-close").ClickAsync();
        await RealM2lbImport.MakeCurrentAsync(page);
        return states;
    }


    // ── 7. Archive, restore and delete → what the Verktøy pages show ──────────────────────────────────────────────────────────────────

    private const string ArchivedTip = "Archived in Testplaner. Restore it there to run it.";
    private const string Us52881Plan = "US 52881 – kodemappinger via API Quality Review";
    private const string PipelinePlan = "M2LB – Sikkerhetsskanning i pipelines (MSDO, Trivy, nattlig rescan)";
    private const string RenovatePlan = "M2LB – Renovate-regler for skolenærvær-modulene";
    private const string RenovateSeed = "m2lb-renovate-skolenaervaer";
    private const string ToolProfileId = "pw-tester-journeys-tools";

    /// <summary>A Verktøy page that lists testplans: where it is, what shows it has loaded, the row's test id (rows carry data-plan), its section.</summary>
    private sealed record ToolPage(string Name, string Url, string Ready, string Row, string Section, string Error);

    private static readonly ToolPage[] ToolPages =
    [
        new("API Quality Review · Automated testplans", "/api-quality-review?view=testplaner", "[data-testid=atp-plan], [data-testid=atp-none], [data-testid=atp-error], [data-testid=aqr-automation-no-environment]", "atp-plan", "aqr-testplans", "atp-error"),
        new("API Quality Review · Testplans checked by API review", "/api-quality-review?view=api-review", "[data-testid=arc-plan], [data-testid=arc-none], [data-testid=arc-error]", "arc-plan", "aqr-review-checked", "arc-error"),
        new("Performance Test Review · Automated testplans", "/performance-test-review?view=testplans", "[data-testid=ptp-plan], [data-testid=ptp-none], [data-testid=ptp-empty], [data-testid=ptp-error]", "ptp-plan", "pt-testplans", "ptp-error"),
        new("Frontend Quality Review · Automated testplans", "/frontend-quality-review?view=testplans", "[data-testid=fqt-plan], [data-testid=fqt-none], [data-testid=fqt-empty], [data-testid=fqt-error]", "fqt-plan", "fqr-testplans", "fqt-error"),
        new("Pipeline Review · Testplans", "/pipeline-review?view=testplans", "[data-testid=prt-plan], [data-testid=prt-none], [data-testid=prt-error]", "prt-plan", "pr-testplans", "prt-error"),
        new("UI Test Automation · From test plan", "/ui-test-automation?tab=plans", "[data-testid=uta-plan-select], [data-testid=uta-no-environment], [data-testid=uta-error]", "uta", "uta-tabpanel", "uta-error"),
    ];

    /// <summary>A Target Environment that reaches nothing (the host does not resolve), set once per tab: AQR and UI Test Automation list plans only
    /// with an active environment. No tool is run in these journeys.</summary>
    private async Task UseStandInEnvironmentAsync() => await _fixture.Context.AddInitScriptAsync($$"""
        if (!sessionStorage.getItem('pw-tj-tools')) {
          sessionStorage.setItem('pw-tj-tools', '1');
          localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ToolProfileId}}', profiles: [{ id: '{{ToolProfileId}}',
            name: 'PW lokal stand-in', environmentType: 'Development', targetUrl: 'https://m2lb.standin.invalid/',
            authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
        }
        """);

    private static async Task OpenTechnicalPlansAsync(IPage page, bool archived = false)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans{(archived ? "?plans=archived" : "")}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId(archived ? "mt-plans-archived" : "mt-plans-active")).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 240000 });
    }

    /// <summary>The Testplaner confirmation on Technical Testing (the _defects pattern of <see cref="MessageAsync"/>).</summary>
    private async Task TechnicalMessageAsync(IPage page, string text)
    {
        await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        try { await Assertions.Expect(page.GetByTestId("mt-plans-message")).ToContainTextAsync(text, new() { Timeout = 30000 }); }
        catch (PlaywrightException)
        {
            var shown = await page.GetByTestId("mt-plans-message").CountAsync() > 0 ? await page.GetByTestId("mt-plans-message").InnerTextAsync() : "(no mt-plans-message)";
            _defects.Add($"Testplaner (Teknisk testing) did not confirm «{text}»; shown: {shown}");
            Log($"DEFECT: Testplaner (Teknisk testing) did not confirm «{text}»; shown: {shown}");
        }
    }

    private static ILocator NamedPlanRow(IPage page, string name) =>
        page.Locator("[data-testid=mt-plan]", new() { Has = page.Locator(".msb-plan-name", new() { HasTextRegex = new Regex("^\\s*" + Regex.Escape(name) + "\\s*$") }) });

    /// <summary>«Kopier testplan» on the seeded plan <paramref name="seeded"/> in Technical Testing → Testplaner; returns the copy's id.</summary>
    private async Task<string> CopyTechnicalSeededPlanAsync(IPage page, string seeded, string name)
    {
        await OpenTechnicalPlansAsync(page);
        await SearchPlansAsync(page, seeded);
        var source = NamedPlanRow(page, seeded).Filter(new() { Has = page.GetByTestId("mt-plan-seeded") }).First;
        await Assertions.Expect(source).ToBeVisibleAsync(new() { Timeout = 120000 });
        var sourceId = (await source.GetAttributeAsync("data-plan"))!;
        await MenuAsync(page, sourceId, "mt-plan-copy");
        var dialog = PlanRow(page, sourceId).GetByTestId("mt-plan-copy-dialog");
        await Assertions.Expect(dialog.GetByTestId("mt-plan-copy-preview")).ToContainTextAsync($"Fra «{seeded}»", new() { Timeout = 60000 });
        await dialog.GetByTestId("mt-plan-copy-name").FillAsync(name);
        await dialog.GetByTestId("mt-plan-copy-confirm").ClickAsync();
        await TechnicalMessageAsync(page, $"«{name}» er opprettet. Alle scenarioer er Ikke kjørt.");
        await SearchPlansAsync(page, name);
        var row = NamedPlanRow(page, name);
        await Assertions.Expect(row).ToHaveCountAsync(1, new() { Timeout = 60000 });
        var id = (await row.GetAttributeAsync("data-plan"))!;
        Log($"Copy of «{seeded}» ({sourceId}): «{name}» = {id} · {(await row.GetByTestId("mt-plan-facts").InnerTextAsync()).Trim()} · run links: "
            + string.Join(", ", await row.GetByTestId("mt-plan-run-automated").EvaluateAllAsync<string[]>("ls => ls.map(l => l.dataset.tool + ' → ' + l.getAttribute('href'))")));
        return id;
    }

    /// <summary>Testplaner (Teknisk testing) → ⋯ → Arkiver / Gjenopprett / Slett … (Slett asks for the name).</summary>
    private async Task LifecycleAsync(IPage page, string id, string name, string action)
    {
        await OpenTechnicalPlansAsync(page, archived: action != "archive");
        if (action == "archive") await SearchPlansAsync(page, name); // Arkiverte has no search; it lists every archived plan
        await Assertions.Expect(PlanRow(page, id)).ToBeVisibleAsync(new() { Timeout = 60000 });
        switch (action)
        {
            case "archive":
                await MenuAsync(page, id, "mt-plan-archive");
                await TechnicalMessageAsync(page, $"«{name}» er arkivert. Du finner den under Arkiverte.");
                break;
            case "restore":
                await PlanRow(page, id).GetByTestId("mt-plan-more-toggle").ClickAsync();
                await Assertions.Expect(PlanRow(page, id).GetByTestId("mt-plan-unarchive")).ToHaveTextAsync("Gjenopprett");
                await PlanRow(page, id).GetByTestId("mt-plan-unarchive").ClickAsync();
                await TechnicalMessageAsync(page, $"«{name}» er gjenopprettet.");
                break;
            case "delete":
                await PlanRow(page, id).GetByTestId("mt-plan-more-toggle").ClickAsync();
                await Assertions.Expect(PlanRow(page, id).GetByTestId("mt-plan-delete")).ToContainTextAsync("Slett");
                await PlanRow(page, id).GetByTestId("mt-plan-delete").ClickAsync();
                var confirm = PlanRow(page, id).GetByTestId("mt-plan-delete-confirm");
                await Assertions.Expect(confirm).ToContainTextAsync($"Slett «{name}»?");
                await Assertions.Expect(confirm.GetByTestId("mt-plan-delete-yes")).ToBeDisabledAsync(); // until the name is typed
                await confirm.GetByTestId("mt-plan-delete-name").FillAsync(name);
                await Assertions.Expect(confirm.GetByTestId("mt-plan-delete-yes")).ToBeEnabledAsync();
                await confirm.GetByTestId("mt-plan-delete-yes").ClickAsync();
                await TechnicalMessageAsync(page, $"«{name}» er slettet.");
                break;
        }
        await Assertions.Expect(PlanRow(page, id)).ToHaveCountAsync(0, new() { Timeout = 60000 }); // gone from this view
        Log($"{action}: «{name}»");
    }

    /// <summary>Opens a Verktøy page and narrows its list to this run's plans; the row of plan <paramref name="id"/> (UI Test Automation: its option).</summary>
    private async Task<ILocator> ToolRowAsync(IPage page, ToolPage tool, string id)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}{tool.Url}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator(tool.Ready).First.WaitForAsync(new() { Timeout = 300000 });
        if (tool.Row == "uta") return page.Locator($"[data-testid=uta-plan-select] option[value='{id}']");
        var search = page.GetByTestId(tool.Section).Locator("input[type=search]").First;
        if (await search.CountAsync() > 0 && await search.IsVisibleAsync()) await search.FillAsync(_stamp);
        return page.Locator($"[data-testid={tool.Row}][data-plan='{id}']");
    }

    private async Task<bool> ListedAsync(ILocator row, bool expected)
    {
        if (expected)
        {
            try { await Assertions.Expect(row).ToHaveCountAsync(1, new() { Timeout = 60000 }); } catch (PlaywrightException) { }
        }
        return await row.CountAsync() > 0;
    }

    /// <summary>What the page shows for the plan while it is archived (or restored): the archived mark, the reason, and no way to select or run it.</summary>
    private async Task<string> ExpectToolStateAsync(IPage page, ToolPage tool, ILocator row, string name, bool archived)
    {
        if (tool.Row == "uta")
        {
            var label = (await row.InnerTextAsync()).Trim();
            if (archived) label.Should().Contain(" · archived", $"{tool.Name} marks the archived plan");
            else label.Should().NotContain("archived");
            await page.GetByTestId("uta-plan-select").SelectOptionAsync(await row.GetAttributeAsync("value") ?? "");
            if (archived)
            {
                await Assertions.Expect(page.GetByTestId("uta-plan-archived")).ToContainTextAsync("This test plan is archived", new() { Timeout = 60000 });
                if (await page.GetByTestId("uta-link").CountAsync() > 0) await Assertions.Expect(page.GetByTestId("uta-link")).ToBeDisabledAsync();
                var enabledChecks = await page.Locator("[data-testid^=uta-check-]:not([disabled])").CountAsync();
                enabledChecks.Should().Be(0, "nothing new can be chosen in an archived plan");
            }
            else
            {
                await Assertions.Expect(page.GetByTestId("uta-plan-archived")).ToHaveCountAsync(0, new() { Timeout = 60000 });
                await page.Locator("[data-testid^=uta-item-], [data-testid=uta-status], [data-testid=uta-error]").First.WaitForAsync(new() { Timeout = 60000 });
                var enabledChecks = await page.Locator("[data-testid^=uta-check-]:not([disabled])").CountAsync();
                Log($"{tool.Name}: {enabledChecks} items can be chosen again");
                enabledChecks.Should().BeGreaterThan(0, "a restored plan's items can be chosen again");
            }
            return label;
        }
        if (archived)
        {
            await Assertions.Expect(row).ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 60000 });
            await Assertions.Expect(row).ToHaveAttributeAsync("title", ArchivedTip);
            await Assertions.Expect(row.GetByTestId($"{tool.Row}-archived")).ToHaveTextAsync("Archived");
        }
        else
        {
            await Assertions.Expect(row).Not.ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 60000 });
            await Assertions.Expect(row.GetByTestId($"{tool.Row}-archived")).ToHaveCountAsync(0);
        }
        switch (tool.Row)
        {
            case "atp-plan":
                if (archived) await Assertions.Expect(row.GetByTestId("atp-plan-toggle")).ToBeDisabledAsync();
                else
                {
                    await Assertions.Expect(row.GetByTestId("atp-plan-toggle")).ToBeEnabledAsync();
                    if (!await row.GetByTestId("atp-plan-toggle").IsCheckedAsync()) await row.GetByTestId("atp-plan-toggle").CheckAsync(); // selected (stored) for the run
                    await Assertions.Expect(row.GetByTestId("atp-plan-toggle")).ToBeCheckedAsync();
                }
                break;
            case "arc-plan" or "ptp-plan" or "fqt-plan":
                if (archived) await Assertions.Expect(row).ToHaveAttributeAsync("aria-disabled", "true");
                else await Assertions.Expect(row).Not.ToHaveAttributeAsync("aria-disabled", "true");
                if (tool.Row == "ptp-plan" && archived) await Assertions.Expect(row.GetByTestId("ptp-case-run")).ToHaveCountAsync(0);
                if (tool.Row == "fqt-plan" && archived)
                    foreach (var record in await row.GetByTestId("fqt-case-record").AllAsync()) await Assertions.Expect(record).ToBeDisabledAsync();
                break;
            case "prt-plan":
                if (archived) await Assertions.Expect(row).ToHaveAttributeAsync("aria-disabled", "true");
                var recordButton = page.GetByTestId("prt-record");
                Log($"{tool.Name}: «{(await recordButton.InnerTextAsync()).Trim()}» enabled={await recordButton.IsEnabledAsync()} title=«{await recordButton.GetAttributeAsync("title")}» (writes only to active plans)");
                break;
        }
        return (await row.InnerTextAsync()).Replace('\n', ' ').Trim();
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Archived_copies_of_automated_seeded_plans_cannot_be_run_in_the_tools_restored_ones_can_and_deleted_ones_are_gone()
    {
        await UseStandInEnvironmentAsync();
        var page = await NewPageAsync();
        await JourneyAsync(page, "7-tools-lifecycle", async () =>
        {
            await ImportM2lbAsync(page);

            // 1. Two copies (the seeded plans themselves stay untouched for other journeys).
            var copies = new List<(string Id, string Name, string Seeded)>
            {
                (await CopyTechnicalSeededPlanAsync(page, Us52881Plan, $"PW US 52881 kopi {_stamp}"), $"PW US 52881 kopi {_stamp}", Us52881Plan),
                (await CopyTechnicalSeededPlanAsync(page, PipelinePlan, $"PW Sikkerhetsskanning kopi {_stamp}"), $"PW Sikkerhetsskanning kopi {_stamp}", PipelinePlan),
            };
            var expectedTools = new Dictionary<string, string[]>
            {
                [Us52881Plan] = ["atp-plan", "uta"],      // AQR lists the plan's API cases; UI Test Automation lists every plan
                [PipelinePlan] = ["prt-plan", "uta"],     // Pipeline Review lists cases that name its checks
            };
            var listed = new Dictionary<string, List<ToolPage>>();
            foreach (var (id, name, seeded) in copies)
            {
                listed[id] = [];
                foreach (var tool in ToolPages)
                {
                    var expected = expectedTools[seeded].Contains(tool.Row);
                    var row = await ToolRowAsync(page, tool, id);
                    var isListed = await ListedAsync(row, expected);
                    Log($"Listed? {tool.Name} · «{name}»: {isListed} (expected {expected})");
                    if (isListed) { listed[id].Add(tool); Log("  " + await ExpectToolStateAsync(page, tool, row, name, archived: false)); }
                    else if (expected) _defects.Add($"{tool.Name} does not list the copy «{name}» of «{seeded}»");
                    await Assertions.Expect(page.GetByTestId(tool.Error)).ToHaveCountAsync(0);
                }
            }
            await ShotAsync(page, "7-listed");

            // 2. Archive: every page that listed a copy shows it as archived, with the reason, and it cannot be selected or run.
            foreach (var (id, name, _) in copies) await LifecycleAsync(page, id, name, "archive");
            foreach (var (id, name, _) in copies)
                foreach (var tool in listed[id])
                {
                    var row = await ToolRowAsync(page, tool, id);
                    if (!await ListedAsync(row, true))
                    {
                        var finding = $"{tool.Name} no longer lists the archived «{name}» at all (no archived mark, no reason)";
                        if (tool.Row == "uta") Log("FINDING: " + finding + " — UI Test Automation lists an archived plan only when it has chosen items");
                        else _defects.Add(finding);
                        continue;
                    }
                    Log($"Archived · {tool.Name}: " + await ExpectToolStateAsync(page, tool, row, name, archived: true));
                    await ShotAsync(page, $"7-archived-{tool.Row}-{copies.FindIndex(c => c.Id == id)}");
                }

            // 3. Gjenopprett: selectable (and runnable) again on the same pages.
            foreach (var (id, name, _) in copies) await LifecycleAsync(page, id, name, "restore");
            foreach (var (id, name, _) in copies)
                foreach (var tool in listed[id])
                {
                    var row = await ToolRowAsync(page, tool, id);
                    (await ListedAsync(row, true)).Should().BeTrue($"{tool.Name} lists the restored «{name}» again");
                    Log($"Restored · {tool.Name}: " + await ExpectToolStateAsync(page, tool, row, name, archived: false));
                }
            await ShotAsync(page, "7-restored");

            // The restored copy is used: Pipeline Review «Record in testplans» writes its results, and Testgjennomføring of the copy shows them.
            var pipeline = copies[1];
            var prtRow = await ToolRowAsync(page, ToolPages[4], pipeline.Id);
            await Assertions.Expect(prtRow).ToHaveCountAsync(1, new() { Timeout = 60000 });
            var record = page.GetByTestId("prt-record");
            await Assertions.Expect(record).ToBeEnabledAsync(new() { Timeout = 60000 });
            await record.ClickAsync();
            await Assertions.Expect(page.GetByTestId("prt-notice")).ToContainTextAsync(new Regex("Recorded|already recorded"), new() { Timeout = 120000 });
            Log("Pipeline Review: " + (await page.GetByTestId("prt-notice").InnerTextAsync()).Trim() + " · cases: "
                + string.Join(", ", await prtRow.GetByTestId("prt-case").EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.case + ' now=' + c.dataset.now + ' recorded=' + c.dataset.recorded)")));
            await ShotAsync(page, "7-pipeline-recorded");
            var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{pipeline.Id}/execution");
            var byPipeline = execution["occurrences"]!.AsArray().SelectMany(o => o!["cases"]?.AsArray() ?? new JsonArray())
                .Where(c => c?["latest"]?["by"]?.ToString() == "Pipeline Review").Select(c => $"{c!["caseId"] ?? c["id"]}={c["latest"]!["status"]}").ToList();
            Log("Results on the restored copy by Pipeline Review: " + string.Join(", ", byPipeline));
            byPipeline.Should().NotBeEmpty("«Record in testplans» writes the results on the restored copy");
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={pipeline.Id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mtx-summary").WaitForAsync(new() { Timeout = 240000 });
            var counts = (await page.GetByTestId("mtx-counts").InnerTextAsync()).Trim();
            Log("Testgjennomføring of the restored copy: " + counts);
            var done = Regex.Matches(counts, @"(\d+) (bestått|feilet|blokkert)").Sum(m => int.Parse(m.Groups[1].Value));
            done.Should().BeGreaterThan(0, $"Testgjennomføring shows the recorded results ({counts})");
            await ShotAsync(page, "7-pipeline-in-testgjennomforing");

            // 4. Slett (archive first: Slett is offered under Arkiverte): gone from every tool page, and no page errs on the missing plan —
            //    API Quality Review still has the US 52881 copy in its stored selection (it was ticked above).
            foreach (var (id, name, _) in copies) { await LifecycleAsync(page, id, name, "archive"); await LifecycleAsync(page, id, name, "delete"); }
            foreach (var (id, name, _) in copies)
                foreach (var tool in ToolPages)
                {
                    var row = await ToolRowAsync(page, tool, id);
                    await Assertions.Expect(row).ToHaveCountAsync(0, new() { Timeout = 30000 });
                    await Assertions.Expect(page.GetByTestId(tool.Error)).ToHaveCountAsync(0);
                    if (tool.Row == "atp-plan" && await page.GetByTestId("atp-plans-count").CountAsync() > 0)
                        Log($"After delete · {tool.Name}: «{(await page.GetByTestId("atp-plans-count").InnerTextAsync()).Trim()}»");
                }
            await ShotAsync(page, "7-deleted");

            // A link to the deleted plan (as «Kjør i API Quality Review» made it) — without autorun, so nothing is sent.
            var deleted = copies[0];
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review?view=testplaner&plan={deleted.Id}#testplaner", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator(ToolPages[0].Ready).First.WaitForAsync(new() { Timeout = 300000 });
            await Assertions.Expect(page.GetByTestId("atp-error")).ToHaveCountAsync(0);
            var count = await page.GetByTestId("atp-plans-count").CountAsync() > 0 ? (await page.GetByTestId("atp-plans-count").InnerTextAsync()).Trim() : "(no count)";
            var selected = await page.Locator("[data-testid=atp-plan] [data-testid=atp-plan-toggle]:checked").CountAsync();
            Log($"Link to the deleted plan: «{count}» · {selected} plan(s) ticked · body mentions it: {(await page.GetByTestId("aqr-testplans").InnerTextAsync()).Contains("not found", StringComparison.OrdinalIgnoreCase)}");
            await ShotAsync(page, "7-link-to-deleted");
            // 2026-12-12 (D4 fixed): the page names the problem and shows the earlier choice; with «&autorun=1» nothing is run.
            var notice = page.GetByTestId("atp-linked-missing");
            if (await notice.CountAsync() == 0)
                _defects.Add($"API Quality Review opened with ?plan=<deleted plan> silently selects {selected} other testplans («{count}») instead of saying the plan is gone");
            else
            {
                await Assertions.Expect(notice).ToContainTextAsync("no longer exists");
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review?view=testplaner&plan={deleted.Id}&autorun=1#testplaner", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("atp-linked-missing")).ToContainTextAsync("Nothing was run automatically", new() { Timeout = 300000 });
                await Assertions.Expect(page.GetByTestId("atp-autorun-done")).ToHaveCountAsync(0);
            }
        });
    }

    // ── 8. A seeded automated plan: delete → gone in Dependency Review → «Hent på nytt fra BirkNext» → back ─────────────────────────────

    /// <summary>
    /// Dependency Review → Automation for the seeded Renovate plan; the R52 cases it lists (the plan's case ids). Reached by client navigation, as
    /// the «Kjør i Dependency Review» link on Testplaner is followed in the app (<paramref name="fresh"/>: a full page load, as a bookmark or a
    /// new tab). A stored review is shown as it is; only the first visit runs the review.
    /// </summary>
    private async Task<string[]?> DependencyAutomationCasesAsync(IPage page, string href, bool fresh = false)
    {
        var url = $"{BrowserTestServers.FrontendUrl}{(href.StartsWith('/') ? "" : "/")}{href}";
        if (fresh) await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        else await page.EvaluateAsync("u => Blazor.navigateTo(u)", url);
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("dependency-review.*section=automation"), new() { Timeout = 60000 });
        await page.GetByTestId("dr-landing-run").WaitForAsync(new() { Timeout = 240000 });
        try { await page.Locator("[data-testid=dr-extras] [role=tab]").First.WaitForAsync(new() { Timeout = 15000 }); }
        catch (TimeoutException)
        {
            await page.GetByTestId("dr-landing-run").ClickAsync();
            await page.Locator("[data-testid=dr-extras] [role=tab]").First.WaitForAsync(new() { Timeout = 300000 });
        }
        if (await page.Locator("[data-testid=dr-extras] [role=tab][aria-selected=true]").First.GetAttributeAsync("data-key") != "automation")
            await page.Locator("[data-testid=dr-extra-automation]").ClickAsync();
        var automation = page.GetByTestId("dr-automation");
        await Assertions.Expect(automation).ToBeVisibleAsync(new() { Timeout = 300000 });
        await automation.Locator("[data-testid=rc-case], [data-testid=rc-cases-none], [data-testid=rc-cases-no-project], [data-testid=dr-automation-open-case]").First.WaitForAsync(new() { Timeout = 120000 });
        if (await automation.GetByTestId("rc-cases-no-project").CountAsync() > 0)
        {
            // It may still be reading the selected project; give it time before calling it what the tester sees.
            try { await Assertions.Expect(automation.GetByTestId("rc-cases-no-project")).ToHaveCountAsync(0, new() { Timeout = 30000 }); }
            catch (PlaywrightException)
            {
                Log($"Dependency Review · Automation ({(fresh ? "page load" : "in-app link")}): «{(await automation.GetByTestId("rc-cases-no-project").InnerTextAsync()).Trim()}» while «Prosjekt» is "
                    + (await page.GetByTestId("context-bar-project-trigger").CountAsync() > 0 ? ProjectName(await page.GetByTestId("context-bar-project-trigger").InnerTextAsync()) : "(no context bar on this page)"));
                return null;
            }
        }
        var cases = await automation.GetByTestId("rc-case").EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.case)");
        var open = await automation.GetByTestId("dr-automation-open-case").EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.case || c.textContent.trim().slice(0, 40))");
        var elsewhere = await automation.GetByTestId("dr-automation-elsewhere").EvaluateAllAsync<string[]>("es => es.map(e => (e.dataset.plan || '') + '@' + (e.dataset.repository || ''))");
        Log($"Dependency Review · Automation ({await page.Locator("#dr-automation-h").InnerTextAsync()}): cases [{string.Join(", ", cases)}] · not answered [{string.Join(", ", open)}] · elsewhere [{string.Join(", ", elsewhere)}]"
            + (await automation.GetByTestId("rc-cases-none").CountAsync() > 0 ? " · " + await automation.GetByTestId("rc-cases-none").InnerTextAsync() : ""));
        return [.. cases.Concat(elsewhere)];
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_deleted_seeded_Renovate_plan_leaves_Dependency_Review_and_Hent_pa_nytt_fra_BirkNext_brings_it_back_fresh()
    {
        await UseStandInEnvironmentAsync();
        var page = await NewPageAsync();
        await JourneyAsync(page, "8-seeded-refetch", async () =>
        {
            await ImportM2lbAsync(page);
            await OpenTechnicalPlansAsync(page);
            await SearchPlansAsync(page, RenovatePlan);
            var row = NamedPlanRow(page, RenovatePlan).Filter(new() { Has = page.GetByTestId("mt-plan-seeded") });
            await Assertions.Expect(row).ToHaveCountAsync(1, new() { Timeout = 120000 });
            var seededId = (await row.GetAttributeAsync("data-plan"))!;
            var facts = (await row.GetByTestId("mt-plan-facts").InnerTextAsync()).Trim();
            var href = (await row.Locator("[data-testid=mt-plan-run-automated][data-tool='Dependency Review']").GetAttributeAsync("href"))!;
            Log($"Seeded «{RenovatePlan}» = {seededId} · {facts} · {href}");
            var before = await DependencyAutomationCasesAsync(page, href);
            before.Should().NotBeNull("Dependency Review reads the testplans of the selected project M2LB");
            before!.Should().Contain(c => c.StartsWith("R52-", StringComparison.Ordinal), "Dependency Review lists the Renovate plan's cases");
            await ShotAsync(page, "8-dr-before");

            // The same link opened by a page load (a bookmark, a new tab), with the review stored.
            var loaded = await DependencyAutomationCasesAsync(page, href, fresh: true);
            await ShotAsync(page, "8-dr-page-load");
            if (loaded is null)
                _defects.Add("Dependency Review → Automation opened by a page load says «Choose a project in Manual Testing …» while M2LB is the selected project (the rule check is read before the workspace project is known: DependencyReview.razor LoadRuleCheckAsync)");
            await OpenTechnicalPlansAsync(page);

            // Archive: Dependency Review should show the plan as archived (as the other tools do).
            await LifecycleAsync(page, seededId, RenovatePlan, "archive");
            var archived = await DependencyAutomationCasesAsync(page, href) ?? throw new InvalidOperationException("Dependency Review did not read the testplans");
            var archivedMark = await page.GetByTestId("dr-automation").Locator("[data-archived=true], [title*='Archived in Testplaner']").CountAsync();
            if (archivedMark > 0)
                await Assertions.Expect(page.GetByTestId("dr-automation-archived")).ToContainTextAsync("is archived in Testplaner");
            await ShotAsync(page, "8-dr-archived");
            if (archived.Any(c => c.StartsWith("R52-", StringComparison.Ordinal)) && archivedMark == 0)
                _defects.Add("Dependency Review → Automation still lists the archived Renovate plan's cases without an archived mark");
            else if (archivedMark == 0)
                _defects.Add("Dependency Review → Automation drops the archived Renovate plan's cases with no archived mark or reason (the other tools show «Archived in Testplaner. Restore it there to run it.»)");

            // Delete (your own instance of the seeded plan).
            await LifecycleAsync(page, seededId, RenovatePlan, "delete");
            await OpenTechnicalPlansAsync(page, archived: true);
            var gone = await DependencyAutomationCasesAsync(page, href) ?? throw new InvalidOperationException("Dependency Review did not read the testplans");
            gone.Should().NotContain(c => c.StartsWith("R52-", StringComparison.Ordinal), "a deleted plan's cases are not listed");
            gone.Should().NotContain(c => c.Contains(seededId, StringComparison.Ordinal));
            await Assertions.Expect(page.GetByTestId("dr-error")).ToHaveCountAsync(0);
            await ShotAsync(page, "8-dr-deleted");

            // Arkiverte → «Hent på nytt fra BirkNext»: a fresh copy as BirkNext delivers it, back under Aktive.
            await OpenTechnicalPlansAsync(page, archived: true);
            var refetch = page.Locator($"[data-testid=mt-seeded-deleted][data-seed={RenovateSeed}]");
            await Assertions.Expect(refetch).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(refetch).ToContainTextAsync("slettet");
            await ShotAsync(page, "8-refetch-offered");
            await refetch.GetByTestId("mt-seeded-refetch-button").ClickAsync();
            await TechnicalMessageAsync(page, $"«{RenovatePlan}» er hentet på nytt fra BirkNext. Du finner den under Aktive.");
            await OpenTechnicalPlansAsync(page);
            await SearchPlansAsync(page, RenovatePlan);
            var back = NamedPlanRow(page, RenovatePlan).Filter(new() { Has = page.GetByTestId("mt-plan-seeded") });
            await Assertions.Expect(back).ToHaveCountAsync(1, new() { Timeout = 60000 });
            var newId = (await back.GetAttributeAsync("data-plan"))!;
            var newFacts = (await back.GetByTestId("mt-plan-facts").InnerTextAsync()).Trim();
            Log($"Fetched again: {newId} · {newFacts}");
            newId.Should().NotBe(seededId, "the deleted instance stays deleted; a new copy is fetched");
            Regex.Match(newFacts, @"\d+ testtilfeller").Value.Should().Be(Regex.Match(facts, @"\d+ testtilfeller").Value, "the same cases as BirkNext delivers them");
            var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{newId}/execution");
            var results = execution["occurrences"]?.AsArray().SelectMany(o => o!["cases"]?.AsArray() ?? new JsonArray()).Count(c => c?["latest"] is JsonObject) ?? 0;
            results.Should().Be(0, "results of the deleted instance do not follow");
            var after = await DependencyAutomationCasesAsync(page, (await back.Locator("[data-testid=mt-plan-run-automated][data-tool='Dependency Review']").GetAttributeAsync("href")) ?? href);
            after.Should().NotBeNull("Dependency Review reads the testplans");
            after!.Should().Contain(c => c.StartsWith("R52-", StringComparison.Ordinal), "Dependency Review lists the fetched plan's cases again");
            await ShotAsync(page, "8-dr-after");
        });
    }

    // ── 9. Utviklertestgjennomgang on the real M2LB source ────────────────────────────────────────────────────────────────────────────

    /// <summary>Technical Testing → Testplaner → «+ Ny testplan» (a «Teknisk» plan, as TechnicalTestingViewsWorkflowTests).</summary>
    private async Task<string> NewTechnicalPlanAsync(IPage page, string name)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("[data-testid=ttp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
        await page.GetByTestId("ttp-new-open-form").ClickAsync(new() { Timeout = 240000 });
        await page.GetByTestId("ttp-new-name").FillAsync(name);
        await page.GetByTestId("ttp-new-create").ClickAsync();
        var done = page.GetByTestId("ttp-new-done");
        await Assertions.Expect(done).ToContainTextAsync(name, new() { Timeout = 120000 });
        var id = Regex.Match((await done.GetByTestId("ttp-new-plan-link").GetAttributeAsync("href"))!, @"draft=([^&]+)").Groups[1].Value;
        Log($"Technical plan «{name}» = {id}");
        return id;
    }

    private static async Task<ILocator> FieldAsync(IPage page, string name)
    {
        var original = page.GetByTestId("mtp-editor").GetByTestId($"mtp-{name}");
        return await original.CountAsync() > 0 ? original : page.GetByTestId("mtp-editor").GetByTestId($"mtp-tr-{name}");
    }

    /// <summary>«Klar for gjennomgang» / «Godkjenn» from the case's status (as TechnicalTestingRealM2lbJourneyTests).</summary>
    private static async Task StatusAsync(IPage page, string testId, string expectState)
    {
        var button = page.GetByTestId(testId);
        if (await button.CountAsync() == 0 || !await button.First.IsVisibleAsync())
        {
            await page.GetByTestId("mtp-status").ClickAsync();
            await page.GetByTestId("mtp-status-menu").WaitForAsync(new() { Timeout = 10000 });
        }
        await page.GetByTestId(testId).First.ClickAsync();
        if (await page.GetByTestId("mtp-approve-anyway").CountAsync() > 0) await page.GetByTestId("mtp-approve-anyway").ClickAsync();
        await Assertions.Expect(page.GetByTestId("mtp-status")).ToHaveAttributeAsync("data-state", expectState, new() { Timeout = 30000 });
    }

    /// <summary>«Prosjekt: M2LB» (the context bar's trigger text) → «M2LB».</summary>
    private static string ProjectName(string trigger) => trigger.Contains(':') ? trigger[(trigger.IndexOf(':') + 1)..].Trim() : trigger.Trim();

    private static ILocator DtrGroup(IPage page, string id) => page.Locator($"[data-testid=dtr-group][data-group='{id}']");

    private static async Task OpenDtrGroupAsync(IPage page, string id)
    {
        var group = DtrGroup(page, id);
        if (await group.GetByTestId("dtr-group-toggle").GetAttributeAsync("aria-expanded") != "true") await group.GetByTestId("dtr-group-toggle").ClickAsync();
        await Assertions.Expect(group.GetByTestId("dtr-decide")).ToBeVisibleAsync(new() { Timeout = 30000 });
    }

    private static async Task ShowAllDtrGroupsAsync(IPage page)
    {
        await page.Locator("[data-testid=dtr-track][data-track=All]").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=dtr-track][data-track=All]")).ToHaveAttributeAsync("aria-selected", "true");
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Utviklertestgjennomgang_of_a_real_M2LB_module_keeps_Godta_forslaget_Foresla_teknisk_test_with_a_draft_and_Trenger_avklaring()
    {
        var page = await NewPageAsync();
        await JourneyAsync(page, "9-devreview", async () =>
        {
            await ImportM2lbAsync(page);
            var technicalPlan = await NewTechnicalPlanAsync(page, $"PW Oppfølging utviklertester {_stamp}");

            // Testplaner → Utviklertestgjennomgang: the developer tests read from the real M2LB source.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans?tab=utviklertester", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("[data-testid=mt-tabpanel][data-tab=utviklertester]")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("dtr-create")).ToBeVisibleAsync(new() { Timeout = 300000 });
            Log("Preview: " + await page.GetByTestId("dtr-preview-summary").InnerTextAsync());
            var modules = await page.Locator("[data-testid=dtr-module]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.module)");
            Log("Modules: " + string.Join(", ", modules));
            var module = modules.FirstOrDefault(m => m.Contains("SkoleService", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("No SkoleService module among the developer tests: " + string.Join(", ", modules));
            await page.Locator($"[data-testid=dtr-module][data-module='{module}']").CheckAsync();
            await Assertions.Expect(page.GetByTestId("dtr-modules-chosen")).ToHaveTextAsync($"1 av {modules.Length} valgt");
            Log("Chosen: " + await page.GetByTestId("dtr-preview-count").InnerTextAsync());
            var reviewName = $"PW Utviklertester {module} {_stamp}";
            await page.GetByTestId("dtr-name").FillAsync(reviewName);
            await ShotAsync(page, "9-create");
            await page.GetByTestId("dtr-create-submit").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"technical-testing/developer-review\?plan=[0-9a-f-]{36}"), new() { Timeout = 120000 });
            var reviewUrl = page.Url;
            await Assertions.Expect(page.GetByTestId("dtr-plan-name")).ToHaveTextAsync(reviewName, new() { Timeout = 240000 });
            await ShowAllDtrGroupsAsync(page);
            var groups = await page.Locator("[data-testid=dtr-group]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.group)");
            Log($"Groups ({groups.Length}): " + string.Join(" | ", (await page.Locator("[data-testid=dtr-group] .dtr-group-title").AllInnerTextsAsync()).Take(12).Select(t => t.Replace('\n', ' '))));
            groups.Length.Should().BeGreaterThanOrEqualTo(3, "three decisions are made in the review");

            // The groups are real test classes of M2LB: their tests are in files of the real archives.
            var entries = new List<string>();
            foreach (var archive in new[] { Environment.GetEnvironmentVariable(RealM2lbImport.ArchiveVariable)! }
                         .Concat((Environment.GetEnvironmentVariable(RealM2lbImport.ComponentsVariable) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(archive);
                entries.AddRange(zip.Entries.Select(e => e.FullName.Replace('\\', '/')));
            }
            await OpenDtrGroupAsync(page, groups[0]);
            await DtrGroup(page, groups[0]).GetByTestId("dtr-evidence").Locator("summary").First.ClickAsync();
            await Assertions.Expect(DtrGroup(page, groups[0]).GetByTestId("dtr-test").First).ToBeVisibleAsync(new() { Timeout = 60000 });
            var refs = await DtrGroup(page, groups[0]).GetByTestId("dtr-test-ref").AllInnerTextsAsync();
            Log("Test files: " + string.Join(" | ", refs.Take(5)));
            refs.Should().NotBeEmpty();
            foreach (var r in refs.Take(5))
            {
                var path = Regex.Replace(r.Trim(), @":\d+$", "").Replace('\\', '/').TrimStart('/');
                entries.Should().Contain(e => e.EndsWith(path, StringComparison.OrdinalIgnoreCase), $"«{path}» is a test file in the real M2LB archives");
                path.Should().Contain(module, "the review was made for this module only");
            }
            await ShotAsync(page, "9-real-tests");
            await DtrGroup(page, groups[0]).GetByTestId("dtr-group-toggle").ClickAsync();

            // 1. «Godta forslaget» on a group BirkNext has a suggestion for.
            string? accepted = null;
            string? acceptedStatus = null;
            foreach (var id in groups)
            {
                await OpenDtrGroupAsync(page, id);
                if (await DtrGroup(page, id).GetByTestId("dtr-accept").CountAsync() == 0) { await DtrGroup(page, id).GetByTestId("dtr-group-toggle").ClickAsync(); continue; }
                var suggestion = (await DtrGroup(page, id).GetByTestId("dtr-suggested").Locator("strong").InnerTextAsync()).Trim();
                await DtrGroup(page, id).GetByTestId("dtr-accept").ClickAsync();
                await Assertions.Expect(DtrGroup(page, id)).Not.ToHaveAttributeAsync("data-status", "NotReviewed", new() { Timeout = 60000 });
                await Assertions.Expect(DtrGroup(page, id).GetByTestId("dtr-group-status")).ToHaveTextAsync(suggestion);
                accepted = id;
                acceptedStatus = await DtrGroup(page, id).GetAttributeAsync("data-status");
                Log($"Godta forslaget on {id}: «{suggestion}» ({acceptedStatus})");
                await Assertions.Expect(page.GetByTestId("dtr-message")).ToHaveTextAsync("Forslaget er godtatt.", new() { Timeout = 30000 });
                break;
            }
            accepted.Should().NotBeNull("at least one group has a suggestion to accept");
            await ShotAsync(page, "9-accepted");
            var rest = groups.Where(g => g != accepted).ToList();

            // 2. «Foreslå teknisk test» (with a reason) and a draft case in the technical testplan.
            var proposed = rest[0];
            await OpenDtrGroupAsync(page, proposed);
            var proposedGroup = DtrGroup(page, proposed);
            await proposedGroup.Locator("[data-testid=dtr-status][data-status=TechnicalTestProposed]").CheckAsync();
            await proposedGroup.GetByTestId("dtr-rationale").FillAsync("PW: tilgangen må kontrolleres mot et ekte miljø, ikke bare med testdobler.");
            await proposedGroup.GetByTestId("dtr-save").ClickAsync();
            await Assertions.Expect(proposedGroup.GetByTestId("dtr-message")).ToHaveTextAsync("Vurderingen er lagret.", new() { Timeout = 60000 });
            await Assertions.Expect(proposedGroup).ToHaveAttributeAsync("data-status", "TechnicalTestProposed");
            await Assertions.Expect(proposedGroup.GetByTestId("dtr-group-status")).ToHaveTextAsync("Foreslå teknisk test");
            var form = proposedGroup.GetByTestId("dtr-followup-form");
            await Assertions.Expect(form).ToBeVisibleAsync(new() { Timeout = 30000 });
            await form.GetByTestId("dtr-followup-plan").SelectOptionAsync(technicalPlan);
            await form.Locator("[data-testid=dtr-followup-kind][data-kind=Technical]").CheckAsync();
            var draftTitle = $"PW Tilgang til {module} kontrollert mot testmiljø {_stamp}";
            await form.GetByTestId("dtr-followup-title").FillAsync(draftTitle);
            await form.GetByTestId("dtr-followup-purpose").FillAsync("Utviklertestene bruker testdobler for tilgangen.");
            await form.GetByTestId("dtr-followup-create").ClickAsync();
            await Assertions.Expect(proposedGroup.GetByTestId("dtr-message")).ToHaveTextAsync("Utkastet er opprettet i testplanen.", new() { Timeout = 60000 });
            var followUp = proposedGroup.GetByTestId("dtr-followup");
            await Assertions.Expect(followUp).ToContainTextAsync(draftTitle);
            await Assertions.Expect(followUp).ToContainTextAsync("teknisk testtilfelle, utkast");
            var (draftId, draft) = await CaseAsync(technicalPlan, draftTitle);
            Log($"Draft case {draftId} in the technical plan: review {draft["review"]}");
            draft["review"]!.ToString().Should().NotBe("Accepted", "a follow-up is an unapproved draft");
            await ShotAsync(page, "9-proposed");

            // 3. «Trenger avklaring» (a reason is required).
            var clarify = rest[1];
            await OpenDtrGroupAsync(page, clarify);
            var clarifyGroup = DtrGroup(page, clarify);
            await clarifyGroup.Locator("[data-testid=dtr-status][data-status=NeedsClarification]").CheckAsync();
            await Assertions.Expect(clarifyGroup.GetByTestId("dtr-save")).ToBeDisabledAsync();
            await Assertions.Expect(clarifyGroup.GetByTestId("dtr-save-why")).ToContainTextAsync("Skriv en begrunnelse for å lagre");
            await clarifyGroup.GetByTestId("dtr-rationale").FillAsync("PW: uklart om testene dekker skolebytte midt i skoleåret – spør utvikler.");
            await clarifyGroup.GetByTestId("dtr-save").ClickAsync();
            await Assertions.Expect(clarifyGroup.GetByTestId("dtr-message")).ToHaveTextAsync("Vurderingen er lagret.", new() { Timeout = 60000 });
            await Assertions.Expect(clarifyGroup).ToHaveAttributeAsync("data-status", "NeedsClarification");

            // Reload: the three decisions are kept (and the follow-up).
            await page.GotoAsync(reviewUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("dtr-plan-name")).ToHaveTextAsync(reviewName, new() { Timeout = 240000 });
            await ShowAllDtrGroupsAsync(page);
            await Assertions.Expect(DtrGroup(page, accepted!)).ToHaveAttributeAsync("data-status", acceptedStatus!);
            await Assertions.Expect(DtrGroup(page, proposed)).ToHaveAttributeAsync("data-status", "TechnicalTestProposed");
            await Assertions.Expect(DtrGroup(page, clarify)).ToHaveAttributeAsync("data-status", "NeedsClarification");
            await Assertions.Expect(page.GetByTestId("dtr-progress")).ToContainTextAsync($"3 av {groups.Length} vurdert");
            await OpenDtrGroupAsync(page, proposed);
            await Assertions.Expect(DtrGroup(page, proposed).GetByTestId("dtr-decided")).ToContainTextAsync("Vurdert som Foreslå teknisk test");
            await Assertions.Expect(DtrGroup(page, proposed).GetByTestId("dtr-followup")).ToContainTextAsync(draftTitle);
            await ShotAsync(page, "9-reloaded");

            // The draft is in the technical testplan, in Technical Testing.
            await DtrGroup(page, proposed).GetByTestId("dtr-followup").Locator("a").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex($"technical-testing/plan\\?draft={technicalPlan}"), new() { Timeout = 60000 });
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.Locator($"[data-testid=mtp-case][data-case='{draftId}']")).ToContainTextAsync(draftTitle, new() { Timeout = 60000 });
            await ShotAsync(page, "9-draft-in-plan");

            // The draft is written (steps, expected result) and approved for running, as any technical case.
            var editor = page.GetByTestId("mtp-editor");
            await Assertions.Expect(editor).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await editor.GetByTestId("mtp-step").CountAsync() == 0) await editor.GetByTestId("mtp-step-add").ClickAsync();
            await (await FieldAsync(page, "step-action")).First.FillAsync($"Kall {module} uten tilgang til det graderte barnet i testmiljøet");
            await (await FieldAsync(page, "step-expected")).First.FillAsync("Svaret er 403, og barnet vises ikke");
            if (await (await FieldAsync(page, "expected")).CountAsync() > 0) await (await FieldAsync(page, "expected")).First.FillAsync("Svaret er 403, og barnet vises ikke");
            await page.GetByTestId("mtp-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-notice")).ToContainTextAsync("Lagret", new() { Timeout = 60000 });
            await StatusAsync(page, "mtp-ready", "UnderReview");
            await StatusAsync(page, "mtp-approve", "Accepted");
            await Assertions.Expect(page.GetByTestId("mtp-status")).ToContainTextAsync("Godkjent for kjøring");
            var (_, approved) = await CaseAsync(technicalPlan, draftTitle);
            approved["review"]!.ToString().Should().Be("Accepted");
            approved.ToJsonString().Should().Contain("Svaret er 403");
            await ShotAsync(page, "9-draft-approved");

            // Testgjennomføring of the technical plan: the approved case is there to run.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={technicalPlan}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mtx-summary").WaitForAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.GetByTestId("mtx-page")).ToContainTextAsync(draftTitle, new() { Timeout = 60000 });
            Log("Testgjennomføring: " + await page.GetByTestId("mtx-counts").InnerTextAsync());
        });
    }

    // ── 10. Bind the test environment to the real M2LB import ─────────────────────────────────────────────────────────────────────────

    /// <summary>Target Environments → Target Application: the application of the selected environment is <paramref name="name"/> (searched, as a
    /// tester picks it); replacing another application asks first.</summary>
    private async Task ChooseTargetApplicationAsync(IPage page, string name)
    {
        await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Target Application");
        // 2026-12-14: with no application chosen yet the panel shows either «Application not chosen» or, when BirkNext detects candidates, the
        // detected ones — both above the same search, which the tester uses to choose exactly this project.
        await page.Locator("[data-testid=tai-empty], [data-testid=tai-current], [data-testid=tai-detected]").First.WaitForAsync(new() { Timeout = 60000 });
        if (await page.GetByTestId("tai-current").IsVisibleAsync() && (await page.GetByTestId("tai-name").InnerTextAsync()).Trim() == name) return;
        if (await page.GetByTestId("tai-change").IsVisibleAsync()) await page.GetByTestId("tai-change").ClickAsync();
        await page.GetByTestId("tai-search").FillAsync(name);
        var option = page.Locator($"[data-testid=tai-option][data-name='{name}']").First;
        await Assertions.Expect(option).ToBeVisibleAsync(new() { Timeout = 60000 });
        Log($"Application options for «{name}»: " + string.Join(" | ", await page.GetByTestId("tai-option").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.name + ' (' + e.dataset.kind + ')')")));
        await option.ClickAsync();
        // An imported project becomes an application only with a confirmed name («Create and link application»).
        var link = page.GetByTestId("tai-link");
        try
        {
            await link.WaitForAsync(new() { Timeout = 5000 });
            if (string.IsNullOrWhiteSpace(await link.GetByTestId("tai-link-name").InputValueAsync())) await link.GetByTestId("tai-link-name").FillAsync(name);
            Log($"Create and link application: «{await link.GetByTestId("tai-link-name").InputValueAsync()}»");
            await link.GetByTestId("tai-link-save").ClickAsync();
        }
        catch (TimeoutException) { }
        var confirm = page.GetByTestId("tai-confirm-yes");
        try { await confirm.WaitForAsync(new() { Timeout = 5000 }); await confirm.ClickAsync(); }
        catch (TimeoutException) { }
        await Assertions.Expect(page.GetByTestId("tai-name")).ToHaveTextAsync(name, new() { Timeout = 30000 });
    }

    /// <summary>Target Environments → Project: the application's imported sources are associated (as ProjectEvidenceWorkflowTests).</summary>
    private async Task AssociateProjectAsync(IPage page)
    {
        await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Project");
        var table = page.GetByTestId("tep-associated");
        await page.Locator("[data-testid=tep-associated], [data-testid=tep-review-suggested]").First.WaitForAsync(new() { Timeout = 60000 });
        if (!await table.IsVisibleAsync())
        {
            await page.GetByTestId("tep-review-suggested").ClickAsync();
            for (var step = 0; step < 4 && !await page.GetByTestId("pae-save").IsVisibleAsync(); step++)
            {
                if (await page.GetByTestId("pae-pick").First.IsVisibleAsync() && !await page.GetByTestId("pae-pick").First.IsCheckedAsync()) await page.GetByTestId("pae-pick").First.CheckAsync();
                await page.GetByTestId("pae-next").ClickAsync();
            }
            await page.GetByTestId("pae-save").ClickAsync();
        }
        await Assertions.Expect(table).ToBeVisibleAsync(new() { Timeout = 60000 });
        Log("Project evidence: " + (await table.InnerTextAsync()).Replace('\n', ' '));
        // What still needs a decision (and why) — a package that is not associated is otherwise invisible in this log.
        Log("Project evidence decision: " + (await page.GetByTestId("tep-decision").InnerTextAsync()).Replace('\n', ' '));
        foreach (var item in await page.GetByTestId("tep-review-item").AllInnerTextsAsync()) Log("Needs review: " + item.Replace('\n', ' '));
    }

    /// <summary>Resolve duplicate M2LB application archives explicitly for this target application before binding its environment.</summary>
    private async Task ChooseCanonicalM2lbEvidenceAsync(IPage page, string importId)
    {
        await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Project");
        var canonicalRow = page.Locator($"[data-testid=tep-associated-row][data-import='{importId}']");
        if (await canonicalRow.CountAsync() == 0)
        {
            var candidate = page.Locator($"[data-testid=tep-review-item][data-import='{importId}']");
            await Assertions.Expect(candidate).ToBeVisibleAsync(new() { Timeout = 60000 });
            await candidate.GetByTestId("tep-review-associate").ClickAsync();
        }
        else
        {
            await canonicalRow.GetByTestId("tep-edit-roles").ClickAsync();
        }

        var editor = page.Locator($"[data-testid=tep-role-editor][data-import='{importId}']");
        var applicationRole = editor.Locator("[data-testid=tep-role-option][data-role='application-source']");
        var roleCheck = applicationRole.GetByTestId("tep-role-check");
        if (!await roleCheck.IsCheckedAsync()) await roleCheck.CheckAsync();
        var primary = applicationRole.GetByTestId("tep-role-primary");
        if (!await primary.IsCheckedAsync()) await primary.CheckAsync();
        await editor.GetByTestId("tep-role-save").ClickAsync();

        // Same-named archive imports remain separate evidence. Keep the selected version and explicitly exclude same-named duplicates.
        var duplicates = await page.GetByTestId("tep-review-item").EvaluateAllAsync<string[]>(
            "items => items.filter(i => i.querySelector('strong')?.textContent?.trim() === 'M2LB.zip').map(i => i.dataset.import)");
        foreach (var duplicateId in duplicates.Where(id => id != importId))
        {
            var duplicate = page.Locator($"[data-testid=tep-review-item][data-import='{duplicateId}']");
            if (await duplicate.CountAsync() > 0) await duplicate.GetByTestId("tep-review-ignore").ClickAsync();
        }
        await Assertions.Expect(page.Locator($"[data-testid=tep-associated-row][data-import='{importId}'] [data-testid=tep-row-role][data-role='application-source']"))
            .ToBeVisibleAsync(new() { Timeout = 60000 });
        Log($"Canonical M2LB application evidence selected: import {importId}; other same-named archives excluded for this target.");
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_local_test_environment_of_another_project_is_refused_and_once_bound_to_M2LB_the_Testrapport_names_it()
    {
        var page = await NewPageAsync();
        var environment = $"PW Lokal {_stamp}";
        await JourneyAsync(page, "10-environment", async () =>
        {
            await ImportM2lbAsync(page);
            var copy = await CopySeededPlanAsync(page, $"PW Kode 6/7 – testmiljø {_stamp}");

            // Another project (a small synthetic import), and a test-owned local environment that belongs to it.
            var other = SyntheticProjects.NewName("PwAnnetProsjekt");
            await SyntheticProjects.ImportAndUseAsync(page, other, SyntheticProjects.SpecificationArchive(other));
            await TargetEnvironmentSettingsPage.FakeTargetCheckAsync(page, TargetEnvironmentSettingsPage.PublicBlazorTarget("Custom")); // nothing is contacted
            await TargetEnvironmentSettingsPage.OpenAsync(page);
            try
            {
                // Local environments are disabled in the UI («can only be enabled in code»): a Custom environment on localhost is the local one.
                await TargetEnvironmentSettingsPage.CreateAsync(page, environment, "Custom", "http://localhost:59321/");
                await page.GetByTestId("set-active-target").ClickAsync();
                await Assertions.Expect(page.GetByTestId("active-target-badge")).ToHaveTextAsync("Active environment", new() { Timeout = 30000 });
                await ChooseTargetApplicationAsync(page, other);
                await AssociateProjectAsync(page);
                await ShotAsync(page, "10-other-project");

                // M2LB again: Technical Testing says the environment belongs to another project and offers «Velg eller knytt testmiljø».
                await ImportM2lbAsync(page);
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var notice = page.GetByTestId("tt-environment-notice");
                await Assertions.Expect(notice).ToHaveAttributeAsync("data-state", "other-project", new() { Timeout = 240000 });
                await Assertions.Expect(notice).ToContainTextAsync("Testmiljøet hører til et annet prosjekt");
                await Assertions.Expect(notice).ToContainTextAsync($"Testmiljøet {environment} er knyttet til {other}");
                Log("Other project: " + (await notice.InnerTextAsync()).Replace('\n', ' '));
                await ShotAsync(page, "10-annet-prosjekt");
                var action = notice.GetByTestId("tt-environment-action");
                await Assertions.Expect(action).ToHaveTextAsync("Velg eller knytt testmiljø");
                await action.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"admin/system-settings\?section=target-environments&tab=project"), new() { Timeout = 60000 });
                await page.Locator("[data-testid=fa-profile-detail][data-ready=true]").WaitForAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator(".fa-detail-name")).ToHaveTextAsync(environment);

                // Knytt: application M2LB, its sources, then «Knytt testmiljøet til denne versjonen» for the current M2LB import.
                await ChooseTargetApplicationAsync(page, "M2LB");
                await AssociateProjectAsync(page);
                var copiedPlan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{copy.Id}");
                var copiedProject = copiedPlan["projectKey"]?.GetValue<string>() ?? "";
                copiedProject.Should().StartWith("import:", "the copied M2LB plan keeps the exact source version it was copied from");
                await ChooseCanonicalM2lbEvidenceAsync(page, copiedProject["import:".Length..]);
                await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Target Application");
                var bind = page.GetByTestId("tai-bind-version");
                await page.Locator("[data-testid=tai-bind-version], [data-testid=tai-binding-no-version], [data-testid=tai-binding-ok]").First.WaitForAsync(new() { Timeout = 60000 });
                Log("Binding panel: " + (await page.GetByTestId("tai-binding").InnerTextAsync()).Replace('\n', ' '));
                await Assertions.Expect(bind).ToContainTextAsync("Knytt testmiljøet til denne versjonen: M2LB", new() { Timeout = 60000 });
                Log("Bind: " + await bind.InnerTextAsync());
                await bind.ClickAsync();
                await Assertions.Expect(page.GetByTestId("tai-binding-current")).ToContainTextAsync("Testmiljøet er knyttet til M2LB", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("tai-binding-ok")).ToHaveTextAsync("Testkjøringer og resultater godtas for denne versjonen.");
                await ShotAsync(page, "10-bound");

                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=tt][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("tt-environment-notice")).ToHaveCountAsync(0, new() { Timeout = 60000 });

                // Testgjennomføring on the own Kode 6/7 copy: a result is recorded; the Testrapport names the bound environment.
                await OpenPlansAsync(page);
                await SearchPlansAsync(page, copy.Name);
                await PlanRow(page, copy.Id).GetByTestId("mt-plan-execute").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex($"manual-testing/plan-execution\\?plan={copy.Id}"), new() { Timeout = 60000 });
                await page.GetByTestId("mtx-summary").WaitForAsync(new() { Timeout = 240000 });
                var passed = await RecordAsync(page, 0, "Passed", null);
                await page.GetByTestId("mtx-report-link").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=rapport"), new() { Timeout = 60000 });
                await page.GetByTestId("mtr-body").WaitForAsync(new() { Timeout = 120000 });
                var report = await page.GetByTestId("mtr-body").InnerTextAsync();
                Log("Report environment lines: " + string.Join(" | ", report.Split('\n').Where(l => l.Contains("Testmiljø", StringComparison.Ordinal))));
                report.Should().Contain(passed).And.Contain($"Testmiljø knyttet til prosjektet: {environment}");
                await ShotAsync(page, "10-report");
            }
            finally
            {
                await TargetEnvironmentSettingsPage.OpenAsync(page);
                if (await page.Locator(".fa-profile-chip").Filter(new() { HasText = environment }).CountAsync() > 0)
                {
                    await TargetEnvironmentSettingsPage.SelectAsync(page, environment);
                    await TargetEnvironmentSettingsPage.DeleteSelectedAsync(page, environment);
                    Log($"Deleted {environment}.");
                }
                await ImportM2lbAsync(page); // M2LB is the selected project again for the other journeys

            }
        });
    }
}
