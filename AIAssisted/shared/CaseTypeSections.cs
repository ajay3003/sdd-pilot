namespace BirkNext.TestPlanning;

/// <summary>
/// One test case form, in layers (2026-12-07, user: «Should we use some sort of template based on type of testplan or is there a better idea?» →
/// a section per CASE type, not per plan type; plans mix manual and technical cases). Every case has the core fields; how it is run (Testform,
/// Utførelse) adds Verktøy, Miljø and System; its single «Testtype» (<see cref="TestCaseType"/>) adds the type's own section. A plan only supplies
/// defaults. Storage is unchanged: a performance section is the case's <see cref="PerformanceCaseDetails"/>, every other section is stored in the
/// case's «tech.*» template values (<see cref="TechnicalCaseTemplates"/>) — no new storage and no migration.
/// </summary>
public static class CaseTypeSections
{
    /// <summary>
    /// The types a tester chooses from, in the order they are offered. 2026-12-10 (user: «why 2 fields with same combobox items»): Integrasjon and
    /// Ende-til-ende are a test LEVEL (Testnivå: how much of the system the test covers), not a type; they are chosen only there. The enum keeps
    /// both values for older cases, which <see cref="Normalize"/> moves to Testnivå.
    /// </summary>
    public static readonly IReadOnlyList<TestCaseType> Order =
        [TestCaseType.Functional, TestCaseType.ApiContract, TestCaseType.Performance, TestCaseType.Security, TestCaseType.Accessibility, TestCaseType.Privacy];

    /// <summary>Hover text of each classification field (Norwegian, Manual and Technical Testing): which question the field answers.</summary>
    public const string FormHelp = "Testform – hvordan testes det? Følger arbeidsområdet: Manuell testing er manuelt, Teknisk testing er teknisk. Flytt testtilfellet for å endre det.";
    public const string TypeHelp = "Testtype – hvilken egenskap testes? Funksjonell (gjør løsningen det den skal), API/kontrakt, Ytelse, Sikkerhet, Universell utforming eller Personvern. Typen velger detaljfeltene under. Ikke-funksjonelle typer gjør testtilfellet ikke-funksjonelt.";
    public const string LevelHelp = "Testnivå – hvor mye av systemet dekker testen? Komponent (én tjeneste eller side), Integrasjon (to eller flere systemer som snakker sammen) eller Ende til ende (en hel brukerflyt på tvers av systemene). Integrasjon og Ende til ende gir sine egne detaljfelt.";
    public const string ExecutionHelp = "Utførelse – hvem eller hva kjører testen? Manuell (en tester), Verktøystøttet (en tester med et verktøy, for eksempel API Quality Review) eller Automatisert (et verktøy kjører den selv).";
    public const string PriorityHelp = "Prioritet – hvor viktig er testen? P1 kjøres først og må bestå før leveransen; P3 kan vente. Tom = prioriteten til brukerhistorien.";

    /// <summary>An older case's Integrasjon / Ende-til-ende type moves to its Testnivå (kept when the case already has one) and the type becomes
    /// Funksjonell; every other pair is returned unchanged.</summary>
    public static (TestCaseType? Type, ScenarioTestLevel? Level) Normalize(TestCaseType? type, ScenarioTestLevel? level) => type switch
    {
        TestCaseType.Integration => (TestCaseType.Functional, level ?? ScenarioTestLevel.Integration),
        TestCaseType.EndToEnd => (TestCaseType.Functional, level ?? ScenarioTestLevel.EndToEnd),
        _ => (type, level),
    };

    /// <summary>The type a scenario gives, as offered in Testtype (an integration or end-to-end scenario is a functional test at that level).</summary>
    public static TestCaseType TypeOf(TestCaseType type) => type is TestCaseType.Integration or TestCaseType.EndToEnd ? TestCaseType.Functional : type;

    /// <summary>The detail section a case shows: its type's, and for a functional case its level's (Integrasjon / Ende til ende).</summary>
    public static TestCaseType SectionOf(TestCaseType type, ScenarioTestLevel? level) => type switch
    {
        TestCaseType.NotClassified or TestCaseType.Functional when level == ScenarioTestLevel.Integration => TestCaseType.Integration,
        TestCaseType.NotClassified or TestCaseType.Functional when level == ScenarioTestLevel.EndToEnd => TestCaseType.EndToEnd,
        _ => type,
    };

