using System.Collections.Concurrent;
using BirkNext.MessagingReview;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-14: «Meldinger røyktest» — the automated testplan Messaging Review seeds for every application whose import uses a reviewed messaging
/// framework (Wolverine). One seeding rule (the same engine as the other seeded plans): created once per application with the cases that are
/// missing, then an ordinary plan the testers may change, archive or delete. The automated cases are proved by the stand-in checks; the QA cases
/// are MANUAL — BirkNext never sends a message to QA.
/// </summary>
public static class MessagingTestPlans
{
    public const string KeyPrefix = MessagingReviewCaseChecks.PlanKeyPrefix + ":";

    public static string Key(string application) => KeyPrefix + application;

    public static bool IsKey(string? key) => key?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true && key.Length > KeyPrefix.Length;

    /// <summary>The definition behind a key (null when the key is not Messaging Review's).</summary>
    public static PermanentTestPlanDefinition? ByKey(string? key) => IsKey(key) ? Definition(key![KeyPrefix.Length..]) : null;

    private static Dictionary<string, string> Checks(string checks) => new() { [CaseTools.Key] = CaseTools.MessagingReview, [MessagingReviewCaseChecks.Key] = checks };

    private static readonly List<PermanentTestCase> Cases =
    [
        new()
        {
            Id = "MSG-01", Title = "Meldingen kommer fram til håndtereren", Priority = "P1", EstimateMinutes = 2,
            Purpose = "Vise at en melding som sendes til en kø eller et emne, når fram til håndtereren som skal ta imot den.",
            Preconditions = ["Kilden er analysert i Source Analysis, og Messaging Review viser håndtererne.", "Kjøres på en stand-in i BirkNext — aldri mot QA."],
            Steps = [new("Åpne Messaging Review → Checks og kjør «Run stand-in checks».", "«Message arrives» er Bestått for hver håndterer."),
                     new("Åpne Testplans og velg «Record in testplans».", "Resultatet er ført på dette testtilfellet med kilde-arkivet som grunnlag.")],
            TestData = "Syntetiske meldinger i stand-in-en (ingen persondata).", Evidence = "Resultatet fra Messaging Review → Checks (policy-sjekk på en stand-in).",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Automated, TestType = TestCaseType.Integration,
            Technical = Checks(MessagingCheckIds.Delivery), ExpectedResult = "Hver melding når håndtereren sin én gang.",
        },
        new()
        {
            Id = "MSG-02", Title = "Ingen melding sendes når databaseendringen feiler (outbox)", Priority = "P1", EstimateMinutes = 2,
            Purpose = "Vise at en melding som sendes mens data endres, holdes tilbake til endringen er lagret — og forsvinner når endringen rulles tilbake. Uten outbox kan meldinger gå tapt eller sendes for endringer som aldri ble lagret.",
            Preconditions = ["Kilden er analysert i Source Analysis.", "Kjøres på en stand-in i BirkNext — aldri mot QA."],
            Steps = [new("Kjør «Run stand-in checks» i Messaging Review → Checks.", "«Nothing sent when the database change fails» er Bestått for hvert sted som både endrer data og sender."),
                     new("Les funnene «sent while changing the database without an outbox» under Handlers.", "Ingen slike funn, eller hvert funn er vurdert av utvikler.")],
            TestData = "Syntetiske meldinger og en simulert transaksjon som rulles tilbake.", Evidence = "Resultatet fra Messaging Review → Checks.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Automated, TestType = TestCaseType.Integration,
            Technical = Checks(MessagingCheckIds.Outbox), ExpectedResult = "Ingen melding forlater tjenesten når databaseendringen rulles tilbake.",
        },
        new()
        {
            Id = "MSG-03", Title = "Melding som feiler gjentatte ganger havner i feilkøen (dead-letter)", Priority = "P1", EstimateMinutes = 2,
            Purpose = "Vise at en melding som feiler etter siste forsøk havner i dead-letter-køen i stedet for å forsvinne eller prøves i det uendelige.",
            Preconditions = ["Kilden er analysert i Source Analysis.", "Kjøres på en stand-in i BirkNext — aldri mot QA."],
            Steps = [new("Kjør «Run stand-in checks» i Messaging Review → Checks.", "«Repeated failure goes to the dead-letter queue» er Bestått for hver håndterer med en feilpolicy."),
                     new("Se på håndterere uten feilpolicy under Handlers.", "De står som «default policy, not configured here» og er vurdert av utvikler.")],
            TestData = "En syntetisk håndterer som alltid feiler.", Evidence = "Resultatet fra Messaging Review → Checks (livsløp sendt → mottatt → prøvd på nytt → dead-letter).",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Automated, TestType = TestCaseType.Integration,
            Technical = Checks(MessagingCheckIds.DeadLetter), ExpectedResult = "Etter siste forsøk ligger meldingen i dead-letter-køen.",
        },
        new()
        {
            Id = "MSG-04", Title = "Feil prøves på nytt slik policyen sier", Priority = "P2", EstimateMinutes = 2,
            Purpose = "Vise at en håndterer som feiler, prøves så mange ganger og med de pausene feilpolicyen i koden sier.",
            Preconditions = ["Kilden er analysert i Source Analysis.", "Kjøres på en stand-in i BirkNext — aldri mot QA."],
            Steps = [new("Kjør «Run stand-in checks» i Messaging Review → Checks.", "«Failure is retried per policy» er Bestått; antall forsøk stemmer med policyen."),
                     new("Se etter funnet «retry without limit».", "Ingen policy prøver på nytt uten grense.")],
            TestData = "En syntetisk håndterer som alltid feiler.", Evidence = "Resultatet fra Messaging Review → Checks (antall forsøk per håndterer).",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Automated, TestType = TestCaseType.Integration,
            Technical = Checks(MessagingCheckIds.Retry), ExpectedResult = "Antall forsøk og pauser er som policyen sier, og ingen policy er uten grense.",
        },
        new()
        {
            Id = "MSG-05", Title = "Samme melding levert to ganger endrer data bare én gang", Priority = "P2", EstimateMinutes = 2,
            Purpose = "Vise at en melding som leveres to ganger (nytt forsøk etter tidsavbrudd, ny levering) ikke endrer data to ganger.",
            Preconditions = ["Kilden er analysert i Source Analysis.", "Kjøres på en stand-in i BirkNext — aldri mot QA."],
            Steps = [new("Kjør «Run stand-in checks» i Messaging Review → Checks.", "«Duplicate delivery is handled» er Bestått for hver håndterer som endrer data."),
                     new("Se på håndterere merket «Check whether it is safe to run twice».", "Utvikler har bekreftet at de tåler å kjøre to ganger, eller de er rettet.")],
            TestData = "Den samme syntetiske meldingen levert to ganger.", Evidence = "Resultatet fra Messaging Review → Checks.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Automated, TestType = TestCaseType.Integration,
            Technical = Checks(MessagingCheckIds.Duplicate), ExpectedResult = "Data endres én gang selv om meldingen leveres to ganger.",
        },
        new()
        {
            Id = "MSG-06", Title = "En melding kommer fram i QA etter endringen", Priority = "P1", EstimateMinutes = 10,
            Purpose = "Bekrefte i QA at en vanlig hendelse (for eksempel en registrering) gir meldingen som de andre tjenestene skal få. BirkNext sender aldri meldinger til QA; dette gjør testeren selv.",
            Preconditions = ["Endringen er rullet ut til QA.", "Testeren har tilgang til QA-løsningen og leserettigheter til Service Bus i Azure Portal."],
            Steps = [new("Gjør handlingen i QA som sender meldingen (se Messaging Review → Handlers for hvilken handling som sender hvilken melding).", "Handlingen lykkes."),
                     new("Åpne mottakertjenesten i QA og se at endringen er kommet fram.", "Mottakeren viser endringen innen rimelig tid.")],
            TestData = "En syntetisk testperson eller testenhet i QA (Test Data).", Evidence = "Skjermbilde av mottakerens tilstand og tidspunkt.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Integration,
            Environment = "QA", ExpectedResult = "Mottakeren har fått meldingen og endret sin tilstand.",
        },
        new()
        {
            Id = "MSG-07", Title = "Dead-letter-køen er tom i QA etter endringen", Priority = "P1", EstimateMinutes = 10,
            Purpose = "Bekrefte i QA at endringen ikke gir meldinger som feiler og havner i dead-letter-køen.",
            Preconditions = ["Endringen er rullet ut til QA og har kjørt en stund.", "Leserettigheter til Service Bus i Azure Portal eller Service Bus Explorer."],
            Steps = [new("Åpne Azure Portal / Service Bus Explorer for QA-navnerommet og se på dead-letter-køen for hver kø og hvert abonnement Messaging Review viser under Handlers.", "Dead-letter-køene er tomme, eller inneholder bare meldinger fra før endringen."),
                     new("Bruker tjenesten Wolverines meldingslager (durable inbox), se også i Wolverines dead-letter-tabell i databasen.", "Ingen nye rader etter endringen.")],
            TestData = "Ingen egne testdata; meldingene endringen sender i QA.", Evidence = "Skjermbilde av dead-letter-tellingen per kø med tidspunkt.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Integration,
            Environment = "QA", ExpectedResult = "Ingen nye meldinger i dead-letter-køene etter endringen.",
        },
        new()
        {
            Id = "MSG-08", Title = "Dead-letter-køene overvåkes", Priority = "P2", EstimateMinutes = 10,
            Purpose = "Bekrefte at noen får beskjed når meldinger havner i dead-letter-køen, slik at feil ikke blir stille.",
            Preconditions = ["Tilgang til overvåkingen (Azure Monitor-varsler, dashbord eller tilsvarende) for QA."],
            Steps = [new("Finn varselet eller dashbordet som viser dead-letter-antall for køene i Messaging Review → Handlers.", "Det finnes et varsel eller dashbord for hver kø og hvert abonnement."),
                     new("Sjekk hvem som får varselet.", "Et team er mottaker og vet hva de skal gjøre.")],
            TestData = "Ingen.", Evidence = "Skjermbilde av varselregelen eller dashbordet.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Integration,
            Environment = "QA", ExpectedResult = "Dead-letter-køene overvåkes, og et team får varsel.",
        },
    ];

