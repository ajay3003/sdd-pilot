using BirkNext.MarkdownDiagnostics;
using BirkNext.Readiness;
using FluentAssertions;

namespace BirkNext.Web.Tests.Diagnostics;

/// <summary>
/// 2026-12-14 (Explorer Text Coverage overhaul; user rule: a status is never greener and never redder than its details): the shared assessment
/// decides every coverage status through the readiness engine — missing fails, «render not checked» is a named limit (never «Partial»),
/// unsupported and ignored are information.
/// </summary>
public sealed class ExplorerCoverageAssessmentTests
{
    private static ExplorerCoverageBlock Block(CoverageClassification c, CoverageEvidenceStatus render = CoverageEvidenceStatus.NotVerified, string? rootCause = null) =>
        new(Guid.NewGuid().ToString("N"), 1, 1, "Paragraph", "f", "text", c, null, "reason", RenderEvidence: render, RootCause: rootCause);

    private static ExplorerCoverageDocument Doc(params ExplorerCoverageBlock[] blocks) =>
        new("Plan", "plan.md", blocks.Length,
            blocks.Count(b => b.Classification == CoverageClassification.RepresentedDirectly),
            blocks.Count(b => b.Classification == CoverageClassification.RepresentedStructurally),
            blocks.Count(b => b.Classification == CoverageClassification.IntentionallyIgnored),
            blocks.Count(b => b.Classification == CoverageClassification.Unsupported),
            blocks.Count(b => b.Classification == CoverageClassification.Missing),
            DiagnosticStatus.NotRun, blocks);

    [Fact]
    public void Nothing_missing_with_render_not_checked_is_limited_and_names_the_limit_never_partial()
    {
        var doc = Doc(Block(CoverageClassification.RepresentedStructurally), Block(CoverageClassification.RepresentedDirectly));

        var evaluation = ExplorerCoverageAssessment.Evaluate(doc);

        evaluation.State.Should().Be(ReadinessState.ReadyWithLimits);
        evaluation.Limits.Should().ContainSingle().Which.Text.Should().Be("Render not checked: no browser evidence for 2 blocks");
        ExplorerCoverageAssessment.Status(doc).Should().Be(DiagnosticStatus.Limited).And.NotBe(DiagnosticStatus.Partial);
    }

    [Fact]
    public void A_missing_block_fails()
    {
        var doc = Doc(Block(CoverageClassification.RepresentedStructurally, CoverageEvidenceStatus.Present), Block(CoverageClassification.Missing));

        ExplorerCoverageAssessment.Status(doc).Should().Be(DiagnosticStatus.Fail);
        ExplorerCoverageAssessment.Evaluate(doc).Blockers.Should().ContainSingle().Which.Label.Should().Be("1 block missing");
    }

    [Fact]
    public void A_block_the_browser_did_not_show_or_showed_twice_fails()
    {
        ExplorerCoverageAssessment.Status(Doc(Block(CoverageClassification.RepresentedStructurally, CoverageEvidenceStatus.Absent)))
            .Should().Be(DiagnosticStatus.Fail);
        ExplorerCoverageAssessment.Status(Doc(Block(CoverageClassification.RepresentedStructurally, CoverageEvidenceStatus.Present, "DuplicateRenderProjection")))
            .Should().Be(DiagnosticStatus.Fail);
    }

    [Fact]
    public void Unsupported_and_ignored_are_information_and_do_not_lower_a_pass()
    {
        var doc = Doc(Block(CoverageClassification.RepresentedStructurally, CoverageEvidenceStatus.Present),
            Block(CoverageClassification.Unsupported, CoverageEvidenceStatus.NotApplicable),
            Block(CoverageClassification.IntentionallyIgnored, CoverageEvidenceStatus.NotApplicable));

        var evaluation = ExplorerCoverageAssessment.Evaluate(doc);

        evaluation.State.Should().Be(ReadinessState.Ready);
        evaluation.Facts.Where(f => f.Kind == ReadinessFactKind.Info).Select(f => f.Label).Should().Equal("1 block not supported", "1 block ignored");
        ExplorerCoverageAssessment.Status(doc).Should().Be(DiagnosticStatus.Pass);
    }

    [Fact]
    public void Several_documents_are_counted_together()
    {
        var ok = Doc(Block(CoverageClassification.RepresentedStructurally, CoverageEvidenceStatus.Present));
        var limited = Doc(Block(CoverageClassification.RepresentedDirectly));
        var failed = Doc(Block(CoverageClassification.Missing));

        ExplorerCoverageAssessment.Status([ok, limited]).Should().Be(DiagnosticStatus.Limited);
        ExplorerCoverageAssessment.Status([ok, limited, failed]).Should().Be(DiagnosticStatus.Fail);
        ExplorerCoverageAssessment.Status([ok]).Should().Be(DiagnosticStatus.Pass);
    }

    [Fact]
    public void Limited_is_appended_so_the_older_status_numbers_do_not_change()
    {
        ((int)DiagnosticStatus.Pass).Should().Be(0);
        ((int)DiagnosticStatus.Partial).Should().Be(1);
        ((int)DiagnosticStatus.Fail).Should().Be(3);
        ((int)DiagnosticStatus.NotRun).Should().Be(4);
        ((int)DiagnosticStatus.Limited).Should().Be(5);
    }

    [Fact]
    public void Current_project_input_is_validated()
    {
        ExplorerCoverageAssessment.Validate(null).Should().NotBeNull();
        ExplorerCoverageAssessment.Validate([]).Should().NotBeNull();
        ExplorerCoverageAssessment.Validate([new("Research", "r.md", "# R")]).Should().Contain("Explorer roles");
        ExplorerCoverageAssessment.Validate([new("Plan", "a.md", "# A"), new("Plan", "b.md", "# B")]).Should().Contain("once");
        ExplorerCoverageAssessment.Validate([new("Plan", "a.md", "")]).Should().Contain("without text");
        ExplorerCoverageAssessment.Validate([new("Plan", "a.md", new string('x', ExplorerCoverageAssessment.MaxCurrentProjectChars + 1))]).Should().Contain("larger");
        ExplorerCoverageAssessment.Validate([new("Plan", "plan.md", "# Plan"), new("Data Model", "data-model.md", "# Data Model")]).Should().BeNull();
    }

    [Fact]
    public void A_display_name_is_the_file_name_only()
    {
        ExplorerCoverageAssessment.SafeDisplayName(@"C:\Users\someone\specs\001\plan.md", "Plan").Should().Be("plan.md");
        ExplorerCoverageAssessment.SafeDisplayName("specs/001/tasks.md", "Tasks").Should().Be("tasks.md");
        ExplorerCoverageAssessment.SafeDisplayName(null, "Plan").Should().Be("Plan");
        ExplorerCoverageAssessment.SafeDisplayName(new string('a', 300) + ".md", "Plan").Length.Should().Be(120);
    }
}
