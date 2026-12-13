using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (Skolenærvær Testing merged into Integration Quality Review): «Registrer i testplaner» after a run on Integration Quality Review →
/// Skolenærvær (dry run, Rapportmottak, Utdanningsdata, local period lock). The shared write-back (<see cref="RecordReviewVerdictsAsync"/>):
/// Bestått or Feilet by «Integration Quality Review», in the plan's current round, once per case and run, only on cases that name the run in
/// «Sjekk i Integration review»; partly checked and not checked are never written; archived plans are never written to.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    public Task<List<ReviewCaseWrite>> RecordIntegrationReviewAsync(IntegrationReviewRecordRequest request, CancellationToken ct)
    {
        var runId = string.IsNullOrWhiteSpace(request.RunId) ? "unknown" : request.RunId.Trim();
        var results = request.Results ?? [];
        // 2026-12-12 (final hardening): the server never writes a verdict from a dry run (it sends nothing) — a dry-run row (run id «dry-…») is
        // judged as the dry run it is, whatever check id it carries, and IntegrationReviewCaseChecks.Judge leaves every dry-run result not checked.
        if (runId.StartsWith("dry-", StringComparison.OrdinalIgnoreCase))
            results = [.. results.Select(r => r with { CheckId = IntegrationReviewCaseChecks.DryRun })];
        return RecordReviewVerdictsAsync(request.ProjectKey, new ReviewWriteBack(IntegrationReviewCaseChecks.By, IntegrationReviewCaseChecks.RunMarker + runId,
            "/integration-quality-review?view=skolenaervaer&tab=history", request.Environment,
            c => IntegrationReviewCaseChecks.IsReviewChecked(c.Edits),
            c => IntegrationReviewCaseChecks.Judge([.. IntegrationReviewCaseChecks.ChecksOf(c.Edits).Select(k => k.Id)], results),
            c => c.EffectiveStepExpected.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))), ct);
    }

    /// <summary>2026-12-13: the Skolenærvær runs already registered in testplaner (current round, active plans) — «Allerede registrert» after a
    /// reload comes from here.</summary>
    public Task<List<string>> RecordedIntegrationReviewRunsAsync(string? projectKey, CancellationToken ct) =>
        RecordedReviewRunsAsync(projectKey, IntegrationReviewCaseChecks.By, IntegrationReviewCaseChecks.RunMarker, ct);
}