    /// <summary>The seeded definition for one application (its own key, so every application gets its own plan).</summary>
    public static PermanentTestPlanDefinition Definition(string application)
    {
        var d = new PermanentTestPlanDefinition
        {
            Key = Key(application), ApplicationKey = application, ApplicationName = application, PlanName = MessagingReviewCaseChecks.PlanName,
            DeliveryLabel = "Meldinger",
            Description =
            [
                "Røyktest av meldingshåndteringen (asynkrone meldinger) etter en endring i en håndterer, meldingskonfigurasjonen, WolverineFx eller meldingsbiblioteket tjenestene registrerer seg gjennom.",
                "De automatiske testtilfellene bevises av Messaging Review sine stand-in-sjekker: en policy-sjekk på en stand-in i BirkNext, ikke en kjøring mot QA.",
                "QA-tilfellene er manuelle: BirkNext sender aldri meldinger til QA, fordi en melding i QA endrer data.",
            ],
            Groups =
            [
                new("msg-standin", "Stand-in i BirkNext (automatisk)", ["MSG-01", "MSG-02", "MSG-03", "MSG-04", "MSG-05"]) { TestLevel = ScenarioTestLevel.Integration },
                new("msg-qa", "QA (manuelt)", ["MSG-06", "MSG-07", "MSG-08"]) { TestLevel = ScenarioTestLevel.Integration },
            ],
            Cases = Cases, Protected = false, Kind = ScenarioTestKind.Technical, Automated = true, Tools = [CaseTools.MessagingReview],
        };
        PermanentTestPlans.Validate(d, d.Key);
        return d;
    }

