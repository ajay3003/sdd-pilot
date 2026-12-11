using System.Text.Json;
using BirkNext.Integrations;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;

/// <summary>
/// 2026-12-06 (user: «I need proof of skolenærvær … that it works with one click»; «run skolenærvær tests … multiple times. Make cleanup feature»):
/// «Kjør alle tester» on the Skolenærvær page. Every supported scenario of every runner journey is validated once through the journey service's own
/// ValidateAsync (the same gates a real start applies, and the payload generated from the pack's XSD/canonical fixtures) — nothing is sent, signed
/// in, created or recorded at Altinn/TT02. Unlike a plain validation, the batch is STORED, so the click leaves a result a tester can show
/// («Tørrkjøring – ingen innsending til TT02»). Each click is a new batch (repeatable); the newest 20 per environment are kept, and
/// <see cref="Forget"/> removes them («Rydd opp etter kjøring»).
/// </summary>
public sealed class SkoleNaervaerDryRunner(string directory)
{
    private const int Keep = 20;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private string HistoryPath => Path.Combine(directory, "skolenaervaer-dry-runs.json");

    public SkoleNaervaerDryRunner(IHostEnvironment environment) : this(Path.Combine(AppDataLocation.Root(environment), "integration-journeys")) { }

    public async Task<SkoleNaervaerDryRunResult> RunAsync(string environmentId, IIntegrationJourneyPack pack, IIntegrationJourneyService journeys, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(environmentId)) return new(null, "Velg et målmiljø før du kjører testene.");
        var scenarios = new List<SkoleNaervaerDryRunScenario>();
        foreach (var journey in pack.Journeys.Where(j => j.ExecutionMode == JourneyExecutionMode.JourneyRunner))
        foreach (var scenario in journey.Scenarios.Where(s => s.Support == JourneyScenarioSupport.Supported))
        {
            var inputs = (scenario.Inputs ?? []).Where(i => !string.IsNullOrWhiteSpace(i.Default)).ToDictionary(i => i.Key, i => i.Default!);
            try
            {
                var validation = await journeys.ValidateAsync(new IntegrationJourneyRunRequest
                {
                    EnvironmentId = environmentId, PackId = pack.PackId, JourneyId = journey.JourneyId, ScenarioId = scenario.ScenarioId, Inputs = inputs,
                }, ct);
                scenarios.Add(Scenario(journey, scenario, validation));
            }
            catch (IntegrationJourneyRequestException ex)
            {
                scenarios.Add(new(journey.JourneyId, journey.DisplayName, scenario.ScenarioId, scenario.DisplayName, false, false, [ex.Message]));
            }
        }
        var run = new StoredDryRun(Guid.NewGuid(), environmentId, DateTimeOffset.UtcNow, scenarios).ToContract();
        await RecordAsync(run, ct);
        return new(run, null);
    }

    /// <summary>The trust check (backend TargetEnvironments:Trusted) guards REAL sending only; a dry run sends nothing, so it never blocks one.</summary>
    public const string RealSendOnlyCheck = "trusted-environment";

    /// <summary>One scenario's outcome: ready when every blocking check passed — except the trust check, which applies to real sending only and is
    /// reported in <see cref="SkoleNaervaerDryRunScenario.RealSendNote"/>. Blockers are the failed blocking checks' own words.</summary>
    public static SkoleNaervaerDryRunScenario Scenario(IntegrationJourneyDefinition journey, JourneyScenarioDescriptor scenario, JourneyRunValidation validation)
    {
        var blockers = validation.Checks.Where(c => !c.Passed && c.Blocking && c.Key != RealSendOnlyCheck)
            .Select(c => string.IsNullOrWhiteSpace(c.Detail) ? c.Label : $"{c.Label}: {c.Detail}").ToList();
        var trust = validation.Checks.FirstOrDefault(c => c.Key == RealSendOnlyCheck && !c.Passed);
        return new(journey.JourneyId, journey.DisplayName, scenario.ScenarioId, scenario.DisplayName, blockers.Count == 0, validation.PayloadFlow is not null, blockers,
            trust is null ? null : "Ekte innsending til TT02 krever at målmiljøet er godkjent for aktiv kjøring i backend-konfigurasjonen. Tørrkjøringen påvirkes ikke.");
    }

    /// <summary>Every stored dry run, newest first (2026-12-11: Execution Results lists them).</summary>
    public IReadOnlyList<SkoleNaervaerDryRun> All() => [.. Read().OrderByDescending(r => r.At).Select(r => r.ToContract())];

    public IReadOnlyList<SkoleNaervaerDryRun> History(string environmentId) =>
        [.. Read().Where(r => r.EnvironmentId == environmentId).OrderByDescending(r => r.At).Select(r => r.ToContract())];

    public int Forget(string environmentId)
    {
        Gate.Wait();
        try
        {
            var all = Read();
            var removed = all.RemoveAll(r => r.EnvironmentId == environmentId);
            if (removed > 0) File.WriteAllText(HistoryPath, JsonSerializer.Serialize(all, Json));
            return removed;
        }
        catch (IOException) { return 0; }
        finally { Gate.Release(); }
    }

    private async Task RecordAsync(SkoleNaervaerDryRun run, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(directory);
            var all = Read();
            all.Add(StoredDryRun.From(run));
            var kept = all.GroupBy(r => r.EnvironmentId).SelectMany(g => g.OrderByDescending(r => r.At).Take(Keep)).ToList();
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(kept, Json));
        }
        catch (IOException) { }
        finally { Gate.Release(); }
    }

    private List<StoredDryRun> Read()
    {
        try { return File.Exists(HistoryPath) ? JsonSerializer.Deserialize<List<StoredDryRun>>(File.ReadAllText(HistoryPath), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }
}

/// <summary>Storage shape (the contract's computed counts are not stored).</summary>
internal sealed record StoredDryRun(Guid Id, string EnvironmentId, DateTimeOffset At, List<SkoleNaervaerDryRunScenario> Scenarios)
{
    public SkoleNaervaerDryRun ToContract() => new(Id, EnvironmentId, At, Scenarios);
    public static StoredDryRun From(SkoleNaervaerDryRun run) => new(run.Id, run.EnvironmentId, run.At, [.. run.Scenarios]);
}
