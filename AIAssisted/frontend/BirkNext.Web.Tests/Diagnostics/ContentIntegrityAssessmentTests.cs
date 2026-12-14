using BirkNext.MarkdownDiagnostics;
using BirkNext.Readiness;
using FluentAssertions;

namespace BirkNext.Web.Tests.Diagnostics;

/// <summary>
/// 2026-12-14 (Content Integrity overhaul; user rule: a status is never greener and never redder than its details): the shared assessment
/// decides every Content Integrity status through the readiness engine — a changed or cut-off file fails, a file that was not read or not
/// compared and an unclosed code fence are named limits, the same text in other bytes is information, and nothing checked is never a pass.
/// </summary>
public sealed class ContentIntegrityAssessmentTests
{
    private static ContentIntegrityDocument Doc(bool exact = true, bool canonical = true, bool eof = true, bool read = true, bool compared = true,
        bool? extractor = true, params string[] warnings) =>
        new("plan.md", "Plan", "specs/001/plan.md", 10, 10, 2, "a", "b", 10, 10, 2, "c", "d", exact, canonical, "Exact", eof, 10, 2, 2, null, warnings,
            false, false, false, !canonical || !eof, DiagnosticStatus.NotRun, ExplorerCoverageOrigins.ConfiguredArchive, read, compared, extractor);

    [Fact]
    public void An_unchanged_file_read_to_the_end_passes()
    {
        var evaluation = ContentIntegrityAssessment.Evaluate(Doc());

        evaluation.State.Should().Be(ReadinessState.Ready);
        evaluation.Facts.Should().ContainSingle(f => f.Kind == ReadinessFactKind.Ok).Which.Label.Should().Be("Every file imported unchanged and read to the end");
        ContentIntegrityAssessment.Status(Doc()).Should().Be(DiagnosticStatus.Pass);
    }

    [Fact]
    public void The_same_text_in_other_bytes_is_information_not_partial()
    {
        var doc = Doc(exact: false);

        ContentIntegrityAssessment.Status(doc).Should().Be(DiagnosticStatus.Pass).And.NotBe(DiagnosticStatus.Partial);
        ContentIntegrityAssessment.Evaluate(doc).Facts.Should().Contain(f => f.Kind == ReadinessFactKind.Info && f.Label == "1 file with the same text in other bytes");
    }

    [Fact]
    public void A_changed_file_fails()
    {
        var evaluation = ContentIntegrityAssessment.Evaluate(Doc(exact: false, canonical: false));

        evaluation.State.Should().Be(ReadinessState.NotReady);
        evaluation.Blockers.Should().ContainSingle().Which.Text.Should().Be("1 file changed by the import: the imported text differs from the ZIP text");
    }

    [Fact]
    public void A_file_not_read_to_the_end_fails_and_a_stopped_explorer_counts_as_not_read_to_the_end()
    {
        ContentIntegrityAssessment.Status(Doc(eof: false)).Should().Be(DiagnosticStatus.Fail);
        var stopped = Doc(eof: false, extractor: false);
        ContentIntegrityAssessment.ExplorerStopped(stopped).Should().BeTrue();
        ContentIntegrityAssessment.Evaluate(stopped).Blockers.Should().ContainSingle().Which.Label.Should().Be("1 file not read to the end");
    }

    [Fact]
    public void A_file_the_import_skipped_is_a_named_limit_not_a_pass_and_not_a_failure()
    {
        var skipped = Doc(exact: false, canonical: false, eof: false, read: false, extractor: null);

        var evaluation = ContentIntegrityAssessment.Evaluate(skipped);

        evaluation.State.Should().Be(ReadinessState.ReadyWithLimits, "nothing about it was checked: never a pass, and the import did not change it");
        evaluation.Limits.Should().ContainSingle().Which.Label.Should().Be("1 file not read by the import");
        ContentIntegrityAssessment.Changed(skipped).Should().BeFalse();
        ContentIntegrityAssessment.NotReadToEnd(skipped).Should().BeFalse();
    }

    [Fact]
    public void Not_compared_and_an_unclosed_fence_are_named_limits()
    {
        ContentIntegrityAssessment.Evaluate(Doc(compared: false, canonical: false, exact: false)).Limits.Should().ContainSingle()
            .Which.Text.Should().Be("ZIP not compared for 1 file: the browser holds the imported text only, not the ZIP");
        ContentIntegrityAssessment.Changed(Doc(compared: false, canonical: false)).Should().BeFalse("without a ZIP nothing can differ from it");

        var fence = Doc(warnings: "Unclosed fenced code block; tokenizer continued through EOF as code content.");
        ContentIntegrityAssessment.Status(fence).Should().Be(DiagnosticStatus.Limited);
        ContentIntegrityAssessment.Evaluate(fence).Summary.Should().StartWith("Ready with limits").And.Contain("1 file with an unclosed code fence");
    }

    [Fact]
    public void Nothing_checked_is_never_a_pass()
    {
        ContentIntegrityAssessment.Status(Array.Empty<ContentIntegrityDocument>()).Should().Be(DiagnosticStatus.Limited);
        ContentIntegrityAssessment.Evaluate(Array.Empty<ContentIntegrityDocument>()).Limits.Should().ContainSingle().Which.Label.Should().Be("No file was checked");
    }

    [Fact]
    public void Several_files_are_counted_together_and_a_failure_wins()
    {
        var evaluation = ContentIntegrityAssessment.Evaluate([Doc(), Doc(exact: false, canonical: false), Doc(read: false), Doc(exact: false)]);

        evaluation.State.Should().Be(ReadinessState.NotReady);
        evaluation.Facts.Select(f => f.Label).Should().Equal("1 file changed by the import", "1 file not read by the import", "1 file with the same text in other bytes");
    }

    [Fact]
    public void A_windows_1252_note_and_a_skipped_file_are_not_parser_warnings_in_the_run_counts()
    {
        var run = new ContentIntegrityRun(Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DiagnosticStatus.Pass,
        [
            Doc(warnings: "The archive document is Windows-1252, not UTF-8; the import stored the same text as UTF-8."),
            Doc(read: false, warnings: "Document was not captured by the bounded Project Import reader (for example, a per-document/count limit)."),
            Doc(warnings: "Unclosed fenced code block; tokenizer continued through EOF as code content."),
        ]);

        run.ParserWarnings.Should().Be(1);
        ContentIntegrityAssessment.ReEncoded(run.Documents[0]).Should().BeTrue();
    }
}