    /// <summary>Whether an import's messaging evidence uses a framework Messaging Review reviews (the seeding condition).</summary>
    public static bool Applies(MessagingSourceEvidence? evidence) =>
        evidence?.Frameworks.Any(f => f.Support == MessagingFrameworkSupport.Reviewed) == true && evidence.Services.Any(s => s.Handlers.Count > 0 || s.Endpoints.Count > 0);
}

public sealed partial class TestPlanSuggestionService
{
    /// <summary>Snapshots are immutable: whether one seeds «Meldinger røyktest» is decided once per snapshot.</summary>
    private static readonly ConcurrentDictionary<Guid, bool> MessagingSeedBySnapshot = new();

    /// <summary>The tool-seeded definitions the project's import applies to, besides the embedded ones (2026-12-14): Gateway Review's smoke plan
    /// («Proxy røyktest» / «Gateway røyktest») when the import has a reviewed gateway, and «Meldinger røyktest» when it uses reviewed messaging.
    /// Built from the current import's evidence on every read; never registered anywhere.</summary>
    internal async Task<IReadOnlyList<PermanentTestPlanDefinition>> ToolSeededDefinitionsAsync(string projectKey, string? application, CancellationToken ct)
    {
        if (specificationCatalogs is null || string.IsNullOrWhiteSpace(application)) return [];
        if (await specificationCatalogs.CurrentAsync(projectKey, ct) is not { SnapshotId: { } snapshotId }) return [];
        var list = new List<PermanentTestPlanDefinition>();
        if (await ReviewedGatewayAsync(snapshotId, ct) is { } gateway) list.Add(GatewaySmokeDefinition(gateway, application));
        if (sourceStore is not null)
        {
            if (!MessagingSeedBySnapshot.TryGetValue(snapshotId, out var applies))
            {
                applies = MessagingTestPlans.Applies((await sourceStore.FindSourceAnalysisAsync(snapshotId, ct))?.MessagingEvidence);
                MessagingSeedBySnapshot[snapshotId] = applies;
            }
            if (applies) list.Add(MessagingTestPlans.Definition(application));
        }
        // 2026-12-14: Infrastructure Review's «Infrastruktur røyktest i QA» when the import holds Terraform.
        if (await InfrastructureAppliesAsync(snapshotId, ct)) list.Add(InfrastructureTestPlans.Definition(application));
        return list;
    }

