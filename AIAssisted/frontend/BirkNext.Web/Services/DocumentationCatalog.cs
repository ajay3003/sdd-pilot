using System.Reflection;
using System.Text.RegularExpressions;
using BirkNext.Web.Pages;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Services;

/// <summary>Stable documentation identity and the guide anchor that explains a current product capability.</summary>
public sealed record DocumentationFeature(string FeatureId, string DisplayName, string Route, string UserGuideAnchor,
    string Category, bool Required = true, string? ProviderScope = null, string? ExtensionScope = null);
public sealed record DocumentationInventoryItem(string FeatureId, string DisplayName, string Route, string NavigationSection,
    string FeatureCategory, string ApplicableTo, IReadOnlyList<string> CapabilityDependencies, string VisibilityRule,
    bool ProviderSpecific, bool ExtensionSpecific, string? UserGuideSection, bool Documented, string CurrentStatus);
public sealed record DocumentationGuideDetail(string Purpose, string EvidenceAndInputs, string Boundary);
/// <summary>A System Settings menu item. <paramref name="AlwaysShown"/> (2026-12-13, Live log): shown even when «Show Diagnostic Information» hides
/// the rest of its Diagnostics group.</summary>
public sealed record SettingsNavItem(string Id, string Label, bool DeveloperOnly = false, bool AlwaysShown = false);
public sealed record SettingsNavGroup(string Label, IReadOnlyList<SettingsNavItem> Items);
public sealed record SourceAnalysisGroup(string Label, IReadOnlyList<string> Areas);
public sealed record SettingsTargetTab(string Key, string Label);
public sealed record DocumentedSetting(string Name, string Purpose, string Safety);
public sealed record DocumentedTargetTab(string Name, string Purpose);
/// <summary>A routable page that is opened from another page (not from the menu), with a one-line description.</summary>
public sealed record DocumentedPage(string Route, string Purpose);

/// <summary>2026-12-06: marks a retired or legacy address whose page only sends the browser on (NavigateTo); Documentation Health does not count it
/// as a page that needs documentation.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RedirectOnlyPageAttribute : Attribute;