    /// <summary>Scenariotype follows Testtype (no own field since 2026-12-10): Funksjonell is functional, every other type non-functional; null when
    /// the case has no type.</summary>
    public static ScenarioRequirementType? RequirementTypeOf(TestCaseType type) => type switch
    {
        TestCaseType.NotClassified => null,
        TestCaseType.Functional or TestCaseType.Integration or TestCaseType.EndToEnd => ScenarioRequirementType.Functional,
        _ => ScenarioRequirementType.NonFunctional,
    };

    public static string Label(TestCaseType type) => type switch
    {
        TestCaseType.Functional => "Funksjonell",
        TestCaseType.EndToEnd => "Ende-til-ende",
        TestCaseType.Integration => "Integrasjon",
        TestCaseType.ApiContract => "API/kontrakt",
        TestCaseType.Performance => "Ytelse",
        TestCaseType.Security => "Sikkerhet",
        TestCaseType.Accessibility => "Universell utforming",
        TestCaseType.Privacy => "Personvern",
        _ => "Ikke valgt",
    };

    public static string MethodLabel(TestExecutionMethod method) => method switch
    {
        TestExecutionMethod.Manual => "Manuell",
        TestExecutionMethod.ToolAssisted => "Verktøystøttet",
        TestExecutionMethod.Automated => "Automatisert",
        _ => "Ikke bestemt",
    };

    private static TechnicalCaseTemplates.Field F(string key) => TechnicalCaseTemplates.Fields.First(f => f.Key == key);

    public static readonly IReadOnlyList<TechnicalCaseTemplates.Field> SecurityFields =
    [
        new("sec-target", "Hva som prøves", "Funksjonen, kallet eller dataene testen prøver å nå uten lov."),
        F("auth"),
        new("sec-refusal", "Forventet avvisning", "Hva som skal skje: for eksempel 401/403, ingen treff eller en feilmelding uten detaljer."),
        new("sec-leak", "Skal ikke lekke", "Data eller detaljer som aldri skal vises: personopplysninger, stakkspor, interne id-er."),
        F("environment"), F("tools"),
    ];

    public static readonly IReadOnlyList<TechnicalCaseTemplates.Field> AccessibilityFields =
    [
        new("uu-wcag", "WCAG-kriterium", "For eksempel «1.4.3 Kontrast (minimum)» eller «2.1.1 Tastatur»."),
        new("uu-check", "Kontroll", "Hvordan det kontrolleres: verktøy (axe, Lighthouse) eller manuelt (tastatur, zoom)."),
        new("uu-assistive", "Hjelpemiddel", "Skjermleser, forstørrelse eller annet hjelpemiddel testen bruker (valgfritt)."),
        F("environment"), F("tools"),
    ];

    public static readonly IReadOnlyList<TechnicalCaseTemplates.Field> PrivacyFields =
    [
        new("pv-data", "Personopplysninger", "Hvilke personopplysninger testen berører."),
        new("pv-basis", "Grunnlag eller tiltak", "Behandlingsgrunnlaget eller DPIA-tiltaket testen kontrollerer."),
        new("pv-handling", "Forventet håndtering", "Hva som skal skje med opplysningene: maskert, logget uten innhold, slettet etter …"),
        F("environment"), F("tools"),
    ];

    /// <summary>A performance case's own fields (stored in <see cref="PerformanceCaseDetails"/>), in plain language.</summary>
    public sealed record PerformanceField(string Key, string Label, string Help, Func<PerformanceCaseDetails, string?> Get, Func<PerformanceCaseDetails, string?, PerformanceCaseDetails> Set);

