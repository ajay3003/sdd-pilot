using System.Text.RegularExpressions;

namespace BirkNext.TestPlanning;

/// <summary>
/// Technical test cases (Technical Testing V2, 2026-11-28). A technical case is an ordinary saved case of the shared plan (same lifecycle, review,
/// revisions and history) whose type-specific details are stored in its existing <see cref="TestCaseEdits.TemplateValues"/> under keys «tech.*».
/// No parallel case system and no schema change. One template per test type says which fields matter; none is required (a field is filled when
/// known). Manual cases never show these fields. Values are descriptions and references — a value that looks like a credential is refused.
/// </summary>
public static partial class TechnicalCaseTemplates
{
    public const string Version = "technical-case/1";
    public const string Prefix = "tech.";

    /// <param name="Key">Stored key (without <see cref="Prefix"/>).</param>
    /// <param name="Help">Plain-language explanation shown under the field.</param>
    /// <param name="Advanced">Shown under «Avanserte tekniske detaljer».</param>
    public sealed record Field(string Key, string Label, string Help, bool Advanced = false);

    public static readonly IReadOnlyList<Field> Fields =
    [
        new("objective", "Testmål", "Hva testen skal vise, i én setning."),
        new("system", "System eller komponent", "Hvilken tjeneste eller komponent som testes."),
        new("entry", "Startpunkt eller utløser", "Kallet, meldingen eller hendelsen som starter testen."),
        new("operation", "REST-rute eller GraphQL-operasjon", "For eksempel «POST /api/skole/v1/reports» eller «query GetBarn»."),
        new("auth", "Autentisering og tilgang", "Hvilken rolle eller tilgang som trengs. Aldri passord eller token."),
        new("environment", "Miljø", "Hvilket testmiljø testen kjøres i."),
        new("testdata", "Testdata", "Hvilke testdata som brukes (navn eller referanse)."),
        new("input", "Inndata eller forespørsel", "Hva som sendes inn."),
        new("dependencies", "Nedstrøms avhengigheter", "Tjenester, køer eller databaser testen er avhengig av."),
        new("response", "Forventet respons", "Statuskode og svar som forventes."),
        new("downstream", "Forventet tilstand etterpå", "Hva som skal være endret i andre systemer."),
        new("events", "Forventede hendelser eller meldinger", "Topic, kø eller hendelse som skal publiseres."),
        new("persistence", "Lagring", "Hva som skal være lagret, og hvor.", Advanced: true),
        new("observability", "Observerbarhet", "Logg, måling eller sporing som bekrefter resultatet.", Advanced: true),
        new("correlation", "Korrelasjons- eller sporings-ID", "Hvordan kjøringen spores gjennom systemene.", Advanced: true),
        new("cleanup", "Opprydding og gjenoppretting", "Hva som må ryddes etter testen.", Advanced: true),
        new("failure", "Feilsituasjon og retry", "Forventet oppførsel ved feil, tidsavbrudd eller ny forsøk.", Advanced: true),
        new("evidence", "Kildebevis", "Kontrakt, dokument eller test i kilden som testen bygger på.", Advanced: true),
        // 2026-12-06: tools and API case fields (ApiCaseTesting.cs). «Verktøy» on every template; the API fields on API/GraphQL templates.
        new("tools", "Verktøy", "Hvilke verktøy testen bruker, skilt med «;»: Manuell, API Quality Review, Endpoint Discovery, Kode 6/7, Skolenærvær … Tomt = foreslått ut fra innholdet."),
        new("api-changes", "Endringer i kallet", "Hva som endres når kallet sendes på nytt, skilt med «;»: «barnRegistreringId = …», «criteria.birkId = 5-», «{id} = …»."),
        new("api-expect", "Forventet svar (sjekk)", "Hva svaret skal være, skilt med «;»: «status: 200», «data.reportMonth.expectedToReport = true», «data.x.reports er tom», «antall data.x.reports >= 1», «data.x finnes ikke», «tid < 2000 ms», «header Cache-Control inneholder no-store», «inneholder: {testdata:kode67-barn/kode7/birkId}», «inneholder ikke: {testdata:kode67-barn/kode6/birkId}», «feil: tekst», «ingen feil», «status = 403 (forventet nektet)», «ikke 5xx» (alt under 500 er bestått), «felt fraværende: data.barn.kommuneNr» (feltet finnes ikke eller er tomt). Testflyt (Headless E2E) bruker status, ingen feil, ikke 5xx, forventet nektet, =, finnes, felt fraværende, er tom og antall; tid, header og tekst tas ikke med."),
        // 2026-12-10: the request the case sends itself, so API Quality Review runs it without a captured call (REST needs only its route).
        new("graphql-query", "GraphQL-spørring", "Hele spørringen som sendes, for eksempel «query GetReportMonth($barnRegistreringId: UUID!, $period: String!) { reportMonth(…) { … } }». Bare spørringer (query), aldri mutation."),
        // 2026-12-11: whose sign-in the call uses. Empty = as the Target Environment says (its API credential for the API area, else the sign-in);
        // «Egen» = the tester's own sign-in, never an API credential — for a case that shows a person is refused (403) on an app-role API.
        new("api-sign-in", "Pålogging for kallet", "Tomt = som målmiljøet (API-legitimasjon for API-området, ellers innloggingen). «Egen» = testerens egen pålogging, aldri API-legitimasjon — for å vise at en person nektes (403)."),
        // 2026-12-11 (Kode 6/7 → API Quality Review): who the call is made as — a person in Test Data, never a password or token.
        new("run-as", "Kjør som", "Personen kallet gjøres som: en rad i Test Data, for eksempel «kode67-saksbehandlere/saksbehandler-b». Personens brukerId må være den som er logget inn (lokal M2LB: brukerId brukes som token). Tomt = målmiljøets pålogging."),
        new("graphql-variables", "GraphQL-variabler (JSON)", "Variablene som sendes, for eksempel {\"period\": \"2026-12\"}. «Endringer i kallet» legges oppå."),
        // 2026-12-10: the checks of «Run API Quality Review» that prove the case (ApiReviewCaseChecks) — the case gets its result from the review run.
        new("api-review-checks", "Sjekk i API review", "Sjekkene i «Run API Quality Review» som beviser testtilfellet, skilt med «;»: Introspection policy, Nitro, Schema download, Sign-in required. Da får testtilfellet resultatet fra review-kjøringen (vises under «Testplans checked by API review»)."),
        // 2026-12-11: the security checks of Pipeline Review that prove the case (PipelineReviewCaseChecks) — read from the pipeline definitions.
        // 2026-12-11: the runs of Integration Quality Review → Skolenærvær that prove the case (IntegrationReviewCaseChecks).
        new("integration-review-checks", "Sjekk i Integration review", "Kjøringene i Integration Quality Review → Skolenærvær som beviser testtilfellet, skilt med «;»: Tørrkjøring, Rapportmottak, Utdanningsdata, Periodelås. Da får testtilfellet resultatet fra kjøringen."),
        new("pipeline-review-checks", "Sjekk i Pipeline Review", "Sjekkene i Pipeline Review som beviser testtilfellet, skilt med «;»: No placeholder scans, Code scan (SAST/MSDO) runs, Every delivery pipeline scans, Image scan before push, Image scan blocks (QA/prod), Nightly rescan of deployed images. Resultatet føres fra Pipeline Review → Testplans (konfigurasjon i pipeline-kilden, ikke en kjøring)."),
        // 2026-12-13: which pipelines those checks are judged on (PipelineReviewCaseChecks.Scoped) — «backend» for SEC-06, «frontend» for SEC-07.
        new("pipeline-review-scope", "Pipelines i Pipeline Review", "Hvilke pipelines sjekkene gjelder, skilt med «;»: «frontend», «backend» (alle leveransepipelines som ikke er frontend) eller en del av et pipelinenavn, for eksempel «person-qa». Tomt = alle pipelines."),
        // 2026-12-14: the stand-in checks of Messaging Review that prove the case (MessagingReviewCaseChecks) — a policy check on a stand-in, never QA.
        new("messaging-review-checks", "Sjekk i Messaging Review", "Stand-in-sjekkene i Messaging Review som beviser testtilfellet, skilt med «;»: Message arrives, Nothing sent when the database change fails, Repeated failure goes to the dead-letter queue, Failure is retried per policy, Duplicate delivery is handled. Resultatet føres fra Messaging Review → Testplans (policy-sjekk på en stand-in, ikke en kjøring mot QA)."),
    ];

