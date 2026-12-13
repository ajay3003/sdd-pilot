using BirkNext.Applicability;

namespace BirkNext.Web.Services;

/// <summary>The five technical testing areas the workspace summarises. Each is owned by existing specialist modules.</summary>
public enum TechnicalArea { Frontend, Api, Integration, Performance, CriticalE2E }

/// <summary>Is there evidence that the area applies to this project (source and target analysis, from Technology Coverage)?</summary>
/// <remarks><see cref="EnvironmentOnly"/>: the review can run because the active Target Environment is configured (a target URL, configured
/// integrations), but nothing in this project's own source shows the area — the environment is shared, the project's evidence is not.</remarks>
public enum AreaEvidence { Applies, PartlyApplies, EnvironmentOnly, NotApplicable, Unsupported, NotEnoughEvidence, NeedsRefresh, NotRead }

/// <summary>Is what a check needs configured (target, credentials, integrations, flows)? Configuration only — never a result.</summary>
public enum AreaConfiguration { Configured, NeedsConfiguration, NotApplicable, NotRead }

/// <summary>The latest recorded runtime result (an execution against a Target Environment) — never derived from static analysis.</summary>
public enum AreaRuntime { NotRun, Passed, Failed, Incomplete, Blocked, ReviewRequired, Running }

/// <summary>One recorded runtime execution as its specialist module stored it: when, against which environment, with which identity.</summary>
/// <param name="Identity">Build, version, scope or source snapshot the run recorded; null when the module records none.</param>
/// <param name="Stale">Why this result may no longer describe the current target or source; null when nothing indicates that.</param>
public sealed record RuntimeResult(AreaRuntime State, string Verdict, DateTimeOffset At, string? Environment, string? Identity, string Where, string Href,
    string? Stale = null, string? Detail = null);

/// <summary>One fact from static evidence (source analysis, contracts, declarations) with the page that owns it.</summary>
public sealed record StaticFact(string Text, string? Href = null);

/// <summary>What the workspace knows about one area, read from the authoritative modules. Nothing here is computed beyond counting.</summary>
/// <param name="Applicability">Technology Coverage's applicability for the area's review; null when it could not be read.</param>
/// <param name="ConfigurationGaps">What the area's own configuration still lacks (in words, from the specialist module's state).</param>
/// <param name="Runs">Recorded runtime results, newest first.</param>
/// <param name="ReadError">Why part of this area could not be read; shown, never turned into "none".</param>
/// <param name="Found">2026-12-01: what scenario discovery found in the project's source for this area (Teknisk testoversikt's figures, same
/// classification and scope); null when discovery was not read.</param>
/// <param name="Coverage">2026-12-06 (workflow correction): what is known about testing this area's source work — automated tests in the source, prepared
/// technical cases and their recorded results, and what has no known test. Null when discovery or the plans could not be read.</param>
public sealed record AreaFacts(TechnicalArea Area, ReviewApplicability? Applicability, IReadOnlyList<StaticFact> Static, IReadOnlyList<string> ConfigurationGaps,
    IReadOnlyList<RuntimeResult> Runs, string? ReadError = null, IReadOnlyList<FoundWork>? Found = null, AreaCoverage? Coverage = null)
{
    public RuntimeResult? Latest => Runs.Count == 0 ? null : Runs[0];
    public int FoundTotal => Found?.Sum(f => f.Count) ?? 0;
}

/// <summary>One discovery figure of an area: its Teknisk testoversikt key (opens exactly those scenarios), label and count.</summary>
public sealed record FoundWork(string Key, string Label, int Count);

/// <summary>
/// 2026-12-06 — the testing status of one area's source work, each figure with its own population (never mixed):
/// <see cref="Found"/> distinct technical source items of the area; <see cref="Automated"/> those a test in the source names (a test exists — it is
/// not run here and its coverage is not verified); <see cref="WithCases"/> those a saved technical case covers; <see cref="NoKnownTest"/> those with
/// neither (coverage unknown, not «uncovered»). <see cref="Cases"/> and the result figures count the area's technical cases in the test plans and
/// their latest result recorded in BirkNext (CI results are not imported).
/// </summary>
public sealed record AreaCoverage(int Found, int Automated, int WithCases, int NoKnownTest, int Cases, int Ready, int Executed, int Passed, int Failed, int Blocked);

/// <summary>2026-12-06: the readiness states of «Planlegg og klargjør». Green (<see cref="Ready"/>) only when the check's rule is met; «nothing known to be
/// missing» is <see cref="NotChecked"/>, never ready.</summary>
public enum AreaReadiness { Ready, MissingSetup, Blocked, NotChecked, NotRelevant }

/// <summary>One prerequisite of an area: what was checked, its state, what is known, and the existing page that resolves it.</summary>
public sealed record AreaReadinessCheck(string Key, string Label, AreaReadiness State, string Detail, string? ActionLabel = null, string? ActionHref = null);

/// <summary>2026-12-06: the active Target Environment's relation to the project as a Norwegian prerequisite with the action that resolves it (the
/// existing Target Environments › Project binding; nothing is bound automatically).</summary>
public sealed record EnvironmentPrerequisite(string State, string Text, string ActionLabel, string Href, bool Blocking);

