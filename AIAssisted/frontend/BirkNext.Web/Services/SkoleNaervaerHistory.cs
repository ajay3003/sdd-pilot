using BirkNext.Integrations;
using BirkNext.TestPlanning;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11 (Skolenærvær Testing merged into Integration Quality Review): ONE history on the Skolenærvær tab — dry runs, Rapportmottak and
/// other journey runs, Utdanningsdata runs (Active Event tests) and local period locks — newest first, in one vocabulary. Each row also says
/// what it proves for the testplan cases that name it in «Sjekk i Integration review» (<see cref="IntegrationReviewCaseChecks"/>).
/// Presentation only: every run stays stored by its own engine.
/// </summary>
public static class SkoleNaervaerHistory
{
    /// <summary>One run in the history. <see cref="Passed"/>: true Bestått, false Feilet, null not judged (still running, partial, cancelled).</summary>
    public sealed record Row(string RunId, DateTimeOffset At, string Kind, string Title, string Result, UiColor Tone, string Detail, string CheckId, bool? Passed, string? Href = null)
    {
        public IntegrationReviewRunResult ToResult() => new(CheckId, Passed, $"{Title}: {Result}. {Detail}".Trim());
    }

    public const string DryRunKind = "Tørrkjøring";
    public const string JourneyKind = "Rapportmottak";
    public const string EducationKind = "Utdanningsdata";
    public const string LockKind = "Periodelås";

    /// <summary>The Utdanningsdata provider of the Active Event tests (the journey's delegated provider).</summary>
    public const string EducationExtensionId = "skolenaervaer.cdc";

    public static IReadOnlyList<Row> Build(IReadOnlyList<SkoleNaervaerDryRun> dryRuns, IReadOnlyList<LocalPeriodLockRun> locks,
        IReadOnlyList<IntegrationJourneyRunSummary> journeyRuns, IReadOnlyList<ActiveEventRunSummary> educationRuns)
    {
        var rows = new List<Row>();
        rows.AddRange(dryRuns.Select(run => new Row($"dry-{run.Id:N}", run.At, DryRunKind, "Kjør alle Skolenærvær-tester",
            // 2026-12-13 (status honesty): a dry run with no scenarios is not «Alle klare».
            run.Scenarios.Count == 0 ? "Ingen scenarioer" : run.BlockedCount == 0 ? "Alle klare" : $"{run.BlockedCount} mangler",
            run.Scenarios.Count == 0 ? UiColor.Neutral : run.BlockedCount == 0 ? UiColor.Success : UiColor.Warning,
            $"{run.ReadyCount} av {run.Scenarios.Count} scenarioer klare · ingen innsending til TT02", IntegrationReviewCaseChecks.DryRun,
            run.Scenarios.Count == 0 ? null : run.BlockedCount == 0)));
        rows.AddRange(journeyRuns.Select(run => new Row($"journey-{run.RunId:N}", run.StartedAt, run.JourneyId == "rapportmottak" ? JourneyKind : run.JourneyId,
            $"{Journey(run.JourneyId)} · {run.ScenarioId}", JourneyResult(run), JourneyResultTone(run),
            $"{run.VerifiedSteps} av {run.TotalSteps} steg verifisert{(run.LimitationCount > 0 ? $" · {run.LimitationCount} begrensninger" : "")}",
            run.JourneyId == "rapportmottak" ? IntegrationReviewCaseChecks.Rapportmottak : run.JourneyId,
            run.State switch { JourneyRunState.Completed => true, JourneyRunState.Failed => false, _ => null },
            $"execution-results?run={run.RunId}")));
        rows.AddRange(educationRuns.Select(run => new Row($"cdc-{run.RunId:N}", run.StartedAt, EducationKind, $"Utdanningsdata · {run.ScenarioName}",
            EducationState(run.Status), EducationTone(run.Status),
            $"{run.EventCount} hendelse{(run.EventCount == 1 ? "" : "r")}{(run.SendAttempted ? " sendt" : " · ingenting sendt")}", IntegrationReviewCaseChecks.Utdanningsdata,
            run.Status switch { ActiveEventRunStatus.Completed => true, ActiveEventRunStatus.Failed => false, _ => null })));
        rows.AddRange(locks.Select(run => new Row($"lock-{run.Id:N}", run.At, LockKind, $"Lås testperiode {run.Period}", SkoleNaervaerQuickRun.LockLabel(run.Outcome),
            SkoleNaervaerQuickRun.LockOk(run.Outcome) ? UiColor.Success : UiColor.Warning, run.Message, IntegrationReviewCaseChecks.PeriodLock,
            run.Outcome switch { LocalPeriodLockOutcome.Locked or LocalPeriodLockOutcome.AlreadyLocked => true, LocalPeriodLockOutcome.Refused or LocalPeriodLockOutcome.Failed => false, _ => null })));
        return [.. rows.OrderByDescending(r => r.At)];
    }

    /// <summary>Why a row cannot be registered in testplaner (the button's tooltip), or null when it can.</summary>
    public static string? CannotRecord(Row row, string? projectKey) =>
        projectKey is not { Length: > 0 } ? "Velg et prosjekt først."
        // 2026-12-12 (final hardening): a dry run sends nothing, so it is never registered as a test result (the server refuses too).
        : row.Kind == DryRunKind || row.CheckId == IntegrationReviewCaseChecks.DryRun ? IntegrationReviewCaseChecks.DryRunNotRecorded
        : row.Passed is null ? "Kjøringen har ikke et resultat som kan registreres (pågår, delvis eller avbrutt)."
        : IntegrationReviewCaseChecks.Known.All(k => k.Id != row.CheckId) ? "Ingen testplan kan navngi denne kjøringen."
        : null;