/// <summary>Deterministic documentation metadata and drift checks. IDs are derived from canonical menu routes, never display labels.</summary>
public static class DocumentationCatalog
{
    // Documentation registry is intentionally explicit. A new NavigationCatalog row does not create its own docs entry.
    public static readonly IReadOnlyList<DocumentationFeature> Features = BuildFeatures();
    public static DocumentationGuideDetail DetailFor(string id) => GuideDetails.GetValueOrDefault(id) ??
        new("Open the feature for its project-specific result and current applicability.", "Evidence depends on the feature and selected project context.", "Availability does not prove applicability or a successful assessment.");
    public static IReadOnlyList<DocumentationFeature> CurrentNavigation => NavigationCatalog.Sections.SelectMany(s => s.Items.Select(i => (Section: s, Item: i)))
        .Select(x => new DocumentationFeature(x.Item.FeatureId ?? x.Item.Route.ToLowerInvariant(), x.Item.Label, "/" + x.Item.Route, "", x.Section.Label,
            Required: !x.Item.OptionalByDefault,
            ProviderScope: x.Item.ProviderWhenApplicable, ExtensionScope: x.Item.ReviewId is { } rid ? BirkNext.Technology.ReviewCatalog.Find(rid)?.DomainExtensionId : null)).ToArray();
    public static IReadOnlyList<DocumentationInventoryItem> Inventory => NavigationCatalog.Sections.SelectMany(section => section.Items.Select(item =>
    {
        var id = item.FeatureId ?? item.Route.ToLowerInvariant();
        var doc = Features.FirstOrDefault(f => f.FeatureId.Equals(id, StringComparison.OrdinalIgnoreCase));
        var review = item.ReviewId is { } reviewId ? BirkNext.Technology.ReviewCatalog.Find(reviewId) : null;
        return new DocumentationInventoryItem(id, item.Label, "/" + item.Route, section.Label, section.Label,
            review?.Purpose ?? "Project/workspace feature; applicability depends on available evidence and configuration.",
            review?.Requires.Select(capability => capability.ToString()).ToArray() ?? [],
            "Controlled by the NavigationCatalog visibility rule for this item.", item.ProviderWhenApplicable is not null,
            review?.DomainExtensionId is not null, doc?.UserGuideAnchor, doc is not null,
            review?.DomainExtensionId is not null ? "Extension-scoped" : item.ProviderWhenApplicable is not null ? "Provider-scoped" : "Current feature; project applicability evaluated at runtime");
    })).ToArray();
    /// <summary>The menu group «Show Diagnostic Information» shows or hides (System Settings).</summary>
    public const string DiagnosticsGroup = "Diagnostics";
    /// <summary>2026-12-06 (System Settings audit): groups named for what they hold — before, «Analysis» held Test Planning, Translation and Data
    /// Quality, and Maintenance sat under «Developer».</summary>
    public static readonly IReadOnlyList<SettingsNavGroup> SettingsGroups =
    [new("Configuration", [new("general","General"),new("config-health","Configuration Health"),new("feature-visibility","Feature Visibility"),new("seeded-content","Seeded content"),new("logging","Logging"),new("platform","Azure DevOps (Change Traceability)")]),
     new("Testing", [new("manual-testing","Test Planning"),new("specification-format","Specification format"),new("azure-devops-test-plans","Azure DevOps – Test Plans"),new("data-quality","Data Quality"),new("translation","Translation")]),
     new("Connections & engines", [new("target-environments","Target Environments"),new("git-sources","Git Sources"),new("package-info","Package descriptions"),new("frontend-quality-engines","Frontend Testing Capabilities"),new("performance-test-engines","Performance Test Engines"),new("ai","AI")]),
     new(DiagnosticsGroup, [new("live-log","Live log",AlwaysShown: true),new("environment-diagnostics","Environment Diagnostics"),new("diagnostics","System Diagnostics"),new("project-compatibility","Project Compatibility"),new("content-integrity","Content Integrity"),new("explorer-text-coverage","Explorer Text Coverage"),new("doc-health","Documentation Health"),new("review-context-validation","ReviewContext Validation",true),new("ui-migration","Runtime Diagnostics")]),
     new("Maintenance", [new("maintenance","Maintenance")])];
    public static IReadOnlyList<string> SettingsSections => SettingsGroups.SelectMany(g => g.Items).Select(i => i.Label).ToArray();
    // Documentation inventories intentionally remain independent from the live UI metadata above.
    public static readonly IReadOnlyList<DocumentedSetting> DocumentedSettings =
    [new("General","Platform-wide settings entry point for administrators.","Configuration is not project quality."),new("Configuration Health","Checks platform configuration readiness.","Does not assess a project."),new("Logging","Log levels per area without a restart and the stored log with its retention. The live log is Diagnostics → Live log; the last unattended login run is «Last run» in Target Environments → Authentication.","A diagnostic aid for BirkNext itself; not test evidence."),new("Live log","BirkNext's stored log, newest first, refreshed every 2 seconds; filter by level, area and text; copy or download. Shown even when Show Diagnostic Information hides the other diagnostics.","A diagnostic aid for BirkNext itself; not test evidence; secrets are never logged."),new("Feature Visibility","Controls which navigation capabilities are shown.","Visibility is not support or applicability."),new("Azure DevOps (Change Traceability)","Read-only view of the Azure DevOps organization, project and repositories Change Traceability reads, and whether a personal access token is configured on the host.","The token is set in host configuration and never shown; this section changes nothing."),new("Target Environments","Profiles for target characteristics, authentication, observations and expectations.","Configuration is distinct from verified behavior."),new("Git Sources","Git repositories through the Git installed on this computer: local repositories (a folder, or a bounded folder scan) and Git URLs (https or SSH). Fetch latest into BirkNext-owned storage, choose a branch or an exact commit, and import it through Prosjektkilder. Git Credential Manager or SSH keys sign in; there is no BirkNext sign-in setup.","Read-only: no push, the person's working folders are never changed, and no password, PAT or token is stored or read. Git cannot list an organization's repositories: add each by folder or URL."),new("Test Planning","Testoversikt: which key figures, charts and follow-up panels the Manual Testing dashboard shows (installation-wide switches with defaults).","Only changes what the dashboard shows; never plans, cases or source data, and no plan revision."),new("Specification format","Per application: which specification format BirkNext reads at import — Spec Kit or OpenSpec (openspec/specs as the current baseline; active changes and archive shown separately). Prosjektkilder detects the format and stores it per application; here it is shown with its history and can be corrected. Shows the impact before a change, the module support per format and a read-only OpenSpec reconciliation.","Affects future imports only: snapshots are not reprocessed and plans, cases, approvals and executions are never rewritten; no automatic Spec Kit ↔ OpenSpec mapping."),new("Azure DevOps – Test Plans","The Azure DevOps connection (organization and an encrypted personal access token, shared with Delivery Reporting) and the default destination for manual test cases: organization, project, test plan and test suite, for all projects or one project. A new test plan or test suite can be created here after a review; a create whose answer was lost is listed until it is checked.","Saving a destination is local and creates nothing in Azure DevOps; a plan or suite with the same name is never created twice; only Reset data → Reset everything removes these settings (connections are kept by every reset)."),new("Package descriptions","The local copy of NuGet package descriptions Dependency Review shows (ⓘ next to a package): what it is for, whether its author marked it as replaced, whether a newer version exists, its license in plain words and where the code uses it. nuget.org is built in (no key). Switches: ask nuget.org, update automatically (copies older than N days), what the panel shows; Advanced: registration address (a mirror), timeout, parallel, most packages per update, never-sent name patterns, the name-family rule and the license lists; check connection, update all stored, clear the local copy.","Only package names are sent, only on request or with automatic update on; your own packages (published by reviewed sources, their name family, private patterns) are never sent. No AI. A description is the author's own words and is not verified."),new("Frontend Testing Capabilities","Reports which testing capabilities this installation provides and which review methods use them, in the Diagnostics layout: one headline from the counts with Refresh local capabilities beside it, one group per kind (open only with something to fix), each capability a row with its plain and technical name, Used by, why and the fix; an available capability the active Target Environment has switched off says «Available here · not configured for <target>». How to read, Technical details (the installation switches) and, last and closed, the Developer diagnostic (browser automation diagnostic) are at the bottom.","Host availability does not prove target coverage; nothing here contacts a target unless the developer diagnostic is run."),new("Performance Test Engines","Reports k6, Podman, image, workload and resource-provider readiness.","Capability is not a project test run."),new("AI","Controls optional AI configuration.","AI is not required for core deterministic reviews."),new("Translation","The translator for test-case text in Manual Testing: Azure AI Translator (default, online), a LibreTranslate server (offline; BirkNext can run it locally with Podman) or Anthropic; the From and To languages (default English → Norwegian bokmål); the offline fallback; Test translation.","Text is sent only when a person chooses Translate; the original is never replaced and translating approves nothing. The Azure key is stored encrypted and never shown again."),new("Data Quality","Check that an imported project's numbers and texts are read correctly — nothing is changed. Choose the project (by name; the open project is chosen first), see its specification catalog (revision and import date), tick the checks as cards — Dashboard figures (the Testoversikt numbers match a fresh count of the stored data), Requirement identities (each requirement can be told apart; a dry run, nothing is migrated) and Source and import (the imported texts match the stored source; heavier) — and press Start check. Progress shows in the bar; the result card shows the outcome, a next step, each check as Passed, Failed, Warning, Inconclusive or Not verified with expected and found values and the exact records, and Markdown/JSON downloads. Recent checks lists earlier runs by project name.","Requires the system-configuration permission. Writes nothing to plans, cases, approvals, readiness or results; runs are kept in a bounded diagnostics store (newest 20). The uploaded archive is not retained, so archive-level checks are NOT VERIFIED (SOURCE UNAVAILABLE)."),new("Environment Diagnostics","Admin/developer environment checks.","Diagnostic state is not a project finding."),new("System Diagnostics","Host-level system checks.","Not a project quality score."),new("Project Compatibility","Checks generated artifact/source discovery portability in isolated fixtures.","Does not import a project or change current workspace evidence."),new("Content Integrity","Checks that importing a project ZIP keeps every Markdown file whole — the imported text is the ZIP's text, and the Markdown reader and the file's Explorer read it to the end — through five stages (in the ZIP, imported, same text, read to the end, Explorer read it), in the Diagnostics layout: one headline from the counts with Run check under it, a closed How to read, Real projects (Check the current project for the Explorer documents imported in this browser; the acceptance ZIP row says where to configure one), then one group per source (current project, acceptance ZIP, built-in samples), open only when it has a problem, listing the files that need attention 25 at a time with plain labels, stage icons and closed technical details (sizes, SHA-256 hashes, raw statuses). Changed or not read to the end fails; the same text in other bytes is information; an unclosed code fence and «ZIP not compared» are Passed with limits; a file the import reader skipped is Not checked and makes its source Partly checked, never Partial or a pass.","Changes nothing in the workspace; the current project's documents are read in memory by the local API and not stored, and without a ZIP in the browser their text is not compared with one."),new("Explorer Text Coverage","Checks that every Markdown block of an Explorer document reaches its Explorer page, through five stages (source, parsed, extracted, page model, shown in browser), in the Diagnostics layout: one headline from the counts with Run check under it, a closed How to read, Real projects (Check the current project for the documents imported in this browser; the acceptance ZIP row says where to configure one), then one group per file, open only when it fails, listing the blocks that need attention 25 at a time with plain labels, stage icons and closed technical details. Missing fails; nothing missing with the browser stage unchecked is Passed with limits, never Partial; Not supported and Ignored are information with their reasons.","The browser stage stays «not checked» here: only the Playwright render tests attach browser evidence. The check changes nothing in the workspace; the current project's documents are read in memory by the local API and not stored."),new("Documentation Health","Checks structured documentation and navigation consistency.","Does not use AI or prove prose quality."),new("ReviewContext Validation","Developer validation of shared review context semantics.","Not a review or approval."),new("Runtime Diagnostics","What this browser session holds, which runtime services answer and which analyses ran, with one summary line from the counts; Developer actions (last, collapsed, each confirmed) clear session state.","Diagnostic output is not project quality; the developer actions never touch saved workspaces, the selected project or the database."),new("Seeded content","Everything BirkNext seeded for the open project and the active Target Environment (testplans, Test Data, Prosjektkilder, manual vs technical rules, the Integration catalog template, the Skolenærvær default setup, testplan templates, schema generation profiles, Target Environment profiles), each with when it is seeded, what is missing or edited, Restore missing and Reset to default.","Restore missing never changes an edit; Reset to default changes only what BirkNext seeded and keeps what people added. There are no seeding settings: the rule is fixed."),new("Maintenance","Local maintenance operations, including reset where enabled.","Reset is irreversible; follow the exact scope confirmation.")];
    public static IReadOnlyList<string> DocumentedSettingsSections => DocumentedSettings.Select(s => s.Name).ToArray();
    public static readonly IReadOnlyList<SettingsTargetTab> TargetEnvironmentTabDefinitions =
    [new("general","General"),new("project","Project"),new("target","Target Application"),new("auth","Authentication"),new("endpoint","Endpoint Discovery"),new("browser","Browser Discovery"),new("performance","Performance Thresholds"),new("cwv","Core Web Vitals"),new("features","Frontend Review Engines"),new("validation","Validation"),new("external","Connected Systems"),new("library","Setup Library"),new("integrations","Integration Catalog")];
    public static IReadOnlyList<string> TargetEnvironmentTabs => TargetEnvironmentTabDefinitions.Select(t => t.Label).ToArray();
    public static readonly IReadOnlyList<DocumentedTargetTab> DocumentedTargetTabs =
    [new("General","Identifies the environment profile and its general configuration."),new("Project","Project evidence for the Target Application: which already imported packages provide its evidence roles (application source, documentation, contracts, infrastructure, supporting sources), with required/optional readiness. References only; imports and snapshots keep their owners."),new("Target Application","The application/system this environment represents (its identity, chosen from detected applications or added manually) and its configured or detected runtime characteristics."),new("Authentication","Authentication configuration, its verification state and the verification prerequisites (HTTPS inspection certificate, Local HTTPS Proxy, dedicated Edge browser). Unattended authentication (a test identity signs in, no MFA) is set up on the same tab: Validate unattended login, Validate with a visible window (a comparison that changes no saved validation or mode), «How BirkNext signed in» (browser, window, profile, user agent, which account Entra asked about and where it stopped, who ran it, Entra request and correlation ids to copy) and «Last run» (every trace line and screenshot, open when the run failed; says so when the trace could not be saved). A block at Microsoft Entra ID is named by its cause — MFA registration, MFA prompt, Conditional Access, or «Entra used another sign-in» when it stopped before the test account was used — on the card, in the header pill and on the tool pages. Every tool signs in through one common sign-in engine (Attended, Unattended, Service credential or None; production never; no fallback), described in docs/testing/common-signin-engine-2026-12-14.md. Sign-in per API: Unattended gets a token per API as the test account; Attended opens each API's page, read from the imported source, once; «Refresh status» only re-reads. The header pill takes its state from the same engine and counts the same Sign-in per API rows."),new("Endpoint Discovery","Observed network/API endpoint evidence and API review safety settings."),new("Browser Discovery","Browser Companion session and raw browser evidence."),new("Performance Thresholds","Explicit performance expectations for target-facing reviews."),new("Core Web Vitals","Frontend Core Web Vitals thresholds."),new("Frontend Review Engines","Per-environment frontend engine activation and policy."),new("Validation","Configuration validation findings."),new("Connected Systems","Configure the systems available in this environment: provider instances such as Altinn, REST API, GraphQL, Service Bus, Event Hub, databases and file/SFTP, with provider settings and provenance, Detect, readiness, session secrets and scope-aware setup import/export."),new("Setup Library","Reusable, sanitized environment and system setup packages with immutable versions, dependency manifests and a fail-closed preflight on apply."),new("Integration Catalog","Review how systems are connected, mapped and evidenced: logical producer/consumer integrations, mappings, contracts, source evidence and Integration Quality Review relationships.")];
    public static IReadOnlyList<string> DocumentedTargetEnvironmentTabs => DocumentedTargetTabs.Select(t => t.Name).ToArray();
    public static readonly IReadOnlyList<SourceAnalysisGroup> SourceAnalysisGroups =
    [new("Areas", ["Overview", "Architecture", "Data", "Quality Evidence"]),new("Quality evidence", ["Observability", "Infrastructure", "Configuration", "CI/CD", "Contracts"])];
    public static IReadOnlyList<string> SourceAnalysisDomains => SourceAnalysisGroups.SelectMany(g => g.Areas).ToArray();
    public static readonly IReadOnlyList<string> DocumentedSourceAnalysisDomains =
    ["Overview", "Architecture", "Data", "Quality Evidence", "Observability", "Infrastructure", "Configuration", "CI/CD", "Contracts"];
    /// <summary>2026-12-06 (System Settings leftovers): pages that are not menu items but are opened from other pages. Together with the menu features
    /// above, every routable page is documented; redirect-only pages (<see cref="RedirectOnlyPageAttribute"/>) are not pages to document.</summary>
    public static readonly IReadOnlyList<DocumentedPage> InPagePages =
    [
        new("/ui-kit", "UI kit: the catalogue of BirkNext's shared UI components (buttons, tags, badges, chips, cards, icons, colours), opened from the User Guide (Shared UI components)."),
        new("/test-plan-suggestions", "Test Plan Suggestions: the earlier Plan & prepare page, opened from saved-case links (Azure DevOps transfer, prepared-case traces) to prepare, edit and export test cases."),
        new("/implementation-review", "Implementation Evidence Review: traces documented requirements to plan, tasks, source evidence and tests, and imports test results (TRX); opened from Task Explorer and the gap explorer."),
        new("/integration-journeys/declare", "Declare or edit an integration journey's ordered component chain for the project (each save is a new revision); opened from Integration Journeys."),
        new("/technical-testing/developer-review", "Utviklertestgjennomgang: one developer-test review (?plan=) with review groups, questions and decisions; started from Technical Testing → Testplaner's Utviklertestgjennomgang tab (2026-12-06; the old /manual-testing/developer-review address sends here)."),
        new("/manual-testing/plan-execution", "Testgjennomføring: one test plan's scenario occurrences with their current result and history (also /technical-testing/plan-execution); opened from Testplaner."),
        new("/manual-testing/run", "Gjennomfør og dokumenter: runs a saved test case step by step and records outcomes, evidence references and defects; optional, switched on in Feature Visibility."),
        new("/source-analysis/application-messaging", "Application messaging evidence from Source Analysis (handlers, routes, retry, outbox, telemetry declarations), read-only; opened from Source Analysis."),
        new("/compare/reviews/{Id}", "One saved delta review: its profile, the compared specifications and their differences; opened from a review list."),
        new("/authentication/{Action}", "Sign-in callback (login, logout and their redirects) handled by the authentication library; not a page people open themselves."),
    ];

