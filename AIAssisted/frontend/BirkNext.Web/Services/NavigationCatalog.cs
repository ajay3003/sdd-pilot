using BirkNext.Applicability;
using BirkNext.Technology;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;

namespace BirkNext.Web.Services;

// ── Sidebar navigation model ─────────────────────────────────────────────────────────────────────────────────────────
//
// The sidebar answers "where can I go?". Each row is [icon] [label] [status]; the status is a short applicability summary
// from the shared ApplicabilityEvaluator (via ProjectApplicabilityState) — never a review result and never a copy of the
// Technology Coverage page. Feature Visibility (System Settings) decides which rows exist; collapsing a section is UI
// state only and never hides a feature.

/// <summary>One navigation row. <paramref name="ReviewId"/> links the row to its <see cref="ReviewCatalog"/> applicability.</summary>
public sealed record NavItem(
    string Route,
    string Label,
    string Icon,
    Func<FeatureVisibilityService, bool> Visible,
    NavLinkMatch Match = NavLinkMatch.All,
    string? ReviewId = null,
    string? Hint = null,
    string? ProviderWhenApplicable = null,
    string? FeatureId = null,
    bool OptionalByDefault = false,
    bool WrapLabel = false,
    string[]? Aliases = null)
{
    /// <summary>Earlier names and common words the sidebar search also finds (e.g. "Implementation Review" → Task Alignment Review).</summary>
    public IReadOnlyList<string> SearchTerms => [Label, .. Aliases ?? [], .. Hint is null ? Array.Empty<string>() : [Hint]];

    /// <summary>Tooltip for the row: the full label (it may be truncated) plus a short purpose where the label alone is ambiguous.</summary>
    public string Title => Hint is null ? Label : $"{Label}: {Hint}";

    /// <summary>A deep link (a route with a query, e.g. a System Settings section): current only on that page with that exact query.</summary>
    public bool IsDeepLink => Route.Contains('?');

    /// <summary>Current for a base-relative location including its query: a deep link needs its exact query; a page row is current
    /// on its path unless a deep link in the catalog claims the location (then that shortcut is the one current row).</summary>
    public bool IsCurrentLocation(string relativeLocation)
    {
        var (path, query) = NavigationCatalog.Split(relativeLocation);
        if (IsDeepLink)
        {
            var (routePath, routeQuery) = NavigationCatalog.Split(Route);
            return path.Equals(routePath, StringComparison.OrdinalIgnoreCase) && NavigationCatalog.SameQuery(query, routeQuery);
        }
        return IsCurrent(path) && !NavigationCatalog.Sections.SelectMany(s => s.Items).Any(i => i.IsDeepLink && i.IsCurrentLocation(relativeLocation));
    }

    public bool IsCurrent(string relativePath) =>
        IsDeepLink ? false
        : Match == NavLinkMatch.All
            ? string.Equals(relativePath, Route, StringComparison.OrdinalIgnoreCase)
            : relativePath.Equals(Route, StringComparison.OrdinalIgnoreCase) || relativePath.StartsWith(Route + "/", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A sidebar section. It is shown when at least one of its rows is visible. <paramref name="Icon"/> stands for the group in the
/// collapsed (icon-only) sidebar; it comes from the same icon set as the rows.</summary>
public sealed record NavSection(string Id, string Label, IReadOnlyList<NavItem> Items, string Icon = "nav-icon-dashboard");

/// <summary>Sibling pages shown as tabs of one workspace (see <see cref="NavigationCatalog.SharedWorkspaces"/>).</summary>
public sealed record SharedWorkspace(string Id, string Label, IReadOnlyList<string> Routes);

public static class NavigationCatalog
{
    private static bool Always(FeatureVisibilityService _) => true;

    /// <summary>Route of the Target Environments section of System Settings. The sidebar row is a deep link, not a second page.</summary>
    public const string TargetEnvironmentsRoute = "admin/system-settings?section=target-environments";

    /// <summary>The catalog of every module (the "All modules" row every workspace keeps): searchable, grouped, from this registry only.</summary>
    public const string AllModulesRoute = "all-modules";
    /// <summary>2026-12-14: Verktøy → Resilience.</summary>
    public const string ResilienceRoute = "resilience-review";

    /// <summary>System Understanding's "What to test" tab (scenario candidates with preconditions, test data, expected outcome and observable evidence,
    /// each with its review state). A deep link, not a catalog row and no longer a sidebar shortcut: the System Understanding row leads to it, and
    /// scenarios are prepared in Test Plan Suggestions.</summary>
    public const string TestScenariosRoute = "system-understanding?tab=tests";

    /// <summary>Canonical route of Generated Documentation Health (project analysis). The former System Settings section redirects here.</summary>
    public const string GeneratedDocumentationHealthRoute = "generated-documentation-health";
    /// <summary>Structured, read-only browsing of an import's generated (implementation-derived) documentation.</summary>
    public const string GeneratedDocumentationExplorerRoute = "generated-documentation-explorer";

    /// <summary>
    /// Sections (groups) in the order of the delivery conversation: the workspace (current project and its inputs), delivery management,
    /// specifications and planning, traceability and impact, source and architecture, quality and testing, project extensions, help and
    /// settings. A section shows when at least one of its rows is visible; Feature Visibility decides rows. Section IDs are stable
    /// identities, never display text (they predate the current labels). Routes never change with the grouping.
    /// </summary>
    public static IReadOnlyList<NavSection> Sections { get; } =
    [
        // WORKSPACE: where the current project comes from. Project Sources is the primary path (one ZIP → project artifacts + source snapshot);
        // Demo Projects are optional examples; Target Environments is runtime configuration of the deployed system.
        new("getting-started", "Workspace",
        [
            new("dashboard", "Project Dashboard", "nav-icon-dashboard", f => f.Dashboard, NavLinkMatch.Prefix,
                Hint: "the project homepage: status, what needs attention, review decisions and where to go next",
                Aliases: ["Dashboard", "Project Quality", "Project Quality Dashboard", "Recommended Workflow", "Getting Started", "Review decisions", "Release Readiness", "Release decision"]),
            new(AllModulesRoute, "All modules", "nav-icon-sample-projects", Always,
                Hint: "every module of BirkNext, searchable and grouped by area — whatever workspace is selected", Aliases: ["Module catalog", "All features", "Find a module"]),
            new("system-understanding", "System Understanding", "nav-icon-system-understanding", f => f.RecommendedWorkflow,
                Hint: "how the system under test works: flow, step by step, data and contracts, rules and what to test", Aliases: ["Systemforståelse", "System guide"]),
            new("project-import", "Prosjektkilder", "nav-icon-import", f => f.SampleProjects || f.SourceAnalysis,
                Hint: "primary input: one project ZIP becomes project artifacts and a Source Analysis snapshot", Aliases: ["Project Sources", "Project Inputs", "Upload ZIP", "Importer ZIP"]),
            new("sources", "Source Management", "nav-icon-import", f => f.SampleProjects || f.SourceAnalysis,
                Hint: "imported ZIPs and linked Git repositories: roles, updates, earlier imports", Aliases: ["Git Sources", "Linked repositories"]),
            new("demo-projects", "Demo Projects", "nav-icon-sample-projects", f => f.SampleProjects,
                Hint: "optional built-in example projects", Aliases: ["Sample Projects"]),
            new(TargetEnvironmentsRoute, "Target Environments", "nav-icon-target", f => f.AdminSystemSettings,
                Hint: "runtime configuration of the deployed system, used by runtime reviews (opens System Settings)", FeatureId: "target-environments"),
        ], "nav-icon-dashboard"),
        // DELIVERY MANAGEMENT: for Project Leaders and Scrum Masters — its own projects, snapshots and frozen reports (never current BirkNext state).
        new("delivery-reporting", "Delivery Management",
        [
            // Delivery Snapshots first: importing and choosing the snapshots is what Overview and Reports read (one canonical store).
            new(DeliverySnapshotsRoute, "Delivery Snapshots", "nav-icon-import", Always,
                Hint: "import, inspect and choose the immutable delivery snapshots (baseline and current) that Delivery Overview and Delivery Reports read",
                Aliases: ["Delivery snapshot import", "Import delivery snapshot", "Baseline snapshot", "Current snapshot"]),
            new(DeliveryOverviewRoute, "Delivery Overview", "nav-icon-dashboard", Always,
                Hint: "virtual SDD backlog: features, user stories and acceptance criteria with their delivery status from imported snapshots",
                Aliases: ["SDD backlog", "Backlog", "Delivery status"]),
            new("delivery-reporting", "Delivery Reports", "nav-icon-workflow", Always,
                Hint: "weekly story/feature progress from imported repository snapshots: what changed, attention items, next-week focus",
                Aliases: ["Delivery Reporting", "Weekly report", "Azure DevOps import"]),
        ], "nav-icon-workflow"),
        // SPECIFICATIONS & PLANNING: what the documents say, how good they are, how tasks align and how revisions compare.
        new("document-review", "Specifications & Planning",
        [
            new("specification-explorer", "Specification Explorer", "nav-icon-specification-explorer", f => f.SpecificationExplorer, Aliases: ["Spec Explorer", "Document Review"]),
            new("constitution-explorer", "Constitution Explorer", "nav-icon-constitution", f => f.ConstitutionExplorer),
            // 2026-12-06: the project's DPIAs, DPIA reviews and ROS/risk analyses (risk matrix before/after, findings, open questions).
            new("dpia-explorer", "Privacy Impact Explorer", "nav-icon-constitution", f => f.DpiaExplorer,
                Hint: "the project's DPIAs, DPIA reviews and ROS/risk analyses: risk matrix before and after measures, findings and open questions",
                Aliases: ["Personvernkonsekvensvurdering", "Risk analysis", "ROS", "Privacy"]),
            // 2026-12-06: what changed in the project's documents since the version last reviewed; the explorers only show documents.
            new("change-review", "Change Review", "nav-icon-task-alignment", f => f.ChangeReview,
                Hint: "what changed in the specification, plan, tasks, data model, constitution and DPIA since the reviewed version, and the testplan cases to check",
                Aliases: ["Document changes", "Reimport changes", "Approve changes", "Reviewed baseline"]),
            new("data-model-explorer", "Data Model Explorer", "nav-icon-data-model-explorer", f => f.DataModelExplorer, Aliases: ["Data Models & Schemas"]),
            new("plan-explorer", "Plan Explorer", "nav-icon-plan-explorer", f => f.PlanExplorer, Aliases: ["Plan & Tasks"]),
            new("task-explorer", "Task Explorer", "nav-icon-task-explorer", f => f.TaskExplorer, Aliases: ["Plan & Tasks"]),
            new("quality/document", "Document Quality Review", "nav-icon-qa-auditor", f => f.QualityReview, ReviewId: "quality-review", Aliases: ["QA Auditor", "Quality Review"]),
            // Stable route and visibility key (ImplementationReview); also reachable at /task-alignment-review.
            new("task-alignment", "Task Alignment Review", "nav-icon-task-alignment", f => f.ImplementationReview,
                Hint: "tasks checked against the Specification and Success Criteria; no source code is read", Aliases: ["Implementation Review", "Plan & Tasks"]),
            // Document ↔ document only (authored and generated revisions); it never reads source, so it stays with the documents.
            new("documentation-drift", "Documentation Drift", "nav-icon-spec-drift", f => f.SpecDrift,
                Hint: "compares documents and revisions: authored ↔ authored, generated ↔ generated, authored ↔ generated", Aliases: ["Spec Drift", "Specification Comparison"]),
        ], "nav-icon-task-explorer"),
        // TRACEABILITY & IMPACT: how lifecycle artifacts and tracked delivery changes are linked, and what a change affects.
        new("traceability", "Traceability & Impact",
        [
            new("artifact-traceability", "Requirements Traceability", "nav-icon-artifact-traceability", f => f.ArtifactTraceability, Aliases: ["Artifact Traceability"]),
            // Stable route and visibility key (ImplementationTraceability); also reachable at /change-traceability.
            new("implementation-traceability", "Change Traceability", "nav-icon-task-alignment", f => f.ImplementationTraceability,
                Hint: "Azure DevOps work items → pull requests → commits → changed files (optional)", Aliases: ["Implementation Traceability"]),
            // 2026-12-14: one verdict for «can this user story be closed?» — Change Traceability's second view (its own switch, on by default).
            new(StoryClosurePresentation.Route, "Story Closure Check", "nav-icon-task-alignment", f => f.StoryClosureCheck,
                Hint: "can this user story be closed? implementation in source, pull requests, pipeline runs after merge, tests, vulnerabilities; suggested technical test cases and an Azure DevOps comment",
                Aliases: ["Close user story", "Lukkesjekk", "Closure readiness", "Story closure"], FeatureId: "story-closure"),
            // Cross-cutting impact of requirement and source changes (off by default).
            new("impact-analysis", "Impact Analysis", "nav-icon-impact-analysis", f => f.ImpactAnalysis, Aliases: ["Unified Impact Analysis"]),
            // Shared canonical correlation: one review registry for aliases, capability candidates, contract versions and test VERIFIES links.
            new("correlation-review", "Relationship Review", "nav-icon-traceability", Always,
                Hint: "canonical entities, typed relations and the shared review decisions every module uses", Aliases: ["Correlation Review", "Canonical interpretation", "Aliases"]),
            // Shared snapshot registry: every stored snapshot as metadata, with lineage, current/approved pointers and retention.
            new("snapshots", "Snapshots", "nav-icon-traceability", Always, Hint: "stored snapshots across modules: lineage, current/latest, retention", Aliases: ["Snapshot registry", "Lineage"]),
            new("traceability", "Traceability & Coverage", "nav-icon-traceability", f => f.LegacyTraceabilityNavigationEnabled && f.TraceabilityCoverage, OptionalByDefault: true),
            new("traceability/suggestions", "Traceability Suggestions", "nav-icon-suggestions", f => f.LegacyTraceabilityNavigationEnabled && f.TraceabilitySuggestions, OptionalByDefault: true),
            new("code-traceability", "Code Traceability", "nav-icon-code-trace", f => f.LegacyTraceabilityNavigationEnabled && f.CodeTraceability, OptionalByDefault: true),
        ], "nav-icon-traceability"),
        // SOURCE & ARCHITECTURE: consumers of the source snapshot (SBOM import also feeds Dependency Review; Environment Analysis adds a cloud provider).
        new("source-review", "Source & Architecture",
        [
            new("source-analysis", "Source Analysis", "nav-icon-source-analysis", f => f.SourceAnalysis,
                Hint: "inspect the current source snapshot (from Prosjektkilder or a source-only upload)"),
            new("schema-studio", "Schema Studio", "nav-icon-source-analysis", Always,
                Hint: "inspect, compare and validate XSD schemas from uploaded files or the project source snapshot", Aliases: ["XSD", "Data Models & Schemas"]),
            new(GeneratedDocumentationExplorerRoute, "Generated Documentation Explorer", "nav-icon-source-analysis", f => f.GeneratedDocumentationExplorer,
                Hint: "browse generated (implementation-derived) documentation by module, structured by document type", WrapLabel: true, Aliases: ["Generated Documentation", "Autodoc"]),
            // Runs over the import's Source Analysis snapshot (generated-doc evidence detected there) and checks it against source and
            // authored intent: discovery (Explorer) first, then its health.
            new(GeneratedDocumentationHealthRoute, "Generated Documentation Health", "nav-icon-source-analysis", f => f.GeneratedDocumentationHealth,
                Hint: "generated documentation in the current project: availability, provenance, freshness and consistency", WrapLabel: true, Aliases: ["Generated Documentation"]),
            new("technology-coverage", "Technology Coverage", "nav-icon-source-analysis", Always,
                Hint: "what the source contains and what BirkNext can assess"),
            // The page is the Azure provider of environment analysis; the menu stays generic and names the provider in the status.
            new("azure-environment", "Environment Analysis", "nav-icon-source-analysis", f => f.AzureEnvironmentAnalysis,
                ReviewId: "azure-environment", Hint: "read-only cloud environment inventory (provider: Azure)", ProviderWhenApplicable: "Azure", FeatureId: "environment-analysis",
                Aliases: ["Azure Environment Analysis"]),
            new("ai-change-auditor", "AI Change Review", "nav-icon-ai-auditor", f => f.AiChangeReview, OptionalByDefault: true, Aliases: ["AI Review", "AI Change Auditor"]),
        ], "nav-icon-source-analysis"),
        // Manual Testing: one workspace for the manual tester's journey (understand → plan and prepare → export to Azure DevOps Test Plans, which executes). "Plan & prepare" IS Test Plan Suggestions (same
        // page and route, renamed in the menu; the old name stays searchable), so there is one planning interface, not two.
        new("manual-testing-workspace", "Manual Testing",
        [
            new("manual-testing", "Manual Testing", "nav-icon-workflow", Always, Hint: "test plans of the project (Testplaner): create, open, archive, transfer to Azure DevOps and the next step",
                Aliases: ["Manual tester", "Testing workspace", "Testplaner", "Test plans", "Ny testplan", "Overfør testplan"]),
            new("manual-testing/discover", "Discover & understand", "nav-icon-system-understanding", Always, WrapLabel: true,
                Hint: "what needs testing: requirements, scenario suggestions, existing tests and what needs clarification", Aliases: ["Requirements to test", "What to test"]),
            new("manual-testing/plan", "Plan & prepare", "nav-icon-workflow", Always, WrapLabel: true,
                Hint: "write and review the test cases of the chosen scenarios: steps with expected results, preconditions, test data; ready for review, approve, translate",
                Aliases: ["Planlegg og klargjør", "Test case editor", "Test Cases", "Manual test cases", "Testtilfelle", "Test Plan Suggestions", "Test Plan", "Export", "Eksporter"]),
        ], "nav-icon-workflow"),
        // Technical Testing: one workspace over the existing technical engines (assess → configure → verify). The stages summarise and link to the
        // specialist modules (Frontend/API/Integration Quality Review, Performance Test Review, Critical E2E); they configure and run nothing.
        new("technical-testing-workspace", "Technical Testing",
        [
            new("technical-testing", "Technical Testing", "nav-icon-workflow", Always,
                Hint: "the technical tester's home: which technical areas apply, what they need, what was verified and the next step",
                Aliases: ["Technical tester", "Technical testing workspace"]),
            // 2026-12-06: the same three stages as Manual Testing (the former assess / configure / verify addresses redirect to them).
            new("technical-testing/discover", "Technical discover & understand", "nav-icon-system-understanding", Always, WrapLabel: true,
                Hint: "technical scenarios and coverage per area: what exists, what has an automated test in the source, what is verified",
                Aliases: ["Finn og forstå", "Technical discovery", "What can be tested", "Discover & assess"]),
            new("technical-testing/plan", "Technical plan & prepare", "nav-icon-workflow", Always, WrapLabel: true,
                Hint: "technical test cases of the chosen scenarios, and per area what still needs setting up — target, binding, authentication, Test Data",
                Aliases: ["Planlegg og klargjør", "Technical readiness", "Check prerequisites", "Configure & prepare"]),
            new("technical-testing/plans", "Technical test plans", "nav-icon-task-alignment", Always, WrapLabel: true,
                Hint: "the test plans tagged technical, and the tools' recorded results per area with environment, time and identity",
                Aliases: ["Testplaner", "Technical results", "Investigate failures", "Verify & investigate"]),
        ], "nav-icon-workflow"),
        // 2026-12-14 Headless E2E (own section next to Manual/Technical Testing; design docs/birknext-headless-e2e-design-2026-12-14.md): API tests for
        // approved M2LB business flows, generated into the repository M2lbE2eTests and run by its own pipeline; BirkNext calls no environment.
        new("headless-e2e", "Headless E2E",
        [
            new(HeadlessE2ePresentation.Route, "Oversikt", "nav-icon-dashboard", f => f.HeadlessE2E,
                Hint: "hva som er klart, hva som mangler og siste resultater for de genererte API-testene", Aliases: ["Headless E2E", "E2E API tests", "M2lbE2eTests"]),
            new(HeadlessE2ePresentation.FlowsRoute, "Testflyter", "nav-icon-workflow", f => f.HeadlessE2E,
                Hint: "forretningsflytene BirkNext lager API-tester for (Barneprofil)", Aliases: ["Business flows", "Forretningsflyter", "Barneprofil"]),
            new(HeadlessE2ePresentation.ReviewRoute, "Generer og gjennomgå", "nav-icon-task-alignment", f => f.HeadlessE2E, WrapLabel: true,
                Hint: "lag testene, se endringene og send dem som en gren til M2lbE2eTests", Aliases: ["Generate", "Godkjenn og send", "Pull request"]),
            new(HeadlessE2ePresentation.ResultsRoute, "Resultater", "nav-icon-dashboard", f => f.HeadlessE2E,
                Hint: "importer TRX-filen fra pipelinen og se resultatet per testflyt og steg", Aliases: ["TRX", "Results", "Blokkert"]),
            new(HeadlessE2ePresentation.SetupRoute, "Oppsett", "nav-icon-constitution-compliance", f => f.HeadlessE2E,
                Hint: "repo, målgren, variabelgruppe, testkonto og QA-miljø", Aliases: ["Setup", "Variabelgruppe", "E2E_TEST_PASSWORD"]),
        ], "nav-icon-workflow"),
        // 2026-12-11 (user: «Move Performance Test Review to verktøy section in main menu and it should be visible to technical testers»; later
        // «fix All modules … so that menu items are under correct section (like technical and manual testing view)»): the tools a technical tester
        // runs, in the same order as the Technical Testing sidebar's «Verktøy» group (tt-tools). Each module is in exactly one section.
        new("tools", "Verktøy",
        [
            new("api-quality-review", "API Quality Review", "nav-icon-constitution-compliance", f => f.ApiQualityReview, ReviewId: "api-quality-review", Aliases: ["AQR", "API & Integration Quality", "Contract checks", "Contract Testing", "Contracts",
                // 2026-12-11: the Kode 6/7 page's names find its new home (the Kode 6/7 API testplan in Automated testplans).
                "Kode 6/7", "Kode 6", "Kode 7", "Gradert tilgang", "Security Classification"]),
            new("integration-quality-review", "Integration Quality Review", "nav-icon-constitution-compliance", f => f.IntegrationQualityReview, ReviewId: "integration-quality-review",
                // 2026-12-11: Skolenærvær Testing is a tab of this page (?view=skolenaervaer), so its names still find it.
                Aliases: ["IQR", "API & Integration Quality", "Skolenærvær", "Skolenaervaer", "Skolenærvær Testing"]),
            new("frontend-quality-review", "Frontend Quality Review", "nav-icon-constitution-compliance", f => f.FrontendQualityReview, ReviewId: "frontend-quality-review", Aliases: ["FQR"]),
            new("performance-test-review", "Performance Test Review", "nav-icon-constitution-compliance", Always, ReviewId: "performance-test-review", Aliases: ["PTR", "k6", "Ytelse", "Automated testplans"]),
            // 2026-12-11 (user: «And this should be moved to verktøy»): Pipeline Review — delivery flow and security scanning of the pipeline
            // definitions, with the testplans its checks prove (?view=testplans).
            new("pipeline-review", "Pipeline Review", "nav-icon-task-alignment", Always, ReviewId: "pipeline-review", Aliases: ["Pipelines", "Trivy", "MSDO", "Security scanning", "Sikkerhetsskanning"]),
            // 2026-12-14: Infrastructure Review — the Terraform of the imported project (QA/TT02 only, never production) against the Target
            // Environments: addresses, health probes, HTTPS/TLS, identity and Key Vault access, QA↔TT02 drift, plain secrets; «Infrastruktur røyktest i QA».
            new("infrastructure-review", "Infrastructure Review", "nav-icon-source-analysis", f => f.InfrastructureReview, ReviewId: "infrastructure-review",
                Aliases: ["Terraform", "Infrastruktur", "IaC", "Infrastructure as code", "Key Vault", "Infrastruktur røyktest i QA", "Infrastruktur røyktest"]),
            // 2026-12-14: Gateway Review — the reverse proxy / API gateway (M2LB Proxy, YARP): routes from source, live checks, Proxy røyktest.
            new("gateway-review", "Gateway Review", "nav-icon-task-alignment", f => f.GatewayReview, ReviewId: "gateway-review", Aliases: ["Proxy", "YARP", "API gateway", "Reverse proxy", "Proxy røyktest", "Gateway røyktest", "M2LB Proxy"]),
            // 2026-12-14: Resilience — what happens when a service is slow or down (retries, timeouts, circuit breakers and fallbacks per service,
            // from the HTTP calls, the gateway and messaging). Hidden with Feature Visibility → Resilience.
            new(ResilienceRoute, "Resilience", "nav-icon-source-analysis", f => f.ResilienceReview, WrapLabel: true,
                Hint: "what happens when a service is slow or down: retries, timeouts, circuit breakers and fallbacks per service, and the worst-case wait",
                Aliases: ["Robusthet", "Resilience overview", "Retries", "Timeouts", "Circuit breaker", "Polly", "Http.Resilience", "Dead-letter", "Worst-case wait"]),
            // 2026-12-14: Messaging Review — asynchronous messaging (Wolverine over Azure Service Bus) read from source, checked on a local
            // stand-in only, with the «Meldinger røyktest» testplan (?view=testplans). Feature Visibility «MessagingReview», on by default.
            new("messaging-review", "Messaging Review", "nav-icon-task-alignment", f => f.MessagingReview, ReviewId: "messaging-review",
                Aliases: ["Meldinger", "Wolverine", "Service Bus", "Azure Service Bus", "Dead letter", "Dead-letter queue", "Outbox", "Meldinger røyktest", "Async messaging"]),
            new("dependency-review", "Dependency Review", "nav-icon-constitution-compliance", Always, ReviewId: "dependency-review"),
        ], "nav-icon-constitution-compliance"),
        // Planning → preparation → target-bound runs. Source-only assessments (test inventory, code risk) say where to focus; Test Data
        // is the prerequisite of the runs that need test identities/assets (Performance, Critical E2E; readiness shown in API/Integration);
        // Topology precedes the IQR it reads bindings from; Critical E2E is the end-to-end release check.
        new("quality-testing", "Quality & Testing",
        [
            new("test-coverage-review", "Test Coverage & Overlap Review", "nav-icon-task-alignment", Always),
            new("code-risk-review", "Code Risk Review", "nav-icon-constitution-compliance", Always, ReviewId: "code-risk-review"),
            new("test-data", "Test Data", "nav-icon-task-alignment", Always, Hint: "approved typed test data: values, payloads, files, entity references, data sets, expected results"),
            new("integration-suites", "Integration Test Suites", "nav-icon-task-alignment", Always, WrapLabel: true,
                Hint: "from an analysed source snapshot: contracts, tests, test data, flow, Kode 6/7 scenarios, readiness and what remains before a run",
                Aliases: ["Integration Suites", "Generate Suite", "ATG"]),
            new("execution-results", "Test Execution & Evidence", "nav-icon-task-alignment", Always, Hint: "actual results of every test module: runs, outcomes, request/response, timelines, traceability, retention"),
            new("parquet-viewer", "Parquet Quality Review", "nav-icon-task-alignment", Always, Hint: "validate a Parquet file against its source contract: schema, generated rules, coverage, profile, baseline, evidence",
                Aliases: ["Parquet"]),
            new("integration-topology", "Integration Topology", "nav-icon-source-analysis", Always, Hint: "components, interfaces (REST, GraphQL, messaging, file/storage) and connections with their sources",
                Aliases: ["API & Integration Quality"]),
            // Formerly reachable only from Integration Quality Review and Test Coverage: a module of its own (declared journeys and their revisions).
            new("integration-journeys", "Integration Journeys", "nav-icon-source-analysis", Always, WrapLabel: true,
                Hint: "the integration journeys declared for the project: name, ordered component chain and revision history", Aliases: ["Journeys", "Declared journeys"]),
            new("ui-test-automation", "UI Test Automation", "nav-icon-constitution-compliance", f => f.CriticalE2ERegression, ReviewId: "critical-e2e-regression", Aliases: ["E2E", "Regression", "Critical E2E", "Automation", "UI tests"]),
        ], "nav-icon-constitution-compliance"),
        // 2026-12-11: no PROJECT EXTENSIONS section any more — «Skolenærvær Testing» is Integration Quality Review → Skolenærvær, and «M01 – Gradert
        // tilgang (Kode 6/7)» is the Kode 6/7 API testplan in API Quality Review → Automated testplans (/security-classification-review redirects).
        // HELP & SETTINGS.
        new("admin", "Help & Settings",
        [
            new("user-guide", "User Guide", "nav-icon-user-guide", f => f.UserGuide, Aliases: ["Help"]),
            // 2026-12-13 (user: move Logging into System Settings): no «Logging» row any more (2026-12-11 it was its own row in every view);
            // searching the menu for it finds System Settings, whose Logging section holds it. /logging redirects there.
            // 2026-12-13 (user-approved split): Logging, Live log and the unattended login trace are found by name as SearchShortcuts below.
            new("admin/system-settings", "System Settings", "nav-icon-settings", f => f.AdminSystemSettings,
                Aliases: ["Admin", "Feature Visibility", "Authentication"]),
            new("workspace-transfer", "Backup & Transfer", "nav-icon-import", f => f.AdminSystemSettings,
                Hint: "full backup and isolated restore; export and import projects and integrations (no credentials travel)", Aliases: ["Backup", "Export", "Import package", "Restore"]),
        ], "nav-icon-settings"),
    ];

    /// <summary>
    /// 2026-12-13 (user-approved split of Logging): places inside System Settings that the sidebar search finds by their own name and opens directly
    /// (they are no sidebar rows, not in <see cref="Sections"/>, not counted by Feature Visibility). Logging and Live log follow the Logging switch;
    /// the unattended login trace («Last run», next to its setup) follows System Settings.
    /// </summary>
    public static IReadOnlyList<NavItem> SearchShortcuts { get; } =
    [
        new(LoggingRoutes.LevelsSection(), "Logging", "nav-icon-settings", f => f.AdminSystemSettings && f.Logging,
            Hint: "System Settings › Configuration: log levels and stored logs", Aliases: ["Log levels", "Stored logs", "Log retention"]),
        new(LoggingRoutes.LiveSection(), "Live log", "nav-icon-settings", f => f.AdminSystemSettings && f.Logging,
            Hint: "System Settings › Diagnostics: BirkNext's stored log, newest first", Aliases: ["Log entries", "Live logging"]),
        new(LoggingRoutes.TraceSection(), "Unattended login trace", "nav-icon-settings", f => f.AdminSystemSettings,
            Hint: "Target Environments › Authentication: the last unattended login run's steps and screenshots", Aliases: ["Last run", "Unattended login last run"]),
    ];

    public const string DeliveryOverviewRoute = "delivery-overview";
    public const string DeliverySnapshotsRoute = DeliveryReportingPresentation.SnapshotsRoute;

    /// <summary>
    /// Shared workspaces: sibling pages shown as tabs above each other (links between the existing routes — no route changes). A page
    /// can be in one workspace. Rows stay in the sidebar too; the tabs only make the siblings one click apart.
    /// </summary>
    public static IReadOnlyList<SharedWorkspace> SharedWorkspaces { get; } =
    [
        new("delivery", "Delivery Management", [DeliverySnapshotsRoute, DeliveryOverviewRoute, "delivery-reporting"]),
        new("plan-tasks", "Plan & Tasks", ["plan-explorer", "task-explorer", "task-alignment"]),
        new("data-models-schemas", "Data Models & Schemas", ["data-model-explorer", "schema-studio"]),
        new("api-integration-quality", "API & Integration Quality", ["api-quality-review", "integration-topology", "integration-quality-review"]),
        new("generated-documentation", "Generated Documentation", [GeneratedDocumentationExplorerRoute, GeneratedDocumentationHealthRoute]),
        new("traceability-impact", "Traceability & Impact", ["artifact-traceability", "implementation-traceability", StoryClosurePresentation.Route, "impact-analysis", "correlation-review", "snapshots"]),
    ];

    /// <summary>The visible rows of a shared workspace, in its order (rows hidden by Feature Visibility are left out).</summary>
    public static IReadOnlyList<NavItem> WorkspaceItems(SharedWorkspace workspace, FeatureVisibilityService features) =>
        [.. workspace.Routes.Select(r => Sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Route == r)).OfType<NavItem>().Where(i => i.Visible(features))];

    /// <summary>The shared workspace of a page (base-relative path without query), if any.</summary>
    public static SharedWorkspace? WorkspaceFor(string relativePath) =>
        SharedWorkspaces.FirstOrDefault(w => w.Routes.Any(r => Sections.SelectMany(s => s.Items).FirstOrDefault(i => i.Route == r) is { } item && item.IsCurrent(relativePath)));

    /// <summary>
    /// Sidebar search over every row the person may open (Feature Visibility), whatever the Workspace View: current and earlier names, hints
    /// and the group name. Ranked: label starts with the text, label contains it, then alias/hint/group matches.
    /// </summary>
    public static IReadOnlyList<(NavSection Section, NavItem Item)> Search(string? text, FeatureVisibilityService features) =>
        Rank(text, Sections.SelectMany(s => s.Items.Where(i => i.Visible(features)).Select(i => (s, i))));

    /// <summary>Ranks rows for a search text (label prefix, label, alias, group name, then hint/description). Empty text finds nothing.</summary>
    internal static IReadOnlyList<(NavSection Section, NavItem Item)> Rank(string? text, IEnumerable<(NavSection Section, NavItem Item)> rows)
    {
        var q = (text ?? "").Trim();
        if (q.Length == 0) return [];
        return [.. rows
            .Select(x => (x.Section, x.Item, Rank:
                x.Item.Label.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0
                : x.Item.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ? 1
                : (x.Item.Aliases ?? []).Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase)) ? 2
                : x.Section.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ? 3
                : x.Item.Hint?.Contains(q, StringComparison.OrdinalIgnoreCase) == true ? 4 : -1))
            .Where(x => x.Rank >= 0).OrderBy(x => x.Rank).Select(x => (x.Section, x.Item)).DistinctBy(x => x.Item.Route)];
    }

    /// <summary>The section holding the row for <paramref name="relativePath"/> (base-relative, no query), if any.</summary>
    public static NavSection? SectionFor(string relativePath) =>
        Sections.FirstOrDefault(s => s.Items.Any(i => i.IsCurrent(relativePath)));

    /// <summary>The section holding the current row for a location with its query (a deep link's section wins over its page's).</summary>
    public static NavSection? SectionForLocation(string relativeLocation) =>
        Sections.FirstOrDefault(s => s.Items.Any(i => i.IsCurrentLocation(relativeLocation)));

    /// <summary>Base-relative location with its query (no fragment), for deep-link rows.</summary>
    public static string RelativeLocation(NavigationManager navigation)
    {
        var location = navigation.ToBaseRelativePath(navigation.Uri);
        var hash = location.IndexOf('#');
        return hash >= 0 ? location[..hash] : location;
    }

    internal static (string Path, string Query) Split(string location)
    {
        var q = location.IndexOf('?');
        return q < 0 ? (location.TrimEnd('/'), "") : (location[..q].TrimEnd('/'), location[(q + 1)..]);
    }

    /// <summary>Every parameter of the deep link's query is present with the same value (other parameters may follow).</summary>
    internal static bool SameQuery(string actual, string expected)
    {
        static Dictionary<string, string> Parse(string query) => query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).GroupBy(p => Uri.UnescapeDataString(p[0]), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.Last().ElementAtOrDefault(1) ?? ""), StringComparer.OrdinalIgnoreCase);
        var a = Parse(actual);
        return Parse(expected).All(e => a.TryGetValue(e.Key, out var v) && string.Equals(v, e.Value, StringComparison.OrdinalIgnoreCase));
    }

    public static string RelativePath(NavigationManager navigation)
    {
        var path = navigation.ToBaseRelativePath(navigation.Uri);
        var cut = path.IndexOfAny(['?', '#']);
        return (cut >= 0 ? path[..cut] : path).TrimEnd('/');
    }
}

