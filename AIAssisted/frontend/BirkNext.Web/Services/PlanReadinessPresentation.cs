using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-07 (user: «auto status logic for testplans based on test cases status»): the words and tone of a plan's derived status
/// (<see cref="TestPlanReadiness"/>). Shown on the plan cards, in Testplaner and next to the plan's name in Planlegg og klargjør.
/// </summary>
public static class PlanReadinessPresentation
{
    public static string Label(TestPlanReadiness r) => r.State switch
    {
        TestPlanReadinessState.Empty => "Ingen testtilfeller ennå",
        TestPlanReadinessState.WaitingForAnswer => $"Venter på svar · {r.Waiting} {Cases(r.Waiting)}",
        TestPlanReadinessState.InProgress => $"Under arbeid · {r.Approved} av {r.Active} godkjent",
        TestPlanReadinessState.Hindered => "Kan ikke kjøres ennå",
        TestPlanReadinessState.ApprovedWithLimits => $"Godkjent – ikke klar · {r.Limits.Count} {(r.Limits.Count == 1 ? "mangel" : "mangler")}",
        _ => $"Klar for kjøring · {r.Active} {Cases(r.Active)}",
    };

    public static string Tone(TestPlanReadiness r) => r.State switch
    {
        TestPlanReadinessState.ReadyToRun => "ok",
        TestPlanReadinessState.WaitingForAnswer or TestPlanReadinessState.Hindered or TestPlanReadinessState.ApprovedWithLimits => "warn",
        TestPlanReadinessState.InProgress => "info",
        _ => "muted",
    };

    /// <summary>What the status means and what is left (the hover text).</summary>
    public static string Title(TestPlanReadiness r)
    {
        var why = r.State switch
        {
            TestPlanReadinessState.Empty => "Testplanen har ingen aktive testtilfeller.",
            TestPlanReadinessState.WaitingForAnswer => $"{r.Waiting} {Cases(r.Waiting)} venter på svar fra noen andre før de kan godkjennes.",
            TestPlanReadinessState.InProgress => $"{r.InProgress} {Cases(r.InProgress)} er ikke godkjent for kjøring ennå.",
            TestPlanReadinessState.Hindered => $"Alle testtilfellene er godkjent, men {r.Hindered} har en hindring: {r.Hindrance}",
            TestPlanReadinessState.ApprovedWithLimits => $"Alle aktive testtilfeller er godkjent, men testplanen er ikke klar for kjøring: {string.Join("; ", r.Limits)}.",
            _ => "Alle aktive testtilfeller er godkjent for kjøring, og ingen har en hindring.",
        };
        return why + " Statusen regnes ut fra testtilfellene (fjernede telles ikke) og kan ikke settes for hånd.";
    }

    private static string Cases(int n) => n == 1 ? "testtilfelle" : "testtilfeller";
}