/// <summary>
/// The Technical Testing workspace (home and its three stages) derived only from what the specialist modules already store: Technology
/// Coverage applicability (does the area apply, is configuration missing), static evidence (contracts, declared journeys, defined flows,
/// discovery) and recorded runtime results (Frontend Quality Review and API Quality Review history in this browser, Integration Quality Review
/// runs, performance runs, Critical E2E flow results). Static evidence and runtime results are separate dimensions and never combined into one
/// verdict; nothing is executed here. Pure; no I/O.
/// </summary>
public static class TechnicalTestingPresentation
{
    public const string HomeRoute = "technical-testing";
    /// <summary>
    /// 2026-12-06: Technical Testing has the same three stages as Manual Testing — Finn og forstå, Planlegg og klargjør, Testplaner — on the same pages
    /// (Manual Testing's pages in technical mode), with the per-area coverage, readiness checklist and tool results kept inside them. The former
    /// stage addresses (assess, configure, verify) redirect; the names below keep pointing every existing link at the stage that now does the work.
    /// </summary>
    public const string DiscoverRoute = "technical-testing/discover";
    public const string PlanRoute = "technical-testing/plan";
    public const string AssessRoute = DiscoverRoute;
    public const string ConfigureRoute = PlanRoute;
    // 2026-12-06: the tools' results per area moved from Testplaner to Teknisk testoversikt (user approved).
    public const string VerifyRoute = HomeRoute;
    public const string LegacyAssessRoute = "technical-testing/assess", LegacyConfigureRoute = "technical-testing/configure", LegacyVerifyRoute = "technical-testing/verify";
    /// <summary>
    /// 2026-12-04: Technical Testing → Testplaner lists the plans tagged Teknisk or Manuell og teknisk (the tag is changed on the plan's card in either
    /// list). Before, every plan was in Manual Testing → Testplaner only.
    /// </summary>
    public const string PlansRoute = "technical-testing/plans";
    /// <summary>2026-12-06 (user: «Utviklertestgjennomgang … should be in Technical Testing > Testplaner»): Testplaner's second tab, the review of the
    /// developer tests (2026-12-03 to 2026-12-06 in Manual Testing → Testplaner, whose old address now sends here), and one review's page.</summary>
    public const string DeveloperReviewTab = "utviklertester";
    public const string DeveloperReviewTabRoute = PlansRoute + "?tab=" + DeveloperReviewTab;
    public const string DeveloperReviewRoute = "technical-testing/developer-review";
    public static string DeveloperReviewPlanRoute(Guid reviewId) => $"{DeveloperReviewRoute}?plan={reviewId}";
    public const string LegacyPlansRoute = PlansRoute;
    public const string ApiQualityReviewRoute = "api-quality-review";
    public const string EndpointDiscoveryRoute = "admin/system-settings?section=target-environments&tab=endpoint";
    public const string TargetEnvironmentsRoute = "admin/system-settings?section=target-environments";

    /// <summary>One tool card on Teknisk testoversikt (2026-12-04): what the tool is for and where it opens.</summary>
    public sealed record Tool(string Key, string Title, string Text, string Action, string Href, bool Primary = false);

    /// <summary>
    /// The tools technical testing is done with, in the order a tester reaches for them (2026-12-04, Technical Testing audit): API Quality Review
    /// first and primary, then the calls it judges, the plans, and the specialist reviews. Nothing runs from the overview; every card opens the tool.
    /// </summary>
    public static readonly IReadOnlyList<Tool> Tools =
    [
        new("api-quality-review", "API Quality Review", "Kontroller API-ene: sikkerhet, tilgang, feilhåndtering, ytelse og kontrakter — og «Seen in real use» for kallene du gjorde i appen.",
            "Åpne API Quality Review", ApiQualityReviewRoute, Primary: true),
        new("endpoint-discovery", "Endpoint Discovery", "Se kallene appen sendte (REST og GraphQL): forespørsel og svar side om side, sammenlign kall og send et lesekall på nytt.",
            "Se API-kallene", EndpointDiscoveryRoute),
        new("contract-testing", "Contract checks", "Sammenlign API-kontraktene (OpenAPI og GraphQL) med det API-ene faktisk gjør.", "Åpne Contract checks", "api-quality-review?view=contracts"),
        new("integrations", "Integration Quality Review", "Integrasjoner, integrasjonsreiser og testsett mellom tjenestene.", "Åpne Integration Quality Review", "integration-quality-review"),
        new("frontend-quality-review", "Frontend Quality Review", "Tilgjengelighet, ytelse og sikkerhet i nettleseren for sidene i appen.", "Åpne Frontend Quality Review", "frontend-quality-review"),
        new("performance", "Ytelsestesting", "Last- og ytelsestester og resultatene av dem.", "Åpne ytelsestesting", "performance-test-review"),
        new("plans", "Testplaner", "Testplanene som er merket Teknisk: åpne, gjennomfør og registrer resultater.", "Åpne testplanene", PlansRoute),
    ];

    public static readonly IReadOnlyList<WorkspaceStage> Stages =
    [
        new("discover", "Finn og forstå", "Hva finnes, og hva er dekket?", DiscoverRoute),
        new("plan", "Planlegg og klargjør", "Hva skal testes, og hva trengs for å teste det?", PlanRoute),
        new("plans", "Testplaner", "Hvilke tekniske testplaner har vi, og hva viser verktøyene?", PlansRoute),
    ];

    /// <summary>The areas Technical Testing presents. Product decision 2026-11-30: UI Test Automation is a separate specialist capability for
    /// automated browser regression — not a step of the Technical Testing workflow — so it is not an area here (no card, no counter, no next step).
    /// It stays a module of its own (routes, configuration, engine, results, history, Release Readiness), reachable through All Modules.</summary>
    // 2026-12-06: one order everywhere (sidebar «Verktøy», the tools cards, these filters): from the API outwards.
    public static readonly IReadOnlyList<TechnicalArea> Areas = [TechnicalArea.Api, TechnicalArea.Integration, TechnicalArea.Frontend, TechnicalArea.Performance];

    /// <summary>The area's Technology Coverage review id (the applicability rules that already exist for it).</summary>
    public static string ReviewId(TechnicalArea a) => a switch
    {
        TechnicalArea.Frontend => "frontend-quality-review",
        TechnicalArea.Api => "api-quality-review",
        TechnicalArea.Integration => "integration-quality-review",
        TechnicalArea.Performance => "performance-test-review",
        _ => "ui-test-automation",
    };

    public static string Slug(TechnicalArea a) => a switch
    {
        TechnicalArea.Frontend => "frontend", TechnicalArea.Api => "api", TechnicalArea.Integration => "integration",
        TechnicalArea.Performance => "performance", _ => "e2e",
    };

    public static TechnicalArea? FromSlug(string? slug) => Areas.Cast<TechnicalArea?>().FirstOrDefault(a => string.Equals(Slug(a!.Value), slug, StringComparison.OrdinalIgnoreCase));

    public static string Title(TechnicalArea a) => a switch
    {
        TechnicalArea.Frontend => "Frontend & UI",
        TechnicalArea.Api => "APIs & contracts",
        TechnicalArea.Integration => "Integrations",
        TechnicalArea.Performance => "Performance",
        _ => "UI Test Automation",
    };

