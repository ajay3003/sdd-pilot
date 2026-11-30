using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Technical Testing V3 (2026-11-28): how a decision carried from an earlier import of the same application is read in the browser — it applies
/// only when Carried, a decision of this import (also «back to the suggestion») always wins, and states other than Carried apply to nothing.
/// </summary>
public sealed class InheritedTestKindTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

    private static InheritedTestKindDecision Carried(string id, ScenarioTestKind kind, TestKindContinuity state = TestKindContinuity.Carried) =>
        new(state == TestKindContinuity.Carried ? id : null, "tss-" + id, kind, null, "anna", At, "import:v1", "v1::" + id, state);

    [Fact]
    public void A_carried_decision_applies_and_says_where_it_came_from()
    {
        var doc = new StoryGroupingDocument { InheritedTestKinds = [Carried("a", ScenarioTestKind.Technical)] };
        StoryGroupingEngine.TestKindDecision(doc, "a").Should().Match<ScenarioTestKindDecision>(d => d.Kind == ScenarioTestKind.Technical && d.InheritedFrom == "import:v1" && d.By == "anna");
        StoryGroupingEngine.TestKindDecisions(doc).Should().Equal(new Dictionary<string, ScenarioTestKind> { ["a"] = ScenarioTestKind.Technical });
    }

    [Fact]
    public void This_imports_decision_wins_including_back_to_the_suggestion()
    {
        var doc = new StoryGroupingDocument
        {
            TestKinds = [new() { ScenarioId = "a", Kind = ScenarioTestKind.Manual, By = "bo", At = At }, new() { ScenarioId = "b", Kind = null, By = "bo", At = At }],
            InheritedTestKinds = [Carried("a", ScenarioTestKind.Technical), Carried("b", ScenarioTestKind.Both)],
        };
        StoryGroupingEngine.TestKindDecision(doc, "a")!.InheritedFrom.Should().BeNull();
        StoryGroupingEngine.TestKindDecision(doc, "b").Should().BeNull();
        StoryGroupingEngine.TestKindDecisions(doc).Should().Equal(new Dictionary<string, ScenarioTestKind> { ["a"] = ScenarioTestKind.Manual });
    }

    [Theory]
    [InlineData(TestKindContinuity.NotInThisImport)]
    [InlineData(TestKindContinuity.Ambiguous)]
    [InlineData(TestKindContinuity.IdentityUnknown)]
    public void A_decision_that_could_not_be_carried_applies_to_nothing(TestKindContinuity state)
    {
        var doc = new StoryGroupingDocument { InheritedTestKinds = [Carried("a", ScenarioTestKind.Technical, state)] };
        StoryGroupingEngine.TestKindDecisions(doc).Should().BeEmpty();
        StoryGroupingEngine.TestKindDecision(doc, "a").Should().BeNull();
    }

    [Fact]
    public void A_carried_decision_is_never_written_back_with_the_document()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new ScenarioTestKindDecision { ScenarioId = "a", Kind = ScenarioTestKind.Both });
        json.ToLowerInvariant().Should().NotContain("inheritedfrom");
    }
}
