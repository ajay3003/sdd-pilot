using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>
/// M01 – Gradert tilgang (Kode 6/7): one per-control-family security matrix over a stored review, with static and runtime evidence kept apart.
/// Families are a documented review rule over the EXISTING check ids and areas (no new control records, no new analyzer): a check with
/// provenance SourceCode is static evidence; NetworkProbe is runtime verification. A guard found in source is a mechanism, not verified protection;
/// a CDC mapping is not runtime propagation; no static finding is not Passed; Passed requires runtime observations that all passed.
/// </summary>
public static class SecurityControlMatrix
{
    public sealed record Family(string Id, string Title, string Requirement, IReadOnlySet<ClassificationArea> Areas, IReadOnlySet<string> CheckIds, string Unknown, string Evidence);

    public sealed record Row(Family Family, string Static, string Runtime, string Result, string ResidualRisk, string NextAction, int StaticChecks, int RuntimeChecks,
        IReadOnlyList<string> CheckIds)
    {
        /// <summary>How the result was established: runtime probe, static source analysis (with analyzer version), or nothing yet.</summary>
        public string Method { get; init; } = "";
    }

    public static string VerificationMethod(int staticChecks, int runtimeChecks, int? analyzerVersion) =>
        runtimeChecks > 0 ? $"Kjøringstest med syntetiske identiteter ({runtimeChecks} {(runtimeChecks == 1 ? "sjekk" : "sjekker")})" + (staticChecks > 0 ? $" + statisk kildeanalyse{(analyzerVersion is { } v ? $" (analysator v{v})" : "")}" : "")
        : staticChecks > 0 ? $"Statisk kildeanalyse{(analyzerVersion is { } a ? $" (analysator v{a})" : "")} – ingen kjøringskontroll"
        : "Ikke bekreftet med noen metode ennå";

    /// <summary>Norwegian display text for a row label; the English label stays the logic and data-attribute key.</summary>
    public static string Label(string label) => label switch
    {
        "Passed" => "Bestått",
        "Failed" => "Feilet",
        "Partial" => "Delvis",
        "Evidence found" => "Bevis funnet",
        "Partial evidence" => "Delvise bevis",
        "Potential issue" => "Mulig problem",
        "No supporting evidence found" => "Fant ingen støttende bevis",
        "Not assessed" => "Ikke vurdert",
        _ => label,
    };

    private static IReadOnlySet<ClassificationArea> A(params ClassificationArea[] areas) => areas.ToHashSet();
    private static IReadOnlySet<string> C(params string[] ids) => ids.ToHashSet(StringComparer.Ordinal);

    public static readonly IReadOnlyList<Family> Families =
    [
        new("SEC-01", "Kode 6/7-gradering", "Beskyttede graderinger blir gjenkjent og representert.", A(ClassificationArea.Model), C(),
            "om graderingen brukes på ekte poster", "svar ved kjøring for syntetiske barn på hvert nivå"),
        new("SEC-02", "Videreføring av gradering", "Graderingen overlever CDC-/hendelsesflyten og transformasjoner i integrasjoner.", A(ClassificationArea.Pipeline, ClassificationArea.Guard), C("level-change"),
            "om graderingen kommer frem uendret ved kjøring (en kobling i kildekoden er ikke videreføring)", "en observert melding eller post med forventet nivå"),
        new("SEC-03", "Håndheving av tilgangskontroll", "Beskyttede operasjoner er sperret med tilgangskontroll.",
            A(ClassificationArea.DirectAccess, ClassificationArea.Search, ClassificationArea.GraphQL, ClassificationArea.ChildAccess, ClassificationArea.Grants, ClassificationArea.EmergencyAccess), C("parallel-authorization"),
            "om sperren tar riktig beslutning for hver identitet (en sperre i kildekoden er en mekanisme, ikke en bekreftet beslutning)", "forespørsler ved kjøring med og uten tilgang, med forventet tillat/avvis"),
        new("SEC-04", "Lekkasje av beskyttede data", "Beskyttede felt og svar holdes tilbake for brukere uten tilgang.",
            A(ClassificationArea.Privacy, ClassificationArea.Caching), C("access-profile-antidisclosure", "search-count", "browser-storage"),
            "om beskyttede data kan lekke gjennom svar, antall, mellomlager eller nettleseren", "svar og antall ved kjøring for en identitet uten tilgang"),
        new("SEC-05", "Beskyttelse i systemer videre", "Tjenester og integrasjoner videre beholder beskyttelsen.", A(ClassificationArea.Consistency), C(),
            "om systemer som bruker dataene, gir samme beskyttelse (det finnes ingen felles kontroll; hver vurdering sjekker sine egne krav)", "bevis hos mottakeren, i vurderingen der (f.eks. domenekrav i Skolenærvær)"),
        new("SEC-06", "Revisjon og sporbarhet", "Tilgang og endringer i gradering kan spores uten å vise beskyttede data.",
            A(ClassificationArea.AuditAccess, ClassificationArea.ReadLogging, ClassificationArea.Observability), C(),
            "om hendelser faktisk sendes og fanges opp (logging som er satt opp, er ikke en registrert hendelse)", "registrerte revisjonsposter og telemetri for testforespørsler"),
        new("SEC-07", "Feil og gjenoppretting", "Beskyttelsen holder ved feil, manglende data, nye forsøk og forsinkede hendelser.", A(),
            C("access-authz-fail-closed", "access-policy-handler", "readlog-fail-closed", "cdc-unknown-level"),
            "om feilveier stenger tilgangen ved kjøring", "oppførsel ved kjøring når graderingen mangler eller er ukjent (det finnes ingen trygg kjøringssjekk for dette ennå)"),
    ];

