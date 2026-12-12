namespace BirkNext.TestPlanning;

/// <summary>A run of Integration Quality Review → Skolenærvær a testplan case can name in «Sjekk i Integration review».</summary>
public sealed record IntegrationReviewCheckName(string Id, string Label, IReadOnlyList<string> Aliases, string Description);

/// <summary>What one pack run showed for the check it covers (Passed true/false; null = it ran but could not be judged).</summary>
public sealed record IntegrationReviewRunResult(string CheckId, bool? Passed, string Summary, IReadOnlyList<ReviewCaseLine>? Lines = null);

/// <summary>«Registrer i testplaner» after a run on Integration Quality Review → Skolenærvær: the run (its id makes the write idempotent) and
/// what it showed per check it covers.</summary>
public sealed record IntegrationReviewRecordRequest(string ProjectKey, string RunId, string? Environment, IReadOnlyList<IntegrationReviewRunResult> Results);

/// <summary>
/// 2026-12-11 (user: Skolenærvær Testing merged into Integration Quality Review; seeded testplans get the badge «Sjekkes av Integration review»):
/// ONE rule for testplan cases proved by the runs on Integration Quality Review → Skolenærvær — like <see cref="ApiReviewCaseChecks"/> and
/// <see cref="PipelineReviewCaseChecks"/>. A case names the runs in «Sjekk i Integration review»; after a run, «Registrer i testplaner» writes
/// Bestått / Feilet by «Integration Quality Review» once per case and run. A run judges only the check it covers: a case naming a check the
/// run did not cover is partly checked and never written.
/// </summary>
public static class IntegrationReviewCaseChecks
{
    public const string Key = "integration-review-checks";
    public const string By = "Integration Quality Review";
    /// <summary>Evidence marker of one pack run: a case gets one result per run.</summary>
    public const string RunMarker = "iqr-pack-run:";

    public const string DryRun = "dry-run";
    public const string Rapportmottak = "rapportmottak";
    public const string Utdanningsdata = "utdanningsdata";
    public const string PeriodLock = "period-lock";

    /// <summary>2026-12-12 (final hardening): why a dry run is never registered in testplaner (button tooltip, and the server's verdict).</summary>
    public const string DryRunNotRecorded = "En tørrkjøring sender ingenting og registreres ikke som testresultat.";

    /// <summary>2026-12-12 (final hardening): a dry-run result (nothing was sent).</summary>
    public static bool IsDryRun(IntegrationReviewRunResult result) => string.Equals(result.CheckId, DryRun, StringComparison.OrdinalIgnoreCase);

    public static readonly IReadOnlyList<IntegrationReviewCheckName> Known =
    [
        // 2026-12-12 (final hardening): a dry run sends nothing, so it is never a test result (see DryRunNotRecorded).
        new(DryRun, "Tørrkjøring", ["dry run", "dry-run", "tørrkjøring", "kjør alle skolenærvær-tester", "kjør alle tester"],
            "«Kjør alle Skolenærvær-tester»: every scenario is validated and its XML generated from the XSD; nothing is sent to TT02. Shows readiness only — never registered as Bestått or Feilet."),
        new(Rapportmottak, "Rapportmottak", ["rapportmottak", "report intake", "rapportmottak run", "altinn tt02"],
            "A real Rapportmottak run to Altinn TT02 (after confirmation). Bestått when the Altinn steps are verified; MU and later steps are not observed by BirkNext."),
        new(Utdanningsdata, "Utdanningsdata", ["utdanningsdata", "education cdc", "active event", "cdc"],
            "A synthetic Utdanningsdata CDC event sent from the Skolenærvær tab (Active Event tests, after confirmation). Bestått when the run passed."),
        new(PeriodLock, "Periodelås", ["periodelås", "period lock", "lås testperiode lokalt", "local period lock"],
            "«Lås testperiode lokalt» against a local M2LB. Bestått for Låst and Allerede låst (409, expected); Feilet when the lock was refused or failed."),
    ];

    public static (IReadOnlyList<IntegrationReviewCheckName> Checks, IReadOnlyList<string> Unknown) Parse(string? value)
    {
        var checks = new List<IntegrationReviewCheckName>();
        var unknown = new List<string>();
        foreach (var part in (value ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var hit = Known.FirstOrDefault(k => string.Equals(k.Id, part, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Label, part, StringComparison.OrdinalIgnoreCase)
                || k.Aliases.Contains(part, StringComparer.OrdinalIgnoreCase));
            if (hit is null) unknown.Add(part);
            else if (!checks.Contains(hit)) checks.Add(hit);
        }
        return (checks, unknown);
    }

    public static IReadOnlyList<IntegrationReviewCheckName> ChecksOf(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key)).Checks;

    public static bool IsReviewChecked(TestCaseEdits edits) => ChecksOf(edits).Count > 0;

    /// <summary>A plan with at least one such case: Testplaner shows «Sjekkes av Integration review».</summary>
    public static bool PlanIsReviewChecked(TestPlanDraft plan) => plan.Cases.Any(c => ToolTestPlans.Active(c) && IsReviewChecked(c.Edits));

    /// <summary>
    /// The case's verdict from one run: Failed when a check the case names failed in the run; Passed only when the run covered every check the
    /// case names and each passed; partly checked when the run covered some of them; not checked when it covered none (or could not judge).
    /// </summary>
    public static ReviewCaseVerdict Judge(IReadOnlyList<string> checkIds, IReadOnlyList<IntegrationReviewRunResult> results)
    {
        var names = Known.Where(k => checkIds.Contains(k.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        if (names.Count == 0) return new(ReviewCaseVerdictKind.NotChecked, "The case names no run of Integration Quality Review → Skolenærvær.", []);
        // 2026-12-12 (final hardening): a dry run sends nothing — its result is never judged (never Bestått, never Feilet); the check it covers
        // stays not checked. A run with nothing but dry-run results says so.
        if (results.Count > 0 && results.All(IsDryRun)) return new(ReviewCaseVerdictKind.NotChecked, DryRunNotRecorded, []);
        results = [.. results.Where(r => !IsDryRun(r))];
        var covered = names.Select(n => (Name: n, Result: results.FirstOrDefault(r => string.Equals(r.CheckId, n.Id, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Result is not null).ToList();
        var lines = covered.SelectMany(x => x.Result!.Lines ?? [new ReviewCaseLine("Skolenærvær", x.Name.Label, x.Result.Passed switch { true => "Pass", false => "Fail", _ => "Not judged" }, x.Result.Summary)]).ToList();
        if (covered.FirstOrDefault(x => x.Result!.Passed == false) is { Name: not null } failed)
            return new(ReviewCaseVerdictKind.Failed, $"Feilet i {failed.Name.Label}: {failed.Result!.Summary}", lines);
        var passed = covered.Where(x => x.Result!.Passed == true).ToList();
        if (passed.Count == names.Count)
            return new(ReviewCaseVerdictKind.Passed, $"Bestått: {string.Join(" ", passed.Select(x => $"{x.Name.Label} — {x.Result!.Summary}"))}", lines);
        var open = names.Where(n => passed.All(p => p.Name != n)).Select(n => n.Label).ToList();
        return passed.Count > 0
            ? new(ReviewCaseVerdictKind.PartlyChecked, $"Delvis sjekket: denne kjøringen viser ikke {string.Join(", ", open)}. Ikke registrert.", lines)
            : new(ReviewCaseVerdictKind.NotChecked, $"Ikke sjekket: denne kjøringen viser ikke {string.Join(", ", open)}.", lines);
    }
}
