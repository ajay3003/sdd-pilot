using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-09 (user: «Testplan in Manual testing must be manual … technical scenarios … should be moved with parent»; «Same logic applies for
/// technical testing»): scenarios placed in the other workspace never land in a testplan of this one — they go to its twin there.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    [Fact]
    public async Task A_technical_scenario_added_to_a_manual_plan_goes_to_its_technical_twin_and_back_the_same_way()
    {
        var s1 = await ImportVersionAsync("wr1", "repo:wr", 'w', DateTimeOffset.UtcNow.AddDays(-1), (SpecPath, Spec(A, B, C)));
        await using var db = Context();
        var x = Services(db);
        var d1 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:wr1", ProjectName = "WR", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
        var (a, b, c) = (About(d1, "valid attendance").CandidateId, About(d1, "closed period").CandidateId, About(d1, "duplicate").CandidateId);
        await DecideAsync(Grouping(db), "import:wr1", b, ScenarioTestKind.Technical);
        await DecideAsync(Grouping(db), "import:wr1", c, ScenarioTestKind.Both);

        (await x.Plans.ProjectKindDecisionsAsync("import:wr1", default)).Should().ContainKey(About(d1, "closed period").SourceIdentity, "fixture premise: the choice is read");
        var manual = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = "import:wr1", ProjectName = "WR", DiscoveryId = d1.DiscoveryId, CandidateIds = [a, b, c], PlanName = "Regresjon – Manuell",
        }, "tester", default);

        manual.Cases.Select(k => k.Source.ScenarioId).Should().BeEquivalentTo([a, c], "undecided and «Manuell og teknisk» stay where they were asked to go");
        manual.WorkspaceNotice.Should().Contain("1 scenario hører hjemme i Teknisk testing").And.Contain("«Regresjon – Teknisk»");
        var twin = (await x.Plans.ProjectWorkspaceAsync("import:wr1", null, true, default)).Drafts.Single(p => p.PlanName == "Regresjon – Teknisk");
        twin.Kind.Should().Be(ScenarioTestKind.Technical);
        (await x.Plans.DraftAsync(twin.Id, default)).Cases.Select(k => k.Source.ScenarioId).Should().Equal(b);

        // Adding the technical scenario again (to the existing manual plan) finds the same twin — no second one, nothing duplicated.
        var again = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = "import:wr1", DiscoveryId = d1.DiscoveryId, CandidateIds = [b], DraftId = manual.Id, BaseRevision = manual.Revision, ScenarioOnly = true,
        }, "tester", default);
        again.Revision.Should().Be(manual.Revision, "nothing was left for the manual plan");
        again.WorkspaceNotice.Should().NotBeNull();
        (await x.Plans.ProjectWorkspaceAsync("import:wr1", null, true, default)).Drafts.Count(p => p.PlanName == "Regresjon – Teknisk").Should().Be(1);
        (await x.Plans.DraftAsync(manual.Id, default)).WorkspaceNotice.Should().BeNull("the notice is only on the answer, never stored");

        // The same rule the other way: a manual scenario added to a technical plan goes to its manual twin.
        await DecideAsync(Grouping(db), "import:wr1", a, ScenarioTestKind.Manual);
        var technical = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = "import:wr1", DiscoveryId = d1.DiscoveryId, CandidateIds = [a, b], PlanName = "API-sjekk", Kind = ScenarioTestKind.Technical,
        }, "tester", default);
        technical.Cases.Select(k => k.Source.ScenarioId).Should().Equal(b);
        technical.WorkspaceNotice.Should().Contain("Manuell testing").And.Contain("«API-sjekk – manuell»");
    }
}