    private static readonly IReadOnlyDictionary<string, DocumentationGuideDetail> GuideDetails = new Dictionary<string, DocumentationGuideDetail>(StringComparer.OrdinalIgnoreCase)
    {
        ["getting-started"] = new("Shows the three project inputs (documents, source, target) and the next step for them.", "Current workspace documents, the active environment's latest source snapshot, the active Target Environment, review applicability and recorded review state.", "A recommendation is not a required release sequence or approval."),
        ["user-guide"] = new("Reference for current feature ownership and evidence boundaries.", "Product navigation and documented capability metadata.", "Structured health checks cannot prove prose accuracy."),
        ["dashboard"] = new("Aggregates assessed project areas and recent workspace activity.", "Current project and stored review/evidence summaries.", "Unsupported/N/A do not lower quality; coverage differs from quality."),
        ["specification-explorer"] = new("Inspects requirements and specification structure.", "Specification artifact and supported project IDs.", "A requirement or designed test does not prove implementation or execution."),
        ["constitution-explorer"] = new("Presents project rules, principles and standards.", "Constitution artifact.", "Reading rules is not a compliance assessment."),
        ["data-model-explorer"] = new("Inspects declared data entities and relationships.", "Data model artifact.", "Declared schema is not deployed database state."),
        ["plan-explorer"] = new("Presents plan decisions, phases, gates and risks.", "Plan artifact.", "A normalized phase key is not necessarily a unique declaration."),
        ["dpia-explorer"] = new("Shows the DPIA and risk documents of the latest import: a DPIA from its source JSON, DPIA reviews and ROS/risk analyses, with the risk matrix before and after measures, findings and open questions.", "The DPIA source JSON and Markdown documents read at import, and the testplan definitions that verify review findings.", "Shows what the documents say; it does not check the implementation."),
        ["change-review"] = new("Shows what changed in the project's specification, plan, tasks, data model, constitution and DPIA documents since the version last reviewed: changed sections and ids, the testplan cases that use the document, and Accept as reviewed.", "The document revisions of every import of the project, the reviewed versions kept in App_Data (change-review/, dpia/*.reviewed.json) and the testplan definitions.", "Accepting changes nothing in the documents or the testplans; a testplan case keeps its own source-change decision."),
        ["task-explorer"] = new("Presents work items and requirement relationships.", "Tasks artifact and shared graph evidence.", "A task link does not prove code completion."),
        ["project-import"] = new("Imports one project ZIP once: documents become project artifacts and source becomes a Source Analysis snapshot, linked by one import identity.", "One uploaded ZIP, validated once by the Source Analysis archive reader; documents classified by role, source analyzed into the active Target Environment.", "One import is not one evidence model and not a review: artifacts and source keep separate owners, and imported is not approved."),
        ["sources"] = new("Lists the project's source packages: imported ZIPs and linked Git repositories, with roles, last import, update checks and earlier imports that may be the same repository.", "Prosjektkilder import records and Git Sources links (repository URL or local folder) of the active Target Environment.", "A check never imports, a similar earlier ZIP is never merged without the person's decision, and a name alone is never a match."),
        ["demo-projects"] = new("Opens an optional built-in example project: its documents are discovered recursively, classified by artifact role and read through the same workspace as an imported project.", "Installed demo projects (any folder structure and filenames).", "Demo projects are examples; roles are optional and a missing role is not a project failure; opening one does not make every review applicable."),
        ["target-environments"] = new("Shortcut to System Settings › Target Environments: the runtime input (application URL, authentication, endpoints, integrations).", "Target Environment profiles stored for this browser; source snapshots are also kept per environment.", "A configured target enables runtime reviews; it is not a test result and is not needed for document-only work."),
        ["source-analysis"] = new("Creates reusable normalized source evidence.", "Uploaded source archive analyzed into immutable fingerprinted snapshots.", "Source evidence does not prove runtime or deployment behavior."),
        ["generated-documentation-explorer"] = new("Browses an import's generated documentation by module and document type in a structured, read-only view.", "Generated documents captured by the import in Prosjektkilder (content resolved by fingerprint).", "Generated documentation is implementation-derived documentation, not source, runtime or requirement truth; health and freshness belong to Generated Documentation Health."),
        ["schema-studio"] = new("Inspects, compares and validates XSD schemas (package dependencies, constraints, local XML validation) and uses them for test-data and schema workflows.", "XSD files or a bounded ZIP package uploaded by the user, or XSDs loaded from an exact Source Analysis snapshot.", "Each schema keeps its origin (upload or snapshot) as provenance and is not deployed runtime truth; schema validity is not business validity."),
        ["technology-coverage"] = new("Shows detected technology and support by capability dimension.", "Source inventory and analyzer/provider support metadata.", "Unsupported is a tool limitation, not a project quality failure."),
        ["environment-analysis"] = new("Reads environment inventory through an available provider.", "Configured provider; current page uses Azure.", "Provider available/detected does not mean BirkNext is Azure-only or the project uses Azure."),
        ["quality/document"] = new("Reviews quality, governance, readiness and standards documentation coverage in project artifacts.", "Shared project artifact repository and SDD/document evidence.", "Source implementation and runtime behavior are outside this review."),
        ["traceability"] = new("Presents requirements, plans, tasks, implementation and test evidence links.", "Loaded artifacts, CodeLinks, source provenance and optional execution records.", "Designed tests differ from executed tests; links are not runtime verification."),
        ["artifact-traceability"] = new("Analyzes cross-artifact requirement coverage.", "Requirement, plan and task artifacts.", "A link graph is evidence of references, not implementation correctness."),
        ["task-alignment"] = new("Checks each task for a reference that resolves to the Specification and suggests test focus.", "Specification and Task artifact, bound by fingerprint.", "A direct spec link is not coverage; no source code is read, so this is not implementation verification."),
        ["implementation-traceability"] = new("Traces Azure DevOps work items through pull requests, commits and changed files.", "Configured Azure DevOps work-item, pull-request and commit metadata.", "Change provenance shows which code changed for tracked work; it does not prove a requirement is correctly implemented. Without Azure DevOps it shows Not configured — never demo evidence."),
        ["story-closure"] = new("Gives one verdict on whether a user story can be closed: implementation in the imported source, pull requests, pipeline runs after the merge, automated tests, vulnerabilities and dependencies, with suggested technical test cases and a Norwegian comment to copy.", "Azure DevOps work item, pull requests and builds (read-only, a stored connection or the Change Traceability settings), the newest imported source snapshot, Pipeline Review, Dependency Review and imported TRX results.", "Developer-reported results stay «reported», not verified; anything not checked is Not verified or a limit, never green. Nothing is posted to Azure DevOps."),
        ["quality-review"] = new("Reviews project documentation and SDD artifacts through selected quality, governance, documentation-standards and readiness packs.", "Project artifacts in the shared artifact repository; no source snapshot is required.", "Does not assess source implementation or runtime behavior. Standards keyword results describe documentation coverage, not conformance or legal compliance."),
        ["frontend-quality-review"] = new("Interprets frontend quality evidence across configured review domains.", "Target profile, source/configuration and collected browser/runtime evidence.", "Browser evidence is bounded and cannot prove all behavior."),
        ["api-quality-review"] = new("Reviews configured REST/GraphQL API targets and safe query behavior. Without targets it lists the known APIs (API areas, saved calls, earlier sessions, source pages, Gateway Review routes, OpenAPI servers) with their origin; «Add as target» asks first and saves one in the Target Environment.", "Target endpoints, contracts, auth context and thresholds.", "Mutating operations are gated; do not infer write testing. Known APIs never invent hosts and never show production or an unknown environment."),
        ["integration-topology"] = new("Shows an environment's components, each component's interfaces and the connections between them, with the source of every fact.", "Target Environment components, Source Analysis architecture, the integration catalog, application metadata, explicitly discovered OpenAPI documents and this browser's runtime observations.", "Configured is not discovered and discovered is not observed; a resolved interface is not healthy or contract-compatible."),
        ["integration-quality-review"] = new("Reviews configured integrations using available source/runtime evidence; the Skolenærvær tab runs the Skolenærvær test pack (dry run, Rapportmottak, Utdanningsdata, local period lock) with one history.", "Integration registry, selected source snapshots and observed evidence; Connected Systems → Altinn and the Integration Catalog (shown and linked, never edited here).", "Configured is not observed; listed types have unequal support. Pack runs need confirmation and the environment's active-execution trust."),
        ["performance-test-review"] = new("Defines and runs controlled performance workloads and comparisons.", "Scenario, workload, thresholds, engine readiness and selected target.", "Latest run is not baseline automatically; comparisons require comparability."),
        ["delivery-overview"] = new("Shows a virtual SDD backlog of a delivery project: features, user stories, acceptance criteria and tasks with their delivery status.", "The newest frozen weekly report (or, without one, the newest imported snapshot) of a Delivery Reporting project, including its Azure DevOps provenance.", "Planned, In progress, Implemented, Verified, Accepted and Blocked stay separate; Verified and Accepted need explicit evidence and are never inferred from checked tasks."),
        ["delivery-snapshots"] = new("Imports, inspects and chooses the immutable delivery snapshots (baseline and current) of a reporting project.", "Delivery Reporting's own snapshot records (the same store Delivery Overview and Delivery Reports read), imported from a repository ZIP or a read-only Azure DevOps commit.", "A snapshot is evidence of what the repository said at one moment; task checkboxes are progress, not verified delivery. Comparison needs two distinct snapshots."),
        ["delivery-reporting"] = new("Reports weekly story/feature movement, attention items and next-week focus between two imported repository snapshots.", "Delivery Reporting's own reporting projects and snapshots (spec.md and tasks.md of each feature folder), imported as ZIPs into the delivery_reporting schema.", "Task checkboxes are progress, not delivery status; stronger statuses need explicit evidence. It never reads current BirkNext project, target or review state."),
        ["dependency-review"] = new("Reviews supported dependency inventory/SBOM evidence; Build & supply chain shows package versions that differ inside one source, indirect packages from lock files, override references, build settings that hide problems (NoWarn, NuGet audit) and vulnerability ignore files.", "Source Analysis inventory and supported ecosystem/source mode, with committed packages.lock.json files, csproj and Directory.Build/Packages files and ignore files (.vulnerable-packages-ignore, .trivyignore, .snyk, NuGetAuditSuppress).", "Unsupported package ecosystems remain tool limitations. Without a lock file indirect packages are not checked (never «no advisories»); private packages are never looked up publicly; a version difference is not a vulnerability."),
        ["pipeline-review"] = new("Interprets CI/CD definitions and pipeline structure, including which test projects each pipeline runs, builds but does not run, its test opt-ins and whether test results are published.", "CI/CD evidence from the selected Source Analysis snapshot (pipeline definitions, solutions and test projects).", "A definition does not prove execution, success or deployment."),
        ["resilience-review"] = new("Answers «what happens when service X is slow or down?» per service: retries, timeouts, circuit breakers and fallbacks of the HTTP calls between services, the gateway and messaging, the health probes and platform timeouts Terraform states (Infrastructure layer, from Infrastructure Review), a plain sentence per dependency, the worst-case wait per user path and findings (stacked retries, timeout order, no timeout, retried POST, missing circuit breaker).", "HttpClient registrations (Microsoft.Extensions.Http.Resilience, Polly v7/v8, HttpClient.Timeout) and appsettings per environment in the selected Source Analysis snapshot; Gateway Review, Messaging Review and Infrastructure Review facts (Terraform: health probes, Front Door/Application Gateway timeouts).", "Configured is not proven at runtime; «not stated in Terraform» is a limit; the standard handler's defaults are not shown; production is never shown; a worst case is given only when every hop is known."),
        ["messaging-review"] = new("Reviews a project's asynchronous messaging (Wolverine over Azure Service Bus): message map, handlers, error policies, outbox and the Terraform match per environment, and checks the declared policies on a local stand-in; seeds «Meldinger røyktest».", "Messaging facts of the selected Source Analysis snapshot (file:line) and Terraform Service Bus declarations; production is never shown.", "Declared in source is not observed at run time; the checks run on a stand-in, never against QA or a real broker. MassTransit, NServiceBus, the Service Bus SDK and Functions triggers are detected, not reviewed."),
        ["gateway-review"] = new("Reviews the reverse proxy / API gateway: routes per environment from source (YARP), findings and changes, live safe checks (sign-in, access, routing, unknown path, correlation, headers, latency) and the seeded Proxy røyktest.", "The gateway project in the imported Source Analysis snapshot (appsettings ReverseProxy and code), API areas and sign-in of the chosen Target Environment, and the latest Frontend Quality Review capture.", "Configured is not deployed; a check covers only safe GET calls and never production. Azure API Management and nginx are detected, not reviewed."),
        ["infrastructure-review"] = new("Reviews the Terraform of the imported project for QA and TT02 against the Target Environments: addresses (Matches / Differs / Missing), health probes, HTTPS/TLS/public access, identity and Key Vault access, QA↔TT02 drift, secrets written as plain values (key name only) and environments on one side only; seeds «Infrastruktur røyktest i QA».", "Infrastructure evidence of the selected Source Analysis snapshot (Terraform resources, variables and access assignments with file:line) and the Target Environments of this browser; production is never shown.", "Declared is not deployed: nothing is called. «Not stated in Terraform» is a limit, never a pass; computed values cannot be compared; a secret's value is never read or shown."),
        ["ui-test-automation"] = new("Runs configured safety-gated critical browser journeys.", "Configured journeys, target and browser/runtime readiness.", "A journey covers only its recorded steps and cannot prove full correctness."),
        ["test-coverage-review"] = new("Shows what is already tested, at which level and boundary, which parts of each system journey are not verified, and where QA may repeat developer tests.", "The current (and optional baseline) Source Analysis snapshot with its per-test facts, architecture journeys, the workspace requirements and acceptance scenarios, imported test results and UI automation flows.", "It never certifies coverage or removes tests: discovered ≠ executed ≠ passed, mocks ≠ real integrations, and no coverage percentage is computed."),
        ["execution-results"] = new("Shows actual execution results across the test modules (contract tests and chains, integration suites and composite E2E runs, integration journeys, browser E2E, performance) with static assessments kept apart; for REST/GraphQL runs each logical call, every physical attempt, the request actually sent and the response actually received, and assertion outcomes.", "A read-only projection over the evidence owners' own stores (Execution Evidence, integration suite links, journey runs, Critical E2E history, performance runs, Parquet evidence, security reviews).", "Opening a result never executes anything; no assertions means Not assessed, never a pass; bodies may be truncated or metadata-only."),
        ["integration-suites"] = new("Generates a draft integration test suite from an analysed source snapshot: imports its contracts into Contract Testing, generates positive and negative tests, drafts synthetic Test Data, maps the flow stages (Skolenærvær pack), reuses the M01 Kode 6/7 review for security scenarios and shows per item whether it can run now, waits for a named prerequisite or needs a domain decision.", "An analysed Source Analysis snapshot (Prosjektkilder or source upload), the Contract Registry, Test Data, the Skolenærvær journey pack, the M01 Security Classification review and Execution Evidence.", "Generation sends nothing; only tests that are ready can be run, and only after explicit authorisation per run. Downstream stages without a per-message correlated observer are never reported as verified; identity fields are never synthesised; Kode 6/7 scenarios need approved synthetic persons."),
        ["parquet-viewer"] = new("Validates a Parquet file against the dataset contract found in an imported Source Analysis snapshot: contract discovery and confirmation, generated rules (contract-derived, schema-derived, approved business rules, own rules), schema compatibility, requirement coverage, exact profile, data grid with typed filters, baseline comparison, execution-run correlation, saved evidence and a quality report.", "A file the tester uploads into a temporary, expiring session (the original file is never changed); dataset contracts retained with Source Analysis snapshots.", "Business rules run only after a test lead approves them; file readable, schema compatible, data valid, business rules verified and end-to-end evidence are separate results; page filters cover only the page; repeated (list/map) columns, ZSTD/LZ4/BROTLI codecs and DELTA encodings are shown but not read; saved evidence never contains row values."),
        ["code-risk-review"] = new("Reviews source code and changes for deterministic implementation risks, evidence gaps and drift.", "The current (and optional baseline) Source Analysis snapshot, its contract/configuration/dependency/test evidence, Dependency Review runs and the workspace requirement graph.", "It never determines who or what wrote the code; no indicators observed does not mean the code is correct."),
        ["test-plan-suggestions"] = new("Discovers test scenarios in the selected project's evidence and prepares reviewable Test Plan, Test Suite and manual Test Case drafts; checks testability, saves immutable snapshots and compares deliveries.", "The project's specification (acceptance scenarios and requirements), source snapshot (UI pages, OpenAPI/GraphQL contracts, xUnit tests), declared integration journeys, a System Understanding guide when one describes the source, and Test Data assets (by permanent id).", "Drafts are proposals: not Azure DevOps records and not executed tests; nothing is written to Azure DevOps."),
        ["all-modules"] = new("Lists every module of BirkNext, grouped by area and searchable, with what the selected workspace means for each one.", "The navigation registry (the same one the sidebar and search use), Feature Visibility and the selected workspace.", "A workspace only orders the sidebar; it never removes access. Modules turned off in Feature Visibility are listed as off."),
        ["integration-journeys"] = new("Lists the integration journeys declared for the project, with their component chain and revision history.", "Journeys declared in Integration Journeys → Declare and test-pack journeys recognised for the project's source.", "A declared journey is design information, not a verified runtime path."),
        ["manual-testing"] = new("Testplaner (the third Manual Testing tab, also /manual-testing/plans): the project's test plans — create a new test plan, open, archive, transfer to Azure DevOps Test Plans (file by default) — and the one next step across Discover & understand and Plan & prepare.", "The selected project, its saved Test Plan Suggestions plans, and its last stored scenario discovery. Test cases are executed in Azure DevOps Test Plans by default; executing them in BirkNext is optional (System Settings → Feature Visibility).", "Counts come from stored records only; a prepared or approved case is not an executed test."),
        ["manual-testing/plan"] = new("Writes and reviews the test cases of the chosen scenarios: a list of scenarios with their cases and an editor for title, purpose, preconditions, test data, steps (action and expected result) and the expected result; ready for review, approve, needs clarification, translate.", "The project's saved test plans (Test Plan Suggestions), the scenarios chosen in Discover & understand and the plan's source status.", "Saved test cases are prepared, not executed; manual tests are run in Azure DevOps Test Plans after the export."),
        ["manual-testing/discover"] = new("Shows what needs testing in the selected project: requirements of its specification with their test design, scenario suggestions by source, existing tests and what needs clarification.", "The project's selected specification (parsed in the browser), its last stored discovery result and the saved test cases of the project.", "Suggestions are candidates, not test cases; discovered tests are not executed tests."),
        ["technical-testing"] = new("The technical tester's home: which of the five technical areas apply to the selected project, what their checks still need, the latest recorded runtime result of each and the one next step across Finn og analyser, Planlegg og klargjør and Verifiser og undersøk.", "Technology Coverage applicability, the active Target Environment, contracts, declared journeys and UI automation flows, and the stored results of Frontend, API and Integration Quality Review, Performance Test Review and Critical E2E.", "Evidence, configuration and runtime result are separate states; static evidence is never shown as a runtime pass; nothing is run from this page."),
        ["technical-testing/discover"] = new("Finn og forstå in Technical Testing (the Manual Testing page in technical mode: technical scenarios first, tag per scenario and user story). Above the scenarios, folded, it shows per technical area whether it applies to the project and why, and the static evidence BirkNext found: analysed source, contracts, declared journeys, defined flows and browser discovery.", "Technology Coverage applicability and the specialist modules' stored static evidence.", "Static evidence says what can be tested, not that it works."),
        ["technical-testing/plan"] = new("Planlegg og klargjør in Technical Testing (the Manual Testing editor in technical mode, the plans tagged Teknisk or Manuell og teknisk). Folded above it, it shows per technical area what its checks still need — target application, target URL, defined flows — and links to the modules where it is set.", "The active Target Environment, Technology Coverage applicability and the specialist modules' stored configuration.", "Settings stay in their modules; nothing is configured here, and each module checks its own prerequisites before a run."),
        ["technical-testing/plans"] = new("Testplaner in Technical Testing: the plans tagged Teknisk or Manuell og teknisk, and below them per technical area the recorded runtime results with their environment, time and identity, and marks results that may be out of date.", "Stored results of Frontend and API Quality Review (this browser), Integration Quality Review, performance runs and UI automation flows.", "Runs are started in each module; a result recorded for another environment or an older source is never shown as current."),
        ["test-data"] = new("Shows the typed test data every test can use — values, payloads, files, entity references, data sets and expected results — grouped into built-in sets and your own data, with approval in the row, Restore per built-in set, Messages & XML readiness, requests from other pages and maintenance on their own tabs.", "Data added in Test Data, the built-in synthetic data BirkNext ships (editable, restorable), the configured catalog (TestData section), approved local test configuration and Schema Studio XML explicitly registered as Test Data.", "Approved is not validated, and resolving test data never creates it; sensitive values are never shown."),
        ["admin/system-settings"] = new("Configures platform, targets, capabilities and diagnostics.", "Host settings and Target Environment profiles.", "Visibility/configuration is not support, applicability or verification."),
        ["workspace-transfer"] = new("Creates encrypted full backups and restores them into a new isolated database; exports and imports project, integration and diagnostic packages with a read-only preview, environment mapping and conflict decisions.", "The BirkNext database (PostgreSQL custom-format dump), the managed file stores, and the stored projects, contracts, suites, Connected Systems, browser tests and Test Data of the chosen scope.", "Credentials, sessions, pairings and original source archives never travel; imported connections and browser tests stay disabled; imported runs and decisions are history, never new evidence; a restore never replaces the running installation."),
        ["ai-change-auditor"] = new("Optionally reviews AI-generated changes when enabled.", "AI configuration and submitted change context.", "Optional; not a core workflow and not a substitute for deterministic evidence.")
    };

