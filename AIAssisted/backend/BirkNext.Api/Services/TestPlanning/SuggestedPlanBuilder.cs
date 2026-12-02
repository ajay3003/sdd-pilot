using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// «Foreslått testplan» (2026-11-30): the preview of a suggested plan over the project's COMPLETE current discovery (never a 2,000-candidate page
/// window, never one selected document's result, never a historical inspection). Read-only: the plan is created afterwards by the ordinary
/// project-draft creation with the included ids, which validates them against this same discovery.
/// </summary>
public static class SuggestedPlanBuilder
{
    /// <param name="planned">2026-12-01: source identity → the active plan(s) it is already in (for «Utelat scenarioer som allerede er i en aktiv testplan»).</param>
    public static SuggestedPlanPreview Preview(ScenarioDiscoveryResult population, SuggestPlanRequest request, IReadOnlyDictionary<string, ScenarioTestKind> decisions, int limit,
        IReadOnlyDictionary<string, string>? planned = null)
    {
        if (!population.IsCurrent)
            throw new TestPlanException(409, "historical-discovery", "Forslaget lages bare fra gjeldende kildegrunnlag, ikke fra et historisk innsyn.");
        var catalog = SuggestedTestPlans.Catalog(population.Candidates);
        var known = catalog.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var chosen = request.PresetIds.Where(known.Contains).Distinct(StringComparer.Ordinal).ToList();
        var options = request.Options ?? new SuggestedPlanOptions();
        var (included, excluded) = SuggestedTestPlans.Evaluate(population.Candidates, chosen, options, decisions, limit, planned);
        // 2026-12-02: «Lag E2E-testplan» shows the exact outcome of each method choice before anything is created — the same Evaluate, the same
        // population, presets and options, only the method differs (the chosen method's count equals Included above).
        List<SuggestedE2EMethodCount> methods = options.OnlyE2E
            ? [.. Enum.GetValues<SuggestedE2EMethod>().Select(m =>
                {
                    var (i, x) = m == options.E2EMethod ? (included, excluded)
                        : SuggestedTestPlans.Evaluate(population.Candidates, chosen, options with { E2EMethod = m }, decisions, limit, planned);
                    return new SuggestedE2EMethodCount(m, i.Count, x.Count(e => e.Excluded == SuggestedPlanExclusion.AlreadyPlanned), x.Count(e => e.Excluded == SuggestedPlanExclusion.OverLimit),
                        i.Count(e => e.Flags.Contains(SuggestedPlanFlag.InOtherActivePlan)));
                })]
            : [];
        var notes = new List<string>();
        if (!DiscoveryScope.IsComplete(population.SelectionScope))
            notes.Add("Forslaget bygger på scenarioene fra én valgt spesifikasjon, ikke hele prosjektet. Åpne Finn og forstå uten valgt dokument for å lese alt.");
        if (population.Basis is { Problems.Count: > 0 } basis)
            notes.AddRange(basis.Problems.Select(p => "Kildegrunnlaget: " + p));
        if (chosen.Count < request.PresetIds.Count)
            notes.Add("Et forhåndsvalg finnes ikke lenger i prosjektets scenarioer og er ikke brukt.");
        // 2026-12-01 (blocker): ende-til-ende-flyter er reiser i testpakker og systemguider på applikasjonsnivå — aldri i én modul. «Bare
        // ende-til-ende-flyter» med bare moduler (eller capabilities/UI-sider) valgt gir derfor alltid 0; si hvorfor og hva som virker.
        if (options.OnlyE2E && chosen.Count > 0 && included.Count == 0
            && chosen.All(id => catalog.FirstOrDefault(p => p.Id == id)?.Kind is SuggestedPlanPresetKind.Module or SuggestedPlanPresetKind.Capability or SuggestedPlanPresetKind.UiPages))
            notes.Add("Ingen ende-til-ende-flyt går gjennom de valgte modulene (flytene ligger i testpakker og systemguider på applikasjonsnivå, og tas med for en modul bare "
                + "når modulen er et av systemene flyten går gjennom). Velg en testpakke eller systemguide, eller ingen kilde for å ta med alle ende-til-ende-flytene i prosjektet.");
        return new SuggestedPlanPreview
        {
            DiscoveryId = population.DiscoveryId, SnapshotLabel = population.SnapshotLabel, DiscoveredAt = population.DiscoveredAt,
            Presets = catalog, Chosen = chosen, Options = options, Included = included, Excluded = excluded, Limit = limit, Notes = notes,
            ProposedName = SuggestedTestPlans.ProposedName(catalog, chosen, options), E2EMethods = methods,
        };
    }
}
