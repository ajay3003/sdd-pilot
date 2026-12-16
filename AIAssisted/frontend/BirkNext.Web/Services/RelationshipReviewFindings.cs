using BirkNext.Interpretation;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps the canonical relationship decision queue to the shared review presentation.</summary>
public static class RelationshipReviewFindings
{
    public static IReadOnlyList<ReviewFinding>? Findings(ReviewQueueView? queue)
    {
        if (queue?.InterpretationId is null) return null;
        return [.. queue.Page.Items.Select(item => new ReviewFinding(item.ReviewItemId, Title(item.Type),
            item.Type == ReviewItemType.IdentityConflict ? ReviewSeverity.High : ReviewSeverity.Medium,
            CorrelationPresentation.TypeLabel(item.Relation?.Source.Type ?? item.Subject?.Type ?? CanonicalEntityType.System))
        {
            Fix = "Review and record a decision",
            Tip = item.Reason,
            Nodes = NodesFor(item).Select(n => n.Id).ToList(),
            Evidence = [new ReviewEvidence(item.Reason), new ReviewEvidence($"Rule {item.RuleId}")],
        })];
    }

    public static ReviewCoverage? Coverage(ReviewQueueView? queue, CanonicalSummaryView? summary)
    {
        if (queue?.InterpretationId is null || summary?.InterpretationId is null) return null;
        var total = summary.Decisions + summary.Suggestions;
        var checkedCount = queue.Page.Items.Count;
        var notChecked = checkedCount < total
            ? new[] { new ReviewNotChecked("Other relationship decisions", "Load the remaining review queue items to include them in this summary.") }
            : [];
        return new ReviewCoverage(Math.Min(checkedCount, total), total) { Unit = "relationship decisions", NotChecked = notChecked };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(ReviewQueueView? queue) => queue is null ? []
        : [.. queue.Page.Items.SelectMany(NodesFor).DistinctBy(n => n.Id)];

    public static IReadOnlyList<Diagram.DiagramEdge> Edges(ReviewQueueView? queue) => queue is null ? []
        : [.. queue.Page.Items.SelectMany(item => Relations(item).Select(r => new Diagram.DiagramEdge(r.Source.Id.ToString(), r.Target.Id.ToString(), r.Type.ToString())))];

    private static IEnumerable<Diagram.DiagramNode> NodesFor(ReviewItemView item) => Relations(item).SelectMany(r => new[]
    {
        new Diagram.DiagramNode(r.Source.Id.ToString(), r.Source.DisplayName, r.Source.Type.ToString(), r.Source.SourceIdentity),
        new Diagram.DiagramNode(r.Target.Id.ToString(), r.Target.DisplayName, r.Target.Type.ToString(), r.Target.SourceIdentity),
    });

    private static IEnumerable<CanonicalRelationView> Relations(ReviewItemView item) =>
        (item.Relation is null ? Enumerable.Empty<CanonicalRelationView>() : [item.Relation]).Concat(item.Candidates ?? []);

    private static string Title(ReviewItemType type) => type switch
    {
        ReviewItemType.IdentityConflict => "Identity conflict",
        ReviewItemType.StaleDecision => "Decision needs review",
        ReviewItemType.AliasConfirmation => "Alias needs confirmation",
        ReviewItemType.CapabilityRelation => "Capability relationship",
        ReviewItemType.SourceSymbol => "Source relationship",
        ReviewItemType.TestLink => "Test relationship",
        ReviewItemType.ContractVersion => "Contract version",
        ReviewItemType.StoryReference => "Story reference",
        ReviewItemType.ScenarioCoverage => "Scenario coverage",
        _ => "Relationship decision",
    };
}