public enum NavStatusKind { Partial, Setup, NeedsRefresh, NoEvidence, NotApplicable, Unsupported, Extension, Provider, Unavailable }

/// <summary>Compact sidebar status. <see cref="Text"/> is the short badge, <see cref="Spoken"/> its full words for screen readers,
/// <see cref="Tooltip"/> the reason.</summary>
public sealed record NavStatus(NavStatusKind Kind, string Text, string Spoken, string Tooltip);

/// <summary>
/// Sidebar status from the shared applicability evaluation. Precedence is the evaluator's: each review has exactly one
/// <see cref="ApplicabilityStatus"/>, and that status is always shown when it is not Applicable (Partial, N/A, Unsupported,
/// Setup, No evidence stay distinct). Only an Applicable review can show an overlay instead of no badge:
/// "Extension" when the review is provided by an explicitly enabled domain extension, or the provider name when the row
/// names one (Environment Analysis → "Azure"). An Applicable review without an overlay shows nothing.
/// </summary>
public static class NavStatusPresentation
{
    public static NavStatus? For(NavItem item, ReviewApplicability? applicability)
    {
        // Product availability outranks applicability, setup and provider overlays: an unavailable feature never reads as "Setup" or "Azure".
        if (FeatureAvailabilityCatalog.Find(item.FeatureId) is { IsUnavailable: true } unavailable)
            return new(NavStatusKind.Unavailable, "Unavailable", "Feature unavailable", unavailable.Summary);
        if (applicability is null) return null;
        var reason = applicability.Reason;
        if (applicability.Status == ApplicabilityStatus.Applicable)
        {
            if (item.ReviewId is { } id && ReviewCatalog.Find(id)?.DomainExtensionId is not null)
                return new(NavStatusKind.Extension, "Extension", "Project extension enabled",
                    Join("Provided by a project-specific extension enabled for this project.", reason));
            if (item.ProviderWhenApplicable is { } provider)
                return new(NavStatusKind.Provider, provider, $"Provider: {provider}", Join($"Provider: {provider}.", reason));
            return null;
        }

        return applicability.Status switch
        {
            ApplicabilityStatus.PartiallyApplicable => new(NavStatusKind.Partial, "Partial", ScoreSemantics.Label(applicability.Status),
                Join("Partial: the review covers part of the project.", reason)),
            ApplicabilityStatus.NotApplicable => new(NavStatusKind.NotApplicable, "N/A", ScoreSemantics.Label(applicability.Status),
                Join("Not applicable to this project.", reason)),
            ApplicabilityStatus.Unsupported => new(NavStatusKind.Unsupported, "Unsupported", ScoreSemantics.Label(applicability.Status),
                Join("Unsupported technology — a tool limitation, not a project finding.", reason)),
            ApplicabilityStatus.NeedsConfiguration => new(NavStatusKind.Setup, "Setup", ScoreSemantics.Label(applicability.Status),
                Join("Needs configuration before it can run.", reason)),
            ApplicabilityStatus.NeedsRefresh => new(NavStatusKind.NeedsRefresh, "Needs refresh", ScoreSemantics.Label(applicability.Status),
                Join("Applies, but the evidence is outdated: analyze the source again.", reason)),
            _ => new(NavStatusKind.NoEvidence, "No evidence", ScoreSemantics.Label(applicability.Status),
                Join("Not enough evidence yet to decide whether it applies.", reason)),
        };
    }

