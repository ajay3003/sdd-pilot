using BirkNext.Interpretation;
using BirkNext.Reviews;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class RelationshipReviewFindingsTests
{
    [Fact]
    public void Findings_and_coverage_are_null_before_an_interpretation_exists()
    {
        var queue = Queue(null, []);

        RelationshipReviewFindings.Findings(queue).Should().BeNull();
        RelationshipReviewFindings.Coverage(queue, null).Should().BeNull();
    }

    [Fact]
    public void Identity_conflicts_are_high_findings_with_diagram_relationships()
    {
        var interpretation = Guid.NewGuid();
        var item = Conflict(interpretation);
        var queue = Queue(interpretation, [item]);

        var finding = RelationshipReviewFindings.Findings(queue)!.Should().ContainSingle().Subject;
        finding.Severity.Should().Be(ReviewSeverity.High);
        finding.Title.Should().Be("Identity conflict");
        finding.Nodes.Should().Contain([item.Relation!.Source.Id.ToString(), item.Relation.Target.Id.ToString()]);
        RelationshipReviewFindings.Edges(queue).Should().ContainSingle();
    }

    [Fact]
    public void Missing_queue_pages_make_coverage_partial()
    {
        var interpretation = Guid.NewGuid();
        var item = Conflict(interpretation);
        var queue = Queue(interpretation, [item]) with
        {
            Decisions = 3,
            Page = new CanonicalPage<ReviewItemView>([item], 3, 0, 20),
        };
        var summary = Summary(interpretation, decisions: 3);

        var coverage = RelationshipReviewFindings.Coverage(queue, summary)!;
        coverage.Checked.Should().Be(1);
        coverage.Total.Should().Be(3);
        coverage.Partial.Should().BeTrue();
        coverage.NotChecked.Should().ContainSingle();
    }

    private static ReviewQueueView Queue(Guid? interpretation, IReadOnlyList<ReviewItemView> items) =>
        new(items.Count, 0, new Dictionary<ReviewItemType, int>(), new Dictionary<ReviewItemType, int>(),
            new CanonicalPage<ReviewItemView>(items, items.Count, 0, 20), interpretation);

    private static ReviewItemView Conflict(Guid interpretation)
    {
        var now = DateTimeOffset.UtcNow;
        var source = new CanonicalEntityView(Guid.NewGuid(), CanonicalEntityType.Requirement, "requirement:a", "Requirement A", "A", "declared", null, new Dictionary<string, string>(), now, now);
        var target = new CanonicalEntityView(Guid.NewGuid(), CanonicalEntityType.Requirement, "requirement:b", "Requirement B", "B", "declared", null, new Dictionary<string, string>(), now, now);
        var relation = new CanonicalRelationView(Guid.NewGuid(), "relation:a:b", source, target, CanonicalRelationType.SameAs,
            RelationResolution.Ambiguous, RelationResolution.Ambiguous, CorrelationConfidence.High, "identity/1", "1", [], "fingerprint",
            "Two declarations disagree.", RelationReviewState.Conflict, null, true);
        return new ReviewItemView("item-1", ReviewItemKind.Decision, ReviewItemType.IdentityConflict, 0, "Two declarations disagree.",
            ReviewTargetKind.Relation, relation.RelationKey, relation, null, source, [], "identity/1", "1", "Pending", interpretation, now, null);
    }

    private static CanonicalSummaryView Summary(Guid interpretation, int decisions) =>
        new("qa", interpretation, DateTimeOffset.UtcNow, [], new Dictionary<string, int>(), new Dictionary<string, int>(), 0, 0, decisions, 0,
            new CanonicalContractCounts(0, 0, 0, 0, 0), [], [], decisions, 0);
}
