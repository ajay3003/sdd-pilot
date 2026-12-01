namespace BirkNext.Web.Services;

/// <summary>
/// Testoversikt's one next step (2026-12-01, manual tester UX): the single most useful thing to do now in the selected scope, so the page answers
/// «what do I do next» the way Teknisk testoversikt does. First match wins: nothing to test yet → no test cases yet → P1 scenarios without
/// test cases → test cases not ready → run the ready ones. Only stored figures decide; nothing is computed differently from the figures shown.
/// </summary>
public static class ManualTestingNextStep
{
    public enum Kind { Import, Discover, P1Uncovered, Prepare, Run }

    /// <param name="Href">Where the action goes; null when the page performs it (opening exactly the P1 scenarios in Finn og forstå).</param>
    public sealed record Step(Kind Kind, string Text, string Action, string? Href);

    /// <param name="p1Uncovered">The P1 follow-up line «N P1-scenarioer mangler testtilfeller», or null when there is none.</param>
    public static Step Of(ManualTestingOverviewPresentation.Figures fig, string? p1Uncovered)
    {
        if (fig.Scenarios is null or 0)
            return new(Kind.Import, "Ingen scenarioer i utvalget ennå. Importer prosjektets spesifikasjoner, eller velg et bredere utvalg.", "Importer prosjekt", "project-import");
        if (fig.Cases == 0)
            return new(Kind.Discover, $"{fig.Scenarios:N0} scenarioer, ingen testtilfeller ennå. Velg scenarioene du vil teste i Finn og forstå.", "Finn scenarioer å teste",
                ManualTestingPresentation.DiscoverRoute);
        if (p1Uncovered is { Length: > 0 } p1)
            return new(Kind.P1Uncovered, $"{p1}. Lag testtilfeller for dem først.", "Se P1-scenarioene", null);
        if (fig.Ready < fig.Cases)
            return new(Kind.Prepare, $"{fig.Cases - fig.Ready} av {fig.Cases} testtilfeller er ikke klare til testing.", "Gjør klar i Planlegg og klargjør",
                ManualTestingPresentation.PlanRoute);
        return new(Kind.Run, $"Alle {fig.Cases} testtilfeller er klare til testing.", "Kjør testene", ManualTestingPresentation.PlansRoute);
    }
}
