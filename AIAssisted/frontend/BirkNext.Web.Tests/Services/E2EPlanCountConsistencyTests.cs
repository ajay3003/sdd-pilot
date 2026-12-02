using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using D = BirkNext.Web.Services.TechnicalTestingDashboard;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// «Lag E2E-testplan for hele prosjektet» (2026-12-02): the counts shown before creation must be the figures' own counts — Manuell E2E equals
/// Testoversikt's manual E2E scenarios (confirmed + candidates), Teknisk E2E equals Technical Testing's E2E scenarios, Begge the union — in every
/// case: explicit Manuell/Teknisk/Begge choices, hybrid flows, a duplicated source identity, flows without an expected result, a flow in another
/// active plan (kept or left out), the plan limit. The same shared evaluation (<see cref="SuggestedTestPlans.Evaluate"/>) is compared with the
/// dashboard code the tiles use, over the same scenarios.
/// </summary>
public sealed class E2EPlanCountConsistencyTests
{
    private static DiscoveredScenario Flow(string id, string? identity = null, bool needsClarification = false) => new()
    {
        CandidateId = id, ProjectKey = "p", Title = $"Flyt {id}", CapabilityId = "integration-journeys", CanonicalKey = $"journey:pack1:{id}",
        SourceIdentity = identity ?? $"src-{id}", Type = ScenarioCandidateType.BusinessE2E, ExpectedBehaviour = needsClarification ? null : "Meldingen er levert",
        ParticipatingSystems = ["Altinn", "SkoleService"], Evidence = [new("journey", $"pack1/{id}", $"Flyt {id}")],
    };

    private static DiscoveredScenario Specification(string id) => new()
    {
        CandidateId = id, ProjectKey = "p", Title = $"Scenario {id}", CapabilityId = "specification", CanonicalKey = $"scenario:SkoleService/specs/001/spec.md#{id}",
        SourceIdentity = $"src-{id}", Evidence = [new("specification", $"SkoleService/specs/001/spec.md#{id}", $"Scenario {id}")],
    };

    /// <summary>Twelve flows (proposed and decided Manuell/Teknisk/Begge, one without an expected result, one identity twice) and two ordinary
    /// specification scenarios that are not E2E.</summary>
    private static (List<DiscoveredScenario> Population, Dictionary<string, ScenarioTestKind> Decisions) Project()
    {
        List<DiscoveredScenario> population =
        [
            Flow("p1"), Flow("p2"), Flow("p3"),                              // proposed method
            Flow("m1"), Flow("m2"), Flow("t1"), Flow("t2"), Flow("t3"),      // decided Manuell / Teknisk
            Flow("b1"), Flow("b2"),                                          // decided Begge (hybrid)
            Flow("u1", needsClarification: true),                            // no expected result yet
            Flow("d1"), Flow("d1-copy", identity: "src-d1"),                 // the same source identity twice
            Specification("s1"), Specification("s2"),                       // not E2E
        ];
        var decisions = new Dictionary<string, ScenarioTestKind>
        {
            ["src-m1"] = ScenarioTestKind.Manual, ["src-m2"] = ScenarioTestKind.Manual,
            ["src-t1"] = ScenarioTestKind.Technical, ["src-t2"] = ScenarioTestKind.Technical, ["src-t3"] = ScenarioTestKind.Technical,
            ["src-b1"] = ScenarioTestKind.Both, ["src-b2"] = ScenarioTestKind.Both,
        };
        return (population, decisions);
    }

    private static int Value(IEnumerable<D.Figure> figures, string key) => figures.Single(f => f.Key == key).Value;

    /// <summary>Testoversikt «Manuelle E2E-tester»: confirmed + candidate scenarios over the whole project.</summary>
    private static int TileManual(List<DiscoveredScenario> population, Dictionary<string, ScenarioTestKind> decisions)
    {
        var figures = D.ManualE2E(population, [], decisions);
        return Value(figures, D.ManualE2EConfirmed) + Value(figures, D.ManualE2ECandidate);
    }

    /// <summary>Teknisk testoversikt: confirmed + candidate technical E2E scenarios over the whole project.</summary>
    private static int TileTechnical(List<DiscoveredScenario> population, Dictionary<string, ScenarioTestKind> decisions)
    {
        var d = D.Build(population, [], decisions);
        return Value(d.Discovered, D.E2EConfirmed) + Value(d.Discovered, D.E2ECandidate);
    }

