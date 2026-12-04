using BirkNext.IntegrationSuites;
using BirkNext.Integrations;
using BirkNext.IntegrationTopology;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// Technical Testing → Integration Testing: one guided entry over the existing integration modules, in the order a technical tester works —
/// Discover &amp; understand (Integration Topology, Integrations catalog), Define &amp; assess (declared Integration Journeys), Prepare test suite
/// (Integration Test Suites), Verify &amp; investigate (Integration Quality Review). Every fact comes from the module that owns it and every
/// handoff passes that module's own identity (catalog integration id, declared journey id, suite id) — never a match by display name. Each count
/// names the entity it counts. Pure; no I/O.
/// </summary>
public static class IntegrationTestingPresentation
{
    public const string HomeRoute = "technical-testing/integrations";
    public const string DeclareRoute = "integration-journeys/declare";

    public static string StageRoute(string stage, string? journeyId = null) =>
        $"{HomeRoute}?stage={stage}{(journeyId is { Length: > 0 } j ? $"&journey={Uri.EscapeDataString(j)}" : "")}";

    public static readonly IReadOnlyList<WorkspaceStage> Stages =
    [
        new("discover", "Finn og forstå", "Hvilke integrasjoner finnes, og hvordan henger de sammen?", StageRoute("discover")),
        new("define", "Beskriv og vurder", "Hvilken integrasjonsreise er viktig, og hva støtter den?", StageRoute("define")),
        new("prepare", "Forbered testsett", "Hvordan skal reisen testes?", StageRoute("prepare")),
        new("verify", "Verifiser og undersøk", "Hva ble faktisk verifisert?", StageRoute("verify")),
    ];

    public static WorkspaceStage? Stage(string? id) => Stages.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <param name="Topology">The active Target Environment's Integration Topology (components and connections); null = not read.</param>
    /// <param name="Integrations">Configured integrations of the Integrations catalog (the identity Integration Quality Review uses).</param>
    /// <param name="Journeys">The project's declared Integration Journeys (current revisions).</param>
    /// <param name="Suites">Integration Test Suites generated from this project's own source snapshot.</param>
    /// <param name="OtherSuites">Suites of other source snapshots (not shown: they belong to other sources).</param>
    /// <param name="Reviews">Integration Quality Review runs of the active Target Environment.</param>
    public sealed record Facts(string? ProjectKey, string? ProjectName, string? EnvironmentId, string? TargetName, IntegrationTopologyView? Topology,
        IReadOnlyList<IntegrationDefinition> Integrations, IReadOnlyList<DeclaredIntegrationJourney> Journeys, IReadOnlyList<IntegrationSuiteSummary> Suites, int OtherSuites,
        IReadOnlyList<IntegrationReviewRunSummary> Reviews, IReadOnlyList<string> Errors, string? ScopeNotice = null)
    {
        public static Facts Empty => new(null, null, null, null, null, [], [], [], 0, [], []);
        public DeclaredIntegrationJourney? Journey(string? id) => id is null ? null : Journeys.FirstOrDefault(j => string.Equals(j.Id, id, StringComparison.Ordinal));
    }

    // ---- counts (each names its entity) ---------------------------------------------------------------------------------------------

    public sealed record Count(string Entity, int Value, string Detail, string? Href);

    public static IReadOnlyList<Count> Counts(Facts f)
    {
        var connections = f.Topology?.Connections ?? [];
        var review = connections.Count(c => c.Relationship is TopologyRelationshipState.Candidate or TopologyRelationshipState.ExpectedUnresolved);
        return
        [
            new("Systemer og komponenter", f.Topology?.Components.Count ?? 0, f.Topology is null ? "Integration Topology er ikke lest" : "i testmiljøets topologi", "integration-topology"),
            new("Forbindelser", connections.Count, review == 0 ? "mellom komponentene" : $"{review} må vurderes (kandidat eller forventet, ikke bekreftet)", "integration-topology?tab=map"),
            new("Konfigurerte integrasjoner", f.Integrations.Count, "i integrasjonskatalogen (det Integration Quality Review kontrollerer)", "integration-quality-review?view=setup-evidence"),
            new("Integrasjonsreiser", f.Journeys.Count, "beskrevet for prosjektet", "integration-journeys"),
            new("Testsett", f.Suites.Count, f.OtherSuites > 0 ? $"fra prosjektets kilde ({f.OtherSuites} fra andre kilder vises ikke)" : "fra prosjektets kilde", "integration-suites"),
            new("Kvalitetsgjennomganger", f.Reviews.Count, "kjøringer av Integration Quality Review i dette miljøet", "integration-quality-review?view=review"),
        ];
    }

    // ---- evidence wording (static, human, runtime kept apart) ---------------------------------------------------------------------

