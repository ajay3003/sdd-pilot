using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>Where an integration's contract is owned when that is not the Integration Catalog (one owner per value, 2026-12-11).
/// Providers register here; generic UI (the catalog rows) only asks and links, and never names a provider or pack.</summary>
public static class IntegrationContractOwners
{
    /// <summary>A link to the contract's owner: link text, target and a one-line tooltip.</summary>
    public sealed record ContractOwner(string Text, string Href, string Tip);

    private sealed record Registration(Func<IntegrationDefinition, bool> Owns, Func<string, ContractOwner> Owner);

    private static readonly IReadOnlyList<Registration> Registrations =
    [
        // Altinn report intake (Skolenærvær): the report contract (XSD) is kept in Connected Systems → Altinn.
        new(definition => new[] { definition.SourceSystem, definition.SystemName, definition.Producer }.Any(v => v?.Contains("Altinn", StringComparison.OrdinalIgnoreCase) == true),
            environmentId => new("Report contract", AltinnEnvironmentPresentation.ContractHref(environmentId), "The report contract (XSD) is kept in Connected Systems → Altinn → Report contract")),
    ];

    /// <summary>The contract owner outside the catalog for this integration, or null when the catalog owns it.</summary>
    public static ContractOwner? For(IntegrationDefinition definition, string environmentId) =>
        Registrations.FirstOrDefault(r => r.Owns(definition))?.Owner(environmentId);
}
