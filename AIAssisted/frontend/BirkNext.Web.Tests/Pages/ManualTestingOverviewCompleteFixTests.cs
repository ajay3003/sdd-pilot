using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Testoversikt complete fix (2026-12-02). The fixture has the SHAPE of M2LB → SkoleService (independently read from the archive's
/// SkoleService/specs/001-skoleservice/spec.md: user stories 1–3 P1 with 11+8+6 acceptance scenarios, 4–7 P2 with 5+9+10+12, 8 P3 with 4; 65 FR
/// requirements of which 62 are named by no acceptance scenario; plus a «docs» document with 4 requirements and no scenario). Every expected value
/// below is written from that construction (counts per list), never computed by the presentation under test.
/// </summary>
public sealed partial class ManualTestingWorkspaceTests
{
    private const string SkoleSpec = "SkoleService/specs/001-skoleservice/spec.md", SkoleDocs = "SkoleService/docs/requirements.md";

    /// <summary>The M2LB SkoleService shape: (story, priority, acceptance scenarios) as stated in the source.</summary>
    private static readonly (int Story, string Priority, int Scenarios)[] SkoleStories =
        [(1, "P1", 11), (2, "P1", 8), (3, "P1", 6), (4, "P2", 5), (5, "P2", 9), (6, "P2", 10), (7, "P2", 12), (8, "P3", 4)];

    private static List<OverviewScenario> SkoleAcceptance() =>
        [.. SkoleStories.SelectMany(s => Enumerable.Range(1, s.Scenarios).Select(n =>
            new OverviewScenario($"ac-{s.Story}-{n}", $"k{s.Story}", $"US{s.Story}", $"Story {s.Story}", n, s.Priority, $"US{s.Story} AC {n}")
            { Preparation = PreparationStatus.NeedsAssessment }))];

    private static List<OverviewScenario> Requirements(string prefix, int count) =>
        [.. Enumerable.Range(1, count).Select(n => new OverviewScenario($"{prefix}-{n}", null, null, null, null, null, $"FR-{n:000}: requirement", RequirementOnly: true))];

    private static ManualTestingOverview SkoleShape(IReadOnlyList<OverviewCase>? cases = null, IEnumerable<OverviewScenario>? extra = null) => new()
    {
        ProjectKey = "library", ScenariosAvailable = true,
        Specifications =
        [
            new(SkoleSpec, "SkoleService", "001-skoleservice", [.. SkoleAcceptance(), .. Requirements("req", 62), .. extra ?? []]),
            new(SkoleDocs, "SkoleService", "docs", Requirements("doc", 4)),
        ],
        Cases = [.. cases ?? []],
        Plans = cases is { Count: > 0 } ? [new(PlanId, "Plan", cases.Count, 0, cases.Count, 0, ["SkoleService"], DateTimeOffset.UtcNow)] : [],
    };

    private IRenderedComponent<ManualTesting> OpenWith(ManualTestingOverview o)
    {
        Setup([Summary()], Discovery(3));
        _plans.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((o, (string?)null));
        _plans.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        return cut;
    }

    private static int Part(IRenderedComponent<ManualTesting> cut, string key) =>
        int.Parse(cut.Find($"[data-testid=mto-basis-part][data-key={key}]").GetAttribute("data-value")!);

    [Fact]
    public void TF01_Testgrunnlag_splits_131_suggestions_into_65_acceptance_scenarios_and_66_requirements_without_a_scenario()
    {
        var cut = OpenWith(SkoleShape());

        var card = cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios']");
        card.TextContent.Should().Contain("Testgrunnlag");
        card.QuerySelector("[data-testid=mto-basis-link]")!.GetAttribute("href").Should().Contain("manual-testing/discover", "the card title keeps the old card link to Finn og forstå");
        cut.Find("[data-testid=mto-basis-total]").TextContent.Should().Be("131", "65 + 62 + 4 suggestions in the scope");
        Part(cut, "acceptance").Should().Be(11 + 8 + 6 + 5 + 9 + 10 + 12 + 4);
        Part(cut, "requirements").Should().Be(62 + 4);
        cut.FindAll("[data-testid=mto-basis-part][data-key=documented]").Should().BeEmpty("no documented tests in the scope: the unit is not shown as a 0");
        cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios'] [data-testid=mto-meter]").GetAttribute("aria-label")
            .Should().StartWith("0 av 65 scenarioer har testtilfelle", "the bar is over the scenarios, never over the 131 suggestions");
    }

    [Fact]
    public void TF02_priority_groups_are_mutually_exclusive_add_up_to_the_acceptance_scenarios_and_leave_requirements_out()
    {
        var slice = O.Of(SkoleShape(), O.Scope.Project);

        var bars = O.Priority(slice);
        bars.Select(b => (b.Key, b.Value)).Should().Equal(("P1", 25), ("P2", 36), ("P3", 4), ("Ikke prioritert", 0));
        bars.Select(b => b.Label).Should().Equal("P1 — Høy", "P2 — Middels", "P3 — Lav", "Ikke prioritert");
        bars.Sum(b => b.Value).Should().Be(65, "the 66 requirements without a scenario have no priority and are not «Ikke prioritert» scenarios");
        O.DrillDown(slice, O.Level.Project, "chart.priority", "Ikke prioritert")!.Scenarios.Should().BeEmpty();
        O.DrillDown(slice, O.Level.Project, "chart.priority", "P3")!.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(["ac-8-1", "ac-8-2", "ac-8-3", "ac-8-4"]);
    }

    [Fact]
    public void TF03_a_scenario_without_a_priority_is_its_own_group_never_P3_and_another_stated_priority_is_kept()
    {
        var extra = new[]
        {
            new OverviewScenario("np-1", "k9", "US9", "No priority", 1, null, "US9 AC 1"),
            new OverviewScenario("np-2", "k9", "US9", "No priority", 2, null, "US9 AC 2"),
            new OverviewScenario("p5-1", "k10", "US10", "Low", 1, "P5", "US10 AC 1"),
        };
        var slice = O.Of(SkoleShape(extra: extra), O.Scope.Project);

        var bars = O.Priority(slice);
        bars.Select(b => (b.Key, b.Value)).Should().Equal(("P1", 25), ("P2", 36), ("P3", 4), ("P5", 1), ("Ikke prioritert", 2));
        bars.Single(b => b.Key == "P5").Label.Should().Be("P5 — annen prioritet");
        bars.Sum(b => b.Value).Should().Be(65 + 3);
        O.DrillDown(slice, O.Level.Project, "chart.priority", "Ikke prioritert")!.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(["np-1", "np-2"]);
        O.BasisOf(slice).Eligible.Should().Be(68);
    }

    [Fact]
    public void TF04_each_Testgrunnlag_unit_opens_Finn_og_forsta_with_exactly_its_identities()
    {
        var cut = OpenWith(SkoleShape());

        cut.Find("[data-testid=mto-basis-part][data-key=requirements] [data-testid=mto-basis-open]").Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing/discover"));
        HandedOver().Identities.Should().BeEquivalentTo([.. Enumerable.Range(1, 62).Select(n => $"req-{n}"), .. Enumerable.Range(1, 4).Select(n => $"doc-{n}")]);

        HandedOver().Priority.Should().BeNull("the unit is not about one priority");

        // The other units hand over the records of the same rule (the button calls the same drill-down).
        var slice = O.Of(SkoleShape(), O.Scope.Project);
        O.DrillDown(slice, O.Level.Project, "basis", "acceptance")!.Scenarios.Select(d => d.Scenario.Identity).Should()
            .BeEquivalentTo(SkoleStories.SelectMany(s => Enumerable.Range(1, s.Scenarios).Select(n => $"ac-{s.Story}-{n}")));
        O.DrillDown(slice, O.Level.Project, "basis", "documented")!.Scenarios.Should().BeEmpty();
    }

    [Fact]
    public void TF05_scenarios_needing_review_are_named_so_and_count_the_acceptance_scenarios_not_yet_assessed()
    {
        var cut = OpenWith(SkoleShape());

        var item = cut.Find("[data-testid=mto-readiness][data-key=NeedsAssessment]");
        item.TextContent.Should().Contain("Scenarioer som trenger gjennomgang").And.Contain("ikke vurdert ennå");
        item.QuerySelector("[data-testid=mto-readiness-count]")!.TextContent.Should().Be("65", "every acceptance scenario, no preparation stored; requirements have no readiness");
        item.QuerySelector("[data-testid=mto-readiness-open]")!.TextContent.Should().Be("Start vurdering");
    }

    [Fact]
    public void TF06_missing_cases_are_truly_absent_cases_counted_once_per_scenario_over_several_plans()
    {
        var other = Guid.Parse("55555555-5555-5555-5555-555555555555");
        OverviewCase Case(Guid plan, string id, string identity) => new()
        {
            PlanId = plan, CaseId = id, Title = id, SpecificationPath = SkoleSpec, Module = "SkoleService", ScenarioIdentity = identity, Priority = "P1",
        };
        // ac-1-1 has cases in two active plans (one covered scenario); ac-1-2 has one case. The overview holds active-plan cases only (archived and
        // excluded are left out by the server), so a scenario whose only case is in an archived plan is simply not covered here.
        var o = SkoleShape([Case(PlanId, "c1", "ac-1-1"), Case(other, "c2", "ac-1-1"), Case(PlanId, "c3", "ac-1-2")]);
        var slice = O.Of(o, O.Scope.Project);

        O.BasisOf(slice).EligibleCovered.Should().Be(2);
        O.Gaps(slice).Select(b => (b.Key, b.Value)).Should().Equal(("P1", 23), ("P2", 36), ("P3", 4), ("Ikke prioritert", 0));
        O.P1Attention(slice).Single(a => a.Key == "p1-uncovered").Text.Should().Be("23 P1-scenarioer uten testtilfelle");
    }

    [Fact]
    public void TF07_the_P1_follow_up_list_leaves_requirements_out_like_its_count()
    {
        // A requirement-only suggestion that carries a story priority (possible when a story names it): before, the list showed it, the count did not.
        var withP1Requirement = new OverviewScenario("req-p1", "k1", "US1", "Story 1", null, "P1", "FR-099: requirement", RequirementOnly: true);
        var slice = O.Of(SkoleShape(extra: [withP1Requirement]), O.Scope.Project);

        var drill = O.DrillDown(slice, O.Level.Project, "panel.p1Attention", "p1-uncovered")!;
        drill.Scenarios.Should().HaveCount(25);
        drill.Scenarios.Should().NotContain(d => d.Scenario.Identity == "req-p1");
        O.P1Attention(slice).Single(a => a.Key == "p1-uncovered").Text.Should().StartWith("25 ");
    }

    [Fact]
    public void TF08_the_E2E_card_says_what_E2E_is_and_which_scope_its_figures_are_for()
    {
        var cut = OpenWith(SkoleShape());

        var card = cut.Find("[data-testid=mto-kpi][data-widget='metric.e2e']");
        card.TextContent.Should().Contain("Manuell ende-til-ende-testing (E2E)");
        cut.Find("[data-testid=mto-e2e-what]").TextContent.Should().Be("Tester en sammenhengende forretningsprosess fra start til forventet resultat.");
        cut.Find("[data-testid=mto-e2e-scope]").TextContent.Should().Be("Valgt utvalg: Alle moduler");
    }

    [Fact]
    public void TF08b_the_E2E_card_keeps_its_details_behind_Se_detaljer_collapsed_by_default()
    {
        var cut = OpenWith(SkoleShape());

        var details = cut.Find("[data-testid=mto-kpi][data-widget='metric.e2e'] [data-testid=mto-e2e-details]");
        details.HasAttribute("open").Should().BeFalse("collapsed by default, so the card does not make the whole key-figure row tall");
        cut.Find("[data-testid=mto-e2e-more]").TextContent.Should().Be("Se detaljer");
        details.QuerySelector("[data-testid=mto-e2e-scope]").Should().NotBeNull("the scope and the scenario lines are inside");
        details.QuerySelector("[data-testid=mto-e2e-scenarios]").Should().NotBeNull();
        cut.Find("[data-testid=mto-e2e] > .mto-e2e-figure.is-big").Should().NotBeNull("the flow count stays visible");
    }

    [Fact]
    public void TF09_the_case_card_shows_ready_needing_clarification_and_executed_from_the_stored_cases()
    {
        OverviewCase Case(string id, bool ready, TestCaseReviewState review, ScenarioExecutionStatus? run) => new()
        {
            PlanId = PlanId, CaseId = id, Title = id, SpecificationPath = SkoleSpec, Module = "SkoleService", ScenarioIdentity = "ac-1-1", Ready = ready, Review = review, Execution = run,
        };
        var cut = OpenWith(SkoleShape([Case("a", true, TestCaseReviewState.Accepted, ScenarioExecutionStatus.Passed), Case("b", false, TestCaseReviewState.NeedsClarification, null),
            Case("c", true, TestCaseReviewState.Generated, ScenarioExecutionStatus.Failed), Case("d", false, TestCaseReviewState.Generated, ScenarioExecutionStatus.NotRun)]));

        cut.Find("[data-testid=mto-cases-ready]").GetAttribute("data-value").Should().Be("2");
        cut.Find("[data-testid=mto-cases-clarify]").GetAttribute("data-value").Should().Be("1");
        cut.Find("[data-testid=mto-cases-executed]").GetAttribute("data-value").Should().Be("2", "passed and failed are executed; not run is not");
    }

    [Fact]
    public void TF10_the_specification_table_starts_with_a_summary_and_keeps_requirements_apart_from_scenarios()
    {
        // Module level (SkoleService): one row per specification document — «docs» is its own document with requirements and no scenario.
        var module = O.Rows(O.Of(SkoleShape(), new O.Scope(O.Level.Module, "SkoleService", null)), O.Level.Module).ToDictionary(r => r.Key);
        (module[SkoleSpec].Label, module[SkoleSpec].Scenarios, module[SkoleSpec].Requirements).Should().Be(("001-skoleservice", 65, 62));
        (module[SkoleDocs].Label, module[SkoleDocs].Scenarios, module[SkoleDocs].Requirements).Should().Be(("docs/requirements.md", 0, 4), "a documentation source by its path (2026-12-03, TF14)");

        var cut = OpenWith(SkoleShape());
        var row = cut.Find("[data-testid=mto-row][data-key=SkoleService]");
        row.QuerySelector("[data-testid=mto-row-scenarios]")!.TextContent.Should().Be("65");
        row.QuerySelector("[data-testid=mto-row-requirements]")!.TextContent.Should().Be("66");
        cut.Find("[data-testid=mto-table-summary]").TextContent.Should().Contain("1 rad ").And.Contain("65 scenarioer").And.Contain("66 krav uten scenario");
        cut.Find("[data-testid=mto-table-details]").HasAttribute("open").Should().BeTrue("one row: shown");
    }

    [Fact]
    public void TF11_no_stored_specification_shows_a_dash_and_no_bar_never_a_zero()
    {
        var cut = OpenWith(SkoleShape() with { ScenariosAvailable = false });

        var card = cut.Find("[data-testid=mto-kpi][data-widget='metric.scenarios']");
        card.QuerySelector(".mto-kpi-v")!.TextContent.Should().Be("—");
        card.QuerySelectorAll("[data-testid=mto-meter]").Should().BeEmpty();
        card.QuerySelectorAll("[data-testid=mto-basis-part]").Should().BeEmpty();
    }

    // ── 2026-12-03: Testoversikt correction (M2LB → SkoleService screenshot; values re-measured by TestoversiktSkoleServiceOracleTests) ──

    [Fact]
    public void TF13_the_next_step_names_acceptance_scenarios_and_says_requirements_without_a_scenario_apart()
    {
        var cut = OpenWith(SkoleShape());

        var text = cut.Find("[data-testid=mto-next-text]").TextContent;
        text.Should().StartWith("65 akseptansescenarioer er funnet. Ingen har testtilfeller i det valgte utvalget. I tillegg finnes 66 krav uten scenario.");
        text.Should().NotContain("131", "the 66 requirements without a scenario are not scenarios without test cases");
        cut.Find("[data-testid=mto-next]").GetAttribute("data-step").Should().Be("Discover");
    }

    [Fact]
    public void TF14_a_documentation_source_is_its_own_group_keeps_its_requirements_and_has_no_coverage_share()
    {
        var slice = O.Of(SkoleShape(), new O.Scope(O.Level.Module, "SkoleService", null));
        var rows = O.Rows(slice, O.Level.Module).ToDictionary(r => r.Key);
        (rows[SkoleSpec].Documentation, rows[SkoleSpec].Label).Should().Be((false, "001-skoleservice"), "a Spec Kit feature specification");
        (rows[SkoleDocs].Documentation, rows[SkoleDocs].Label, rows[SkoleDocs].Requirements).Should().Be((true, "docs/requirements.md", 4), "path, not a bare «docs»");
        rows.Values.Sum(r => r.Requirements).Should().Be(66, "regrouping never changes the count");
        O.IsDocumentationSource(SkoleSpec, 0).Should().BeFalse("a feature specification is a specification even before it has scenarios");
        O.IsDocumentationSource(SkoleDocs, 1).Should().BeFalse("a document with scenarios is never moved aside");
        O.IsDocumentationSource("Library/openspec/specs/loans/spec.md", 0).Should().BeFalse();

        var cut = OpenWith(SkoleShape());
        cut.Find("[data-testid=mto-row][data-key=SkoleService] [data-testid=mto-row-share]").TextContent.Should().Be("0 av 65");
    }

    [Fact]
    public void TF15_without_any_case_the_gaps_chart_says_so_once_instead_of_repeating_the_priority_bars()
    {
        var cut = OpenWith(SkoleShape());

        var gaps = cut.Find("[data-testid=mto-widget][data-widget='chart.coverageGaps']");
        gaps.QuerySelectorAll("[data-testid=mto-bar]").Should().BeEmpty();
        gaps.TextContent.Should().Contain("Ingen av de 65 scenarioene har testtilfelle ennå");
        O.Priority(O.Of(SkoleShape(), O.Scope.Project)).Single(b => b.Key == "P1").Info.Should().EndWith("0 av 25 har testtilfelle");

        // With one covered scenario the gaps chart shows what is still missing (its own population).
        OverviewCase one = new() { PlanId = PlanId, CaseId = "c1", Title = "c1", SpecificationPath = SkoleSpec, Module = "SkoleService", ScenarioIdentity = "ac-1-1", Priority = "P1" };
        var slice = O.Of(SkoleShape([one]), O.Scope.Project);
        O.Gaps(slice).Single(b => b.Key == "P1").Value.Should().Be(24);
        O.Priority(slice).Single(b => b.Key == "P1").Info.Should().EndWith("1 av 25 har testtilfelle");
    }

    [Fact]
    public void TF16_the_page_says_which_population_its_figures_are_for()
    {
        var cut = OpenWith(SkoleShape());

        cut.Find("[data-testid=mto-scope-line]").TextContent.Should().Contain("Tallene gjelder valgt utvalg: Alle moduler").And.Contain("hele prosjektet");
    }

    /// <summary>
    /// 2026-12-03 (§17/§18): a table count opens exactly the records it counts — the row's acceptance scenarios, its requirements without a scenario,
    /// and a documentation source's four records — and the table toggle says what it shows. Expected identities are built from the fixture.
    /// </summary>
    [Fact]
    public void TF17_a_table_count_opens_exactly_its_records_and_the_toggle_says_what_it_shows()
    {
        var acceptance = SkoleStories.SelectMany(s => Enumerable.Range(1, s.Scenarios).Select(n => $"ac-{s.Story}-{n}")).ToList();
        var cut = OpenWith(SkoleShape());
        cut.Find("[data-testid=mto-table-toggle]").TextContent.Trim().Should().Be("Vis tabellen (1 rad)");

        cut.Find("[data-testid=mto-row][data-key=SkoleService] [data-testid=mto-row-requirements] [data-testid=mto-row-count-open]").Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("manual-testing/discover"));
        HandedOver().Identities.Should().BeEquivalentTo([.. Enumerable.Range(1, 62).Select(n => $"req-{n}"), .. Enumerable.Range(1, 4).Select(n => $"doc-{n}")]);

        var module = O.Of(SkoleShape(), new O.Scope(O.Level.Module, "SkoleService", null));
        O.DrillDown(module, O.Level.Module, "row.scenarios", SkoleSpec)!.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(acceptance);
        O.DrillDown(module, O.Level.Module, "row.requirements", SkoleSpec)!.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(Enumerable.Range(1, 62).Select(n => $"req-{n}"));
        var docs = O.DrillDown(module, O.Level.Module, "row.requirements", SkoleDocs)!;
        docs.Scenarios.Select(d => d.Scenario.Identity).Should().BeEquivalentTo(Enumerable.Range(1, 4).Select(n => $"doc-{n}"), "the documentation source's records stay reachable");
        docs.Title.Should().Be("docs/requirements.md: krav uten scenario");
        O.DrillDown(module, O.Level.Module, "row.scenarios", SkoleDocs)!.Scenarios.Should().BeEmpty();
        var project = O.Of(SkoleShape(), O.Scope.Project);
        O.DrillDown(project, O.Level.Project, "row.scenarios", "SkoleService")!.Scenarios.Count.Should().Be(O.Rows(project, O.Level.Project).Single().Scenarios, "the list has as many records as the cell");
    }

    [Fact]
    public void TF12_a_large_population_keeps_full_counts_beyond_2000_and_collapses_the_table()
    {
        // 30 specifications × 100 acceptance scenarios (3 000) + 10 requirements each: every count is the full server population.
        var specs = Enumerable.Range(1, 30).Select(i => new OverviewSpecification($"M{i:00}/specs/001-m/spec.md", $"M{i:00}", "001-m",
            [.. Enumerable.Range(1, 100).Select(n => new OverviewScenario($"s{i}-{n}", $"k{i}", "US1", "S", n, n % 4 == 0 ? null : $"P{n % 4}", $"S{n}")),
             .. Enumerable.Range(1, 10).Select(n => new OverviewScenario($"r{i}-{n}", null, null, null, null, null, $"FR-{n}", RequirementOnly: true))])).ToList();
        var slice = O.Of(new ManualTestingOverview { ProjectKey = "library", ScenariosAvailable = true, Specifications = specs }, O.Scope.Project);

        var basis = O.BasisOf(slice);
        (basis.Total, basis.Acceptance, basis.RequirementOnly).Should().Be((3300, 3000, 300));
        O.Priority(slice).Select(b => (b.Key, b.Value)).Should().Equal(("P1", 750), ("P2", 750), ("P3", 750), ("Ikke prioritert", 750));

        var cut = OpenWith(new ManualTestingOverview { ProjectKey = "library", ScenariosAvailable = true, Specifications = specs });
        cut.Find("[data-testid=mto-basis-total]").TextContent.Should().Be(3300.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("nb-NO")));
        cut.Find("[data-testid=mto-table-details]").HasAttribute("open").Should().BeFalse("30 module rows are collapsed behind the summary");
    }
}
