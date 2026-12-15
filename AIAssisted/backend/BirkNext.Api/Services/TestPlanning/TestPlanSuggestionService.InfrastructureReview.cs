using System.Collections.Concurrent;
using BirkNext.InfrastructureReview;
using BirkNext.SourceDomains;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-14: «Infrastruktur røyktest i QA» — the testplan Infrastructure Review seeds for every application whose current import holds
/// Terraform. One seeding rule (the shared engine): created once per application with the cases that are missing, then an ordinary plan the
/// testers may change, archive or delete. Every case is read-only (it opens addresses, it never changes anything) and run by a tester in QA:
/// BirkNext contacts no environment. What the developers' and the pipeline's infrastructure tests already prove is left to them (the plan says so).
/// </summary>
public static class InfrastructureTestPlans
{
    public const string KeyPrefix = InfrastructureReviewNames.SmokePlanKeyPrefix;

    public static string Key(string application) => KeyPrefix + application;

    public static bool IsKey(string? key) => key?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true && key.Length > KeyPrefix.Length;

    /// <summary>The definition behind a key (null when the key is not Infrastructure Review's).</summary>
    public static PermanentTestPlanDefinition? ByKey(string? key) => IsKey(key) ? Definition(key![KeyPrefix.Length..]) : null;

    private static Dictionary<string, string> Tool() => new() { [CaseTools.Key] = CaseTools.InfrastructureReview };

    private static readonly string[] Preconditions =
    [
        "Prosjektet er importert med Terraform, og Infrastructure Review viser QA under «Environments».",
        "Testmiljøet QA er satt opp i Target Environments (aldri produksjon).",
        "Sier Infrastructure Review «Closed to the internet» for en ressurs, er du koblet til kontornettet eller VPN.",
    ];

    private static readonly List<PermanentTestCase> Cases =
    [
        new()
        {
            Id = "INFRA-01", Title = "QA-adressene svarer", Priority = "P1", EstimateMinutes = 10,
            Purpose = "Vise at adressene Terraform deklarerer for QA, finnes og svarer — og at testene våre går mot de samme adressene.",
            Preconditions = [.. Preconditions],
            Steps = [new("Åpne Infrastructure Review → Environments → QA og noter adressene (fil og linje står ved hver).", "Minst én adresse er deklarert for QA."),
                     new("Åpne hver adresse i nettleseren.", "Siden eller API-et svarer (ikke DNS-feil, tidsavbrudd eller sertifikatfeil)."),
                     new("Åpne Checks → «Addresses vs Target Environments».", "Frontend URL og API base URL for QA er «Matches».")],
            TestData = "Ingen: bare lesing, ingenting endres.", Evidence = "Skjermbilde av svaret for hver adresse og av «Matches» i Infrastructure Review.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Integration,
            Technical = Tool(), Environment = "QA", ExpectedResult = "Alle QA-adressene svarer, og Target Environment peker på dem.",
        },
        new()
        {
            Id = "INFRA-02", Title = "Helseendepunktene svarer", Priority = "P1", EstimateMinutes = 10,
            Purpose = "Vise at helsesjekken Azure bruker for hver app i QA, svarer friskt — ellers tas appen ut av drift uten at noen merker det.",
            Preconditions = [.. Preconditions],
            Steps = [new("Åpne Infrastructure Review → Checks → «Health probes» og noter stien for hver app (for eksempel /health).", "Hver app har en deklarert sti, eller raden sier «Not stated in Terraform»."),
                     new("Åpne QA-adressen + stien i nettleseren for hver app.", "Svaret er 200 (for eksempel «Healthy»)."),
                     new("For en app uten deklarert sti: spør utviklerne om helseendepunktet og åpne det.", "Svaret er 200, eller det er notert at appen ikke har helsesjekk.")],
            TestData = "Ingen: bare lesing.", Evidence = "Svaret (statuskode og tekst) for hver app.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Integration,
            Technical = Tool(), Environment = "QA", ExpectedResult = "Hvert helseendepunkt i QA svarer 200.",
        },
        new()
        {
            Id = "INFRA-03", Title = "HTTPS er påkrevd", Priority = "P1", EstimateMinutes = 5,
            Purpose = "Vise at QA bare tar imot krypterte forbindelser, slik Terraform sier (https_only, minste TLS-versjon).",
            Preconditions = [.. Preconditions],
            Steps = [new("Åpne Infrastructure Review → Checks → «HTTPS, TLS and public access» for QA.", "Radene sier «HTTPS only» og «TLS 1.2+», eller «Not stated in Terraform»."),
                     new("Åpne hver QA-adresse med http:// i stedet for https://.", "Du sendes videre til https://, eller forbindelsen avvises. Siden vises aldri over http.")],
            TestData = "Ingen: bare lesing.", Evidence = "Adresselinjen etter omdirigeringen, eller feilmeldingen.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Security,
            Technical = Tool(), Environment = "QA", ExpectedResult = "Ingen QA-adresse svarer over ukryptert http.",
        },
        new()
        {
            Id = "INFRA-04", Title = "Appene når hemmelighetene sine", Priority = "P2", EstimateMinutes = 10,
            Purpose = "Vise at appene i QA får lest Key Vault med sin egen identitet — en feil her gir 500-feil først når en funksjon trenger hemmeligheten.",
            Preconditions = [.. Preconditions],
            Steps = [new("Åpne Infrastructure Review → Checks → «Identity and Key Vault access» for QA.", "Hver app har en managed identity, og hver Key Vault sier hvem som får lese den."),
                     new("Bruk en funksjon i QA som trenger en hemmelighet (for eksempel innlogging eller et kall til databasen).", "Funksjonen virker; ingen «access denied» eller 500-feil.")],
            TestData = "En vanlig testbruker i QA.", Evidence = "Skjermbilde av funksjonen som virker. Verdier av hemmeligheter vises aldri og skal aldri tas med.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Security,
            Technical = Tool(), Environment = "QA", ExpectedResult = "Appene når Key Vault i QA uten tilgangsfeil.",
        },
        new()
        {
            Id = "INFRA-05", Title = "QA og de andre testmiljøene er satt opp likt", Priority = "P2", EstimateMinutes = 5,
            Purpose = "Vite om QA og de andre testmiljøene koden deklarerer, er satt opp forskjellig før du sammenligner testresultater mellom dem.",
            Preconditions = [.. Preconditions],
            Steps = [new("Åpne Infrastructure Review og se funnene under «Drift».", "Ingen funn under «Drift», eller en liste over forskjeller. Med bare ett testmiljø er det ingenting å sammenligne."),
                     new("For hver forskjell: spør utviklerne om den er tilsiktet.", "Hver forskjell er forklart eller meldt som feil.")],
            TestData = "Ingen: bare lesing.", Evidence = "Listen over forskjeller med svaret for hver.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.Manual, TestType = TestCaseType.Integration,
            Technical = Tool(), Environment = "QA", ExpectedResult = "Ingen uforklarte forskjeller mellom QA og de andre testmiljøene.",
        },
    ];

