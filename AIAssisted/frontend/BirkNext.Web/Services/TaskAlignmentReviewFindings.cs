using BirkNext.Reviews;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>Maps deterministic task alignment results to the shared review presentation.</summary>
public static class TaskAlignmentReviewFindings
{
    public static IReadOnlyList<ReviewFinding>? Findings(AlignmentReport? report)
    {
        if (report is null) return null;
        return [.. report.Findings.Where(f => f.IsFinding).Select(f => new ReviewFinding(
            f.TaskId, f.Title, f.Status == AlignmentStatus.PossibleDeviation ? Severity(f.Risk) : ReviewSeverity.Medium,
            f.AffectedAreas.Count == 0 ? "Task alignment" : string.Join(", ", f.AffectedAreas.Take(2).Select(TaskTopicTaxonomy.Label)))
        {
            Fix = f.RecommendedAction,
            Tip = f.Reason,
            Nodes = [.. f.AffectedAreas.Select(a => a.ToString()).Distinct()],
            Evidence = Evidence(f),
        })];
    }

    public static ReviewCoverage? Coverage(AlignmentReport? report)
    {
        if (report is null) return null;
        return report.TotalTasks == 0
            ? new ReviewCoverage(0, 1) { Unit = "tasks", NotChecked = [new("Task artifact", "No tasks were found to classify.")] }
            : new ReviewCoverage(report.TotalTasks, report.TotalTasks) { Unit = "tasks" };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(AlignmentReport? report) => report is null ? []
        : [.. report.Findings.SelectMany(f => f.AffectedAreas).Distinct().Select(area => new Diagram.DiagramNode(
            area.ToString(), TaskTopicTaxonomy.Label(area), "area", "Tasks classified in this area"))];

    private static IReadOnlyList<ReviewEvidence> Evidence(TaskFinding finding)
    {
        var evidence = new List<ReviewEvidence> { new("Task " + finding.TaskId) };
        evidence.AddRange(finding.Matches.Select(m => new ReviewEvidence($"{m.MatchType}: {m.ItemId} — {m.Title}")));
        evidence.AddRange(finding.UnresolvedReferences.Select(id => new ReviewEvidence("Unresolved reference: " + id)));
        if (finding.Deviation is { } deviation)
            evidence.Add(new ReviewEvidence($"Possible deviation: {deviation.TaskSays}; {deviation.AuthoredReference}: {deviation.AuthoredSays}"));
        return evidence;
    }

    private static ReviewSeverity Severity(AlignmentRisk risk) => risk switch
    {
        AlignmentRisk.High => ReviewSeverity.High,
        AlignmentRisk.Medium => ReviewSeverity.Medium,
        _ => ReviewSeverity.Low,
    };
}