    /// <summary>A definition by key: an embedded one, or a tool-seeded one whose key alone names it (null = unknown).</summary>
    internal static PermanentTestPlanDefinition? DefinitionByKey(string? key) =>
        PermanentTestPlans.All.FirstOrDefault(d => d.Key == key) ?? MessagingTestPlans.ByKey(key) ?? InfrastructureTestPlans.ByKey(key);

    /// <summary>A definition by key, including the tool-seeded ones built from <paramref name="projectKey"/>'s current import (Gateway Review's
    /// smoke plan needs the import's gateway). Null = unknown.</summary>
    internal async Task<PermanentTestPlanDefinition?> DefinitionByKeyAsync(string? projectKey, string? key, CancellationToken ct)
    {
        if (DefinitionByKey(key) is { } known) return known;
        if (key is null || string.IsNullOrWhiteSpace(projectKey)) return null;
        var facts = await ImportFactsForAsync(projectKey, ct);
        if (facts.Application is null) return null;
        return (await ToolSeededDefinitionsAsync(TestScenarioDiscoveryService.Key(projectKey), facts.Application, ct)).FirstOrDefault(d => d.Key == key);
    }

    /// <summary>Messaging Review → «Record in testplans»: the stand-in run of one snapshot onto the cases that name its checks. Once per case,
    /// snapshot and harness version. The basis is the source archive on a stand-in — never a testmiljø.</summary>
    public Task<List<ReviewCaseWrite>> RecordMessagingReviewAsync(string? projectKey, MessagingCheckRun run, CancellationToken ct) =>
        RecordReviewVerdictsAsync(projectKey, new ReviewWriteBack(MessagingReviewCaseChecks.By,
            $"{MessagingReviewCaseChecks.SnapshotMarker}{run.SourceSnapshotId}:h{run.HarnessVersion}", $"/messaging-review?snapshot={run.SourceSnapshotId}&view=checks",
            null, c => MessagingReviewCaseChecks.IsReviewChecked(c.Edits),
            c => MessagingReviewCaseChecks.Judge([.. MessagingReviewCaseChecks.ChecksOf(c.Edits).Select(k => k.Id)], run),
            c => c.EffectiveStepExpected.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
            Basis: $"{run.ArchiveName} ({MessagingReviewText.StandInBasis.ToLowerInvariant()}, ikke et testmiljø)"), ct);

