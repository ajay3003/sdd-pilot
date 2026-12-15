using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using M = BirkNext.Web.Services.ManualTestingPresentation;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// The Manual Testing workspace: the home derives its two stages and the one next step from stored records only; the shared header links the
/// stages; Plan &amp; prepare ends with the export to Azure DevOps Test Plans, which executes manual tests (2026-11-19: Execute &amp; document was
/// retired). Nothing says a case was executed, and an old Execute &amp; document link lands on the saved case in Plan &amp; prepare.
/// </summary>
public sealed partial class ManualTestingWorkspaceTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private readonly Mock<ITestPlanSuggestionsApiService> _plans = new();

    private static TestPlanDraftSummary Summary(int cases = 2, int accepted = 1, int clarify = 0) =>
        new(PlanId, "project:library", "Library – test plan", null, 3, cases, accepted, clarify, 0, 0, 0, "anna", DateTimeOffset.UtcNow);

    private static ScenarioDiscoveryResult Discovery(int candidates) => new()
    {
        DiscoveryId = "d1", ProjectKey = "library", DiscoveredAt = DateTimeOffset.UtcNow,
        Candidates = [.. Enumerable.Range(1, candidates).Select(i => new DiscoveredScenario { CandidateId = $"c{i}", ProjectKey = "library", Title = $"Scenario {i}", ExpectedBehaviour = i == 1 ? null : "ok" })],
    };

    private void Setup(List<TestPlanDraftSummary>? plans = null, ScenarioDiscoveryResult? discovery = null, bool project = true)
    {
        if (project) Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _plans.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = plans ?? [] }, (string?)null));
        _plans.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((discovery, (string?)null));
        Services.AddSingleton(_plans.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<T> Open<T>(string url) where T : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<T>();
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    // ── Presentation (pure) ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Discover_filters_requirements_by_test_design_and_searches_id_and_text()
    {
        List<ProjectRequirementOption> reqs = [new("FR-001", "Store the report", "spec.md"), new("FR-002", "Reject a duplicate report", "spec.md"), new("FR-003", "Lock the period", "spec.md")];
        var designed = new Dictionary<string, PreparedRequirementTrace>(StringComparer.OrdinalIgnoreCase)
        {
            ["FR-001"] = new() { RequirementId = "FR-001", ApprovedCases = 1, PreparedCases = 1 },
            ["FR-002"] = new() { RequirementId = "FR-002", ApprovedCases = 0, PreparedCases = 2 },
        };
        M.FilterRequirements(reqs, designed, M.AllRequirements, null).Select(r => r.RequirementId).Should().Equal("FR-001", "FR-002", "FR-003");
        M.FilterRequirements(reqs, designed, M.WithoutDesign, null).Select(r => r.RequirementId).Should().Equal("FR-003");
        M.FilterRequirements(reqs, designed, M.PreparedOnly, null).Select(r => r.RequirementId).Should().Equal("FR-002");
        M.FilterRequirements(reqs, designed, M.WithApproved, null).Select(r => r.RequirementId).Should().Equal("FR-001");
        M.FilterRequirements(reqs, designed, M.AllRequirements, " report ").Select(r => r.RequirementId).Should().Equal("FR-001", "FR-002");
        M.FilterRequirements(reqs, designed, M.AllRequirements, "fr-003").Select(r => r.RequirementId).Should().Equal("FR-003");
    }

    [Fact]
    public void The_next_step_follows_the_stored_records_and_ends_with_the_export()
    {
        M.Facts F(List<TestPlanDraftSummary>? plans = null, ScenarioDiscoveryResult? d = null, string? project = "library") => new(project, "Library", plans ?? [], d, 3);

        M.Next(F(project: null)).Href.Should().Be("project-import");
        M.Next(F(project: null)).Label.Should().Be("Velg applikasjon", "projects exist: one has to be chosen");
        M.Next(new M.Facts(null, null, [], null, null, AnyProjectImported: false)).Label.Should().Be("Importer en applikasjon", "nothing to choose from: import first");
        M.Steps(new M.Facts(null, null, [], null, null, AnyProjectImported: false)).Should().OnlyContain(s => s.DisabledReason == "Import a project first.");
        M.Next(F()).Should().Match<M.NextAction>(n => n.Label == "Finn scenarioer" && n.Href == "manual-testing/discover");
        M.Next(F(d: Discovery(4))).Should().Match<M.NextAction>(n => n.Label == "Velg scenarioer" && n.Href == "manual-testing/discover",
            "scenarios are chosen where they are browsed (scenario-first)");
        M.Next(F([Summary(clarify: 1)], Discovery(4))).Should().Match<M.NextAction>(n => n.Label == "Avklar testtilfeller" && n.Href.Contains($"draft={PlanId}"));
        M.Next(F([Summary()], Discovery(4))).Should().Match<M.NextAction>(n => n.Label == "Overfør testplan" && n.Href == $"manual-testing/plans?transfer={PlanId}"
            && n.Why.Contains("Azure DevOps Test Plans, der manuelle tester kjøres"));
        M.Next(F([Summary(accepted: 0)], Discovery(4))).Label.Should().Be("Fortsett forberedelsen", "nothing approved: nothing to export yet");
    }

    [Fact]
    public void In_a_monorepo_without_a_chosen_specification_choosing_it_comes_before_discovery()
    {
        const string choose = "This project contains 39 specifications in 14 modules and none is chosen yet.";
        M.Facts F(List<TestPlanDraftSummary>? plans = null, ScenarioDiscoveryResult? d = null) => new("m2lb", "M2LB", plans ?? [], d, null, choose);

        M.Next(F()).Should().Match<M.NextAction>(n => n.Label == "Velg spesifikasjon" && n.Href == "manual-testing/discover" && n.Why == choose);
        M.Next(F(d: Discovery(4))).Label.Should().Be("Velg spesifikasjon", "discovery without a specification finds no business scenarios");
        M.Next(F([Summary()], Discovery(4))).Label.Should().Be("Overfør testplan", "prepared work is never held back by the choice");
        M.Steps(F())[0].Evidence.Should().Contain("Specification not chosen yet");
    }

    [Fact]
    public void Two_stages_are_never_all_blocked_and_their_counts_come_from_records()
    {
        M.Stages.Select(s => s.Id).Should().Equal("discover", "plan", "plans");
        var none = M.Steps(new(null, null, [], null, null));
        none.Should().OnlyContain(s => s.State == GuidedStepState.Waiting && s.DisabledReason != null, "without a project every stage says why");

        var fresh = M.Steps(new("library", "Library", [], null, null));
        fresh[0].State.Should().Be(GuidedStepState.Current, "a new project starts by discovering — the other stage stays reachable");
        fresh.Should().OnlyContain(s => s.Href != null);

        var busy = M.Steps(new("library", "Library", [Summary(cases: 5, accepted: 2, clarify: 1)], Discovery(6), 3));
        busy.Should().HaveCount(2);
        busy[0].StatusLabel.Should().Be("6 suggestions");
        busy[0].Evidence.Should().Contain("3 requirements").And.Contain("1 need clarification");
        busy[1].StatusLabel.Should().Be("5 cases · 2 approved");
        busy[1].Explanation.Should().Contain("export it to Azure DevOps Test Plans, where it is executed");
    }

    // ── Home ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Testplaner_lists_creates_and_transfers_test_plans_and_leaves_the_status_to_the_overview()
    {
        Setup([Summary()], Discovery(3));
        var cut = Open<ManualTesting>("manual-testing/plans");

        cut.Find("[data-testid=twh-stage][data-stage=plans]").GetAttribute("aria-current").Should().Be("page");
        cut.Find("[data-testid=twh-title]").TextContent.Should().Be("Testplaner");
        cut.Find("[data-testid=mt-new-plan]").Should().NotBeNull();
        cut.Find("[data-testid=mt-plan]").TextContent.Should().Contain("Library – test plan").And.Contain("2 testtilfeller").And.Contain("1 godkjent");
        cut.FindAll("[data-testid=mt-counts]").Should().BeEmpty("one place for the status: the overview");
        cut.FindAll("[data-testid=mt-steps]").Should().BeEmpty();
    }

    [Fact]
    public void An_older_overview_link_with_a_transfer_lands_on_Testplaner()
    {
        Setup([Summary()], Discovery(3));
        var navigation = Services.GetRequiredService<NavigationManager>();
        var cut = Open<ManualTesting>($"manual-testing?transfer={PlanId}");

        cut.WaitForAssertion(() => navigation.Uri.Should().Be(navigation.BaseUri + $"manual-testing/plans?transfer={PlanId}"));
    }

    [Theory]
    [InlineData("manual-testing/execute?draft=44444444-4444-4444-4444-444444444444&case=tsc-borrow", "manual-testing/plan?draft=44444444-4444-4444-4444-444444444444&case=tsc-borrow")]
    [InlineData("manual-testing/execute?run=55555555-5555-5555-5555-555555555555", "manual-testing")]
    [InlineData("manual-testing/execute", "manual-testing")]
    public void An_old_Execute_and_document_link_lands_on_the_saved_case_or_on_Manual_Testing(string from, string to)
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(from);

        var cut = Render<ManualTestingExecuteRedirect>();

        cut.WaitForAssertion(() => navigation.Uri.Should().Be(navigation.BaseUri + to));
    }

    // ── Testoversikt (2026-11-25) ─────────────────────────────────────────────────────────────────────────────────

    private const string Skole = "SkoleService/specs/001-skoleservice/spec.md", Front = "Frontend/specs/002-child-search-profile/spec.md";

    private static ManualTestingOverview Overview() => new()
    {
        ProjectKey = "library", ScenariosAvailable = true,
        Specifications =
        [
            new(Skole, "SkoleService", "001-skoleservice", [new("tss-1", "k1", "US1", "Report", 1, "P1", "A"), new("tss-2", "k1", "US1", "Report", 2, "P1", "B"), new("tss-3", "k2", "US2", "Lock", 1, "P2", "C")]),
            new(Front, "Frontend", "002-child-search-profile", [new("tss-f1", "f1", "US1", "Search", 1, null, "F")]),
        ],
        Cases =
        [
            // Five cases for one scenario = one covered scenario; one approved and ready, one with a hindrance.
            .. Enumerable.Range(1, 5).Select(i => new OverviewCase { PlanId = PlanId, CaseId = $"s1-{i}", Title = "A", SpecificationPath = Skole, Module = "SkoleService",
                ScenarioIdentity = "tss-1", StoryKey = "k1", Priority = "P1", Review = i == 1 ? TestCaseReviewState.Accepted : TestCaseReviewState.Generated, Ready = i == 1, Hindrance = i == 2 }),
            new OverviewCase { PlanId = PlanId, CaseId = "f1", Title = "F", SpecificationPath = Front, Module = "Frontend", ScenarioIdentity = "tss-f1", StoryKey = "f1",
                Review = TestCaseReviewState.Accepted, Ready = false, SourceState = CaseSourceState.Changed },
            new OverviewCase { PlanId = PlanId, CaseId = "free", Title = "Free", Module = "Uten modultilknytning", Review = TestCaseReviewState.Generated },
        ],
        Plans = [new(PlanId, "Library – test plan", 7, 2, 5, 1, ["Frontend", "SkoleService", "Uten modultilknytning"], DateTimeOffset.UtcNow)],
    };

    /// <summary>The case population a Testoversikt figure handed to Planlegg og klargjør (the last one written).</summary>
    private P.CaseSelection CasesHandedOver()
    {
        var written = JSInterop.Invocations.Where(i => i.Identifier == "sessionStorage.setItem" && (string)i.Arguments[0]! == TabDraftStore.PlanCaseSelectionKey("library")).Last();
        return System.Text.Json.JsonSerializer.Deserialize<P.CaseSelection>((string)written.Arguments[1]!)!;
    }

    [Fact]
    public void V12_case_follow_ups_open_Planlegg_og_klargjor_with_exactly_the_counted_cases()
    {
        SetupOverview();
        Setup([Summary()], Discovery(3));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("li[data-key=p1-approval] [data-testid=mto-attention-open]"));
        var line = cut.Find("li[data-key=p1-approval] [data-testid=mto-attention-open]");
        line.TextContent.Should().Contain("Planlegg og klargjør", "2026-12-15: the kit attention line names its destination on its action");
        line.Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"manual-testing/plan?draft={PlanId}&cases=1", "cases=1: this visit carries the case list"));
        // Independent expectation from Overview()'s construction: the P1 cases s1-2..s1-5 are not accepted (s1-1 is).
        CasesHandedOver().Cases.Should().BeEquivalentTo(new[] { "s1-2", "s1-3", "s1-4", "s1-5" }.Select(id => new P.CaseRef(PlanId, id)));
        cut.FindAll("[data-testid=mto-drill]").Should().BeEmpty("no inline case list");
    }

    [Fact]
    public void V12_blocker_and_source_change_lines_hand_over_their_exact_cases()
    {
        SetupOverview();
        Setup([Summary()], Discovery(3));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-widget='chart.sourceChanges'] [data-testid=mto-bar][data-key=changed] [data-testid=mto-bar-open]"));
        cut.Find("[data-widget='chart.sourceChanges'] [data-testid=mto-bar][data-key=changed] [data-testid=mto-bar-open]").Click();
        cut.WaitForAssertion(() => CasesHandedOver().Cases.Should().Equal(new P.CaseRef(PlanId, "f1")));
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-widget='chart.blockers'] [data-testid=mto-bar][data-key=hindrance] [data-testid=mto-bar-open]"));
        cut.Find("[data-widget='chart.blockers'] [data-testid=mto-bar][data-key=hindrance] [data-testid=mto-bar-open]").Click();
        cut.WaitForAssertion(() => CasesHandedOver().Cases.Should().Equal(new P.CaseRef(PlanId, "s1-2")));
    }

    private void SetupOverview(ManualTestingDashboardSettings? settings = null)
    {
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((Overview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((settings ?? new ManualTestingDashboardSettings(), (string?)null));
    }

    [Fact]
    public void Testoversikt_shows_shared_plan_tiles_and_badges_only_when_the_project_has_shared_plans()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var none = Open<ManualTesting>("manual-testing");
        none.WaitForAssertion(() => none.Find("[data-testid=mto-kpis]"));
        none.FindAll("[data-testid=mto-kpi][data-widget^='metric.shared']").Should().BeEmpty("no shared plan: no shared tiles");

        var copy = new OverviewPlan(Guid.NewGuid(), "Sprint 12", 3, 1, 2, 1, ["SkoleService"], DateTimeOffset.UtcNow) { SharedBy = "Kari", SharedRevision = 7, NewerSharedRevision = 9, SharedMissing = 2 };
        var mine = new OverviewPlan(Guid.NewGuid(), "Min plan", 2, 0, 2, 0, ["SkoleService"], DateTimeOffset.UtcNow) { Published = true };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((Overview() with { Plans = [.. Overview().Plans, copy, mine] }, (string?)null));
        var hidden = Open<ManualTesting>("manual-testing");
        hidden.WaitForAssertion(() => hidden.Find("[data-testid=mto-kpi][data-widget='metric.sharedUpdates']"));
        hidden.FindAll("[data-testid=mto-kpi][data-widget='metric.sharedPlans']").Should().BeEmpty("2026-12-04: off by default — the Testplaner section lists the shared plans");
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings { Visible = new() { ["metric.sharedPlans"] = true } }, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpi][data-widget='metric.sharedPlans']"));
        string Kpi(string id) => cut.Find($"[data-testid=mto-kpi][data-widget='{id}'] .mto-kpi-v").TextContent;
        Kpi("metric.sharedPlans").Should().Be("2");
        cut.Find("[data-testid=mto-kpi][data-widget='metric.sharedPlans']").TextContent.Should().Contain("1 delt med deg · 1 delt av deg");
        // 2026-12-04: the tile names the plans it counts («1 delt av deg» did not say which).
        cut.FindAll("[data-testid=mto-shared-names] .mto-kpi-name").Select(n => n.TextContent).Should().Equal("Delt av deg: Min plan", "Delt med deg: Sprint 12");
        Kpi("metric.sharedUpdates").Should().Be("1");
        Kpi("metric.sharedMissing").Should().Be("2");
        cut.Find($"[data-testid=mto-plan-card][data-plan='{copy.Id}'] [data-testid=mto-plan-shared]").TextContent.Should().Contain("Delt av Kari");
    }

    /// <summary>
    /// Audit 2026-12-04 (System Settings → Test Planning): every Testoversikt setting is real. With every part on, each part's marker
    /// (data-widget) is on the page; switching that ONE setting off removes it. «Skjul tomme grafer» and «Vis forklaring» are checked by what they
    /// change. A part that cannot be shown at all with this data fails the test, so no setting can silently do nothing.
    /// </summary>
    [Fact]
    public void Every_Testoversikt_setting_switches_its_own_part_on_and_off()
    {
        Setup([Summary()], Discovery(3));
        var copy = new OverviewPlan(Guid.NewGuid(), "Kopi fra Kari", 1, 0, 1, 0, ["SkoleService"], DateTimeOffset.UtcNow) { SharedBy = "Kari", SharedRevision = 1, NewerSharedRevision = 2, SharedMissing = 1 };
        var overview = Overview() with
        {
            Plans = [.. Overview().Plans, copy],
            RecentRevisions = [new OverviewRevision(copy.Id, copy.Name, 2, "Lagret", "anna", DateTimeOffset.UtcNow)],
        };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((overview, (string?)null));
        // 2026-12-04: the «Klassifiseringsregler» tile shows when the host has classification rules.
        // It shows only when the rules need attention (2026-12-04), so the status here has a deleted module.
        _plans.Setup(x => x.ClassificationStatusAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((new ScenarioClassificationStatus { Available = true, Enabled = true, DeletedModules = ["Proxy"] }, (string?)null));
        ManualTestingDashboardSettings With(Func<string, bool> on) => new() { Visible = ManualTestingDashboard.Widgets.ToDictionary(w => w.Id, w => on(w.Id), StringComparer.Ordinal) };
        HashSet<string> Rendered(ManualTestingDashboardSettings s, out IRenderedComponent<ManualTesting> cut)
        {
            _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((s, (string?)null));
            var page = Open<ManualTesting>("manual-testing");
            page.WaitForAssertion(() => page.Find("[data-testid=mto-kpis]"));
            cut = page;
            // 2026-12-04: «Godkjente» and «Klar til testing» are figures inside «Testtilfeller» (their own markers there).
            var figures = new[] { ("mto-cases-approved", "metric.approved"), ("mto-cases-ready", "metric.ready") }.Where(f => page.FindAll($"[data-testid={f.Item1}]").Count > 0).Select(f => f.Item2);
            // 2026-12-15 (DashboardPage): the P1 follow-ups are items of «Trenger oppmerksomhet» (the kit list carries data-key, no data-widget).
            var p1 = page.FindAll("[data-testid=mto-attention-item]").Any(e => e.GetAttribute("data-key") != "e2e-missing") ? new[] { "panel.p1Attention" } : [];
            return [.. page.FindAll("[data-widget]").Where(e => e.GetAttribute("data-testid") is "mto-kpi" or "mto-widget").Select(e => e.GetAttribute("data-widget")!), .. figures, .. p1];
        }

        // Every part on, empty charts shown too.
        var allOn = With(id => id != "display.hideEmpty");
        var shown = Rendered(allOn, out var full);
        var parts = ManualTestingDashboard.Widgets.Select(w => w.Id).Where(id => id is not ("display.explanations" or "display.hideEmpty")).ToList();
        parts.Where(id => !shown.Contains(id)).Should().BeEmpty("every setting has a part on Testoversikt that shows when it is on");
        full.FindAll("[data-explain]").Should().NotBeEmpty("«Vis forklaring til nøkkeltall» on: explanations under the key figures");

        // Each setting off removes its own part, and only that setting decides it.
        foreach (var id in parts)
            Rendered(With(w => w != id && w != "display.hideEmpty"), out _).Should().NotContain(id, $"switching «{id}» off hides it");

        // «Vis forklaring» off: no explanations; «Skjul tomme grafer» on: fewer (or equal) chart cards than with it off.
        Rendered(With(w => w is not ("display.explanations" or "display.hideEmpty")), out var noExplain);
        noExplain.FindAll("[data-explain]").Should().BeEmpty("«Vis forklaring til nøkkeltall» off: no explanation anywhere, also on the E2E card");
        var hidingEmpty = Rendered(With(_ => true), out _);
        hidingEmpty.Count(id => id.StartsWith("chart.")).Should().BeLessThanOrEqualTo(shown.Count(id => id.StartsWith("chart.")), "«Skjul tomme grafer» never adds a chart");
    }

    [Fact]
    public void Testoversikt_groups_the_plans_into_protected_shared_generated_and_other_sections()
    {
        // 2026-12-04: one section per kind; each plan in the first that applies (a shared generated plan is «Delte»), empty sections left out.
        Setup([Summary()], Discovery(3));
        SetupOverview();
        OverviewPlan Plan(string name) => new(Guid.NewGuid(), name, 1, 0, 1, 0, ["SkoleService"], DateTimeOffset.UtcNow);
        var plans = new[]
        {
            Plan("Annen plan"), Plan("Generert plan") with { Generated = true }, Plan("Delt generert") with { Generated = true, Published = true },
            Plan("Kopi fra Kari") with { SharedBy = "Kari" }, Plan("M03") with { Permanent = true },
        };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((Overview() with { Plans = [.. plans] }, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-plan-group]").Should().NotBeEmpty());

        var groups = cut.FindAll("[data-testid=mto-plan-group]");
        groups.Select(g => g.GetAttribute("data-kind")).Should().Equal("protected", "shared", "generated", "other");
        string Names(string kind) => string.Join("|", cut.FindAll($"[data-testid=mto-plan-group][data-kind={kind}] .mto-plan-name").Select(a => a.TextContent).Order());
        (Names("protected"), Names("shared"), Names("generated"), Names("other")).Should().Be(("M03", "Delt generert|Kopi fra Kari", "Generert plan", "Annen plan"));
        cut.Find("[data-testid=mto-plan-group][data-kind=generated] [data-testid=mto-plan-group-h]").GetAttribute("title").Should().Contain("Foreslå testplan");
        cut.Find("[data-testid=mto-plan-group][data-kind=shared] [data-testid=mto-plan-group-h] .ui-tag").TextContent.Should().Be("2", "the count as a pill, not «(2)» in the heading text");
        OverviewPlanGroups.Of([Plan("Bare annen")]).Select(g => g.Kind).Should().Equal(["other"], "empty sections are left out");
    }

    [Fact]
    public void Testoversikt_is_the_landing_page_with_project_figures_no_next_step_and_no_execution_results()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");

        cut.Find("[data-testid=twh-title]").TextContent.Should().Be("Testoversikt");
        cut.Find("[data-testid=twh-stage][data-stage=home]").GetAttribute("aria-current").Should().Be("page");
        cut.FindAll("[data-testid=mt-next]").Should().BeEmpty("«Neste steg» is removed");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        cut.FindAll("[data-testid=mto-scope]").Should().BeEmpty("the dropdowns are the sole scope controls; no repeated scope chip");
        cut.FindAll("[data-testid=mto-level-option]").Should().BeEmpty("no redundant project/module/specification buttons");
        string Kpi(string id) => cut.Find($"[data-testid=mto-kpi][data-widget='{id}'] .mto-kpi-v").TextContent;
        Kpi("metric.scenarios").Should().Be("4");
        Kpi("metric.testCases").Should().Be("7", "the hand-written case without a source is counted, not dropped");
        // 2026-12-04 («Too many tiles»): «Godkjente» and «Klar til testing» are figures of the «Testtilfeller» card, not cards of their own.
        cut.Find("[data-testid=mto-cases-approved]").GetAttribute("data-value").Should().Be("2");
        cut.Find("[data-testid=mto-cases-ready]").GetAttribute("data-value").Should().Be("1", "approved is not ready");
        cut.FindAll("[data-testid=mto-kpi][data-widget='metric.approved'], [data-testid=mto-kpi][data-widget='metric.ready']").Should().BeEmpty();
        cut.FindAll("[data-testid=mto-kpi][data-widget='metric.testPlans']").Should().BeEmpty("off by default");
        // 2026-12-12 (user decision): results are shown, in «Brukerhistorier» only (latest result per case in the current round); nowhere else.
        cut.Find("[data-testid=sto]").TextContent.Should().Contain("Bestått").And.Contain("Feilet");
        cut.FindAll("[data-testid=mto-band]:not([data-band=stories])").Select(b => b.TextContent).Should().NotContain(t => t.Contains("Gjennomført") || t.Contains("Bestått") || t.Contains("Feilet"));
        cut.FindAll("[data-testid=mto-row]").Select(r => r.GetAttribute("data-key")).Should().Equal("Frontend", "SkoleService", "Uten modultilknytning");
        var skole = cut.Find("[data-testid=mto-row][data-key=SkoleService]");
        skole.QuerySelectorAll("td").Should().HaveCount(7, "2026-12-04: «Testtilfeller» and «Godkjent» are columns, not a «Flere måltall» toggle per row");
        skole.QuerySelector("[data-testid=mto-row-details]").Should().BeNull();
        cut.FindAll(".mto-sort-secondary").Should().BeEmpty("no separate «Sorter etter testtilfeller» panel");
        skole.QuerySelector("[data-testid=mto-row-scenarios]")!.TextContent.Should().Be("3");
        skole.QuerySelector("[data-testid=mto-row-requirements]")!.TextContent.Should().Be("0");
        skole.QuerySelector("[data-testid=mto-row-share]")!.TextContent.Should().Be("1 av 3", "an explicit fraction (2026-12-03)");
        skole.QuerySelector("[data-testid=mto-row-followup]")!.TextContent.Should().Be("4");
        skole.QuerySelector("[data-testid=mto-row-cases]")!.TextContent.Should().Be("5");
        skole.QuerySelector("[data-testid=mto-row-approved]")!.TextContent.Should().Be("1");
        cut.FindAll("[data-testid=mto-widget][data-widget='chart.history']").Should().BeEmpty("optional charts are off by default");
    }

    [Fact]
    public void A_switched_off_part_is_not_rendered_and_an_optional_history_chart_says_honestly_that_there_is_no_history()
    {
        Setup([Summary()], Discovery(3));
        var settings = new ManualTestingDashboardSettings { Visible = new() { ["chart.priority"] = false, ["chart.history"] = true, ["metric.approved"] = false } };
        SetupOverview(settings);
        var cut = Open<ManualTesting>("manual-testing");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        cut.FindAll("[data-testid=mto-widget][data-widget='chart.priority']").Should().BeEmpty();
        cut.FindAll("[data-testid=mto-kpi][data-widget='metric.approved']").Should().BeEmpty();
        cut.FindAll("[data-testid=mto-cases-approved]").Should().BeEmpty("a switched-off figure is not shown inside «Testtilfeller» either");
        cut.Find("[data-testid=mto-history-unavailable]").TextContent.Should().StartWith("Historiske tall er ikke tilgjengelige");
        cut.Find("[data-testid=mto-widget][data-widget='chart.preparation']").Should().NotBeNull();
    }

    [Fact]
    public void Without_a_project_Testoversikt_asks_for_one_and_shows_no_figures()
    {
        Setup(project: false);
        var cut = Open<ManualTesting>("manual-testing");

        cut.Find("[data-testid=mt-no-project]").TextContent.Should().StartWith("Velg et prosjekt for å se testarbeidet.");
        cut.FindAll("[data-testid=mto-kpis]").Should().BeEmpty();
        cut.FindAll("[data-testid=mt-next]").Should().BeEmpty();
    }

    [Fact]
    public void The_figures_count_unique_scenarios_and_cases_per_scope_and_never_add_overlapping_milestones()
    {
        var o = Overview();
        var project = O.Of(o, O.Scope.Project);
        var f = O.Compute(project, o.Plans);
        f.Should().Be(new O.Figures(4, 2, 7, 2, 1, 0, 1), "five cases for tss-1 cover ONE scenario");

        var module = O.Of(o, new O.Scope(O.Level.Module, "SkoleService", null));
        O.Compute(module, o.Plans).Should().Be(new O.Figures(3, 1, 5, 1, 1, 0, 1));
        var spec = O.Of(o, new O.Scope(O.Level.Specification, "Frontend", Front));
        O.Compute(spec, o.Plans).Should().Be(new O.Figures(1, 1, 1, 1, 0, 0, 1));

        O.Coverage(project, O.Level.Project).Select(b => (b.Label, b.Value)).Should().Equal(("Frontend (1/1)", 100), ("SkoleService (1/3)", 33));
        O.Coverage(module, O.Level.Module).Should().ContainSingle().Which.Label.Should().Be("001-skoleservice (1/3)", "one module: per specification, never a one-bar module chart");
        O.Gaps(project).Select(b => (b.Key, b.Value)).Should().Equal(("P1", 1), ("P2", 1), ("P3", 0), ("Ikke prioritert", 0)); // 2026-12-02: P1–P3 and «Ikke prioritert» are always shown
        O.Preparation(project).Select(b => b.Value).Should().Equal(7, 7, 2, 1);
        O.Blockers(project).Single(b => b.Key == "hindrance").Value.Should().Be(1);
        O.NotReady(project).Should().Be(6);
        O.SourceChanges(project).Should().ContainSingle(b => b.Key == "changed" && b.Value == 1);
        O.P1Attention(project).Select(a => a.Key).Should().Contain(["p1-uncovered", "p1-approval", "p1-ready"]);
        O.Rows(spec, O.Level.Specification).Should().ContainSingle(r => r.Label == "US1 Search" && r.Covered == 1);
    }

    /// <summary>DEF-V12-01 (2026-11-28): cases nobody compared with the current source version yet are counted as «Ikke sammenlignet ennå», and the
    /// row opens exactly those cases (never «in line», never mixed with changed/removed).</summary>
    [Fact]
    public void DEF_V12_01_cases_not_compared_with_the_new_version_get_their_own_row_and_drill_to_exactly_them()
    {
        var o = Overview() with
        {
            Cases = [.. Overview().Cases.Select(c => c.CaseId is "s1-1" or "s1-2" ? c with { SourceState = CaseSourceState.NotCompared } : c)],
        };
        var project = O.Of(o, new O.Scope(O.Level.Project, null, null));
        O.SourceChanges(project).Select(b => (b.Key, b.Value)).Should().Equal(("changed", 1), ("notCompared", 2));
        O.DrillDown(project, O.Level.Project, "chart.sourceChanges", "notCompared")!.Cases.Select(c => c.CaseId).Should().Equal("s1-1", "s1-2");
        O.DrillDown(project, O.Level.Project, "chart.sourceChanges", "changed")!.Cases.Select(c => c.CaseId).Should().Equal("f1");
    }

    /// <summary>DEF-V12-01 follow-up (2026-11-28): a specification pack chosen while the module is implied (null = all modules, as for a document) counts
    /// that pack's specifications and cases — it is never read as «Prosjektnivå» and reported as not in the source basis.</summary>
    [Fact]
    public void A_pack_scope_with_an_implied_module_counts_that_pack_and_only_that_pack()
    {
        var o = Overview();
        var implied = O.Of(o, new O.Scope(O.Level.Specification, null, null, "001-skoleservice"));
        implied.Specifications.Select(x => x.Path).Should().Equal(Skole);
        implied.Cases.Select(c => c.CaseId).Should().Equal("s1-1", "s1-2", "s1-3", "s1-4", "s1-5");
        O.Of(o, new O.Scope(O.Level.Specification, "SkoleService", null, "001-skoleservice")).Cases.Should().HaveCount(5, "an explicit module still applies");
        O.Of(o, new O.Scope(O.Level.Specification, "Frontend", null, "001-skoleservice")).Specifications.Should().BeEmpty("another module's pack never matches");
        O.Of(o, new O.Scope(O.Level.Specification, "", null, "001-skoleservice")).Specifications.Should().BeEmpty("the empty string is the project level, not «all»");
    }

    [Fact]
    public void Scope_matrix_intersects_application_module_pack_and_exact_document_without_fallback()
    {
        var o = Overview();
        var project = O.Of(o, O.Scope.Project);
        var module = O.Of(o, new O.Scope(O.Level.Module, "SkoleService", null));
        var pack = O.Of(o, new O.Scope(O.Level.Specification, "SkoleService", null, "001-skoleservice"));
        var document = O.Of(o, new O.Scope(O.Level.Specification, "SkoleService", Skole));
        var projectSpecification = O.Of(o, new O.Scope(O.Level.Specification, null, Skole));
        var invalidParent = O.Of(o, new O.Scope(O.Level.Specification, "Frontend", Skole));
        var invalidMissingIdentity = O.Of(o, new O.Scope(O.Level.Specification, "SkoleService", null));

        project.Specifications.SelectMany(x => x.Scenarios).Select(x => x.Identity).Should().Contain(["tss-1", "tss-f1"]);
        module.Specifications.Should().ContainSingle().Which.Path.Should().Be(Skole);
        pack.Specifications.Should().ContainSingle().Which.Path.Should().Be(Skole, "All documents in the selected package currently resolve to this source document");
        document.Specifications.Should().ContainSingle().Which.Path.Should().Be(Skole);
        projectSpecification.Specifications.Should().ContainSingle().Which.Path.Should().Be(Skole, "a stable exact source path is sufficient when parent-module selection is All");
        invalidParent.Specifications.Should().BeEmpty("a child identity from another module must not override the selected parent");
        invalidParent.Cases.Should().BeEmpty();
        invalidMissingIdentity.Specifications.Should().BeEmpty("an empty specification scope must never broaden to all-project data");
    }

    [Fact]
    public void Dropdown_selection_alone_scopes_every_dashboard_section_and_clear_restores_project_population()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var skole = new BirkNext.Web.Services.Explorers.ExplorerArtifact("school-spec", WorkspaceArtifactType.Specification, "Skole", "spec.md", Skole,
            BirkNext.Web.Services.Explorers.ExplorerArtifactSource.Workspace, "ProjectImport", 1, 1, "Draft", BirkNext.Web.Services.Explorers.ExplorerArtifactCurrentness.Current, null, Module: "SkoleService");
        var front = new BirkNext.Web.Services.Explorers.ExplorerArtifact("front-spec", WorkspaceArtifactType.Specification, "Frontend", "spec.md", Front,
            BirkNext.Web.Services.Explorers.ExplorerArtifactSource.Workspace, "ProjectImport", 1, 1, "Draft", BirkNext.Web.Services.Explorers.ExplorerArtifactCurrentness.Current, null, Module: "Frontend");
        var modules = (IReadOnlyList<BirkNext.Web.Services.Explorers.ArtifactModuleRoleState>)
        [new("Frontend", 1, null, null), new("SkoleService", 1, null, null)];
        BirkNext.Web.Services.Explorers.ArtifactExplorerState State(string? module, BirkNext.Web.Services.Explorers.ExplorerArtifact? selected = null) =>
            new(WorkspaceArtifactType.Specification, selected is null ? BirkNext.Web.Services.Explorers.ExplorerArtifactStatus.SelectionRequired : BirkNext.Web.Services.Explorers.ExplorerArtifactStatus.Loaded, "library", "Library",
                module switch { "Frontend" => [front], "SkoleService" => [skole], _ => [front, skole] }, selected,
                Modules: modules, Module: module);
        var current = State(null);
        var explorer = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorer.Setup(x => x.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() => current);
        explorer.Setup(x => x.ClearSelectionAsync(It.IsAny<WorkspaceArtifactType>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        explorer.Setup(x => x.SelectModuleAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string? module, CancellationToken _) => current = State(module)).Returns(Task.CompletedTask);
        explorer.Setup(x => x.Select(WorkspaceArtifactType.Specification, It.IsAny<string>(), It.IsAny<string?>()))
            .Callback((WorkspaceArtifactType _, string id, string? _) => current = State("SkoleService", id == skole.Id ? skole : front));
        Services.AddSingleton(explorer.Object);

        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] .mto-kpi-v").TextContent.Should().Be("4"));
        cut.Find("[data-testid=ssp-module]").Change("SkoleService");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] .mto-kpi-v").TextContent.Should().Be("3"));
        cut.FindAll("[data-testid=mto-row]").Select(x => x.GetAttribute("data-key")).Should().Equal(Skole);
        cut.FindAll("[data-testid=mto-widget][data-widget='chart.priority'] [data-testid=mto-bar]").Select(x => x.GetAttribute("data-key")).Should().Contain("P1");
        cut.Find("[data-testid=mto-widget][data-widget='chart.priority'] [data-testid=mto-bar][data-key=P1] [data-testid=mto-bar-value]").TextContent.Should().Be("2");

        cut.Find("[data-testid=ssp-specification]").Change(skole.Id);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-row]").Select(x => x.GetAttribute("data-key")).Should().Equal($"{Skole}|k1", $"{Skole}|k2"));
        cut.Find("[data-testid=mto-kpi][data-widget='metric.testCases'] .mto-kpi-v").TextContent.Should().Be("5");

        cut.Find("[data-testid=ssp-module]").Change("(all-modules)");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] .mto-kpi-v").TextContent.Should().Be("4"));
        cut.FindAll("[data-testid=mto-row]").Select(x => x.GetAttribute("data-key")).Should().Contain(["Frontend", "SkoleService"]);
        cut.FindAll("[data-testid=mto-level-option]").Should().BeEmpty();
        cut.FindAll("[data-testid=mto-scope]").Should().BeEmpty();
    }

    // ── Drill-down and loading (2026-11-26) ───────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_bar_and_follow_up_line_opens_exactly_as_many_records_as_it_shows()
    {
        var o = Overview();
        foreach (var (scope, level) in new[] { (O.Scope.Project, O.Level.Project), (new O.Scope(O.Level.Module, "SkoleService", null), O.Level.Module), (new O.Scope(O.Level.Specification, "SkoleService", Skole), O.Level.Specification) })
        {
            var s = O.Of(o, scope);
            foreach (var (chart, bars) in new[] { ("chart.preparation", O.Preparation(s)), ("chart.priority", O.Priority(s)), ("chart.coverageGaps", O.Gaps(s)), ("chart.blockers", O.Blockers(s)),
                ("chart.sourceChanges", O.SourceChanges(s)), ("chart.moduleApproval", O.ModuleApproval(s)), ("panel.translationReview", O.Translations(s)) })
                foreach (var bar in bars) O.DrillDown(s, level, chart, bar.Key)!.Count.Should().Be(bar.Value, $"{chart}/{bar.Key} at {level}");
            // A coverage bar (a percentage) opens the scenarios of its group that still have no test case.
            foreach (var bar in O.Coverage(s, level))
                O.DrillDown(s, level, "chart.moduleCoverage", bar.Key)!.Scenarios.Should().OnlyContain(x => !x.Covered);
        }
        var project = O.Of(o, O.Scope.Project);
        var p1 = O.DrillDown(project, O.Level.Project, "chart.coverageGaps", "P1")!;
        p1.Title.Should().Be("P1 uten testtilfeller");
        p1.Scenarios.Select(x => (x.Specification.Path, x.Scenario.Identity)).Should().Equal((Skole, "tss-2"));
        O.DrillDown(project, O.Level.Project, "panel.p1Attention", "p1-uncovered")!.Scenarios.Should().ContainSingle(x => x.Scenario.Identity == "tss-2");
        O.DrillDown(project, O.Level.Project, "chart.moduleCoverage", "SkoleService")!.Narrow.Should().Be(new O.Scope(O.Level.Module, "SkoleService", null));
        O.DrillDown(project, O.Level.Project, "chart.unknown", "x").Should().BeNull();
    }

    [Fact]
    public void Neither_Testoversikt_nor_the_plan_list_reads_the_scenario_discovery()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        _plans.Verify(x => x.LastDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never,
            "2,000 scenarios on M2LB took seconds of the browser's time and Testoversikt does not use them");

        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing/plans");
        cut.Render();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans]"));
        // App-wide performance pass (2026-11-26, measured 9.2 MB / ~3 s on M2LB): the plan list does not read the discovery either; it is read on
        // demand by «Legg til scenarioer» or when a Finn og forstå selection waits to become a plan.
        _plans.Verify(x => x.LastDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void A_bar_shows_its_records_and_opens_Finn_og_forsta_on_their_module_specification_and_scenarios()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var spec = new BirkNext.Web.Services.Explorers.ExplorerArtifact("a-skole", WorkspaceArtifactType.Specification, "001-skoleservice", "spec.md", Skole,
            BirkNext.Web.Services.Explorers.ExplorerArtifactSource.Workspace, "ProjectImport", 1, 1, "Draft", BirkNext.Web.Services.Explorers.ExplorerArtifactCurrentness.Current, null, Module: "SkoleService");
        var other = spec with { Id = "a-other", SourcePath = "SkoleService/specs/002-other/spec.md" };
        string? selectedModule = null;
        BirkNext.Web.Services.Explorers.ExplorerArtifact? selected = null;
        var explorer = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorer.Setup(e => e.GetStateAsync(WorkspaceArtifactType.Specification, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            new BirkNext.Web.Services.Explorers.ArtifactExplorerState(WorkspaceArtifactType.Specification,
                selected is null ? BirkNext.Web.Services.Explorers.ExplorerArtifactStatus.SelectionRequired : BirkNext.Web.Services.Explorers.ExplorerArtifactStatus.Loaded,
                "library", "Library", selectedModule == "SkoleService" ? [other, spec] : [], selected, Module: selectedModule));
        explorer.Setup(e => e.SelectModuleAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).Callback((string? m, CancellationToken _) => selectedModule = m).Returns(Task.CompletedTask);
        explorer.Setup(e => e.Select(WorkspaceArtifactType.Specification, It.IsAny<string>(), It.IsAny<string?>()))
            .Callback((WorkspaceArtifactType _, string id, string? _) => selected = id == spec.Id ? spec : other);
        Services.AddSingleton(explorer.Object);
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));

        cut.Find("[data-widget='chart.coverageGaps'] [data-testid=mto-bar][data-key=P1] [data-testid=mto-bar-open]").Click();
        var drill = cut.Find("[data-testid=mto-drill]");
        drill.QuerySelector("[data-testid=mto-drill-count]")!.TextContent.Should().Be("(1)");
        // UX-107 (2026-11-27): a compact row — the title, its label (US · AC) below it, and one «Åpne» per scenario.
        cut.Find("[data-testid=mto-follow-toggle]").Click();
        drill = cut.Find("[data-testid=mto-drill]");
        drill.QuerySelectorAll("[data-testid=mto-drill-row] .mto-follow-title").Select(e => e.TextContent.Trim()).Should().Equal("B");
        drill.QuerySelectorAll("[data-testid=mto-drill-scenario]").Should().ContainSingle().Which.GetAttribute("aria-label").Should().Be("Åpne «B» i Finn og forstå");

        cut.Find("[data-testid=mto-drill-open]").Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing/discover"));
        selectedModule.Should().Be("SkoleService");
        selected.Should().Be(spec, "the exact specification of the scenarios, never another one in the module");
        var written = JSInterop.Invocations.Where(i => i.Identifier == "sessionStorage.setItem" && (string)i.Arguments[0]! == TabDraftStore.DiscoverFilterKey("library")).Last();
        var filter = System.Text.Json.JsonSerializer.Deserialize<ScenarioBrowserPresentation.Filter>((string)written.Arguments[1]!)!;
        filter.Identities.Should().Equal("tss-2");
        filter.Selection.Should().Be("P1 uten testtilfeller");
        filter.Queue.Should().BeNull("no work queue hides a scenario of the selection");
    }

    [Fact]
    public void When_the_specification_cannot_be_chosen_nothing_opens_and_the_reason_is_shown()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        cut.Find("[data-widget='chart.coverageGaps'] [data-testid=mto-bar][data-key=P1] [data-testid=mto-bar-open]").Click();
        cut.Find("[data-testid=mto-drill-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-drill-error]"));
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing", "never a general page without the selection");
    }

    [Fact]
    public void A_case_bar_opens_its_test_plan_with_exactly_its_cases()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        cut.Find("[data-widget='chart.blockers'] [data-testid=mto-bar][data-key=hindrance] [data-testid=mto-bar-open]").Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"{M.PlanRoute}?draft={PlanId}&cases=1"));
        CasesHandedOver().Cases.Should().Equal(new P.CaseRef(PlanId, "s1-2"));
        cut.FindAll("[data-testid=mto-drill]").Should().BeEmpty();
    }

    [Fact]
    public void An_overview_selection_in_Finn_og_forsta_shows_exactly_its_scenarios()
    {
        var items = ScenarioBrowserPresentation.Items(
            [.. new[] { "tss-1", "tss-2", "tss-3" }.Select(id => new DiscoveredScenario { CandidateId = "c-" + id, ProjectKey = "library", Title = id, SourceIdentity = id })],
            new Dictionary<string, ScenarioBrowserPresentation.Prepared>());
        var f = ScenarioBrowserPresentation.FromOverview(["tss-2", "tss-3", "tss-3"], "P1 uten testtilfeller");
        ScenarioBrowserPresentation.Apply(items, f).Shown.Select(i => i.Candidate.SourceIdentity).Should().Equal("tss-2", "tss-3");
        ScenarioBrowserPresentation.HasFilters(f).Should().BeTrue();
        ScenarioBrowserPresentation.ResetFilters(f).Identities.Should().BeNull();
    }

    // ── Scenario type on Testoversikt (2026-11-26); user story status in «Brukerhistorier» (2026-12-12) ─────────────────────────────

    private static ManualTestingOverview TypedOverview() => Overview() with
    {
        Specifications =
        [
            new(Skole, "SkoleService", "001-skoleservice", [new("tss-1", Skole + "#US1", "US1", "Report", 1, "P1", "A", ScenarioRequirementType.Functional),
                new("tss-2", Skole + "#US1", "US1", "Report", 2, "P1", "B", ScenarioRequirementType.NonFunctional, [QualityAttribute.Performance, QualityAttribute.Reliability]),
                new("tss-3", Skole + "#US2", "US2", "Lock", 1, "P2", "C", ScenarioRequirementType.Mixed, [QualityAttribute.Performance]),
                new("tss-r", null, null, null, null, null, "FR-099", RequirementOnly: true)]),
            new(Front, "Frontend", "002-child-search-profile", [new("tss-f1", Front + "#US1", "US1", "Search", 1, null, "F", ScenarioRequirementType.Functional)]),
        ],
        StoryStatusAvailable = true,
        Stories =
        [
            new(Skole + "#US1", "US1", "Report", Skole, "SkoleService", UserStoryTaskStatus.InProgress, 8, 9, 1),
            new(Skole + "#US2", "US2", "Lock", Skole, "SkoleService", UserStoryTaskStatus.TasksCompleted, 4, 4, 0),
            new(Front + "#US1", "US1", "Search", Front, "Frontend", UserStoryTaskStatus.NeedsClarification, 1, 2, 1),
        ],
    };

    [Fact]
    public void Type_figures_count_unique_acceptance_scenarios_once_and_follow_the_scope()
    {
        var o = TypedOverview();
        var project = O.Of(o, O.Scope.Project);
        O.ScenarioTypes(project).Select(b => (b.Key, b.Value)).Should().Equal(("Functional", 2), ("NonFunctional", 1), ("Mixed", 1));
        (O.ScenariosOfType(project, ScenarioRequirementType.Functional), O.ScenariosOfType(project, ScenarioRequirementType.NonFunctional)).Should().Be((2, 1),
            "a mixed scenario is never counted as non-functional; the requirement without a scenario is not a scenario");
        O.NonFunctionalCategories(project).Single(b => b.Key == "Performance").Value.Should().Be(2, "categories overlap: the non-functional and the mixed scenario");
        O.GapsByType(project).Select(b => (b.Key, b.Value)).Should().Equal([("NonFunctional", 1), ("Mixed", 1)], "tss-1 and tss-f1 have saved cases");
        O.DrillDown(project, O.Level.Project, "chart.nfrCategories", "Performance")!.Count.Should().Be(2);
        O.DrillDown(project, O.Level.Project, "chart.usImplementation", "InProgress").Should().BeNull("the US chart is retired (2026-12-12)");
    }

    /// <summary>2026-12-12: «Brukerhistorier» is on by default and replaces the four US tiles and the US chart; a stored setup that still names
    /// them shows the section instead (never the old parts); the section follows the scope and its switch.</summary>
    [Fact]
    public void Brukerhistorier_is_shown_by_default_and_a_stored_setup_with_the_retired_US_parts_shows_the_section_instead()
    {
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((TypedOverview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings
            { Visible = new() { ["chart.usImplementation"] = true, ["metric.usInProgress"] = true } }, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=sto]"));
        cut.FindAll("[data-widget='metric.usInProgress'], [data-widget='chart.usImplementation']").Should().BeEmpty("the retired parts are never drawn");
        cut.Find("[data-testid=mto-band][data-band=stories]").Should().NotBeNull();
        var rows = cut.FindAll("[data-testid=sto-row]");
        rows.Select(r => r.GetAttribute("data-story")).Should().BeEquivalentTo(["US1", "US2", "US1", null], "three spec stories and the closing row for the case without a story");
        // SkoleService US2: tasks completed, its scenario has no case → nothing has run → grey «Ikke vurdert», not red (2026-12-13 status honesty:
        // red is only for a failure), and «Test nå» is offered.
        var us2 = cut.Find($"[data-testid=sto-row][data-key='{StoryOverviewPresentation.StoryJoinKey(Skole + "#US2")}']");
        us2.GetAttribute("data-tone").Should().Be("Neutral", "nothing has run and nothing failed");
        us2.QuerySelector("[data-testid=sto-status]")!.TextContent.Should().Contain("US-oppgaver fullført");
        us2.QuerySelector("[data-testid=sto-test-now]").Should().NotBeNull();
        us2.QuerySelector("[data-testid=sto-change]")!.TextContent.Trim().Should().Be("—", "no previous import to compare with");
        // 2026-12-13: the results bar (kit StatusBar) says the scenario has no test case — in text, not colour alone; the shared filters are here too.
        us2.QuerySelector("[data-testid=sto-bar] .ui-statusbar-track")!.GetAttribute("aria-label").Should().Contain("Uten testtilfelle 1");
        us2.QuerySelector("[data-testid=sto-bar] .ui-statusbar-caption")!.TextContent.Should().Be("ikke testet");
        cut.FindAll("[data-testid=sto-filter]").Select(c => c.GetAttribute("data-filter")).Should().Equal("All", "NeedsTest", "Failed", "FollowUp");
        cut.Find("[data-testid=sto-summary]").Should().NotBeNull();
    }

    [Fact]
    public void Brukerhistorier_stands_where_the_setup_places_it()
    {
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((TypedOverview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings
            { Slots = new() { [ManualTestingDashboard.StoriesSection] = 3 } }, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=sto]"));
        var bands = cut.FindAll("[data-testid=mto-band]").Select(b => b.GetAttribute("data-band")).ToList();
        bands.Last().Should().Be("stories", "«Nederst»");
    }

    [Fact]
    public void Brukerhistorier_is_hidden_when_its_switch_is_off()
    {
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((TypedOverview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings
            { Visible = new() { [ManualTestingDashboard.StoriesSection] = false } }, (string?)null));
        var off = Open<ManualTesting>("manual-testing");
        off.WaitForAssertion(() => off.Find("[data-testid=mto-kpis]"));
        off.FindAll("[data-testid=sto]").Should().BeEmpty();
    }

    // ── Hierarchical plans: the structure of a new plan from a selection (2026-11-26) ─────────────────────────────────────────

    [Fact]
    public void A_new_plan_from_a_selection_previews_its_suite_tree_and_creates_it_with_the_chosen_structure()
    {
        var discovery = Discovery(3) with
        {
            Candidates =
            [
                new DiscoveredScenario { CandidateId = "c1", ProjectKey = "library", Title = "Gyldig rapport", Type = ScenarioCandidateType.BusinessE2E, Area = "Rapportering" },
                new DiscoveredScenario { CandidateId = "c2", ProjectKey = "library", Title = "Gyldig XML", Type = ScenarioCandidateType.Integration, Area = "Meldingsmottak" },
                new DiscoveredScenario { CandidateId = "c3", ProjectKey = "library", Title = "Ikke valgt", Type = ScenarioCandidateType.Integration, Area = "Annet" },
            ],
        };
        Setup([Summary()], discovery);
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        _plans.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((new TestPlanDraft { Id = PlanId, PlanName = "Ny" }, (string?)null));
        JSInterop.Setup<string?>("sessionStorage.getItem", TabDraftStore.SelectionKey("library")).SetResult(System.Text.Json.JsonSerializer.Serialize(new List<string> { "c1", "c2" }));
        var cut = Open<ManualTesting>("manual-testing/plans");
        // Testplaner restructure (2026-12-02): the scenarios chosen in Finn og forstå are a source of «Foreslå testplan» (no longer «Ny testplan»),
        // chosen by default when there are any.
        cut.Find("[data-testid=mt-suggest-plan]").Click();
        cut.FindAll("[data-testid=mt-new-plan-form]").Should().BeEmpty("only the chosen action's form is shown");
        // 2026-12-02 (cross-page audit): a stored selection may be from much earlier in the tab — offered as a source, never chosen by default.
        cut.Find("[data-testid=mt-new-plan-selection]").HasAttribute("checked").Should().BeFalse("the presets are the default source");
        cut.Find("[data-testid=mt-new-plan-suggested]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=mt-new-plan-selection]").Change(true);
        cut.FindAll("[data-testid=mt-new-plan-suite]").Select(e => (e.TextContent.Split('·')[0].Trim(), e.GetAttribute("data-depth"))).Should().Equal(
            ("Ende til ende", "0"), ("Rapportering", "1"), ("Integrasjon", "0"), ("Meldingsmottak", "1"));
        cut.Find("[data-testid=mt-new-plan-e2e-candidates]").TextContent.Should().Contain("scenarioforslag").And.NotContain("kandidat", "V12 glossary: «Kandidat» is not shown to testers");
        cut.Find("[data-testid=mt-new-plan-structure]").Change(PlanStructureTemplates.None);
        cut.FindAll("[data-testid=mt-new-plan-suite]").Should().OnlyContain(e => e.GetAttribute("data-depth") == "0");
        cut.Find("[data-testid=mt-new-plan-structure]").Change(PlanStructureTemplates.LevelArea);
        cut.Find("[data-testid=mt-new-plan-create]").Click();
        _plans.Verify(x => x.CreateProjectAsync(It.Is<CreateProjectTestPlanRequest>(r => r.Structure == PlanStructureTemplates.LevelArea && r.CandidateIds.SequenceEqual(new[] { "c1", "c2" })), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Testoversikt redesign (2026-11-26) ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void R01_the_overview_is_ordered_by_hierarchy_core_figures_first_and_keeps_every_widget_id()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));

        cut.Find("[data-testid=mt]").ClassList.Should().Contain("mto-page", "Testoversikt uses the full content width");
        cut.FindAll("[data-testid=mto-kpis] [data-testid=mto-kpi]").Select(k => k.GetAttribute("data-widget")).Should().Equal(
            "metric.scenarios", "metric.testCases", "metric.e2e"); // 2026-12-01: the «Ende-til-ende» core card; 2026-12-04: approved/ready fold into «Testtilfeller»
        // UX-107–111 (2026-11-27): «Testplaner og mer innsikt» right after the key figures and BEFORE the follow-up; detailed analysis last.
        // 2026-12-12: «Brukerhistorier» right after the key figures by default (System Settings can place it after another section).
        cut.FindAll("[data-testid=mto-band]").Select(b => b.GetAttribute("data-band")).Should().Equal("stories", "insight", "action", "readiness", "modules");
        // 2026-12-04: one heading for plans and readiness, the scope as a chip (was a band heading, a card heading and «(hele prosjektet)»).
        cut.Find("[data-testid=mto-band][data-band=insight] h2").TextContent.Trim().Should().StartWith("Testplaner og klargjøring");
        // 2026-12-15 (kit DashboardSection): the scope tag stands beside the section heading (the card's header), not inside the h2.
        cut.FindAll("[data-testid=mto-band][data-band=insight] .ui-tag").Select(t => t.TextContent.Trim()).Should().Contain("Hele prosjektet");
        cut.FindAll("[data-testid=mto-widget][data-widget='panel.testPlans'] .mto-card-h").Should().BeEmpty("no second heading inside the plans card");
        // 2026-12-15: the P1 and E2E lines are the dashboard's «Trenger oppmerksomhet»; the case and plan follow-up is its own section.
        cut.Find("[data-testid=mto-attention] h2").TextContent.Trim().Should().StartWith("Trenger oppmerksomhet");
        cut.Find("[data-testid=mto-band][data-band=action] h2").TextContent.Trim().Should().Be("Oppfølging");
        // «Detaljert analyse» (the optional charts) appears last, only when one of its charts is switched on.
        cut.FindAll("[data-testid=mto-band][data-band=readiness] [data-testid=mto-widget]").Select(w => w.GetAttribute("data-widget")).Should().Equal("chart.preparation", "chart.priority", "chart.coverageGaps");
        cut.Find("[data-testid=mto-band][data-band=modules] [data-testid=mto-widget][data-widget='display.moduleOverview']").Should().NotBeNull();
    }

    [Fact]
    public void R02_meters_show_real_shares_as_text_and_never_for_an_empty_base()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));

        cut.Find("[data-testid=mto-cases-parts]").TextContent.Should().Contain("2 godkjent").And.Contain("1 klare til kjøring");
        cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] [data-testid=mto-meter]").GetAttribute("aria-label").Should().StartWith("2 av 4 scenarioer har testtilfelle");
        cut.Markup.Should().NotContain("denne uken", "no invented trend");
    }

    [Fact]
    public void R03_the_follow_up_section_lists_real_follow_up_with_working_drill_down()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-band][data-band=action]"));

        cut.FindAll("[data-testid=mto-action-empty]").Should().BeEmpty("the fixture has a changed source and a hindrance");
        var band = cut.Find("[data-testid=mto-band][data-band=action]");
        band.QuerySelectorAll("[data-testid=mto-widget]").Select(w => w.GetAttribute("data-widget")).Should().Contain(["chart.blockers", "chart.sourceChanges"]);
        // V12: the line opens Planlegg og klargjør with exactly the changed case (f1), not an inline list.
        cut.Find("[data-testid=mto-band][data-band=action] [data-testid=mto-widget][data-widget='chart.sourceChanges'] [data-testid=mto-bar-open]").Click();
        cut.WaitForAssertion(() => CasesHandedOver().Cases.Should().Equal(new P.CaseRef(PlanId, "f1")));
        cut.FindAll("[data-testid=mto-drill]").Should().BeEmpty();
    }

    [Fact]
    public void R04_without_follow_up_the_section_says_so_instead_of_inventing_warnings()
    {
        Setup([Summary()], Discovery(3));
        var empty = Overview() with { Cases = [] };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((empty with { Specifications = [.. empty.Specifications.Select(s => s with { Scenarios = [.. s.Scenarios.Select(sc => sc with { Priority = "P3" })] })] }, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-band][data-band=action]"));

        cut.Find("[data-testid=mto-action-empty]").TextContent.Should().StartWith("Ingenting i utvalget krever oppfølging nå");
    }

    [Fact]
    public void R04b_a_plan_with_open_scenarios_is_follow_up_and_links_to_its_own_execution()
    {
        // Follow-up v4 (2026-11-26): the empty text ignored plans with not-run, failed or blocked scenarios; the item opened the plan list.
        Setup([Summary()], Discovery(3));
        var empty = Overview() with { Cases = [] };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((empty with { Plans = [Overview().Plans[0] with { Execution = new PlanExecutionCounts(4, 1, 2, 1, 0) }], Specifications = [.. empty.Specifications.Select(s => s with { Scenarios = [.. s.Scenarios.Select(sc => sc with { Priority = "P3" })] })] }, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-band][data-band=action]"));

        cut.FindAll("[data-testid=mto-action-empty]").Should().BeEmpty("a plan has scenarios to follow up");
        cut.Find("[data-testid=mto-plan-open-items]").GetAttribute("href").Should().Be($"manual-testing/plan-execution?plan={Overview().Plans[0].Id}");
    }

    [Theory]
    [InlineData(7, 2)]
    [InlineData(5, 0)]
    public void V4_R7_more_than_five_open_sprint_plans_say_how_many_more_and_link_to_every_plan(int plans, int more)
    {
        // V4 round 7 (U2): «Sprintplaner med gjenstående AC-er» lists five; the rest is never cut silently.
        Setup([Summary()], Discovery(3));
        var empty = Overview() with { Cases = [] };
        var open = Enumerable.Range(1, plans).Select(i => Overview().Plans[0] with { Id = Guid.NewGuid(), Name = $"Sprint {i}", Execution = new PlanExecutionCounts(4, 1, 2, 1, 0) }).ToList();
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((empty with { Plans = open, Specifications = [.. empty.Specifications.Select(s => s with { Scenarios = [.. s.Scenarios.Select(sc => sc with { Priority = "P3" })] })] }, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-plan-open-items]").Should().HaveCount(5));

        var line = cut.FindAll("[data-testid=mto-plan-open-more]");
        if (more == 0) { line.Should().BeEmpty("five plans are all shown"); return; }
        line.Should().ContainSingle().Which.TextContent.Should().StartWith($"og {more} sprintplaner til");
        line[0].QuerySelector("a")!.GetAttribute("href").Should().Be(ManualTestingPresentation.PlanRoute, "the rest is one click away");
    }

    [Fact]
    public void R05_a_long_module_comparison_shows_the_first_eight_and_Vis_alle_reaches_every_module()
    {
        Setup([Summary()], Discovery(3));
        var many = Overview() with
        {
            Specifications = [.. Enumerable.Range(1, 11).Select(i => new OverviewSpecification($"M{i:00}/specs/001-x/spec.md", $"M{i:00}", "001-x", [new($"tss-m{i}", $"m{i}", "US1", "S", 1, "P2", "A")]))],
        };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((many, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings { Visible = new() { ["chart.moduleCoverage"] = true } }, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-widget][data-widget='chart.moduleCoverage']"));

        string Sel(string w) => $"[data-testid=mto-widget][data-widget='{w}']";
        var total = O.Coverage(O.Of(many, new O.Scope(O.Level.Project, null, null)), O.Level.Project).Count;
        cut.FindAll($"{Sel("chart.moduleCoverage")} [data-testid=mto-bar]").Should().HaveCount(8);
        cut.Find($"{Sel("chart.moduleCoverage")} [data-testid=mto-show-all]").TextContent.Should().Be($"Vis alle ({total})");
        cut.Find($"{Sel("chart.moduleCoverage")} [data-testid=mto-show-all]").Click();
        cut.FindAll($"{Sel("chart.moduleCoverage")} [data-testid=mto-bar]").Should().HaveCount(total, "no module becomes unreachable");
        cut.FindAll("[data-testid=mto-row]").Count.Should().BeGreaterThanOrEqualTo(11, "the table always lists every module");
    }

    [Fact]
    public void DEC3_requirements_without_a_scenario_stay_in_the_data_but_are_not_counted_as_scenarios()
    {
        // Decision 2026-11-27: «Scenarioer» and «Dekning» count acceptance scenarios only; requirements without one are a separate column.
        var o = Overview() with
        {
            Specifications = [new OverviewSpecification("M01/specs/001-x/spec.md", "M01", "001-x",
                [new("tss-a", "a", "US1", "S", 1, "P1", "Scenario A"), new("tss-b", "b", "US1", "S", 2, "P1", "Scenario B"),
                 new("req-1", "r", null, null, null, "P1", "FR-001: Krav", RequirementOnly: true), new("req-2", "r", null, null, null, null, "FR-002: Krav", RequirementOnly: true),
                 new("req-3", "r", null, null, null, null, "FR-003: Krav", RequirementOnly: true)])],
            Cases = [],
        };
        var slice = O.Of(o, new O.Scope(O.Level.Project, null, null));
        var row = O.Rows(slice, O.Level.Project).Single(r => r.Key == "M01");
        row.Scenarios.Should().Be(2, "requirements without an acceptance scenario are not scenarios");
        row.Requirements.Should().Be(3, "they are kept and shown as their own figure");
        row.Covered.Should().Be(0);
        O.Coverage(slice, O.Level.Project).Single(c => c.Key == "M01").Info.Should().Be("0 av 2 scenarioer har testtilfeller");
        var drill = O.DrillDown(slice, O.Level.Project, "chart.moduleCoverage", "M01");
        drill!.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(["tss-a", "tss-b"], "the chart's drill opens what the chart counts");

        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((o, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-row][data-key=M01]"));
        cut.Find("[data-testid=mto-row][data-key=M01] [data-testid=mto-row-scenarios]").TextContent.Should().Be("2");
        cut.Find("[data-testid=mto-row][data-key=M01] [data-testid=mto-row-requirements]").TextContent.Should().Be("3");
    }

    [Fact]
    public void R06_the_stylesheet_lifts_the_width_cap_for_Testoversikt_only_and_uses_container_aware_columns()
    {
        var css = File.ReadAllText(Path.Combine(TestPaths.FrontendDirectory, "BirkNext.Web", "wwwroot", "css", "manual-testing.css"));
        css.Should().Contain(".mt.mto-page { max-width: none; container: mto / inline-size; }");
        css.Should().Contain(".mt { max-width: 72rem; }", "other Manual Testing pages keep their reading width");
        css.Should().Contain(".mto-grid.mto-grid-3 > .mto-card { flex: 1 1 22rem; }", "cards fill each row: two cards never leave an empty column").And.Contain("@container mto (max-width: 30rem)");
        css.Should().Contain(".mto-kpis-core { grid-template-columns: repeat(4, minmax(0, 1fr));");
    }

    // ── Testoversikt v2 (2026-11-26) ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void V01_legacy_html_bars_are_gone_and_charts_are_svg_with_axis_values_outside_and_a_text_alternative()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        cut.FindAll(".dd-bars").Should().BeEmpty("no legacy HTML bar widget on Testoversikt");
        var priority = cut.Find("[data-testid=mto-widget][data-widget='chart.priority']");
        priority.QuerySelector("svg.ui-barchart-svg rect.ui-barchart-bar").Should().NotBeNull("2026-12-15: the kit BarChart");
        priority.QuerySelectorAll(".ui-barchart-tick").Should().NotBeEmpty("an x-axis with tick values");
        priority.QuerySelectorAll("[data-testid=mto-bar] [data-testid=mto-bar-value]").Select(v => v.TextContent).Should().OnlyContain(t => t.Length > 0, "values are printed outside the bars");
        priority.QuerySelector("table.ui-visually-hidden caption")!.TextContent.Should().Be("Scenarioer etter prioritet", "a text alternative for screen readers");
        priority.QuerySelectorAll("[data-testid=mto-bar]").Select(r => r.GetAttribute("data-key")).Should().StartWith(["P1", "P2"], "business order, never alphabetical");
    }

    [Fact]
    public void V02_follow_up_rows_show_real_counts_and_open_the_same_drill_down()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-band][data-band=action]"));
        var source = cut.Find("[data-testid=mto-widget][data-widget='chart.sourceChanges']");
        source.QuerySelectorAll("[data-testid=mto-bar]").Should().OnlyContain(r => r.QuerySelector(".mto-action-count")!.TextContent != "0", "only rows with a count");
        var shown = int.Parse(cut.Find("[data-testid=mto-widget][data-widget='chart.sourceChanges'] [data-testid=mto-bar] .mto-action-count").TextContent);
        cut.Find("[data-testid=mto-widget][data-widget='chart.sourceChanges'] [data-testid=mto-bar-open]").Click();
        cut.WaitForAssertion(() => CasesHandedOver().Cases.Should().HaveCount(shown, "the row's count is the handed-over population"));
    }

    [Fact]
    public void V03_plan_cards_show_plan_specific_execution_and_remaining_ACs_never_a_global_result()
    {
        Setup([Summary()], Discovery(3));
        var ov = Overview() with { Plans = [Overview().Plans[0] with { SprintLabel = "Sprint 12", Execution = new PlanExecutionCounts(4, 1, 2, 1, 0) }] };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((ov, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-plan-card]"));
        var card = cut.Find("[data-testid=mto-plan-card]");
        card.TextContent.Should().Contain("Sprint 12");
        var exec = card.QuerySelector("[data-testid=mto-plan-exec]")!;
        (exec.GetAttribute("data-passed"), exec.GetAttribute("data-failed"), exec.GetAttribute("data-notrun")).Should().Be(("2", "1", "1"));
        exec.QuerySelector(".ui-statusbar-track[role=img]")!.GetAttribute("aria-label").Should().Contain("i denne testplanen"); // 2026-12-13: the kit StatusBar
        cut.Find("[data-testid=mto-widget][data-widget='panel.planExecution']").TextContent.Should().Contain("ikke kjørt i «Library – test plan»").And.Contain("1 feilet");
        cut.Find("[data-testid=mto-plan-card] a.mto-plan-name").GetAttribute("href").Should().Be($"{M.PlanRoute}?draft={PlanId}");
    }

    [Fact]
    public void V04_the_module_table_sorts_by_a_column_and_back()
    {
        Setup([Summary()], Discovery(3));
        SetupOverview();
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-row]").Count.Should().Be(3));
        cut.Find("[data-testid=mto-sort][data-col=cases]").Click();
        cut.FindAll("[data-testid=mto-row]").Select(r => r.GetAttribute("data-key")).First().Should().Be("SkoleService", "most test cases first");
        cut.Find("[data-testid=mto-sort][data-col=cases]").Click();
        // Project-level audit (2026-11-27): sorting orders the real modules; the groups outside the modules stay in their own section below.
        cut.FindAll("[data-testid=mto-row][data-outside=false]").Select(r => r.GetAttribute("data-key")).Last().Should().Be("SkoleService");
        cut.FindAll("[data-testid=mto-row]").Select(r => r.GetAttribute("data-outside")).Should().BeInAscendingOrder(StringComparer.Ordinal, "«false» rows before «true» rows");
        cut.Find("[data-testid=mto-sort][data-col=cases]").GetAttribute("aria-pressed").Should().Be("true");
    }

    [Fact]
    public void V05_nice_axis_maximum_and_ticks()
    {
        BirkNext.Ui.BarChart.NiceMax(842).Should().Be(1000);
        BirkNext.Ui.BarChart.NiceMax(325).Should().Be(500);
        BirkNext.Ui.BarChart.NiceMax(7).Should().Be(10);
        BirkNext.Ui.BarChart.NiceMax(0).Should().Be(1);
        BirkNext.Ui.BarChart.Ticks(1000).Should().Equal(0, 250, 500, 750, 1000);
    }

    // ── Custom KPI tiles (2026-11-26) ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One story (US2) with ACs of different types, a requirement without a scenario, the same AC listed twice, and standalone documented
    /// E2E tests of a test specification (no story).</summary>
    private static ManualTestingOverview TileOverview() => Overview() with
    {
        Specifications =
        [
            new(Skole, "SkoleService", "001-skoleservice", [
                new("ac-1", "k2", "US2", "Lock", 1, "P1", "A", ScenarioRequirementType.Functional),
                new("ac-2", "k2", "US2", "Lock", 2, "P1", "B", ScenarioRequirementType.NonFunctional),
                new("ac-3", "k2", "US2", "Lock", 3, "P2", "C", ScenarioRequirementType.Mixed),
                new("ac-4", "k2", "US2", "Lock", 4, "P2", "D", ScenarioRequirementType.Unclassified),
                new("req-1", null, null, null, null, null, "FR-099", RequirementOnly: true)]),
            new(Front, "Frontend", "002-child-search-profile", [new("ac-1", "k2", "US2", "Lock", 1, "P1", "A", ScenarioRequirementType.Functional)]),
            new("SkoleService/docs/Skole – Testspesifikasjon.md", "SkoleService", "Skole – Testspesifikasjon", [
                new("doc-e1", null, null, null, null, null, "TEST-E-01: Full flyt", ScenarioRequirementType.Functional) { Level = ScenarioTestLevel.EndToEnd, LevelDeclared = true, Standalone = true },
                new("doc-e2", null, null, null, null, null, "TEST-E-02: Svartid", ScenarioRequirementType.NonFunctional) { Level = ScenarioTestLevel.EndToEnd, LevelDeclared = true, Standalone = true }]),
        ],
    };

    /// <summary>The former default tile (stated test level «Ende til ende»), saved explicitly by the tile tests since 2026-12-01.</summary>
    private static readonly DashboardKpiTile StatedE2ETile = new(DashboardKpiTiles.DefaultId, "Ende-til-ende-tester", KpiTileDimension.TestLevel, "EndToEnd");

    /// <summary>Settings with that tile saved and the core «Ende-til-ende» card hidden, so a tile test sees tiles only.</summary>
    private static ManualTestingDashboardSettings TileSettings() =>
        new() { Tiles = [StatedE2ETile], Visible = new() { ["metric.e2e"] = false } };

    [Fact]
    public void T01_tiles_count_unique_scenarios_on_one_dimension_never_user_stories_requirements_or_duplicates()
    {
        var project = O.Of(TileOverview(), O.Scope.Project);
        // 2026-12-01: no default tile any more — the core «Ende-til-ende» card replaced it; the stated-level tile is one a person can add.
        DashboardKpiTiles.Defaults.Should().BeEmpty();
        var e2e = StatedE2ETile;
        (e2e.Id, DashboardKpiTiles.DisplayTitle(e2e), e2e.Dimension, e2e.Metric).Should().Be(("tile.e2e", "Ende-til-ende-tester", KpiTileDimension.TestLevel, "EndToEnd"));
        O.TileScenarios(project).Should().HaveCount(7, "source identity is scoped to its specification; same identity in another document is distinct, plus two standalone tests");
        O.TileCount(project, e2e).Should().Be(2, "the documented TEST-E tests; the acceptance scenarios state no level");
        O.TileDeclared(project, e2e).Should().Be(2, "declared by the document, not verified");
        var functional = new DashboardKpiTile("t2", "Funksjonelle", KpiTileDimension.ScenarioType, "Functional");
        var nonFunctional = new DashboardKpiTile("t3", null, KpiTileDimension.ScenarioType, "NonFunctional");
        (O.TileCount(project, functional), O.TileCount(project, nonFunctional)).Should().Be((3, 2), "both source-scoped ac-1 records + doc-e1; ac-2 + doc-e2 — each AC by its OWN type");
        O.TileCount(project, new("t4", null, KpiTileDimension.ScenarioType, "Mixed")).Should().Be(1);
        O.TileCount(project, new("t5", null, KpiTileDimension.ScenarioType, "Unclassified")).Should().Be(1);
        O.TileCount(project, new("t6", null, KpiTileDimension.TestLevel, "Unclassified")).Should().Be(5, "test level is independent of the type and source identities are document-scoped");
        O.TileCount(project, functional with { Title = "Helt annet navn" }).Should().Be(3, "the title never changes the count");
        O.TileCount(O.Of(TileOverview(), new O.Scope(O.Level.Module, "Frontend", null)), functional).Should().Be(1, "the scope changes the count, not the metric");
        O.TileCount(O.Of(TileOverview() with { ScenariosAvailable = false }, O.Scope.Project), e2e).Should().BeNull("unavailable is «—», never an invented 0");
        (O.TileFilter(e2e).TestLevel, O.TileFilter(e2e).ScenarioType, O.TileFilter(nonFunctional).ScenarioType, O.TileFilter(nonFunctional).TestLevel)
            .Should().Be(("EndToEnd", (string?)null, "NonFunctional", (string?)null), "a tile filters on exactly its own dimension");
    }

    [Fact]
    public void T02_tile_settings_are_validated_titles_cleaned_and_ids_stable()
    {
        var list = DashboardKpiTiles.Normalize([
            new("tile.e2e", "  E2E   –  Skolenærvær ", KpiTileDimension.TestLevel, "EndToEnd", Order: 5),
            new("tile.b", "   ", KpiTileDimension.ScenarioType, "NonFunctional", Order: 1),
            new("tile.c", new string('x', 90), KpiTileDimension.TestLevel, "EndToEnd", Order: 9),
        ]);
        list.Select(t => (t.Id, t.Order)).Should().Equal(("tile.b", 0), ("tile.e2e", 1), ("tile.c", 2));
        list[1].Title.Should().Be("E2E – Skolenærvær");
        list[0].Title.Should().BeNull("an empty name falls back to the metric's default");
        DashboardKpiTiles.DisplayTitle(list[0]).Should().Be("Ikke-funksjonelle scenarioer");
        list[2].Title!.Length.Should().Be(DashboardKpiTiles.MaxTitle);
        list.Count(t => t.Dimension == KpiTileDimension.TestLevel && t.Metric == "EndToEnd").Should().Be(2, "two tiles may measure the same metric");
        FluentActions.Invoking(() => DashboardKpiTiles.Normalize([new("a", null, KpiTileDimension.TestLevel, "EndToEnd"), new("a", null, KpiTileDimension.TestLevel, "Component")]))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => DashboardKpiTiles.Normalize([new("a", null, KpiTileDimension.TestLevel, "Functional")])).Should().Throw<ArgumentException>("Functional is a scenario type, not a test level");
        FluentActions.Invoking(() => DashboardKpiTiles.Normalize([new("<b>", null, KpiTileDimension.TestLevel, "EndToEnd")])).Should().Throw<ArgumentException>();
        new ManualTestingDashboardSettings().EffectiveTiles.Should().Equal(DashboardKpiTiles.Defaults);
        new ManualTestingDashboardSettings { Tiles = [] }.EffectiveTiles.Should().BeEmpty("removing every tile is an explicit choice, not «use the defaults»");
    }

    private List<SaveManualTestingDashboardSettingsRequest> SetupTiles(ManualTestingDashboardSettings stored)
    {
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((TileOverview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((stored, (string?)null));
        var requests = new List<SaveManualTestingDashboardSettingsRequest>();
        _plans.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SaveManualTestingDashboardSettingsRequest, CancellationToken>((r, _) => requests.Add(r))
            .ReturnsAsync((SaveManualTestingDashboardSettingsRequest r, CancellationToken _) => (new ManualTestingDashboardSettings
            {
                Visible = r.ResetLayout ? new(r.Visible ?? []) : new(stored.Visible.Concat(r.Visible ?? []).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Last().Value)),
                Tiles = r.ResetLayout && r.Tiles is null ? null : r.Tiles ?? stored.Tiles, KpiOrder = r.ResetLayout && r.KpiOrder is null ? null : r.KpiOrder ?? stored.KpiOrder,
            }, (string?)null));
        return requests;
    }

    private static string[] Row(IRenderedComponent<ManualTesting> cut) => [.. cut.FindAll("[data-testid=mto-kpis] > .mto-kpi-slot").Select(e => e.GetAttribute("data-slot")!)];

    [Fact]
    public void T03_the_normal_view_has_no_tile_menus_and_the_default_tile_shows_its_count_and_meaning()
    {
        SetupTiles(TileSettings());
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-tile]"));
        cut.FindAll("[data-testid=mto-tile-menu]").Should().BeEmpty("customisation is a mode, not a menu on every tile (v5)");
        cut.FindAll("[data-testid=mto-slot-tools]").Should().BeEmpty();
        Row(cut).Should().Equal("metric.scenarios", "metric.testCases", "tile.e2e");
        cut.Find("[data-testid=mto-kpis]").GetAttribute("data-count").Should().Be("3", "three cards share one row (CSS uses the count); approved/ready are in «Testtilfeller»");
        var tile = cut.Find("[data-testid=mto-tile]");
        (tile.GetAttribute("data-tile"), tile.GetAttribute("data-dimension"), tile.GetAttribute("data-metric")).Should().Be(("tile.e2e", "TestLevel", "EndToEnd"));
        cut.Find("[data-testid=mto-tile-title]").TextContent.Should().Be("Ende-til-ende-tester");
        cut.Find("[data-testid=mto-tile-count]").TextContent.Should().Be("2");
        cut.Find("[data-testid=mto-tile-explain]").TextContent.Should().Contain("dokumentert som E2E i kilden – ikke verifisert");
        // FUN-014 (2026-11-27): a tile opens EXACTLY the scenarios it counts (here 2), with what it does and does not count — never a broader
        // level filter in Finn og forstå (which mixed in E2E candidates of the selected module: 8 counted, 11 shown).
        // V12 (2026-11-27): the tile opens Finn og forstå with exactly those 2 scenarios (the same scope, no broader level filter).
        cut.Find("[data-testid=mto-tile-open]").Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing/discover"));
        var filter = HandedOver();
        filter.Identities.Should().HaveCount(2, "a tile hands over exactly what it counts");
        filter.TestLevel.Should().BeNull("never the broader level filter");
    }

    [Fact]
    public void T04_Tilpass_oversikten_is_a_local_draft_mode_cancel_writes_nothing_and_Ferdig_saves_once()
    {
        var requests = SetupTiles(TileSettings());
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-tile]"));
        var before = Services.GetRequiredService<NavigationManager>().Uri;
        cut.Find("[data-testid=mto-customize]").Click();
        Services.GetRequiredService<NavigationManager>().Uri.Should().Be(before, "the mode opens on Testoversikt, not in System Settings");
        cut.Find("[data-testid=mto-custom-state]").TextContent.Should().Be("Ingen endringer");
        cut.FindAll("[data-testid=mto-custom-widget]").Select(w => w.GetAttribute("data-widget")).Should().Contain(["metric.testPlans", "chart.priority"]);

        // Hide a card, move another, add a tile — all in the draft.
        cut.Find("[data-slot='metric.approved'] [data-testid=mto-slot-hide]").Click();
        Row(cut).Should().NotContain("metric.approved");
        cut.Find("[data-slot='metric.ready'] [data-testid=mto-slot-up]").Click();
        Row(cut).Should().Equal("metric.scenarios", "metric.testCases", "metric.ready", "tile.e2e");
        cut.Find("[data-testid=mto-custom-widget][data-widget='metric.testPlans'] input").Change(true);
        cut.Find("[data-testid=mto-custom-tile-add]").Click();
        cut.Find("[data-testid=kte-title]").Input("<b>E2E – Skolenærvær</b>");
        cut.Find("[data-testid=kte-metric]").Change("ScenarioType|Functional");
        cut.Find("[data-testid=kte-save]").Click();
        cut.Find("[data-testid=mto-custom-state]").TextContent.Should().Be("Ulagrede endringer");
        requests.Should().BeEmpty("nothing is written before «Ferdig»");

        cut.Find("[data-testid=mto-custom-cancel]").Click();
        requests.Should().BeEmpty("«Avbryt» writes nothing");
        Row(cut).Should().Equal(["metric.scenarios", "metric.testCases", "tile.e2e"], "back in the normal view: «Godkjente» and «Klar til testing» are figures of «Testtilfeller» (2026-12-04)");
        cut.FindAll("[data-testid=mto-custom]").Should().BeEmpty();

        cut.Find("[data-testid=mto-customize]").Click();
        cut.Find("[data-slot='metric.approved'] [data-testid=mto-slot-hide]").Click();
        cut.Find("[data-slot='tile.e2e'] [data-testid=mto-slot-up]").Click();
        cut.Find("[data-testid=mto-custom-tile-add]").Click();
        cut.Find("[data-testid=kte-title]").Input("<b>E2E – Skolenærvær</b>");
        cut.Find("[data-testid=kte-metric]").Change("ScenarioType|Functional");
        cut.Find("[data-testid=kte-save]").Click();
        cut.Find("[data-testid=mto-custom-save]").Click();

        var sent = requests.Single();
        sent.Visible.Should().Equal(new Dictionary<string, bool> { ["metric.approved"] = false }, "only the switches that changed");
        sent.KpiOrder!.IndexOf("tile.e2e").Should().BeLessThan(sent.KpiOrder.IndexOf("metric.testCases"));
        sent.Tiles!.Should().HaveCount(2).And.Contain(t => t.Title == "<b>E2E – Skolenærvær</b>" && t.Dimension == KpiTileDimension.ScenarioType && t.Metric == "Functional");
        (sent.ResetLayout, sent.ResetToDefaults).Should().Be((false, false));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-custom]").Should().BeEmpty());
        cut.FindAll("[data-testid=mto-tile-title]").Select(e => e.TextContent).Should().Contain("<b>E2E – Skolenærvær</b>", "a name is shown as text, never markup");
        cut.FindAll("[data-testid=mto-tile-title] b").Should().BeEmpty();
        _plans.Verify(x => x.SaveAsync(It.IsAny<Guid>(), It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void T05_restore_defaults_is_confirmed_and_saved_as_a_layout_reset_and_leaving_with_changes_is_stopped()
    {
        var stored = new ManualTestingDashboardSettings
        {
            Visible = new() { ["metric.approved"] = false, ["metric.e2e"] = false }, KpiOrder = ["metric.ready", "metric.scenarios", "ghost.removed", "metric.ready"],
            Tiles = [StatedE2ETile, new("tile.nf", "Ikke-funksjonelle", KpiTileDimension.ScenarioType, "NonFunctional", false, 1)],
        };
        var requests = SetupTiles(stored);
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        Row(cut).Should().Equal(new[] { "metric.scenarios", "metric.testCases", "tile.e2e" }, "an unknown or repeated saved id is ignored, never a crash; hidden cards stay hidden (approved/ready are inside «Testtilfeller»)");

        cut.Find("[data-testid=mto-customize]").Click();
        cut.Find("[data-testid=mto-custom-reset]").Click();
        cut.Find("[data-testid=mto-custom-reset-yes]").Click();
        // 2026-12-01: the default layout has no default tiles (the E2E tile became the core «Ende-til-ende» card), so restoring gives the core cards.
        Row(cut).Should().Equal(new[] { "metric.scenarios", "metric.testCases", "metric.approved", "metric.e2e", "metric.ready" }, "the restored layout is the default: every core card again");
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing/plans");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-custom-leave]"));
        cut.Find("[data-testid=mto-custom-save]").Click();
        requests.Single().ResetLayout.Should().BeTrue();
        requests.Single().ResetToDefaults.Should().BeFalse("the plan-structure setting is not part of the layout");
    }

    [Fact]
    public void T06_the_Testplaner_tab_is_never_a_dead_click_unsaved_layout_changes_ask_once_and_then_go()
    {
        // 2026-11-26 blocker «Unable to click on Testplaner tab»: with unsaved layout changes the click was stopped and only explained inside the panel.
        var requests = SetupTiles(new ManualTestingDashboardSettings());
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        var nav = Services.GetRequiredService<NavigationManager>();

        nav.NavigateTo("manual-testing/plans");   // no customisation: the tab simply works
        cut.WaitForAssertion(() => nav.Uri.Should().EndWith("manual-testing/plans"));
        nav.NavigateTo("manual-testing");
        cut.Render(); // bUnit has no Router: re-render as the Router does on a route change
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-customize]"));

        cut.Find("[data-testid=mto-customize]").Click();
        cut.Find("[data-slot='metric.approved'] [data-testid=mto-slot-hide]").Click();
        nav.NavigateTo("manual-testing/plans");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-custom-leave]"));
        nav.Uri.Should().EndWith("manual-testing", "stopped once, with a visible choice");
        cut.Find("[data-testid=mto-custom-leave-discard]").Click();
        cut.WaitForAssertion(() => nav.Uri.Should().EndWith("manual-testing/plans"));
        requests.Should().BeEmpty("discarding writes nothing");

        nav.NavigateTo("manual-testing");
        cut.Render(); // bUnit has no Router: re-render as the Router does on a route change
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-customize]"));
        cut.Find("[data-testid=mto-customize]").Click();
        cut.Find("[data-slot='metric.approved'] [data-testid=mto-slot-hide]").Click();
        nav.NavigateTo("manual-testing/plans");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-custom-leave-save]"));
        cut.Find("[data-testid=mto-custom-leave-save]").Click();
        cut.WaitForAssertion(() => nav.Uri.Should().EndWith("manual-testing/plans"));
        requests.Should().ContainSingle().Which.Visible.Should().ContainKey("metric.approved");
    }

    // ── Testoversikt v3 P0: data correctness (2026-11-26) ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void D01_priority_buckets_reconcile_with_the_scenario_count_including_P4_to_P7()
    {
        // M2LB states P4–P7 on 7 stories; before, their scenarios were in «Scenarioforslag» but in no priority bar (1 218 vs 1 175).
        var o = Overview() with
        {
            Specifications =
            [
                new(Skole, "SkoleService", "001-skoleservice", [new("a", "k1", "US1", "R", 1, "P1", "A"), new("b", "k2", "US2", "R", 1, "P4", "B"), new("c", "k3", "US3", "R", 1, "P7", "C"),
                    new("d", "k4", "US4", "R", 1, null, "D"), new("e", "k5", "US5", "R", 1, "P2", "E")]),
            ],
        };
        var slice = O.Of(o, O.Scope.Project);
        var bars = O.Priority(slice);
        bars.Select(b => b.Key).Should().Equal("P1", "P2", "P3", O.OtherPriorities, "Ikke prioritert"); // P3 shown as 0 (2026-12-02); P4–P7 one row (2026-12-07)
        bars.Single(b => b.Key == O.OtherPriorities).Label.Should().Be("Annen prioritet (P4–P7)");
        bars.Sum(b => b.Value).Should().Be(O.Compute(slice, o.Plans).Scenarios, "mutually exclusive buckets add up to the same population as the KPI");
        O.Gaps(slice).Sum(b => b.Value).Should().Be(5 - O.Compute(slice, o.Plans).Covered!.Value);
        O.DrillDown(slice, O.Level.Project, "chart.priority", O.OtherPriorities)!.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(["b", "c"], "the merged row opens exactly its scenarios");
        O.DrillDown(slice, O.Level.Project, "chart.priority", "P4")!.Scenarios.Select(d => d.Scenario.Identity).Should().Equal(["b"], "a single priority still opens");
    }

    [Fact]
    public void D02_shares_never_show_0_percent_for_a_non_zero_count_and_never_100_percent_while_something_is_missing()
    {
        O.Share(6, 1218).Should().Be("0,5 %");
        O.Share(1, 5000).Should().Be("0,1 %");
        O.Share(0, 1218).Should().Be("0 %");
        O.Share(0, 0).Should().Be("—", "no share of nothing: a population without scenarios has no coverage (2026-12-03)");
        O.Share(1217, 1218).Should().Be("99,9 %");
        O.Share(1218, 1218).Should().Be("100 %");
        O.Share(50, 200).Should().Be("25 %");
        var slice = O.Of(Overview(), new O.Scope(O.Level.Project, null, null));
        O.Coverage(slice, O.Level.Project).Should().OnlyContain(b => b.ValueText != null && b.ValueText.EndsWith(" %"));
    }

    [Fact]
    public void D03_a_plan_card_tells_an_older_server_from_an_empty_plan_and_shows_its_structure()
    {
        Setup([Summary()], Discovery(3));
        var ov = Overview() with
        {
            Plans =
            [
                new(PlanId, "Med scenarioer", 7, 2, 5, 1, ["SkoleService"], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(4, 2, 1, 1, 0), Suites = 3, PlannedOnly = 1 },
                new(Guid.NewGuid(), "Eldre server", 3, 0, 3, 0, ["SkoleService"], DateTimeOffset.UtcNow.AddDays(-1)),
                new(Guid.NewGuid(), "Tom plan", 0, 0, 0, 0, [], DateTimeOffset.UtcNow.AddDays(-2)) { Execution = new PlanExecutionCounts(0, 0, 0, 0, 0), Suites = 0, PlannedOnly = 0 },
            ],
        };
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((ov, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-plan-card]").Should().HaveCount(3));
        var cards = cut.FindAll("[data-testid=mto-plan-card]");
        cards[0].QuerySelector("[data-testid=mto-plan-structure]")!.TextContent.Should().Be("3 testgrupper · 4 planlagte scenarioer (1 uten testtilfelle)", "the case count is on the preparation line already");
        cards[0].QuerySelector("[data-testid=mto-plan-no-exec]").Should().BeNull();
        cards[1].QuerySelector("[data-testid=mto-plan-no-exec]")!.GetAttribute("data-reason").Should().Be("unavailable", "missing counts are not an empty plan");
        cards[2].QuerySelector("[data-testid=mto-plan-no-exec]")!.GetAttribute("data-reason").Should().Be("empty");
        cut.FindAll("[data-testid=mto-plan-exec]").Single().GetAttribute("data-passed").Should().Be("1", "execution comes only from the plan's recorded events");
    }

    // ── UX-107–111 (2026-11-27): the P1 follow-up workspace and readiness cards ──

    /// <summary>260 P1 acceptance scenarios over six specifications (four modules and the project level), one covered, with readiness states.</summary>
    private static ManualTestingOverview LargeOverview()
    {
        var specs = new[] { ("Alpha/specs/001-a/spec.md", "Alpha"), ("Alpha/specs/002-b/spec.md", "Alpha"), ("Beta/specs/001-c/spec.md", "Beta"),
            ("Gamma/specs/001-d/spec.md", "Gamma"), ("Delta/specs/001-e/spec.md", "Delta"), ("specs/001-platform/spec.md", "Prosjektnivå") };
        var n = 0;
        return new()
        {
            ProjectKey = "library", ScenariosAvailable = true,
            Specifications = [.. specs.Select((sp, i) => new OverviewSpecification(sp.Item1, sp.Item2, sp.Item1.Split('/')[^2],
                [.. Enumerable.Range(1, i == 0 ? 60 : 40).Select(k => new OverviewScenario($"tss-{i}-{k}", $"k{i}", $"US{k % 7 + 1}", "Story", k, "P1", $"Scenario {++n} i {sp.Item2}")
                    { Preparation = k % 10 == 0 ? BirkNext.TestPlanning.PreparationStatus.NeedsPreparation : BirkNext.TestPlanning.PreparationStatus.NeedsAssessment })]))],
            Cases = [new OverviewCase { PlanId = PlanId, CaseId = "c1", Title = "x", SpecificationPath = specs[0].Item1, Module = "Alpha", ScenarioIdentity = "tss-0-1", StoryKey = "k0", Priority = "P1" }],
            Plans = [new(PlanId, "Library – test plan", 7, 2, 1, 0, ["Alpha"], DateTimeOffset.UtcNow)],
        };
    }

    private IRenderedComponent<ManualTesting> OpenLarge()
    {
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((LargeOverview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-attention-open]"));
        return cut;
    }

    /// <summary>The Finn og forstå filter Testoversikt handed over (the last one written for the project).</summary>
    private ScenarioBrowserPresentation.Filter HandedOver()
    {
        var written = JSInterop.Invocations.Where(i => i.Identifier == "sessionStorage.setItem" && (string)i.Arguments[0]! == TabDraftStore.DiscoverFilterKey("library")).Last();
        return System.Text.Json.JsonSerializer.Deserialize<ScenarioBrowserPresentation.Filter>((string)written.Arguments[1]!)!;
    }

    /// <summary>Independent expectation from the fixture's own construction (never the presentation's aggregation).</summary>
    private static IEnumerable<OverviewScenario> LargeScenarios(Func<OverviewScenario, bool> where) =>
        LargeOverview().Specifications.SelectMany(s => s.Scenarios).Where(where);

    [Fact]
    public void UX107_the_P1_follow_up_opens_Finn_og_forsta_with_exactly_the_counted_scenarios_and_no_inline_list()
    {
        var cut = OpenLarge();
        // 2026-12-15 (kit «Trenger oppmerksomhet»): the count is the item's title, the action names where it opens.
        var item = cut.FindAll("[data-testid=mto-attention-item]").Single(b => b.TextContent.Contains("P1-scenario"));
        item.TextContent.Should().Contain("259 P1-scenarioer uten testtilfelle", "260 P1 scenarios, one has a case");
        var line = item.QuerySelector("[data-testid=mto-attention-open]")!;
        line.TextContent.Should().Contain("Finn og forstå");
        line.Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing/discover"));
        var filter = HandedOver();
        var expected = LargeScenarios(x => x.Priority == "P1" && x.Identity != "tss-0-1").Select(x => x.Identity).ToList();
        filter.Identities.Should().BeEquivalentTo(expected, "the destination gets exactly the 259 counted identities — not a broader filter");
        filter.Priority.Should().Be("P1");
        filter.Queue.Should().BeNull("no work queue hides a scenario of the selection");
        cut.FindAll("[data-testid=mto-drill]").Should().BeEmpty("V12: no inline list of hundreds of scenarios on Testoversikt");
    }

    [Fact]
    public void UX107_a_chart_list_keeps_search_and_filters_over_the_whole_population()
    {
        // The P1 follow-up line navigates (V12); the chart's own list (P1 bar) keeps its compact search and filters.
        var cut = OpenLarge();
        cut.Find("[data-widget='chart.priority'] [data-testid=mto-bar][data-key=P1] [data-testid=mto-bar-open]").Click();
        cut.Find("[data-testid=mto-follow-search]").Input("Scenario 259");
        cut.Find("[data-testid=mto-follow-count]").TextContent.Should().Be("Viser 1 av 260 scenarioer i 1 gruppe");
        cut.Find("[data-testid=mto-follow-search]").Input("");
        cut.Find("[data-testid=mto-follow-module]").Change("Alpha");
        cut.Find("[data-testid=mto-follow-count]").TextContent.Should().Be("Viser 100 av 260 scenarioer i 2 grupper");
        cut.FindAll("[data-testid=mto-follow-spec] option").Should().HaveCount(3, "«Alle» and Alpha's two specifications");
        cut.Find("[data-testid=mto-follow-spec]").Change("Alpha/specs/002-b/spec.md");
        cut.Find("[data-testid=mto-follow-count]").TextContent.Should().Be("Viser 40 av 260 scenarioer i 1 gruppe");
        cut.Find("[data-testid=mto-follow-reset]").Click();
        cut.Find("[data-testid=mto-follow-count]").TextContent.Should().Be("Viser 260 av 260 scenarioer i 6 grupper");
        cut.FindAll("[data-testid=mto-drill-group]").Should().Contain(g => g.GetAttribute("data-spec") == "specs/001-platform/spec.md");
    }

    [Fact]
    public void UX109_readiness_cards_name_each_state_and_open_exactly_that_population_in_Finn_og_forsta()
    {
        var cut = OpenLarge();
        var cards = cut.FindAll("[data-testid=mto-readiness]");
        cards.Select(c => c.GetAttribute("data-key")).Should().Equal("NeedsPreparation", "NeedsAssessment");
        var prep = int.Parse(cut.Find("[data-testid=mto-readiness][data-key=NeedsPreparation] [data-testid=mto-readiness-count]").TextContent);
        var assess = int.Parse(cut.Find("[data-testid=mto-readiness][data-key=NeedsAssessment] [data-testid=mto-readiness-count]").TextContent);
        (prep + assess).Should().Be(260);
        var start = cut.Find("[data-testid=mto-readiness][data-key=NeedsAssessment] [data-testid=mto-readiness-open]");
        start.TextContent.Should().Be("Start vurdering");
        start.GetAttribute("data-destination").Should().Be("discover", "the assessment is done in Finn og forstå's «Klargjøring», not in an inline list");
        start.Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing/discover"));
        var filter = HandedOver();
        filter.Identities.Should().BeEquivalentTo(LargeScenarios(x => x.Preparation == BirkNext.TestPlanning.PreparationStatus.NeedsAssessment).Select(x => x.Identity));
        filter.Identities!.Should().HaveCount(assess, "the card's count is the destination's population");
        filter.Priority.Should().BeNull("readiness is not about priority");
        cut.FindAll("[data-testid=mto-drill]").Should().BeEmpty();
    }

    [Fact]
    public void UX107_a_saved_P1_follow_up_list_is_not_reopened_inline()
    {
        // A tab saved before V12 may still name the P1 follow-up as its open list: it is not rendered inline any more.
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((LargeOverview(), (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        JSInterop.Setup<string?>("sessionStorage.getItem", TabDraftStore.OverviewFollowUpKey("library")).SetResult(
            "{\"Chart\":\"panel.p1Attention\",\"Key\":\"p1-uncovered\",\"Filter\":{\"Query\":\"\",\"Module\":\"Beta\",\"Specification\":null},\"Toggled\":[\"Beta/specs/001-c/spec.md\"]}");
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-attention-open]"));
        cut.FindAll("[data-testid=mto-drill]").Should().BeEmpty();
    }

}
