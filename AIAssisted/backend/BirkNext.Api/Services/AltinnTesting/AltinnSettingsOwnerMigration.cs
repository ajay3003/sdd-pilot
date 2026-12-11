using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Integrations;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.AltinnTesting;

/// <summary>
/// 2026-12-11 (user: one owner per value; Skolenærvær Testing merged into Integration Quality Review): Target Environment → Connected Systems →
/// Altinn is the ONLY place the Altinn environment, app and app base URL are stored. Earlier builds also wrote them into the message-flow test
/// configuration (Skolenærvær «Apply values», its default setup and the IQR provider form). This one-time, idempotent migration copies those
/// values into EMPTY Connected Systems fields only — a value already saved there is never overwritten, and an invalid old value is skipped (the
/// store validates every field). The message-flow copy is left as a read fallback (<see cref="AltinnTestingPolicy.Effective"/> lets the Connected
/// Systems value win) and is no longer written by BirkNext. Runs at startup; never fails startup.
/// </summary>
/// <remarks>2026-12-11 (follow-up): the report-intake webhook moves too — an old message-flow <c>EndpointReference</c> fills the EMPTY
/// <c>EndpointOrTopic</c> of the environment's Integration Catalog report-intake record (the one owner); never a Production environment or
/// address, never a credential-like value, never over a value already there. After this nothing reads the message-flow copy.</remarks>
public sealed class AltinnSettingsOwnerMigration(AppDbContext db, AltinnEnvironmentSettingsStore settings, ILogger<AltinnSettingsOwnerMigration>? logger = null,
    BirkNext.Api.Services.Integrations.IIntegrationCatalogService? catalog = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Copies message-flow Altinn values into empty Connected Systems fields. Returns the number of fields copied.</summary>
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var copied = 0;
        foreach (var row in await db.IntegrationMessageFlows.AsNoTracking().ToListAsync(ct))
        {
            AltinnTestConfiguration? config;
            try { config = JsonSerializer.Deserialize<IntegrationMessageFlowPackage>(row.DocumentJson, Json)?.AltinnConfiguration; }
            catch (JsonException) { continue; }
            if (config is null || !AltinnEnvironmentSettingsStore.ValidEnvironmentId(row.EnvironmentId)) continue;
            if (catalog is not null && await MoveWebhookAsync(row.EnvironmentId, config, ct)) copied++;
            var current = await settings.GetAsync(row.EnvironmentId, ct);
            foreach (var update in Updates(config, current))
            {
                // One field at a time: an old value the store refuses (e.g. not org/app) never blocks the others.
                var (saved, _) = await settings.UpdateAsync(row.EnvironmentId, update, ct);
                if (saved is not null) copied++;
            }
        }
        if (copied > 0) logger?.LogInformation("Moved {Count} Altinn value(s) from the message-flow test configuration to Connected Systems → Altinn.", copied);
        return copied;
    }

    /// <summary>Fills the empty endpoint of the report-intake catalog record from the message-flow webhook. Returns whether it wrote.</summary>
    private async Task<bool> MoveWebhookAsync(string environmentId, AltinnTestConfiguration config, CancellationToken ct)
    {
        try
        {
            var integrations = (await catalog!.GetAsync(environmentId, null, null, ct)).Integrations;
            if (WebhookTarget(environmentId, config, integrations) is not { } target) return false;
            return await catalog.UpdateAsync(environmentId, target.Id, target with { EndpointOrTopic = config.EndpointReference!.Trim() }, ct) is not null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The report-intake webhook of {Environment} was not moved to the Integration Catalog.", environmentId);
            return false;
        }
    }

    /// <summary>The report-intake record whose empty endpoint the old webhook fills, or null (nothing to move, Production, credential-like
    /// value, no such record, or the record already has an endpoint).</summary>
    public static IntegrationDefinition? WebhookTarget(string environmentId, AltinnTestConfiguration config, IReadOnlyList<IntegrationDefinition> integrations)
    {
        var webhook = config.EndpointReference?.Trim();
        if (string.IsNullOrEmpty(webhook) || config.Environment == ExternalTestEnvironment.Production) return null;
        if (BirkNext.Api.Services.ActiveEventTesting.ActiveEventPolicy.LooksLikeProduction(environmentId)
            || BirkNext.Api.Services.ActiveEventTesting.ActiveEventPolicy.LooksLikeProduction(webhook)) return null;
        if (BirkNext.Api.Services.Integrations.MessageFlowCredentialGuard.Reason(webhook) is not null) return null;
        var intake = integrations.Where(i => IntegrationIdentityResolver.Match(BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerJourneyPack.ReportIntakeIdentity, i).Found).ToList();
        return intake.Count == 1 && string.IsNullOrWhiteSpace(intake[0].EndpointOrTopic) ? intake[0] : null;
    }

    /// <summary>The single-field updates that fill an empty Connected Systems field from the message-flow copy (Production is never copied).</summary>
    public static IReadOnlyList<AltinnEnvironmentSettingsUpdate> Updates(AltinnTestConfiguration config, AltinnEnvironmentSettings current)
    {
        var updates = new List<AltinnEnvironmentSettingsUpdate>();
        if (current.Environment is null && config.Environment is not (ExternalTestEnvironment.Unknown or ExternalTestEnvironment.Production))
            updates.Add(new() { Environment = config.Environment.ToString() });
        if (string.IsNullOrWhiteSpace(current.AppIdentifier) && !string.IsNullOrWhiteSpace(config.AppIdentifier))
            updates.Add(new() { AppIdentifier = config.AppIdentifier.Trim() });
        if (string.IsNullOrWhiteSpace(current.AppBaseUrl) && !string.IsNullOrWhiteSpace(config.BaseUrlReference))
            updates.Add(new() { AppBaseUrl = config.BaseUrlReference.Trim() });
        return updates;
    }
}
