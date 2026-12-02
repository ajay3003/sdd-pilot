using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Testoversikt complete fix (2026-12-02), found by the isolated browser journey on M2LB: «66 krav uten scenario» on Testoversikt opened Finn og
/// forstå with 66 identities of which 0 were found. The overview gave a requirement without a scenario the identity of «requirement:{module}|{id}»
/// with the stored module name; the project's discovery (no selection, several documents) uses the document path. Acceptance scenarios were not
/// affected (their identity does not use the key).
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    [Fact]
    public async Task Overview_requirements_without_a_scenario_have_the_same_identities_as_in_the_project_discovery()
    {
        // Two documents, each with FR-001 and FR-002 named by no acceptance scenario: four requirement-only suggestions (independent of the code).
        var s1 = await ImportVersionAsync("rq1", AppA, 'r', DateTimeOffset.UtcNow.AddDays(-1), (SpecPath, Spec(A, B)), (SecondSpec, Spec(C)));
        await using var db = Context();
        var x = Services(db);
        var d = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:rq1", ProjectName = "A", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
        var discovered = d.Candidates.Where(c => c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal)).Select(c => c.SourceIdentity).ToHashSet(StringComparer.Ordinal);
        discovered.Should().HaveCount(4, "fixture premise: FR-001 and FR-002 in each of the two documents");

        var overview = await x.Plans.OverviewAsync("import:rq1", default);
        var shown = overview.Specifications.SelectMany(s => s.Scenarios.Where(sc => sc.RequirementOnly)).Select(sc => sc.Identity).ToHashSet(StringComparer.Ordinal);

        shown.Should().BeEquivalentTo(discovered, "a Testoversikt drill-down hands these identities to Finn og forstå, which must find every one");
        var scenarioIds = d.Candidates.Where(c => c.CanonicalKey.StartsWith("scenario:", StringComparison.Ordinal)).Select(c => c.SourceIdentity).ToHashSet(StringComparer.Ordinal);
        overview.Specifications.SelectMany(s => s.Scenarios.Where(sc => !sc.RequirementOnly)).Select(sc => sc.Identity).Should().BeEquivalentTo(scenarioIds, "acceptance scenarios: unchanged");
    }
}