    /// <summary>2026-12-01: the Teknisk testoversikt discovery figures (TechnicalTestingDashboard keys) each area card of «Finn og analyser» shows
    /// under «Funnet i kilden». Page checks are Frontend &amp; UI work; E2E flows are integration journeys. Performance has no discovery figure.</summary>
    public static IReadOnlyList<(string Key, string Label)> DiscoveredWork(TechnicalArea a) => a switch
    {
        TechnicalArea.Frontend => [(TechnicalTestingDashboard.Pages, "sidesjekker (åpner siden)")],
        TechnicalArea.Api => [(TechnicalTestingDashboard.Api, "REST-operasjoner"), (TechnicalTestingDashboard.GraphQl, "GraphQL-operasjoner"),
            (TechnicalTestingDashboard.AuthorizationChecks, "tilgangskontroller")],
        TechnicalArea.Integration => [(TechnicalTestingDashboard.Integration, "integrasjonsscenarioer"), (TechnicalTestingDashboard.E2EFlowsKey, "logiske E2E-flyter")],
        _ => [],
    };

    /// <summary>2026-12-01: the selected project's extensions beside the area they belong to — the Skolenærvær test pack with Integrations, M01
    /// (Kode 6/7, access control) with APIs &amp; contracts. Only those that apply (<see cref="ProjectExtensionState"/>).</summary>
    public static IReadOnlyList<(string Label, string Href)> ExtensionLinks(TechnicalArea a, IReadOnlySet<string>? applicable) => applicable is null ? [] : a switch
    {
        TechnicalArea.Integration when applicable.Contains(ProjectExtensionState.SkolenaervaerRoute) => [("Integration Quality Review → Skolenærvær", ProjectExtensionState.SkolenaervaerRoute)],
        // 2026-12-11: Kode 6/7 is the Kode 6/7 API testplan in API Quality Review → Automated testplans (the M01 page is gone).
        TechnicalArea.Api when applicable.Contains(ProjectExtensionState.M01Route) => [("API Quality Review → Kode 6/7-testplan", ApiTestPlansPresentation.Kode67Href.TrimStart('/'))],
        _ => [],
    };

    public static string Purpose(TechnicalArea a) => a switch
    {
        TechnicalArea.Frontend => "Sider, skjemaer og nettleseratferd i målapplikasjonen.",
        TechnicalArea.Api => "REST- og GraphQL-endepunkter og kontraktene de følger.",
        TechnicalArea.Integration => "Tilknyttede systemer, meldinger og integrasjonsreiser.",
        TechnicalArea.Performance => "Svartider og lastatferd mot dokumenterte mål.",
        _ => "De forretningskritiske brukerflytene og resultatene per bygg.",
    };

    /// <summary>The specialist pages that own each stage of an area. Only existing routes.</summary>
    public static IReadOnlyList<(string Label, string Href)> Links(TechnicalArea a, string stage) => (a, stage) switch
    {
        // 2026-12-01 audit: every stage links the module that tests the area (before, «Finn og analyser» showed what was found but not where it is tested).
        (TechnicalArea.Frontend, "assess") => [("Frontend Quality Review", "frontend-quality-review"), ("Browser discovery", TargetEnvironmentsRoute + "&tab=browser"),
            ("Technology coverage", "technology-coverage")],
        (TechnicalArea.Frontend, "configure") => [("Target application", TargetEnvironmentsRoute), ("Frontend Quality Review setup", "frontend-quality-review")],
        (TechnicalArea.Frontend, _) => [("Frontend Quality Review", "frontend-quality-review"), ("Previous runs", "frontend-quality-review?tab=History")],
        (TechnicalArea.Api, "assess") => [("API Quality Review", "api-quality-review"), ("Contract checks", "api-quality-review?view=contracts"),
            ("Endpoint discovery", TargetEnvironmentsRoute + "&tab=endpoint")],
        (TechnicalArea.Api, "configure") => [("API Quality Review setup", "api-quality-review"), ("Contract checks", "api-quality-review?view=contracts&mode=configure")],
        (TechnicalArea.Api, _) => [("API Quality Review findings", "api-quality-review?tab=Findings"), ("Contract coverage", "api-quality-review?view=contracts&mode=coverage")],
        (TechnicalArea.Integration, "assess") => [("Integration Quality Review", "integration-quality-review"), ("Integration Journeys", "integration-journeys"),
            ("Integration topology", "integration-topology")],
        (TechnicalArea.Integration, "configure") => [("Integration setup", "integration-quality-review?view=setup-evidence"), ("Integration Test Suites", "integration-suites")],
        (TechnicalArea.Integration, _) => [("Integration review", "integration-quality-review?view=review"), ("Active tests", "integration-quality-review?view=setup-evidence")],
        (TechnicalArea.Performance, "assess") => [("Performance Test Review", "performance-test-review")],
        (TechnicalArea.Performance, "configure") => [("Performance scenarios and readiness", "performance-test-review")],
        (TechnicalArea.Performance, _) => [("Performance runs", "performance-test-review")],
        (TechnicalArea.CriticalE2E, "assess") => [("Critical flows", "ui-test-automation")],
        (TechnicalArea.CriticalE2E, "configure") => [("Flows and build", "ui-test-automation")],
        _ => [("Critical E2E results", "ui-test-automation")],
    };

    // ---- dimensions -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the area applies, from Technology Coverage applicability — and on what basis. The shared evaluator answers "Applicable" whenever a
    /// target is configured and "Needs configuration" both when the source shows the area without a target and when nothing is known at all; so
    /// the project's own source evidence (<see cref="ReviewApplicability.Evidence"/>) decides between "evidence available", "environment
    /// configured only" and "no supported evidence yet".
    /// </summary>
    public static AreaEvidence Evidence(AreaFacts f)
    {
        // 2026-12-01: scenarios discovery found in the project's own source (contract operations, authorization checks, pages, integrations,
        // flows) ARE source evidence — the badge never says «no source evidence» next to «Funnet i kilden: 388 REST-operasjoner».
        var discovered = f.FoundTotal > 0;
        if (f.Applicability is not { } a) return discovered ? AreaEvidence.Applies : AreaEvidence.NotRead;
        if (discovered && a.Status is ApplicabilityStatus.NotApplicable or ApplicabilityStatus.NotEnoughEvidence) return AreaEvidence.Applies;
        var fromSource = a.Evidence.Count > 0 || discovered;
        return a.Status switch
        {
            ApplicabilityStatus.Applicable => fromSource ? AreaEvidence.Applies : AreaEvidence.EnvironmentOnly,
            ApplicabilityStatus.PartiallyApplicable => fromSource ? AreaEvidence.PartlyApplies : AreaEvidence.EnvironmentOnly,
            // The source shows the area but a target is missing (configuration is the gap); without source evidence nothing shows it yet.
            ApplicabilityStatus.NeedsConfiguration => fromSource ? AreaEvidence.Applies : AreaEvidence.NotEnoughEvidence,
            ApplicabilityStatus.NotApplicable => AreaEvidence.NotApplicable,
            ApplicabilityStatus.Unsupported => AreaEvidence.Unsupported,
            ApplicabilityStatus.NeedsRefresh => AreaEvidence.NeedsRefresh,
            _ => AreaEvidence.NotEnoughEvidence,
        };
    }

