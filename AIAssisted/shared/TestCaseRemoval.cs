namespace BirkNext.TestPlanning;

/// <summary>
/// 2026-12-08 (user: «not good idea to delete testcases that are imported … only delete on handwritten test cases and instead have Remove»): when a
/// test case may leave a plan for good («Slett») and when it is only taken out of the plan («Fjern fra testplanen»: status «Fjernet» with a reason, which
/// keeps its history, results, Azure DevOps link and user story/acceptance criterion, and «Ta med igjen» undoes it). The same rules in the browser
/// (what the menus offer, and why not) and on the server (a save that drops such a case is refused), so no path deletes what must be kept.
/// </summary>
public static class TestCaseRemoval
{
    /// <summary>A case a person wrote in the plan (not imported from a scenario of the specification or another source).</summary>
    public static bool IsHandWritten(TestCaseDraft c) => c.Source.Kind == ScenarioSourceKind.Manual;

    /// <summary>The case's occurrence in Testgjennomføring: its scenario's, or its own when it has none (as <see cref="PlanOccurrences"/> groups them).</summary>
    public static string OccurrenceKey(TestCaseDraft c) => c.ParentScenario is { } sid ? "scenario:" + sid : "case:" + c.Source.ScenarioId;

    /// <summary>Whether recorded results (any round) belong to the case: its own result, or a result recorded for its whole scenario.</summary>
    public static bool HasResults(TestCaseDraft c, IReadOnlyDictionary<string, List<ScenarioExecutionEvent>> eventsByOccurrence) =>
        eventsByOccurrence.TryGetValue(OccurrenceKey(c), out var events)
        && events.Any(e => e.CaseId is null || string.Equals(e.CaseId, c.Source.ScenarioId, StringComparison.Ordinal));

    /// <summary>Why the case cannot be deleted from the plan, or null when it can (it then leaves no trace a tester or report depends on).
    /// Checked by the server for every case a save drops (whole scenarios included); the case menu additionally offers «Slett» only for
    /// hand-written cases (<see cref="CaseDeleteBlocker"/>).</summary>
    public static string? DeleteBlocker(TestCaseDraft c, bool hasResults, bool protectedPlan)
    {
        if (protectedPlan) return "Testplanen er beskyttet, og testtilfeller i den slettes aldri. Fjern testtilfellet fra testplanen i stedet.";
        if (c.Review == TestCaseReviewState.Excluded) return "Testtilfellet er fjernet fra testplanen. Begrunnelsen og historikken beholdes, og «Ta med igjen» angrer.";
        if (c.Review == TestCaseReviewState.Superseded) return "Testtilfellet er erstattet av en nyere versjon fra kilden. Det beholdes i historikken.";
        if (hasResults) return "Testtilfellet er kjørt. Fjern det fra testplanen i stedet, så beholdes resultatene.";
        if (!string.IsNullOrWhiteSpace(c.VerifiedAzureDevOpsTestCaseId)) return "Testtilfellet er overført til Azure DevOps. Fjern det fra testplanen i stedet.";
        if (c.ReviewHistory.Count > 0 || c.Review is TestCaseReviewState.Accepted or TestCaseReviewState.NeedsClarification)
            return "Testtilfellet er gjennomgått. Fjern det fra testplanen i stedet, så beholdes historikken.";
        return null;
    }

    /// <summary>Why «Slett» is not offered for this case in the case menu, or null. Only a hand-written case is deleted one by one; an imported case
    /// keeps its link to the scenario, user story and acceptance criterion and is removed from the plan instead.</summary>
    public static string? CaseDeleteBlocker(TestCaseDraft c, bool hasResults, bool protectedPlan) =>
        DeleteBlocker(c, hasResults, protectedPlan)
        ?? (IsHandWritten(c) ? null : "Testtilfellet er hentet fra et scenario i kilden. Fjern det fra testplanen i stedet, så beholdes koblingen til brukerhistorien og akseptansekriteriet.");

    /// <summary>Why «Fjern fra testplanen» is not offered, or null.</summary>
    public static string? RemoveBlocker(TestCaseDraft c) => c.Review switch
    {
        TestCaseReviewState.Excluded => "Testtilfellet er allerede fjernet fra testplanen. «Ta med igjen» angrer.",
        TestCaseReviewState.Superseded => "Testtilfellet er erstattet av en nyere versjon fra kilden, og er ikke med i testplanen.",
        _ => null,
    };
}
