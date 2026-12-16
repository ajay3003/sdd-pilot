using BirkNext.Parquet;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps Parquet validation, requirement, schema and baseline results to the shared review model.</summary>
public static class ParquetReviewFindings
{
    private static readonly (string Id, string Label)[] Areas =
    [
        ("dataset", "Dataset"), ("schema", "Schema"), ("data", "Data"),
        ("business-rules", "Business rules"), ("requirements", "Requirements"),
        ("e2e-evidence", "End-to-end evidence"), ("baseline", "Baseline"),
    ];

    public static IReadOnlyList<ReviewFinding>? Findings(ParquetQualityResult? result, ParquetBaselineResult? baseline)
    {
        if (result is null && baseline is null) return null;
        var findings = new List<ReviewFinding>();
        if (result is not null)
        {
            findings.AddRange(result.Dimensions.Where(d => d.State != QualityState.Pass).Select(DimensionFinding));
            if (result.Validation is { } validation)
                findings.AddRange(validation.Results.Where(r => r.Outcome != ParquetRuleOutcome.Pass).Select(RuleFinding));
            findings.AddRange(result.Coverage.Where(c => c.Status is RequirementStatus.CoveredFail or RequirementStatus.Blocked or RequirementStatus.NotAssessed or RequirementStatus.NotSupported)
                .Select(RequirementFinding));
            findings.AddRange(result.Schema.Findings.Where(f => f.Kind != SchemaFindingKind.Match && f.Severity != "Info").Select(SchemaFinding));
        }
        if (baseline is { } comparison)
            findings.AddRange(comparison.Assessment.Findings.Where(f => f.Class is BaselineClass.Regression or BaselineClass.Incompatible or BaselineClass.Inconclusive or BaselineClass.NotComparable)
                .Select(BaselineFinding));
        return findings;
    }

