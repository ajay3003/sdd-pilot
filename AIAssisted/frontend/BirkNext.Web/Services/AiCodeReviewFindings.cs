using BirkNext.AiCodeReview;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps one stored Code Risk Review result to the shared ReviewPage model.</summary>
public static class AiCodeReviewFindings
{
    public static IReadOnlyList<string> Evidence(AiCodeReviewResult? result) => result is null ? []
        : [.. (result.Languages ?? []).Where(l => l.Supported && l.Files > 0).Select(l => l.Language).Distinct(StringComparer.OrdinalIgnoreCase)];

    public static IReadOnlyList<string> EvidenceLimits(AiCodeReviewResult? result) => result is null ? []
        : [.. (result.Languages ?? []).Where(l => !l.Supported && l.Files > 0)
            .Select(l => $"{l.Language} analyzer unsupported")];

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(AiCodeReviewResult? result) => result is null ? []
        : [.. result.Categories.Select(c => new Diagram.DiagramNode(c.Category.ToString(), AiCodeReviewText.Label(c.Category), "category",
            c.Explanation ?? c.AssessedScope))];

    public static IReadOnlyList<ReviewFinding> Findings(AiCodeReviewResult? result)
    {
        if (result is null) return [];
        var groups = CodeRiskTriage.Groups(result.Findings);
        return [.. groups.SelectMany(group => group.Rules.SelectMany(rule => rule.Findings.Select(f =>
        {
            var locations = f.Locations.Take(15).Select(location => new ReviewEvidence("Source location", location.File, location.Line)).ToList();
            locations.Insert(0, new ReviewEvidence("Rule " + AiCodeReviewText.DisplayId(f.RuleId)));
            locations.AddRange(f.EvidenceSources.Distinct().Select(source => new ReviewEvidence(SourceLabel(source))));
            if (locations.Count == 0) locations.Add(new ReviewEvidence("Source analysis result"));
            var explanation = string.Join(" ", new[] { f.Description, f.Rationale, f.Limitation }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (explanation.Length > 0) locations.Add(new ReviewEvidence("Finding context: " + explanation));
            return new ReviewFinding(f.LogicalId.Length > 0 ? f.LogicalId : f.RuleId, rule.Title, Severity(f.Severity), group.Label)
            {
                Nodes = [group.Category.ToString()],
                Evidence = locations,
                Fix = string.IsNullOrWhiteSpace(f.Recommendation) ? null : f.Recommendation,
                Tip = explanation.Length == 0 ? null : explanation,
            };
        })))];
    }

    public static ReviewCoverage? Coverage(AiCodeReviewResult? result)
    {
        if (result is null) return null;
        var rows = CodeRiskTriage.Coverage(result);
        var checkedRows = rows.Count(row => row.Status == CodeRiskCoverageStatus.Ready);
        return new ReviewCoverage(checkedRows, rows.Count)
        {
            Unit = "evidence areas",
            NotChecked = [.. rows.Where(row => row.Status != CodeRiskCoverageStatus.Ready)
                .Select(row => new ReviewNotChecked(row.Evidence, Explain(row)))],
        };
    }

    public static bool Matches(ReviewFinding finding, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var term = query.Trim();
        return finding.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
            || finding.Area.Contains(term, StringComparison.OrdinalIgnoreCase)
            || finding.Id.Contains(term, StringComparison.OrdinalIgnoreCase)
            || finding.Evidence.Any(e => e.Text.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (e.File?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                || e.Text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    public static ReviewSeverity Severity(AiFindingSeverity severity) => severity switch
    {
        AiFindingSeverity.High => ReviewSeverity.High,
        AiFindingSeverity.Medium => ReviewSeverity.Medium,
        AiFindingSeverity.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static string Explain(CodeRiskCoverageRow row) => string.IsNullOrWhiteSpace(row.Impact)
        ? row.Detail
        : $"{row.Detail} · affects {row.Impact}";

    private static string SourceLabel(AiEvidenceSource source) => source switch
    {
        AiEvidenceSource.SnapshotDiff => "Snapshot diff",
        AiEvidenceSource.GeneratedDocumentation => "Generated documentation",
        AiEvidenceSource.Runtime => "Runtime evidence",
        _ => source.ToString(),
    };
}