    private static string Join(string lead, string reason) => string.IsNullOrWhiteSpace(reason) ? lead : $"{lead} {reason}";
}

/// <summary>
/// Navigation emphasis presets. A Workspace View is a navigation preference only — never a security role or permission. It picks the modules
/// a role usually needs, puts their groups first and suggests a starting page (switching never navigates). Modules outside the view are
/// only left out of the sidebar (never appended to it): search lists them under "Outside current view", All Modules lists every module, the
/// person can add one to the view, and their URLs and contextual links always open. Feature Visibility alone decides which modules exist. Independent of the selected
/// project in both directions. Stored as numbers: 4 was "Technical Reviewer" and is now Developer (same source-first focus).
/// </summary>
public enum WorkspaceView { AllModules = 0, ProjectLeader = 1, ScrumMaster = 2, TestLead = 3, Developer = 4, Architect = 5, ManualTesting = 6, TechnicalTester = 7 }

/// <summary>A group of a view that orders its modules by workflow rather than by catalog group (e.g. Manual Testing: set up → understand →
/// requirements → prepare → coverage → follow up). Routes name existing catalog rows (labels and visibility rules stay the catalog's) or one of
/// the group's <paramref name="Links"/>.</summary>
public sealed record WorkspaceViewGroup(string Id, string Label, string Icon, IReadOnlyList<string> Routes, IReadOnlyList<WorkspaceViewLink>? Links = null);