    /// <summary>2026-12-12 (final hardening): the write-back wrote something now, or the backend says it was already recorded for this run. Only
    /// then is the run marked «Allerede registrert» and the notice a success; otherwise the notice is a warning with the reason.</summary>
    public static bool RecordedOrAlready(IReadOnlyList<ReviewCaseWrite> writes) =>
        writes.Any(w => w.Recorded || w.Note.StartsWith("Already recorded", StringComparison.Ordinal));

    /// <summary>«Registrert: 2 bestått, 1 feilet …» after a write-back.</summary>
    public static string RecordSummary(IReadOnlyList<ReviewCaseWrite> writes)
    {
        if (writes.Count == 0) return "Ingen aktiv testplan har et testtilfelle som navngir denne kjøringen i «Sjekk i Integration review».";
        var recorded = writes.Where(w => w.Recorded).ToList();
        var already = writes.Count(w => !w.Recorded && w.Note.StartsWith("Already recorded", StringComparison.Ordinal));
        var open = writes.Count(w => !w.Recorded && w.Verdict is ReviewCaseVerdictKind.PartlyChecked or ReviewCaseVerdictKind.NotChecked);
        // 2026-12-12 (final hardening): nothing written and nothing written before = a warning with the reason, never a count of open cases.
        if (recorded.Count == 0 && already == 0) return $"Ingenting ble registrert: {writes[0].Note}";
        var parts = new List<string>();
        if (recorded.Count > 0)
            parts.Add($"Registrert {recorded.Count}: {recorded.Count(w => w.Verdict == ReviewCaseVerdictKind.Passed)} bestått, {recorded.Count(w => w.Verdict == ReviewCaseVerdictKind.Failed)} feilet");
        if (already > 0) parts.Add($"{already} var allerede registrert for denne kjøringen");
        if (open > 0) parts.Add($"{open} ikke registrert (kjøringen viser ikke alt testtilfellet navngir)");
        // 2026-12-12 (final hardening): nothing written says why (the first case's reason), not only that nothing happened.
        return parts.Count == 0 ? $"Ingenting ble registrert: {writes[0].Note}" : string.Join(" · ", parts) + ".";
    }

    private static string Journey(string id) => id switch { "rapportmottak" => "Rapportmottak", "periodeavslutning" => "Periodeavslutning", "utdanningsdata" => "Utdanningsdata", _ => id };

    public static string JourneyState(JourneyRunState state) => state switch
    {
        JourneyRunState.Running => "Kjører",
        JourneyRunState.Completed => "Fullført",
        JourneyRunState.Partial => "Delvis verifisert",
        JourneyRunState.NotVerified => "Ikke verifisert",
        JourneyRunState.Failed => "Feilet",
        JourneyRunState.Blocked => "Blokkert",
        _ => "Avbrutt",
    };

    /// <summary>2026-12-13 (status honesty): a completed run (every mandatory step verified) whose detail shows unverified steps or limitations
    /// reads «Fullført · med begrensninger» in amber, never a plain green «Fullført» next to «3 av 5 steg verifisert · 2 begrensninger».</summary>
    internal static bool CompletedWithLimits(IntegrationJourneyRunSummary run) =>
        run.State == JourneyRunState.Completed && (run.LimitationCount > 0 || run.VerifiedSteps < run.TotalSteps);

    internal static string JourneyResult(IntegrationJourneyRunSummary run) => CompletedWithLimits(run) ? "Fullført · med begrensninger" : JourneyState(run.State);

    internal static UiColor JourneyResultTone(IntegrationJourneyRunSummary run) => CompletedWithLimits(run) ? UiColor.Warning : JourneyTone(run.State);

    private static UiColor JourneyTone(JourneyRunState state) => state switch
    {
        JourneyRunState.Completed => UiColor.Success,
        JourneyRunState.Failed => UiColor.Danger,
        JourneyRunState.Partial or JourneyRunState.NotVerified or JourneyRunState.Blocked => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    public static string EducationState(ActiveEventRunStatus status) => status switch
    {
        ActiveEventRunStatus.Running => "Kjører",
        ActiveEventRunStatus.Completed => "Fullført",
        ActiveEventRunStatus.CompletedWithLimitedEvidence => "Fullført, begrenset bevis",
        ActiveEventRunStatus.Failed => "Feilet",
        ActiveEventRunStatus.SafetyBlocked => "Stoppet av sikkerhetssjekk",
        ActiveEventRunStatus.Inconclusive => "Uavklart",
        _ => "Avbrutt",
    };

    private static UiColor EducationTone(ActiveEventRunStatus status) => status switch
    {
        ActiveEventRunStatus.Completed => UiColor.Success,
        ActiveEventRunStatus.Failed => UiColor.Danger,
        ActiveEventRunStatus.CompletedWithLimitedEvidence or ActiveEventRunStatus.SafetyBlocked or ActiveEventRunStatus.Inconclusive => UiColor.Warning,
        _ => UiColor.Neutral,
    };
}
