using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;
using D = BirkNext.Web.Services.TechnicalTestingDashboard;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// V4 (2026-11-28) — logical E2E flows are not scenarios. Found on M2LB: «13 bekreftede E2E-flyter» were 13 scenarios of 4 flows (Periodeavslutning
/// 6, Rapportmottak 5, two guide scenarios). A flow is read from the stable source key (<see cref="E2EFlows"/>), never from a title.
/// </summary>
public sealed class E2EFlowCountingTests
{
    private static DiscoveredScenario Journey(string journey, string scenario, string title) => new()
    {
        CandidateId = $"{journey}-{scenario}", CapabilityId = ScenarioOwnership.IntegrationJourneys, Type = ScenarioCandidateType.Integration,
        Title = title, SourceIdentity = $"tss-{journey}-{scenario}", CanonicalKey = $"journey:pack1:{journey}:{scenario}",
    };

    private static DiscoveredScenario Guide(string id, string title) => new()
    {
        CandidateId = id, CapabilityId = ScenarioOwnership.SystemGuide, Type = ScenarioCandidateType.BusinessE2E, Title = title,
        SourceIdentity = "tss-" + id, CanonicalKey = $"guide:g1/{id}",
    };

    [Fact]
    public void The_scenarios_of_one_test_pack_journey_are_one_flow()
    {
        E2EFlows.Count([Journey("period", "s1", "Periodeavslutning · Close"), Journey("period", "s2", "Periodeavslutning · Event"), Journey("report", "s1", "Rapportmottak · Valid")])
            .Should().Be(2);
        E2EFlows.KeyOf(Journey("period", "s1", "x")).Should().Be("journey:pack1:period");
    }

    [Fact]
    public void Two_flows_with_the_same_title_are_never_merged()
    {
        E2EFlows.Count([Guide("a", "Gyldig rapport"), Guide("b", "Gyldig rapport")]).Should().Be(2, "identity is the source key, never the title");
    }

    [Fact]
    public void A_declared_journey_or_a_documented_test_is_a_flow_of_its_own()
    {
        var declared = new DiscoveredScenario { CandidateId = "j", CanonicalKey = "journey:declared-1", Title = "x" };
        var documented = new DiscoveredScenario { CandidateId = "t", CanonicalKey = "testspec:Hendelse/docs/Test.md#TEST-E-01", Title = "x" };
        (E2EFlows.KeyOf(declared), E2EFlows.KeyOf(documented)).Should().Be(("journey:declared-1", "testspec:Hendelse/docs/Test.md#TEST-E-01"));
    }

    [Fact]
    public void The_manual_E2E_area_shows_flows_and_scenarios_as_separate_figures()
    {
        // Three guide scenarios (each its own flow) — the flow figure says 3 flows, the confirmed+candidate scenario figures cover the same 3.
        var figures = D.ManualE2E([Guide("a", "A"), Guide("b", "B"), Guide("c", "C")], []);
        var flows = figures.Single(f => f.Key == D.ManualE2EFlows);
        var scenarios = figures.Where(f => f.Key is D.ManualE2EConfirmed or D.ManualE2ECandidate).Sum(f => f.Value);
        flows.Value.Should().Be(flows.Candidates.Select(w => E2EFlows.KeyOf(w.Candidate)).Distinct().Count());
        flows.Candidates.Should().HaveCount(scenarios, "the flow figure opens exactly the E2E scenarios of its flows");
    }
}