/// <summary>A view shortcut to a part of an existing page (a deep link such as a tab). Not a module and not a catalog row: it exists only in its
/// view, opens the page's own route, and follows the visibility rule of the page it belongs to (<paramref name="PageRoute"/>).</summary>
public sealed record WorkspaceViewLink(string Route, string PageRoute, string Label, string Hint);

/// <param name="FocusSections">Group order: these groups first, the others after in catalog order.</param>
/// <param name="Modules">Routes of the modules in the view (All Modules: every module).</param>
/// <param name="Groups">Optional workflow groups. When set they come first, in this order, and the view's modules are exactly their routes; the
/// catalog groups follow with only the modules not already placed (for the person's additions and Help &amp; Settings).</param>
public sealed record WorkspaceViewDefinition(WorkspaceView View, string Label, string Description, string LandingRoute, IReadOnlyList<string> FocusSections,
    IReadOnlyList<string> Modules, IReadOnlyList<WorkspaceViewGroup>? Groups = null, bool Focused = false)
{
    public bool IsAllModules => View == WorkspaceView.AllModules;

    /// <summary>The module is part of the view's preset (Dashboard, User Guide and System Settings are part of every view).</summary>
    public bool Contains(NavItem item) => IsAllModules || (!Focused && WorkspaceViews.EveryView.Contains(item.Route)) || Modules.Contains(item.Route);

    /// <summary>Where the brand and the start page ("/") lead in this view: its landing page for a focused view, the project dashboard otherwise
    /// (unchanged for the other views).</summary>
    public string HomeRoute => Focused ? LandingRoute : "dashboard";
}

