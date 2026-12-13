using BirkNext.Applicability;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using T = BirkNext.Web.Services.TechnicalTestingPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-06 — Technical Testing workflow correction: the environment prerequisite in Norwegian with its action, explicit readiness states (green only
/// when the rule is met; never «Satt opp» as «ready»), and the overview's workflow with separate populations (no run recorded ≠ no test ran).
/// </summary>
public sealed class TechnicalTestingWorkflowCorrectionTests
{
    private static FrontendAnalysisProfile Profile(string? importId) => new()
    {
        Id = "qa", Name = "QA", TargetUrl = "https://qa.example",
        Project = importId is null ? null : new() { ProjectImportId = importId, ProjectName = importId == "m2lb" ? "M2LB" : "Tiltak" },
    };

    private static ProjectEnvironmentResolution.Result Resolve(string? importId, params FrontendAnalysisProfile[] others)
    {
        var active = Profile(importId);
        return ProjectEnvironmentResolution.Resolve("import:m2lb", active, [active, .. others]);
    }

    private static AreaFacts Api(IReadOnlyList<string>? gaps = null, AreaCoverage? coverage = null, ApplicabilityStatus status = ApplicabilityStatus.Applicable) =>
        new(TechnicalArea.Api, new ReviewApplicability { Status = status, Reason = "contracts", Evidence = ["openapi"] }, [], gaps ?? [], [], Coverage: coverage);

    private static T.Facts Facts(ProjectEnvironmentResolution.Result env, AreaFacts? area = null, string? target = "QA", IReadOnlyList<string>? targetGaps = null) =>
        new("import:m2lb", "M2LB", target, target is null ? null : "https://qa.example", null, [area ?? Api()], Environment: env, TargetGaps: targetGaps);

    [Fact]
    public void An_unbound_environment_is_a_Norwegian_prerequisite_with_the_binding_action_and_never_bound_automatically()
    {
        var p = T.EnvironmentPrerequisiteOf(Facts(Resolve(null)))!;
        p.Text.Should().Be("Testmiljøet QA er ikke knyttet til M2LB. Resultater kan derfor ikke bekreftes som tilhørende dette prosjektet.");
        (p.ActionLabel, p.Href, p.Blocking).Should().Be(("Knytt testmiljø til prosjekt", "admin/system-settings?section=target-environments&tab=project", false));
        p.Text.Should().NotContain("Target Environment", "no raw English diagnostic");
    }

    [Fact]
    public void An_environment_of_another_project_blocks_and_names_the_environments_bound_to_this_project()
    {
        var bound = new FrontendAnalysisProfile { Id = "qa2", Name = "QA-M2LB", Project = new() { ProjectImportId = "m2lb", ProjectName = "M2LB" } };
        var p = T.EnvironmentPrerequisiteOf(Facts(Resolve("tiltak", bound)))!;
        p.Blocking.Should().BeTrue();
        p.Text.Should().Contain("knyttet til Tiltak, ikke til M2LB").And.Contain("Testmiljøer knyttet til M2LB: QA-M2LB.");
        T.EnvironmentPrerequisiteOf(Facts(Resolve("m2lb"))).Should().BeNull("a bound environment needs nothing");
    }

    [Fact]
    public void Nothing_known_to_be_missing_is_not_checked_never_ready()
    {
        var facts = Facts(Resolve("m2lb"));
        var checks = T.ReadinessChecks(facts.Areas[0], facts, testDataAssets: 2);
        checks.Single(c => c.Key == "target").State.Should().Be(AreaReadiness.Ready);
        checks.Single(c => c.Key == "binding").State.Should().Be(AreaReadiness.Ready);
        checks.Single(c => c.Key == "setup").State.Should().Be(AreaReadiness.NotChecked, "BirkNext sees no gap, but the module checks its own access at run time");
        T.Overall(checks).Should().Be(AreaReadiness.NotChecked);
        checks.Select(c => T.ReadinessLabel(c.State)).Should().NotContain("Satt opp");
    }

    [Fact]
    public void Ready_only_when_every_relevant_rule_is_met()
    {
        var checks = new[] { new AreaReadinessCheck("a", "A", AreaReadiness.Ready, ""), new AreaReadinessCheck("b", "B", AreaReadiness.NotRelevant, "") };
        T.Overall(checks).Should().Be(AreaReadiness.Ready);
        T.Overall([.. checks, new AreaReadinessCheck("c", "C", AreaReadiness.MissingSetup, "")]).Should().Be(AreaReadiness.MissingSetup);
        T.Overall([.. checks, new AreaReadinessCheck("c", "C", AreaReadiness.MissingSetup, ""), new AreaReadinessCheck("d", "D", AreaReadiness.Blocked, "")]).Should().Be(AreaReadiness.Blocked);
    }

    [Fact]
    public void Unbound_is_missing_setup_and_another_projects_environment_blocks_every_area()
    {
        var unbound = Facts(Resolve(null));
        var binding = T.ReadinessChecks(unbound.Areas[0], unbound, 0).Single(c => c.Key == "binding");
        (binding.State, binding.ActionHref).Should().Be((AreaReadiness.MissingSetup, T.BindEnvironmentRoute));

        var other = Facts(Resolve("tiltak"));
        var checks = T.ReadinessChecks(other.Areas[0], other, 0);
        checks.Single(c => c.Key == "target").State.Should().Be(AreaReadiness.Blocked);
        T.Overall(checks).Should().Be(AreaReadiness.Blocked);
        T.FirstToResolve(checks)!.ActionLabel.Should().Be("Velg eller knytt testmiljø");
    }

    [Fact]
    public void The_area_setup_shows_its_own_gaps_once_and_the_shared_target_gap_only_as_the_target_check()
    {
        const string noUrl = "Testmiljøet QA har ingen mål-URL.";
        var area = Api(gaps: [noUrl, "Ingen autentisering er satt opp."]);
        var facts = Facts(Resolve("m2lb"), area, targetGaps: [noUrl]);
        var setup = T.ReadinessChecks(area, facts, 0).Single(c => c.Key == "setup");
        (setup.State, setup.Detail).Should().Be((AreaReadiness.MissingSetup, "Ingen autentisering er satt opp."));
    }

    [Fact]
    public void Selected_tests_are_ready_only_when_a_case_is_ready_and_optional_when_there_are_none()
    {
        AreaReadinessCheck Selection(AreaCoverage c) { var f = Facts(Resolve("m2lb"), Api(coverage: c)); return T.ReadinessChecks(f.Areas[0], f, 0).Single(x => x.Key == "selection"); }
        Selection(new(10, 0, 0, 10, 0, 0, 0, 0, 0, 0)).State.Should().Be(AreaReadiness.NotChecked, "the module can run its own checks without cases");
        Selection(new(10, 0, 3, 7, 3, 0, 0, 0, 0, 0)).State.Should().Be(AreaReadiness.MissingSetup);
        // 2026-12-13 (status honesty): 2 of 3 ready is not «Klar» — the detail says one is not ready.
        Selection(new(10, 0, 3, 7, 3, 2, 0, 0, 0, 0)).State.Should().Be(AreaReadiness.MissingSetup, "1 of the 3 cases is not ready");
        Selection(new(10, 0, 3, 7, 3, 3, 0, 0, 0, 0)).State.Should().Be(AreaReadiness.Ready);
    }

    [Fact]
    public void An_area_that_does_not_apply_is_not_relevant()
    {
        var area = new AreaFacts(TechnicalArea.Performance, new ReviewApplicability { Status = ApplicabilityStatus.NotApplicable, Reason = "none" }, [], [], []);
        var facts = Facts(Resolve("m2lb"), area);
        T.Overall(T.ReadinessChecks(area, facts, 0)).Should().Be(AreaReadiness.NotRelevant);
    }

    [Fact]
    public void The_workflow_keeps_inventory_coverage_and_recorded_runs_apart()
    {
        var area = Api(coverage: new(467, 12, 0, 455, 0, 0, 0, 0, 0, 0));
        var steps = T.Workflow(Facts(Resolve(null), area), 0);
        steps.Select(s => s.Id).Should().Equal("assess", "configure", "verify");
        steps[0].Known.Should().Contain("467 kildeelementer").And.Contain("12 med automatisert test i kilden").And.Contain("455 uten kjent test");
        steps[1].Blocker.Should().Contain("knyttet til prosjektet");
        steps[1].Href.Should().Be(T.BindEnvironmentRoute, "the next click resolves the blocker");
        steps[2].Known.Should().Contain("Ingen registrerte kjøringer i BirkNext").And.Contain("importeres ikke", "zero BirkNext runs is not zero automated test results");
    }

    [Fact]
    public void Discover_next_points_at_choosing_tests_when_work_has_no_known_test()
    {
        T.DiscoverNext(Api(coverage: new(10, 2, 0, 8, 0, 0, 0, 0, 0, 0))).Label.Should().Contain("8 uten kjent test");
        T.DiscoverNext(Api(coverage: new(10, 10, 0, 0, 0, 0, 0, 0, 0, 0))).Href.Should().Be(T.ApiQualityReviewRoute);
    }
}
