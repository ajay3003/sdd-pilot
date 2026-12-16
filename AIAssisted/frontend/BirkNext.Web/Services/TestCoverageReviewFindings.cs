using BirkNext.Reviews;
using BirkNext.TestCoverage;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Adapts one Test Coverage result to ReviewPage findings and evidence coverage.</summary>
public static class TestCoverageReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(TestCoverageReviewResult? result)
    {
        if (result is null) return [];
        var findings = result.Gaps.Select(gap => new ReviewFinding(
            string.IsNullOrWhiteSpace(gap.Id) ? $"gap:{gap.Kind}:{gap.Title}" : gap.Id,
            ShortTitle(gap.Title),
            gap.Attention == "Needs attention" ? ReviewSeverity.Medium : ReviewSeverity.Low,
            Area(gap.Kind))
        {
            Fix = ShortAction(gap.Attention == "Needs attention" ? "Review this test gap" : "Review the evidence limit"),
            Tip = gap.Explanation,
            Evidence = [.. gap.Evidence.Select(item => new ReviewEvidence(item)).Append(new ReviewEvidence(string.Join(", ", gap.Subjects)))
                .Where(e => !string.IsNullOrWhiteSpace(e.Text))],
            Nodes = [$"gap:{gap.Kind}"],
        }).ToList();

        findings.AddRange(result.Overlaps.Where(overlap => overlap.Kind == OverlapKind.NeedsTesterReview && overlap.ReviewerDecision is null)
            .Select(overlap => new ReviewFinding($"overlap:{overlap.Id}", "Possible test overlap", ReviewSeverity.Medium, "QA comparison")
            {
                Fix = "Review the possible overlap",
                Tip = overlap.Recommendation,
                Evidence = [new ReviewEvidence(overlap.QaTitle), .. overlap.Reasons.Select(reason => new ReviewEvidence(reason)), .. overlap.Different.Select(detail => new ReviewEvidence(detail))],
                Nodes = ["gap:NeedsTesterReview"],
            }));
        return findings;
    }

    public static ReviewCoverage? Coverage(TestCoverageReviewResult? result)
    {
        if (result is null) return null;
        var notChecked = result.Limitations.Concat(result.DiscoveryLimitations)
            .Concat(result.Inventory.Unsupported.Select(item => $"{item.Language}: {item.Framework}"))
            .Where(text => !string.IsNullOrWhiteSpace(text)).Distinct(StringComparer.Ordinal).ToList();
        if (result.Partial && notChecked.Count == 0)
            notChecked.Add("Some test and execution evidence was not available to this review.");
        return new ReviewCoverage(Math.Min(result.Inventory.TestsAnalyzed, result.Inventory.TestsDiscovered), result.Inventory.TestsDiscovered)
        {
            Unit = "tests",
            NotChecked = [.. notChecked.Select(text => new ReviewNotChecked("Test evidence", text))],
        };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(TestCoverageReviewResult? result) => result is null ? []
        : [.. result.Gaps.Select(gap => gap.Kind).Distinct().Select(kind => new Diagram.DiagramNode($"gap:{kind}", Area(kind), "evidence area"))];

    private static string Area(GapKind kind) => kind switch
    {
        GapKind.NoTestEvidence or GapKind.UnitOnly or GapKind.MockOnly or GapKind.NewComponentWithoutTests => "Test depth",
        GapKind.JourneyStepNotVerified => "Integration journeys",
        GapKind.RequirementWithoutTests => "Requirements",
        GapKind.SkippedTests => "Skipped tests",
        GapKind.AuthorizationHappyPathOnly => "Authorization",
        GapKind.RetryNotTested => "Retries",
        GapKind.ChangedWithoutTestChange => "Changed code",
        GapKind.UnsupportedTests => "Unsupported tests",
        _ => "QA comparison",
    };

    private static string ShortTitle(string title)
    {
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? title : string.Join(" ", words.Take(5)) + "…";
    }

    private static string ShortAction(string action)
    {
        var words = action.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 12 ? action : string.Join(" ", words.Take(11)) + "…";
    }
}
