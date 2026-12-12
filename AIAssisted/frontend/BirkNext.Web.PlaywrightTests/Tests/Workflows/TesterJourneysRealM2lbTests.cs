using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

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

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
        Directory.CreateDirectory(Shots);
    }

    public async Task DisposeAsync()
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
                states.Should().Contain("M2LB.zip=Imported", "the changed archive is a new version");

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
        if (await page.Locator("[data-testid=mtd-kind-view-option][data-view=All]").CountAsync() > 0) await page.Locator("[data-testid=mtd-kind-view-option][data-view=All]").ClickAsync();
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
        states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=AlreadyImported"));
        await page.GetByTestId("psi-close").ClickAsync();
        await RealM2lbImport.MakeCurrentAsync(page);
        return states;
    }
}
