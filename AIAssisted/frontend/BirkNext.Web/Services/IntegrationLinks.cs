using BirkNext.IntegrationTopology;

namespace BirkNext.Web.Services;

/// <summary>
/// Links and wording shared by the integration modules (Integration Journeys, Integration Test Suites, Test Coverage Review, Technical Testing).
/// 2026-12-06: Technical Testing → Integration Testing was retired; its handoffs open the owning module directly with that module's own identity
/// (declared journey id) — never a match by display name. Pure; no I/O.
/// </summary>
public static class IntegrationLinks
{
    public const string DeclareRoute = "integration-journeys/declare";

    /// <summary>Integration Test Suites with the declared journey selected (its <c>Id</c>, «project.{key}:{journeyId}»).</summary>
    public static string SuitesForJourneyHref(string journeyId) => $"integration-suites?journey={Uri.EscapeDataString(journeyId)}";

    public static string ComponentName(IntegrationTopologyView? topology, string id) => topology?.Components.FirstOrDefault(c => c.Id == id)?.Name ?? id;

    public static string RelationshipLabel(TopologyRelationshipState s) => s switch
    {
        TopologyRelationshipState.Observed => "Seen at runtime",
        TopologyRelationshipState.Resolved => "Confirmed by the sources",
        TopologyRelationshipState.StronglySupported => "Well supported by the sources",
        TopologyRelationshipState.Candidate => "Candidate – needs review",
        _ => "Expected, not confirmed",
    };

    /// <summary>The journey editor for an association target, only when it is a declared project journey ("project.{key}:{journeyId}");
    /// registered test-pack journeys have no editor here. Exact id only.</summary>
    public static string? DeclaredJourneyHref(string integrationJourneyId)
    {
        if (!integrationJourneyId.StartsWith("project.", StringComparison.Ordinal)) return null;
        var colon = integrationJourneyId.IndexOf(':');
        return colon > 0 && colon < integrationJourneyId.Length - 1 ? $"{DeclareRoute}?journey={Uri.EscapeDataString(integrationJourneyId[(colon + 1)..])}" : null;
    }
}