    private static bool In(Family f, ClassificationCheck c) => f.CheckIds.Contains(c.CheckId) || f.Areas.Contains(c.Area);

    public static IReadOnlyList<Row> Build(ClassificationReviewResult result)
    {
        var sourceRan = result.Checks.Any(c => c.Provenance == IntegrationEvidenceSource.SourceCode);
        return [.. Families.Select(f =>
        {
            var mine = result.Checks.Where(c => In(f, c)).ToList();
            var stat = mine.Where(c => c.Provenance == IntegrationEvidenceSource.SourceCode).ToList();
            var live = mine.Where(c => c.Provenance == IntegrationEvidenceSource.NetworkProbe).ToList();
            var staticLabel = !sourceRan ? "Not assessed"
                : stat.Count == 0 ? "No supporting evidence found"
                : stat.Any(c => c.State is ClassificationState.IssueDetected or ClassificationState.Fail) ? "Potential issue"
                : stat.Any(c => c.State is ClassificationState.Warning or ClassificationState.NeedsDecision or ClassificationState.DocumentedOnly or ClassificationState.NotFound) ? "Partial evidence"
                : "Evidence found";
            var runtimeLabel = live.Count == 0 ? "Not assessed"
                : live.Any(c => c.State is ClassificationState.Fail or ClassificationState.IssueDetected) ? "Failed"
                : live.All(c => c.State == ClassificationState.Pass) ? "Passed"
                : "Partial";
            var result_ = runtimeLabel switch
            {
                "Failed" => "Failed",
                "Passed" when staticLabel != "Potential issue" => "Passed",
                "Passed" or "Partial" => "Partial",
                _ => "Not assessed",
            };
            var residual = runtimeLabel switch
            {
                "Failed" => "Bekreftet feil ved kjøring: beskyttelsen holdt ikke for en testet forespørsel.",
                "Passed" => staticLabel == "Potential issue" ? "Kjøringssjekkene er bestått, men et mulig problem i kildekoden må fortsatt avgjøres." : "Bekreftet bare for identitetene og flatene som er testet.",
                _ => staticLabel switch
                {
                    "Potential issue" => $"Mulig statisk problem (ikke en bekreftet feil); ukjent: {f.Unknown}.",
                    "Evidence found" or "Partial evidence" => $"Mekanisme funnet i kildekoden; ukjent: {f.Unknown}.",
                    "No supporting evidence found" => $"Mangler kildebevis; ukjent: {f.Unknown}.",
                    _ => $"Ikke vurdert; ukjent: {f.Unknown}.",
                },
            };
            var next = runtimeLabel == "Failed" ? "Undersøk kjøringssjekken som feilet, og registrer en beslutning."
                : staticLabel is "Not assessed" or "No supporting evidence found" && f.Id != "SEC-05" ? "Knytt til kildebevis som dekker denne familien (Kildebevis)."
                : runtimeLabel == "Not assessed" ? $"Kjøringskontroll trengs: {f.Evidence}."
                : "Registrer den manuelle sikkerhetsvurderingen for det kjøringssjekker ikke kan dekke.";
            return new Row(f, staticLabel, runtimeLabel, result_, residual, next, stat.Count, live.Count, [.. mine.Select(c => c.CheckId).Distinct()])
                { Method = VerificationMethod(stat.Count, live.Count, result.AnalyzerVersion) };
        })];
    }

    public static string Tone(string label) => label switch
    {
        "Passed" or "Evidence found" => "ready",
        "Failed" => "fail",
        "Potential issue" => "attention",
        "Partial" or "Partial evidence" => "warning",
        _ => "muted",
    };
}