    /// <summary>The project's own source shows the area (not only the shared environment).</summary>
    public static bool SourceBacked(AreaFacts f) => Evidence(f) is AreaEvidence.Applies or AreaEvidence.PartlyApplies;

    public static bool InScope(AreaFacts f) => Evidence(f) is AreaEvidence.Applies or AreaEvidence.PartlyApplies or AreaEvidence.EnvironmentOnly or AreaEvidence.NeedsRefresh
        || f.Runs.Count > 0 || f.Static.Count > 0;

    public static AreaConfiguration Configuration(AreaFacts f)
    {
        if (Evidence(f) is AreaEvidence.NotApplicable or AreaEvidence.Unsupported && f.Runs.Count == 0) return AreaConfiguration.NotApplicable;
        if (f.Applicability is null && f.ConfigurationGaps.Count == 0) return AreaConfiguration.NotRead;
        return f.Applicability?.Status == ApplicabilityStatus.NeedsConfiguration || f.ConfigurationGaps.Count > 0 ? AreaConfiguration.NeedsConfiguration : AreaConfiguration.Configured;
    }

    public static AreaRuntime Runtime(AreaFacts f) => f.Latest?.State ?? AreaRuntime.NotRun;

    public static string EvidenceLabel(AreaEvidence e) => e switch
    {
        AreaEvidence.Applies => "Grunnlag funnet",
        AreaEvidence.PartlyApplies => "Delvis støttet",
        AreaEvidence.EnvironmentOnly => "Miljø satt opp · ikke funnet i kilden",
        AreaEvidence.NotApplicable => "Gjelder ikke",
        AreaEvidence.Unsupported => "Ikke støttet av BirkNext",
        AreaEvidence.NeedsRefresh => "Må analyseres på nytt",
        AreaEvidence.NotEnoughEvidence => "Ikke noe støttet grunnlag ennå",
        _ => "Ikke lest",
    };

    /// <summary>2026-12-01: one Norwegian sentence per evidence state, in words a tester reads (the shared evaluator's reason is English and
    /// technical; it stays available as the tooltip).</summary>
    public static string EvidenceExplanation(AreaFacts f) => Evidence(f) switch
    {
        AreaEvidence.Applies when f.FoundTotal > 0 => $"BirkNext fant {f.FoundTotal} tekniske scenarioer i prosjektets kilde for dette området.",
        AreaEvidence.Applies => "Prosjektets kilde viser teknologi for dette området.",
        AreaEvidence.PartlyApplies => "Kilden viser området, men ikke alt BirkNext trenger for å vurdere det fullt ut.",
        AreaEvidence.EnvironmentOnly => "Testmiljøet er satt opp for området, men prosjektets kilde viser det ikke.",
        AreaEvidence.NotApplicable => "Området gjelder ikke prosjektets kilde.",
        AreaEvidence.Unsupported => "BirkNext støtter ikke teknologien kilden bruker for dette området.",
        AreaEvidence.NeedsRefresh => "Kilden må analyseres på nytt før området kan vurderes.",
        AreaEvidence.NotEnoughEvidence => "Kilden viser ikke nok til å vurdere området ennå.",
        _ => "Grunnlaget for området kunne ikke leses.",
    };

    public static string ConfigurationLabel(AreaConfiguration c) => c switch
    {
        AreaConfiguration.Configured => "Satt opp",
        AreaConfiguration.NeedsConfiguration => "Må settes opp",
        AreaConfiguration.NotApplicable => "—",
        _ => "Ikke lest",
    };

    public static string RuntimeLabel(AreaFacts f) => f.Latest is { } r
        ? r.Stale is null ? r.Verdict : $"{r.Verdict} · kan være utdatert"
        : "Ikke kjørt";

    /// <summary>Tone word for CSS (neutral states never use the failure colour).</summary>
    public static string Tone(AreaEvidence e) => e switch
    {
        AreaEvidence.Applies => "ok", AreaEvidence.PartlyApplies or AreaEvidence.NeedsRefresh => "warn", AreaEvidence.EnvironmentOnly => "info", _ => "neutral",
    };

    public static string Tone(AreaConfiguration c) => c switch { AreaConfiguration.Configured => "ok", AreaConfiguration.NeedsConfiguration => "warn", _ => "neutral" };

    public static string Tone(AreaRuntime r) => r switch
    {
        AreaRuntime.Passed => "ok", AreaRuntime.Failed or AreaRuntime.Blocked => "bad",
        AreaRuntime.Incomplete or AreaRuntime.ReviewRequired or AreaRuntime.Running => "warn", _ => "neutral",
    };

    /// <summary>2026-12-13 (status honesty): a run's tone with its freshness — a pass that «kan være utdatert» is «warn», never green.</summary>
    public static string Tone(AreaRuntime r, string? stale) => r == AreaRuntime.Passed && stale is not null ? "warn" : Tone(r);

    // ---- workspace ----------------------------------------------------------------------------------------------------------------------

    /// <summary>What the home and the stages are derived from.</summary>
    /// <param name="TargetName">The active Target Environment's name; null = none configured.</param>
    /// <param name="EnvironmentNotice">How the active Target Environment relates to the project (shared <see cref="ProjectEnvironmentResolution"/>): set when it
    /// is unbound (results shown, unconfirmed) or bound to another project (its results are withheld).</param>
    /// <param name="Environment">2026-12-06: the project ↔ environment resolution behind <paramref name="EnvironmentNotice"/> (for the Norwegian prerequisite).</param>
    /// <param name="TargetGaps">The target gaps every runtime area shares (no environment, no URL, another project's environment); shown once as the
    /// «Testmål» check, not again as the area's own setup.</param>
    public sealed record Facts(string? ProjectKey, string? ProjectName, string? TargetName, string? TargetUrl, string? SnapshotBasis, IReadOnlyList<AreaFacts> Areas,
        string? Error = null, string? EnvironmentNotice = null, bool EnvironmentNoticeIsWarning = false,
        ProjectEnvironmentResolution.Result? Environment = null, IReadOnlyList<string>? TargetGaps = null)
    {
        public AreaFacts For(TechnicalArea a) => Areas.FirstOrDefault(x => x.Area == a) ?? new(a, null, [], [], []);
    }

