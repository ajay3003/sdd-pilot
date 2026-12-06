using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using W = BirkNext.Api.Tests.BrowserVerification.TechnicalWorkflowFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 4 (2026-11-29) — TECH-B13…B68: the technical tester's whole workflow in the isolated host on the multi-document fixture
/// (<see cref="TechnicalWorkflowFixture"/>): find → scope (project, module, specification with two documents, document, clearing) → method choice →
/// prepare technical cases (four templates, revision, secret rejection, manual-only case) → plans → case-level execution (Passed/Failed/Blocked) →
/// a newer import of the same application. Expectations come from the fixture (the oracle), never from page code; destinations are compared as
/// exact identity SETS. Every step is recorded (test id, action, expected, actual, identities, scope, PASS/FAIL) in <c>tech-workflow.json</c>; a step
/// failure is recorded and the journey continues where the next step does not depend on it. One browser context, sequential (memory-safe).
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class TechnicalWorkflowJourneys(IsolatedBrowserHost host)
{
    private sealed record Row(string Id, string Action, string Expected, string Actual, string Scope, string Result, object? Identities = null);

    private readonly List<Row> _rows = [];
    private readonly List<string> _console = [];

    private void Record(string id, string action, string scope, string expected, string actual, bool pass, object? identities = null) =>
        _rows.Add(new(id, action, expected, actual, scope, pass ? "PASS" : "FAIL", identities));

    private void NotVerified(string id, string action, string why) => _rows.Add(new(id, action, "-", why, "-", "NOT VERIFIED"));
    private void NotApplicable(string id, string action, string why) => _rows.Add(new(id, action, "-", why, "-", "N/A"));

    private static string Set(IEnumerable<string> ids) => "{" + string.Join(", ", ids.Order(StringComparer.Ordinal)) + "}";

    private static (List<string> Missing, List<string> Extra) Diff(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var e = expected.ToHashSet(StringComparer.Ordinal);
        var a = actual.ToHashSet(StringComparer.Ordinal);
        return ([.. e.Except(a).Order(StringComparer.Ordinal)], [.. a.Except(e).Order(StringComparer.Ordinal)]);
    }

    [IsolatedBrowserFact]
    public async Task TECH_B13_B68_technical_tester_workflow_on_a_multi_document_specification()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        IPage? page = null;
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            page = s.Page;
            page.Console += (_, m) => { if (m.Type == "error") lock (_console) _console.Add(m.Text); };

            // ── Find ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
            await s.ImportArchiveAsync(W.Name, W.Archive(W.App), withSource: true);
            var key = await DiscoverAsync(page);
            var last = await LastAsync(page, key);
            var byKey = ScenarioMap(last);
            var expectedScenarios = W.App.Specs.SelectMany(sp => sp.AcceptanceScenarios.Select(a => $"{sp.Path}#{a.Scenario.Token}")).ToList();
            var (missingS, extraS) = Diff(expectedScenarios, byKey.Keys.Select(k => $"{k.Document}#{k.Token}"));
            Record("TECH-B13", "Import Lyra (two documents in 001-checkout) and find scenarios", "project",
                $"{expectedScenarios.Count} scenarios from 4 documents (D1 and D2 both read)", $"{byKey.Count} found; missing {Set(missingS)}; extra {Set(extraS)}",
                missingS.Count == 0 && extraS.Count == 0, byKey.ToDictionary(k => $"{k.Key.Document}#{k.Key.Token}", k => k.Value.SourceIdentity));
            if (missingS.Count > 0) throw new InvalidOperationException("The multi-document fixture was not discovered: " + Set(missingS));

            var population = await TechnicalAsync(page, key);
            var ops = population.Candidates.Where(c => c.CapabilityId == "api-contract").ToList();
            var opProblems = Match(ops, W.Rest.Concat(W.GraphQl));
            var opIds = W.Rest.Concat(W.GraphQl).ToDictionary(o => o, o => ops.SingleOrDefault(c => Is(c, o))?.SourceIdentity ?? "?");
            Record("TECH-B14", "Technical population: every declared REST/GraphQL operation is one candidate", "project",
                $"{W.Rest.Count} REST + {W.GraphQl.Count} GraphQL operations, nothing else", opProblems.Count == 0 ? "exact match" : string.Join("; ", opProblems),
                opProblems.Count == 0, opIds.ToDictionary(e => e.Key.Names[0], e => e.Value));

            // Method choices: «Teknisk» through the supported story-grouping API on each scenario's own document …
            foreach (var k in W.Technical) await DecideAsync(page, key, SpecPathOf(byKey[k]) ?? $"{W.Name}/{k.Document}", byKey[k].CandidateId, ScenarioTestKind.Technical);

            // ── Scope: project → module → specification (two documents) → document → clearing ───────────────────────────────────────────────
            await OpenDashboardAsync(page);
            await s.SelectModuleAsync(null, wait: false); await s.WaitForScopeSavedAsync();
            var project = new W.Scope("Hele prosjektet");
            await CheckScopeAsync("TECH-B16", "Project scope: figures and drill-downs", page, project, "Hele prosjektet", byKey, opIds, drill: true);

            // Duplicate display identifier: one title (LYR-DUP) in D1 and D2 = two identities in the drill-down.
            var dup = new[] { byKey[new(W.D1, "LYR-DUP")], byKey[new(W.D2, "LYR-DUP")] };
            Record("TECH-B17", "Duplicate display identifier: the same scenario text in D1 and D2", "project",
                "same title, two distinct identities, both technical", $"titles equal={dup[0].Title == dup[1].Title}; identities distinct={dup[0].SourceIdentity != dup[1].SourceIdentity}",
                dup[0].Title == dup[1].Title && dup[0].SourceIdentity != dup[1].SourceIdentity, dup.Select(d => d.SourceIdentity).ToList());

            await s.SelectModuleAsync(W.App.ModuleKey("Orders"), wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B18", "Module Orders: only Orders work", page, new("Modul Orders", Module: "Orders"), $"Modul {W.Name}/Orders", byKey, opIds, drill: true);

            // Choosing the specification selects its Spec-Kit file (spec.md = D1) automatically: document scope D1.
            await s.SelectPackAsync(W.CheckoutPack, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B19", "Choose specification 001-checkout (its spec.md is selected with it)", page, new("Dokument D1", "Orders", W.CheckoutPack, W.D1),
                $"Dokument {W.Name}/{W.D1}", byKey, opIds, drill: true);

            await s.SelectDocumentAsync(W.D2, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B20", "Document D2 only", page, new("Dokument D2", "Orders", W.CheckoutPack, W.D2), $"Dokument {W.Name}/{W.D2}", byKey, opIds, drill: true);

            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await KpisAsync(page); // the reloaded dashboard has rendered (never leave a page while the app is still booting)
            await CheckScopeAsync("TECH-B21", "Reload keeps document D2", page, new("Dokument D2", "Orders", W.CheckoutPack, W.D2), $"Dokument {W.Name}/{W.D2}", byKey, opIds, drill: false);

            await s.SelectDocumentAsync(null, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B22", "«Alle dokumenter»: specification scope = D1 + D2 (+ the specification's contract)", page,
                new("Spesifikasjon 001-checkout", "Orders", W.CheckoutPack), $"Spesifikasjon {W.CheckoutPack}", byKey, opIds, drill: true);

            await s.SelectDocumentAsync(W.D1, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B23", "Document D1 only", page, new("Dokument D1", "Orders", W.CheckoutPack, W.D1), $"Dokument {W.Name}/{W.D1}", byKey, opIds, drill: true);

            await s.SelectDocumentAsync(null, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B24", "Clear the document: back to D1 + D2", page, new("Spesifikasjon 001-checkout", "Orders", W.CheckoutPack), $"Spesifikasjon {W.CheckoutPack}", byKey, opIds, drill: false);

            await s.SelectPackAsync(null, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B25", "Clear the specification: back to every Orders specification", page, new("Modul Orders", Module: "Orders"), $"Modul {W.Name}/Orders", byKey, opIds, drill: false);

            NotApplicable("TECH-B26", "Invalid document/specification combination in the browser",
                "the picker offers only documents of the chosen specification, so the browser cannot create one; covered by bUnit/unit test " +
                "TechnicalTestingDashboard InScope (a document outside the chosen specification never broadens the scope)");

            await s.SelectModuleAsync(null, wait: false); await s.WaitForScopeSavedAsync();

            // ── Finn og analyser: source evidence, rule explanation, list total, navigation ──────────────────────────────────────────────────
            await OpenDashboardAsync(page);
            await TechnicalDashboardDetails.OpenAsync(page);
            await page.Locator("[data-testid=ttd-kpi][data-key=api] [data-testid=ttd-open]").ClickAsync();
            await page.WaitForURLAsync(u => u.Contains("work=api", StringComparison.Ordinal), new() { Timeout = 60000 });
            var restItems = await ItemsAsync(page);
            var total = int.Parse((await page.GetByTestId("twl-total").GetAttributeAsync("data-total"))!);
            var checkoutItem = page.Locator($"[data-testid=twl-item][data-identity=\"{opIds[W.Rest[0]]}\"]");
            var why = await checkoutItem.Locator("details.twl-why").EvaluateAsync<string>("d => { d.open = true; return d.innerText; }");
            Record("TECH-B27", "REST drill-down: the list total equals the figure and the item shows its source evidence", "project",
                $"total {W.Rest.Count}; evidence names {W.CheckoutContract}", $"total {total}, items {restItems.Count}; evidence {(why.Contains("checkout.openapi.yaml", StringComparison.Ordinal) ? "names the contract" : "does NOT name the contract")}",
                total == W.Rest.Count && restItems.Count == W.Rest.Count && why.Contains("checkout.openapi.yaml", StringComparison.Ordinal));
            Record("TECH-B28", "Rule explanation on a candidate («Hvorfor»)", "project", "non-empty reasons with the rule version",
                why.Length > 0 ? why.Replace('\n', ' ')[..Math.Min(160, why.Length)] : "(empty)", why.Trim().Length > 20);
            await page.EvaluateAsync("() => history.go(-1)");
            await page.WaitForURLAsync(u => u.TrimEnd('/').EndsWith("/technical-testing", StringComparison.Ordinal), new() { Timeout = 60000 });
            var backKpi = await KpisAsync(page);
            Record("TECH-B29", "Back from the drill-down returns to the dashboard with the same figure", "project", $"api {W.Rest.Count}",
                $"url {page.Url}; api {backKpi.GetValueOrDefault("api")}", backKpi.GetValueOrDefault("api") == W.Rest.Count);

            var zeroOpenable = new List<string>();
            foreach (var k in new[] { "e2e-confirmed", "e2e-candidate", "integration" })
            {
                var v = backKpi.GetValueOrDefault(k);
                var open = await page.Locator($"[data-testid=ttd-kpi][data-key={k}] [data-testid=ttd-open]").CountAsync();
                if (v == 0 && open > 0) zeroOpenable.Add(k);
                if (v != 0) zeroOpenable.Add($"{k}={v} (fixture declares none)");
            }
            Record("TECH-B30", "Confirmed E2E, E2E candidate and integration figures for a fixture without such work", "project", "0, not clickable",
                zeroOpenable.Count == 0 ? "0, not clickable" : string.Join("; ", zeroOpenable), zeroOpenable.Count == 0);
            NotVerified("TECH-B31", "Positive confirmed-E2E / candidate / needs-clarification identities in this fixture",
                "the fixture declares no journeys or test specifications; the positive identity sets were verified on M2LB in Round 3 (e2e-confirmed 13, candidate 17, 0 missing/extra)");
            NotVerified("TECH-B32", "Integration candidates (positive)",
                "no fixture produces an integration candidate (integration-journeys are classified as E2E); 0 is the only state verified");
            NotApplicable("TECH-B33", "Search in Finn og analyser", "not implemented: the page has no search box (gap, reported)");
            NotVerified("TECH-B34", "Pagination of the technical list (25 per page, «Vis flere»)",
                "the fixture has fewer than 25 items per figure; paging was exercised on M2LB in Round 3 (api 138 over 6 pages, graphql 319 over 13 pages)");

            // ── Prepare: a plan from the chosen scenarios, technical cases in the plan editor ────────────────────────────────────────────────
            var planKeys = new[] { new W.Key(W.D1, "LYR-CHK-D1-S1"), new W.Key(W.D3, "LYR-RET-S1"), new W.Key(W.D4, "LYR-INV-S1"), new W.Key(W.D2, "LYR-CHK-D2-S1"), new W.Key(W.D2, "LYR-CHK-D2-S2") };
            var draft = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", "api/test-plan-suggestions/project-drafts", new CreateProjectTestPlanRequest
            {
                ProjectKey = key, DiscoveryId = last.DiscoveryId, CandidateIds = [.. planKeys.Select(k => byKey[k].CandidateId)], PlanName = "Vega – teknisk plan",
                CreationRequestId = "vega-technical-plan",
            });
            string CaseOf(W.Key k) => draft.Cases.Single(c => c.Source.ScenarioId == byKey[k].CandidateId || c.Generated.SourceIdentity == byKey[k].SourceIdentity && byKey[k].SourceIdentity.Length > 0).Source.ScenarioId;
            var caseIds = planKeys.ToDictionary(k => k, CaseOf);
            Record("TECH-B35", "Create a plan from five chosen scenarios (four documents, two modules)", "project", "one plan, five cases",
                $"plan {draft.Id}, {draft.Cases.Count} cases", draft.Cases.Count == 5, caseIds.ToDictionary(e => e.Key.Token, e => e.Value));

            var api = new Dictionary<string, string> { ["objective"] = "Start a checkout for a basket", ["system"] = "Checkout API", ["operation"] = "POST /checkouts",
                ["auth"] = "Role: shop customer (test user)", ["environment"] = "QA", ["input"] = "Basket with two items", ["response"] = "201 Created with a checkout id" };
            var prepared = await PrepareTechnicalAsync(page, draft.Id, "LYR-CHK-D1-S1", TestWorkCategory.TechnicalApi, api);
            Record("TECH-B36", "Prepare a REST/API case: Teknisk, template REST/API, technical fields, save", "plan", "saved without error", prepared ?? "saved", prepared is null);

            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var reread = await ReadTechnicalAsync(page, "LYR-CHK-D1-S1", api.Keys);
            var lostFields = api.Where(e => reread.GetValueOrDefault(e.Key) != e.Value).Select(e => e.Key).ToList();
            Record("TECH-B37", "Reload: the technical values and the template are kept", "plan", "all 7 values and type TechnicalApi",
                $"type {reread.GetValueOrDefault("type")}; differing {Set(lostFields)}", lostFields.Count == 0 && reread.GetValueOrDefault("type") == nameof(TestWorkCategory.TechnicalApi));

            var revisionsBefore = await RevisionCountAsync(page, draft.Id);
            var edit = await PrepareTechnicalAsync(page, draft.Id, "LYR-CHK-D1-S1", null, new() { ["response"] = "201 Created with a checkout id and a Location header" });
            var revisionsAfter = await RevisionCountAsync(page, draft.Id);
            var historyItems = await page.GetByTestId("mtp-history-item").CountAsync();
            Record("TECH-B38", "Edit a technical field: a new revision and a history entry", "plan", "revision count +1, history shows the edit",
                $"{edit ?? "saved"}; revisions {revisionsBefore}→{revisionsAfter}; history items {historyItems}", edit is null && revisionsAfter > revisionsBefore && historyItems >= 1);

            var secret = await PrepareTechnicalAsync(page, draft.Id, "LYR-CHK-D1-S1", null, new() { ["auth"] = "Authorization: Bearer test-not-a-real-token-0000000000000000" }, expectRefusal: true);
            // The server refuses it too (a client that skips the editor): the same save through the API.
            string serverRefusal;
            try
            {
                var current = (await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{draft.Id}"))!;
                var target = current.Cases.Single(c => c.Source.ScenarioId == caseIds[planKeys[0]]);
                var values = new Dictionary<string, string>(target.Edits.TemplateValues ?? []) { [TechnicalCaseTemplates.Prefix + "auth"] = "password=not-a-real-secret-123" };
                await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "PUT", $"api/test-plan-suggestions/drafts/{draft.Id}", new SaveTestPlanDraftRequest
                {
                    BaseRevision = current.Revision, PlanName = current.PlanName, DeliveryLabel = current.DeliveryLabel, ScenarioIds = [.. current.Cases.Select(c => c.Source.ScenarioId)],
                    Suites = current.Suites, Cases = [new TestCaseHumanPart { ScenarioId = target.Source.ScenarioId, SuiteId = target.SuiteId, Edits = target.Edits with { TemplateValues = values }, Risk = target.Risk }],
                });
                serverRefusal = "accepted (NOT refused)";
            }
            catch (InvalidOperationException e) { serverRefusal = e.Message.Contains("secret", StringComparison.OrdinalIgnoreCase) ? "refused (secret-value)" : "failed: " + e.Message[..Math.Min(120, e.Message.Length)]; }
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var afterSecret = await ReadTechnicalAsync(page, "LYR-CHK-D1-S1", ["auth"]);
            Record("TECH-B39", "Secret-like input is warned about and refused; nothing is stored", "plan", "warning shown, save refused, stored value unchanged",
                $"{secret ?? "no refusal observed"}; API save {serverRefusal}; stored auth «{afterSecret.GetValueOrDefault("auth")}»",
                secret is not null && secret.Contains("refused", StringComparison.Ordinal) && serverRefusal.StartsWith("refused", StringComparison.Ordinal)
                && afterSecret.GetValueOrDefault("auth") == api["auth"]);

            var gql = await PrepareTechnicalAsync(page, draft.Id, "LYR-RET-S1", TestWorkCategory.TechnicalGraphQl, new() { ["operation"] = "mutation approveReturn", ["response"] = "ReturnCase with state APPROVED" });
            var integ = await PrepareTechnicalAsync(page, draft.Id, "LYR-INV-S1", TestWorkCategory.TechnicalIntegration, new() { ["events"] = "invoice.created on the billing topic", ["testdata"] = "Paid order LYR-ORDER-1 (test data)" });
            var e2e = await PrepareTechnicalAsync(page, draft.Id, "LYR-CHK-D2-S1", TestWorkCategory.TechnicalE2E, new() { ["entry"] = "Card payment submitted", ["correlation"] = "x-correlation-id per run" });
            var manualOnly = await PrepareManualAsync(page, "LYR-CHK-D2-S2");
            var stored = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{draft.Id}");
            string? Tv(W.Key k, string f) => stored!.Cases.Single(c => c.Source.ScenarioId == caseIds[k]).Edits.TemplateValues?.GetValueOrDefault(TechnicalCaseTemplates.Prefix + f);
            ScenarioTestKind? Kind(W.Key k) => stored!.Cases.Single(c => c.Source.ScenarioId == caseIds[k]).Edits.TestKind;
            Record("TECH-B40", "GraphQL, integration and technical E2E templates are stored per case", "plan",
                "type TechnicalGraphQl / TechnicalIntegration / TechnicalE2E with their fields",
                $"{gql ?? "ok"}, {integ ?? "ok"}, {e2e ?? "ok"}; types {Tv(planKeys[1], "type")}/{Tv(planKeys[2], "type")}/{Tv(planKeys[3], "type")}; testdata «{Tv(planKeys[2], "testdata")}»",
                gql is null && integ is null && e2e is null && Tv(planKeys[1], "type") == nameof(TestWorkCategory.TechnicalGraphQl)
                && Tv(planKeys[2], "type") == nameof(TestWorkCategory.TechnicalIntegration) && Tv(planKeys[3], "type") == nameof(TestWorkCategory.TechnicalE2E)
                && Tv(planKeys[2], "testdata") is { Length: > 0 });
            Record("TECH-B41", "A manual-only case is never asked for technical fields and saves", "plan", "no technical section; saved as Manuell",
                $"{manualOnly ?? "ok"}; stored kind {Kind(planKeys[4])}", manualOnly is null && Kind(planKeys[4]) == ScenarioTestKind.Manual);

            var overview = await OverviewAsync(page, key);
            var planCases = overview.Cases.Where(c => c.PlanId == draft.Id).ToList();
            var sourceProblems = planKeys.Where(k => planCases.SingleOrDefault(c => c.CaseId == caseIds[k]) is not { } c
                || c.ScenarioIdentity != byKey[k].SourceIdentity || TestOverviewBrowserSession.Normalize(c.SpecificationPath ?? "").Replace($"{W.Name}/", "") != k.Document).Select(k => k.Token).ToList();
            Record("TECH-B42", "Each case keeps its source scenario identity and document", "plan", "5/5 identities and documents match",
                sourceProblems.Count == 0 ? "5/5" : "differing " + Set(sourceProblems), sourceProblems.Count == 0,
                planCases.ToDictionary(c => c.CaseId, c => new { c.ScenarioIdentity, c.SpecificationPath, c.Module, c.TestKind }));

            // ── Plans ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
            var techCases = planKeys.Take(4).Select(k => caseIds[k]).ToList();
            var shown = await TechnicalPlanCasesAsync(page, draft.Id);
            var (missP, extraP) = Diff(techCases, shown.Keys);
            Record("TECH-B43", "Testplaner shows the plan with exactly its technical cases", "plan",
                $"4 technical cases {Set(techCases)}", $"missing {Set(missP)}; extra {Set(extraP)}", missP.Count == 0 && extraP.Count == 0);

            var before = overview.Plans.Count;
            var added = await TestOverviewCaseSeeding.SendAsync<TestPlanDraft>(host, page, "POST", "api/test-plan-suggestions/project-drafts", new CreateProjectTestPlanRequest
            {
                ProjectKey = key, DiscoveryId = last.DiscoveryId, CandidateIds = [byKey[new(W.D1, "LYR-DUP")].CandidateId], DraftId = draft.Id, BaseRevision = stored!.Revision,
                CreationRequestId = "vega-add-dup",
            });
            var dupCase = added.Cases.Single(c => c.Source.ScenarioId == byKey[new(W.D1, "LYR-DUP")].CandidateId || c.Generated.SourceIdentity == byKey[new(W.D1, "LYR-DUP")].SourceIdentity).Source.ScenarioId;
            // The plan changed outside this page (the API add above): open it again first — the editor refuses a save on an older revision (409
            // «draft-changed», correct optimistic concurrency) and the test must not play two writers at once.
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plan?draft={draft.Id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            var addPrep = await PrepareTechnicalAsync(page, draft.Id, "LYR-DUP", TestWorkCategory.TechnicalOther, new() { ["objective"] = "Checkout summary for a duplicated title" }, rowIndex: 0);
            overview = await OverviewAsync(page, key);
            Record("TECH-B44", "Add a technical case to the EXISTING plan (no second plan)", "plan", $"same plan id, plans {before}, 6 cases",
                $"plan {added.Id}; plans {overview.Plans.Count}; cases {added.Cases.Count}; {addPrep ?? "prepared"}", added.Id == draft.Id && overview.Plans.Count == before && added.Cases.Count == 6 && addPrep is null);
            techCases.Add(dupCase);

            // Reload the page that is verified (Testplaner), after it has rendered: reloading the plan editor and leaving it 0.2 s later aborted the
            // app's boot (a «blazor.boot.json: Failed to fetch» console error caused by the test, not the product).
            await TechnicalPlanCasesAsync(page, draft.Id);
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            shown = await TechnicalPlanCasesAsync(page, draft.Id);
            (missP, extraP) = Diff(techCases, shown.Keys);
            var specs = overview.Cases.Where(c => c.PlanId == draft.Id).Select(c => c.SpecificationPath).Distinct().Count();
            Record("TECH-B45", "Plan membership survives reload; the plan spans several specifications and both modules", "plan",
                "5 technical cases; 4 documents", $"missing {Set(missP)}; extra {Set(extraP)}; documents {specs}", missP.Count == 0 && extraP.Count == 0 && specs == 4);
            Record("TECH-B46", "Shared plan is not duplicated between Manual and Technical Testing", "plan", "one stored plan",
                $"overview plans {overview.Plans.Count}, Testplaner cards {await page.GetByTestId("mt-plan").CountAsync()}",
                overview.Plans.Count == 1 && await page.GetByTestId("mt-plan").CountAsync() == 1);

            // ── Execute ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
            // V4 round 9: results are recorded only in an environment whose SERVER-SIDE binding is the plan's source version. The tester binds the
            // active environment to Lyra (Target Application) — Lyra's current import, the version this plan was made from.
            var boundToLyra = await s.BindEnvironmentAsync(W.Name);
            Record("TECH-B47-env", "Bind the active environment to Lyra before recording (server-side execution validation)", "plan", "bound",
                boundToLyra ? "bound" : "not bound", boundToLyra);
            var runs = new (W.Key Key, ScenarioExecutionStatus Status, string Env, string Actual, string Evidence, string Defect)[]
            {
                (planKeys[0], ScenarioExecutionStatus.Passed, "QA", "201 Created, checkout id returned", "corr-LYR-0001", ""),
                (planKeys[1], ScenarioExecutionStatus.Failed, "QA", "500 on approveReturn", "corr-LYR-0002", "BUG-4711"),
                (planKeys[2], ScenarioExecutionStatus.Blocked, "QA", "Billing topic not reachable from QA", "", ""),
            };
            var recorded = new List<string>();
            foreach (var r in runs) recorded.Add(await RecordResultAsync(page, draft.Id, caseIds[r.Key], r.Status, r.Env, r.Actual, r.Evidence, r.Defect) ?? "ok");
            shown = await TechnicalPlanCasesAsync(page, draft.Id);
            var statusProblems = runs.Where(r => shown.GetValueOrDefault(caseIds[r.Key]) != r.Status.ToString()).Select(r => $"{r.Key.Token}={shown.GetValueOrDefault(caseIds[r.Key])}").ToList();
            Record("TECH-B47", "Record Passed, Failed and Blocked for three technical cases", "plan", "Passed / Failed / Blocked",
                $"{string.Join(", ", recorded)}; differing {Set(statusProblems)}", recorded.All(x => x == "ok") && statusProblems.Count == 0);

            var secretRun = await RecordResultAsync(page, draft.Id, caseIds[planKeys[3]], ScenarioExecutionStatus.Passed, "QA", "password=hunter2-not-real", "", "", expectRefusal: true);
            shown = await TechnicalPlanCasesAsync(page, draft.Id);
            Record("TECH-B48", "A secret-like actual result is refused; the case stays not run", "plan", "refused, NotRun",
                $"{secretRun ?? "no refusal"}; status {shown.GetValueOrDefault(caseIds[planKeys[3]])}", secretRun is not null && shown.GetValueOrDefault(caseIds[planKeys[3]]) == "NotRun");

            var execution = await TestOverviewCaseSeeding.GetAsync<PlanExecutionView>(host, page, $"api/test-plan-suggestions/drafts/{draft.Id}/execution");
            var events = execution!.Occurrences.SelectMany(o => o.History).Where(e => e.CaseId is not null).ToList();
            var fieldProblems = new List<string>();
            foreach (var r in runs)
            {
                var ev = events.Where(e => e.CaseId == caseIds[r.Key]).MaxBy(e => e.At);
                if (ev is null) { fieldProblems.Add($"{r.Key.Token}: no event"); continue; }
                if (ev.Status != r.Status) fieldProblems.Add($"{r.Key.Token}: status {ev.Status}");
                if (ev.Environment != r.Env) fieldProblems.Add($"{r.Key.Token}: environment {ev.Environment}");
                if (ev.Actual != r.Actual) fieldProblems.Add($"{r.Key.Token}: actual {ev.Actual}");
                if (r.Evidence.Length > 0 && ev.Evidence?.Contains(r.Evidence) != true) fieldProblems.Add($"{r.Key.Token}: evidence {string.Join("|", ev.Evidence ?? [])}");
                if (r.Defect.Length > 0 && ev.DefectReference != r.Defect) fieldProblems.Add($"{r.Key.Token}: defect {ev.DefectReference}");
                if (string.IsNullOrWhiteSpace(ev.By)) fieldProblems.Add($"{r.Key.Token}: no executor");
                if (ev.PlanRevision is null) fieldProblems.Add($"{r.Key.Token}: no plan revision");
                if (Math.Abs((DateTimeOffset.UtcNow - ev.At).TotalMinutes) > 30) fieldProblems.Add($"{r.Key.Token}: timestamp {ev.At:O}");
            }
            Record("TECH-B49", "Execution history: status, environment, actual result, evidence, defect, executor, timestamp, plan revision", "plan",
                "all fields stored per case", fieldProblems.Count == 0 ? $"{events.Count} case events, all fields present" : string.Join("; ", fieldProblems), fieldProblems.Count == 0,
                events.Select(e => new { e.CaseId, e.Status, e.Environment, e.Actual, e.Evidence, e.DefectReference, e.By, e.At, e.PlanRevision }).ToList());

            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            shown = await TechnicalPlanCasesAsync(page, draft.Id);
            var summary = await page.Locator($"[data-testid=mt-plan][data-plan=\"{draft.Id}\"] [data-testid=ttp-execution]").InnerTextAsync();
            var notRun = techCases.Where(c => !runs.Any(r => caseIds[r.Key] == c)).Where(c => shown.GetValueOrDefault(c) != "NotRun").ToList();
            Record("TECH-B50", "After reload: results kept; other cases stay «ikke kjørt» (never inferred)", "plan",
                "3 results; others NotRun", $"differing not-run {Set(notRun)}; plan summary «{summary}»",
                notRun.Count == 0 && runs.All(r => shown.GetValueOrDefault(caseIds[r.Key]) == r.Status.ToString()));
            Record("TECH-B51", "Plan-level summary counts the recorded results", "plan", "1 bestått · 1 feilet · 1 blokkert", summary,
                summary.Contains("1 bestått", StringComparison.Ordinal) && summary.Contains("1 feilet", StringComparison.Ordinal) && summary.Contains("1 blokkert", StringComparison.Ordinal));

            await OpenDashboardAsync(page);
            var exec = await KpisAsync(page);
            Record("TECH-B52", "Dashboard execution and preparation figures", "project", "prepared 5, executed 3, passed 1, failed 1, blocked 1",
                $"prepared {exec.GetValueOrDefault("prepared")}, executed {exec.GetValueOrDefault("executed")}, passed {exec.GetValueOrDefault("passed")}, failed {exec.GetValueOrDefault("failed")}, blocked {exec.GetValueOrDefault("blocked")}",
                exec.GetValueOrDefault("prepared") == 5 && exec.GetValueOrDefault("executed") == 3 && exec.GetValueOrDefault("passed") == 1
                && exec.GetValueOrDefault("failed") == 1 && exec.GetValueOrDefault("blocked") == 1);
            var automated = exec.GetValueOrDefault("automated");
            Record("TECH-B53", "Source-code test evidence is never counted as executed", "project", "automated 0 (none in the fixture) and executed only from recorded results",
                $"automated {automated}, executed {exec.GetValueOrDefault("executed")}", automated == 0 && exec.GetValueOrDefault("executed") == 3);

            // Navigation from an execution figure to the plan and back to the dashboard.
            await TechnicalDashboardDetails.OpenAsync(page);
            await page.Locator("[data-testid=ttd-kpi][data-key=failed] [data-testid=ttd-open]").ClickAsync();
            await page.WaitForURLAsync(u => u.Contains("manual-testing/plan", StringComparison.Ordinal), new() { Timeout = 60000 });
            var planUrl = page.Url;
            await page.GetByTestId("mtp-case").Or(page.GetByTestId("mtp-rows-none")).Or(page.GetByTestId("mtp-technical")).First.WaitForAsync(new() { Timeout = 120000 });
            await page.WaitForTimeoutAsync(1000);
            var visibleBeforeToggle = await page.GetByTestId("mtp-case").CountAsync();
            await ShowTechnicalAsync(page);
            await page.GetByTestId("mtp-case").First.WaitForAsync(new() { Timeout = 60000 });
            var failedShown = await page.GetByTestId("mtp-case").CountAsync();
            await page.EvaluateAsync("() => history.go(-1)");
            await page.WaitForURLAsync(u => u.TrimEnd('/').EndsWith("/technical-testing", StringComparison.Ordinal), new() { Timeout = 60000 });
            var afterBack = await KpisAsync(page);
            Record("TECH-B54", "«Feilet» opens exactly the failed case in the plan; back returns to the dashboard with the same figures", "project",
                "1 case; failed 1 after back", $"{planUrl}: {failedShown} case(s) ({visibleBeforeToggle} visible before «Vis teknisk innhold»); failed {afterBack.GetValueOrDefault("failed")}", failedShown == 1 && afterBack.GetValueOrDefault("failed") == 1);

            // «Begge» in the BROWSER (Finn og forstå's method choice; its scenario's document D1 chosen in the shared scope). Finn og forstå then
            // stores a discovery of D1 only, and that becomes the project's latest discovery (by design every selection's discovery does).
            var bothId = byKey[W.Both].SourceIdentity;
            var bothOk = await ChooseBothInBrowserAsync(s, key, byKey[W.Both]);
            var d1Last = await LastAsync(page, key);
            var d1Candidate = d1Last.Candidates.FirstOrDefault(c => c.SourceIdentity == bothId);
            var bothDecision = d1Candidate is null ? null : StoryGroupingEngine.TestKindDecision((await GroupingAsync(page, key, SpecPathOf(d1Candidate)!))!, d1Candidate.CandidateId);
            Record("TECH-B15", "Choose «Begge» for LYR-CHK-D1-S2 in Finn og forstå (browser, document D1)", "document D1", "saved decision Both",
                $"{bothOk ?? "clicked"}; stored {bothDecision?.Kind.ToString() ?? "none"}; candidate id in this discovery {d1Candidate?.CandidateId} (project discovery: {byKey[W.Both].CandidateId})",
                bothDecision?.Kind == ScenarioTestKind.Both);

            // V4 round 5 (DEF-V4-R4-04, fixed): partial discoveries never change the project population nor drop a choice. Expected identities
            // come from the fixture (6 Teknisk + 1 Begge by source identity), compared with the dashboard's drill-down as exact sets.
            var both = bothDecision?.Kind == ScenarioTestKind.Both;
            var choiceIds = W.TechnicalIn(new("Hele prosjektet"), withBoth: both).Select(k => byKey[k].SourceIdentity).ToList();
            async Task<(int Value, List<string> Missing, List<string> Extra, int Docs)> ProjectChoicesAsync()
            {
                await OpenDashboardAsync(page);
                await s.SelectModuleAsync(null, wait: false); await s.WaitForScopeSavedAsync();
                var kpi = await KpisAsync(page);
                var shownIds = kpi.GetValueOrDefault("deviation") == 0 ? new HashSet<string>() : await DrillAsync(page, "deviation");
                var (missing, extra) = Diff(choiceIds, shownIds);
                var population = await TechnicalAsync(page, key);
                var docs = population.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification).Select(SpecPathOf).Distinct().Count();
                return (kpi.GetValueOrDefault("deviation"), missing, extra, docs);
            }
            var afterD1 = await ProjectChoicesAsync();
            var docsInLatest = d1Last.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification).Select(SpecPathOf).Distinct().Count();
            Record("TECH-B15a", "Project scope after Finn og forstå ran on document D1 only", "project",
                $"deviation {choiceIds.Count}, exact identities; the technical population still holds every document",
                $"deviation {afterD1.Value}; missing {Set(afterD1.Missing)}; extra {Set(afterD1.Extra)}; latest discovery {docsInLatest} document(s), technical population {afterD1.Docs} document(s) with choices",
                afterD1.Value == choiceIds.Count && afterD1.Missing.Count == 0 && afterD1.Extra.Count == 0, choiceIds);

            // Finn og forstå on D2 too (another one-document discovery; D2's US1/AC1 has the same candidate id as D1's in such a discovery).
            await OpenDashboardAsync(page);
            await s.SelectModuleAsync(W.App.ModuleKey("Orders"), wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectPackAsync(W.CheckoutPack, wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectDocumentAsync(W.D2, wait: false); await s.WaitForScopeSavedAsync();
            await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 180000 });
            await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
            var afterD2 = await ProjectChoicesAsync();
            Record("TECH-B15c", "After Finn og forstå ran on document D2: D1's choices (and every other) are intact", "project",
                $"deviation {choiceIds.Count}, exact identities", $"deviation {afterD2.Value}; missing {Set(afterD2.Missing)}; extra {Set(afterD2.Extra)}",
                afterD2.Value == choiceIds.Count && afterD2.Missing.Count == 0 && afterD2.Extra.Count == 0);

            // Back to «Alle moduler» in Finn og forstå too (project-wide discovery): still every choice.
            await RediscoverProjectAsync(s, key);
            var restored = await ProjectChoicesAsync();
            Record("TECH-B15b", "Back to «Alle moduler» (dashboard and Finn og forstå): every choice in force", "project",
                $"deviation {choiceIds.Count}, exact identities, population over 4 documents",
                $"deviation {restored.Value}; missing {Set(restored.Missing)}; extra {Set(restored.Extra)}; technical population {restored.Docs} document(s) with choices",
                restored.Value == choiceIds.Count && restored.Missing.Count == 0 && restored.Extra.Count == 0);

            // The server's read model (the overview both workspaces read): exactly these choices by identity, no duplicates, nothing ambiguous.
            var decisions = (await OverviewAsync(page, key)).MethodDecisions;
            var expectedKinds = W.Technical.Select(k => (byKey[k].SourceIdentity, ScenarioTestKind.Technical)).ToList();
            if (both) expectedKinds.Add((byKey[W.Both].SourceIdentity, ScenarioTestKind.Both));
            var actualKinds = decisions.Select(d => (d.SourceIdentity ?? "(none)", d.Kind)).ToList();
            var (missK, extraK) = Diff(expectedKinds.Select(x => $"{x.Item1}={x.Item2}"), actualKinds.Select(x => $"{x.Item1}={x.Item2}"));
            Record("TECH-B15d", "Server read model: the method choices by stable source identity (Manual/Technical/Both)", "project",
                $"{expectedKinds.Count} choices, each identity once", $"{decisions.Count} choices; missing {Set(missK)}; extra {Set(extraK)}",
                missK.Count == 0 && extraK.Count == 0 && decisions.Count == expectedKinds.Count, actualKinds.Select(x => $"{x.Item1}={x.Item2}").ToList());

            // The «Begge» choice (made under the D1-only discovery's id) must continue into V2 like the Teknisk ones.
            var bothCarriedFrom = key;
            var bothStored = bothDecision?.Kind == ScenarioTestKind.Both;
            // ── A newer import of the same application ───────────────────────────────────────────────────────────────────────────────────
            await s.ImportArchiveAsync(W.Name, W.Archive(W.AppV2), asNewVersion: true, withSource: true);
            var key2 = await DiscoverAsync(page, previous: key);
            var expectedKey2 = "import:import-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(W.Archive(W.AppV2))).ToLowerInvariant()[..16];
            Record("TECH-B55", "Import V2 of Lyra as a new version; the workspace shows exactly V2", "project", expectedKey2, key2, key2 == expectedKey2);
            var last2 = await LastAsync(page, key2);
            var byKey2 = ScenarioMap(last2);
            var carried = new List<string>(); var notCarried = new List<string>();
            foreach (var k in W.Technical)
            {
                var g = await GroupingAsync(page, key2, SpecPathOf(byKey2[k])!);
                var d = StoryGroupingEngine.TestKindDecision(g!, byKey2[k].CandidateId);
                var want = k == W.Both ? ScenarioTestKind.Both : ScenarioTestKind.Technical;
                if (d is { } x && x.Kind == want && x.InheritedFrom == key) carried.Add(k.Token + "@" + k.Document); else notCarried.Add($"{k.Token}@{k.Document}={d?.Kind}/{d?.InheritedFrom}");
            }
            Record("TECH-B56", "Method choices (Teknisk ×6) continue into V2 by source identity", "project", "6/6 carried from V1",
                $"{carried.Count} carried; not carried {Set(notCarried)}", notCarried.Count == 0 && carried.Count == 6);

            {
                var g = await GroupingAsync(page, key2, SpecPathOf(byKey2[W.Both])!);
                var d = StoryGroupingEngine.TestKindDecision(g!, byKey2[W.Both].CandidateId);
                if (!bothStored) NotVerified("TECH-B56b", "The browser «Begge» choice continues into V2", "depends on TECH-B15 (no «Begge» choice was stored)");
                else Record("TECH-B56b", "The browser «Begge» choice continues into V2", "project", $"Both, inherited from {bothCarriedFrom}",
                    $"{d?.Kind.ToString() ?? "none"} / {d?.InheritedFrom ?? "-"}", d is { Kind: ScenarioTestKind.Both } && d.InheritedFrom == bothCarriedFrom);
            }
            var overview2 = await OverviewAsync(page, key2);
            var v2Cases = overview2.Cases.Where(c => c.PlanId == draft.Id).ToList();
            Record("TECH-B57", "The plan follows V2: same plan, same six cases, no duplicate plan", "plan", $"plan {draft.Id}, 6 cases, 1 plan",
                $"plans {overview2.Plans.Count}; cases {v2Cases.Count}", overview2.Plans.Count == 1 && v2Cases.Count == 6 && overview2.Plans[0].Id == draft.Id);
            var stored2 = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{draft.Id}");
            var tv2 = stored2!.Cases.Single(c => c.Source.ScenarioId == caseIds[planKeys[0]]).Edits.TemplateValues ?? [];
            Record("TECH-B58", "Technical details are unchanged after V2", "plan", "REST case: type, operation and edited response kept",
                $"type {tv2.GetValueOrDefault("tech.type")}; operation {tv2.GetValueOrDefault("tech.operation")}; response {tv2.GetValueOrDefault("tech.response")}",
                tv2.GetValueOrDefault("tech.type") == nameof(TestWorkCategory.TechnicalApi) && tv2.GetValueOrDefault("tech.operation") == api["operation"]
                && tv2.GetValueOrDefault("tech.response") == "201 Created with a checkout id and a Location header");
            var execution2 = await TestOverviewCaseSeeding.GetAsync<PlanExecutionView>(host, page, $"api/test-plan-suggestions/drafts/{draft.Id}/execution");
            var events2 = execution2!.Occurrences.SelectMany(o => o.History).Where(e => e.CaseId is not null).Select(e => e.Id).ToHashSet();
            Record("TECH-B59", "Execution history is unchanged after V2", "plan", $"{events.Count} events, same ids",
                $"{events2.Count} events; same ids {events.All(e => events2.Contains(e.Id))}", events2.Count == events.Count && events.All(e => events2.Contains(e.Id)));
            var changedCase = v2Cases.SingleOrDefault(c => c.CaseId == caseIds[planKeys[0]]);
            Record("TECH-B60", "The case of the changed scenario (LYR-CHK-D1-S1) is marked as affected by the source change", "plan",
                "SourceState Changed or NotCompared (never silently current)", $"SourceState {changedCase?.SourceState}",
                changedCase?.SourceState is CaseSourceState.Changed or CaseSourceState.NotCompared);

            await OpenDashboardAsync(page);
            var kpi2 = await KpisAsync(page);
            Record("TECH-B61", "Dashboard after V2: same technical work and results", "project", $"api {W.Rest.Count}, graphql {W.GraphQl.Count}, deviation {(bothStored ? 7 : 6)} (6 Teknisk{(bothStored ? " + Begge" : "; Begge not stored, TECH-B15")}), executed 3",
                $"api {kpi2.GetValueOrDefault("api")}, graphql {kpi2.GetValueOrDefault("graphql")}, deviation {kpi2.GetValueOrDefault("deviation")}, executed {kpi2.GetValueOrDefault("executed")}, source {kpi2.GetValueOrDefault("source")}",
                kpi2.GetValueOrDefault("api") == W.Rest.Count && kpi2.GetValueOrDefault("graphql") == W.GraphQl.Count && kpi2.GetValueOrDefault("deviation") == (bothStored ? 7 : 6) && kpi2.GetValueOrDefault("executed") == 3);
            await s.SelectModuleAsync(W.App.ModuleKey("Orders"), wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectPackAsync(W.CheckoutPack, wait: false); await s.WaitForScopeSavedAsync();
            var docOptions = (await s.OptionsAsync("ssp-specification")).Where(o => o.Value.Length > 0).Select(o => o.Text).ToList();
            var dupOptions = docOptions.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Record("TECH-B62a", "After V2 the document list of 001-checkout holds each document once", "specification 001-checkout (V2)",
                "2 options: spec.md, payments.md", $"{docOptions.Count} options: {string.Join(" | ", docOptions)}", docOptions.Count == 2 && dupOptions.Count == 0);
            await s.SelectDocumentAsync(W.D2, wait: false); await s.WaitForScopeSavedAsync();
            await CheckScopeAsync("TECH-B62", "Document D2 in V2: the same identities as in V1", page, new("Dokument D2", "Orders", W.CheckoutPack, W.D2), $"Dokument {W.Name}/{W.D2}", byKey2, opIds, drill: true);
            await s.SelectModuleAsync(null, wait: false); await s.WaitForScopeSavedAsync();

            NotApplicable("TECH-B63", "Executor identity", "Local Tester Mode: the executor is the local user label; signed-in identity is not configured in the isolated host (stored By verified non-empty in TECH-B49)");
            NotVerified("TECH-B64", "Technical E2E across modules (one flow in several modules)", "no fixture flow spans modules; cross-module attribution is an open product question (V4 report)");
            NotApplicable("TECH-B65", "Case-level revision association shown in the UI", "the plan revision is stored per result (TECH-B49) but not shown on the technical plans page (gap, reported)");
            NotVerified("TECH-B66", "Filter parity with more than 2,000 records", "outside this journey; open V4 item");

            // ── Hygiene ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
            List<string> consoleErrors; lock (_console) consoleErrors = [.. _console];
            // TECH-B48 provokes one refusal on purpose (400 secret-value from the execution form): its single «400» resource line is expected.
            var intentional = consoleErrors.FirstOrDefault(m => m.Contains("status of 400", StringComparison.Ordinal));
            var unexpected = consoleErrors.Where(m => !ReferenceEquals(m, intentional)).ToList();
            Record("TECH-B67", "No unexpected browser console errors during the journey", "-", "0 (besides the one intentional 400 of TECH-B48)",
                $"{unexpected.Count}: {string.Join(" | ", unexpected.Take(5))}", unexpected.Count == 0);
            Record("TECH-B68", "Only the isolated host was reached; no server error", "-", "0 violations, 0 5xx",
                $"{host.Violations.Count} violations, {s.FailedRequests.Count} 5xx: {string.Join(" | ", s.FailedRequests.Take(5))}", host.Violations.Count == 0 && s.FailedRequests.Count == 0);

            await SaveAsync();
            _rows.Where(r => r.Result == "FAIL").Select(r => $"{r.Id} {r.Action}: expected {r.Expected}; actual {r.Actual}").Should().BeEmpty();
            failed = false;
        }
        finally
        {
            await SaveAsync();
            await host.FinishContextAsync(context, "tech-workflow", failed);
        }
    }

    private async Task SaveAsync()
    {
        Directory.CreateDirectory(host.EvidenceDirectory);
        await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "tech-workflow.json"), JsonSerializer.Serialize(_rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    // ── Scope check: figures and exact drill-down identities against the oracle ───────────────────────────────────────────────────────────

    private async Task CheckScopeAsync(string id, string action, IPage page, W.Scope scope, string expectedScope, Dictionary<W.Key, DiscoveredScenario> byKey,
        Dictionary<W.Operation, string> opIds, bool drill, bool withBoth = false)
    {
        try
        {
            await OpenDashboardAsync(page);
            var shownScope = await page.GetByTestId("ttd").GetAttributeAsync("data-scope");
            var kpi = await KpisAsync(page);
            var wantDeviation = W.TechnicalIn(scope, withBoth).Select(k => byKey[k].SourceIdentity).ToList();
            var wantApi = W.RestIn(scope).Select(o => opIds[o]).ToList();
            var wantGraph = W.GraphQlIn(scope).Select(o => opIds[o]).ToList();
            var problems = new List<string>();
            if (shownScope != expectedScope) problems.Add($"scope «{shownScope}»");
            foreach (var (k, want) in new[] { ("deviation", wantDeviation.Count), ("api", wantApi.Count), ("graphql", wantGraph.Count) })
                if (kpi.GetValueOrDefault(k) != want) problems.Add($"{k} {kpi.GetValueOrDefault(k)}≠{want}");
            var drilled = new Dictionary<string, object>();
            if (drill)
                foreach (var (k, want) in new[] { ("deviation", wantDeviation), ("api", wantApi), ("graphql", wantGraph) })
                {
                    if (kpi.GetValueOrDefault(k) == 0 && want.Count > 0) { problems.Add($"{k}: figure 0, nothing to open"); continue; }
                    if (want.Count == 0)
                    {
                        if (await page.Locator($"[data-testid=ttd-kpi][data-key={k}] [data-testid=ttd-open]").CountAsync() > 0) problems.Add($"{k}: 0 but clickable");
                        continue;
                    }
                    await OpenDashboardAsync(page);
                    await TechnicalDashboardDetails.OpenAsync(page);
                    await page.Locator($"[data-testid=ttd-kpi][data-key={k}] [data-testid=ttd-open]").ClickAsync();
                    await page.WaitForURLAsync(u => u.Contains($"work={k}", StringComparison.Ordinal), new() { Timeout = 60000 });
                    var items = await ItemsAsync(page);
                    var listScope = await page.GetByTestId("twl-total").GetAttributeAsync("data-scope");
                    var (missing, extra) = Diff(want, items);
                    if (missing.Count > 0 || extra.Count > 0) problems.Add($"{k} drill: missing {Set(missing)} extra {Set(extra)}");
                    if (listScope != expectedScope) problems.Add($"{k} drill scope «{listScope}»");
                    drilled[k] = new { expected = want, shown = items, missing, extra };
                }
            if (drill) await OpenDashboardAsync(page); // the next scope choice is made on the dashboard (the drill-down page has no picker)
            Record(id, action, scope.Label, $"scope «{expectedScope}»; deviation {wantDeviation.Count}, api {wantApi.Count}, graphql {wantGraph.Count}",
                problems.Count == 0 ? $"as expected (deviation {kpi.GetValueOrDefault("deviation")}, api {kpi.GetValueOrDefault("api")}, graphql {kpi.GetValueOrDefault("graphql")})" : string.Join("; ", problems),
                problems.Count == 0, new { kpi, drilled });
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException or KeyNotFoundException)
        {
            Record(id, action, scope.Label, expectedScope, "error: " + e.Message.Split('\n')[0], false);
        }
    }

    private async Task<HashSet<string>> DrillAsync(IPage page, string key)
    {
        await TechnicalDashboardDetails.OpenAsync(page);
        await page.Locator($"[data-testid=ttd-kpi][data-key={key}] [data-testid=ttd-open]").ClickAsync();
        await page.WaitForURLAsync(u => u.Contains($"work={key}", StringComparison.Ordinal), new() { Timeout = 60000 });
        var items = await ItemsAsync(page);
        await OpenDashboardAsync(page);
        return items;
    }

    // ── Plan editor (Planlegg og klargjør) ──────────────────────────────────────────────────────────────────────────────────────────────

    private async Task OpenCaseAsync(IPage page, Guid draftId, string token, int rowIndex = 0)
    {
        if (!page.Url.Contains($"draft={draftId}", StringComparison.Ordinal))
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plan?draft={draftId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await ShowTechnicalAsync(page);
        var row = page.GetByTestId("mtp-scenario").Filter(new() { HasTextString = token }).Nth(rowIndex);
        await row.WaitForAsync(new() { Timeout = 180000 });
        await row.GetByTestId("mtp-case").First.ClickAsync();
        await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("mtp-detail-state").Or(page.GetByTestId("mtp-kind")).First).ToBeVisibleAsync(new() { Timeout = 60000 });
    }

    /// <summary>Opens the case, makes it «Teknisk» (and the template, when given), types the values and saves. Null = saved; otherwise what went
    /// wrong (with <paramref name="expectRefusal"/>: «refused: …» when the save was refused and the warning shown, then the change is discarded).</summary>
    private async Task<string?> PrepareTechnicalAsync(IPage page, Guid draftId, string token, TestWorkCategory? type, Dictionary<string, string> values, bool expectRefusal = false, int rowIndex = 0)
    {
        try
        {
            await OpenCaseAsync(page, draftId, token, rowIndex);
            if ((await page.GetByTestId("mtp-kind").GetAttributeAsync("data-kind")) != nameof(ScenarioTestKind.Technical))
                await page.Locator("[data-testid=mtp-kind-option][data-kind=Technical]").ClickAsync();
            await page.GetByTestId("tcd").WaitForAsync(new() { Timeout = 30000 });
            if (type is { } t) await page.GetByTestId("tcd-type").SelectOptionAsync(t.ToString());
            await page.GetByTestId("tcd-advanced").EvaluateAsync("d => d.open = true");
            foreach (var (k, v) in values) await page.Locator($"[data-testid=tcd-input][data-key={k}]").FillAsync(v);
            var warned = await page.GetByTestId("tcd-secret").CountAsync() > 0;
            if (expectRefusal && await page.GetByTestId("mtp-save").IsDisabledAsync())
            {
                if (await page.GetByTestId("mtp-discard").IsEnabledAsync()) await page.GetByTestId("mtp-discard").ClickAsync();
                return $"refused: warned={warned}, save disabled in the editor";
            }
            await page.GetByTestId("mtp-save").ClickAsync();
            if (expectRefusal)
            {
                await page.GetByTestId("mtp-error").Or(page.Locator("[role=alert]").Filter(new() { HasTextRegex = new Regex("hemmelig|passord|token|nøkkel|secret", RegexOptions.IgnoreCase) })).First
                    .WaitForAsync(new() { Timeout = 30000 });
                var stillDirty = await page.GetByTestId("mtp-dirty").CountAsync() > 0;
                var message = await page.GetByTestId("mtp-error").CountAsync() > 0 ? await page.GetByTestId("mtp-error").InnerTextAsync() : "(alert)";
                if (await page.GetByTestId("mtp-discard").IsEnabledAsync()) await page.GetByTestId("mtp-discard").ClickAsync();
                return $"refused: warned={warned}, still unsaved={stillDirty}, «{message.Trim()}»";
            }
            await Assertions.Expect(page.GetByTestId("mtp-dirty")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            if (await page.GetByTestId("mtp-error").CountAsync() > 0) return "error: " + await page.GetByTestId("mtp-error").InnerTextAsync();
            return null;
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException) { return "error: " + e.Message.Split('\n')[0]; }
    }

    private async Task<string?> PrepareManualAsync(IPage page, string token)
    {
        try
        {
            await ShowTechnicalAsync(page);
            var row = page.GetByTestId("mtp-scenario").Filter(new() { HasTextString = token }).First;
            await row.GetByTestId("mtp-case").First.ClickAsync();
            await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 60000 });
            await page.Locator("[data-testid=mtp-kind-option][data-kind=Manual]").ClickAsync();
            if (await page.GetByTestId("tcd").CountAsync() > 0) return "technical section shown for a manual case";
            await page.GetByTestId("mtp-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-dirty")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            return await page.GetByTestId("mtp-error").CountAsync() > 0 ? "error: " + await page.GetByTestId("mtp-error").InnerTextAsync() : null;
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException) { return "error: " + e.Message.Split('\n')[0]; }
    }

    /// <summary>Planlegg og klargjør hides technical cases unless «Vis teknisk innhold» is on (a person's display choice): turned on here.</summary>
    private static async Task ShowTechnicalAsync(IPage page)
    {
        var toggle = page.GetByTestId("mtp-technical");
        await toggle.Or(page.GetByTestId("mtp-scenario")).First.WaitForAsync(new() { Timeout = 180000 });
        if (await toggle.CountAsync() > 0 && !await toggle.IsCheckedAsync()) await toggle.CheckAsync();
    }

    private async Task<Dictionary<string, string>> ReadTechnicalAsync(IPage page, string token, IEnumerable<string> keys)
    {
        await ShowTechnicalAsync(page);
        var row = page.GetByTestId("mtp-scenario").Filter(new() { HasTextString = token }).First;
        await row.WaitForAsync(new() { Timeout = 180000 });
        await row.GetByTestId("mtp-case").First.ClickAsync();
        await page.GetByTestId("tcd").WaitForAsync(new() { Timeout = 60000 });
        var values = new Dictionary<string, string> { ["type"] = await page.GetByTestId("tcd-type").InputValueAsync() };
        foreach (var k in keys) values[k] = await page.Locator($"[data-testid=tcd-input][data-key={k}]").InputValueAsync();
        return values;
    }

    private async Task<int> RevisionCountAsync(IPage page, Guid draftId)
    {
        var json = await TestOverviewCaseSeeding.GetAsync<JsonElement>(host, page, $"api/test-plan-suggestions/drafts/{draftId}/revisions");
        return json.ValueKind == JsonValueKind.Array ? json.GetArrayLength() : json.TryGetProperty("revisions", out var r) ? r.GetArrayLength() : -1;
    }

    // ── The plan's technical cases (2026-12-01: on Manual Testing → Testplaner, the one place for the shared plans — the former Technical
    //    Testing → Testplaner page redirects there; the per-case result form and its test ids moved with it) ───────────────────────────────

    private async Task<Dictionary<string, string>> TechnicalPlanCasesAsync(IPage page, Guid draftId)
    {
        if (!page.Url.Contains("/manual-testing/plans", StringComparison.Ordinal))
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mt-plans").WaitForAsync(new() { Timeout = 180000 });
        var plan = page.Locator($"[data-testid=mt-plan][data-plan=\"{draftId}\"]");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (await plan.CountAsync() == 0) return result;
        // The technical cases are read after the list is shown (one overview and the technical population): waited for, not assumed.
        try { await plan.GetByTestId("ttp-cases").WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 120000 }); }
        catch (TimeoutException) { return result; }
        await plan.GetByTestId("ttp-cases").EvaluateAsync("d => d.open = true");
        foreach (var c in await plan.GetByTestId("ttp-case").AllAsync()) result[(await c.GetAttributeAsync("data-case"))!] = (await c.GetAttributeAsync("data-execution"))!;
        return result;
    }

    private async Task<string?> RecordResultAsync(IPage page, Guid draftId, string caseId, ScenarioExecutionStatus status, string env, string actual, string evidence, string defect, bool expectRefusal = false)
    {
        try
        {
            await TechnicalPlanCasesAsync(page, draftId);
            var item = page.Locator($"[data-testid=mt-plan][data-plan=\"{draftId}\"] [data-testid=ttp-case][data-case=\"{caseId}\"]");
            await item.GetByTestId("ttp-record").ClickAsync();
            await item.GetByTestId("ttp-record-status").SelectOptionAsync(status.ToString());
            await item.GetByTestId("ttp-record-environment").FillAsync(env);
            await item.GetByTestId("ttp-record-actual").FillAsync(actual);
            if (evidence.Length > 0) await item.GetByTestId("ttp-record-evidence").FillAsync(evidence);
            if (defect.Length > 0) await item.GetByTestId("ttp-record-defect").FillAsync(defect);
            await item.GetByTestId("ttp-record-save").ClickAsync();
            if (expectRefusal)
            {
                await item.GetByTestId("ttp-record-error").WaitForAsync(new() { Timeout = 30000 });
                return "refused: " + (await item.GetByTestId("ttp-record-error").InnerTextAsync()).Trim();
            }
            await Assertions.Expect(item).ToHaveAttributeAsync("data-execution", status.ToString(), new() { Timeout = 60000 });
            return null;
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException) { return "error: " + e.Message.Split('\n')[0]; }
    }

    // ── Finn og forstå: the method choice in the browser ────────────────────────────────────────────────────────────────────────────────

    private async Task<string?> ChooseBothInBrowserAsync(TestOverviewBrowserSession s, string key, DiscoveredScenario scenario)
    {
        var page = s.Page;
        try
        {
            // The shared scope (document D1) is chosen on the dashboard's picker; Finn og forstå opens on it (the same shared choice).
            await OpenDashboardAsync(page);
            await s.SelectModuleAsync(W.App.ModuleKey("Orders"), wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectPackAsync(W.CheckoutPack, wait: false); await s.WaitForScopeSavedAsync();
            await s.SelectDocumentAsync(W.D1, wait: false); await s.WaitForScopeSavedAsync();
            await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 180000 });
            await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
            // The row by its scenario text (row ids follow the discovery Finn og forstå computed for this selection — DEF-V4-R4-01).
            var id = "(by text LYR-CHK-D1-S2)";
            // Scenario rows sit in story groups that start collapsed: «Vis alle grupper» first (what a person does to see every scenario).
            var expand = page.GetByTestId("mtd-groups-expand");
            await expand.Or(page.GetByTestId("mtd-scenario")).First.WaitForAsync(new() { Timeout = 120000 });
            if (await expand.CountAsync() > 0) await expand.First.ClickAsync();
            var row = page.GetByTestId("mtd-scenario").Filter(new() { HasTextString = "LYR-CHK-D1-S2" }).First;
            await row.WaitForAsync(new() { Timeout = 120000 });
            await row.GetByTestId("mtd-show-details").ClickAsync(); // details open only from «Vis detaljer» (2026-12-01)
            // The method choice sits in «Klassifisering, kilde og sporbarhet», a section that starts collapsed: opened as a person would.
            var secondary = page.GetByTestId("mtd-detail-secondary");
            await secondary.WaitForAsync(new() { Timeout = 60000 });
            if (await secondary.GetAttributeAsync("open") is null) await secondary.Locator("summary").First.ClickAsync();
            var both = page.Locator("[data-testid=mtd-kind-option][data-kind=Both]");
            await both.WaitForAsync(new() { Timeout = 60000 });
            try { await Assertions.Expect(both).ToBeEnabledAsync(new() { Timeout = 60000 }); }
            catch (PlaywrightException)
            {
                var title = await both.GetAttributeAsync("title");
                var basis = await page.GetByTestId("mtd-kind-basis").CountAsync() > 0 ? await page.GetByTestId("mtd-kind-basis").InnerTextAsync() : "-";
                var current = await page.GetByTestId("ssp-current").InnerTextAsync();
                return $"button disabled: «{title}»; basis «{basis.Trim()}»; scope «{current.Trim().Replace('\n', ' ')}»; row id {id}";
            }
            await both.ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtd-kind")).ToHaveAttributeAsync("data-decided", "true", new() { Timeout = 60000 });
            return null;
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException) { return "error: " + e.Message.Split('\n')[0]; }
    }

    /// <summary>Finn og forstå at «Alle moduler»: it computes and stores a project-wide discovery; returns it once it holds all four documents.</summary>
    private async Task<ScenarioDiscoveryResult> RediscoverProjectAsync(TestOverviewBrowserSession s, string key)
    {
        var page = s.Page;
        await OpenDashboardAsync(page); // «Alle moduler» in the shared scope (the dashboard's picker), then Finn og forstå opened on it
        await s.SelectModuleAsync(null, wait: false); await s.WaitForScopeSavedAsync();
        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
        await page.WaitForTimeoutAsync(5000);
        return await LastAsync(page, key); // what the dashboards now read (the caller checks it)
    }

    // ── Data helpers (the same supported API the pages call) ────────────────────────────────────────────────────────────────────────────

    [GeneratedRegex(@"\bLYR-(?:CHK-D\d-S\d|DUP|RET-S\d|INV-S\d)\b")]
    private static partial Regex TokenRe();

    private static string? SpecPathOf(DiscoveredScenario c) =>
        c.Story?.SpecificationPath ?? c.Evidence.FirstOrDefault(e => e.Kind == "specification")?.Reference?.Split('#')[0];

    private static Dictionary<W.Key, DiscoveredScenario> ScenarioMap(ScenarioDiscoveryResult result)
    {
        var map = new Dictionary<W.Key, DiscoveredScenario>();
        foreach (var c in result.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification))
        {
            if (SpecPathOf(c) is not { } path) continue;
            var doc = path.Replace('\\', '/').TrimStart('/');
            if (doc.StartsWith($"{W.Name}/", StringComparison.Ordinal)) doc = doc[(W.Name.Length + 1)..];
            foreach (var token in TokenRe().Matches(c.Title).Select(m => m.Value).Distinct()) map[new(doc, token)] = c;
        }
        return map;
    }

    private static List<string> Match(IReadOnlyList<DiscoveredScenario> candidates, IEnumerable<W.Operation> operations)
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

    private static bool Is(DiscoveredScenario c, W.Operation op) =>
        c.Evidence.Any(e => e.Reference.Contains(op.File, StringComparison.Ordinal))
        && op.Names.Any(n => Regex.IsMatch(c.Title, $@"(^|[^\w/{{}}]){Regex.Escape(n)}($|[^\w/{{}}])"));

    private async Task<string> DiscoverAsync(IPage page, string? previous = null)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var request = await page.RunAndWaitForRequestAsync(
                () => page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("projectKey=", StringComparison.Ordinal) && r.Url.Contains("/api/", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(KeyRe().Match(request.Url).Groups[1].Value);
            if (key == previous) { await page.WaitForTimeoutAsync(3000); continue; } // the switch to the new import is still being saved
            await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 300000 });
            await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
            // 2026-12-06 (d970608a): nothing is discovered until a module is chosen; this journey discovers the whole project.
            if (await ModuleFirstSteps.ChooseAllModulesIfAskedAsync(page))
                await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 300000 });
            for (var i = 0; i < 60; i++)
            {
                if (await LastAsync(page, key) is { Candidates.Count: > 0 } r && r.Candidates.Any(c => c.CapabilityId == TestScenarioDiscoveryEngineIds.Specification)) return key;
                await page.WaitForTimeoutAsync(2000);
            }
            throw new InvalidOperationException($"No discovery was stored for {key}.");
        }
        throw new InvalidOperationException($"The workspace still shows {previous} after the import.");
    }

    private Task<ScenarioDiscoveryResult> LastAsync(IPage page, string key) =>
        TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}")!;

    private async Task<ScenarioDiscoveryResult> TechnicalAsync(IPage page, string key) =>
        (await TestOverviewCaseSeeding.GetAsync<ScenarioDiscoveryResult>(host, page, $"api/test-plan-suggestions/discover/last?projectKey={Uri.EscapeDataString(key)}&focus=technical"))!;

    private async Task<ManualTestingOverview> OverviewAsync(IPage page, string key) =>
        (await TestOverviewCaseSeeding.GetAsync<ManualTestingOverview>(host, page, $"api/test-plan-suggestions/project/overview?projectKey={Uri.EscapeDataString(key)}"))!;

    private Task<StoryGroupingDocument?> GroupingAsync(IPage page, string key, string specPath) =>
        TestOverviewCaseSeeding.GetAsync<StoryGroupingDocument>(host, page,
            $"api/test-plan-suggestions/story-grouping?projectKey={Uri.EscapeDataString(key)}&specificationPath={Uri.EscapeDataString(specPath)}");

    private async Task DecideAsync(IPage page, string key, string specPath, string scenarioId, ScenarioTestKind kind)
    {
        var q = $"projectKey={Uri.EscapeDataString(key)}&specificationPath={Uri.EscapeDataString(specPath)}";
        var doc = await GroupingAsync(page, key, specPath);
        await TestOverviewCaseSeeding.SendAsync<StoryGroupingDocument>(host, page, "POST", $"api/test-plan-suggestions/story-grouping?{q}", new StoryGroupingChangeRequest
        {
            ExpectedRevision = doc!.Revision,
            Operations = [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = scenarioId, TestKind = kind, DisplayId = scenarioId }],
        });
    }

    private async Task OpenDashboardAsync(IPage page)
    {
        await page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await TechnicalDashboardDetails.WaitAsync(page, 180000);
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
    }

    private static async Task<Dictionary<string, int>> KpisAsync(IPage page)
    {
        await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
        await TechnicalDashboardDetails.KpisVisibleAsync(page);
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
