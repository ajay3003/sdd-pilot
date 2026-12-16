using BirkNext.Parquet;
using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

public sealed class ParquetReviewFindingsTests
{
    [Fact]
    public void Findings_and_coverage_are_absent_before_validation()
    {
        ParquetReviewFindings.Findings(null, null).Should().BeNull();
        ParquetReviewFindings.Coverage(null, []).Should().BeNull();
        ParquetReviewFindings.Nodes(null).Should().BeEmpty();
        ParquetReviewFindings.Edges(null).Should().BeEmpty();
    }

    [Fact]
    public void Failed_quality_checks_and_requirements_become_findings()
    {
        var result = new ParquetQualityResult
        {
            Dimensions = [new("Data valid", QualityState.Fail, "A required rule failed.")],
            Coverage = [new RequirementCoverage { RequirementId = "REQ-1", Text = "A valid dataset", Status = RequirementStatus.CoveredFail, Reason = "A required value is missing." }],
            Validation = new ParquetValidation("rules", 1,
                [new ParquetRuleResult("rule-1", ParquetRuleKind.NotNull, "ColumnA", ParquetRuleOutcome.Fail, "not empty", "some rows are empty", "Full scan", 10, [], "The rule did not pass.") { Severity = "High" }], 10, "Full scan"),
        };

        var findings = ParquetReviewFindings.Findings(result, null)!;

        findings.Should().Contain(f => f.Id == "dimension:data-valid" && f.Severity == ReviewSeverity.High);
        findings.Should().Contain(f => f.Id == "requirement:REQ-1" && f.Severity == ReviewSeverity.High);
        findings.Should().Contain(f => f.Id == "rule:rule-1" && f.Severity == ReviewSeverity.High);
        findings.Should().OnlyContain(f => f.Evidence.All(e => !e.Text.Contains("some rows are empty", StringComparison.OrdinalIgnoreCase)),
            "finding evidence must not disclose cell or row values");
    }

    [Fact]
    public void Unassessed_requirements_are_partial_and_never_summarized_as_ready()
    {
        var result = new ParquetQualityResult
        {
            Coverage = [new RequirementCoverage { RequirementId = "REQ-2", Text = "A supported requirement", Status = RequirementStatus.NotAssessed, Reason = "No matching rule ran." }],
        };

        var findings = ParquetReviewFindings.Findings(result, null)!;
        var coverage = ParquetReviewFindings.Coverage(result, [])!;

        findings.Should().ContainSingle(f => f.Severity == ReviewSeverity.Medium);
        coverage.Partial.Should().BeTrue();
        ReviewFindings.Summarize(findings, coverage).State.Should().Be(ReadinessState.ReadyWithLimits);
    }

    [Fact]
    public void Regressions_in_a_baseline_are_high_findings()
    {
        var baseline = new ParquetBaselineResult(new BaselineAssessment
        {
            Overall = BaselineClass.Regression,
            Findings = [new("Schema", "Column", "integer", "text", BaselineClass.Regression, "The type changed.")],
        }, null);

        ParquetReviewFindings.Findings(null, baseline).Should().ContainSingle(f => f.Severity == ReviewSeverity.High && f.Area == "Baseline");
    }
}