    // ---- workflow correction (2026-12-06) -----------------------------------------------------------------------------------------------

    public const string BindEnvironmentRoute = TargetEnvironmentsRoute + "&tab=project";

    /// <summary>The environment prerequisite in Norwegian (replaces the raw English diagnostic on the Technical Testing pages): unbound → results
    /// cannot be confirmed as the project's; bound to another project → its results are withheld (blocking); no environment → runtime checks need one.</summary>
    public static EnvironmentPrerequisite? EnvironmentPrerequisiteOf(Facts f)
    {
        if (f.ProjectKey is null || f.Environment is not { } e) return null;
        var project = f.ProjectName ?? "prosjektet";
        return e.State switch
        {
            ProjectEnvironmentResolution.State.Unbound => new("unbound",
                $"Testmiljøet {e.EnvironmentName} er ikke knyttet til {project}. Resultater kan derfor ikke bekreftes som tilhørende dette prosjektet.",
                "Knytt testmiljø til prosjekt", BindEnvironmentRoute, Blocking: false),
            ProjectEnvironmentResolution.State.OtherProject => new("other-project",
                $"Testmiljøet {e.EnvironmentName} er knyttet til {e.BoundProjectName}, ikke til {project}. Resultatene derfra vises ikke her."
                + (e.BoundEnvironments.Count > 0 ? $" Testmiljøer knyttet til {project}: {string.Join(", ", e.BoundEnvironments)}." : $" Ingen testmiljø er knyttet til {project} ennå."),
                "Velg eller knytt testmiljø", BindEnvironmentRoute, Blocking: true),
            ProjectEnvironmentResolution.State.NoEnvironment => new("none",
                "Ingen testmiljø er aktivt. Kontroller som kjører mot applikasjonen (frontend, API, ytelse) trenger et testmiljø.",
                "Velg testmiljø", TargetEnvironmentsRoute, Blocking: false),
            _ => null,
        };
    }

    /// <summary>
    /// The technical area of one piece of discovered work, by the same classification as <see cref="DiscoveredWork"/>: page checks → Frontend &amp; UI;
    /// REST/GraphQL operations and authorization checks → APIs &amp; contracts; integrations and E2E flows → Integrations. Null for other technical
    /// work (it is counted on the overview only). Performance has no discovered work.
    /// </summary>
    public static TechnicalArea? AreaOf(TechnicalTestingDashboard.Work w)
    {
        var c = w.Candidate;
        if (c.CapabilityId == "ui-source" && c.Type == BirkNext.TestPlanning.ScenarioCandidateType.UiSmoke) return TechnicalArea.Frontend;
        if (w.Classification.Category is BirkNext.TestPlanning.TestWorkCategory.TechnicalApi or BirkNext.TestPlanning.TestWorkCategory.TechnicalGraphQl
            || c.Type == BirkNext.TestPlanning.ScenarioCandidateType.SecurityAuthorization) return TechnicalArea.Api;
        if (w.Classification.Category == BirkNext.TestPlanning.TestWorkCategory.TechnicalIntegration
            || w.Classification.E2E.Status is BirkNext.TestPlanning.E2EStatus.Confirmed or BirkNext.TestPlanning.E2EStatus.Candidate) return TechnicalArea.Integration;
        return null;
    }

    /// <summary>The area coverage of a dashboard (built with the scope's cases): per area, its work and the technical cases of that work.</summary>
    public static IReadOnlyDictionary<TechnicalArea, AreaCoverage> CoverageByArea(TechnicalTestingDashboard.Dashboard d)
    {
        var technical = d.All.Where(w => w.Classification.TechnicalDefault && d.InScopeIds.Contains(w.Candidate.CandidateId)).ToList();
        var result = new Dictionary<TechnicalArea, AreaCoverage>();
        foreach (var area in Areas)
        {
            var work = technical.Where(w => AreaOf(w) == area).ToList();
            var ids = work.Select(w => w.Candidate.SourceIdentity).Where(i => i is { Length: > 0 }).ToHashSet(StringComparer.Ordinal);
            var cases = d.TechnicalCases.Where(c => c.ScenarioIdentity is { } id && ids.Contains(id) || (c.AlsoCovers ?? []).Any(r => ids.Contains(r.Identity))).ToList();
            var covered = cases.SelectMany(c => (c.AlsoCovers ?? []).Select(r => r.Identity).Prepend(c.ScenarioIdentity)).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var automated = work.Count(TechnicalTestingDashboard.HasAutomatedTest);
            var withCases = work.Count(w => covered.Contains(w.Candidate.SourceIdentity));
            var unknown = work.Count(w => !TechnicalTestingDashboard.HasAutomatedTest(w) && !covered.Contains(w.Candidate.SourceIdentity));
            result[area] = new(work.Count, automated, withCases, unknown, cases.Count, cases.Count(c => c.Ready),
                cases.Count(c => c.Execution is BirkNext.TestPlanning.ScenarioExecutionStatus.Passed or BirkNext.TestPlanning.ScenarioExecutionStatus.Failed or BirkNext.TestPlanning.ScenarioExecutionStatus.Blocked),
                cases.Count(c => c.Execution == BirkNext.TestPlanning.ScenarioExecutionStatus.Passed), cases.Count(c => c.Execution == BirkNext.TestPlanning.ScenarioExecutionStatus.Failed),
                cases.Count(c => c.Execution == BirkNext.TestPlanning.ScenarioExecutionStatus.Blocked));
        }
        return result;
    }

    public static string ReadinessLabel(AreaReadiness r) => r switch
    {
        AreaReadiness.Ready => "Klar", AreaReadiness.MissingSetup => "Mangler oppsett", AreaReadiness.Blocked => "Blokkert",
        AreaReadiness.NotChecked => "Ikke kontrollert", _ => "Ikke relevant",
    };