    /// <summary>The seeded definition for one application (its own key, so every application gets its own plan).</summary>
    public static PermanentTestPlanDefinition Definition(string application)
    {
        var d = new PermanentTestPlanDefinition
        {
            Key = Key(application), ApplicationKey = application, ApplicationName = application, PlanName = InfrastructureReviewNames.SmokePlanName,
            DeliveryLabel = "Infrastruktur",
            Description =
            [
                "Røyktest av infrastrukturen i QA etter en endring i Terraform: adressene svarer, helsesjekkene svarer, bare HTTPS, appene når hemmelighetene sine, og QA og de andre testmiljøene er satt opp likt.",
                "Alle testtilfellene er bare lesing og kjøres av en tester i QA. BirkNext kontakter aldri et miljø, og produksjon testes aldri.",
                "Overlates til utviklerne og pipelinen (testes ikke her): terraform validate og plan, policy- og sikkerhetsskanning av Terraform (for eksempel tfsec eller Checkov), modultester og at deployen går gjennom. Denne planen sjekker bare det en tester ser i QA etterpå.",
            ],
            Groups =
            [
                new("infra-critical", "1. Kritisk", ["INFRA-01", "INFRA-02", "INFRA-03"]) { TestLevel = ScenarioTestLevel.Integration, ScenarioType = ScenarioRequirementType.NonFunctional },
                new("infra-high", "2. Høy", ["INFRA-04", "INFRA-05"]) { TestLevel = ScenarioTestLevel.Integration, ScenarioType = ScenarioRequirementType.NonFunctional },
            ],
            Cases = Cases, Protected = false, Kind = ScenarioTestKind.Technical, Automated = false, Tools = [CaseTools.InfrastructureReview],
        };
        PermanentTestPlans.Validate(d, d.Key);
        return d;
    }

    /// <summary>The seeding condition: the import's Infrastructure evidence declares at least one non-production resource.</summary>
    public static bool Applies(InfrastructureEvidence? evidence) =>
        evidence is not null && InfrastructureProduction.Hide(evidence).Resources.Any(r => r.Kind == "resource");
}

public sealed partial class TestPlanSuggestionService
{
    /// <summary>Snapshots are immutable: whether one seeds «Infrastruktur røyktest i QA» is decided once per snapshot.</summary>
    private static readonly ConcurrentDictionary<Guid, bool> InfrastructureSeedBySnapshot = new();

    /// <summary>Whether the snapshot holds Terraform (non-production) — what seeds the plan. False when it cannot be read.</summary>
    private async Task<bool> InfrastructureAppliesAsync(Guid snapshotId, CancellationToken ct)
    {
        if (sourceStore is null) return false;
        if (InfrastructureSeedBySnapshot.TryGetValue(snapshotId, out var known)) return known;
        try
        {
            var applies = InfrastructureTestPlans.Applies((await sourceStore.FindSourceAnalysisAsync(snapshotId, ct))?.EvidenceDomains?.Infrastructure);
            InfrastructureSeedBySnapshot[snapshotId] = applies;
            return applies;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return false; /* never fails the reader */ }
    }