    /// <summary>Messaging Review → Testplans: the project's plans with cases naming Messaging Review's checks or using the tool (archived flagged,
    /// deleted left out); each case with its latest result and what <paramref name="run"/> says now.</summary>
    public async Task<List<MessagingCheckedPlanView>> MessagingCheckedPlansAsync(string? projectKey, MessagingCheckRun? run, CancellationToken ct)
    {
        var list = new List<MessagingCheckedPlanView>();
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct))
        {
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && (MessagingReviewCaseChecks.IsReviewChecked(c.Edits) || ToolTestPlans.UsesTool(c, CaseTools.MessagingReview))).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var events = InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct)));
            var views = cases.Select(c =>
            {
                var caseId = c.Source.ScenarioId;
                var (checks, unknown) = MessagingReviewCaseChecks.Parse(TechnicalCaseTemplates.Value(c.Edits, MessagingReviewCaseChecks.Key));
                var occurrence = occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
                var recorded = occurrence is null ? null : (events.GetValueOrDefault(occurrence.Key) ?? []).Where(e => e.CaseId == caseId).MaxBy(e => e.At);
                return new MessagingCheckedCaseView(caseId, c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) ?? "", c.EffectiveTitle, [.. checks.Select(k => k.Label)], unknown)
                {
                    Recorded = recorded,
                    Now = run is null || checks.Count == 0 ? null : MessagingReviewCaseChecks.Judge([.. checks.Select(k => k.Id)], run),
                };
            }).ToList();
            list.Add(new(plan.Id, plan.PlanName, plan.SeedKey, row.Lifecycle == ArchivedState, plan.Kind?.ToString(), views));
        }
        return list;
    }

    /// <summary>Story closure check (2026-12-14): every recorded result (all rounds) of the project's «Meldinger røyktest» plans — the seeded
    /// plan by its key, or a plan with that name — with the case and the testmiljø it was recorded for. Read-only.</summary>
    public async Task<List<BirkNext.Api.Services.StoryClosure.ClosureSmokeResult>> MessagingSmokeResultsAsync(string projectKey, CancellationToken ct)
    {
        var list = new List<BirkNext.Api.Services.StoryClosure.ClosureSmokeResult>();
        foreach (var (_, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: false, ct))
        {
            if (!MessagingTestPlans.IsKey(plan.SeedKey) && !string.Equals(plan.PlanName, MessagingReviewCaseChecks.PlanName, StringComparison.OrdinalIgnoreCase)) continue;
            var titles = plan.Cases.ToDictionary(c => c.Source.ScenarioId, c => c.EffectiveTitle, StringComparer.Ordinal);
            foreach (var e in (await EventsAsync(plan.Id, ct)).Values.SelectMany(x => x))
                list.Add(new(e.CaseId is { } id && titles.TryGetValue(id, out var t) ? t : plan.PlanName, e.Status, e.At, e.EnvironmentName ?? e.Environment));
        }
        return list;
    }

    /// <summary>Seeds «Meldinger røyktest» for the project when its import uses reviewed messaging (the same seeding as on every plan read).</summary>
    public async Task<(bool Applies, string Note)> EnsureMessagingPlanAsync(string? projectKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectKey)) return (false, "Choose a project to see its testplans.");
        await EnsurePermanentPlansAsync(projectKey, ct);
        var key = TestScenarioDiscoveryService.Key(projectKey);
        (string? Application, IReadOnlyCollection<string> Paths) facts;
        try { facts = await ImportFactsAsync(key, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return (false, "The project's import could not be read."); }
        var defs = await ToolSeededDefinitionsAsync(key, facts.Application, ct);
        return defs.Count > 0
            ? (true, $"«{MessagingReviewCaseChecks.PlanName}» is seeded for {facts.Application}: added once, then yours to change.")
            : (false, $"«{MessagingReviewCaseChecks.PlanName}» is seeded when the project's import uses Wolverine messaging.");
    }
}