    public static ReviewCoverage? Coverage(ParquetQualityResult? result, IReadOnlyList<ParquetRule> rules)
    {
        if (result is null) return null;
        var gaps = new List<ReviewNotChecked>();
        int total;
        int checkedCount;
        if (result.Coverage.Count > 0)
        {
            total = result.Coverage.Count;
            checkedCount = result.Coverage.Count(c => c.Status is RequirementStatus.CoveredPass or RequirementStatus.CoveredFail or RequirementStatus.NotApplicable);
            gaps.AddRange(result.Coverage.Where(c => c.Status is RequirementStatus.NotAssessed or RequirementStatus.Blocked or RequirementStatus.NotSupported)
                .Select(c => new ReviewNotChecked("Dataset requirement", c.Reason.Length > 0 ? c.Reason : "This requirement was not assessed.")));
        }
        else
        {
            var applicable = rules.Where(r => r.Review != RuleReviewState.Rejected).ToList();
            total = applicable.Count;
            var results = result.Validation?.Results.ToDictionary(r => r.RuleId, StringComparer.Ordinal) ?? new Dictionary<string, ParquetRuleResult>(StringComparer.Ordinal);
            checkedCount = applicable.Count(r => results.TryGetValue(r.Id, out var check) && check.Outcome is ParquetRuleOutcome.Pass or ParquetRuleOutcome.Fail);
            gaps.AddRange(applicable.Where(r => !results.ContainsKey(r.Id)).Select(r => new ReviewNotChecked("Validation rule", r.Review == RuleReviewState.NeedsReview
                ? "A test lead must approve this rule before it can run."
                : "This rule has not run yet.")));
            gaps.AddRange(applicable.Where(r => results.TryGetValue(r.Id, out var check) && check.Outcome == ParquetRuleOutcome.Inconclusive)
                .Select(_ => new ReviewNotChecked("Validation rule", "The rule result was inconclusive.")));
        }
        var waiting = rules.Count(r => r.Review == RuleReviewState.NeedsReview);
        if (waiting > 0 && result.Coverage.Count > 0)
            gaps.Add(new("Business rules", $"{waiting} generated rule(s) await approval and are not assessed."));
        if (total == 0) gaps.Add(new("Dataset checks", "No contract requirements or validation rules were checked."));
        return new ReviewCoverage(Math.Min(checkedCount, total), total) { Unit = result.Coverage.Count > 0 ? "requirements" : "rules", NotChecked = gaps };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(ParquetQualityResult? result)
    {
        if (result is null) return [];
        var nodes = Areas.Where(a => a.Id != "baseline").Select(a => new Diagram.DiagramNode(a.Id, a.Label, "Dataset review"));
        return [.. nodes];
    }

    public static IReadOnlyList<Diagram.DiagramEdge> Edges(ParquetQualityResult? result) => result is null ? []
        : [new("dataset", "schema", "checks"), new("dataset", "data", "checks"), new("dataset", "business-rules", "checks"),
           new("dataset", "requirements", "checks"), new("dataset", "e2e-evidence", "checks")];

    private static ReviewFinding DimensionFinding(QualityDimension dimension)
    {
        var failed = dimension.State == QualityState.Fail;
        return new("dimension:" + Key(dimension.Name), failed ? "Quality check failed" : "Quality check needs review",
            failed ? ReviewSeverity.High : ReviewSeverity.Medium, dimension.Name)
        {
            Fix = failed ? "Correct the dataset and validate again" : "Complete the missing quality check",
            Tip = dimension.Reason,
            Nodes = [NodeFor(dimension.Name)],
            Evidence = [new("The quality check did not pass or was not assessed.")],
        };
    }

    private static ReviewFinding RuleFinding(ParquetRuleResult rule)
    {
        var severity = rule.Outcome == ParquetRuleOutcome.Fail ? Severity(rule.Severity) : ReviewSeverity.Medium;
        var area = rule.Scope.Contains("schema", StringComparison.OrdinalIgnoreCase) ? "Schema" : "Business rules";
        return new("rule:" + rule.RuleId, rule.Outcome == ParquetRuleOutcome.Fail ? "Validation check failed" : "Validation check inconclusive", severity, area)
        {
            Fix = "Review the check and correct the dataset",
            Tip = rule.Explanation,
            Nodes = [area == "Schema" ? "schema" : "business-rules"],
            Evidence = [new(rule.Outcome == ParquetRuleOutcome.Fail ? "A validation check reported a mismatch." : "The validation check could not reach a conclusion.")],
        };
    }

    private static ReviewFinding RequirementFinding(RequirementCoverage requirement)
    {
        var severity = requirement.Status switch
        {
            RequirementStatus.CoveredFail => ReviewSeverity.High,
            RequirementStatus.NotSupported => ReviewSeverity.Low,
            _ => ReviewSeverity.Medium,
        };
        var title = requirement.Status switch
        {
            RequirementStatus.CoveredFail => "Dataset requirement failed",
            RequirementStatus.NotSupported => "Requirement type is unsupported",
            _ => "Requirement needs assessment",
        };
        return new("requirement:" + requirement.RequirementId, title, severity, "Requirements")
        {
            Fix = requirement.Status == RequirementStatus.CoveredFail ? "Correct the dataset to meet the requirement" : "Review how this requirement can be assessed",
            Tip = requirement.Reason,
            Nodes = ["requirements"],
            Evidence = [new(requirement.Status == RequirementStatus.CoveredFail ? "The requirement was not satisfied." : "The requirement is not fully assessed.")],
        };
    }

    private static ReviewFinding SchemaFinding(SchemaFinding finding)
    {
        var severity = Severity(finding.Severity);
        return new("schema:" + Key(finding.Column + ":" + finding.Kind), "Dataset schema needs review", severity, "Schema")
        {
            Fix = "Review the schema mapping and validate again",
            Tip = finding.Explanation,
            Nodes = ["schema"],
            Evidence = [new("The dataset schema differs from the selected contract.")],
        };
    }

    private static ReviewFinding BaselineFinding(BaselineFinding finding)
    {
        var severity = finding.Class is BaselineClass.Regression or BaselineClass.Incompatible ? ReviewSeverity.High : ReviewSeverity.Medium;
        return new("baseline:" + Key(finding.Area + ":" + finding.Subject), "Baseline comparison needs review", severity, "Baseline")
        {
            Fix = "Review the change against the selected baseline",
            Tip = finding.Reason,
            Nodes = ["dataset"],
            Evidence = [new("A baseline difference was detected.")],
        };
    }

    private static ReviewSeverity Severity(string severity) => severity.Trim().ToUpperInvariant() switch
    {
        "CRITICAL" => ReviewSeverity.Critical,
        "HIGH" => ReviewSeverity.High,
        "LOW" => ReviewSeverity.Low,
        "INFO" => ReviewSeverity.Info,
        _ => ReviewSeverity.Medium,
    };

    private static string NodeFor(string name) => name.Contains("schema", StringComparison.OrdinalIgnoreCase) ? "schema"
        : name.Contains("data", StringComparison.OrdinalIgnoreCase) ? "data"
        : name.Contains("business", StringComparison.OrdinalIgnoreCase) ? "business-rules"
        : name.Contains("e2e", StringComparison.OrdinalIgnoreCase) || name.Contains("evidence", StringComparison.OrdinalIgnoreCase) ? "e2e-evidence" : "dataset";

    private static string Key(string value) => string.Concat(value.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')).Trim('-');
}
