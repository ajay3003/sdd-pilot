using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Plain adapter input for the shared Change Impact Review template.</summary>
public sealed record AiChangeReviewResult(
    string OverallRisk,
    IReadOnlyList<AiChangeReviewItem> Requirements,
    IReadOnlyList<AiChangeReviewItem> Tests,
    IReadOnlyList<string> CoverageGaps,
    IReadOnlyList<AiChangeReviewItem> RegressionTests,
    string? RegressionScope,
    string? Reasoning);

public sealed record AiChangeReviewItem(string Id, string Title, string Detail, string? Risk = null);

/// <summary>Maps AI impact suggestions to shared findings; the template owns summary and readiness.</summary>
public static class AiChangeReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(AiChangeReviewResult? report)
    {
        if (report is null) return [];
        var findings = new List<ReviewFinding>();
        foreach (var item in report.Requirements)
        {
            var node = "requirement-" + item.Id;
            findings.Add(new ReviewFinding(node, ShortTitle("Requirement", item.Title), Severity(item.Risk), "Requirements")
            {
                Nodes = [node],
                Evidence = Evidence("Requirement " + item.Id, item.Title, item.Detail),
                Fix = "Check the requirement and its linked tests.",
            });
        }
        foreach (var item in report.Tests)
        {
            var node = "test-" + item.Id;
            findings.Add(new ReviewFinding(node, ShortTitle("Test", item.Title), ReviewSeverity.Medium, "Tests")
            {
                Nodes = [node],
                Evidence = Evidence("Test " + item.Id, item.Title, item.Detail),
                Fix = "Run this test against the change.",
            });
        }
        for (var i = 0; i < report.CoverageGaps.Count; i++)
        {
            findings.Add(new ReviewFinding("gap-" + i, "Coverage gap", ReviewSeverity.Medium, "Coverage")
            {
                Evidence = [new ReviewEvidence(report.CoverageGaps[i])],
                Fix = "Add or review tests for this gap.",
            });
        }
        if (Enum.TryParse<ReviewSeverity>(report.OverallRisk, true, out var overall) && overall != ReviewSeverity.Info)
        {
            findings.Add(new ReviewFinding("overall-risk", "Overall change risk", overall, "Change")
            {
                Evidence = Evidence(report.Reasoning, report.RegressionScope),
                Fix = overall is ReviewSeverity.High or ReviewSeverity.Critical
                    ? "Review the impact before accepting the change."
                    : "Confirm the suggested scope and test the change.",
            });
        }
        return findings;
    }

    public static ReviewCoverage? Coverage(AiChangeReviewResult? report) => report is null ? null : new ReviewCoverage(0, 1)
    {
        Unit = "execution checks",
        NotChecked = [new ReviewNotChecked("Test execution", "This analysis suggests a regression scope; it does not run tests or verify outcomes.")],
    };

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(AiChangeReviewResult? report)
    {
        if (report is null) return [];
        return [.. report.Requirements.Select(item => new Diagram.DiagramNode("requirement-" + item.Id, item.Title, "requirement", item.Detail)),
            .. report.Tests.Select(item => new Diagram.DiagramNode("test-" + item.Id, item.Title, "test", item.Detail))];
    }

    public static ReviewSeverity Severity(string? risk) => risk?.Trim().ToLowerInvariant() switch
    {
        "high" => ReviewSeverity.High,
        "medium" => ReviewSeverity.Medium,
        "low" => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static IReadOnlyList<ReviewEvidence> Evidence(params string?[] items) =>
        [.. items.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => new ReviewEvidence(item!))];

    private static string ShortTitle(string kind, string title)
    {
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" ", new[] { kind }.Concat(words.Take(5)));
    }
}
