using BirkNext.ProjectImport;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Services.ProjectImport;
using BirkNext.Web.Tests.Services;
using FluentAssertions;
using C = BirkNext.Web.Services.ScenarioCentricPresentation;
using RE = BirkNext.Readiness;

namespace BirkNext.Web.Tests.StatusHonesty;

/// <summary>
/// 2026-12-13 status-honesty audit: Prosjektkilder (import result, folder queue, «Trenger oppfølging», Testmiljø), Document Quality Review gates
/// and Test Plan Suggestions' Testability line. Each summary is computed from the same facts its details show, so it is never greener.
/// </summary>
public sealed class ImportAndReviewStatusHonestyTests
{
    private static readonly (string, string)[] Docs = [("spec.md", ProjectImportActivationTests.Spec), ("plan.md", ProjectImportActivationTests.Plan)];

    private static (ProjectImportPreview Preview, ProjectImportArtifactDiscovery Discovery) Make(bool source)
    {
        var preview = ProjectImportActivationTests.Preview(new string('a', 64), source, Docs);
        return (preview, ProjectImportArtifactDiscovery.From(preview));
    }

    // ── Prosjektkilder ─────────────────────────────────────────────────────

    [Fact]
    public void A_clean_archive_with_a_limit_elsewhere_on_the_card_is_imported_with_notes()
    {
        var (preview, discovery) = Make(false);
        var source = new ProjectImportSourceResult { State = ProjectImportSourceState.NotDetected };
        ProjectImportPresentation.Outcome(preview, discovery, source).Should().Be(ProjectImportOutcome.Imported, "the archive itself is clean");

        foreach (var notes in new[]
                 {
                     ProjectImportPresentation.PageNotes(openSpecNotRead: true, [], 0, false),
                     ProjectImportPresentation.PageNotes(false, ["MU"], 0, false),
                     ProjectImportPresentation.PageNotes(false, [], testDataNotCreated: 1, false),
                     ProjectImportPresentation.PageNotes(false, [], 0, saveFailed: true),
                 })
        {
            notes.Should().ContainSingle();
            ProjectImportPresentation.Outcome(preview, discovery, source, notes).Should().Be(ProjectImportOutcome.ImportedWithNotes);
        }
        ProjectImportPresentation.Outcome(preview, discovery, source, ProjectImportPresentation.PageNotes(false, [], 0, false)).Should().Be(ProjectImportOutcome.Imported);
    }

    [Fact]
    public void A_source_analysis_that_was_not_made_is_a_note_even_without_a_server_message()
    {
        var (preview, discovery) = Make(true);
        var source = new ProjectImportSourceResult { State = ProjectImportSourceState.Failed };

        ProjectImportPresentation.Outcome(preview, discovery, source).Should().Be(ProjectImportOutcome.ImportedWithNotes);
        ProjectImportPresentation.Notes(preview, discovery, source).Should().Contain("Kildekode ble funnet, men ingen kildeanalyse ble laget.");
    }

    [Fact]
    public void A_queue_row_with_notes_is_not_a_green_imported()
    {
        ProjectSourcesQueue.Completed("Importert til M2LB", null, []).State.Should().Be(QueueItemState.Imported);

        var withNote = ProjectSourcesQueue.Completed("Importert til M2LB", null, ["Kildeanalysen er delvis.", "2 dokumenter kunne ikke leses."]);
        withNote.State.Should().Be(QueueItemState.ImportedWithNotes);
        withNote.Detail.Should().Contain("Kildeanalysen er delvis").And.Contain("+1 merknader til");

        ProjectSourcesQueue.Completed("Importert til M2LB", "Lest som Spec Kit, slik det er satt for denne kilden; ZIP-en ser ut som OpenSpec.", []).State
            .Should().Be(QueueItemState.ImportedWithNotes, "a format the ZIP does not look like is a note");
    }

