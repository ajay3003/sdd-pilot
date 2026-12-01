using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using BirkNext.Api.Tests.TestInfrastructure;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// «Foreslått testplan» (2026-11-30) over the real M2LB population (E2EOwnershipMeasurementTests: every module spec.md of AIAssisted/testdata/M2LB.zip,
/// the Skolenærvær guide and test pack). Expected values are read from the SOURCE side — the folder a specification lies in, the pack's own journey
/// list — never re-derived with the engine's rules.
/// </summary>
public sealed class SuggestedTestPlanTests
{
    private static readonly Lazy<(List<(string Path, string Module, DiscoveredScenario Scenario)> Specs, List<DiscoveredScenario> Population)> M2lb = new(() =>
    {
        var specs = E2EOwnershipMeasurementTests.Specifications();
        return (specs, E2EOwnershipMeasurementTests.Population(specs));
    });

    private static readonly IReadOnlyDictionary<string, ScenarioTestKind> NoChoices = new Dictionary<string, ScenarioTestKind>();

    /// <summary>The specification candidates whose own evidence lies in «{module}/specs/» (the folder, read from the source reference).</summary>
    private static HashSet<string> OwnedBy(List<DiscoveredScenario> population, string module) =>
        [.. population.Where(c => c.CapabilityId == "specification" && c.Evidence.Any(e => e.Reference.StartsWith(module + "/specs/", StringComparison.Ordinal))).Select(c => c.CandidateId)];

    [M2lbArchiveFact]
    public void The_catalog_offers_each_module_the_test_pack_and_the_guide_with_the_scenarios_their_sources_hold()
    {
        var (specs, population) = M2lb.Value;
        var catalog = SuggestedTestPlans.Catalog(population);
        // One module preset per folder that holds a specification, counting that folder's discovered scenarios and requirements.
        foreach (var module in specs.Select(s => s.Module).Distinct())
            catalog.Single(p => p.Id == "module:" + module).Scenarios.Should().Be(OwnedBy(population, module).Count, module);
        var pack = E2EOwnershipMeasurementTests.Pack();
        catalog.Single(p => p.Kind == SuggestedPlanPresetKind.TestPack).Scenarios.Should().Be(pack.Journeys.Sum(j => j.Scenarios.Count));
        catalog.Single(p => p.Id == "guide:skolenaervaer").Scenarios.Should().Be(population.Count(c => c.CanonicalKey.StartsWith("guide:skolenaervaer/", StringComparison.Ordinal)));
        catalog.Should().NotContain(p => p.Id == "module:Prosjektnivå", "M2LB has no root specification");
        catalog.Should().OnlyContain(p => p.Criterion.Length > 0, "every preset says what it selects");
    }

    [M2lbArchiveFact]
    public void A_module_preset_takes_its_acceptance_scenarios_and_leaves_requirements_without_a_scenario_out_with_the_reason()
    {
        var (_, population) = M2lb.Value;
        var own = OwnedBy(population, "SkoleService");
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions(), NoChoices, 300);

        (included.Count + excluded.Count).Should().Be(own.Count, "every scenario the preset reaches is listed once, included or excluded");
        var byId = population.ToDictionary(c => c.CandidateId);
        included.Should().OnlyContain(i => own.Contains(i.CandidateId) && byId[i.CandidateId].CanonicalKey.StartsWith("scenario:"));
        excluded.Where(i => byId[i.CandidateId].CanonicalKey.StartsWith("requirement:")).Should().OnlyContain(i => i.Excluded == SuggestedPlanExclusion.RequirementWithoutScenario);
        included.Should().OnlyContain(i => i.Group == "SkoleService");

