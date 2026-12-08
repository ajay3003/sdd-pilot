using BirkNext.TestPlanning;
using FluentAssertions;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;
using P = BirkNext.Web.Services.TestPlanSuggestionsPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-08 (user: «only delete on handwritten test cases and instead have Remove»): the rules for «Slett» and «Fjern fra testplanen», the save
/// that keeps «Erstattet» cases, and the overview that does not call a removed scenario a gap.
/// </summary>
public sealed class TestCaseRemovalTests
{
    private static TestCaseDraft Case(string id, ScenarioSourceKind kind = ScenarioSourceKind.Manual, TestCaseReviewState review = TestCaseReviewState.Generated, string? parent = null) => new()
    {
        Source = new ScenarioReference { Kind = kind, Owner = "library", ScenarioId = id },
        Review = review, ScenarioKey = parent,
        Generated = new TestCaseContent { Title = "Case " + id, Steps = ["Åpne"], StepExpected = ["Vises"] },
    };

    private static ScenarioExecutionEvent Event(string? caseId) =>
        new(Guid.NewGuid(), ScenarioExecutionStatus.Passed, null, null, "anna", DateTimeOffset.UtcNow, caseId, "QA");

    [Fact]
    public void Only_a_pristine_hand_written_case_is_deleted_one_by_one()
    {
        TestCaseRemoval.CaseDeleteBlocker(Case("m1"), false, false).Should().BeNull();
        TestCaseRemoval.CaseDeleteBlocker(Case("c1", ScenarioSourceKind.ProjectDiscovery), false, false).Should().Contain("hentet fra et scenario");
        TestCaseRemoval.DeleteBlocker(Case("c1", ScenarioSourceKind.ProjectDiscovery), false, false).Should().BeNull("dropping a whole untouched scenario on save stays allowed");
    }

    [Fact]
    public void Results_review_transfer_protection_and_status_keep_a_case()
    {
        TestCaseRemoval.DeleteBlocker(Case("m1"), true, false).Should().Contain("er kjørt");
        TestCaseRemoval.DeleteBlocker(Case("m1"), false, true).Should().Contain("beskyttet");
        TestCaseRemoval.DeleteBlocker(Case("m1", review: TestCaseReviewState.Accepted), false, false).Should().Contain("gjennomgått");
        TestCaseRemoval.DeleteBlocker(Case("m1", review: TestCaseReviewState.NeedsClarification), false, false).Should().Contain("gjennomgått");
        TestCaseRemoval.DeleteBlocker(Case("m1") with { ReviewHistory = [new TestCaseReviewEvent(TestCaseReviewState.UnderReview, "anna", null, DateTimeOffset.UtcNow)] }, false, false)
            .Should().Contain("gjennomgått");
        TestCaseRemoval.DeleteBlocker(Case("m1") with { VerifiedAzureDevOpsTestCaseId = "4711" }, false, false).Should().Contain("Azure DevOps");
        TestCaseRemoval.DeleteBlocker(Case("m1", review: TestCaseReviewState.Excluded), false, false).Should().Contain("Ta med igjen");
        TestCaseRemoval.DeleteBlocker(Case("m1", review: TestCaseReviewState.Superseded), false, false).Should().Contain("erstattet");
        TestCaseRemoval.RemoveBlocker(Case("m1", review: TestCaseReviewState.Excluded)).Should().Contain("allerede fjernet");
        TestCaseRemoval.RemoveBlocker(Case("m1", review: TestCaseReviewState.Superseded)).Should().Contain("erstattet");
        TestCaseRemoval.RemoveBlocker(Case("m1", review: TestCaseReviewState.Accepted)).Should().BeNull();
    }

    [Fact]
    public void A_result_counts_for_the_case_or_its_whole_scenario_but_not_for_a_sibling()
    {
        var c = Case("c1", parent: "s1");
        TestCaseRemoval.OccurrenceKey(c).Should().Be("scenario:s1");
        TestCaseRemoval.OccurrenceKey(Case("m1")).Should().Be("case:m1");
        TestCaseRemoval.HasResults(c, new Dictionary<string, List<ScenarioExecutionEvent>> { ["scenario:s1"] = [Event("c1")] }).Should().BeTrue();
        TestCaseRemoval.HasResults(c, new Dictionary<string, List<ScenarioExecutionEvent>> { ["scenario:s1"] = [Event(null)] }).Should().BeTrue("a scenario-level result");
        TestCaseRemoval.HasResults(c, new Dictionary<string, List<ScenarioExecutionEvent>> { ["scenario:s1"] = [Event("c2")] }).Should().BeFalse();
        TestCaseRemoval.HasResults(c, new Dictionary<string, List<ScenarioExecutionEvent>>()).Should().BeFalse();
    }

    [Fact]
    public void Saving_keeps_superseded_cases_so_the_server_does_not_see_them_dropped()
    {
        var draft = new TestPlanDraft
        {
            Id = Guid.NewGuid(), GuideKey = "project:library", ProjectKey = "library", PlanName = "Plan", Revision = 2,
            Cases = [Case("c1", ScenarioSourceKind.ProjectDiscovery), Case("c0", ScenarioSourceKind.ProjectDiscovery, TestCaseReviewState.Superseded), Case("x1", ScenarioSourceKind.ProjectDiscovery, TestCaseReviewState.Excluded)],
        };
        P.ToSaveRequest(draft).ScenarioIds.Should().Contain(["c1", "c0", "x1"]);
    }

    [Fact]
    public void A_scenario_removed_from_a_plan_with_a_reason_is_not_an_open_gap()
    {
        const string path = "specs/001/spec.md";
        var spec = new OverviewSpecification(path, "Library", "001", [new OverviewScenario("a", "k1", "US1", "S", 1, "P1", "A"), new OverviewScenario("b", "k1", "US1", "S", 2, "P1", "B")]);
        var overview = new ManualTestingOverview
        {
            ProjectKey = "library", ScenariosAvailable = true, Specifications = [spec],
            RemovedCases = [new OverviewRemovedCase(Guid.NewGuid(), "Plan", "a1", "A", path, "a", "Dekket av en annen test")],
        };
        var drill = O.DrillDown(O.Of(overview, O.Scope.Project), O.Level.Project, "row.scenarios", "Library")!.Scenarios;
        drill.Single(d => d.Scenario.Identity == "a").Should().Match<O.DrillScenario>(d => d.Removed && !d.Open && !d.Covered);
        drill.Single(d => d.Scenario.Identity == "b").Open.Should().BeTrue();
    }
}
