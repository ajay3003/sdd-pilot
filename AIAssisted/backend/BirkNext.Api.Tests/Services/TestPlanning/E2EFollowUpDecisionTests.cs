using BirkNext.CriticalE2E;
using BirkNext.Integrations;
using BirkNext.TestPlanning;
using FluentAssertions;
using BirkNext.Api.Tests.TestInfrastructure;
using Xunit;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// The approved follow-ups of the E2E ownership review (2026-11-30), on the real M2LB population (AIAssisted/testdata/M2LB.zip):
/// PD-1 participating systems as the source names them (read-only, never mapped to folders), PD-3 Teknisk proposed for specifications of modules
/// without UI pages (a person's choice still decides), PD-7 application level instead of «Uten modul» for cross-module flows.
/// </summary>
public sealed class E2EFollowUpDecisionTests
{
    private static readonly Lazy<List<DiscoveredScenario>> M2lb = new(() => E2EOwnershipMeasurementTests.Population(E2EOwnershipMeasurementTests.Specifications()));

    /// <summary>The M2LB Frontend's routed pages (Frontend/src/M2LB.Frontend.Web/Modules/…, read from the archive's @page directives).</summary>
    private static IqrSourceSnapshot WithFrontendUi() => new()
    {
        UiSurface = new SourceUiSurface
        {
            Pages =
            [
                new() { Module = "M2LB.Frontend.Web", File = "Frontend/src/M2LB.Frontend.Web/Modules/Person/Pages/PersonPage.razor", Routes = ["/person"] },
                new() { Module = "M2LB.Frontend.Web", File = "Frontend/src/M2LB.Frontend.Web/Modules/Admin/Pages/AuditLogPage.razor", Routes = ["/admin/audit-log"] },
                new() { Module = "M2LB.Frontend.Web", File = "Frontend/src/M2LB.Frontend.Web/Pages/NotFound.razor", Routes = ["/not-found"] },
            ],
        },
    };

    [M2lbArchiveFact]
    public void PD1_a_test_pack_journey_names_the_systems_its_steps_run_through_and_the_filter_finds_it_from_any_of_them()
    {
        var population = M2lb.Value;
        var pack = E2EOwnershipMeasurementTests.Pack();
        foreach (var c in population.Where(c => c.CanonicalKey.StartsWith("journey:", StringComparison.Ordinal)))
        {
            var journeyId = c.CanonicalKey.Split(':')[2];
            var steps = pack.Journeys.Single(j => j.JourneyId == journeyId).Steps;
            var named = steps.SelectMany(s => new[] { s.FromComponent ?? s.Owner, s.ToComponent ?? s.Owner }).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
            if (named.Count > 1) c.ParticipatingSystems.Should().Equal(named, c.CanonicalKey);
        }
        var withSystems = population.Where(c => c.ParticipatingSystems is { Count: > 0 }).ToList();
        withSystems.Should().NotBeEmpty();
        withSystems.Should().OnlyContain(c => c.CapabilityId == D.SystemGuide || c.CapabilityId == D.IntegrationJourneys, "only flows name participating systems");
        var system = withSystems[0].ParticipatingSystems![^1];
        var filter = new ScenarioSearchFilter { System = system };
        population.Where(filter.Matches).Select(c => c.CandidateId).Should().BeEquivalentTo(withSystems.Where(c => c.ParticipatingSystems!.Contains(system)).Select(c => c.CandidateId));
        // Read-only and derived: the fingerprint (what marks a scenario as changed) does not include it.
        var first = withSystems[0];
        D.FinishCandidate(first with { ParticipatingSystems = null }, "m2lb").Fingerprint.Should().Be(D.FinishCandidate(first, "m2lb").Fingerprint);
    }