    /// <summary>The test types and the fields each one shows first (the others stay available under advanced details).</summary>
    public static readonly IReadOnlyDictionary<TestWorkCategory, string[]> Templates = new Dictionary<TestWorkCategory, string[]>
    {
        [TestWorkCategory.TechnicalApi] = ["objective", "system", "operation", "auth", "environment", "input", "response", "failure", "api-changes", "api-expect", "api-sign-in", "run-as", "api-review-checks", "tools"],
        [TestWorkCategory.TechnicalGraphQl] = ["objective", "system", "operation", "graphql-query", "graphql-variables", "auth", "environment", "input", "response", "failure", "api-changes", "api-expect", "api-sign-in", "run-as", "api-review-checks", "tools"],
        [TestWorkCategory.TechnicalIntegration] = ["objective", "system", "entry", "events", "dependencies", "downstream", "observability", "failure", "integration-review-checks", "messaging-review-checks"],
        [TestWorkCategory.TechnicalE2E] = ["objective", "entry", "dependencies", "environment", "testdata", "response", "downstream", "events", "correlation", "integration-review-checks"],
        [TestWorkCategory.Hybrid] = ["objective", "entry", "environment", "testdata", "downstream", "events"],
        [TestWorkCategory.TechnicalOther] = ["objective", "system", "environment", "response", "pipeline-review-checks", "pipeline-review-scope"],
    };