public static class WorkspaceViews
{
    /// <summary>Rows every view keeps: the project overview, the catalog of every module, help and settings. "All modules" in every view means no
    /// module is ever out of reach because of the selected workspace.</summary>
    public static IReadOnlyList<string> EveryView { get; } = ["dashboard", NavigationCatalog.AllModulesRoute, "user-guide", "admin/system-settings"];

    /// <summary>The selector order: the three testing workspaces first (Manual Testing is the default), the other workspaces, All Modules always
    /// last. Only the order changes — the stored ids (<see cref="WorkspaceView"/> numbers) stay, so remembered choices keep their meaning.</summary>
    public static readonly IReadOnlyList<WorkspaceView> SelectorOrder =
    [
        WorkspaceView.ManualTesting, WorkspaceView.TechnicalTester, WorkspaceView.TestLead, WorkspaceView.ProjectLeader, WorkspaceView.ScrumMaster,
        WorkspaceView.Developer, WorkspaceView.Architect, WorkspaceView.AllModules,
    ];

    /// <summary>The view for a person without a valid remembered choice.</summary>
    public const WorkspaceView Default = WorkspaceView.ManualTesting;

    /// <summary>
    /// The eight built-in views, in selector order (<see cref="SelectorOrder"/>). Every view is a navigation and presentation preference over the same
    /// modules and the same facts: never a permission, a feature switch, a project or a source baseline. Ids (<see cref="WorkspaceView"/>, stored as
    /// numbers) are stable; labels may change ("Project Leader" is shown as Project Manager, "Test Lead" as Test Management) without touching saved
    /// preferences. Membership and rationale per module: docs/audits/birknext-workspace-navigation-architecture-redesign.md.
    /// </summary>
    public static IReadOnlyList<WorkspaceViewDefinition> All { get; } = [.. Definitions().OrderBy(v => SelectorOrder.ToList().IndexOf(v.View))];

    /// <summary>2026-12-11: the tools in the Technical Testing sidebar's «Verktøy» order — the same list in All Modules (section «tools») and the
    /// views that show all tools.</summary>
    /// (A property, not a field: <see cref="All"/> is initialised before the fields below it.)
    public static IReadOnlyList<string> ToolRoutes =>
        ["api-quality-review", "integration-quality-review", "frontend-quality-review", "performance-test-review", "pipeline-review", "infrastructure-review", "gateway-review", NavigationCatalog.ResilienceRoute, "messaging-review", "dependency-review"];