    public static string Tone(AreaReadiness r) => r switch { AreaReadiness.Ready => "ok", AreaReadiness.MissingSetup => "warn", AreaReadiness.Blocked => "bad", _ => "neutral" };

    /// <summary>The module that runs an area's checks and verifies its own access before a run.</summary>
    public static (string Name, string Href) AreaTool(TechnicalArea a) => a switch
    {
        TechnicalArea.Frontend => ("Frontend Quality Review", "frontend-quality-review"),
        TechnicalArea.Api => ("API Quality Review", ApiQualityReviewRoute),
        TechnicalArea.Integration => ("Integration Quality Review", "integration-quality-review?view=review"),
        _ => ("Performance Test Review", "performance-test-review"),
    };

    /// <summary>
    /// The prerequisites of one area (2026-12-06, «Planlegg og klargjør»). Every check names its population and the existing page that resolves it:
    /// target environment (frontend, API, performance), the environment's project binding, the area's own setup in its module, test data (API and
    /// integrations) and the selected technical cases. A check is «Klar» only when its rule is met; «BirkNext sees nothing missing» is «Ikke kontrollert».
    /// </summary>
    public static IReadOnlyList<AreaReadinessCheck> ReadinessChecks(AreaFacts area, Facts facts, int? testDataAssets)
    {
        if (Configuration(area) == AreaConfiguration.NotApplicable)
            return [new("area", "Området", AreaReadiness.NotRelevant, "Området gjelder ikke prosjektets kildegrunnlag.")];
        var checks = new List<AreaReadinessCheck>();
        var env = facts.Environment;
        var runtimeArea = area.Area is TechnicalArea.Frontend or TechnicalArea.Api or TechnicalArea.Performance;
        // 1. Target application.
        if (env?.State == ProjectEnvironmentResolution.State.OtherProject)
            checks.Add(new("target", "Testmål", AreaReadiness.Blocked, $"Testmiljøet {env.EnvironmentName} tilhører {env.BoundProjectName}. Resultater og kjøringer derfra gjelder ikke dette prosjektet.",
                "Velg eller knytt testmiljø", BindEnvironmentRoute));
        else if (facts.TargetName is null)
            checks.Add(new("target", "Testmål", runtimeArea ? AreaReadiness.MissingSetup : AreaReadiness.NotChecked, "Ingen testmiljø er aktivt.", "Velg testmiljø", TargetEnvironmentsRoute));
        else if (string.IsNullOrWhiteSpace(facts.TargetUrl))
            checks.Add(new("target", "Testmål", runtimeArea ? AreaReadiness.MissingSetup : AreaReadiness.NotChecked, $"Testmiljøet {facts.TargetName} har ingen mål-URL.", "Legg inn mål-URL", TargetEnvironmentsRoute + "&tab=target"));
        else
            checks.Add(new("target", "Testmål", AreaReadiness.Ready, $"{facts.TargetName} · {facts.TargetUrl}"));
        // 2. The environment's project binding (results must be confirmed as this project's).
        if (env is { State: ProjectEnvironmentResolution.State.Bound })
            checks.Add(new("binding", "Testmiljø knyttet til prosjektet", AreaReadiness.Ready, $"{env.EnvironmentName} er knyttet til {facts.ProjectName ?? "prosjektet"}."));
        else if (env is { State: ProjectEnvironmentResolution.State.Unbound })
            checks.Add(new("binding", "Testmiljø knyttet til prosjektet", AreaReadiness.MissingSetup, $"{env.EnvironmentName} er ikke knyttet til {facts.ProjectName ?? "prosjektet"}; resultater kan ikke bekreftes som prosjektets.",
                "Knytt testmiljø til prosjekt", BindEnvironmentRoute));
        else if (env is { State: ProjectEnvironmentResolution.State.OtherProject })
            checks.Add(new("binding", "Testmiljø knyttet til prosjektet", AreaReadiness.Blocked, $"{env.EnvironmentName} er knyttet til et annet prosjekt.", "Velg eller knytt testmiljø", BindEnvironmentRoute));
        else
            checks.Add(new("binding", "Testmiljø knyttet til prosjektet", AreaReadiness.NotChecked, "Ingen testmiljø å kontrollere."));
        // 3. The area's own setup in its module (authentication, integrations, scenarios), without the shared target gaps.
        var shared = new HashSet<string>(facts.TargetGaps ?? [], StringComparer.Ordinal);
        var own = area.ConfigurationGaps.Where(g => !shared.Contains(g)).ToList();
        var (tool, toolHref) = AreaTool(area.Area);
        var setupHref = Links(area.Area, "configure").FirstOrDefault().Href ?? toolHref;
        if (area.ReadError is { } readError)
            checks.Add(new("setup", "Oppsett i modulen", AreaReadiness.NotChecked, $"Kunne ikke leses: {readError}", $"Åpne {tool}", toolHref));
        else if (own.Count > 0)
            checks.Add(new("setup", "Oppsett i modulen", AreaReadiness.MissingSetup, string.Join(" ", own), "Sett opp", setupHref));
        else if (area.Applicability?.Status == ApplicabilityStatus.NeedsConfiguration && facts.TargetName is not null)
            checks.Add(new("setup", "Oppsett i modulen", AreaReadiness.MissingSetup, area.Applicability.Action ?? area.Applicability.Reason, "Sett opp", setupHref));
        else
            checks.Add(new("setup", "Oppsett i modulen", AreaReadiness.NotChecked, $"BirkNext ser ingen mangler. {tool} kontrollerer tilgang og egne forutsetninger når en kontroll startes.", $"Åpne {tool}", toolHref));
        // 4. Test data (API and integration checks may need their own data; whether the registered data fits is not checked here).
        if (area.Area is TechnicalArea.Api or TechnicalArea.Integration)
            checks.Add(testDataAssets switch
            {
                null => new("test-data", "Testdata", AreaReadiness.NotChecked, "Testdata kunne ikke leses.", "Åpne Test Data", "test-data"),
                0 => new("test-data", "Testdata", AreaReadiness.NotChecked, "Ingen testdata registrert. Trengs bare når testene bruker egne data.", "Registrer testdata", "test-data"),
                var n => new("test-data", "Testdata", AreaReadiness.NotChecked, $"{n} testdataelement{(n == 1 ? "" : "er")} registrert. Om de passer for dette området, kontrolleres ikke her.", "Åpne Test Data", "test-data"),
            });
        // 5. Selected technical tests (cases in the test plans) — optional: the area's module also runs its own checks.
        if (area.Coverage is not { } cov)
            checks.Add(new("selection", "Valgte tekniske tester", AreaReadiness.NotChecked, "Testplanene kunne ikke leses.", "Åpne Testplaner", PlansRoute));
        else if (cov.Cases == 0)
            checks.Add(new("selection", "Valgte tekniske tester", AreaReadiness.NotChecked, $"Ingen tekniske testtilfeller for området i testplanene. {tool} kan likevel kjøre egne kontroller.", "Åpne Testplaner", PlansRoute));
        else if (cov.Ready == 0)
            checks.Add(new("selection", "Valgte tekniske tester", AreaReadiness.MissingSetup, $"{cov.Cases} teknisk{(cov.Cases == 1 ? "" : "e")} testtilfelle{(cov.Cases == 1 ? "" : "r")}, ingen klare til kjøring.", "Gjør klar i Testplaner", PlansRoute));
        // 2026-12-13 (status honesty): «Klar» only when every technical case is ready; «2 av 10 klare» is not a green check.
        else if (cov.Ready < cov.Cases)
            checks.Add(new("selection", "Valgte tekniske tester", AreaReadiness.MissingSetup, $"{cov.Ready} av {cov.Cases} tekniske testtilfeller er klare til kjøring; {cov.Cases - cov.Ready} er ikke klare.", "Gjør klar i Testplaner", PlansRoute));
        else
            checks.Add(new("selection", "Valgte tekniske tester", AreaReadiness.Ready, $"Alle {cov.Cases} tekniske testtilfeller er klare til kjøring."));
        return checks;
    }

