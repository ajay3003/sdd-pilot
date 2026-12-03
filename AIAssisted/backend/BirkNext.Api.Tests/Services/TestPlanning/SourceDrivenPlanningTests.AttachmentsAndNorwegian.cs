using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-03: screenshots and files on a test case and on a scenario in Testgjennomføring (same rules as run attachments), and text that is already
/// Norwegian is never translated into Norwegian — neither sent to a translation service nor stored as a «machine translation» of itself.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 1, 2, 3, 4];

    private async Task<(TestPlanDraft Plan, string CaseId)> HandWrittenPlanAsync(TestPlanSuggestionService plans, string project, string title, string purpose)
    {
        var plan = await plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = project, PlanName = "Plan", AllowEmpty = true }, "tester", default);
        plan = await plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, title, purpose, null, TestKind: ScenarioTestKind.Manual), "tester", default);
        return (plan, plan.Cases.Single().Source.ScenarioId);
    }

    [Fact]
    public async Task A_screenshot_is_attached_to_a_case_and_to_its_execution_checked_like_run_evidence_and_withdrawn_never_deleted()
    {
        var project = await ImportApplicationAsync("import-attach", "attach-app", "Attach.zip");
        await using var db = Context();
        var x = Services(db);
        var (plan, caseId) = await HandWrittenPlanAsync(x.Plans, project, "Rapport mottas", "Kontrollere at rapporten mottas");
        var files = new PlanAttachmentService(db, x.Plans);

        var reference = await files.AttachAsync(plan.Id, PlanAttachmentKinds.Case, caseId, "Forventet skjermbilde", "skjermbilde.png", Png, "tester", default);
        (reference.ContentType, reference.Size, reference.IsImage, reference.Label).Should().Be(("image/png", Png.Length, true, "Forventet skjermbilde"));
        (await files.ContentAsync(plan.Id, reference.Id, default)).Content.Should().Equal(Png);

        // Execution evidence belongs to the scenario occurrence (a hand-written case is its own occurrence).
        var occurrence = PlanOccurrences.Of(plan).Single().Key;
        await files.AttachAsync(plan.Id, PlanAttachmentKinds.Execution, occurrence, null, "resultat.png", Png, "tester", default);
        (await files.ListAsync(plan.Id, PlanAttachmentKinds.Case, caseId, default)).Should().ContainSingle();
        (await files.ListAsync(plan.Id, PlanAttachmentKinds.Execution, occurrence, default)).Should().ContainSingle();

        async Task<string> Refused(Func<Task> act) => (await act.Should().ThrowAsync<TestPlanException>()).Which.Code;
        (await Refused(() => files.AttachAsync(plan.Id, PlanAttachmentKinds.Case, "no-such-case", null, "a.png", Png, "tester", default))).Should().Be("case-not-found");
        (await Refused(() => files.AttachAsync(plan.Id, PlanAttachmentKinds.Execution, "case:nope", null, "a.png", Png, "tester", default))).Should().Be("occurrence-not-found");
        (await Refused(() => files.AttachAsync(plan.Id, PlanAttachmentKinds.Case, caseId, null, "falsk.png", "not an image"u8.ToArray(), "tester", default))).Should().Be("attachment-content-mismatch");
        (await Refused(() => files.AttachAsync(plan.Id, PlanAttachmentKinds.Case, caseId, null, "program.exe", Png, "tester", default))).Should().Be("attachment-type-refused");

        var withdrawn = await files.WithdrawAsync(plan.Id, reference.Id, "Inneholdt personopplysninger", "tester", default);
        (withdrawn.WithdrawnBy, withdrawn.WithdrawReason, withdrawn.Sha256).Should().Be(("tester", "Inneholdt personopplysninger", reference.Sha256), "the record stays");
        (await Refused(() => files.ContentAsync(plan.Id, reference.Id, default))).Should().Be("attachment-withdrawn");
        (await files.ListAsync(plan.Id, PlanAttachmentKinds.Case, caseId, default)).Should().ContainSingle("a withdrawn file is listed, never deleted");
    }

    private sealed class RecordingTranslator : ITestCaseTranslator
    {
        public List<string?> Sent { get; } = [];
        public TranslationAvailability Availability { get; } = new(true, "test", "ok");
        public Task<TranslatedTexts> TranslateAsync(IReadOnlyList<string?> texts, string source, string target, CancellationToken ct)
        {
            Sent.AddRange(texts);
            return Task.FromResult(new TranslatedTexts([.. texts.Select(t => t is null ? null : "NB: " + t)], "test"));
        }
    }

    [Fact]
    public async Task Text_already_in_Norwegian_is_never_sent_for_translation_or_stored_as_a_machine_translation()
    {
        // Every provider is wrapped: Norwegian texts pass through untouched; only the other texts are sent, in one request.
        var inner = new RecordingTranslator();
        var wrapped = new NorwegianPassThroughTranslator(inner);
        var answer = await wrapped.TranslateAsync(["Send en gyldig rapport gjennom Altinn og kontroller at den mottas.", "Send a valid report and check that it is received.", null], "en", "nb", default);
        inner.Sent.Should().Equal("Send a valid report and check that it is received.");
        answer.Texts.Should().Equal("Send en gyldig rapport gjennom Altinn og kontroller at den mottas.", "NB: Send a valid report and check that it is received.", null);

        // The plan's own translation: a case written in Norwegian is skipped (no translation stored); an English case is translated.
        var project = await ImportApplicationAsync("import-nb", "nb-app", "Nb.zip");
        await using var db = Context();
        var x = Services(db);
        var (plan, norwegianId) = await HandWrittenPlanAsync(x.Plans, project, "Rapport mottas for barn som ikke finnes i Person", "Kontrollere at en rapport ikke går tapt når barnet ennå ikke kan identifiseres.");
        plan = await x.Plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, "Report is received", "Check that the report is stored and the service responds.", null, TestKind: ScenarioTestKind.Manual), "tester", default);
        var englishId = plan.Cases.Single(c => c.Source.ScenarioId != norwegianId).Source.ScenarioId;
        ScenarioPlanning.OriginalIsNorwegian(plan.Cases.Single(c => c.Source.ScenarioId == norwegianId)).Should().BeTrue();
        ScenarioPlanning.OriginalIsNorwegian(plan.Cases.Single(c => c.Source.ScenarioId == englishId)).Should().BeFalse();

        var service = new RecordingTranslator();
        var result = await x.Plans.TranslatePlanAsync(plan.Id, new TranslatePlanRequest(plan.Revision, Target: "nb", OnlyMissing: true), new NorwegianPassThroughTranslator(service),
            new TranslationSettings(), "tester", default);
        var after = await x.Plans.DraftAsync(plan.Id, default);
        after.Cases.Single(c => c.Source.ScenarioId == norwegianId).Translation("nb").Should().BeNull("a Norwegian original is not «translated» into itself");
        after.Cases.Single(c => c.Source.ScenarioId == englishId).Translation("nb").Should().NotBeNull();
        service.Sent.Should().NotContain(t => t != null && t.Contains("barnet", StringComparison.Ordinal), "no Norwegian text reached the service");
        result.Message.Should().Contain("already written in Norwegian");
        ScenarioPlanning.Localized(after.Cases.Single(c => c.Source.ScenarioId == norwegianId), "nb").Translated.Should().BeTrue("exported as Norwegian");
    }
}