    private static IReadOnlyList<WorkspaceViewDefinition> Definitions() =>
    [
        new(WorkspaceView.AllModules, "All Modules", "Every module, grouped by area. Nothing is hidden by a workspace here.", "all-modules", [], []),
        Groups(WorkspaceView.ProjectLeader, "Project Manager", "Monitor project health, risks and delivery readiness.", "dashboard",
        [
            new("pm-status", "Status & next steps", "nav-icon-dashboard", ["dashboard"]),
            new("pm-delivery", "Delivery", "nav-icon-workflow", [NavigationCatalog.DeliverySnapshotsRoute, NavigationCatalog.DeliveryOverviewRoute, "delivery-reporting"]),
            new("pm-release", "Release decision", "nav-icon-traceability", ["ui-test-automation", "snapshots", "correlation-review"]),
            new("pm-context", "Scope & context", "nav-icon-system-understanding", ["system-understanding", "artifact-traceability", "sources", NavigationCatalog.TargetEnvironmentsRoute]),
            new("pm-help", "Help", "nav-icon-user-guide", ["user-guide"]),
        ]),
        Groups(WorkspaceView.ScrumMaster, "Scrum Master", "Track delivery progress, impediments and follow-up.", "delivery-reporting",
        [
            new("sm-progress", "Delivery progress", "nav-icon-workflow", [NavigationCatalog.DeliverySnapshotsRoute, "delivery-reporting", NavigationCatalog.DeliveryOverviewRoute]),
            new("sm-work", "Plans & tasks", "nav-icon-task-explorer", ["specification-explorer", "plan-explorer", "task-explorer", "task-alignment", "implementation-traceability", StoryClosurePresentation.Route]),
            new("sm-follow-up", "Impediments & follow-up", "nav-icon-dashboard", ["dashboard"]),
            new("sm-help", "Help", "nav-icon-user-guide", ["user-guide"]),
        ]),
        Groups(WorkspaceView.TestLead, "Test Management", "Monitor test progress, coverage, risk, readiness and release confidence.", "dashboard",
        [
            new("tl-overview", "Readiness & follow-up", "nav-icon-dashboard", ["dashboard"]),
            new("tl-understand", "System & requirements", "nav-icon-system-understanding", ["system-understanding", "specification-explorer", "quality/document", "documentation-drift"]),
            new("tl-prepare", "Functional test preparation", "nav-icon-workflow", ["manual-testing", "manual-testing/plan", "test-data"]),
            new("tl-coverage", "Coverage & traceability", "nav-icon-artifact-traceability", ["artifact-traceability", "test-coverage-review", "correlation-review"]),
            new("tl-execution", "Execution & regression", "nav-icon-task-alignment", ["ui-test-automation", "execution-results", "integration-suites"]),
            new("tl-technical", "Technical testing", "nav-icon-workflow", ["technical-testing"]),
            // 2026-12-11 (user: «menu items under correct section (like technical and manual testing view)»): the tools in a «Verktøy» group, in the
            // Technical Testing sidebar's order (the test tools; Pipeline and Dependency Review are Developer and Architect tools), and the project
            // extensions in their own group as there.
            new("tl-tools", "Verktøy", "nav-icon-constitution-compliance",
                ["api-quality-review", "integration-quality-review", "frontend-quality-review", "performance-test-review"]),
            // 2026-12-11: no «Prosjektutvidelser» group any more (Kode 6/7 is in API Quality Review, Skolenærvær in Integration Quality Review).
            new("tl-environment", "Environments & setup", "nav-icon-target", [NavigationCatalog.TargetEnvironmentsRoute]),
        ]),
        CreateManualTesting(),
        Groups(WorkspaceView.TechnicalTester, "Technical Testing", "Assess and verify frontends, APIs, contracts, integrations, E2E flows and performance.", "technical-testing",
        [
            // Final sidebar (2026-11-30, approved; 2026-12-01: «Testplaner» removed — one place for the shared test plans, Manual Testing → Testplaner):
            // a FOCUSED view like Manual Testing — exactly the five technical testing pages, then All Modules and System Settings. The specialist modules (FQR, AQR, IQR, Critical E2E, Performance, Schema Studio, Test Data …) and Project Extensions
            // stay registered, enabled and reachable: through All Modules, the contextual links on the pages, search in the other workspaces and URL.
            new("tt-workspace", "Technical Testing", "nav-icon-workflow",
                [TechnicalTestingPresentation.HomeRoute, TechnicalTestingPresentation.DiscoverRoute, TechnicalTestingPresentation.PlanRoute,
                 TechnicalTestingPresentation.PlansRoute],
                [
                    // 2026-12-06: the same three stages as Manual Testing — Finn og forstå, Planlegg og klargjør, Testplaner — on the same pages in technical mode.
                    new(TechnicalTestingPresentation.HomeRoute, TechnicalTestingPresentation.HomeRoute, "Teknisk testoversikt", "technical scenarios, API operations, prepared and executed tests"),
                    new(TechnicalTestingPresentation.DiscoverRoute, TechnicalTestingPresentation.DiscoverRoute, "Finn og forstå", "technical scenarios, coverage per area and what is verified"),
                    new(TechnicalTestingPresentation.PlanRoute, TechnicalTestingPresentation.PlanRoute, "Planlegg og klargjør", "technical test cases, and what each area needs before it can be tested"),
                    // The plans tagged Teknisk (or Manuell og teknisk), with the tools' recorded results per area.
                    new(TechnicalTestingPresentation.PlansRoute, TechnicalTestingPresentation.PlansRoute, "Testplaner", "the test plans tagged technical and the tools' results"),
                    // 2026-12-06: Integrasjonstesting retired — integrations are in each stage's Integrations area and IQR under Verktøy.
                ]),
            // 2026-12-04: the tools technical testing is done with, visible (before: only through contextual links and All Modules, so API Quality
            // Review was almost hidden).
            new("tt-tools", "Verktøy", "nav-icon-constitution-compliance",
                // 2026-12-08 (user): Dependency Review is one of the tools too (last; still in Developer and Architect).
                ToolRoutes),
            // 2026-12-14: Headless E2E — generated API tests for approved business flows (M2lbE2eTests), its own group like its own menu section.
            new("tt-headless-e2e", "Headless E2E", "nav-icon-workflow",
                [HeadlessE2ePresentation.Route, HeadlessE2ePresentation.FlowsRoute, HeadlessE2ePresentation.ReviewRoute, HeadlessE2ePresentation.ResultsRoute, HeadlessE2ePresentation.SetupRoute]),
            // 2026-12-11: no «Prosjektutvidelser» group any more — the Kode 6/7 checks are the Kode 6/7 API testplan in API Quality Review →
            // Automated testplans, and the Skolenærvær test pack is a tab of Integration Quality Review (both under Verktøy).
            new("tt-common", "Felles", "nav-icon-settings", [NavigationCatalog.AllModulesRoute, "admin/system-settings"]),
        ], focused: true),
        Groups(WorkspaceView.Developer, "Developer", "Review implementation, source changes and code quality.", "source-analysis",
        [
            new("dev-source", "Source", "nav-icon-source-analysis", ["sources", "source-analysis", "project-import", "demo-projects"]),
            new("dev-work", "Specifications & tasks", "nav-icon-task-explorer", ["specification-explorer", "task-explorer", "task-alignment", "implementation-traceability", StoryClosurePresentation.Route]),
            new("dev-quality", "Code quality", "nav-icon-constitution-compliance", ["code-risk-review", "technology-coverage", "schema-studio", NavigationCatalog.GeneratedDocumentationHealthRoute]),
            // 2026-12-11: the tools a developer uses, as a «Verktøy» group in the Technical Testing sidebar's order.
            new("dev-tools", "Verktøy", "nav-icon-task-alignment", ["api-quality-review", "pipeline-review", "infrastructure-review", "gateway-review", NavigationCatalog.ResilienceRoute, "messaging-review", "dependency-review"]),
            new("dev-impact", "Change impact & tests", "nav-icon-impact-analysis", ["impact-analysis", "execution-results"]),
            new("dev-follow-up", "Follow-up", "nav-icon-dashboard", ["dashboard", "user-guide"]),
        ]),
        Groups(WorkspaceView.Architect, "Architect", "Explore architecture, dependencies and integration boundaries.", "system-understanding",
        [
            new("arch-system", "System & integrations", "nav-icon-system-understanding", ["system-understanding", "integration-topology"]),
            new("arch-source", "Source & structure", "nav-icon-source-analysis",
                ["sources", "source-analysis", "technology-coverage", NavigationCatalog.GeneratedDocumentationExplorerRoute, NavigationCatalog.GeneratedDocumentationHealthRoute]),
            new("arch-data", "Data models & schemas", "nav-icon-data-model-explorer", ["data-model-explorer", "schema-studio"]),
            // 2026-12-11: the tools an architect uses, as a «Verktøy» group in the Technical Testing sidebar's order.
            new("arch-tools", "Verktøy", "nav-icon-constitution-compliance", ["api-quality-review", "integration-quality-review", "infrastructure-review", "gateway-review", NavigationCatalog.ResilienceRoute, "dependency-review"]),
            new("arch-governance", "Governance & environments", "nav-icon-constitution", ["constitution-explorer", "dpia-explorer", "change-review", "artifact-traceability", "snapshots", "azure-environment"]),
            new("arch-follow-up", "Follow-up", "nav-icon-dashboard", ["dashboard", "user-guide"]),
        ]),
    ];

    /// <summary>The built-in Manual Testing view (see <see cref="CreateManualTesting"/>).</summary>
    public static WorkspaceViewDefinition ManualTesting => Of(WorkspaceView.ManualTesting);