    /// <summary>The area's overall readiness: the worst check (Blokkert, then Mangler oppsett, then Ikke kontrollert); «Klar» only when every relevant check is.</summary>
    public static AreaReadiness Overall(IReadOnlyList<AreaReadinessCheck> checks)
    {
        var relevant = checks.Where(c => c.State != AreaReadiness.NotRelevant).ToList();
        if (relevant.Count == 0) return AreaReadiness.NotRelevant;
        if (relevant.Any(c => c.State == AreaReadiness.Blocked)) return AreaReadiness.Blocked;
        if (relevant.Any(c => c.State == AreaReadiness.MissingSetup)) return AreaReadiness.MissingSetup;
        return relevant.Any(c => c.State == AreaReadiness.NotChecked) ? AreaReadiness.NotChecked : AreaReadiness.Ready;
    }

    /// <summary>The first thing to resolve for an area: a blocking check, then a missing setup, with its action.</summary>
    public static AreaReadinessCheck? FirstToResolve(IReadOnlyList<AreaReadinessCheck> checks) =>
        checks.FirstOrDefault(c => c.State == AreaReadiness.Blocked && c.ActionHref is not null) ?? checks.FirstOrDefault(c => c.State == AreaReadiness.MissingSetup && c.ActionHref is not null);

    /// <summary>One step of the workflow on Teknisk testoversikt: what is known, what blocks it (null when nothing does) and where to click next.</summary>
    public sealed record StageSummary(string Id, string Title, string Known, string? Blocker, string ActionLabel, string Href);

    /// <summary>
    /// 2026-12-06 — the overview's workflow (progress and blockers; no copy of the stage pages): understand coverage → prepare → verify and follow up.
    /// Every figure is the stage page's own: coverage from <see cref="AreaCoverage"/>, readiness from <see cref="ReadinessChecks"/>, results from the
    /// recorded runs and technical cases.
    /// </summary>
    public static IReadOnlyList<StageSummary> Workflow(Facts f, int? testDataAssets)
    {
        var inScope = InScope(f);
        var covs = inScope.Select(a => a.Coverage).OfType<AreaCoverage>().ToList();
        string known1;
        if (inScope.Count == 0) known1 = "Ingen tekniske områder gjelder prosjektets kildegrunnlag ennå.";
        else if (covs.Count == 0) known1 = $"{inScope.Count} områder gjelder prosjektet. Dekningen kunne ikke beregnes.";
        else
        {
            var found = covs.Sum(c => c.Found); var automated = covs.Sum(c => c.Automated); var unknown = covs.Sum(c => c.NoKnownTest);
            known1 = $"{found} kildeelementer i {inScope.Count} områder · {automated} med automatisert test i kilden · {unknown} uten kjent test (dekning ikke verifisert).";
        }
        var assess = new StageSummary("assess", "1. Forstå dekningen", known1, null, "Finn og forstå", AssessRoute);

        var checks = inScope.Select(a => (Area: a, Checks: ReadinessChecks(a, f, testDataAssets))).ToList();
        var states = checks.Select(c => Overall(c.Checks)).ToList();
        string Count(AreaReadiness r, string label) => states.Count(s => s == r) is var n and > 0 ? $"{n} {label}" : "";
        var known2 = inScope.Count == 0 ? "Ingenting å klargjøre før et område gjelder prosjektet."
            : string.Join(" · ", new[] { Count(AreaReadiness.Ready, "klare"), Count(AreaReadiness.MissingSetup, "mangler oppsett"), Count(AreaReadiness.Blocked, "blokkert"), Count(AreaReadiness.NotChecked, "ikke kontrollert") }.Where(x => x.Length > 0)) + ".";
        var firstBlock = checks.Select(c => (c.Area, Check: FirstToResolve(c.Checks))).FirstOrDefault(c => c.Check is not null);
        var prepare = new StageSummary("configure", "2. Velg og klargjør", known2,
            firstBlock.Check is { } b ? $"{Title(firstBlock.Area.Area)} – {b.Label.ToLowerInvariant()}: {b.Detail}" : null,
            firstBlock.Check is { } bb ? bb.ActionLabel! : "Planlegg og klargjør", firstBlock.Check is { } bh ? bh.ActionHref! : ConfigureRoute);

        var withRuns = inScope.Count(a => a.Runs.Count > 0);
        var executed = covs.Sum(c => c.Executed); var problems = covs.Sum(c => c.Failed + c.Blocked)
            + inScope.Count(a => Runtime(a) is AreaRuntime.Failed or AreaRuntime.Blocked);
        var known3 = withRuns == 0 && executed == 0
            ? "Ingen registrerte kjøringer i BirkNext. Automatiserte tester i kilden kjøres utenfor BirkNext (CI); de resultatene importeres ikke."
            : $"{withRuns} områder med registrerte kontroller · {executed} tekniske testtilfeller med resultat.";
        var verify = new StageSummary("verify", "3. Kjør og følg opp", known3,
            problems > 0 ? $"{problems} feilet eller blokkert – må undersøkes." : null, "Testplaner", VerifyRoute);
        return [assess, prepare, verify];
    }

