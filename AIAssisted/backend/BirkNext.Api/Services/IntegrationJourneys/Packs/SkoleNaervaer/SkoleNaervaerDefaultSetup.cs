using System.Text.Json;
using BirkNext.Api.Services.Integrations;
using BirkNext.Integrations;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;

/// <summary>
/// 2026-12-06 (user: «a default setup for skolenærvær … based on All terraform file + m2lb files + tiltak 2 files»; «Anything needed for settings
/// should be auto-seeded»; «Make sure that we can change all seeded things»): the Skolenærvær default setup for one DEV/QA/Local Target
/// Environment, applied by the shared seed engine (2026-12-11: no longer on page open — the page is now Integration Quality Review → Skolenærvær).
/// Altinn values go to Target Environment → Connected Systems → Altinn and the webhook to the report-intake Integration Catalog record — each
/// value has one owner (2026-12-11). Values were taken once from the Meldingsutveksler Terraform variables (samhandling
/// dev and qa; nothing is parsed here): Altinn TT02, app buf/skolenaervaer, the app host under the central TT02 apps domain
/// (<see cref="BirkNext.Api.Services.AltinnTesting.AltinnEnvironmentEndpointOptions.Tt02AppsDomain"/>) and the Meldingsutveksler webhook of that environment; the
/// report-intake integration is created from the pack's own template (Origin = Seed).
/// Rules: never Production; EMPTY fields only (an existing value — the tester's — is kept); each item is applied once per environment, so a value
/// a tester clears or a record a tester deletes is not put back (Reset applies the defaults again explicitly); never trust, secrets, identities or
/// attestations — those stay the person's (TargetEnvironments:Trusted, the ID-porten secret, the test-reporter approval).
/// </summary>
public sealed class SkoleNaervaerDefaultSetup
{
    public const string AppHost = "https://buf." + BirkNext.Api.Services.AltinnTesting.AltinnEnvironmentEndpointOptions.Tt02AppsDomain;
    public const string AppRoute = SkoleNaervaerAltinnReference.AppScope;
    /// <summary>The Meldingsutveksler webhook per environment type (Terraform altinn_webhook_subscription_endpoint).</summary>
    public static readonly IReadOnlyDictionary<string, string> Webhook = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Development"] = "https://meldingsutvekslerdev.bufetat.no/api/altinn/webhook",
        ["QA"] = "https://meldingsutvekslerqa.bufetat.no/api/altinn/webhook",
        ["Test"] = "https://meldingsutvekslerqa.bufetat.no/api/altinn/webhook",
    };
    public const string IntegrationItem = "integration:skolenaervaer-report-intake";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly string _statePath;

    public SkoleNaervaerDefaultSetup(IHostEnvironment environment) : this(Path.Combine(AppDataLocation.Root(environment), "integration-journeys")) { }

    public SkoleNaervaerDefaultSetup(string directory)
    {
        Directory.CreateDirectory(directory);
        _statePath = Path.Combine(directory, "skolenaervaer-default-setup.json");
    }

    /// <summary>The Connected Systems → Altinn values for this environment type (keys of <see cref="SkoleNaervaerJourneyPack.ApplyConfigurationAsync"/>).
    /// 2026-12-11: the webhook is no longer one of them — it lives only on the report-intake Integration Catalog record (<see cref="Webhook"/>).</summary>
    public static IReadOnlyDictionary<string, string> Values(string? environmentType) => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["altinn-environment"] = nameof(ExternalTestEnvironment.Test),
        ["altinn-app-route"] = AppRoute,
        ["altinn-base-url"] = AppHost,
    };

    public async Task<SkoleNaervaerDefaultSetupResult> EnsureAsync(string environmentId, string? environmentType, IIntegrationJourneyPack pack,
        IIntegrationCatalogService catalog, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(environmentId)) return new(environmentId ?? "", [], [], "No Target Environment is selected.");
        if (IntegrationTemplates.IsProduction(environmentType))
            return new(environmentId, [], [], "Production never receives the Skolenærvær default setup; configure it deliberately.");
        await Gate.WaitAsync(ct);
        try
        {
            var state = Read();
            var done = state.TryGetValue(environmentId, out var list) ? list.ToHashSet(StringComparer.Ordinal) : [];
            var applied = new List<string>();

            var pending = Values(environmentType).Where(pair => !done.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
            var current = await catalog.GetAsync(environmentId, environmentType, null, ct);
            if (pending.Count > 0)
            {
                var stored = await pack.ApplyConfigurationAsync(new JourneyPackContext(environmentId, null, "", current, []), pending, ct);
                applied.AddRange(stored);
                // A key that was not stored had a value already (the tester's): it counts as handled, so it is never overwritten later.
                foreach (var key in pending.Keys) done.Add(key);
            }

            if (!done.Contains(IntegrationItem))
            {
                var template = pack.IntegrationTemplates.FirstOrDefault(t => t.Key == "skolenaervaer-report-intake");
                var requirement = pack.Journeys.SelectMany(j => j.Integrations).FirstOrDefault(i => i.Key == template?.RequirementKey);
                var exists = requirement is not null && current.Integrations.Any(integration => pack.Matches(requirement, integration));
                if (template is not null && !exists)
                {
                    var endpoint = environmentType is not null && Webhook.TryGetValue(environmentType.Trim(), out var webhook) ? webhook : template.EndpointOrTopic;
                    await catalog.CreateSeedAsync(environmentId, new IntegrationDefinition
                    {
                        EnvironmentId = environmentId, DisplayName = template.DisplayName, Kind = template.Kind, Enabled = true, SystemName = template.SystemName,
                        SourceSystem = template.SourceSystem, DestinationSystem = template.DestinationSystem, EndpointOrTopic = endpoint, Producer = template.Producer,
                        Consumer = new IntegrationConsumer { DisplayName = template.Consumer }, Origin = IntegrationRecordOrigin.Seed,
                    }, ct);
                    applied.Add(IntegrationItem);
                }
                done.Add(IntegrationItem);
            }

            state[environmentId] = [.. done.Order(StringComparer.Ordinal)];
            Write(state);
            return new(environmentId, applied, [.. done.Except(applied)], null);
        }
        finally { Gate.Release(); }
    }

    /// <summary>2026-12-09 (seed engine): whether the default setup was applied to this environment, and which of its items are done.</summary>
    public IReadOnlyList<string>? AppliedItems(string environmentId) => Read().TryGetValue(environmentId, out var list) ? list : null;

    /// <summary>2026-12-09 (seed engine «Reset to default»): the setup's values overwrite these fields again and the report-intake record gets its
    /// template values (a seeded record is replaced; a record a person made for the same channel is kept and nothing is added).</summary>
    public async Task<SkoleNaervaerDefaultSetupResult> ResetToDefaultAsync(string environmentId, string? environmentType, IIntegrationJourneyPack pack,
        IIntegrationCatalogService catalog, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(environmentId)) return new(environmentId ?? "", [], [], "No Target Environment is selected.");
        if (IntegrationTemplates.IsProduction(environmentType))
            return new(environmentId, [], [], "Production never receives the Skolenærvær default setup; configure it deliberately.");
        var applied = new List<string>();
        if (pack is SkoleNaervaerJourneyPack skole) applied.AddRange(await skole.ResetConfigurationAsync(environmentId, Values(environmentType), ct));
        var template = pack.IntegrationTemplates.FirstOrDefault(t => t.Key == "skolenaervaer-report-intake");
        var requirement = pack.Journeys.SelectMany(j => j.Integrations).FirstOrDefault(i => i.Key == template?.RequirementKey);
        var current = await catalog.GetAsync(environmentId, environmentType, null, ct);
        if (requirement is not null)
            foreach (var seeded in current.Integrations.Where(i => i.Origin == IntegrationRecordOrigin.Seed && pack.Matches(requirement, i)).ToList())
                await catalog.DeleteAsync(environmentId, seeded.Id, ct);
        Forget(environmentId);
        var ensured = await EnsureAsync(environmentId, environmentType, pack, catalog, ct);
        return ensured with { Applied = [.. applied.Union(ensured.Applied)] };
    }

    /// <summary>Applies the default setup again for this environment (explicit «Bruk standardoppsett på nytt»): empty fields and a missing record only.</summary>
    public void Forget(string environmentId)
    {
        var state = Read();
        if (state.Remove(environmentId)) Write(state);
    }

    /// <summary>2026-12-09 (one seeding rule: a reset is a fresh installation): a reset that removed the Target Environment settings forgets what
    /// was applied, so the seed engine applies the default setup again.</summary>
    public void ForgetAll()
    {
        try { if (File.Exists(_statePath)) File.Delete(_statePath); }
        catch (IOException) { }
    }

    private Dictionary<string, List<string>> Read()
    {
        try { return File.Exists(_statePath) ? JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(_statePath)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }

    private void Write(Dictionary<string, List<string>> state)
    {
        try { File.WriteAllText(_statePath, JsonSerializer.Serialize(state, Json)); }
        catch (IOException) { }
    }
}