    /// <summary>
    /// Manual Testing (V6, 2026-11-26): a FOCUSED view — the sidebar lists exactly the tester's four destinations (the same routes as the step
    /// bar on the Manual Testing pages, <see cref="ManualTestingPresentation"/>) and, at the bottom, All Modules and System Settings (final sidebar
    /// 2026-11-30: the same common rows as Technical Testing). No other group, no every-view rows, no additions and no row for an open page outside
    /// it: other modules stay registered and enabled, open by URL, by the contextual links on the pages and through All Modules. A navigation
    /// preference only: no permission, feature or source baseline changes.
    /// </summary>
    private static WorkspaceViewDefinition CreateManualTesting() => Groups(WorkspaceView.ManualTesting, "Manual Testing",
        "Review requirements, prepare functional tests and test data, run them and record results.", ManualTestingPresentation.HomeRoute,
        [
            new("manual-workspace", "Manual Testing", "nav-icon-workflow",
                [ManualTestingPresentation.HomeRoute, ManualTestingPresentation.DiscoverRoute, ManualTestingPresentation.PlanRoute, ManualTestingPresentation.PlansRoute],
                [
                    new(ManualTestingPresentation.HomeRoute, ManualTestingPresentation.HomeRoute, "Testoversikt", "status, coverage and follow-up of the project's manual testing"),
                    new(ManualTestingPresentation.DiscoverRoute, ManualTestingPresentation.DiscoverRoute, "Finn og forstå", "what needs testing: requirements, scenarios and existing tests"),
                    new(ManualTestingPresentation.PlanRoute, ManualTestingPresentation.PlanRoute, "Planlegg og klargjør", "write and review the test cases of the chosen scenarios"),
                    new(ManualTestingPresentation.PlansRoute, ManualTestingPresentation.HomeRoute, "Testplaner", "the project's test plans: create, open, execute, transfer to Azure DevOps"),
                ]),
            // Final sidebar (2026-11-30, approved): All Modules and System Settings at the bottom of both testing workspaces.
            new("manual-settings", "Felles", "nav-icon-settings", [NavigationCatalog.AllModulesRoute, "admin/system-settings"]),
        ], focused: true);

    private static WorkspaceViewDefinition Groups(WorkspaceView view, string label, string description, string landing, IReadOnlyList<WorkspaceViewGroup> groups,
        bool focused = false) =>
        new(view, label, description, landing, [], [.. groups.SelectMany(g => g.Routes)], groups, focused);

    public static WorkspaceViewDefinition Of(WorkspaceView view) => All.FirstOrDefault(v => v.View == view) ?? All[0];

    /// <summary>
    /// The sections in the view's order. A view with workflow groups: those groups first (rows in the group's order, built from the catalog's own
    /// rows), then the catalog groups holding only the modules not placed yet. Otherwise: focus groups first, then the others in catalog order.
    /// Every catalog module appears exactly once; nothing is removed.
    /// </summary>
    public static IReadOnlyList<NavSection> Ordered(WorkspaceView view) => OrderedCache.GetOrAdd(view, Build);

    // The catalog and the view definitions are static, so each view's order is computed once (rows keep their identity across renders).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<WorkspaceView, IReadOnlyList<NavSection>> OrderedCache = new();