        var all = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions { IncludeRequirementsWithoutScenario = true, IncludeWithoutExpectedResult = true }, NoChoices, 300);
        all.Included.Should().HaveCount(own.Count, "with the options on, nothing of the module is left out");
        all.Included.Where(i => byId[i.CandidateId].CanonicalKey.StartsWith("requirement:")).Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.RequirementOnly));
    }

    [M2lbArchiveFact]
    public void A_Skolenaervaer_suggestion_keeps_candidates_as_candidates_marks_what_cannot_be_assessed_and_never_lists_a_scenario_twice()
    {
        var (_, population) = M2lb.Value;
        var presets = SuggestedTestPlans.Catalog(population).Where(p => p.Kind is SuggestedPlanPresetKind.TestPack or SuggestedPlanPresetKind.Guide).Select(p => p.Id).ToList();
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, presets, new SuggestedPlanOptions(), NoChoices, 300);
        var byId = population.ToDictionary(c => c.CandidateId);

        included.Concat(excluded).Select(i => i.CandidateId).Should().OnlyHaveUniqueItems();
        // Pack scenarios that state no expected outcome are left out by default — never shown as if their result were known.
        excluded.Where(i => i.Excluded == SuggestedPlanExclusion.WithoutExpectedResult).Should().OnlyContain(i => byId[i.CandidateId].ExpectedBehaviour == null);
        included.Should().OnlyContain(i => byId[i.CandidateId].ExpectedBehaviour != null);
        // A candidate stays a candidate; a declared NotAssessed step is marked on the scenario.
        included.Where(i => i.Flags.Contains(SuggestedPlanFlag.SourceConfirmedE2E)).Should().NotContain(i => i.Flags.Contains(SuggestedPlanFlag.E2ECandidate));
        // The pack's own open points (SkoleNaervaerJourneyPack: «no read contract … to observe») are carried on the scenario, never dropped.
        included.Where(i => byId[i.CandidateId].Gaps.Any(g => g.Kind == EvidenceGapKind.VerificationMechanismMissing))
            .Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.NotAssessedDownstream)).And.NotBeEmpty("the pack declares results it cannot observe yet");
        included.Where(i => byId[i.CandidateId].Gaps.Any(g => g.Kind == EvidenceGapKind.TestPrerequisiteMissing))
            .Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.PrerequisiteMissing));

        // On M2LB every E2E candidate also lacks an expected result (the first reason that applies is the one shown): include those, then leave
        // the candidates out.
        included.Should().NotContain(i => i.Flags.Contains(SuggestedPlanFlag.E2ECandidate) && byId[i.CandidateId].ExpectedBehaviour == null);
        var withoutCandidates = SuggestedTestPlans.Evaluate(population, presets, new SuggestedPlanOptions { IncludeE2ECandidates = false, IncludeWithoutExpectedResult = true }, NoChoices, 300);
        withoutCandidates.Included.Should().NotContain(i => i.Flags.Contains(SuggestedPlanFlag.E2ECandidate));
        withoutCandidates.Excluded.Should().Contain(i => i.Excluded == SuggestedPlanExclusion.E2ECandidate);
    }

    [M2lbArchiveFact]
    public void The_testers_Technical_choice_decides_and_the_plan_limit_is_honoured_with_a_reason()
    {
        var (_, population) = M2lb.Value;
        var (first, _) = SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions(), NoChoices, 300);
        var chosen = population.Single(c => c.CandidateId == first[0].CandidateId);
        var choices = new Dictionary<string, ScenarioTestKind> { [chosen.SourceIdentity] = ScenarioTestKind.Technical };

        var (included, excluded) = SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions(), choices, 300);
        excluded.Single(i => i.CandidateId == chosen.CandidateId).Excluded.Should().Be(SuggestedPlanExclusion.TechnicalMethod);
        SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions { IncludeTechnical = true }, choices, 300).Included
            .Single(i => i.CandidateId == chosen.CandidateId).Flags.Should().Contain(SuggestedPlanFlag.TechnicalMethod);

        var limited = SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions(), NoChoices, 3);
        limited.Included.Should().HaveCount(3);
        limited.Excluded.Count(i => i.Excluded == SuggestedPlanExclusion.OverLimit).Should().Be(first.Count - 3);
    }

    [M2lbArchiveFact]
    public void The_preview_refuses_a_historical_inspection_and_says_when_a_preset_no_longer_exists()
    {
        var (_, population) = M2lb.Value;
        var current = new ScenarioDiscoveryResult { DiscoveryId = "d1", ProjectKey = "m2lb", Candidates = population };
        var preview = SuggestedPlanBuilder.Preview(current, new SuggestPlanRequest { ProjectKey = "m2lb", PresetIds = ["module:Proxy", "module:Gone"] }, NoChoices, 300);
        preview.Chosen.Should().Equal("module:Proxy");
        preview.Notes.Should().ContainSingle(n => n.Contains("finnes ikke lenger"));
        preview.ProposedName.Should().Be("Forslag – Modul Proxy");
        preview.DiscoveryId.Should().Be("d1");

        var historical = current with { Basis = new DiscoverySourceBasis { Kind = DiscoveryBasisKind.Historical } };
        FluentActions.Invoking(() => SuggestedPlanBuilder.Preview(historical, new SuggestPlanRequest { ProjectKey = "m2lb" }, NoChoices, 300))
            .Should().Throw<TestPlanException>().Which.Code.Should().Be("historical-discovery");
    }

    // ── 2026-12-01: what the plan is FOR — end-to-end only, priority, and leaving out what is already planned ─────────────────────────────────

    [M2lbArchiveFact]
    public void End_to_end_only_without_a_source_reads_the_whole_project_and_keeps_only_end_to_end_flows()
    {
        var (_, population) = M2lb.Value;
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, [], new SuggestedPlanOptions { OnlyE2E = true, IncludeTechnical = true }, NoChoices, 300);

        included.Should().NotBeEmpty("M2LB has end-to-end flows (the guide's and the pack's)");
        included.Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.SourceConfirmedE2E) || i.Flags.Contains(SuggestedPlanFlag.E2ECandidate),
            "only scenarios of end-to-end flows are taken in");
        excluded.Where(i => i.Excluded == SuggestedPlanExclusion.NotE2E)
            .Should().OnlyContain(i => !i.Flags.Contains(SuggestedPlanFlag.SourceConfirmedE2E) && !i.Flags.Contains(SuggestedPlanFlag.E2ECandidate));
        (included.Count + excluded.Count).Should().Be(population.Select(c => c.CandidateId).Distinct().Count(), "without a source every scenario is read once");

        var confirmedOnly = SuggestedTestPlans.Evaluate(population, [], new SuggestedPlanOptions { OnlyE2E = true, IncludeTechnical = true, IncludeE2ECandidates = false }, NoChoices, 300);
        confirmedOnly.Included.Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.SourceConfirmedE2E), "candidates stay out when not asked for");
        SuggestedTestPlans.Evaluate(population, [], new SuggestedPlanOptions(), NoChoices, 300).Included.Should().BeEmpty("without a source and without E2E-only nothing is suggested");
    }

    [M2lbArchiveFact]
    public void A_priority_limit_keeps_only_that_priority_and_says_why_the_rest_is_left_out()
    {
        var (_, population) = M2lb.Value;
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions { MaxPriority = 1 }, NoChoices, 300);
        var byId = population.ToDictionary(c => c.CandidateId);

        included.Should().NotBeEmpty().And.OnlyContain(i => PriorityText(byId[i.CandidateId]).Contains("P1"), "the user story states P1");
        excluded.Where(i => i.Excluded == SuggestedPlanExclusion.PriorityOutside)
            .Should().NotBeEmpty().And.OnlyContain(i => !PriorityText(byId[i.CandidateId]).Contains("P1"));
    }

    private static string PriorityText(DiscoveredScenario c) => c.Story?.Priority ?? "";

    [M2lbArchiveFact]
    public void Scenarios_already_in_an_active_plan_are_left_out_with_the_plan_named_unless_the_tester_keeps_them()
    {
        var (_, population) = M2lb.Value;
        var first = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions(), NoChoices, 300).Included;
        var byId = population.ToDictionary(c => c.CandidateId);
        var taken = first.Take(3).Select(i => byId[i.CandidateId].SourceIdentity!).ToList();
        var planned = taken.ToDictionary(id => id, _ => "Sprint 12", StringComparer.Ordinal);

        var (included, excluded) = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions(), NoChoices, 300, planned);
        excluded.Where(i => i.Excluded == SuggestedPlanExclusion.AlreadyPlanned).Select(i => byId[i.CandidateId].SourceIdentity).Should().BeEquivalentTo(taken);
        excluded.Where(i => i.Excluded == SuggestedPlanExclusion.AlreadyPlanned).Should().OnlyContain(i => i.PlannedIn == "Sprint 12", "the plan it is in is named");
        included.Should().HaveCount(first.Count - 3, "two suggested plans never overlap");

        SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions { SkipPlanned = false }, NoChoices, 300, planned).Included
            .Should().HaveCount(first.Count, "the tester can keep them");
    }

    [Fact]
    public void The_proposed_name_says_the_focus()
    {
        List<SuggestedPlanPreset> catalog = [new("module:SkoleService", SuggestedPlanPresetKind.Module, "Modul SkoleService", "SkoleService/specs/", 3)];
        SuggestedTestPlans.ProposedName(catalog, [], new SuggestedPlanOptions { OnlyE2E = true }).Should().Be("Forslag – Ende-til-ende – hele prosjektet");
        SuggestedTestPlans.ProposedName(catalog, ["module:SkoleService"], new SuggestedPlanOptions { OnlyE2E = true, MaxPriority = 1 })
            .Should().Be("Forslag – Ende-til-ende · P1 – Modul SkoleService");
        SuggestedTestPlans.ProposedName(catalog, ["module:SkoleService"], new SuggestedPlanOptions()).Should().Be("Forslag – Modul SkoleService", "unchanged without a focus");
    }

    /// <summary>2026-12-01 (blocker): end-to-end flows are application-level journeys, never in one module, so «Bare ende-til-ende-flyter» with only
    /// module presets chosen includes nothing. The preview says why and what works instead (the create button is disabled at 0).</summary>
    [Fact]
    public void E2E_only_with_only_module_presets_includes_nothing_and_says_why()
    {
        var scenario = new DiscoveredScenario
        {
            CandidateId = "s1", ProjectKey = "p", Title = "Registrer en person", CapabilityId = "specification", CanonicalKey = "scenario:PersonService/specs/001-person/spec.md#S1",
            Evidence = [new("specification", "PersonService/specs/001-person/spec.md#S1", "Registrer en person")],
        };
        var population = new ScenarioDiscoveryResult { DiscoveryId = "d1", ProjectKey = "p", Candidates = [scenario] };
        var preview = SuggestedPlanBuilder.Preview(population, new SuggestPlanRequest
        {
            ProjectKey = "p", PresetIds = ["module:PersonService"], Options = new SuggestedPlanOptions { OnlyE2E = true },
        }, NoChoices, 300);
        preview.Chosen.Should().Equal("module:PersonService");
        preview.Included.Should().BeEmpty();
        preview.Notes.Should().ContainSingle(n => n.Contains("går gjennom de valgte modulene") && n.Contains("testpakke eller systemguide"));

        var plain = SuggestedPlanBuilder.Preview(population, new SuggestPlanRequest { ProjectKey = "p", PresetIds = ["module:PersonService"] }, NoChoices, 300);
        plain.Notes.Should().NotContain(n => n.Contains("går gjennom de valgte modulene"), "only the E2E-only combination gets the note");
    }

    /// <summary>PD-1 (2026-12-01): with «Bare ende-til-ende-flyter» and a module chosen, an application-level flow that runs through that module (one of
    /// its participating systems IS the module) is included once and marked; a flow through other systems is not; the module's own preset count is
    /// unchanged (the flow stays application-level).</summary>
    [Fact]
    public void E2E_only_with_a_module_includes_the_flows_that_run_through_that_module()
    {
        static DiscoveredScenario Flow(string id, params string[] systems) => new()
        {
            CandidateId = id, ProjectKey = "p", Title = $"Flyt {id}", CapabilityId = "integration-journeys", CanonicalKey = $"journey:pack1:{id}",
            Type = ScenarioCandidateType.BusinessE2E, ExpectedBehaviour = "Meldingen er levert", ParticipatingSystems = [.. systems],
            Evidence = [new("journey", $"pack1/{id}", $"Flyt {id}")],
        };
        var module = new DiscoveredScenario
        {
            CandidateId = "s1", ProjectKey = "p", Title = "Registrer en person", CapabilityId = "specification", CanonicalKey = "scenario:PersonService/specs/001-person/spec.md#S1",
            Evidence = [new("specification", "PersonService/specs/001-person/spec.md#S1", "Registrer en person")],
        };
        var through = Flow("f1", "Person Service", "SkoleService");
        var elsewhere = Flow("f2", "Altinn", "Bufdata");
        var population = new ScenarioDiscoveryResult { DiscoveryId = "d1", ProjectKey = "p", Candidates = [module, through, elsewhere] };
        var preview = SuggestedPlanBuilder.Preview(population, new SuggestPlanRequest
        {
            ProjectKey = "p", PresetIds = ["module:PersonService"], Options = new SuggestedPlanOptions { OnlyE2E = true, IncludeTechnical = true, IncludeWithoutExpectedResult = true },
        }, NoChoices, 300);
        preview.Included.Select(i => i.CandidateId).Should().Equal(["f1"], "the flow through PersonService (name compared without case and separators)");
        preview.Included[0].Flags.Should().Contain(SuggestedPlanFlag.ParticipatingModule);
        preview.Included[0].Presets.Should().Equal("module:PersonService");
        preview.Presets.Single(x => x.Id == "module:PersonService").Scenarios.Should().Be(1, "the module's own count is unchanged: the flow stays application-level");
        SuggestedTestPlans.ModuleName("MyProject/Person-Service").Should().Be("personservice");
    }
}
