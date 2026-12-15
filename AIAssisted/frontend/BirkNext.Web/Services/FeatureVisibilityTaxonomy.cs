namespace BirkNext.Web.Services;

// ── Feature Visibility declarations ─────────────────────────────────────────────────────────────────────────────────────
//
// The sidebar (NavigationCatalog) is the one registry of what a user can navigate to, and the backend's AdminService lists are the one
// registry of configurable switches (FeatureVisibility:* keys). Which entries a switch gates is never written down by hand: it is derived by
// evaluating the sidebar's own visibility rules (FeatureVisibilityInventory). This file only declares what cannot be derived from code:
// switches that intentionally gate no sidebar entry and why, the lifecycle of optional and legacy switches, retired keys, and pages that are
// reached from other pages instead of the sidebar. Declarations are checked against the code at runtime, so a stale one becomes an issue.

/// <summary>Lifecycle of a switch, from the code and the decisions recorded in it (not from whether a route exists).</summary>
public enum FeatureLifecycle
{
    /// <summary>A working page that is part of the normal product.</summary>
    Implemented,
    /// <summary>Working, but off by default because it depends on an optional integration or is not part of the normal workflow.</summary>
    Optional,
    /// <summary>Kept for compatibility; a newer page replaces it.</summary>
    Legacy,
}

/// <summary>What the code cannot say about one switch. <paramref name="MasterSwitch"/>: gates other switches' entries rather than its own.</summary>
public sealed record FeatureDeclaration(string Key, FeatureLifecycle Lifecycle, string Note, string? Successor = null, bool MasterSwitch = false);

/// <summary>A page that is intentionally not a sidebar entry. <paramref name="Of"/> is the sidebar route it belongs to (null for infrastructure).</summary>
public sealed record ContextualRoute(string Template, ContextualRouteKind Kind, string? Of, string Note);

public enum ContextualRouteKind { Alias, Redirect, Contextual, Infrastructure }

/// <summary>A key that was removed from the product; its configuration value is ignored.</summary>
public sealed record RetiredFeature(string Key, string Label, string Now);