    private static bool IsInfrastructurePlan(string? seedKey, string planName) =>
        InfrastructureTestPlans.IsKey(seedKey) || string.Equals(planName, InfrastructureReviewNames.SmokePlanName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 2026-12-15 (bug: «No infrastructure testplan yet» although Terraform for QA was imported). Cause: the seed condition read only the project's
    /// OWN import snapshot (<see cref="ToolSeededDefinitionsAsync"/> → the current specification catalog's snapshot, e.g. the app ZIP), while the
    /// Terraform is imported from a separate ZIP (Prosjektkilder › Infrastruktur) into a snapshot of its own — the one Infrastructure Review reads.
    /// So the app snapshot had no Terraform, the condition was false and nothing was seeded. Fix: the snapshot the page reviews seeds the project's
    /// plan by the same rule (non-production Terraform, the project's application, add-missing only, never a second plan). Never shown as present
    /// when it is not: nothing is created when that snapshot has no non-production Terraform or the project has no import.
    /// </summary>
    internal async Task EnsureInfrastructurePlanForAsync(string projectKey, Guid snapshotId, CancellationToken ct)
    {
        if (!await InfrastructureAppliesAsync(snapshotId, ct)) return;
        var key = TestScenarioDiscoveryService.Key(projectKey);
        (string? Application, IReadOnlyCollection<string> Paths) facts;
        try { facts = await ImportFactsAsync(key, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return; }
        if (facts.Application is not { Length: > 0 } application) return;
        var definition = InfrastructureTestPlans.Definition(application);
        await PermanentGate.WaitAsync(ct);
        try { await EnsurePermanentPlanAsync(definition, key, application, ct); }
        catch (Exception e) when (e is TestPlanException or DbUpdateException or InvalidOperationException) { PermanentPlanErrors[definition.Key] = e.Message; }
        finally { PermanentGate.Release(); }
    }

    /// <summary>Story closure check: every recorded result of the project's «Infrastruktur røyktest i QA» (seeded key, or a plan of that name) —
    /// case, status, when and in which testmiljø.</summary>
    public async Task<List<BirkNext.Api.Services.StoryClosure.ClosureSmokeResult>> InfrastructureSmokeResultsAsync(string projectKey, CancellationToken ct)
    {
        var list = new List<BirkNext.Api.Services.StoryClosure.ClosureSmokeResult>();
        foreach (var (_, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: false, ct))
        {
            if (!IsInfrastructurePlan(plan.SeedKey, plan.PlanName)) continue;
            var titles = plan.Cases.ToDictionary(c => c.Source.ScenarioId, c => c.EffectiveTitle, StringComparer.Ordinal);
            foreach (var e in (await EventsAsync(plan.Id, ct)).Values.SelectMany(x => x))
                list.Add(new(e.CaseId is { } id && titles.TryGetValue(id, out var t) ? t : plan.PlanName, e.Status, e.At, e.EnvironmentName ?? e.Environment));
        }
        return list;
    }

    /// <summary>Infrastructure Review → Testplan: the project's «Infrastruktur røyktest i QA» (seeded first, add-missing only) and any plan whose cases
    /// use Infrastructure Review (archived flagged, deleted left out), each case with the latest result in the plan's current round.</summary>
    /// <param name="reviewedSnapshotId">2026-12-15: the snapshot Infrastructure Review shows. Its Terraform seeds the plan too (see
    /// <see cref="EnsureInfrastructurePlanForAsync"/>).</param>
    public async Task<List<InfraPlanView>> InfrastructurePlansAsync(string? projectKey, CancellationToken ct, Guid? reviewedSnapshotId = null)
    {
        var list = new List<InfraPlanView>();
        if (string.IsNullOrWhiteSpace(projectKey)) return list;
        await EnsurePermanentPlansAsync(projectKey, ct);
        if (reviewedSnapshotId is { } reviewed) await EnsureInfrastructurePlanForAsync(projectKey, reviewed, ct);
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct))
        {
            var seeded = IsInfrastructurePlan(plan.SeedKey, plan.PlanName);
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && (seeded || ToolTestPlans.UsesTool(c, CaseTools.InfrastructureReview))).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var events = InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct)));
            var views = cases.Select(c =>
            {
                var caseId = c.Source.ScenarioId;
                var occurrence = occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
                var recorded = occurrence is null ? null : (events.GetValueOrDefault(occurrence.Key) ?? []).Where(e => e.CaseId == caseId).MaxBy(e => e.At);
                return new InfraPlanCaseView(caseId, c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) ?? "", c.EffectiveTitle, c.Edits.Priority) { Recorded = recorded };
            }).ToList();
            list.Add(new(plan.Id, plan.PlanName, plan.SeedKey, row.Lifecycle == ArchivedState, plan.Kind?.ToString(), views));
        }
        return [.. list.OrderByDescending(p => InfrastructureTestPlans.IsKey(p.SeedKey)).ThenBy(p => p.Archived)];
    }
}
