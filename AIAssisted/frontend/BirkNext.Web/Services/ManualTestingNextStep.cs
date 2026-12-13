namespace BirkNext.Web.Services;

/// <summary>
/// Testoversikt's one next step (2026-12-01, manual tester UX): the single most useful thing to do now in the selected scope, so the page answers
/// «what do I do next» the way Teknisk testoversikt does. First match wins: nothing to test yet → no test cases yet → P1 scenarios without
/// test cases → test cases not ready → run the ready ones. Only stored figures decide; nothing is computed differently from the figures shown.
/// 2026-12-03: the units are the «Testgrunnlag» units — acceptance scenarios (and documented tests) are what gets test cases; requirements without
/// a scenario are said apart and never counted as scenarios without test cases (before: «131 scenarioer, ingen testtilfeller» for 65 scenarios and
/// 66 requirements on M2LB → SkoleService).
/// </summary>
public static class ManualTestingNextStep
{
    public enum Kind { Import, Discover, Clarify, P1Uncovered, Prepare, Run }

    /// <param name="Href">Where the action goes; null when the page performs it (opening exactly the P1 scenarios in Finn og forstå).</param>
    public sealed record Step(Kind Kind, string Text, string Action, string? Href);

    /// <param name="basis">The scope's «Testgrunnlag» (acceptance scenarios, documented tests, requirements without a scenario).</param>
    /// <param name="p1Uncovered">The P1 follow-up line «N P1-scenarioer uten testtilfelle», or null when there is none.</param>
    public static Step Of(ManualTestingOverviewPresentation.Figures fig, ManualTestingOverviewPresentation.Basis basis, string? p1Uncovered)
    {
        var eligible = basis.Eligible ?? 0;
        var requirements = basis.RequirementOnly ?? 0;
        if (eligible == 0 && requirements == 0)
            return new(Kind.Import, "Ingen scenarioer i utvalget ennå. Importer prosjektets spesifikasjoner, eller velg et bredere utvalg.", "Importer prosjekt", "project-import");
        var also = requirements > 0 ? $" I tillegg finnes {requirements:N0} krav uten scenario." : "";
        if (eligible == 0)
            return new(Kind.Clarify, $"Ingen akseptansescenarioer i utvalget, bare {requirements:N0} krav uten scenario. De må få scenarioer eller avklares før de kan testes.",
                "Se kravene i Finn og forstå", ManualTestingPresentation.DiscoverRoute);
        if (fig.Cases == 0)
            return new(Kind.Discover, $"{Scenarios(basis)} er funnet. Ingen har testtilfeller i det valgte utvalget.{also} Velg scenarioene du vil teste i Finn og forstå.",
                "Finn scenarioer å teste", ManualTestingPresentation.DiscoverRoute);
        if (p1Uncovered is { Length: > 0 } p1)
            return new(Kind.P1Uncovered, $"{p1}. Lag testtilfeller for dem først.", "Se P1-scenarioene", null);
        if (fig.Ready < fig.Cases)
            return new(Kind.Prepare, $"{fig.Cases - fig.Ready} av {fig.Cases} testtilfeller er ikke klare til kjøring.", "Gjør klar i Planlegg og klargjør",
                ManualTestingPresentation.PlanRoute);
        // 2026-12-13 (status honesty): «Alle … klare» is about the test cases; scenarios (P2/P3 …) still without a test case are said in the same line.
        var uncovered = Math.Max(0, eligible - (basis.EligibleCovered ?? eligible));
        var gaps = uncovered > 0 ? $" {uncovered:N0} scenario{(uncovered == 1 ? "" : "er")} mangler fortsatt testtilfelle." : "";
        return new(Kind.Run, $"Alle {fig.Cases} testtilfeller er klare til kjøring.{gaps}", "Kjør testene", ManualTestingPresentation.PlansRoute);
    }

    /// <summary>«65 akseptansescenarioer», «1 akseptansescenario og 2 dokumenterte tester» — the eligible units by their own names.</summary>
    private static string Scenarios(ManualTestingOverviewPresentation.Basis b)
    {
        var a = b.Acceptance ?? 0; var d = b.Documented ?? 0;
        var acceptance = $"{a:N0} akseptansescenario{(a == 1 ? "" : "er")}";
        var documented = $"{d:N0} dokumentert{(d == 1 ? "" : "e")} test{(d == 1 ? "" : "er")}";
        return a > 0 && d > 0 ? $"{acceptance} og {documented}" : a > 0 ? acceptance : documented;
    }
}