    [Fact]
    public void Needs_attention_lists_a_partial_or_failed_source_analysis()
    {
        var snapshot = Guid.NewGuid();
        var source = new ProjectImportCurrentSource(ProjectImportTone.Available, "", "", snapshot, false, true);
        var partial = new ImportSourceAnalysis(ImportAnalysisState.Partial, "Delvis", ProjectImportTone.Partial, "Noen områder ble ikke analysert.", null);
        var failed = new ImportSourceAnalysis(ImportAnalysisState.Failed, "Feilet", ProjectImportTone.Rejected, "Ingenting ble analysert.", null);
        var ready = new ImportSourceAnalysis(ImportAnalysisState.Ready, "Klar", ProjectImportTone.Available, null, null);

        ImportProjectOverview.Attention(null, null, source, true, partial).Should().ContainSingle(i => i.Key == "source-analysis" && !i.Informational)
            .Which.Text.Should().Be("Kildeanalysen er delvis");
        ImportProjectOverview.Attention(null, null, source, true, failed).Should().ContainSingle(i => i.Text == "Kildeanalysen feilet");
        ImportProjectOverview.Attention(null, null, source, true, ready).Should().BeEmpty();
    }

    [Fact]
    public void A_selected_but_unreadable_environment_is_not_called_not_selected()
    {
        var row = ProjectImportPresentation.TargetEnvironment(false, null, unavailable: true, null);
        row.Status.Should().Be("Ikke tilgjengelig");
        row.Tone.Should().NotBe(ProjectImportTone.Available);
    }

    // ── Document Quality Review: readiness gates ──────────────────────────────

    private static ReadinessScore Score(string category, bool assessed, double score = 90) =>
        new() { Category = category, IsAssessed = assessed, Score = assessed ? score : 0, Status = assessed ? ReadinessStatus.Ready : ReadinessStatus.NotReady };

    [Fact]
    public void The_overall_status_is_not_ready_while_a_category_is_not_loaded()
    {
        ReadinessScore[] partial = [Score("Specification Quality", true), Score("Plan Quality", true), Score("Task Readiness", false)];
        QAReadinessService.CapByAssessment(ReadinessStatus.Ready, partial).Should().Be(ReadinessStatus.MostlyReady);
        QAReadinessService.CapByAssessment(ReadinessStatus.Ready, [Score("Specification Quality", true)]).Should().Be(ReadinessStatus.Ready);
        QAReadinessService.CapByAssessment(ReadinessStatus.NeedsWork, partial).Should().Be(ReadinessStatus.NeedsWork, "the cap never raises a status");
    }

    [Fact]
    public void A_gate_with_limits_says_them_and_a_blocked_gate_is_not_ready()
    {
        var limited = QAReadinessService.Gate("Ready for Release", "?",
            RE.ReadinessEngine.Evaluate([RE.ReadinessFact.Limit("documents", "Traceability not assessed")]), ReadinessStatus.NeedsWork);
        limited.Status.Should().Be(ReadinessStatus.MostlyReady);
        limited.Limits.Should().Contain("Traceability not assessed");

        var blocked = QAReadinessService.Gate("Ready for Release", "?",
            RE.ReadinessEngine.Evaluate([RE.ReadinessFact.Blocker("documents", "Not ready for testing", "Tasks not loaded")]), ReadinessStatus.NeedsWork);
        blocked.IsReady.Should().BeFalse();
        blocked.BlockReason.Should().Contain("Tasks not loaded");
    }

    // ── Test Plan Suggestions: Testability ──────────────────────────────────────

    private static TestCaseDraft Case(List<string>? stepExpected = null) => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.ProjectDiscovery, Owner = "skole", ScenarioId = "tsc-1", Fingerprint = "f" }, SuiteId = "suite:area:skole",
        Generated = new TestCaseContent
        {
            Title = "Period locks", Purpose = "Confirm the lock", Capability = "specification",
            Steps = ["Prepare the period", "Lock the period"],
            StepExpected = stepExpected ?? ["The period is open.", "The period is locked."],
            ExpectedResult = "The period is locked.", ExpectedBasis = ExpectedResultBasis.Specification,
        },
    };

    [Fact]
    public void Testability_is_not_ready_while_the_checklist_shows_items_not_assessed()
    {
        var c = Case();
        c.Testability.Ready.Should().BeTrue("the backend lists no blocker");
        C.Checklist(c).Should().Contain(i => i.State == C.Check.NotAssessed);

        var state = C.TestabilityState(c);
        state.Text.Should().NotBe("Ready").And.StartWith("Prepared");
        state.Tone.Should().NotBe("ok");
        state.Tooltip.Should().Contain("Test environment identified");
    }

    [Fact]
    public void Testability_needs_action_when_a_step_has_no_expected_result()
    {
        var state = C.TestabilityState(Case(["The period is open.", null!]));
        state.Text.Should().Be("Needs action");
        state.Tooltip.Should().Contain("Expected outcome defined");
    }
}