    private static IReadOnlyList<NavSection> Build(WorkspaceView view)
    {
        var definition = Of(view);
        if (definition.Groups is { Count: > 0 } groups)
        {
            var items = NavigationCatalog.Sections.SelectMany(s => s.Items).ToDictionary(i => i.Route, StringComparer.OrdinalIgnoreCase);
            var placed = groups.SelectMany(g => g.Routes).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // A view link (its own label, or another route of a page) wins over the catalog row of the same route.
            NavItem? Row(WorkspaceViewGroup g, string route) =>
                g.Links?.FirstOrDefault(l => string.Equals(l.Route, route, StringComparison.OrdinalIgnoreCase)) is { } link && items.TryGetValue(link.PageRoute, out var page)
                    ? Shortcut(view, link, page) : items.TryGetValue(route, out var item) ? item : null;
            IReadOnlyList<NavSection> own = [.. groups.Select(g => new NavSection(g.Id, g.Label, [.. g.Routes.Select(r => Row(g, r)).OfType<NavItem>()], g.Icon))];
            if (definition.Focused) return own;
            return [.. own,
                .. NavigationCatalog.Sections.Select(s => s with { Items = [.. s.Items.Where(i => !placed.Contains(i.Route))] }).Where(s => s.Items.Count > 0)];
        }
        var focus = definition.FocusSections;
        return [.. NavigationCatalog.Sections.Where(s => focus.Contains(s.Id)).OrderBy(s => focus.ToList().IndexOf(s.Id)), .. NavigationCatalog.Sections.Where(s => !focus.Contains(s.Id))];
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, NavItem> Shortcuts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The row of a view shortcut: the page's own row with the shortcut's route, label and hint (one cached instance per shortcut, so a
    /// row keeps its identity across renders). No review status of its own.</summary>
    private static NavItem Shortcut(WorkspaceView view, WorkspaceViewLink link, NavItem page) =>
        Shortcuts.GetOrAdd($"{view}|{link.Route}", _ => page with { Route = link.Route, Label = link.Label, Hint = link.Hint, ReviewId = null, Aliases = null, Match = Microsoft.AspNetCore.Components.Routing.NavLinkMatch.All });

    /// <summary>Whether the row is the current one in this view: a deep link (catalog or view shortcut) that matches claims the location, so its
    /// page row is not current at the same time.</summary>
    public static bool IsCurrent(WorkspaceView view, NavItem item, string relativeLocation) =>
        item.IsCurrentLocation(relativeLocation)
        && (item.IsDeepLink || !Ordered(view).SelectMany(s => s.Items).Any(i => i.IsDeepLink && !ReferenceEquals(i, item) && i.IsCurrentLocation(relativeLocation)));

    /// <summary>The section of the view that holds the current location (deep link first), so that group is expanded.</summary>
    public static NavSection? SectionForLocation(WorkspaceView view, string relativeLocation) =>
        Ordered(view).FirstOrDefault(s => s.Items.Any(i => i.IsCurrentLocation(relativeLocation)));

    /// <summary>
    /// Workspace switch (2026-12-01, product decision): switching the workspace in the sidebar opens that workspace's designated start page
    /// (<see cref="WorkspaceViewDefinition.LandingRoute"/>: Manual Testing → Testoversikt, Technical Testing → Teknisk testoversikt, Scrum Master →
    /// Delivery Reports, Developer → Source Analysis, Architect → System Understanding, Project Manager and Test Management → Project Dashboard,
    /// All Modules → All modules), so the page and the sidebar never belong to different workspaces. A start page turned off in Feature Visibility
    /// is never opened: then the Project Dashboard, else All modules (which lists every module and is never turned off).
    /// </summary>
    public static string StartRoute(WorkspaceView view, FeatureVisibilityService features)
    {
        var items = NavigationCatalog.Sections.SelectMany(s => s.Items).ToList();
        bool Open(string route) => items.FirstOrDefault(i => string.Equals(i.Route, route, StringComparison.OrdinalIgnoreCase)) is not { } item || item.Visible(features);
        foreach (var route in new[] { Of(view).LandingRoute, "dashboard" })
            if (Open(route)) return route;
        return NavigationCatalog.AllModulesRoute;
    }

    /// <summary>The focused views (not All Modules) whose preset holds the module, for the "Outside current view" search results.</summary>
    public static IReadOnlyList<WorkspaceViewDefinition> Holding(NavItem item) =>
        [.. All.Where(v => !v.IsAllModules && !WorkspaceViews.EveryView.Contains(item.Route) && v.Modules.Contains(item.Route))];
}

/// <summary>Why a module is or is not a sidebar row in the current Workspace View.</summary>
public enum ModuleReach
{
    /// <summary>A row of the current view.</summary>
    InView,
    /// <summary>Outside the view's preset, added to the view by the person.</summary>
    AddedByYou,
    /// <summary>Outside the view: not a row (search and All Modules find it; its URL and links open). Not a permission.</summary>
    HiddenByWorkspaceView,
    /// <summary>Turned off in System Settings → Feature Visibility: no row in any view.</summary>
    DisabledByFeatureVisibility,
}

/// <summary>One module's navigation state. <see cref="Unavailable"/> is product availability (<see cref="FeatureAvailabilityCatalog"/>): the
/// row stays and says so.</summary>
public sealed record NavModule(NavSection Section, NavItem Item, ModuleReach Reach, bool Unavailable)
{
    public bool Enabled => Reach != ModuleReach.DisabledByFeatureVisibility;
    public bool IsRow => Reach is ModuleReach.InView or ModuleReach.AddedByYou;
}

public enum NavSearchBucket { CurrentWorkspace, OtherWorkspaces, Disabled }

public sealed record NavSearchResult(NavModule Module, NavSearchBucket Bucket, IReadOnlyList<WorkspaceViewDefinition> OtherViews)
{
    public NavSection Section => Module.Section;
    public NavItem Item => Module.Item;
}

/// <summary>
/// The one resolution model of the sidebar, in precedence order: (1) authorization — BirkNext has no per-module authorization (every person
/// who can open BirkNext may open every module), so nothing resolves to access denied; (2) Feature Visibility (System Settings) — a disabled
/// module is no row anywhere and search marks it disabled; (3) Workspace View presentation — a module outside the view is no row; (4) the
/// person's own additions to the view. Product availability (<see cref="FeatureAvailabilityCatalog"/>) is shown on the row, never hidden.
/// </summary>
public static class NavigationModules
{
    public static NavModule Resolve(NavSection section, NavItem item, FeatureVisibilityService features, NavigationSectionState state)
    {
        var view = WorkspaceViews.Of(state.View);
        var reach = !item.Visible(features) ? ModuleReach.DisabledByFeatureVisibility
            : view.Contains(item) ? ModuleReach.InView
            : !view.Focused && state.IsAdded(item.Route) ? ModuleReach.AddedByYou
            : ModuleReach.HiddenByWorkspaceView;
        return new(section, item, reach, FeatureAvailabilityCatalog.IsUnavailable(item.FeatureId));
    }

    public static IReadOnlyList<NavModule> All(FeatureVisibilityService features, NavigationSectionState state) =>
        [.. NavigationCatalog.Sections.SelectMany(s => s.Items.Select(i => Resolve(s, i, features, state)))];

    /// <summary>The module of the current location (deep link first), if the location is a module at all.</summary>
    public static NavModule? Current(string relativeLocation, FeatureVisibilityService features, NavigationSectionState state) =>
        All(features, state).FirstOrDefault(m => m.Item.IsCurrentLocation(relativeLocation));

    /// <summary>
    /// Workspace-aware search over every module (labels, earlier names, group names, descriptions): rows of the current view first, then
    /// modules of other views (with the views that hold them), then modules turned off in Feature Visibility (marked, not opened).
    /// </summary>
    public static IReadOnlyList<NavSearchResult> Search(string? text, FeatureVisibilityService features, NavigationSectionState state)
    {
        var modules = All(features, state).ToDictionary(m => m.Item.Route);
        // 2026-12-13: System Settings places found by name (Logging, Live log, unattended login trace). Settings are in every view, so a
        // shortcut is in the current workspace unless Feature Visibility hides it.
        if (NavigationCatalog.Sections.FirstOrDefault(s => s.Id == "admin") is { } admin)
            foreach (var shortcut in NavigationCatalog.SearchShortcuts)
                modules.TryAdd(shortcut.Route, new NavModule(admin, shortcut,
                    shortcut.Visible(features) ? ModuleReach.InView : ModuleReach.DisabledByFeatureVisibility, false));
        return [.. NavigationCatalog.Rank(text, modules.Values.Select(m => (m.Section, m.Item)))
            .Select(r => modules[r.Item.Route])
            .Select(m => new NavSearchResult(m, m.Reach switch
            {
                ModuleReach.DisabledByFeatureVisibility => NavSearchBucket.Disabled,
                ModuleReach.HiddenByWorkspaceView => NavSearchBucket.OtherWorkspaces,
                _ => NavSearchBucket.CurrentWorkspace,
            }, m.Reach == ModuleReach.HiddenByWorkspaceView ? WorkspaceViews.Holding(m.Item) : []))
            .OrderBy(r => r.Bucket)];
    }
}

/// <summary>
/// The sidebar's one state manager (navigation preferences only, remembered in this browser — see <see cref="Serialize"/>): the Workspace
/// View; per view, which groups the person collapsed, whether other modules are shown and which modules the person added; and whether the
/// desktop sidebar is collapsed to icons. The mobile drawer is not part of it. Groups start expanded; the current page's group is always
/// expanded. It holds no project state and project selection holds none of it.
/// </summary>
public sealed class NavigationSectionState
{
    public const string PreferencesKey = "birknext.navigation.v1";

    private readonly Dictionary<WorkspaceView, Dictionary<string, bool>> _choices = [];
    private readonly Dictionary<WorkspaceView, HashSet<string>> _added = [];

    /// <summary>The selected workspace; Manual Testing for a person without a valid remembered choice.</summary>
    public WorkspaceView View { get; private set; } = WorkspaceViews.Default;

    /// <summary>The desktop sidebar shows icons only (a preference; independent of the mobile drawer).</summary>
    public bool SidebarCollapsed { get; private set; }

    /// <summary>Remembered preferences were read (or could not be); changes are saved from then on.</summary>
    public bool IsRestored { get; private set; }

    public event Action? Changed;

    private Dictionary<string, bool> Choices => _choices.TryGetValue(View, out var c) ? c : _choices[View] = new(StringComparer.Ordinal);

    /// <summary>Whether a group is collapsed: the person's remembered choice, else <paramref name="byDefault"/> (the sidebar opens only the view's
    /// first group and the group of the current page; every other group starts closed, so the list stays short).</summary>
    public bool IsCollapsed(string sectionId, bool byDefault = false) => Choices.TryGetValue(sectionId, out var collapsed) ? collapsed : byDefault;

    /// <summary>Opens or closes a group as shown now (<paramref name="shownCollapsed"/>), and remembers the choice.</summary>
    public void Toggle(string sectionId, bool? shownCollapsed = null)
    {
        Choices[sectionId] = !(shownCollapsed ?? IsCollapsed(sectionId));
        Changed?.Invoke();
    }

    public void Expand(string sectionId)
    {
        if (Choices.TryGetValue(sectionId, out var collapsed) && !collapsed) return;
        Choices[sectionId] = false;
        Changed?.Invoke();
    }

    /// <summary>Switches the navigation emphasis. Changes nothing else: not the page, the project, running work or any page state.</summary>
    public void SetView(WorkspaceView view)
    {
        if (View == view || !Enum.IsDefined(view)) return;
        View = view;
        Changed?.Invoke();
    }

    public void SetSidebarCollapsed(bool collapsed)
    {
        if (SidebarCollapsed == collapsed) return;
        SidebarCollapsed = collapsed;
        Changed?.Invoke();
    }

    public bool IsAdded(string route) => _added.TryGetValue(View, out var routes) && routes.Contains(route);

    /// <summary>The person's own addition to the current view (precedence 4: never shows a module Feature Visibility turned off).</summary>
    public void AddToView(string route)
    {
        if (!(_added.TryGetValue(View, out var routes) ? routes : _added[View] = new(StringComparer.Ordinal)).Add(route)) return;
        Changed?.Invoke();
    }

    public void RemoveFromView(string route)
    {
        if (!_added.TryGetValue(View, out var routes) || !routes.Remove(route)) return;
        Changed?.Invoke();
    }

    // ShowOther: the former "Show other modules" choice. Still read (older saved preferences stay valid) but ignored and no longer written: a
    // specialized view never lists modules outside it in the sidebar.
    private sealed record Stored(WorkspaceView View, Dictionary<WorkspaceView, Dictionary<string, bool>> Choices, bool SidebarCollapsed = false,
        WorkspaceView[]? ShowOther = null, Dictionary<WorkspaceView, string[]>? Added = null);

    public string Serialize() => System.Text.Json.JsonSerializer.Serialize(new Stored(View, _choices, SidebarCollapsed, null,
        _added.ToDictionary(a => a.Key, a => a.Value.ToArray())));

    /// <summary>Restores remembered preferences; unreadable or unknown values are ignored (defaults stay). Earlier preferences stay valid:
    /// fields added later default, and the former "TechnicalReviewer" view key reads as Developer.</summary>
    public void Restore(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            json = json.Replace("\"TechnicalReviewer\"", "\"Developer\"", StringComparison.Ordinal);
            if (System.Text.Json.JsonSerializer.Deserialize<Stored>(json) is not { } stored || !Enum.IsDefined(stored.View)) return;
            View = stored.View;
            SidebarCollapsed = stored.SidebarCollapsed;
            _choices.Clear();
            foreach (var (view, choices) in stored.Choices ?? []) if (Enum.IsDefined(view)) _choices[view] = new(choices, StringComparer.Ordinal);
            _added.Clear();
            foreach (var (view, routes) in stored.Added ?? []) if (Enum.IsDefined(view)) _added[view] = new(routes ?? [], StringComparer.Ordinal);
            Changed?.Invoke();
        }
        catch (System.Text.Json.JsonException) { }
    }

    /// <summary>
    /// Reads remembered preferences once, synchronously where the runtime allows (WebAssembly), so the first render already has the right
    /// sidebar width and view — no flash of the default. Storage that is unavailable leaves the defaults; navigation never depends on it.
    /// </summary>
    public void EnsureRestored(IJSRuntime? js)
    {
        if (IsRestored || js is not IJSInProcessRuntime inProcess) return;
        try { Restore(inProcess.Invoke<string?>("localStorage.getItem", PreferencesKey)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        IsRestored = true;
    }

    /// <summary>The asynchronous fallback of <see cref="EnsureRestored"/> for runtimes without synchronous interop.</summary>
    public async Task EnsureRestoredAsync(IJSRuntime? js)
    {
        if (IsRestored || js is null) return;
        try { Restore(await js.InvokeAsync<string?>("localStorage.getItem", PreferencesKey)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        IsRestored = true;
    }

    public async Task SaveAsync(IJSRuntime? js)
    {
        if (!IsRestored || js is null) return;
        try { await js.InvokeVoidAsync("localStorage.setItem", PreferencesKey, Serialize()); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }
}