    public static IReadOnlyList<Field> For(TestWorkCategory type)
    {
        var keys = Templates.TryGetValue(type, out var k) ? k : Templates[TestWorkCategory.TechnicalOther];
        // «Verktøy» belongs to every template (2026-12-06).
        return [.. keys.Append(CaseTools.Key).Distinct().Select(key => Fields.First(f => f.Key == key))];
    }

    public static string? Value(TestCaseEdits edits, string key) => edits.TemplateValues?.GetValueOrDefault(Prefix + key);

    /// <summary>The stored type of a technical case («tech.type»), when chosen.</summary>
    public static TestWorkCategory? TypeOf(TestCaseEdits edits) =>
        Value(edits, "type") is { } t && Enum.TryParse<TestWorkCategory>(t, out var c) ? c : null;

    /// <summary>Filled technical fields of a case (for readiness: a technical case is described when its template's objective, entry/operation and
    /// expected response/state are known).</summary>
    public static int Filled(TestCaseEdits edits) => Fields.Count(f => !string.IsNullOrWhiteSpace(Value(edits, f.Key)));

    public static bool Described(TestCaseEdits edits) =>
        !string.IsNullOrWhiteSpace(Value(edits, "objective"))
        && (!string.IsNullOrWhiteSpace(Value(edits, "entry")) || !string.IsNullOrWhiteSpace(Value(edits, "operation")))
        && (!string.IsNullOrWhiteSpace(Value(edits, "response")) || !string.IsNullOrWhiteSpace(Value(edits, "downstream")) || !string.IsNullOrWhiteSpace(Value(edits, "events")));

    /// <summary>A value that looks like a credential: a bearer/basic header, a JWT, a «password=…»/«secret=…»/«token=…» assignment, an Azure SAS or
    /// connection-string key, or a long random-looking string. Such a value is never stored in a test case or a result.</summary>
    public static bool LooksLikeSecret(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return SecretRe().IsMatch(value) || JwtRe().IsMatch(value) || value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(w => w.Length >= 40 && RandomRe().IsMatch(w));
    }

    public static bool LooksLikeSecretAny(IEnumerable<string?> values) => values.Any(LooksLikeSecret);

    [GeneratedRegex(@"(?i)\b(bearer|basic)\s+[a-z0-9._~+/=-]{12,}|\b(password|passord|passwd|pwd|secret|client_secret|api[_-]?key|token|accountkey|sharedaccesskey|sig)\s*[:=]\s*\S{6,}")]
    private static partial Regex SecretRe();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex JwtRe();

    [GeneratedRegex(@"^(?=.*[A-Z])(?=.*[a-z])(?=.*\d)[A-Za-z0-9+/_=-]{40,}$")]
    private static partial Regex RandomRe();
}
