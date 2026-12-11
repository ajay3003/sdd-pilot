using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11 (one owner per value): the Service Bus / Event Hub values a connected system shares with the Integration Catalog's platforms —
/// namespace, hub or queue/topic, consumer group — are owned by the catalog. Connected Systems shows them read-only (the catalog's value, else
/// what the system had saved) with «Edit in Integration Catalog»; the other fields (entity type, resource and checkpoint references,
/// authentication, the session secret) stay editable there.
/// </summary>
public static class ConnectedSystemsPlatformOwnership
{
    /// <summary>The catalog-owned keys and their catalog values for a provider, or null when the provider shares nothing with the catalog.</summary>
    public sealed record Owned(IReadOnlySet<string> Keys, IReadOnlyDictionary<string, string?> Values);

    public static Owned? For(ExternalProviderType provider, IntegrationCatalog? catalog)
    {
        var kind = provider switch { ExternalProviderType.AzureEventHub => IntegrationKind.EventHub, ExternalProviderType.AzureServiceBus => IntegrationKind.ServiceBus, _ => (IntegrationKind?)null };
        if (kind is not { } k) return null;
        var platform = catalog?.Platforms.FirstOrDefault(p => p.Kind == k && p.Enabled);
        var names = Join(catalog?.Integrations.Where(i => i.Kind == k && i.Enabled && (platform is null || i.PlatformId is null || i.PlatformId == platform.Id)).Select(i => i.EndpointOrTopic));
        var ns = platform?.NamespaceFqdn ?? platform?.Namespace;
        return k == IntegrationKind.EventHub
            ? new(new HashSet<string>(["namespace", "hub", "consumerGroup"], StringComparer.Ordinal),
                new Dictionary<string, string?> { ["namespace"] = ns, ["hub"] = names, ["consumerGroup"] = platform?.RuntimeEvidence?.ExpectedConsumerGroup })
            : new(new HashSet<string>(["namespace", "entity"], StringComparer.Ordinal),
                new Dictionary<string, string?> { ["namespace"] = ns, ["entity"] = names });
    }

    private static string? Join(IEnumerable<string?>? values)
    {
        var list = (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return list.Count == 0 ? null : string.Join(", ", list);
    }
}