    /// <summary>
    /// «Finn og analyser»: the next relevant action for one area — known gaps first (work with no known test → choose tests in the plans), then the
    /// module that tests the area.
    /// </summary>
    public static (string Label, string Href) DiscoverNext(AreaFacts area)
    {
        var (tool, href) = AreaTool(area.Area);
        if (area.Coverage is { NoKnownTest: > 0 } cov)
            return ($"Velg hva som skal testes ({cov.NoKnownTest} uten kjent test)", $"{ConfigureRoute}?area={Slug(area.Area)}");
        return ($"Åpne {tool}", href);
    }

    public sealed record NextAction(string Label, string Href, string Why);

    public static IReadOnlyList<AreaFacts> InScope(Facts f) => [.. f.Areas.Where(InScope)];

    /// <summary>One next action from stored state, most urgent first: no project → no target → a failed or blocked latest result → configuration
    /// an applicable area lacks → an applicable area never run → stale results → explore what was discovered.</summary>
    public static NextAction Next(Facts f)
    {
        if (f.ProjectKey is null)
            return new("Import or choose a project", "project-import", "Technical Testing works on the selected project's source and targets.");
        var inScope = InScope(f);
        if (f.TargetName is null && inScope.Any(a => a.Area is TechnicalArea.Frontend or TechnicalArea.Api or TechnicalArea.Performance))
            return new("Configure the target application", TargetEnvironmentsRoute, "Runtime checks need a Target Environment; none is active.");
        if (inScope.FirstOrDefault(a => Runtime(a) is AreaRuntime.Failed or AreaRuntime.Blocked) is { } failed)
            return new($"Investigate {Title(failed.Area)}", $"{VerifyRoute}?area={Slug(failed.Area)}",
                $"The latest {Title(failed.Area)} result is {failed.Latest!.Verdict.ToLowerInvariant()} ({failed.Latest.Where}).");
        if (inScope.FirstOrDefault(a => Configuration(a) == AreaConfiguration.NeedsConfiguration) is { } config)
            return new($"Configure {Title(config.Area)}", $"{ConfigureRoute}?area={Slug(config.Area)}",
                config.ConfigurationGaps.FirstOrDefault() ?? config.Applicability?.Action ?? config.Applicability?.Reason ?? "This area needs configuration before it can be checked.");
        if (inScope.FirstOrDefault(a => SourceBacked(a) && a.Runs.Count == 0) is { } notRun)
            return new($"Verify {Title(notRun.Area)}", $"{VerifyRoute}?area={Slug(notRun.Area)}", $"{Title(notRun.Area)} applies to this project and has no recorded run.");
        if (inScope.FirstOrDefault(a => a.Latest?.Stale is not null) is { } stale)
            return new($"Re-check {Title(stale.Area)}", $"{VerifyRoute}?area={Slug(stale.Area)}", stale.Latest!.Stale!);
        return new("Review discovered technical areas", AssessRoute, inScope.Count == 0
            ? "No technical area is supported by this project's evidence yet; see what was discovered and what is missing."
            : "Every applicable area has a recorded result; review the evidence and the results.");
    }

    public static IReadOnlyList<GuidedStep> Steps(Facts f)
    {
        if (f.ProjectKey is null)
            return [.. Stages.Select(s => new GuidedStep(s.Id, s.Title, GuidedStepState.Waiting, "No project", s.Question + " Select or import a project first.",
                DisabledReason: "Select a project first (Prosjektkilder → Use)."))];
        var inScope = InScope(f);
        var applies = inScope.Count;
        var notRead = f.Areas.Count(a => a.Applicability is null);
        var assess = new GuidedStep("assess", "Discover & assess", applies > 0 ? GuidedStepState.Done : GuidedStepState.Current,
            applies == 0 ? "No area supported yet" : $"{applies} of {Areas.Count} areas in scope",
            "Which technical areas apply to this project, from its analysed source, contracts, declared journeys and flows.",
            Evidence: string.Join(" · ", new[] { f.SnapshotBasis, notRead > 0 ? $"{notRead} area{(notRead == 1 ? "" : "s")} not read" : null }.Where(x => x is not null)),
            ActionLabel: "Open", Href: AssessRoute);
        var needsConfig = inScope.Count(a => Configuration(a) == AreaConfiguration.NeedsConfiguration) + (f.TargetName is null ? 1 : 0);
        var configure = new GuidedStep("configure", "Configure & prepare",
            applies == 0 ? GuidedStepState.Waiting : needsConfig > 0 ? GuidedStepState.Current : GuidedStepState.Done,
            f.TargetName is null ? "No target application" : needsConfig == 0 ? "Configured" : $"{needsConfig} need configuration",
            "Target application, authentication, integrations, scenarios, flows and Test Data the checks need — in the specialist modules that own them.",
            Evidence: f.TargetName is null ? null : $"Target: {f.TargetName}", ActionLabel: "Open", Href: ConfigureRoute);
        var runs = inScope.Count(a => a.Runs.Count > 0);
        var attention = inScope.Count(a => Runtime(a) is AreaRuntime.Failed or AreaRuntime.Blocked or AreaRuntime.Incomplete or AreaRuntime.ReviewRequired || a.Latest?.Stale is not null);
        var verify = new GuidedStep("verify", "Verify & investigate",
            applies == 0 ? GuidedStepState.Waiting : attention > 0 || (runs < applies && needsConfig == 0) ? GuidedStepState.Current : runs == applies ? GuidedStepState.Done : GuidedStepState.Waiting,
            runs == 0 ? "Nothing run yet" : $"{runs} of {applies} with results" + (attention > 0 ? $" · {attention} need attention" : ""),
            "Recorded runtime results per area, with their environment, time and identity, kept apart from static review.",
            ActionLabel: "Open", Href: VerifyRoute);
        return [assess, configure, verify];
    }
}
