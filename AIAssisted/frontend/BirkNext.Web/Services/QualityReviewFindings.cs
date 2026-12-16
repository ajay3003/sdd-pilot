using BirkNext.Reviews;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>Maps Document Quality Review's aggregated findings and pack coverage to ReviewPage.</summary>
public static class QualityReviewFindings
{
    public sealed record FindingInput(string Id, string Title, string Severity, string Area, string? Description,
        string? Fix, IReadOnlyList<string> SourcePacks);

    public static IReadOnlyList<ReviewFinding> Findings(IEnumerable<FindingInput>? findings) => findings is null ? []
        : [.. findings.Select(f => new ReviewFinding(f.Id, Short(f.Title), Severity(f.Severity), f.Area)
        {
            Tip = string.IsNullOrWhiteSpace(f.Description) ? null : f.Description,
            Fix = string.IsNullOrWhiteSpace(f.Fix) ? "Review the pack details" : f.Fix,
            Nodes = [.. f.SourcePacks.Select(NodeId).Distinct()],
            Evidence = [.. f.SourcePacks.Distinct().Select(pack => new ReviewEvidence($"Found by {pack}"))],
        })];

    public static ReviewCoverage? Coverage(QualityReviewReport? report)
    {
        if (report is null) return null;
        var notChecked = report.PackResults.Where(p => p.Error is not null || !p.Assessed)
            .Select(p => new ReviewNotChecked(p.PackName, p.Error ?? p.NotAssessedReason ?? "This pack had no evidence to assess.")).ToList();
        notChecked.AddRange(report.ScopeLimitations.Select(reason => new ReviewNotChecked("Document scope", reason)));
        return new ReviewCoverage(report.PackResults.Count(p => p.Error is null && p.Assessed), report.PackResults.Count)
        {
            Unit = "review packs",
            NotChecked = notChecked,
        };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(QualityReviewReport? report) => report is null ? []
        : [.. report.PackResults.Select(p => new Diagram.DiagramNode(NodeId(p.PackName), p.PackName, p.PackGroup,
            $"{p.Critical + p.High + p.Medium + p.Low} findings"))];

    private static string NodeId(string pack) => "pack:" + pack;

    private static ReviewSeverity Severity(string severity) => severity.ToLowerInvariant() switch
    {
        "critical" => ReviewSeverity.Critical,
        "high" or "error" => ReviewSeverity.High,
        "medium" or "warning" => ReviewSeverity.Medium,
        "info" => ReviewSeverity.Info,
        _ => ReviewSeverity.Low,
    };

    private static string Short(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? text : string.Join(" ", words.Take(5)) + "…";
    }
}
