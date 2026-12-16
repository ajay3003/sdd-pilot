using BirkNext.Reviews;
using BirkNext.TestEvidence;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps a saved developer-test review to the shared review page.</summary>
public static class DeveloperTestReviewFindings
{
    public static IReadOnlyList<ReviewFinding>? Findings(DevReviewPlanView? view)
    {
        if (view is null) return null;
        return [.. view.Groups.Select((group, index) => (group, index))
            .Where(x => NeedsAttention(x.group))
            .Select(x => Finding(x.group, x.index))];
    }

    public static ReviewCoverage? Coverage(DevReviewPlanView? view)
    {
        if (view is null) return null;
        var total = view.Groups.Count + view.NewGroups.Count;
        var evidenceAvailable = view.Current?.EvidenceMissing != true;
        var checkedCount = evidenceAvailable ? view.Groups.Count(g => g.Current is not null
            && !g.NeedsReassessment
            && !g.Clarifications.Any(c => !c.Resolved)
            && DeveloperReviewPresentation.StatusOf(g) is not (DevReviewStatus.NotReviewed or DevReviewStatus.PossibleGap or DevReviewStatus.NeedsClarification or DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed)) : 0;
        var gaps = new List<ReviewNotChecked>();
        if (!evidenceAvailable) gaps.Add(new("Recognized test evidence", "Re-import the source so the review can read its test evidence."));
        gaps.AddRange(view.Groups.Where(g => g.Current is null).Select(g => new ReviewNotChecked("Test group", "The group is not present in the current source version.")));
        gaps.AddRange(view.Groups.Where(g => g.Current is not null && (g.NeedsReassessment || g.Clarifications.Any(c => !c.Resolved)
            || DeveloperReviewPresentation.StatusOf(g) is DevReviewStatus.NotReviewed or DevReviewStatus.PossibleGap or DevReviewStatus.NeedsClarification or DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed))
            .Select(g => new ReviewNotChecked("Test group", "The current evidence still has an open review decision.")));
        if (view.NewGroups.Count > 0) gaps.Add(new("New test groups", "Add the new groups to this review before considering them covered."));
        if (total == 0) gaps.Add(new("Developer test groups", "No groups are included in this review."));
        return new ReviewCoverage(Math.Min(checkedCount, total), total) { Unit = "test groups", NotChecked = gaps };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(DevReviewPlanView? view)
    {
        if (view is null) return [];
        return [.. view.Groups.SelectMany((group, index) => new[]
        {
            new Diagram.DiagramNode(ModuleId(group.Planned.Module), group.Planned.Module, "Module", "Groups from this module"),
            new Diagram.DiagramNode(GroupId(group.Planned.GroupId), $"Test group {index + 1}", "Test group", group.Current?.TrackReason),
        }).DistinctBy(n => n.Id)];
    }

    public static IReadOnlyList<Diagram.DiagramEdge> Edges(DevReviewPlanView? view) => view is null ? []
        : [.. view.Groups.Select(g => new Diagram.DiagramEdge(ModuleId(g.Planned.Module), GroupId(g.Planned.GroupId), "contains"))];

    private static ReviewFinding Finding(DevReviewPlanGroupState group, int index)
    {
        var status = DeveloperReviewPresentation.StatusOf(group);
        var title = group.NeedsReassessment ? "Test evidence changed"
            : status switch
            {
                DevReviewStatus.NotReviewed => "Test group needs review",
                DevReviewStatus.PossibleGap => "Possible test coverage gap",
                DevReviewStatus.NeedsClarification => "Test scope needs clarification",
                DevReviewStatus.ManualTestProposed => "Manual test proposed",
                DevReviewStatus.TechnicalTestProposed => "Technical test proposed",
                _ => "Open test review question",
            };
        var severity = status is DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed ? ReviewSeverity.Low : ReviewSeverity.Medium;
        var evidence = new List<ReviewEvidence>();
        if (group.Current is { PrimaryFile.Length: > 0 } current) evidence.Add(new("Developer test source", current.PrimaryFile));
        if (group.Current is { } source)
            evidence.AddRange(source.Questions.SelectMany(q => q.Evidence).Distinct().Select(e => new ReviewEvidence("Source evidence", e)));
        if (group.Decision is { Rationale.Length: > 0 } decision) evidence.Add(new ReviewEvidence("Reviewer rationale", decision.Rationale));
        if (group.ReassessmentReason is { Length: > 0 } reason) evidence.Add(new ReviewEvidence("Why reassessment is needed", reason));
        return new ReviewFinding(group.Planned.GroupId, title, severity, DeveloperReviewPresentation.TrackTab(DeveloperReviewPresentation.TrackOf(group)))
        {
            Fix = status switch
            {
                DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed => "Add the proposed test to a test plan",
                DevReviewStatus.NeedsClarification => "Resolve the open question",
                DevReviewStatus.PossibleGap => "Confirm the gap and record the next step",
                _ => "Review this test group",
            },
            Tip = group.ReassessmentReason ?? group.Current?.TrackReason ?? "Review what the source evidence shows and record a decision.",
            Nodes = [ModuleId(group.Planned.Module), GroupId(group.Planned.GroupId)],
            Evidence = evidence,
        };
    }

    private static bool NeedsAttention(DevReviewPlanGroupState group) =>
        group.NeedsReassessment || group.Clarifications.Any(c => !c.Resolved) || DeveloperReviewPresentation.StatusOf(group) is
            DevReviewStatus.NotReviewed or DevReviewStatus.PossibleGap or DevReviewStatus.NeedsClarification or DevReviewStatus.ManualTestProposed or DevReviewStatus.TechnicalTestProposed;

    private static string ModuleId(string module) => "module:" + module;
    private static string GroupId(string group) => "group:" + group;
}
