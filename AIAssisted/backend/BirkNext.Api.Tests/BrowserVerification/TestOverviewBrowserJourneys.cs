using FluentAssertions;
using Microsoft.Playwright;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Testoversikt browser journeys B01–B24 (V12, 2026-11-27) against <see cref="IsolatedBrowserHost"/>. Every expectation comes from the independent
/// fixture oracle (<see cref="TestOverviewFixture"/>); a journey fails on a different identity set even when the totals agree, on any console error,
/// on any 5xx answer and on any request to an origin outside the isolated host.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed partial class TestOverviewBrowserJourneys(IsolatedBrowserHost host) : IAsyncLifetime
{
    private static readonly SemaphoreSlim ImportGate = new(1, 1);
    private static bool _imported;
    private static Exception? _fixtureFailure;
    /// <summary>The seeded Aurora cases as the API stored them (plan id, case id).</summary>
    private static TestOverviewCaseSeeding.Seeded _seeded = null!;
    private IBrowserContext? _context;
    private TestOverviewBrowserSession _s = null!;
    private bool _passed;
    private string _name = "journey";

    private static F.Application A => F.Aurora;
    private static F.Application B => F.Borealis;
    private static F.Spec Spec(F.Application app, string module, string pack) => app.Specs.Single(s => s.Module == module && s.Pack == pack);
    private static F.Spec Booking1 => Spec(A, "Booking", "001-reservations");

    public async ValueTask InitializeAsync()
    {
        if (IsolatedBrowserHost.NotConfiguredReason() is not null) return;
        _context = await host.NewContextAsync();
        _s = await TestOverviewBrowserSession.OpenAsync(host, _context);
        await ImportGate.WaitAsync();
        try
        {
            if (_fixtureFailure is { } failed) throw new InvalidOperationException("The isolated fixture could not be prepared: " + failed.Message, failed);
            if (!_imported)
            {
                // Two applications through the real Project Import page (the supported user path; nothing is seeded behind the API's back).
                try
                {
                    await _s.ImportAsync(B);
                    await _s.ImportAsync(A);
                    _imported = true; // never imported twice, even when seeding fails below
                    _seeded = await TestOverviewCaseSeeding.SeedAsync(host, _s.Page, A);
                }
                catch (Exception e) { _fixtureFailure = e; await host.FinishContextAsync(_context, "fixture-import", failed: true); _context = null; throw; }
            }
        }
        finally { ImportGate.Release(); }
        // Each journey starts from the same state: Aurora current, all modules.
        await _s.UseAsync(A);
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);
        _s.ConsoleErrors.Clear();
        _s.FailedRequests.Clear();
        lock (host.Violations) host.Violations.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        if (_context is null) return;
        await host.FinishContextAsync(_context, _name, !_passed);
    }

    /// <summary>End-of-journey checks: no blocked request, no console error, no 5xx.</summary>
    private void Clean()
    {
        host.Violations.Should().BeEmpty("the browser may reach only the isolated host");
        _s.FailedRequests.Should().BeEmpty("no request may fail with a server error");
        _s.ConsoleErrors.Should().BeEmpty("the page logs no error");
        _passed = true;
    }

    private static HashSet<F.Key> Keys(IEnumerable<F.Key> keys) => [.. keys];

    /// <summary>The figures a scope must show, from the oracle: scenario proposals, priority bars, module/spec rows.</summary>
    private async Task ExpectFiguresAsync(F.Application app, F.Scope scope)
    {
        (await _s.KpiAsync("metric.scenarios")).Should().Be(F.ScenarioProposals(app, scope), "«Scenarioforslag» = acceptance scenarios + requirement-only proposals");
        var cases = F.CasesIn(app, scope);
        (await _s.KpiAsync("metric.testCases")).Should().Be(cases.Count, "the seeded cases of the scope's documents");
        (await _s.KpiAsync("metric.approved")).Should().Be(cases.Count(c => F.IsApproved(c.State)));
        (await _s.KpiAsync("metric.ready")).Should().Be(cases.Count(c => F.IsReady(c.State)), "approved is not ready");
        if (await _s.KpiAsync("metric.testPlans") is { } plans) plans.Should().Be(cases.Select(c => c.Plan).Distinct().Count(), "plans with cases in the scope");
        var noneCovered = await _s.NoneCoveredAsync();
        foreach (var p in new[] { "P1", "P2", "P3" })
        {
            var shown = await _s.BarValueAsync("chart.priority", p);
            (shown ?? 0).Should().Be(F.Priority(app, scope, p), $"priority bar {p}");
            // While no scenario has a case, the gaps chart says so in one line instead of repeating the priority bars (2026-12-03).
            if (noneCovered) F.GapOf(app, scope, p).Should().Be(F.Priority(app, scope, p), $"the line says every {p} scenario lacks a case");
            else ((await _s.BarValueAsync("chart.coverageGaps", p)) ?? 0).Should().Be(F.GapOf(app, scope, p), $"{p} without test cases");
        }
    }

    /// <summary>
    /// P1 follow-up contract (V12, 2026-11-27): the line states the oracle's count, and clicking it opens Finn og forstå with EXACTLY the oracle's
    /// P1-without-case scenarios of the scope — same tokens with the same multiplicity (a shared title in two documents is two scenarios), none
    /// missing, none extra. Equal counts with other identities fail.
    /// </summary>
    private async Task ExpectP1DestinationAsync(F.Application app, F.Scope scope)
    {
        var expected = F.P1WithoutCases(app, scope);
        var line = _s.Page.Locator("li[data-key='p1-uncovered'] [data-testid=mto-attention-open]");
        if (expected.Count == 0) { (await line.CountAsync()).Should().Be(0, "no P1 gap, no follow-up line"); return; }
        // 2026-12-15 (kit «Trenger oppmerksomhet»): the count is the item's title; the action names the destination.
        (await _s.Page.Locator("li[data-key='p1-uncovered'] [data-testid=mto-attention-text]").InnerTextAsync()).Should().StartWith($"{expected.Count} P1-scenario");
        var result = await _s.FollowUpToDiscoverAsync("p1-uncovered");
        result.Wanted.Should().Be(expected.Count, "the hand-over carries exactly the counted identities");
        result.Missing.Should().BeFalse("every handed-over scenario is in Finn og forstå's result");
        result.Found.Should().Be(expected.Count);
        result.Tokens.Should().BeEquivalentTo(expected.Select(k => k.Token), "the destination lists exactly the P1 scenarios of the scope");
    }

    /// <summary>
    /// Clicks a link that leaves the page. Observed 2026-11-28 (B23, once in five full runs): a click on «Scenarioforslag» right after a scope change
    /// was ignored while the page re-rendered. Up to three clicks, 10 s each; a link that never navigates still fails.
    /// </summary>
    private async Task ClickAwayAsync(ILocator link, string from)
    {
        for (var attempt = 1; ; attempt++)
        {
            await link.ClickAsync();
            try { await _s.Page.WaitForURLAsync(u => u != from, new() { Timeout = 10000, WaitUntil = WaitUntilState.Commit }); return; }
            catch (TimeoutException) when (attempt < 3) { }
        }
    }

    /// <summary>
    /// The browser's back (-1) or forward (+1) button. B23 investigation (2026-11-28): <c>Layout/WorkspaceSaveIndicator.razor</c> registers a
    /// LocationChangingHandler on every page, so Blazor answers a browser history step by undoing it and redoing it once the handlers have approved
    /// (NavigationManager popstate interception). Playwright's GoBack/GoForward wait for the history navigation they started; with that undo/redo
    /// the wait intermittently never completed («waiting for navigation until "Commit"», 60 s). The same user action is taken with history.go,
    /// and every caller then waits for the resulting ADDRESS — what a tester sees — instead of Playwright's navigation bookkeeping.
    /// </summary>
    private Task HistoryAsync(int delta) => _s.Page.EvaluateAsync($"() => history.go({delta})");

    /// <summary>
    /// V4 round 5: waits for the page's ADDRESS (what the tester sees) instead of Playwright's navigation bookkeeping. After history.go, Blazor
    /// intercepts the popstate and the address changes inside the document; Playwright's WaitForURL(Commit) intermittently never resolved although
    /// the address had changed 0.2 s later (READY-01 trace, 2026-11-29): a harness wait, not a product fault.
    /// </summary>
    private async Task AddressAsync(Func<string, bool> match, int timeoutMs = 60000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!match(_s.Page.Url))
        {
            if (clock.ElapsedMilliseconds > timeoutMs) throw new TimeoutException($"The address stayed {_s.Page.Url} for {timeoutMs / 1000} s.");
            await Task.Delay(100);
        }
    }

    /// <summary>Back from Finn og forstå to Testoversikt (browser history).</summary>
    private async Task BackToOverviewAsync()
    {
        await HistoryAsync(-1);
        await AddressAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal));
        await _s.WaitForFiguresAsync();
    }

    // ================================================================================================ isolation

    [IsolatedBrowserFact]
    public void I00_isolation_is_proven_from_the_effective_runtime()
    {
        _name = "I00";
        var p = host.Proof;
        p.Database.Should().Be(p.RunDatabase).And.MatchRegex("^birknext_testrun_[0-9a-f]{12}$").And.NotBe(p.DeveloperDatabase);
        p.OtherContexts.Should().OnlyContain(d => d == p.RunDatabase);
        p.AppData.Should().StartWith(Path.GetFullPath(Path.GetTempPath()));
        if (p.DeveloperAppData is not null) p.AppData.Should().NotStartWith(p.DeveloperAppData);
        p.LaunchCodePath.Should().StartWith(Path.GetFullPath(Path.GetTempPath()));
        new[] { p.ApiPort, p.WebPort }.Should().NotIntersectWith([5000, 5001, 5173]);
        p.Environment.Should().Be("Test");
        Clean();
    }

    // ================================================================================================ scope journeys

    [IsolatedBrowserFact]
    public async Task B01_project_only()
    {
        _name = "B01";
        var all = new F.Scope();
        await ExpectFiguresAsync(A, all);
        var rows = await _s.RowsAsync();
        rows.Keys.Should().BeEquivalentTo(A.Specs.Select(s => A.OverviewModule(s.Module)).Distinct(), "one row per module, nothing else");
        foreach (var g in A.Specs.GroupBy(s => s.Module))
        {
            rows[A.OverviewModule(g.Key)].Scenarios.Should().Be(g.Sum(s => s.AcceptanceScenarios.Count()), g.Key);
            rows[A.OverviewModule(g.Key)].Requirements.Should().Be(g.Sum(s => s.RequirementsWithoutScenario.Count), g.Key);
        }
        await ExpectP1DestinationAsync(A, all);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B02_project_and_module()
    {
        _name = "B02";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        var scope = new F.Scope("Booking");
        await ExpectFiguresAsync(A, scope);
        var rows = await _s.RowsAsync();
        rows.Values.Select(r => TestOverviewBrowserSession.Normalize(r.Key)).Should().BeEquivalentTo(F.SpecsIn(A, scope).Select(s => s.Path), "one row per specification of the module");
        foreach (var spec in F.SpecsIn(A, scope))
            rows.Values.Single(r => TestOverviewBrowserSession.Normalize(r.Key) == spec.Path).Scenarios.Should().Be(spec.AcceptanceScenarios.Count());
        await ExpectP1DestinationAsync(A, scope);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B03_project_module_and_specification()
    {
        _name = "B03";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        var scope = new F.Scope("Booking", "001-reservations");
        await ExpectFiguresAsync(A, scope);
        var rows = await _s.RowsAsync();
        // Story rows: «US1 Reserve a room», «US2 …», and the requirement-only proposals under «Uten brukerhistorie».
        foreach (var story in Booking1.Stories)
            rows.Where(r => r.Key.StartsWith(story.Id + " ", StringComparison.Ordinal)).Should().ContainSingle().Which.Value.Scenarios.Should().Be(story.Scenarios.Count);
        if (Booking1.RequirementsWithoutScenario.Count > 0) rows.Should().ContainKey("Uten brukerhistorie").WhoseValue.Scenarios.Should().Be(Booking1.RequirementsWithoutScenario.Count);
        // Reload: the scope is the saved shared choice, not page memory (the figures follow it — before the fix they fell back to the project).
        await _s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await _s.WaitForFiguresAsync();
        await ExpectFiguresAsync(A, scope);
        await ExpectP1DestinationAsync(A, scope);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B04_full_hierarchy_with_document()
    {
        _name = "B04";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        var documents = await _s.OptionsAsync("ssp-specification");
        if (documents.Count > 0)
        {
            documents.Where(d => d.Value.Length > 0).Should().ContainSingle(d => d.Text.Contains("spec.md", StringComparison.OrdinalIgnoreCase),
                "the pack's one specification document is offered (plan.md is not a specification)");
            await _s.SelectDocumentAsync("spec.md");
        }
        await ExpectFiguresAsync(A, new F.Scope("Booking", "001-reservations", Booking1.Path));
        (await _s.Page.GetByTestId("ssp-current").InnerTextAsync()).Should().Contain("001-reservations");
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B05_B06_specification_or_document_without_module_is_not_offered()
    {
        _name = "B05-B06";
        // With «Alle moduler» the picker offers neither a specification nor a document: Project + Specification and Project + Document are
        // prevented (the scope always names its module first), not silently widened.
        (await _s.SelectedTextAsync("ssp-module")).Should().StartWith("Alle moduler");
        (await _s.Page.GetByTestId("ssp-feature").CountAsync()).Should().Be(0);
        (await _s.Page.GetByTestId("ssp-specification").CountAsync()).Should().Be(0);
        await ExpectFiguresAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B07_project_level_source()
    {
        _name = "B07";
        // Wrapped archive: the project's own specs/ is the module named after the folder («Aurora»), with its own figures.
        await _s.SelectModuleAsync(A.ModuleKey(""));
        await ExpectFiguresAsync(A, new F.Scope(""));
        // Unwrapped archive: «Prosjektnivå», outside the modules in the table.
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);
        var rows = await _s.RowsAsync();
        rows.Should().ContainKey("Prosjektnivå").WhoseValue.Scenarios.Should().Be(Spec(B, "", "001-overview").AcceptanceScenarios.Count());
        (await _s.Page.Locator("[data-testid=mto-row][data-outside=true]").CountAsync()).Should().BeGreaterThan(0);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B08_unassigned_source()
    {
        _name = "B08";
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);
        var unassigned = B.Specs.Single(s => s.Module == F.UnassignedModule);
        var rows = await _s.RowsAsync();
        rows.Should().ContainKey("Uten modultilknytning").WhoseValue.Scenarios.Should().Be(unassigned.AcceptanceScenarios.Count());
        rows["Uten modultilknytning"].Requirements.Should().Be(unassigned.RequirementsWithoutScenario.Count);
        await ExpectFiguresAsync(B, new F.Scope());
        await ExpectP1DestinationAsync(B, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B09_clear_module_restores_the_project()
    {
        _name = "B09";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        await _s.SelectModuleAsync(null);
        (await _s.Page.GetByTestId("ssp-feature").CountAsync()).Should().Be(0, "clearing the module clears its specification");
        await ExpectFiguresAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B10_clear_specification_keeps_the_module()
    {
        _name = "B10";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        await _s.SelectPackAsync(null);
        (await _s.Page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(A.ModuleKey("Booking"));
        await ExpectFiguresAsync(A, new F.Scope("Booking"));
        // Specific → All → Specific: the second choice is honoured as the first was.
        await _s.SelectPackAsync("002-cancellations");
        await ExpectFiguresAsync(A, new F.Scope("Booking", "002-cancellations"));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B11_clear_document_keeps_module_and_specification()
    {
        _name = "B11";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        if (await _s.Page.GetByTestId("ssp-specification").CountAsync() > 0)
        {
            await _s.SelectDocumentAsync("spec.md");
            await _s.SelectDocumentAsync(null);
        }
        (await _s.Page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(A.ModuleKey("Booking"));
        (await _s.Page.GetByTestId("ssp-feature").InputValueAsync()).Should().Be("001-reservations");
        await ExpectFiguresAsync(A, new F.Scope("Booking", "001-reservations"));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B12_application_switching_replaces_every_figure()
    {
        _name = "B12";
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);
        await ExpectFiguresAsync(B, new F.Scope());
        var text = await _s.Page.Locator("main").First.InnerTextAsync();
        text.Should().NotContain("Aurora/", "no figure or row of the other application remains");
        var drill = await _s.OpenBarAsync("chart.priority", "P1");
        (await _s.DrillIdentitiesAsync(drill)).Should().BeEquivalentTo(F.Scenarios(B, new F.Scope(), s => s.Priority == "P1"));
        await _s.UseAsync(A);
        await _s.OpenOverviewAsync();
        await ExpectFiguresAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B13_rapid_scope_changes_settle_on_the_last_choice()
    {
        _name = "B13";
        foreach (var module in new[] { "Booking", "Billing", "Catalog" }) await _s.SelectModuleAsync(A.ModuleKey(module), wait: false);
        await _s.WaitForFiguresAsync();
        (await _s.Page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(A.ModuleKey("Catalog"));
        await ExpectFiguresAsync(A, new F.Scope("Catalog"));
        Clean();
    }

    // ================================================================================================ navigation journeys

    [IsolatedBrowserFact]
    public async Task B14_P1_follow_up_opens_Finn_og_forsta_with_the_project_population()
    {
        _name = "B14";
        F.P1WithoutCases(A, new F.Scope()).Select(k => k.SpecPath).Distinct().Count().Should().BeGreaterThan(20, "the population spans many documents");
        await ExpectP1DestinationAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B15_exact_scenario_opens_that_scenario()
    {
        _name = "B15";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        var drill = await _s.OpenBarAsync("chart.priority", "P1");
        var group = drill.GetByTestId("mto-drill-group").First;
        if (await group.GetByTestId("mto-follow-toggle").GetAttributeAsync("aria-expanded") != "true") await group.GetByTestId("mto-follow-toggle").ClickAsync();
        var row = group.Locator("[data-testid=mto-drill-row]", new() { HasTextString = "AUR-BKG1-US1-S2" });
        await row.GetByTestId("mto-drill-scenario").ClickAsync();
        await AddressAsync(u => !u.EndsWith("/manual-testing", StringComparison.Ordinal));
        var result = await _s.ReadDiscoverAsync();
        result.Tokens.Should().Equal(["AUR-BKG1-US1-S2"], "one scenario was opened, exactly that one");
        result.Wanted.Should().Be(1);
        result.Found.Should().Be(1);
        await Assertions.Expect(_s.Page.GetByTestId("ssp-current")).ToContainTextAsync("001-reservations", new() { Timeout = 60000 });
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B16_test_plan_figure_and_cards_open_their_plans()
    {
        _name = "B16";
        var plans = F.CasesOf(A).Select(c => c.Plan).Distinct().ToList();
        // The «Testplaner» figure is optional (System Settings); when shown it counts the plans with cases in the scope.
        if (await _s.KpiAsync("metric.testPlans") is { } shown) shown.Should().Be(plans.Count);
        foreach (var plan in plans)
        {
            var id = _seeded.Cases.First(e => e.Key.Plan == plan).Value.PlanId;
            var card = _s.Page.Locator("[data-testid=mto-plan-card]", new() { HasTextString = plan });
            (await card.Locator("a.mto-plan-name").GetAttributeAsync("href")).Should().EndWith($"draft={id}", "a plan card opens exactly its own plan");
        }
        await _s.Page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        foreach (var plan in plans) await Assertions.Expect(_s.Page.Locator("main")).ToContainTextAsync(plan, new() { Timeout = 60000 });
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B17_KPI_tile_and_scenario_KPI_navigation()
    {
        _name = "B17";
        var tile = _s.Page.GetByTestId("mto-tile").First;
        if (await tile.CountAsync() > 0)
        {
            var count = (await tile.GetByTestId("mto-tile-count").InnerTextAsync()).Trim();
            var id = await tile.GetAttributeAsync("data-tile");
            if (count is "0" or "—")
            {
                // An empty tile has nothing to open: its button is disabled (never a broader list).
                await Assertions.Expect(tile.GetByTestId("mto-tile-open")).ToBeDisabledAsync();
            }
            else
            {
                await tile.GetByTestId("mto-tile-open").ClickAsync();
                var result = await _s.ReadDiscoverAsync();
                result.Wanted.Should().Be(int.Parse(count), $"tile {id} hands over exactly what it counts");
                result.Found.Should().Be(result.Wanted);
                await BackToOverviewAsync();
            }
        }
        // The «Testgrunnlag» card title (formerly the whole «Scenarioforslag» card) opens Finn og forstå in the same scope.
        await _s.SelectModuleAsync(A.ModuleKey("Billing"));
        await ClickAwayAsync(_s.Page.Locator("[data-testid=mto-kpi][data-widget='metric.scenarios'] [data-testid=mto-basis-link]"), _s.Page.Url);
        await Assertions.Expect(_s.Page.GetByTestId("ssp-module")).ToHaveValueAsync(A.ModuleKey("Billing"), new() { Timeout = 60000 });
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B18_table_links_and_sorting()
    {
        _name = "B18";
        // Sorting by scenarios (descending, then ascending) orders the rows by the oracle's counts; the population is unchanged.
        var before = (await _s.RowsAsync()).Keys.ToHashSet();
        var sort = _s.Page.Locator("th [data-testid=mto-sort][data-col=scenarios]");
        await sort.ClickAsync();
        var order1 = await _s.Page.GetByTestId("mto-row-scenarios").AllInnerTextsAsync();
        await sort.ClickAsync();
        var order2 = await _s.Page.GetByTestId("mto-row-scenarios").AllInnerTextsAsync();
        var n1 = order1.Select(int.Parse).ToList();
        var n2 = order2.Select(int.Parse).ToList();
        (n1.SequenceEqual(n1.OrderBy(x => x)) || n1.SequenceEqual(n1.OrderByDescending(x => x))).Should().BeTrue($"sorted: {string.Join(",", n1)}");
        n2.Should().BeEquivalentTo(n1, "same population");
        (await _s.RowsAsync()).Keys.Should().BeEquivalentTo(before);
        // A module row opens Finn og forstå on that module.
        await _s.Page.Locator("[data-testid=mto-row-open]", new() { HasTextString = A.OverviewModule("Billing") }).ClickAsync();
        await AddressAsync(u => !u.EndsWith("/manual-testing", StringComparison.Ordinal));
        await Assertions.Expect(_s.Page.GetByTestId("ssp-module")).ToHaveValueAsync(A.ModuleKey("Billing"), new() { Timeout = 60000 });
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B19_chart_bars_open_exactly_their_records()
    {
        _name = "B19";
        var covered = F.Covered(A);
        foreach (var (chart, key) in new[] { ("chart.priority", "P2"), ("chart.priority", "P3"), ("chart.coverageGaps", "P3"), ("chart.coverageGaps", "P1") })
        {
            var drill = await _s.OpenBarAsync(chart, key);
            var expected = F.Scenarios(A, new F.Scope(), s => s.Priority == key).Where(k => chart == "chart.priority" || !covered.Contains(k)).ToHashSet();
            (await TestOverviewBrowserSession.DrillCountAsync(drill)).Should().Be(expected.Count, $"{chart}/{key}");
            (await _s.DrillIdentitiesAsync(drill)).Should().BeEquivalentTo(expected, $"{chart}/{key}");
            await drill.GetByTestId("mto-drill-close").ClickAsync();
        }
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B20_pagination_and_show_more()
    {
        _name = "B20";
        var drill = await _s.OpenBarAsync("chart.priority", "P1");
        var groups = F.Scenarios(A, new F.Scope(), s => s.Priority == "P1").Select(k => k.SpecPath).Distinct().Count();
        (await drill.GetByTestId("mto-follow-page-status").InnerTextAsync()).Should().Be($"Side 1 av {(groups + 19) / 20}");
        (await drill.GetByTestId("mto-drill-group").CountAsync()).Should().Be(20);
        await drill.GetByTestId("mto-follow-next").ClickAsync();
        (await drill.GetByTestId("mto-drill-group").CountAsync()).Should().Be(groups - 20);
        await drill.GetByTestId("mto-follow-prev").ClickAsync();
        var catalog = drill.Locator($"[data-testid=mto-drill-group][data-spec$='000-catalog-search/spec.md']");
        await catalog.GetByTestId("mto-follow-toggle").ClickAsync();
        (await catalog.GetByTestId("mto-drill-row").CountAsync()).Should().Be(10, "a group shows 10 rows first");
        await catalog.Locator("[data-testid=mto-follow-more] button, button[data-testid=mto-follow-more]").First.ClickAsync();
        (await catalog.GetByTestId("mto-drill-row").CountAsync()).Should().Be(12);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B21_empty_results()
    {
        _name = "B21";
        // A module without P2/P3: those bars are absent (no zero bar opens an empty list); the P1 list filtered to nothing says so.
        await _s.SelectModuleAsync(A.ModuleKey("Catalog"));
        F.Priority(A, new F.Scope("Catalog"), "P2").Should().Be(0);
        (await _s.BarValueAsync("chart.priority", "P2") ?? 0).Should().Be(0);
        var drill = await _s.OpenBarAsync("chart.priority", "P1");
        await drill.GetByTestId("mto-follow-search").FillAsync("ZZZ-NO-SUCH-SCENARIO");
        await Assertions.Expect(drill.GetByTestId("mto-follow-none")).ToBeVisibleAsync();
        (await drill.GetByTestId("mto-drill-row").CountAsync()).Should().Be(0);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B22_stale_reference_from_another_application_is_not_applied()
    {
        _name = "B22";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        // Borealis shows its own figures for what its picker says — never Aurora's Booking/001.
        var module = await _s.Page.GetByTestId("ssp-module").CountAsync() > 0 ? await _s.Page.GetByTestId("ssp-module").InputValueAsync() : "(all-modules)";
        module.Should().NotStartWith("Aurora");
        await ExpectFiguresAsync(B, module == "(all-modules)" ? new F.Scope() : new F.Scope(module == "(project-level)" ? "" : module));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B23_back_and_forward_keep_the_scope()
    {
        _name = "B23";
        await _s.SelectModuleAsync(A.ModuleKey("Billing"));
        var overview = _s.Page.Url;
        await ClickAwayAsync(_s.Page.Locator("[data-testid=mto-kpi][data-widget='metric.scenarios'] [data-testid=mto-basis-link]"), overview);
        var destination = _s.Page.Url;
        await HistoryAsync(-1);
        await AddressAsync(u => u == overview);
        await _s.WaitForFiguresAsync();
        (await _s.Page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(A.ModuleKey("Billing"));
        await ExpectFiguresAsync(A, new F.Scope("Billing"));
        await HistoryAsync(1);
        await AddressAsync(u => u == destination);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B24_duplicate_display_ids_stay_separate()
    {
        _name = "B24";
        // US1/FR-001 exist in every document and AUR-SHARED-S1 has the same title in Booking/001 and Billing/001: two scenarios, two identities.
        var drill = await _s.OpenBarAsync("chart.priority", "P1");
        var keys = await _s.DrillIdentitiesAsync(drill);
        keys.Where(k => k.Token == "AUR-SHARED-S1").Select(k => k.SpecPath).Should().BeEquivalentTo(
            [Booking1.Path, Spec(A, "Billing", "001-invoices").Path]);
        var identities = await drill.GetByTestId("mto-drill-row").EvaluateAllAsync<string[]>("rows => rows.map(r => r.dataset.identity)");
        identities.Should().OnlyHaveUniqueItems("every listed scenario has its own source identity");
        await drill.GetByTestId("mto-drill-close").ClickAsync();
        // The same title in two documents with two different case states: only the Booking case (awaiting) is in «venter på godkjenning».
        var booking = _seeded.Cases.Single(e => e.Key.Scenario == new F.Key(Booking1.Path, "AUR-SHARED-S1")).Value;
        var billing = _seeded.Cases.Single(e => e.Key.Scenario == new F.Key(Spec(A, "Billing", "001-invoices").Path, "AUR-SHARED-S1")).Value;
        await _s.Page.Locator("li[data-key='p1-approval'] [data-testid=mto-attention-open]").ClickAsync();
        var plan = await _s.ReadPlanSelectionAsync();
        plan.Cases.Should().Contain(booking).And.NotContain(billing);
        Clean();
    }

    // ================================================================================================ P1 follow-up + readiness navigation contract

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_01_project_only()
    {
        _name = "P1-SCOPE-01";
        await ExpectP1DestinationAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_02_module()
    {
        _name = "P1-SCOPE-02";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await ExpectP1DestinationAsync(A, new F.Scope("Booking"));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_03_specification()
    {
        _name = "P1-SCOPE-03";
        await _s.SelectModuleAsync(A.ModuleKey("Billing"));
        await _s.SelectPackAsync("001-invoices");
        await ExpectP1DestinationAsync(A, new F.Scope("Billing", "001-invoices"));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_04_document()
    {
        _name = "P1-SCOPE-04";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        if (await _s.Page.GetByTestId("ssp-specification").CountAsync() > 0) await _s.SelectDocumentAsync("spec.md");
        await ExpectP1DestinationAsync(A, new F.Scope("Booking", "001-reservations", Booking1.Path));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_05_06_07_clearing_restores_the_wider_population()
    {
        _name = "P1-SCOPE-05-07";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        if (await _s.Page.GetByTestId("ssp-specification").CountAsync() > 0)
        {
            await _s.SelectDocumentAsync("spec.md");
            await _s.SelectDocumentAsync(null); // 07: clear document → the specification's population
        }
        await ExpectFiguresAsync(A, new F.Scope("Booking", "001-reservations"));
        await ExpectP1DestinationAsync(A, new F.Scope("Booking", "001-reservations"));
        await _s.OpenOverviewAsync(); // direct (history hops are covered by P1-SCOPE-12, B23, CASE-02)
        await _s.SelectPackAsync(null); // 06: clear specification → the module's
        await ExpectP1DestinationAsync(A, new F.Scope("Booking"));
        await _s.OpenOverviewAsync(); // direct (history hops are covered by P1-SCOPE-12, B23, CASE-02)
        await _s.SelectModuleAsync(null); // 05: clear module → the project's
        await ExpectP1DestinationAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_08_switching_applications()
    {
        _name = "P1-SCOPE-08";
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);
        await ExpectP1DestinationAsync(B, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_10_duplicate_display_ids_in_different_documents()
    {
        _name = "P1-SCOPE-10";
        // «US1 · AC 1» exists in 23 Catalog documents (and FR-001 in every document): the hand-over holds each document's own scenario.
        var expected = F.P1WithoutCases(A, new F.Scope("Catalog"));
        expected.Select(k => k.SpecPath).Distinct().Count().Should().BeGreaterThan(20);
        await _s.SelectModuleAsync(A.ModuleKey("Catalog"));
        await ExpectP1DestinationAsync(A, new F.Scope("Catalog"));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_12_back_forward_and_reload_keep_scope_and_filter()
    {
        _name = "P1-SCOPE-12";
        await _s.SelectModuleAsync(A.ModuleKey("Billing"));
        var expected = F.P1WithoutCases(A, new F.Scope("Billing"));
        var first = await _s.FollowUpToDiscoverAsync("p1-uncovered");
        first.Tokens.Should().BeEquivalentTo(expected.Select(k => k.Token));
        // Reload Finn og forstå: the hand-over stays applied (never a broader list).
        await _s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var reloaded = await _s.ReadDiscoverAsync();
        reloaded.Tokens.Should().BeEquivalentTo(expected.Select(k => k.Token));
        // Back: Testoversikt in the same scope with the same figures; forward: the same filtered destination.
        await BackToOverviewAsync();
        (await _s.Page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(A.ModuleKey("Billing"));
        await ExpectFiguresAsync(A, new F.Scope("Billing"));
        await HistoryAsync(1);
        var forward = await _s.ReadDiscoverAsync();
        forward.Tokens.Should().BeEquivalentTo(expected.Select(k => k.Token));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_13_zero_matching_scenarios()
    {
        _name = "P1-SCOPE-13";
        // Borealis' «Prosjektnivå» has only a P2 scenario: no P1 line, nothing to open.
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        await _s.SelectModuleAsync("");
        F.P1WithoutCases(B, new F.Scope("")).Should().BeEmpty();
        await ExpectFiguresAsync(B, new F.Scope(""));
        await ExpectP1DestinationAsync(B, new F.Scope(""));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_14_scope_changed_while_a_request_is_pending()
    {
        _name = "P1-SCOPE-14";
        foreach (var module in new[] { "Catalog", "Booking", "Billing" }) await _s.SelectModuleAsync(A.ModuleKey(module), wait: false);
        await _s.WaitForFiguresAsync();
        (await _s.Page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(A.ModuleKey("Billing"));
        await ExpectP1DestinationAsync(A, new F.Scope("Billing"));
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task P1_SCOPE_15_no_inline_P1_or_readiness_list_remains()
    {
        _name = "P1-SCOPE-15";
        // The follow-up line and «Start vurdering» are navigation, not inline lists of scenarios.
        (await _s.Page.Locator("li[data-key='p1-uncovered'] [data-testid=mto-attention-open]").InnerTextAsync()).Should().Contain("Finn og forstå", "2026-12-15: the kit attention action names its destination");
        foreach (var button in await _s.Page.GetByTestId("mto-readiness-open").AllAsync())
            (await button.GetAttributeAsync("data-destination")).Should().Be("discover");
        (await _s.Page.Locator("[data-testid=mto-drill][data-chart='panel.p1Attention'], [data-testid=mto-drill][data-chart='chart.scenarioReadiness']").CountAsync())
            .Should().Be(0, "no inline scenario list is rendered on Testoversikt");
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task READY_01_start_assessment_opens_exactly_the_review_needed_scenarios()
    {
        _name = "READY-01";
        foreach (var scope in new (string? Module, string? Pack)[] { (null, null), ("Booking", null), ("Booking", "002-cancellations") })
        {
            if (scope.Module is null) await _s.SelectModuleAsync(null);
            else
            {
                await _s.SelectModuleAsync(A.ModuleKey(scope.Module));
                if (scope.Pack is not null) await _s.SelectPackAsync(scope.Pack);
            }
            // No assessment has been made in the fixture: every acceptance scenario of the scope «Må vurderes»; requirement-only proposals are not
            // scenarios to assess.
            var expected = F.Scenarios(A, new F.Scope(scope.Module, scope.Pack));
            var item = _s.Page.Locator("[data-testid=mto-readiness]").Filter(new() { Has = _s.Page.Locator("[data-testid=mto-readiness-open]") }).First;
            (await item.GetByTestId("mto-readiness-count").InnerTextAsync()).Trim().Should().Be(expected.Count.ToString(), $"{scope}");
            await item.GetByTestId("mto-readiness-open").ClickAsync();
            var result = await _s.ReadDiscoverAsync();
            result.Wanted.Should().Be(expected.Count);
            result.Found.Should().Be(expected.Count);
            result.Tokens.Should().BeEquivalentTo(expected.Select(k => k.Token), $"{scope}");
            await BackToOverviewAsync();
        }
        Clean();
    }

    // ================================================================================================ test-case follow-ups → Planlegg og klargjør

    /// <summary>Clicks a case follow-up (a «Viktig å følge opp» line or a blocker/source row) and compares the destination's (plan, case) set with
    /// the oracle's: exact identities, every plan visited.</summary>
    private async Task ExpectCaseDestinationAsync(ILocator control, Func<F.CaseFixture, bool> oracle, F.Scope scope)
    {
        var expected = F.CasesIn(A, scope).Where(oracle).Select(c => _seeded.Cases[c]).ToHashSet();
        if (expected.Count == 0) { (await control.CountAsync()).Should().Be(0, "no such case in the scope, no line"); return; }
        // A bar row says its destination in data-destination; a kit «Trenger oppmerksomhet» action (2026-12-15) says it in its text.
        var destination = await control.GetAttributeAsync("data-destination")
            ?? ((await control.InnerTextAsync()).Contains("Planlegg og klargjør", StringComparison.Ordinal) ? "plan" : "discover");
        destination.Should().Be("plan");
        await control.ClickAsync();
        var result = await _s.ReadPlanSelectionAsync();
        result.Total.Should().Be(expected.Count, "the hand-over carries exactly the counted cases");
        result.Missing.Should().BeFalse();
        result.Cases.Should().BeEquivalentTo(expected, "Planlegg og klargjør shows exactly the represented cases");
    }

    private ILocator Line(string key) => _s.Page.Locator($"li[data-key='{key}'] [data-testid=mto-attention-open]");
    private ILocator Row(string chart, string key) => _s.Page.Locator($"[data-widget='{chart}'] [data-testid=mto-bar][data-key='{key}'] [data-testid=mto-bar-open]");
    private static bool P1(F.CaseFixture c) => F.PriorityOf(A, c.Scenario) == "P1";

    [IsolatedBrowserFact]
    public async Task CASE_01_P1_awaiting_approval_project()
    {
        _name = "CASE-01";
        await ExpectCaseDestinationAsync(Line("p1-approval"), c => P1(c) && !F.IsApproved(c.State), new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task CASE_02_P1_not_ready_project_and_reload_back()
    {
        _name = "CASE-02";
        await ExpectCaseDestinationAsync(Line("p1-ready"), c => P1(c) && !F.IsReady(c.State), new F.Scope());
        var expected = F.CasesOf(A).Where(c => P1(c) && !F.IsReady(c.State)).Select(c => _seeded.Cases[c]).ToHashSet();
        await _s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        (await _s.ReadPlanSelectionAsync()).Cases.Should().BeEquivalentTo(expected, "a reload keeps the hand-over");
        await HistoryAsync(-1);
        await AddressAsync(u => u.EndsWith("/manual-testing", StringComparison.Ordinal));
        await _s.WaitForFiguresAsync();
        await ExpectFiguresAsync(A, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task CASE_03_blockers_hindrance_and_clarification()
    {
        _name = "CASE-03";
        await ExpectCaseDestinationAsync(Row("chart.blockers", "hindrance"), c => c.State == F.CaseState.Blocked, new F.Scope());
        await _s.OpenOverviewAsync();
        await ExpectCaseDestinationAsync(Row("chart.blockers", "clarify"), c => c.State == F.CaseState.NeedsClarification, new F.Scope());
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task CASE_04_module_scope_narrows_case_follow_ups()
    {
        _name = "CASE-04";
        await _s.SelectModuleAsync(A.ModuleKey("Billing"));
        var scope = new F.Scope("Billing");
        await ExpectFiguresAsync(A, scope);
        await ExpectCaseDestinationAsync(Line("p1-approval"), c => P1(c) && !F.IsApproved(c.State), scope);
        await ExpectCaseDestinationAsync(Line("p1-ready"), c => P1(c) && !F.IsReady(c.State), scope);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task CASE_05_specification_and_document_scope()
    {
        _name = "CASE-05";
        await _s.SelectModuleAsync(A.ModuleKey("Booking"));
        await _s.SelectPackAsync("001-reservations");
        if (await _s.Page.GetByTestId("ssp-specification").CountAsync() > 0) await _s.SelectDocumentAsync("spec.md");
        var scope = new F.Scope("Booking", "001-reservations", Booking1.Path);
        await ExpectFiguresAsync(A, scope);
        await ExpectCaseDestinationAsync(Line("p1-approval"), c => P1(c) && !F.IsApproved(c.State), scope);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task CASE_06_cases_of_another_application_never_appear()
    {
        _name = "CASE-06";
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);
        (await _s.KpiAsync("metric.testCases")).Should().Be(0, "Borealis has no cases; Aurora's never count here");
        (await Line("p1-approval").CountAsync()).Should().Be(0);
        Clean();
    }

    // ================================================================================================ stale source version and invalid reference

    [IsolatedBrowserFact]
    public async Task STALE_01_a_newer_import_is_announced_and_a_stale_selection_never_widens()
    {
        _name = "STALE-01";
        var v1 = F.CirrusV1;
        await _s.ImportAsync(v1);
        await _s.OpenOverviewAsync();
        // One module: the picker shows no module choice (the module is implied) — choose it only when offered.
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(v1.ModuleKey("Core"));
        var seeded = await TestOverviewCaseSeeding.SeedAsync(host, _s.Page, v1);
        var changed = seeded.Cases[F.CirrusCases.Single(c => c.Scenario.Token == "CIR-A-US1-S1")];
        var removed = seeded.Cases[F.CirrusCases.Single(c => c.Scenario.Token == "CIR-A-US1-S2")];

        // A saved selection of a document that the next version no longer has.
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(v1.ModuleKey("Core"));
        await _s.SelectPackAsync("002-b");
        (await _s.KpiAsync("metric.scenarios")).Should().Be(F.ScenarioProposals(v1, new F.Scope("Core", "002-b")));

        await _s.ImportAsync(F.CirrusV2, asNewVersion: true);
        await _s.OpenOverviewAsync();
        // SRC-001: the workspace stays on the import it shows and SAYS a newer one exists; its figures stay the shown import's (002-b), never mixed.
        await Assertions.Expect(_s.Page.GetByTestId("mto-source-stale")).ToBeVisibleAsync(new() { Timeout = 60000 });
        (await _s.KpiAsync("metric.scenarios")).Should().Be(F.ScenarioProposals(v1, new F.Scope("Core", "002-b")), "the shown (older) import's figures for the chosen specification");

        // Switch to the newer import (Project Import → the other Cirrus package → «Show this package»).
        await _s.Page.GotoAsync($"{host.WebUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var newer = _s.Page.Locator("[data-testid=pi-previous-use][aria-label=\"Show Cirrus's documents\"]").First;
        await newer.WaitForAsync(new() { Timeout = 120000 });
        // V4 round 8 (regression investigation): the choice is SAVED before the next full page load — a page load before the workspace save
        // restored the previous import (no auto-save request was sent; the trace showed the older import still asked for). DEF-V12-01 rule.
        await _s.ClickAndWaitForSaveAsync(newer);
        await _s.OpenOverviewAsync();
        await Assertions.Expect(_s.Page.GetByTestId("mto-source-stale")).ToHaveCountAsync(0, new() { Timeout = 60000 });

        // The stale reference: either the page says the specification is not in the source basis, or it shows exactly what the picker now says —
        // never figures of a broader or different scope while 002-b is still shown as chosen.
        var stillChosen = await _s.Page.GetByTestId("ssp-feature").CountAsync() > 0 && await _s.Page.GetByTestId("ssp-feature").InputValueAsync() == "002-b";
        if (stillChosen) await Assertions.Expect(_s.Page.GetByTestId("mto-scope-invalid")).ToBeVisibleAsync();
        else
        {
            var module = await _s.Page.GetByTestId("ssp-module").CountAsync() > 0 ? await _s.Page.GetByTestId("ssp-module").InputValueAsync() : "(all-modules)";
            var pack = await _s.Page.GetByTestId("ssp-feature").CountAsync() > 0 ? await _s.Page.GetByTestId("ssp-feature").InputValueAsync() : "";
            var scope = module == "(all-modules)" ? new F.Scope() : new F.Scope("Core", pack.Length > 0 ? pack : null);
            (await _s.KpiAsync("metric.scenarios")).Should().Be(F.ScenarioProposals(F.CirrusV2, scope), $"the figures are the picker's scope ({module}/{pack}) in the new version");
        }

        _ = (changed, removed); // used by STALE-02 once DEF-V12-01 is resolved
        Clean();
    }

    /// <summary>
    /// DEF-V12-01 (found 2026-11-28 by STALE-01): after switching to a newer import, Testoversikt showed 0 test cases and no plan. Fixed for imports with
    /// source (the server records the application at import: «Ny versjon av eksisterende applikasjon»): the project now learns its application from its
    /// own import record, not only from a discovery. Dorado carries a minimal .NET project for that reason. A documents-only import (Cirrus) gets no
    /// server-side application at all — that remains open (see the V12 report). The whole V1 → V2 lifecycle runs on Dorado alone, independent of order.
    /// </summary>
    [IsolatedBrowserFact]
    public async Task STALE_02_DEF_V12_01_plans_and_cases_follow_the_application_to_its_new_version_with_exact_identities()
    {
        _name = "STALE-02";
        var v1 = F.DoradoV1;
        await _s.ImportAsync(v1);
        var seeded = await TestOverviewCaseSeeding.SeedAsync(host, _s.Page, v1);
        (Guid PlanId, string CaseId) Of(string token) => seeded.Cases[F.DoradoCases.Single(c => c.Scenario.Token == token)];
        var all = F.DoradoCases.Select(c => seeded.Cases[c]).ToHashSet();
        all.Select(c => c.PlanId).Distinct().Should().ContainSingle("one plan holds the three cases");

        await _s.OpenOverviewAsync();
        (await _s.KpiAsync("metric.testCases")).Should().Be(3, "V1 shows its plan's three cases");

        // V2 as a new version of Dorado, made current; then switch to it (Project Import → «Show Dorado's documents» of the newest import).
        await _s.ImportAsync(F.DoradoV2, asNewVersion: true);
        await _s.UseImportAsync("Dorado", newest: true);
        await Assertions.Expect(_s.Page.GetByTestId("mto-source-stale")).ToHaveCountAsync(0, new() { Timeout = 60000 });
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(null);

        // A/B/M — since DEF-DASH-01/02 (2026-11-30) Testoversikt computes the project's complete discovery over the CURRENT source version itself
        // (the same read-only discovery Finn og forstå runs; no plan, case or decision is written), so the plan is compared with V2 as soon as the
        // overview opens: there is no «Ikke sammenlignet ennå» step left to observe. Before, the figures depended on whether Finn og forstå had been
        // opened. What must hold instead, asserted exactly below: the comparison is with V2 (S1 is changed and S3 removed in V2 only — compared with
        // V1, or with nothing, neither would be flagged), no case is shown as in line with a version it was not compared with, and the cases follow.
        (await _s.KpiAsync("metric.testCases")).Should().Be(3, "DEF-V12-01-A/B: the plan and its cases follow the application to V2");
        async Task ExpectComparedWithV2Async(string when)
        {
            await _s.OpenOverviewAsync();
            await Assertions.Expect(Row("chart.sourceChanges", "changed")).ToBeVisibleAsync(new() { Timeout = 120000 });
            (await Row("chart.sourceChanges", "notCompared").CountAsync()).Should().Be(0, $"{when}: V2 is compared — no case is left «not compared»");
            (await _s.KpiAsync("metric.testCases")).Should().Be(3, $"{when}: DEF-V12-01-E: the removed scenario's case is still there");
            // C/D/E/O: changed and removed are flagged, each opening exactly its case (so the unchanged S2 is in neither).
            await ExpectSourceRowAsync("changed", Of("DOR-A-US1-S1"));
            await _s.OpenOverviewAsync();
            await ExpectSourceRowAsync("removed", Of("DOR-A-US1-S3"));
        }
        await ExpectComparedWithV2Async("Testoversikt opened on V2");

        // Opening Finn og forstå at project scope over V2 changes nothing (DEF-DASH-02: a figure never changes only because another page was opened).
        await _s.Page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await _s.Page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 120000 });
        await Assertions.Expect(_s.Page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
        await ExpectComparedWithV2Async("after Finn og forstå");
        // The P1 follow-up «må gjennomgås etter kildeendring» (p1-source, S01/S14): exactly the changed and the removed P1 case.
        await _s.OpenOverviewAsync();
        await Assertions.Expect(Line("p1-source")).ToBeVisibleAsync(new() { Timeout = 60000 });
        await Line("p1-source").ClickAsync();
        (await _s.ReadPlanSelectionAsync()).Cases.Should().BeEquivalentTo(new[] { Of("DOR-A-US1-S1"), Of("DOR-A-US1-S3") }, "p1-source opens exactly its cases");

        // J/K/L: the specification and document scopes count the cases of that specification only (the module is implied: one module).
        await _s.OpenOverviewAsync();
        if (await _s.Page.GetByTestId("ssp-module").CountAsync() > 0) await _s.SelectModuleAsync(v1.ModuleKey("Core"));
        await _s.SelectPackAsync("002-b");
        (await _s.KpiAsync("metric.testCases") ?? 0).Should().Be(0, "DEF-V12-01-K: 002-b has no case; 001-a's never leak into it");
        await _s.SelectPackAsync("001-a");
        (await _s.KpiAsync("metric.testCases")).Should().Be(3, "DEF-V12-01-K");
        if (await _s.Page.GetByTestId("ssp-specification").CountAsync() > 0)
        {
            // V4 round 5: DEF-V12-03 / DEF-V4-R4-05 fixed — the older import's copy of a changed document is no longer offered beside the current one
            // (same label): the list holds each logical document of the current version exactly once.
            await _s.SelectDocumentAsync("Dorado/Core/specs/001-a/spec.md");
            var documents = (await _s.OptionsAsync("ssp-specification")).Where(o => o.Value.Length > 0).ToList();
            documents.Select(o => o.Value).Should().Equal(["workspace:Dorado/Core/specs/001-a/spec.md"], "DEF-V12-03: the current document once, no copy of the older import");
            (await _s.KpiAsync("metric.testCases")).Should().Be(3, "DEF-V12-01-L: the document scope");
        }

        // Q: reload keeps the scope and the figures.
        await _s.Page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await _s.WaitForFiguresAsync();
        (await _s.Page.GetByTestId("ssp-feature").InputValueAsync()).Should().Contain("001-a", "DEF-V12-01-Q");
        (await _s.KpiAsync("metric.testCases")).Should().Be(3, "DEF-V12-01-Q");

        // P (the earlier import stays viewable, unchanged) is verified in the backend lifecycle test
        // (SourceDrivenPlanningTests.DEF_V12_01_…: the V1 overview still shows the plan, revision unchanged). In the browser, «Show this package» on
        // the older Dorado import kept showing V2 even after the workspace save was confirmed (reported as an open observation in the V12 report);
        // it is not asserted here rather than passed by a weaker check.
        Clean();
    }

    private async Task ExpectSourceRowAsync(string key, (Guid PlanId, string CaseId) expected)
    {
        var row = Row("chart.sourceChanges", key);
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 60000 });
        (await row.InnerTextAsync()).Should().Contain("1");
        await row.ClickAsync();
        var result = await _s.ReadPlanSelectionAsync();
        result.Cases.Should().BeEquivalentTo(new[] { expected }, $"«{key}» opens exactly its case");
    }
}