    public static string RelationshipLabel(TopologyRelationshipState s) => s switch
    {
        TopologyRelationshipState.Observed => "Sett under kjøring",
        TopologyRelationshipState.Resolved => "Bekreftet av kildene",
        TopologyRelationshipState.StronglySupported => "Godt støttet av kildene",
        TopologyRelationshipState.Candidate => "Kandidat – må vurderes",
        _ => "Forventet, ikke bekreftet",
    };

    /// <summary>2026-12-04: the connection's interface type in words (the page printed the enum name, e.g. «GraphQl», «ExternalApplication»).</summary>
    public static string InterfaceLabel(TopologyInterfaceType t) => t switch
    {
        TopologyInterfaceType.Rest => "REST-API",
        TopologyInterfaceType.GraphQl => "GraphQL-API",
        TopologyInterfaceType.Messaging => "Meldinger",
        TopologyInterfaceType.File => "Fil",
        TopologyInterfaceType.Storage => "Lagring",
        TopologyInterfaceType.ExternalApplication => "Ekstern applikasjon",
        TopologyInterfaceType.Database => "Database",
        _ => "Annet",
    };

    /// <summary>2026-12-04: the integration's kind in words (the page printed the enum name, e.g. «EventHub», «IdentityProvisioning»).</summary>
    public static string KindLabel(IntegrationKind k) => k switch
    {
        IntegrationKind.EventHub => "Event Hub",
        IntegrationKind.ServiceBus => "Service Bus",
        IntegrationKind.HttpApi => "HTTP-API",
        IntegrationKind.Database => "Database",
        IntegrationKind.File => "Fil",
        IntegrationKind.IdentityProvisioning => "Brukerprovisjonering",
        _ => "Annet",
    };

    public static string RelationshipTone(TopologyRelationshipState s) => s switch
    {
        TopologyRelationshipState.Observed or TopologyRelationshipState.Resolved => "ok",
        TopologyRelationshipState.StronglySupported => "info",
        _ => "warn",
    };

    public static string SuiteLabel(SuiteStatus s) => s switch
    {
        SuiteStatus.ReadyToExecute => "Klar til kjøring",
        SuiteStatus.PartiallyExecutable => "Delvis kjørbart",
        SuiteStatus.NeedsReview => "Må vurderes",
        SuiteStatus.Blocked => "Blokkert",
        _ => "Utkast",
    };

    public static string ReviewLabel(IntegrationReviewOutcome o, int findings) => o switch
    {
        IntegrationReviewOutcome.Completed => findings == 0 ? "Fullført uten funn" : $"{findings} funn",
        IntegrationReviewOutcome.CompletedWithLimitations => "Fullført med begrensninger",
        IntegrationReviewOutcome.ManualReviewRequired => "Må vurderes manuelt",
        _ => "Ingenting vurdert",
    };

    /// <summary>The connection's catalog integration (an Integrations-catalog provenance names the integration id), so IQR opens on exactly it.</summary>
    public static string? CatalogIntegrationId(TopologyConnection c, IReadOnlyList<IntegrationDefinition> integrations) =>
        c.Provenance.Where(p => p.Source == TopologySource.IntegrationCatalog).Select(p => p.Reference)
            .FirstOrDefault(r => integrations.Any(i => string.Equals(i.Id, r, StringComparison.Ordinal)));

    public static string ComponentName(IntegrationTopologyView? topology, string id) => topology?.Components.FirstOrDefault(c => c.Id == id)?.Name ?? id;

    // ---- links (exact identities) ------------------------------------------------------------------------------------------------

    public static string IqrHref(string integrationId, string view = "review") => $"integration-quality-review?view={view}&integration={Uri.EscapeDataString(integrationId)}";
    public static string ReviewJourneyHref(DeclaredIntegrationJourney j) => $"{DeclareRoute}?journey={Uri.EscapeDataString(j.JourneyId)}";
    public static string SuitesForJourneyHref(DeclaredIntegrationJourney j) => $"integration-suites?journey={Uri.EscapeDataString(j.Id)}";
    public static string SuiteHref(IntegrationSuiteSummary s, string area = "generate") => $"integration-suites?suite={s.Id}&area={area}";

    /// <summary>The journey editor for an association target, only when it is a declared project journey ("project.{key}:{journeyId}");
    /// registered test-pack journeys have no editor here. Exact id only.</summary>
    public static string? DeclaredJourneyHref(string integrationJourneyId)
    {
        if (!integrationJourneyId.StartsWith("project.", StringComparison.Ordinal)) return null;
        var colon = integrationJourneyId.IndexOf(':');
        return colon > 0 && colon < integrationJourneyId.Length - 1 ? $"{DeclareRoute}?journey={Uri.EscapeDataString(integrationJourneyId[(colon + 1)..])}" : null;
    }