    public static IReadOnlySet<string> DiscoverRoutes(Assembly assembly) => assembly.GetTypes()
        .SelectMany(t => t.GetCustomAttributes<RouteAttribute>().Select(a => NormalizeRoute(a.Template)))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The routable pages, each with all its routes; redirect-only pages (<see cref="RedirectOnlyPageAttribute"/>) are left out.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> DiscoverPages(Assembly assembly) => assembly.GetTypes()
        .Where(t => t.GetCustomAttribute<RedirectOnlyPageAttribute>() is null)
        .Select(t => (IReadOnlyList<string>)t.GetCustomAttributes<RouteAttribute>().Select(a => NormalizeRoute(a.Template)).ToArray())
        .Where(routes => routes.Count > 0)
        .ToArray();

    /// <summary>The page route: a deep link's query string or fragment (e.g. a System Settings section) is not part of the route.</summary>
    public static string NormalizeRoute(string route)
    {
        var path = route.Trim();
        var cut = path.IndexOfAny(['?', '#']);
        return "/" + (cut >= 0 ? path[..cut] : path).TrimStart('/').TrimEnd('/');
    }

    /// <summary>The User Guide page source plus its section components (Components/Guide), embedded as <c>BirkNext.UserGuide.*source</c>.</summary>
    public static IReadOnlyList<string>? ReadGuideSource(Assembly assembly)
    {
        var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith("BirkNext.UserGuide.", StringComparison.Ordinal) && n.EndsWith("source", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        if (!names.Contains("BirkNext.UserGuide.source")) return null;
        return names.Select(name =>
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }).ToArray();
    }