    [M2lbArchiveFact]
    public void PD3_specifications_of_modules_without_UI_pages_are_proposed_Teknisk_and_a_persons_choice_still_decides()
    {
        var population = D.MarkModulesWithoutUi(M2lb.Value, [WithFrontendUi()]);
        var specs = population.Where(c => c.CapabilityId == D.Specification).ToList();
        specs.Where(c => D.SpecModule(c) == "Frontend").Should().OnlyContain(c => c.ModuleWithoutUi == null, "Frontend has pages");
        specs.Where(c => D.SpecModule(c) is "HendelseAdapter" or "PersonAdapter" or "SkoleAdapter" or "Proxy" or "SkoleService")
            .Should().NotBeEmpty().And.OnlyContain(c => c.ModuleWithoutUi == true);

        var adapter = specs.First(c => D.SpecModule(c) == "SkoleAdapter");
        var proposal = TestWorkClassifier.Classify(adapter);
        proposal.E2E.Proposed.Should().Be(TestExecutionStyle.Technical);
        proposal.E2E.Status.Should().Be(E2EStatus.NotE2E, "the method proposal never changes E2E status");
        proposal.TechnicalDefault.Should().BeTrue();
        proposal.E2E.Reasons.Should().Contain(r => r.Contains("ingen sider i UI-kilden"));
        var chosen = TestWorkClassifier.Classify(adapter, ScenarioTestKind.Manual);
        chosen.E2E.Execution.Should().Be(TestExecutionStyle.Manual, "the tester's choice decides");
        chosen.E2E.Deviates.Should().BeTrue();
        TestWorkClassifier.Classify(specs.First(c => D.SpecModule(c) == "Frontend")).E2E.Proposed.Should().Be(TestExecutionStyle.Manual);

        // Unknown is never «no UI»: without a UI analysis nothing is marked.
        D.MarkModulesWithoutUi(M2lb.Value, [new IqrSourceSnapshot()]).Should().OnlyContain(c => c.ModuleWithoutUi == null);
        D.FinishCandidate(adapter with { ModuleWithoutUi = null }, "m2lb").Fingerprint.Should().Be(D.FinishCandidate(adapter, "m2lb").Fingerprint);
    }

    [M2lbArchiveFact]
    public void PD7_cross_module_flows_are_grouped_at_application_level_and_nothing_else_is()
    {
        var population = M2lb.Value;
        var app = population.Where(c => PlanStructure.ModuleGroupOf(c) == PlanStructure.ApplicationLevel).ToList();
        app.Should().NotBeEmpty();
        app.Select(c => (c.CapabilityId == D.SystemGuide || c.CapabilityId == D.IntegrationJourneys) && TestWorkClassifier.Classify(c).E2E.IsE2E).Should().OnlyContain(ok => ok);
        population.Where(c => c.CapabilityId == D.Specification).Should().OnlyContain(c => PlanStructure.ModuleGroupOf(c) == PlanStructure.ModuleOf(c), "a module's scenario keeps its module");
    }

    /// <summary>OpenSpec (feature/openspec-isolated-route): «openspec/specs/&lt;capability&gt;/spec.md» is the project's specification root, not a module
    /// named «openspec» — so its scenarios are project level, and PD-3 never proposes Teknisk for them just because no UI page lies in «openspec/».
    /// A module's own OpenSpec root («svc/openspec/specs/…») belongs to that module.</summary>
    [Fact]
    public void OpenSpec_paths_are_project_level_at_the_root_and_module_level_under_a_module()
    {
        DiscoveredScenario Spec(string file) => new()
        {
            CandidateId = file, CapabilityId = D.Specification, CanonicalKey = "scenario:|" + file, Title = "x",
            Evidence = [new("specification", file + "#os:scenario:1")],
        };
        var root = Spec("openspec/specs/auth/spec.md");
        var nested = Spec("Frontend/openspec/specs/search/spec.md");
        var spec = Spec("SkoleService/specs/001-skoleservice/spec.md");
        PlanStructure.ModuleOf(root).Should().Be("Prosjektnivå");
        PlanStructure.SpecificationModule("openspec/specs/auth/spec.md").Should().BeNull();
        D.SpecModule(root).Should().BeNull();
        PlanStructure.ModuleOf(nested).Should().Be("Frontend");
        PlanStructure.ModuleOf(spec).Should().Be("SkoleService");
        var marked = D.MarkModulesWithoutUi([root, nested, spec], [WithFrontendUi()]);
        marked.Single(c => c.CandidateId == root.CandidateId).ModuleWithoutUi.Should().BeNull("the project level is not a module without UI");
        marked.Single(c => c.CandidateId == nested.CandidateId).ModuleWithoutUi.Should().BeNull("Frontend has pages");
        marked.Single(c => c.CandidateId == spec.CandidateId).ModuleWithoutUi.Should().BeTrue();
    }
}