    // ---- next action -----------------------------------------------------------------------------------------------------------

    public sealed record NextAction(string Label, string Href, string Why);

    /// <summary>One next step from stored state: a project → a journey (explore what was discovered, or create one) → a suite for it → readiness →
    /// results.</summary>
    public static NextAction Next(Facts f)
    {
        if (f.ProjectKey is null) return new("Importer eller velg et prosjekt", "project-import", "Integrasjonsreiser og testsett hører til et prosjekt.");
        if (f.Journeys.Count == 0)
            return (f.Topology?.Connections.Count ?? 0) > 0 || f.Integrations.Count > 0
                ? new("Se integrasjonene som ble funnet", StageRoute("discover"), "BirkNext fant integrasjoner i dette miljøet. Velg veien som er viktig, og beskriv den som en integrasjonsreise.")
                : new("Lag integrasjonsreise", DeclareRoute, "Ingen integrasjoner er funnet i dette miljøet ennå. Beskriv systemene og stegene i reisen selv.");
        if (f.Suites.FirstOrDefault(s => s.Status is SuiteStatus.Blocked or SuiteStatus.NeedsReview) is { } stuck)
            return new("Løs det som mangler", SuiteHref(stuck, "readiness"), $"Testsettet {stuck.ScopeName}: {SuiteLabel(stuck.Status).ToLowerInvariant()}.");
        if (f.Suites.Count == 0)
            return new("Forbered testsett", StageRoute("prepare", f.Journeys[0].Id), $"Integrasjonsreisen {f.Journeys[0].DisplayName} har ikke noe testsett fra prosjektets kilde ennå.");
        if (f.Reviews.Count > 0) return new("Se resultatene", StageRoute("verify"), "Integration Quality Review har registrerte kjøringer i dette miljøet.");
        return new("Gå gjennom integrasjonsreisen", ReviewJourneyHref(f.Journeys[0]), "Sammenlign reisens systemer og steg med det som ble funnet.");
    }

    public static IReadOnlyList<GuidedStep> Steps(Facts f)
    {
        if (f.ProjectKey is null)
            return [.. Stages.Select(s => new GuidedStep(s.Id, s.Title, GuidedStepState.Waiting, "Ingen prosjekt", s.Question, Href: s.Route, ActionLabel: "Åpne"))];
        var connections = f.Topology?.Connections.Count ?? 0;
        return
        [
            new("discover", Stages[0].Title, connections + f.Integrations.Count > 0 ? GuidedStepState.Done : GuidedStepState.Current,
                $"{connections} forbindelse{(connections == 1 ? "" : "r")} · {f.Integrations.Count} konfigurert{(f.Integrations.Count == 1 ? "" : "e")} integrasjon{(f.Integrations.Count == 1 ? "" : "er")}",
                "Systemer, grensesnitt og forbindelser fra Integration Topology, og integrasjonene som er satt opp for kvalitetsgjennomgang.", Href: Stages[0].Route, ActionLabel: "Åpne"),
            new("define", Stages[1].Title, f.Journeys.Count > 0 ? GuidedStepState.Done : connections > 0 ? GuidedStepState.Current : GuidedStepState.Waiting,
                f.Journeys.Count == 0 ? "Ingen integrasjonsreise ennå" : $"{f.Journeys.Count} integrasjonsreise{(f.Journeys.Count == 1 ? "" : "r")}",
                "Beskriv reisen som er viktig – systemene og stegene i rekkefølge – ut fra komponentene som ble funnet, eller for hånd.", Href: Stages[1].Route, ActionLabel: "Åpne"),
            new("prepare", Stages[2].Title, f.Suites.Count > 0 ? (f.Suites.Any(s => s.Status is SuiteStatus.Blocked or SuiteStatus.NeedsReview) ? GuidedStepState.Current : GuidedStepState.Done)
                    : f.Journeys.Count > 0 ? GuidedStepState.Current : GuidedStepState.Waiting,
                f.Suites.Count == 0 ? "Ikke noe testsett ennå" : $"{f.Suites.Count} testsett",
                "Velg kildegrunnlag, lag og gå gjennom testene, og løs det som mangler – i Integration Test Suites.", Href: Stages[2].Route, ActionLabel: "Åpne"),
            new("verify", Stages[3].Title, f.Reviews.Count > 0 ? GuidedStepState.Done : GuidedStepState.Waiting,
                f.Reviews.Count == 0 ? "Ingen kvalitetsgjennomgang ennå" : $"{f.Reviews.Count} kjøring{(f.Reviews.Count == 1 ? "" : "er")}",
                "Statisk kvalitetsgjennomgang og godkjente kjøringer i Integration Quality Review. Resultatene beholder hva slags bevis de er.", Href: Stages[3].Route, ActionLabel: "Åpne"),
        ];
    }
}