    private static SuggestedE2EMethodCount Count(List<DiscoveredScenario> population, Dictionary<string, ScenarioTestKind> decisions, SuggestedE2EMethod method,
        IReadOnlyDictionary<string, string>? planned = null, bool skip = false, int limit = 300)
    {
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, [], SuggestedPlanOptions.E2EPlan(method, skip), decisions, limit, planned);
        return new(method, included.Count, excluded.Count(e => e.Excluded == SuggestedPlanExclusion.AlreadyPlanned),
            excluded.Count(e => e.Excluded == SuggestedPlanExclusion.OverLimit), included.Count(i => i.Flags.Contains(SuggestedPlanFlag.InOtherActivePlan)));
    }

    [Fact]
    public void Manuell_and_Teknisk_counts_equal_the_tiles_and_Begge_is_their_union()
    {
        var (population, decisions) = Project();
        var manual = Count(population, decisions, SuggestedE2EMethod.Manual);
        var technical = Count(population, decisions, SuggestedE2EMethod.Technical);
        var both = Count(population, decisions, SuggestedE2EMethod.Both);

        manual.Included.Should().Be(TileManual(population, decisions), "Manuell E2E = Testoversikt's «Manuelle E2E-tester»");
        technical.Included.Should().Be(TileTechnical(population, decisions), "Teknisk E2E = Technical Testing's E2E scenarios");
        // A flow in BOTH groups (decided Begge, or proposed hybrid without a choice) is counted once in Begge.
        var hybrid = population.GroupBy(c => c.SourceIdentity).Select(g => g.First())
            .Select(c => TestWorkClassifier.Classify(c, decisions.TryGetValue(c.SourceIdentity, out var k) ? k : null))
            .Count(w => w.E2E.IsE2E && w.ManualDefault && w.TechnicalDefault);
        // e2e-rules/4 (2026-12-02): a journey is proposed Teknisk, so in this all-journey fixture only the flows a person decided «Begge» are in both
        // groups — still a real overlap for the union below.
        hybrid.Should().Be(decisions.Count(d => d.Value == ScenarioTestKind.Both), "fixture premise: exactly the decided Begge flows are in both groups");
        hybrid.Should().BeGreaterThan(0);
        both.Included.Should().Be(manual.Included + technical.Included - hybrid, "Begge = the union: a flow in both groups is counted once");
        both.Included.Should().Be(population.Where(c => c.CapabilityId == "integration-journeys").Select(c => c.SourceIdentity).Distinct().Count(),
            "every E2E flow once — the duplicated identity counts once, the flow without an expected result is included");
    }

    [Fact]
    public void Explicit_choices_move_a_flow_between_Manuell_and_Teknisk_and_the_counts_follow_the_tiles()
    {
        var (population, decisions) = Project();
        foreach (var kind in new[] { ScenarioTestKind.Manual, ScenarioTestKind.Technical, ScenarioTestKind.Both })
        {
            decisions["src-p1"] = kind;
            Count(population, decisions, SuggestedE2EMethod.Manual).Included.Should().Be(TileManual(population, decisions), $"with p1 decided {kind}");
            Count(population, decisions, SuggestedE2EMethod.Technical).Included.Should().Be(TileTechnical(population, decisions), $"with p1 decided {kind}");
        }
    }

    [Fact]
    public void A_flow_in_another_active_plan_is_counted_as_included_and_marked_or_as_left_out_never_both_never_lost()
    {
        var (population, decisions) = Project();
        var planned = new Dictionary<string, string> { ["src-m1"] = "Plan A", ["src-b1"] = "Plan B", ["src-t1"] = "Plan C" };
        foreach (var method in Enum.GetValues<SuggestedE2EMethod>())
        {
            var kept = Count(population, decisions, method, planned);
            var left = Count(population, decisions, method, planned, skip: true);

            kept.Included.Should().Be(Count(population, decisions, method).Included, $"{method}: kept by default — the count does not shrink");
            kept.AlreadyPlanned.Should().Be(0);
            left.Included.Should().Be(kept.Included - kept.InOtherActivePlan, $"{method}: leaving them out removes exactly the marked ones");
            left.AlreadyPlanned.Should().Be(kept.InOtherActivePlan, $"{method}: and says how many");
        }
        Count(population, decisions, SuggestedE2EMethod.Manual, planned).InOtherActivePlan.Should().Be(2, "m1 and the Begge flow b1");
        Count(population, decisions, SuggestedE2EMethod.Technical, planned).InOtherActivePlan.Should().Be(2, "t1 and b1");
        Count(population, decisions, SuggestedE2EMethod.Both, planned).InOtherActivePlan.Should().Be(3);
    }

    [Fact]
    public void Over_the_limit_the_count_says_how_many_and_included_plus_over_limit_is_the_tile()
    {
        var (population, decisions) = Project();
        var manual = Count(population, decisions, SuggestedE2EMethod.Manual, limit: 3);

        manual.Included.Should().Be(3);
        (manual.Included + manual.OverLimit).Should().Be(TileManual(population, decisions), "nothing is lost silently at the limit");
    }

    [Fact]
    public void Scenarios_that_are_not_end_to_end_are_never_counted()
    {
        var (population, decisions) = Project();
        var (included, _) = SuggestedTestPlans.Evaluate(population, [], SuggestedPlanOptions.E2EPlan(SuggestedE2EMethod.Both), decisions, 300);
        included.Select(i => i.CandidateId).Should().NotContain(["s1", "s2"]);
    }
}