    public static IReadOnlyList<DocumentationFinding> Check(
        IEnumerable<DocumentationFeature> features,
        IEnumerable<DocumentationFeature> documented,
        IEnumerable<string> routes,
        IEnumerable<string> anchors,
        IEnumerable<string>? settingsDocs = null,
        IEnumerable<string>? targetTabDocs = null,
        IEnumerable<string>? sourceDomainDocs = null,
        IEnumerable<string>? guideText = null,
        IEnumerable<IReadOnlyList<string>>? pages = null,
        IEnumerable<DocumentedPage>? pageDocs = null)
    {
        var findings = new List<DocumentationFinding>();
        var current = features.ToArray();
        var docs = documented.ToArray();
        foreach (var duplicate in docs.GroupBy(f => f.FeatureId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            findings.Add(new("Fail", "Registry", duplicate.Key, null, null, $"Documentation FeatureId '{duplicate.Key}' is duplicated.", "Keep one documentation entry per stable ID."));
        var routeSet = routes.Select(NormalizeRoute).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var source = guideText is null ? null : string.Join("\n", guideText);
        var anchorValues = source is null ? anchors.ToArray() : Regex.Matches(source, "\\bid=\\\"([^\\\"]+)\\\"")
            .Select(m => m.Groups[1].Value).ToArray();
        var anchorSet = anchorValues.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var duplicate in anchorValues.GroupBy(a => a, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            findings.Add(new("Fail", "Anchors", null, null, duplicate.Key, $"User Guide anchor '{duplicate.Key}' is duplicated.", "Assign a unique explicit section ID."));
        foreach (var duplicate in current.GroupBy(f => f.FeatureId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            findings.Add(new("Fail", "Registry", duplicate.Key, null, null, $"FeatureId '{duplicate.Key}' is duplicated.", "Give each feature one stable ID."));
        foreach (var feature in current)
        {
            var initialFindingCount = findings.Count;
            if (!routeSet.Contains(NormalizeRoute(feature.Route)))
                findings.Add(new("Fail", "Routes", feature.FeatureId, feature.Route, feature.UserGuideAnchor, $"{feature.DisplayName} points to a route that does not exist.", "Update the canonical route metadata."));
            var entry = docs.FirstOrDefault(d => d.FeatureId.Equals(feature.FeatureId, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
                findings.Add(new("Fail", "Feature coverage", feature.FeatureId, feature.Route, feature.UserGuideAnchor, $"{feature.DisplayName} has no User Guide entry.", "Add the feature to the documentation registry and guide."));
            else
            {
                if (!routeSet.Contains(NormalizeRoute(entry.Route))) findings.Add(new("Fail", "Routes", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "The documentation entry points to a route that does not exist.", "Correct the documented route."));
                if (!feature.Route.Equals(entry.Route, StringComparison.OrdinalIgnoreCase)) findings.Add(new("Fail", "Route mismatch", feature.FeatureId, entry.Route, entry.UserGuideAnchor, $"Documentation route differs from the current route {feature.Route}.", "Update the documentation route."));
                if (!anchorSet.Contains(entry.UserGuideAnchor)) findings.Add(new("Fail", "Anchors", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "The User Guide section anchor is missing.", "Add the section or correct its anchor."));
                if (feature.ProviderScope is not null && entry.ProviderScope is null) findings.Add(new("Warning", "Provider scope", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "Provider-specific capability is not identified as provider-specific in documentation metadata.", "Mark the provider scope in the documentation registry."));
                if (feature.ExtensionScope is not null && entry.ExtensionScope is null) findings.Add(new("Warning", "Extension scope", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "Extension capability is not identified as extension-specific in documentation metadata.", "Mark the extension scope in the documentation registry."));
                if (feature.ProviderScope is null && entry.ProviderScope is not null) findings.Add(new("Warning", "Provider scope", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "Documentation describes a provider-specific capability, but current feature metadata has no provider scope.", "Review whether the provider is optional and scoped."));
                if (feature.ExtensionScope is null && entry.ExtensionScope is not null) findings.Add(new("Warning", "Extension scope", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "Documentation marks an extension, but current feature metadata does not identify one.", "Verify extension metadata against the current review registry."));
                if (feature.Required != entry.Required) findings.Add(new("Warning", "Feature visibility", feature.FeatureId, entry.Route, entry.UserGuideAnchor, "Documentation optionality does not match current feature visibility metadata.", "Qualify hidden-by-default features as optional in the guide."));
            }
            if (findings.Count == initialFindingCount)
                findings.Add(new("Pass", "Feature coverage", feature.FeatureId, feature.Route, feature.UserGuideAnchor, $"{feature.DisplayName} has a current route and User Guide entry.", ""));
        }
        if (source is not null)
        {
            foreach (Match link in Regex.Matches(source, "href=\\\"(/[^\\\"#?]+)\\\""))
            {
                var href = link.Groups[1].Value;
                if (!routeSet.Contains(NormalizeRoute(href))) findings.Add(new("Fail", "Cross-links", null, href, null, $"User Guide links to missing route '{href}'.", "Correct the link or register the route."));
            }
            foreach (Match link in Regex.Matches(source, "href=\\\"#([^\\\"]+)\\\""))
            {
                var target = link.Groups[1].Value;
                if (!target.StartsWith('@') && !anchorSet.Contains(target)) findings.Add(new("Fail", "Anchors", null, null, target, $"User Guide links to missing anchor '{target}'.", "Correct the link or add the section ID."));
            }
        }
        // A routable page is documented by a menu feature, a documentation entry or an in-page entry (any of its routes); an address that only
        // redirects is marked [RedirectOnlyPage] and is not listed by DiscoverPages.
        var inPage = (pageDocs ?? []).Select(p => NormalizeRoute(p.Route)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (pages is not null)
        {
            var documentedRoutes = current.Select(f => NormalizeRoute(f.Route)).Concat(docs.Select(d => NormalizeRoute(d.Route))).Concat(inPage)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var missing = pages.Where(page => !page.Any(documentedRoutes.Contains)).ToList();
            foreach (var page in missing)
                findings.Add(new("Fail", "Pages", null, page[0], null, $"Page {string.Join(", ", page)} has no documentation entry.",
                    "Add it to DocumentationCatalog.InPagePages with a one-line description, or mark a page that only redirects [RedirectOnlyPage]."));
            foreach (var route in inPage.Where(r => !routeSet.Contains(r)))
                findings.Add(new("Fail", "Pages", null, route, null, $"The documented page {route} does not exist.", "Remove the entry from DocumentationCatalog.InPagePages."));
            if (missing.Count == 0) findings.Add(new("Pass", "Pages", null, null, null, "Every routable page has a documentation entry.", ""));
        }
        foreach (var orphan in docs.Where(d => current.All(f => !f.FeatureId.Equals(d.FeatureId, StringComparison.OrdinalIgnoreCase)) && !inPage.Contains(NormalizeRoute(d.Route))))
            findings.Add(new("Warning", "Orphan documentation", orphan.FeatureId, orphan.Route, orphan.UserGuideAnchor, $"{orphan.DisplayName} is documented but is not a current registered feature.", "Remove or mark this entry as historical."));
        CheckCoverage(SettingsSections, settingsDocs, "System Settings", findings);
        CheckCoverage(TargetEnvironmentTabs, targetTabDocs, "Target Environment tabs", findings);
        CheckCoverage(SourceAnalysisDomains, sourceDomainDocs, "Source Analysis domains", findings);
        foreach (var legacy in new[] { "QA Auditor", "Constitution Compliance", "Standards Compliance", "QA Readiness", "Delivery Readiness", "Azure Environment Analysis", "DPIA Explorer" })
            if (guideText?.Any(text => text.Contains(legacy, StringComparison.OrdinalIgnoreCase)) == true)
                findings.Add(new("Warning", "Legacy terminology", null, null, null, $"'{legacy}' appears in current guide text.", "Remove the stale current-product reference or label it as migration history."));
        return findings;
    }

    private static void CheckCoverage(IEnumerable<string> expected, IEnumerable<string>? actual, string category, ICollection<DocumentationFinding> findings)
    {
        var actualSet = (actual ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in expected)
            findings.Add(actualSet.Contains(item)
                ? new("Pass", category, null, null, null, $"{item} has a documentation entry.", "")
                : new("Fail", category, null, null, null, $"{item} has no documentation entry.", $"Document {item} in the User Guide."));
    }

    private static IReadOnlyList<DocumentationFeature> BuildFeatures()
    {
        var definitions = new (string Id, string Name, string Route, string Anchor, string Category, string? Provider, string? Extension)[]
        {
            ("user-guide","User Guide","/user-guide","overview","Getting Started",null,null),
            ("dashboard","Project Dashboard","/dashboard","project-quality","Getting Started",null,null),
            ("system-understanding","System Understanding","/system-understanding","system-understanding","Getting Started",null,null),
            ("project-import","Prosjektkilder","/project-import","project-import","Project Inputs",null,null),
            ("sources","Source Management","/sources","project-import","Project Inputs",null,null),
            ("demo-projects","Demo Projects","/demo-projects","project-inputs","Project Inputs",null,null),
            ("source-analysis","Source Analysis","/source-analysis","source-analysis","Source Review",null,null),
            ("schema-studio","Schema Studio","/schema-studio","schema-studio","Source Review",null,null),
            ("generated-documentation-explorer","Generated Documentation Explorer","/generated-documentation-explorer","generated-documentation","Source Review",null,null),
            ("target-environments","Target Environments","/admin/system-settings?section=target-environments","target-environment","Project Inputs",null,null),
            ("specification-explorer","Specification Explorer","/specification-explorer","explorers","Document Review",null,null),
            ("constitution-explorer","Constitution Explorer","/constitution-explorer","explorers","Document Review",null,null),
            ("data-model-explorer","Data Model Explorer","/data-model-explorer","explorers","Document Review",null,null),
            ("plan-explorer","Plan Explorer","/plan-explorer","explorers","Document Review",null,null),
            ("dpia-explorer","Privacy Impact Explorer","/dpia-explorer","dpia-explorer","Document Review",null,null),
            ("change-review","Change Review","/change-review","change-review","Document Review",null,null),
            ("task-explorer","Task Explorer","/task-explorer","task-explorer","Document Review",null,null),
            ("artifact-traceability","Requirements Traceability","/artifact-traceability","traceability","Traceability",null,null),
            ("task-alignment","Task Alignment Review","/task-alignment","traceability","Document Review",null,null),
            ("implementation-traceability","Change Traceability","/implementation-traceability","traceability","Traceability",null,null),
            ("story-closure","Story Closure Check","/implementation-traceability/story-closure","story-closure","Traceability",null,null),
            ("documentation-drift","Documentation Drift","/documentation-drift","documentation-drift","Document Review",null,null),
            ("impact-analysis","Impact Analysis","/impact-analysis","traceability","Analysis",null,null),
            ("correlation-review","Relationship Review","/correlation-review","traceability","Traceability",null,null),
            ("snapshots","Snapshots","/snapshots","traceability","Traceability",null,null),
            ("traceability","Traceability & Coverage","/traceability","traceability","Traceability",null,null),
            ("traceability/suggestions","Traceability Suggestions","/traceability/suggestions","traceability","Traceability",null,null),
            ("code-traceability","Code Traceability","/code-traceability","traceability","Traceability",null,null),
            ("technology-coverage","Technology Coverage","/technology-coverage","technology-coverage","Source Review",null,null),
            ("generated-documentation-health","Generated Documentation Health","/generated-documentation-health","generated-documentation","Source Review",null,null),
            ("dependency-review","Dependency Review","/dependency-review","quality-reviews","Verktøy",null,null),
            ("pipeline-review","Pipeline Review","/pipeline-review","pipeline","Verktøy",null,null),
            ("infrastructure-review","Infrastructure Review","/infrastructure-review","infrastructure-review","Verktøy",null,null),
            ("gateway-review","Gateway Review","/gateway-review","gateway-review","Verktøy",null,null),
            ("resilience-review","Resilience","/resilience-review","robusthet","Verktøy",null,null),
            ("messaging-review","Messaging Review","/messaging-review","messaging","Verktøy",null,null),
            ("environment-analysis","Environment Analysis","/azure-environment","environment-analysis","Source Review","Azure",null),
            ("quality/document","Document Quality Review","/quality/document","quality-reviews","Document Review",null,null),
            ("frontend-quality-review","Frontend Quality Review","/frontend-quality-review","quality-reviews","Verktøy",null,null),
            ("api-quality-review","API Quality Review","/api-quality-review","quality-reviews","Verktøy",null,null),
            ("integration-topology","Integration Topology","/integration-topology","integration-journeys","Quality & Testing",null,null),
            ("integration-quality-review","Integration Quality Review","/integration-quality-review","integrations","Verktøy",null,null),
            ("performance-test-review","Performance Test Review","/performance-test-review","performance-test-review","Verktøy",null,null),
            ("ui-test-automation","UI Test Automation","/ui-test-automation","testing","Quality & Testing",null,null),
            ("test-coverage-review","Test Coverage & Overlap Review","/test-coverage-review","test-coverage-review","Quality & Testing",null,null),
            ("code-risk-review","Code Risk Review","/code-risk-review","code-risk-review","Quality & Testing",null,null),
            ("execution-results","Test Execution & Evidence","/execution-results","execution-results","Quality & Testing",null,null),
            ("integration-suites","Integration Test Suites","/integration-suites","integration-suites","Quality & Testing",null,null),
            ("parquet-viewer","Parquet Quality Review","/parquet-viewer","parquet-viewer","Quality & Testing",null,null),
            ("test-data","Test Data","/test-data","test-data","Quality & Testing",null,null),
            ("all-modules","All modules","/all-modules","workspaces","Workspace",null,null),
            ("integration-journeys","Integration Journeys","/integration-journeys","integration-journeys","Quality & Testing",null,null),
            ("manual-testing","Manual Testing","/manual-testing","manual-testing","Manual Testing",null,null),
            ("manual-testing/discover","Discover & understand","/manual-testing/discover","manual-testing","Manual Testing",null,null),
            ("manual-testing/plan","Plan & prepare","/manual-testing/plan","manual-testing","Manual Testing",null,null),
            ("test-plan-suggestions","Plans & export (Test Plan Suggestions)","/test-plan-suggestions","test-plan-suggestions","Manual Testing",null,null),
            ("technical-testing","Technical Testing","/technical-testing","technical-testing","Technical Testing",null,null),
            ("technical-testing/discover","Technical discover & understand","/technical-testing/discover","technical-testing","Technical Testing",null,null),
            ("technical-testing/plan","Technical plan & prepare","/technical-testing/plan","technical-testing","Technical Testing",null,null),
            ("technical-testing/plans","Technical test plans","/technical-testing/plans","technical-testing","Technical Testing",null,null),
            ("delivery-snapshots","Delivery Snapshots","/delivery-snapshots","delivery-reporting","Delivery Management",null,null),
            ("delivery-overview","Delivery Overview","/delivery-overview","delivery-overview","Delivery Management",null,null),
            ("delivery-reporting","Delivery Reports","/delivery-reporting","delivery-reporting","Delivery Management",null,null),
            ("ai-change-auditor","AI Change Review","/ai-change-auditor","optional-capabilities","Optional",null,null),
            ("admin/system-settings","System Settings","/admin/system-settings","system-settings","Admin",null,null),
            ("workspace-transfer","Backup & Transfer","/workspace-transfer","workspace-transfer","Admin",null,null)
            // 2026-12-13: no «Logging» menu feature any more — it is the System Settings section «Logging» (SettingsGroups above).
        };
        var optional = new HashSet<string>(["traceability", "traceability/suggestions", "code-traceability", "ai-change-auditor"], StringComparer.OrdinalIgnoreCase);
        return definitions.Select(d => new DocumentationFeature(d.Id,d.Name,d.Route,d.Anchor,d.Category,Required: !optional.Contains(d.Id),ProviderScope:d.Provider,ExtensionScope:d.Extension)).ToArray();
    }
}

public sealed record DocumentationFinding(string Severity, string Category, string? FeatureId, string? Route,
    string? DocumentSection, string Message, string RecommendedFix);