public static class FeatureVisibilityTaxonomy
{
    /// <summary>2026-12-04: switches for a part of System Settings, not a sidebar entry (Maintenance). They have their own card in Feature
    /// Visibility and are never reported as «Switch gates nothing». 2026-12-13: Logging too — it shows or hides System Settings → Logging
    /// (no sidebar entry since Logging moved into System Settings); it is listed under «Other switches».</summary>
    public const string MaintenanceKey = "Maintenance";
    public const string LoggingKey = "Logging";
    /// <summary>2026-12-15: GitHub — a provider switch, not a page: it shows the GitHub parts of System Settings and of the tool pages.</summary>
    public const string GitHubKey = "GitHub";
    public static readonly IReadOnlySet<string> SettingsSwitches = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MaintenanceKey, LoggingKey, GitHubKey };

    /// <summary>Switches that are not plain implemented pages. Every other configured switch is <see cref="FeatureLifecycle.Implemented"/>.</summary>
    public static IReadOnlyList<FeatureDeclaration> Declarations { get; } =
    [
        new("ImplementationTraceability", FeatureLifecycle.Optional,
            "Depends on the optional Azure DevOps integration and never counts toward workflow, coverage or readiness, so it is off by default."),
        new("ImpactAnalysis", FeatureLifecycle.Optional, "Off by default. Relationship Review uses the shared canonical relations.",
            Successor: "correlation-review"),
        new("AiChangeReview", FeatureLifecycle.Optional, "Off by default in every shipped configuration."),
        new(GitHubKey, FeatureLifecycle.Optional, "Shows GitHub as a second source-control provider (read-only): System Settings › Source control & work items › GitHub, Delivery Reporting's import from GitHub, Change Traceability with GitHub and Actions runs in Pipeline Review. Off by default; off hides every GitHub part."),
        new(LoggingKey, FeatureLifecycle.Implemented, "Shows System Settings → Logging (log levels, stored logs) and Diagnostics → Live log. On by default. The unattended login's «Last run» trace follows the unattended login setup (Target Environments → Authentication), not this switch."),
        new("LegacyTraceabilityNavigationEnabled", FeatureLifecycle.Legacy,
            "Shows the three legacy traceability entries (Traceability & Coverage, Traceability Suggestions, Code Traceability) when their own switches are on too.",
            Successor: "artifact-traceability", MasterSwitch: true),
        new("TraceabilityCoverage", FeatureLifecycle.Legacy, "Renders the same graph as Requirements Traceability.", Successor: "artifact-traceability"),
        new("TraceabilitySuggestions", FeatureLifecycle.Legacy, "Relationship Review holds the shared review decisions.", Successor: "correlation-review"),
        new("CodeTraceability", FeatureLifecycle.Legacy, "Change Traceability and Source Analysis cover code links.", Successor: "implementation-traceability"),
    ];

    /// <summary>Removed keys. They are not listed by the backend, cannot be saved, and their configuration values are ignored (never enabled).</summary>
    public static IReadOnlyList<RetiredFeature> Retired { get; } =
    [
        // Retired from the configurable catalog in task 13: these switches had no effect (no page or sidebar entry read them).
        new("QaArtifactLibrary", "QA Artifact Library", "No page; the switch had no effect"),
        new("BlazorWasmSecurityReview", "WASM Security Review", "Its separate page was retired; the switch had no effect"),
        new("BlazorWasmPerformanceReview", "WASM Performance Review", "Frontend Quality Review runs the performance checks; the switch had no effect"),
        new("EnableExtractionReview", "Extraction Review", "A mode of a component no page shows; the switch had no effect"),
        new("EnableArchitectureView", "Architecture View", "A mode of a component no page shows; Integration Topology covers architecture; the switch had no effect"),
        new("SpecComparison", "Spec Comparison", "Documentation Drift → Changes (the old /compare links redirect there)"),
        new("SpecificationDeltas", "Specification Deltas", "Documentation Drift"),
        new("TaskDeltas", "Task Deltas", "Task Explorer → Changes (the old /task-deltas link redirects there)"),
    ];

    /// <summary>Pages with no sidebar entry, by design. Every page must be a sidebar entry or listed here (checked by the inventory).</summary>
    public static IReadOnlyList<ContextualRoute> ContextualRoutes { get; } =
    [
        new("", ContextualRouteKind.Redirect, "dashboard", "The start address opens Project Dashboard."),
        new("authentication/{action}", ContextualRouteKind.Infrastructure, null, "Microsoft sign-in callback."),
        new("ai-generated-code-review", ContextualRouteKind.Alias, "code-risk-review", "Earlier address of Code Risk Review."),
        new("change-traceability", ContextualRouteKind.Alias, "implementation-traceability", "Alternative address of Change Traceability."),
        new("quality-review", ContextualRouteKind.Alias, "quality/document", "Earlier address of Document Quality Review."),
        new("sample-projects", ContextualRouteKind.Alias, "demo-projects", "Earlier address of Demo Projects."),
        new("spec-drift", ContextualRouteKind.Alias, "documentation-drift", "Earlier address of Documentation Drift."),
        new("task-alignment-review", ContextualRouteKind.Alias, "task-alignment", "Alternative address of Task Alignment Review."),
        new("traceability-suggestions", ContextualRouteKind.Alias, "traceability/suggestions", "Earlier address of Traceability Suggestions."),
        new("compare", ContextualRouteKind.Redirect, "documentation-drift", "Retired Spec Comparison; redirects to Documentation Drift."),
        new("compare/reviews", ContextualRouteKind.Redirect, "documentation-drift", "Retired list; redirects to Documentation Drift."),
        new("security-classification-review", ContextualRouteKind.Redirect, "api-quality-review", "Former «M01 – Gradert tilgang (Kode 6/7)» page (2026-12-11): redirects to API Quality Review → Automated testplans with the Kode 6/7 API testplan selected."),
        new("headless-e2e/setup", ContextualRouteKind.Redirect, "headless-e2e", "Former Headless E2E «Oppsett» tab (2026-12-14 to 2026-12-15): redirects to Oversikt. The repository is the Git Sources link with the role «Test automation», the pipeline values are in Azure DevOps › Pipelines, the QA environment is the active Target Environment and the test children are in Test Data."),
        new("logging", ContextualRouteKind.Redirect, "admin/system-settings", "Former Logging page (2026-12-11 to 2026-12-13): redirects by ?view= — levels to System Settings → Logging, live to Diagnostics → Live log, trace to the unattended login's «Last run» (Target Environments → Authentication)."),
        new("api-quality-review/contracts", ContextualRouteKind.Redirect, "api-quality-review", "Former Contract Testing page (2026-12-11): redirects to API Quality Review → Contract checks."),
        new("ui-kit", ContextualRouteKind.Contextual, "user-guide", "The UI kit catalogue (2026-12-08), opened from the User Guide's «Shared UI components»."),
        new("compare/reviews/{id}", ContextualRouteKind.Contextual, "documentation-drift", "Detail of one stored comparison review, opened from its list."),
        new("task-deltas", ContextualRouteKind.Redirect, "task-explorer", "Retired Task Deltas; redirects to Task Explorer → Changes."),
        new("getting-started", ContextualRouteKind.Redirect, "dashboard", "Retired Recommended Workflow (2026-11-19); review decisions and workspace actions are on Project Dashboard."),
        new("extensions/skolenaervaer", ContextualRouteKind.Redirect, "integration-quality-review", "Former Skolenærvær Testing page (merged 2026-12-11): redirects to Integration Quality Review → Skolenærvær, keeping its query and fragment."),
        new("manual-testing/plans", ContextualRouteKind.Alias, "manual-testing", "Testplaner (2026-11-25): the third Manual Testing tab — create, open, archive and transfer the project's test plans. Same page as Manual Testing."),
        new("technical-testing/assess", ContextualRouteKind.Redirect, "technical-testing/discover", "Former Technical Testing stage «Discover & assess» (2026-12-06): redirects to Finn og forstå, where the per-area coverage now is."),
        new("technical-testing/configure", ContextualRouteKind.Redirect, "technical-testing/plan", "Former Technical Testing stage «Configure & prepare» (2026-12-06): redirects to Planlegg og klargjør, where the readiness checklist now is."),
        new("technical-testing/verify", ContextualRouteKind.Redirect, "technical-testing", "Former Technical Testing stage «Verify & investigate» (2026-12-06): redirects to Teknisk testoversikt, which shows the tools' results per area (on Testplaner until later the same day)."),
        new("manual-testing/execute", ContextualRouteKind.Redirect, "manual-testing/plan", "Retired Execute & document (2026-11-19); Azure DevOps Test Plans executes manual tests. Redirects to the saved case in Plan & prepare."),
        new("technical-testing/plan-execution", ContextualRouteKind.Contextual, "technical-testing/plans", "Testgjennomføring opened from Technical Testing → Testplaner (2026-12-06): the same page as Manual Testing's, with its links kept in Technical Testing."),
        new("manual-testing/plan-execution", ContextualRouteKind.Contextual, "manual-testing/plan","Testgjennomføring for one test plan (Testplaner v4, 2026-11-26): its scenario occurrences, results and history, opened from the plan in Testplaner."),
        new("technical-testing/developer-review", ContextualRouteKind.Contextual, "technical-testing/plans", "Utviklertestgjennomgang (2026-12-02): a review of the developer tests of the imported source — not a test plan — started from Technical Testing → Testplaner's «Utviklertestgjennomgang» tab (?tab=utviklertester; in Manual Testing 2026-12-03 to 2026-12-06; this route opens one review and sends an address without one to the tab) and from Technical Testing's Planlegg og klargjør «Flere handlinger»."),
        new("manual-testing/developer-review", ContextualRouteKind.Redirect, "technical-testing/plans", "Moved 2026-12-06 to Technical Testing (user): an old link opens the same review there."),
        new("manual-testing/run", ContextualRouteKind.Contextual, "manual-testing/plan", "Testgjennomføring i BirkNext (optional, 2026-11-25; System settings › Manual test execution): one run of a saved case, opened from its case in Plan & prepare."),
        new("technical-testing/advanced", ContextualRouteKind.Contextual, "technical-testing/plan", "Avanserte verktøy opened from Technical Testing → Planlegg og klargjør (2026-12-07): the same advanced plan tools as test-plan-suggestions, under Technical Testing's header."),
        new("test-plan-suggestions", ContextualRouteKind.Contextual, "manual-testing/plan", "Advanced plan tools (2026-11-23): guide-mode plans, variants, JSON snapshots and delivery comparison, opened from Plan & prepare → Avanserte verktøy. Ordinary links redirect to Plan & prepare (or Discover & understand for choosing scenarios)."),
        new("critical-e2e-regression", ContextualRouteKind.Redirect, "ui-test-automation", "Renamed UI Test Automation (2026-12-04): browser-only, test plan driven."),
        new("release-readiness", ContextualRouteKind.Redirect, "dashboard", "Retired Release Readiness (2026-11-19); the release gate stays in UI Test Automation."),
        new("technical-testing/integrations", ContextualRouteKind.Redirect, "technical-testing", "Retired Integrasjonstesting (2026-12-06); Technical Testing's Integration area links to the specialist pages."),
        new("project-scopes", ContextualRouteKind.Redirect, "project-import", "Retired Project Test Setup (2026-11-19); redirects to project selection, or Integration Topology for the systems and connections views."),
        new("quality/source", ContextualRouteKind.Redirect, "source-analysis", "Earlier source quality page; redirects to Source Analysis."),
        new("source-analysis/application-messaging", ContextualRouteKind.Contextual, "source-analysis", "Application messaging detail, opened from Source Analysis."),
        new("integration-journeys/declare", ContextualRouteKind.Contextual, "test-coverage-review",
            "Declare or edit (new revision) a project Integration Journey, opened from Integration Journeys and the Test Coverage journeys tab."),
        new("implementation-review", ContextualRouteKind.Contextual, "task-explorer",
            "Implementation Evidence Review, opened from Task Explorer and requirement evidence."),
    ];

    public static FeatureDeclaration? Declaration(string key) =>
        Declarations.FirstOrDefault(d => d.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public static FeatureLifecycle Lifecycle(string key) => Declaration(key)?.Lifecycle ?? FeatureLifecycle.Implemented;

    public static string LifecycleLabel(FeatureLifecycle lifecycle) => lifecycle switch
    {
        FeatureLifecycle.Optional => "Optional",
        FeatureLifecycle.Legacy => "Legacy",
        _ => "Implemented",
    };
}
