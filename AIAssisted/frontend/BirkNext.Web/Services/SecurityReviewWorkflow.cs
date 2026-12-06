using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>
/// M01 Kode 6/7 as guided steps with two independent review capabilities: the static security review (imported source evidence, no target
/// contact) and runtime security verification (approved synthetic DEV/QA context). A blocked runtime verification never blocks a supported
/// static review, and a completed static review never unblocks runtime execution. Derived from the page's existing state (source scope,
/// prerequisites, live readiness, stored result); runtime that cannot be exercised is RUNTIME UNVERIFIED, never done.
/// </summary>
public static class SecurityReviewWorkflow
{
    /// <summary>Static review readiness from the selected source and the source-evidence prerequisites.</summary>
    public static (string Label, GuidedStepState State, string Detail) StaticReadiness(bool hasSource, ClassificationPresentation.MissingView needed)
    {
        if (!hasSource) return ("Blokkert – for lite relevant kildebevis", GuidedStepState.Blocked, "Velg et snapshot fra Source Analysis med M2LB-kilden. Uten det blir ingenting vurdert statisk.");
        var missing = needed.Rows.Where(r => r.Group == ClassificationMissingGroup.SourceEvidence && r.Counts).Select(r => r.Title).ToList();
        return missing.Count > 0
            ? ("Klar, men med begrensede bevis", GuidedStepState.Done, $"Den statiske vurderingen kan kjøres. Kildebevis mangler for: {string.Join(", ", missing)}.")
            : ("Klar for statisk vurdering", GuidedStepState.Done, "Valgt kilde dekker modellen, CDC og tilgangskontrollen som den statiske vurderingen leser.");
    }

    public static IReadOnlyList<GuidedStep> Derive(bool hasEnvironment, bool hasSource, ClassificationPresentation.MissingView needed, bool liveCanRun, string liveReason,
        ClassificationReviewResult? result)
    {
        var (staticLabel, staticState, staticDetail) = StaticReadiness(hasSource, needed);
        var runtimeItems = needed.Rows.Count(r => r.Group is ClassificationMissingGroup.RequiredForLiveChecks or ClassificationMissingGroup.RuntimeEvidence && r.Counts);
        var executedRuntime = result?.Checks.Count(c => c.Provenance == IntegrationEvidenceSource.NetworkProbe) ?? 0;
        var steps = new List<GuidedStep>
        {
            new("scope", "Velg omfang og bevis", hasEnvironment ? GuidedStepState.Done : GuidedStepState.Current, hasEnvironment ? (hasSource ? "Miljø · kilde valgt" : "Miljø · ingen kilde") : "Ingen målmiljø",
                hasEnvironment ? "Vurderinger lagres per målmiljø. Kildesnapshot velges under Kildebevis (tilgjengelig betyr ikke valgt)." : "Velg et aktivt målmiljø. Vurderinger lagres per miljø."),
            new("requirements", "Gå gjennom sikkerhetskravene", GuidedStepState.Done, $"{SecurityControlMatrix.Families.Count} kontrollfamilier",
                "SEC-01 gradering · SEC-02 videreføring · SEC-03 tilgangskontroll · SEC-04 lekkasje · SEC-05 systemer videre · SEC-06 revisjon · SEC-07 feil og gjenoppretting – gruppert fra de eksisterende sjekkene. Etter en kjøring viser hver rad sjekkene bak."),
            new("static", "Kjør statisk sikkerhetsvurdering", hasEnvironment && staticState != GuidedStepState.Blocked && result is null ? GuidedStepState.Current : staticState, staticLabel,
                $"{staticDetail} En sperre i kildekoden viser at en mekanisme finnes, ikke at tilgangskontrollen for Kode 6/7 er riktig. Ingen statiske funn betyr ikke Bestått."),
            new("runtime-context", "Forbered testkontekst for kjøring", liveCanRun ? GuidedStepState.Done : GuidedStepState.Blocked, liveCanRun ? "Godkjent DEV/QA-kontekst" : "Blokkert – krav mangler",
                liveCanRun ? "Syntetiske testbarn og identiteter er satt opp for et godkjent DEV/QA-miljø (verdiene vises aldri)." : $"{liveReason} {runtimeItems} punkter for kjøring mangler. Dette stopper aldri den statiske vurderingen.",
                DisabledReason: liveCanRun ? null : "Kjøringskontroll forblir ikke bekreftet til en godkjent syntetisk kontekst finnes."),
            new("runtime", "Start kjøringskontroll", executedRuntime > 0 ? GuidedStepState.Done : liveCanRun ? GuidedStepState.Waiting : GuidedStepState.Blocked,
                executedRuntime > 0 ? $"{executedRuntime} kjøringssjekker utført" : liveCanRun ? "Ikke kjørt – start den selv" : "KJØRING IKKE BEKREFTET",
                executedRuntime > 0 ? "Hver kjøringssjekk sammenligner forventet og observert resultat for en syntetisk identitet. Blokkert eller hoppet over er verken Bestått eller Feilet."
                    : "Kjøringskontroll kjøres bare når du selv starter den med en godkjent kontekst. Den kjøres aldri bare fordi du åpner siden eller sjekker status."),
        };
        steps.Add(result is null
            ? new("matrix", "Gå gjennom sikkerhetsmatrisen og risikoene", GuidedStepState.Waiting, "Etter en vurdering",
                "Statiske bevis og kjøringskontroll side om side per kontrollfamilie, med restrisiko og neste steg. At det ikke er funn, beviser ikke at Kode 6/7 er beskyttet.")
            : new("matrix", "Gå gjennom sikkerhetsmatrisen og risikoene", GuidedStepState.Done, MatrixSummary(SecurityControlMatrix.Build(result)),
                "Se sikkerhetsmatrisen for Kode 6/7 under. Restrisiko vises til kjøringsbevis eller en manuell beslutning lukker den."));
        var first = steps.FindIndex(s => s.State == GuidedStepState.Current);
        return [.. steps.Select((s, i) => i > first && first >= 0 && s.State == GuidedStepState.Current ? s with { State = GuidedStepState.Waiting } : s)];
    }

    public static string MatrixSummary(IReadOnlyList<SecurityControlMatrix.Row> rows) =>
        $"{rows.Count(r => r.Result == "Passed")} bestått · {rows.Count(r => r.Result == "Failed")} feilet · {rows.Count(r => r.Result == "Partial")} delvis · {rows.Count(r => r.Result == "Not assessed")} ikke vurdert";
}
