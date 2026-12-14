using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services;
using BirkNext.MarkdownDiagnostics;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace BirkNext.Api.Tests.ProjectImport;

/// <summary>
/// 2026-12-14 (Content Integrity overhaul; user rule: a status is never greener and never redder than its details): every Content Integrity
/// status comes from the shared ContentIntegrityAssessment; the ZIP's status is judged on the ZIP's files only; a ZIP without Markdown is «not
/// run», not a pass; a data model in the ZIP is read by its Explorer; the current project is read in memory with «ZIP not compared» named.
/// Local temporary ZIPs only (no real environment).
/// </summary>
public sealed class ContentIntegrityServiceTests
{
    private static MarkdownDiagnosticsService Service(string? archivePath = null) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(archivePath is null ? [] :
            new Dictionary<string, string?> { ["ProjectCompatibility:AcceptanceArchivePath"] = archivePath }).Build());

    private static T WithZip<T>(IEnumerable<(string Path, byte[] Bytes)> entries, Func<string, T> act)
    {
        var archivePath = Path.Combine(Path.GetTempPath(), $"integrity-{Guid.NewGuid():N}.zip");
        try
        {
            using (var stream = File.Create(archivePath))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var (path, bytes) in entries)
                {
                    using var entry = archive.CreateEntry(path).Open();
                    entry.Write(bytes);
                }
            }
            return act(archivePath);
        }
        finally
        {
            if (File.Exists(archivePath)) File.Delete(archivePath);
        }
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void The_samples_pass_through_the_shared_assessment_and_never_say_partial()
    {
        var run = Service().RunContentIntegrity();

        run.Documents.Should().HaveCount(5).And.OnlyContain(d => d.SourceOrigin == ExplorerCoverageOrigins.BuiltInFixture);
        run.Documents.Should().OnlyContain(d => d.Status == DiagnosticStatus.Pass && d.Status == ContentIntegrityAssessment.Status(d));
        run.Documents.Should().OnlyContain(d => d.ExtractorCompleted == true, "each sample is an Explorer document and its Explorer read it to the end");
        run.OverallStatus.Should().Be(DiagnosticStatus.Pass);
        run.RealFixtureStatus.Should().Be(DiagnosticStatus.NotRun);
        run.CurrentProjectStatus.Should().Be(DiagnosticStatus.NotRun);
    }

    [Fact]
    public void The_zip_status_is_judged_on_the_zip_files_only_and_an_unclosed_fence_is_a_named_limit()
    {
        var run = WithZip([("specs/001/plan.md", Utf8("# Plan\n\n## Architecture\n\n```csharp\nvar x = 1;\n"))], path => Service(path).RunContentIntegrity());

        var zip = run.Documents.Where(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive).ToList();
        zip.Should().ContainSingle();
        zip[0].Status.Should().Be(DiagnosticStatus.Limited, "read to the end, but the rest of the file is read as code");
        run.RealFixtureStatus.Should().Be(DiagnosticStatus.Limited, "judged on the ZIP's file, not on the passing samples");
        run.OverallStatus.Should().Be(DiagnosticStatus.Limited);
        ContentIntegrityAssessment.Evaluate(zip).Summary.Should().Contain("1 file with an unclosed code fence");
    }

    [Fact]
    public void The_same_text_in_other_bytes_is_information_not_partial()
    {
        var run = WithZip([("specs/001/tasks.md", Utf8("\uFEFF# Tasks\r\n\r\n## Phase 1\r\n\r\n- [ ] T001 Verify\r\n"))], path => Service(path).RunContentIntegrity());

        var doc = run.Documents.Single(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive);
        doc.CanonicalMatch.Should().BeTrue();
        if (!doc.ExactMatch) ContentIntegrityAssessment.SameTextOtherBytes(doc).Should().BeTrue();
        doc.Status.Should().Be(DiagnosticStatus.Pass, "line endings or a byte-order mark do not change the text");
        run.RealFixtureStatus.Should().Be(DiagnosticStatus.Pass);
    }

    [Fact]
    public void A_zip_without_markdown_is_not_run_not_pass()
    {
        var run = WithZip([("src/Program.cs", Utf8("class Program {}\n"))], path => Service(path).RunContentIntegrity());

        run.RealProjectFixtureUsed.Should().BeTrue();
        run.RealFixtureStatus.Should().Be(DiagnosticStatus.NotRun, "nothing was compared, so nothing passed");
        run.RealFixtureNote.Should().Contain("no Markdown document");
        run.Documents.Should().OnlyContain(d => d.SourceOrigin == ExplorerCoverageOrigins.BuiltInFixture);
    }

    [Fact]
    public void An_unreadable_zip_fails_and_adds_no_half_results()
    {
        var path = Path.Combine(Path.GetTempPath(), $"integrity-bad-{Guid.NewGuid():N}.zip");
        File.WriteAllBytes(path, Utf8("not a zip"));
        try
        {
            var run = Service(path).RunContentIntegrity();

            run.RealFixtureStatus.Should().Be(DiagnosticStatus.Fail);
            run.Documents.Should().OnlyContain(d => d.SourceOrigin == ExplorerCoverageOrigins.BuiltInFixture);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_data_model_in_the_zip_is_read_by_its_explorer()
    {
        const string dataModel = "# Data Model\n\n## Entities\n\n### Child\n\nA child in the register.\n\n| Field | Type |\n| --- | --- |\n| Id | string |\n| Name | text |\n\n## Relationships\n\nA child has guardians.\n";
        var run = WithZip([("specs/001-fixture/data-model.md", Utf8(dataModel))], path => Service(path).RunContentIntegrity());

        var doc = run.Documents.Single(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive);
        doc.ArtifactRole.Should().Be("Data Model", "the Explorers' name, not the enum name «DataModel»");
        doc.ExtractorCompleted.Should().BeTrue("the Data Model Explorer ran on it");
    }

    [Fact]
    public void The_current_project_is_read_in_memory_and_says_the_zip_was_not_compared()
    {
        var run = Service().RunContentIntegrity(
        [
            new("Plan", @"C:\work\specs\001\plan.md", "# Plan\n\n## Architecture\nArchitecture notes.\n"),
            new("Tasks", "tasks.md", "# Tasks\n\n## Phase 1\n\n- [ ] T001 Verify the current project\n"),
        ]);

        var current = run.Documents.Where(d => d.SourceOrigin == ExplorerCoverageOrigins.CurrentProject).ToList();
        current.Select(d => d.DisplayName).Should().Equal("plan.md", "tasks.md");
        current.Should().OnlyContain(d => !d.ArchiveCompared && d.ParserReachedEof && d.RawImportStatus == "NotCompared");
        current.Should().OnlyContain(d => d.Status == DiagnosticStatus.Limited, "not compared with a ZIP is a named limit, never a plain pass");
        run.CurrentProjectStatus.Should().Be(DiagnosticStatus.Limited);
        run.CurrentProjectNote.Should().Contain("Checked 2 documents").And.Contain("not compared");
        ContentIntegrityAssessment.Evaluate(current).Summary.Should().Contain("ZIP not compared for 2 files");
    }

    [Fact]
    public void Invalid_current_project_input_fails_with_its_reason_and_adds_nothing()
    {
        var run = Service().RunContentIntegrity([new("Research", "research.md", "# Research")]);

        run.CurrentProjectStatus.Should().Be(DiagnosticStatus.Fail);
        run.CurrentProjectNote.Should().Contain("Explorer roles");
        run.Documents.Should().OnlyContain(d => d.SourceOrigin == ExplorerCoverageOrigins.BuiltInFixture);
    }

    [Fact]
    public void A_windows_1252_note_is_not_counted_as_a_parser_warning()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(1252).GetBytes("# Oppgaver — Autorisasjon\n\n- [ ] T001 Nødtilgang (æ ø å)\n");
        var run = WithZip([("specs/001/tasks.md", bytes)], path => Service(path).RunContentIntegrity());

        var doc = run.Documents.Single(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive);
        doc.ParserWarnings.Should().ContainSingle(w => w.Contains("Windows-1252"));
        ContentIntegrityAssessment.ReEncoded(doc).Should().BeTrue();
        doc.Status.Should().Be(DiagnosticStatus.Pass, "the same text, stored as UTF-8");
        run.ParserWarnings.Should().Be(0, "an encoding note is not a parser warning");
    }
}