    public static readonly IReadOnlyList<PerformanceField> PerformanceFields =
    [
        new("operationUnderTest", "Hva som belastes", "Funksjonen eller tjenesten under last.", p => p.OperationUnderTest, (p, v) => p with { OperationUnderTest = v }),
        new("workload", "Arbeidsmengde", "For eksempel «10 000 rapporter for én periode».", p => p.Workload, (p, v) => p with { Workload = v }),
        new("arrivalRate", "Ankomstrate", "For eksempel «topp 2 000 per time».", p => p.ArrivalRate, (p, v) => p with { ArrivalRate = v }),
        new("concurrency", "Samtidige brukere", "Hvor mange som bruker tjenesten samtidig.", p => p.Concurrency, (p, v) => p with { Concurrency = v }),
        new("acceptanceCriteria", "Akseptansekriterier", "For eksempel «95 % besvart innen 5 sekunder; ingen tapt».", p => p.AcceptanceCriteria, (p, v) => p with { AcceptanceCriteria = v }),
        new("thresholdSource", "Kilde for kravet", "Hvor kravet står: krav-id, spesifikasjon eller avtale.", p => p.ThresholdSource, (p, v) => p with { ThresholdSource = v }),
        new("targetEnvironment", "Miljø for lasttesten", "Miljøet testen kjøres i, og om det er dimensjonert som produksjon.", p => p.TargetEnvironment, (p, v) => p with { TargetEnvironment = v }),
        new("dataVolume", "Datavolum", "Hvor mye testdata som trengs.", p => p.DataVolume, (p, v) => p with { DataVolume = v }),
        new("measurements", "Målinger", "For eksempel «p95 og p99 svartid, feilrate, gjennomstrømning».", p => p.Measurements, (p, v) => p with { Measurements = v }),
        new("monitoring", "Overvåking", "Hvor tjenesten og databasen følges under testen.", p => p.Monitoring, (p, v) => p with { Monitoring = v }),
        new("rampUp", "Opptrapping", "Hvordan lasten økes.", p => p.RampUp, (p, v) => p with { RampUp = v }),
        new("steadyStateDuration", "Varighet med full last", "Hvor lenge full last holdes.", p => p.SteadyStateDuration, (p, v) => p with { SteadyStateDuration = v }),
        new("rampDown", "Nedtrapping", "Hvordan lasten trappes ned.", p => p.RampDown, (p, v) => p with { RampDown = v }),
        new("responsibleRole", "Ansvarlig", "Rollen som kjører og vurderer testen.", p => p.ResponsibleRole, (p, v) => p with { ResponsibleRole = v }),
        new("cleanup", "Opprydding", "Hva som ryddes etter testen.", p => p.Cleanup, (p, v) => p with { Cleanup = v }),
    ];

    /// <summary>The fields a performance case shows first (the rest under «Flere felt»).</summary>
    public static readonly IReadOnlyList<string> PerformancePrimary = ["operationUnderTest", "workload", "arrivalRate", "acceptanceCriteria", "thresholdSource", "targetEnvironment", "measurements"];

    public static string SubtypeLabel(PerformanceTestSubtype subtype) => subtype switch
    {
        PerformanceTestSubtype.Load => "Lasttest",
        PerformanceTestSubtype.Stress => "Stresstest",
        PerformanceTestSubtype.Spike => "Toppbelastning",
        PerformanceTestSubtype.Soak => "Utholdenhet",
        PerformanceTestSubtype.Capacity => "Kapasitet",
        PerformanceTestSubtype.Baseline => "Referansemåling",
        _ => "Ikke valgt",
    };

    /// <summary>
    /// The type's section fields stored in «tech.*» (null for a performance case, whose section is <see cref="PerformanceFields"/>, and for a type
    /// without a section). A technical functional or end-to-end case uses the general technical template.
    /// </summary>
    public static IReadOnlyList<TechnicalCaseTemplates.Field>? Fields(TestCaseType type, bool technical) => type switch
    {
        TestCaseType.Security => SecurityFields,
        TestCaseType.Accessibility => AccessibilityFields,
        TestCaseType.Privacy => PrivacyFields,
        TestCaseType.ApiContract => TechnicalCaseTemplates.For(TestWorkCategory.TechnicalApi),
        TestCaseType.Integration => TechnicalCaseTemplates.For(TestWorkCategory.TechnicalIntegration),
        TestCaseType.EndToEnd when technical => TechnicalCaseTemplates.For(TestWorkCategory.TechnicalE2E),
        TestCaseType.Performance => null,
        _ when technical => TechnicalCaseTemplates.For(TestWorkCategory.TechnicalOther),
        _ => null,
    };

    /// <summary>The section's title («Ytelse – detaljer»).</summary>
    public static string Title(TestCaseType type, bool technical) =>
        type is TestCaseType.NotClassified or TestCaseType.Functional || (type == TestCaseType.EndToEnd && technical) ? "Tekniske detaljer" : $"{Label(type)} – detaljer";

    /// <summary>The type an earlier «tech.type» choice (the second «Testtype» list, 2026-11-28 .. 2026-12-07) stands for.</summary>
    public static TestCaseType? FromWorkCategory(TestWorkCategory? category) => category switch
    {
        TestWorkCategory.TechnicalApi or TestWorkCategory.TechnicalGraphQl => TestCaseType.ApiContract,
        TestWorkCategory.TechnicalIntegration => TestCaseType.Integration,
        TestWorkCategory.TechnicalE2E or TestWorkCategory.ManualE2E or TestWorkCategory.Hybrid => TestCaseType.EndToEnd,
        TestWorkCategory.ManualBusiness => TestCaseType.Functional,
        _ => null,
    };
}
