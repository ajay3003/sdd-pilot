using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BirkNext.GatewayReview;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-14 (Gateway Review): the seeded smoke testplan of a project's gateway («Proxy røyktest» / «Gateway røyktest») and Gateway Review's
/// Testplans view and write-back. The plan is a seeded BirkNext testplan like every other (add-missing only, editable, archivable, «Hent på nytt»):
/// its definition is built from the import's gateway evidence and registered with the permanent-plan definitions, so the one seeding path
/// (<see cref="EnsurePermanentPlansAsync"/>, api/seeds) creates and restores it. Results come from a stored check run through the shared
/// write-back (<see cref="RecordReviewVerdictsAsync"/>).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>The definition key of the smoke plan of one application («gateway-smoke-m2lb»).</summary>
    public static string GatewaySmokeKey(string application) =>
        GatewayNames.SmokePlanSeedKey + "-" + new string([.. application.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')]).Trim('-');

    /// <summary>The smoke plan definition for <paramref name="gateway"/> of <paramref name="application"/>. Seeded, not protected; Teknisk; automated
    /// with Gateway Review (the robustness case stays manual: QA is never broken on purpose).</summary>
    public static PermanentTestPlanDefinition GatewaySmokeDefinition(GatewayDetection gateway, string application, string? applicationName = null)
    {
        var cases = GatewaySmokePlan.Cases(gateway.DisplayName).Select(c => new PermanentTestCase
        {
            Id = c.Id, Title = c.Title, Priority = c.Priority == "Kritisk" ? "P1" : "P2", EstimateMinutes = c.Execution == TestExecutionMethod.Manual ? 30 : 5,
            Purpose = $"Prioritet: {c.Priority} ({c.Area}). {c.Purpose}",
            Preconditions = ["Et testmiljø er valgt i Target Environments (aldri produksjon).", "Påloggingen for API-områdene er satt opp (Target Environments → Authentication)."],
            Steps = [new(c.Step, c.Expected)],
            TestData = "Ingen testdata: sjekkene sender bare trygge GET-kall og endrer ingenting.",
            Evidence = "Gateway Review → Checks: forespørsel og svar i Call inspector.",
            TestKind = ScenarioTestKind.Technical, ExecutionMethod = c.Execution,
            TestType = c.Checks is "anonymous" or "access-control" or "security-headers" ? TestCaseType.Security : c.Checks == "latency" ? null : TestCaseType.Integration,
            Technical = new() { ["tools"] = CaseTools.GatewayReview, [GatewayCaseChecks.Key] = c.Checks },
        }).ToList();
        return new PermanentTestPlanDefinition
        {
            Key = GatewaySmokeKey(application), ApplicationKey = application, ApplicationName = applicationName ?? application,
            PlanName = GatewayNames.SmokePlanName(gateway.Kind), DeliveryLabel = gateway.DisplayName,
            Description =
            [
                $"Røyktest av {gateway.DisplayName}: den eneste inngangen mellom frontend og tjenestene. Feiler den, kan hele frontenden være nede.",
                "Kjør den i QA etter hver endring i gatewayen eller en pakke den bruker — ikke stol bare på en grønn pipeline.",
                "Kritisk: autentisering, tilgangskontroll og ruting. Høy: ytelse, robusthet og logging/sporbarhet. Resultatene registreres fra Gateway Review → Checks.",
            ],
            Groups =
            [
                new("gateway-g1", "1. Kritisk", [.. cases.Where(c => c.Priority == "P1").Select(c => c.Id)]) { TestLevel = ScenarioTestLevel.Integration, ScenarioType = ScenarioRequirementType.NonFunctional },
                new("gateway-g2", "2. Høy", [.. cases.Where(c => c.Priority == "P2").Select(c => c.Id)]) { TestLevel = ScenarioTestLevel.Integration, ScenarioType = ScenarioRequirementType.NonFunctional },
            ],
            Cases = cases, Protected = false, Kind = ScenarioTestKind.Technical, Automated = true, Tools = [CaseTools.GatewayReview],
        };
    }

    /// <summary>Registers the smoke plan of every reviewed gateway in the project's current import (idempotent), so the shared seeding finds it.</summary>
    internal async Task RegisterGatewaySmokePlansAsync(string projectKey, CancellationToken ct)
    {
        try
        {
            var key = TestScenarioDiscoveryService.Key(projectKey);
            var facts = await ImportFactsAsync(key, ct);
            if (facts.Application is not { Length: > 0 } application) return;
            // The identity projection (ProjectImportSnapshotsAsync) leaves the gateway evidence out: read the current import's row itself.
            if (specificationCatalogs is null || await specificationCatalogs.CurrentAsync(key, ct) is not { SnapshotId: { } snapshotId }) return;
            var json = await db.IqrSourceSnapshots.AsNoTracking().Where(r => r.Id == snapshotId).Select(r => r.EvidenceJson).FirstOrDefaultAsync(ct);
            if (json is null) return;
            using var document = System.Text.Json.JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("gatewayEvidence", out var element) || element.ValueKind != System.Text.Json.JsonValueKind.Object) return;
            var evidence = element.Deserialize<GatewaySourceEvidence>(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            if (evidence?.Gateway is { Reviewed: true } gateway)
                PermanentTestPlans.Register(GatewaySmokeDefinition(gateway, application));
        }
        catch (Exception e) when (e is not OperationCanceledException) { /* never fails the reader */ }
    }

    /// <summary>2026-12-14 (Story closure check): every recorded result of the project's gateway smoke plan (seeded key, or the plan's name) —
    /// case, status, when and in which testmiljø.</summary>
    public async Task<List<BirkNext.Api.Services.StoryClosure.ClosureSmokeResult>> GatewaySmokeResultsAsync(string projectKey, string planName, CancellationToken ct)
    {
        var list = new List<BirkNext.Api.Services.StoryClosure.ClosureSmokeResult>();
        foreach (var (_, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: false, ct))
        {
            var seeded = plan.SeedKey is { } k && k.StartsWith(GatewayNames.SmokePlanSeedKey + "-", StringComparison.Ordinal);
            if (!seeded && !string.Equals(plan.PlanName, planName, StringComparison.OrdinalIgnoreCase)) continue;
            var titles = plan.Cases.ToDictionary(c => c.Source.ScenarioId, c => c.EffectiveTitle, StringComparer.Ordinal);
            foreach (var e in (await EventsAsync(plan.Id, ct)).Values.SelectMany(x => x))
                list.Add(new(e.CaseId is { } id && titles.TryGetValue(id, out var t) ? t : plan.PlanName, e.Status, e.At, e.EnvironmentName ?? e.Environment));
        }
        return list;
    }

    /// <summary>Gateway Review → Testplans: the project's plans with cases naming Gateway Review checks (archived flagged, deleted left out), each case
    /// with its latest result and what <paramref name="run"/> says for it.</summary>
    public async Task<List<GatewayCheckedPlanView>> GatewayCheckedPlansAsync(string? projectKey, GatewayCheckRun? run, CancellationToken ct)
    {
        var list = new List<GatewayCheckedPlanView>();
        if (string.IsNullOrWhiteSpace(projectKey)) return list;
        await EnsurePermanentPlansAsync(projectKey, ct);
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct))
        {
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && (GatewayCaseChecks.IsGatewayChecked(c.Edits) || ToolTestPlans.UsesTool(c, CaseTools.GatewayReview))).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var events = InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct)));
            var views = cases.Select(c =>
            {
                var caseId = c.Source.ScenarioId;
                var checks = GatewayCaseChecks.ChecksOf(c.Edits);
                var occurrence = occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
                var recorded = occurrence is null ? null : (events.GetValueOrDefault(occurrence.Key) ?? []).Where(e => e.CaseId == caseId).MaxBy(e => e.At);
                return new GatewayCheckedCaseView(caseId, c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey) ?? "", c.EffectiveTitle, c.Edits.Priority,
                    [.. checks.Select(k => k.Label)], c.EffectiveExecutionMethod)
                {
                    Recorded = recorded,
                    Now = run is null || checks.Count == 0 ? null : GatewayCaseChecks.Judge(checks, run),
                };
            }).ToList();
            list.Add(new(plan.Id, plan.PlanName, plan.SeedKey, row.Lifecycle == ArchivedState, plan.Kind?.ToString(), views));
        }
        return list;
    }

    /// <summary>«Record in testplans»: Bestått / Feilet by Gateway Review from one stored run, once per case and run, in the plan's current round.
    /// Partly checked and not checked are never written; archived and deleted plans never.</summary>
    public Task<List<ReviewCaseWrite>> RecordGatewayReviewAsync(string? projectKey, GatewayCheckRun run, CancellationToken ct) =>
        RecordReviewVerdictsAsync(projectKey, new ReviewWriteBack(GatewayCaseChecks.By, GatewayCaseChecks.RunMarker + run.RunId,
            $"/gateway-review?view=checks&run={Uri.EscapeDataString(run.RunId)}", run.EnvironmentName,
            c => GatewayCaseChecks.IsGatewayChecked(c.Edits), c => GatewayCaseChecks.Judge(GatewayCaseChecks.ChecksOf(c.Edits), run), _ => null), ct);
}
