# OpenSpec support audit: UI, backend, and architecture input

**Date:** 2026-12-15  
**Branch:** feature/openspec-isolated-route  
**Scope:** Static audit of OpenSpec-related UI routes, backend endpoints and consumers, import and persistence flow, System Settings, and test evidence. This report is intended as input to an architectural update. No application code was changed and no tests were run.

## Executive summary

OpenSpec support is implemented as a distinct source-reading route that produces a shared, stored specification catalog. Core import, current-baseline evidence, manual testing, technical testing, proposed-change status, source comparison, reconciliation, and settings are format-aware. That is a sound base for an architecture extension.

Support is not yet end-to-end across the product. Several pages explicitly use Spec Kit parsers and are marked unsupported; other pages are marked not verified even when a server-side service appears to use format-neutral catalog evidence. Some generic document analysis paths also invoke Spec Kit parsers without an OpenSpec-specific branch. The support registry is useful but groups multiple pages into broad labels, so it cannot serve as a complete page/API coverage map.

**Architecture direction:** retain existing Spec Kit behavior and code paths unchanged. Add an OpenSpec-specific explorer for OpenSpec source structure, and make shared workflows consume the routed catalog/evidence contract. Keep current baseline, active proposals, and archived changes distinct in both data and UI. Do not force OpenSpec into Spec Kit spec.md / plan.md / tasks.md, FR-ID, or story-ID assumptions.

## Findings by severity

### High: visible pages are not uniformly safe for OpenSpec

The code explicitly marks Specification Explorer, Plan Explorer, Task Explorer, Implementation Review, Task-to-Spec Alignment, and Project Import’s implementation-gap analysis unsupported for OpenSpec. These paths parse Spec Kit-shaped files or IDs. The visible notice routes users to Manual Testing, but that does not make the unsupported page itself format-aware.

Test Coverage, System Understanding, Relationship Review, Test Data, Performance Review, Delivery/Release reporting, Artifact Traceability, Traceability, Documentation Drift, Specification/Quality Review, and Dashboard have not been verified as a whole. In particular, DeliverySnapshotParser parses specification Markdown using SpecExplorerService; the in-code registry identifies that mismatch. DocumentationDrift has no OpenSpec format notice even though the registry groups it as not verified.

### High: generic ZIP/document classification can send OpenSpec artifacts through Spec Kit assumptions

ArtifactParserService invokes SpecExplorerService.Parse and TaskExplorerService.Parse; SampleArtifactClassifier and implementation-gap extraction use Spec Kit role hints and parsers. Project import explicitly excludes openspec/ documents from the implementation-gap analysis and reports that exclusion, which is good and observable. Other generic artifact-classification entry points need an explicit route/format boundary before they interpret openspec/specs/.../spec.md or openspec/changes/.../tasks.md as Spec Kit artifacts. This is a code-path risk found by static inspection, not a reproduced user-visible defect in this audit.

### Medium: the support registry is not an exhaustive contract

SpecificationFormatConsumers.All contains 17 broad consumer rows. Rows combine several routes and workflows, do not link to exact UI route/API endpoint pairs, and can understate individual differences (for example, server catalog coverage versus the browser Test Coverage page). ManualTestingDiscover and ManualTestingPlan contain Spec Kit parser calls for contextual/working-draft rendering, while the service registry says those drafts are refused for OpenSpec. The guard is an important protection, but the complete call path is not represented as a route-specific support entry.

### Medium: real-data validation and repeatable regression coverage differ

An earlier audit parsed the upstream OpenSpec repository and recorded its inventory and diagnostics (see “Real-data evidence”). The committed testdata/openspec fixture is curated. Existing OpenSpec route/integration/browser-pilot and Playwright coverage is primarily synthetic; the audit found no committed regression that imports the curated real fixture and asserts every relevant UI/API consumer. No test suite was executed for this report.

## UI route and workflow inventory

Statuses below distinguish explicit code claims from this static audit. “Supported” means the implementation is deliberately routed through the catalog/evidence or OpenSpec-specific model. “Unsupported” means the page uses Spec Kit semantics or is explicitly marked so. “Not verified” means no claim of correctness is justified by the available code/test evidence.

| Page / route | Status | UI behavior and data path | Architectural concern |
|---|---|---|---|
| Project Import /project-import | Supported for OpenSpec import; implementation-gap subfeature unsupported | ZIP detection, explicit format choice/confirmation, outcome summary; OpenSpec route problems are surfaced without Spec Kit fallback | Keep route outcome and “not analyzed” subfeatures distinct. Preserve deliberate no-fallback behavior. |
| Manual Testing overview /manual-testing (also /manual-testing/plans) | Supported | OpenSpecSourcePanel shows current baseline, active proposals, archive, source changes, diagnostics | Good landing point for current/proposed/archive. Ensure the tab/alias distinction stays clear. |
| Manual Testing discover /manual-testing/discover; Technical discover /technical-testing/discover | Supported for imported evidence | Routed candidates; OpenSpec grouped by capability; catalog validates generated os: requirement references; contextual browser Spec Kit parsing has an OpenSpec refusal guard | Make every working-draft/context code path use the same explicit guard or catalog adapter. |
| Manual Testing plan /manual-testing/plan; Technical plan /technical-testing/plan | Supported for stored evidence | Plans/cases use persisted source identity/version and catalog requirement choices | Validate saved references after format changes; never infer identity equivalence between formats. |
| Manual Testing plan execution /manual-testing/plan-execution; Technical alias /technical-testing/plan-execution; run /manual-testing/run | Format-neutral workflow; supported by registry | Executes saved cases and records run history | Keep OpenSpec identity/source version visible in case provenance. |
| Suggested plans /test-plan-suggestions, /technical-testing/advanced | Supported | Uses routed scenario discovery; OpenSpec presets are per capability | Confirm all plan generation/export surfaces retain OpenSpec capability/path metadata. |
| Technical Testing /technical-testing, /technical-testing/assess, /configure, /verify, /plans, /developer-review | Supported for overview/discovery/stages per registry | Uses complete stored routed discovery; missing OpenSpec catalog has an explicit message rather than presenting zero | Verify every stage’s source details and direct links, not only the overview. |
| Specification Explorer /specification-explorer | Unsupported | SpecificationHeader.Parse and SpecExplorerService.Parse expect Spec Kit structure; warning directs users to Manual Testing | Add a dedicated OpenSpec explorer; leave current Spec Kit parser/page untouched. |
| Plan Explorer /plan-explorer | Unsupported | PlanService.Parse over plan Markdown | OpenSpec change proposals need their own artifact model and lifecycle labels. |
| Task Explorer /task-explorer | Unsupported | TaskExplorerService.Parse over tasks Markdown | OpenSpec tasks should not be silently treated as Spec Kit task records. |
| Implementation Review /implementation-review; Task Alignment /task-alignment, /task-alignment-review | Unsupported | Spec Kit plan/task/spec parsing and task-to-spec assumptions | Preserve existing Spec Kit behavior; add OpenSpec-aware proposal implementation review separately if required. |
| Test Coverage /test-coverage-review | Not verified | Backend catalog coverage is format-aware; browser page parses specification documents with Spec Kit parser | Split server catalog coverage from browser-document analysis; do not label whole page supported based on one backend service. |
| System Understanding /system-understanding | Not verified | Registry says guide generation reads catalog evidence | Verify prompt/context construction and generated citations with os: identities and capability names. |
| Traceability /traceability; Artifact Traceability /artifact-traceability | Not verified | Artifact page parses spec/plan/tasks in browser; other traceability code includes TraceabilityModelBuilder using Spec Kit parser | Define a catalog-backed OpenSpec requirement view; make unsupported FR/story assumptions explicit. |
| Documentation Drift /documentation-drift, /spec-drift | Not verified; no format notice found | Document revision comparison, separate from OpenSpec source-change comparison | Explain relationship to OpenSpec source changes and avoid implying these are the same analysis. |
| Quality Review /quality-review, /quality/document; Dashboard /dashboard | Not verified | Registry notes Spec Kit-derived figures | Replace figures with catalog-backed metrics or clearly identify unsupported inputs. |
| Delivery Overview /delivery-overview; Delivery Reporting /delivery-reporting, /delivery-snapshots; Release Readiness /release-readiness redirect | Not verified | DeliverySnapshotParser parses specification/task Markdown using Spec Kit parsers | Add format-aware adapters or explicitly exclude OpenSpec data with user-visible reporting. |
| Relationship Review, Test Data, Performance Review | Not verified | Registry found no direct parser dependency, but OpenSpec IDs were not verified | Confirm indirect service/API dependencies and identity resolution. |
| Source Analysis /source-analysis, /source-analysis/application-messaging; Code Traceability /code-traceability | No OpenSpec-specific source-spec integration identified | These analyze source/code snapshots rather than being identified as OpenSpec readers in the registry | Keep in architectural inventory as adjacent, not claim OpenSpec support. If these pages link requirements, validate the link adapter separately. |
| System Settings /admin/system-settings?section=specification-format | Supported configuration and OpenSpec status/reconciliation | Per-application format, impact preview, consumer matrix, project status/source-change/reconciliation and Markdown export | See dedicated settings audit below. |

The shared OpenSpecFormatNotice is present on /specification-explorer, /task-explorer, /plan-explorer, /task-alignment, /implementation-review, /artifact-traceability, /traceability, /test-coverage-review, /quality-review, and /dashboard. It is not present on /documentation-drift, despite the not-verified registry row. Notices are navigation guidance; they do not replace page guards or data correctness.

## System Settings audit

The specification format card is embedded in the existing System Settings page, section key specification-format; it is not a separate route. The audit covered the card and its backend endpoints, plus neighboring settings sections for potential format coupling. No other System Settings panel was identified as a format selector or an OpenSpec parser. Data Quality is adjacent and consumes OpenSpec reconciliation as described below.

| Setting capability | UI/API | Findings |
|---|---|---|
| Application inventory and persisted choice | GET api/specification-format | Reads known applications, configured format/default, latest import metadata, projects, last ten changes, and whether caller may write. An unset choice defaults to Spec Kit. |
| Impact preview | GET api/specification-format/impact?application=…&format=… | Counts imports, catalog formats, plans and cases; explains future-import effect, unchanged history, identity consequences, Mixed routing, and clean-isolation option. |
| Change format | PUT api/specification-format | Requires system-configuration authorization; validates application/enum; requires confirmation when existing data is present; records actor/time. Does not reprocess snapshots or rewrite catalogs/plans/cases/runs. |
| Support matrix | GET api/specification-format/consumers | Returns the 17-row registry. Its breadth and lack of exact route/API links are a completeness problem. |
| OpenSpec status and proposals/archive | GET api/specification-format/projects/{projectKey}/openspec and /source-changes | Read-only status and baseline/proposal impact comparison. |
| Reconciliation and export | GET …/reconciliation and /reconciliation/export | Independently scans source Markdown and compares parser/model/catalog/evidence, identities, diagnostics and modules; export is Markdown. |
| Data Quality | Settings section data-quality; DataQualityEngine | OpenSpec/Mixed catalog uses OpenSpec reconciliation checks instead of Spec Kit-specific FR/story checks and reports skipped checks. NOT VERIFIED remains distinct. |

**Settings risks/decisions for architecture:** configuration describes future imports; existing project catalog format can differ from current application setting, and status already has mismatch/model-missing signals. Keep those concepts separately labeled in UI. Switching format cannot safely translate identities: Spec Kit and OpenSpec identities are not auto-linked, and old cases may appear unavailable against a new baseline. Mixed format is explicitly per-module and needs to remain visible in status and impact preview. The settings page should consume an exact, maintained route-level support manifest rather than a hand-maintained grouped summary.

## Backend and persistence audit

### Import and route selection

ProjectImportService.SpecificationFormat detects format from ZIP paths and stored application settings, handles Spec Kit/OpenSpec/Mixed, and requires an explicit choice/confirmation when reading semantics would change. Mixed imports are routed per module. A stored OpenSpec application that gains Spec Kit content can become Mixed without discarding its OpenSpec portion. The import UI reports the effective route and its problem/result.

SpecificationProcessingRouter keeps one entry point and dispatches Spec Kit documents and OpenSpec paths to separate processors. OpenSpec has no fallback to Spec Kit. OpenSpecProcessingRoute builds the OpenSpec model, persists it, and captures routed catalog/evidence. A missing openspec/ root or unusable current source is reported as a route problem rather than silently interpreted as Spec Kit.

### OpenSpec source model

OpenSpecSourceDiscovery, OpenSpecMarkdownParser, OpenSpecModelBuilder, OpenSpecIdentity, and OpenSpecSourceModelStore model:

- openspec/specs/<capability>/spec.md as current baseline;
- openspec/changes/<change>/… as active proposals;
- openspec/changes/archive/<…> as historical changes;
- configuration/supporting/unsupported documents as separate inventory classes.

Only current baseline requirements and scenarios enter coverage/catalog evidence. Proposal and archive deltas remain separate. The route verifies the built-in spec-driven structure; custom schema behavior is not executed and remains not verified. Path and resource limits protect untrusted ZIP input. Generated requirement keys use os:; source scenario identity and the generated-key rule are versioned separately. Renames require explicit archived RENAMED evidence rather than a title guess.

### Catalog and status APIs

SpecificationCatalogController exposes GET api/specification-catalog/{projectKey} and POST …/check. SpecificationFormatController exposes settings, impact, write, consumers, OpenSpec status, source changes, reconciliation and Markdown export. TestPlanSuggestionsController and its services consume stored routed discovery/catalog evidence for suggestion, search, candidate, change, plan, run, and coverage operations. Catalog records/evidence are stored in the database by project/revision; OpenSpec source model JSON is persisted separately under the application data specification-sources/openspec store with fingerprint-specific data and route-problem information.

OpenSpecStatusService reconciles the current stored model/fingerprint/config, inventory, diagnostics, source changes, and catalog. DataQualityEngine replaces inapplicable Spec Kit reference checks with OpenSpec reconciliation checks for OpenSpec/Mixed. ADO transfer is guarded for OpenSpec/Mixed: transfer/reconciliation is blocked, while preview and file export remain available.

### Downstream API/service consumers

| Consumer | Static finding |
|---|---|
| Scenario discovery and test-plan suggestions | Explicit OpenSpec generated-key handling and shared module/path rule; uses routed catalog evidence. |
| Requirement link presentation and test plan persistence | OpenSpec requirement options load catalog os: keys; stored references resolve against catalog. |
| Integration journey requirement links | JourneyRequirementLinkStore resolves references through SpecificationCatalogService.Resolve; verify UI display and unresolved behavior with real OpenSpec keys. |
| Data Quality | Has explicit OpenSpec reconciliation branch and named skipped Spec Kit checks. |
| Project import implementation-gap extraction | Explicitly excludes documents below openspec/ and reports that they were not assessed; this subfeature is unsupported, not a silent pass. |
| Delivery snapshot parser | Direct Spec Kit spec/task parsers; not verified for OpenSpec. |
| Generic browser artifact parsing / classification | Direct Spec Kit parsers and Spec Kit role hints; needs an explicit format route before assigning OpenSpec files to those roles. |
| Source Analysis/code analysis | No OpenSpec specification parser or direct catalog coupling was identified in the audited paths. This is an adjacent domain, not verified OpenSpec integration. |
| Azure DevOps transfer | Explicit preview-only guard for OpenSpec/Mixed. |

## Test and real-data evidence

Static inventory found OpenSpec route and identity unit tests, service/integration tests, project-import routing tests, Data Quality tests, synthetic browser pilot journeys (including Mixed), and a Playwright specification-format workflow using synthetic ZIPs. These are useful coverage layers but do not establish every page in the route inventory as supported.

The earlier full upstream real-data audit recorded 715 source files inspected, 666 classified, 48 capabilities, 353 requirements, and 1,168 scenarios. It recorded six active changes, 113 archived changes, and 93 proposal/archive deltas (64 new, 13 resolved, 16 unresolved), plus 106 supporting files. No current requirement lacked a scenario. It reported 52 diagnostics, including 16 unresolved MODIFIED targets in simplify-skill-installation and historical malformed-delta warnings. These are source-data findings, not parser correctness proof. The curated committed fixture at testdata/openspec contains 121 upstream files plus a README, including all 48 current specs, all six active changes, and five representative archives. The full source tree was not committed as a fixture.

No tests were run for this audit. The static audit did not interactively exercise every route or prove every consumer against the real fixture. Those are explicit verification limits.

## Architecture recommendations

1. **Protect Spec Kit stability.** Keep the current Spec Kit parsers, pages, URLs, and expected behavior intact. Introduce OpenSpec support through new format-specific components/adapters and shared contracts, not by weakening existing Spec Kit assumptions.
2. **Add a dedicated OpenSpec Explorer.** Present current capability specs, active proposals, archive, configuration, diagnostics, and reconciliation as separate views. This is the correct place to model OpenSpec-native structure. Do not rename existing Spec Kit explorers in a way that changes their behavior.
3. **Make shared workflows catalog-first.** Manual Testing, Technical Testing, coverage, traceability, System Understanding, and reporting should consume a format-neutral catalog/evidence API with typed source metadata. Format-specific adapters should provide labels, stable identity, path/module, provenance, and proposal relationships.
4. **Separate lifecycle datasets.** Current baseline drives coverage and test evidence. Active proposal deltas drive impact/review. Archive supplies history/rename evidence. Do not merge proposals into current coverage by default.
5. **Create a route-level support manifest.** Map each UI route to its backend endpoints, format adapter, support state, and required behavior. Derive the System Settings matrix and tests from this manifest, and fail a parity check when a new consumer is unclassified.
6. **Fence generic document parsing.** Route/classify by source format and path before invoking Spec Kit parsers in import, artifact analysis, delivery, traceability, and browser-side helpers. For unsupported format paths, return explicit not-supported/not-verified metadata instead of empty/partial data.
7. **Treat identity conversion as a reviewed operation.** Keep os: identities namespaced; no automatic matching to FR/story IDs. Provide explicit resolution/migration tooling only when a human can review evidence and ambiguity.
8. **Clarify settings state.** Show configured future-import format beside each project’s actual imported catalog format and revision. Preserve impact preview, explicit confirmation, actor history, mixed-mode explanation, and warning that old cases are not translated.
9. **Use the committed real fixture for golden coverage.** Add repeatable backend assertions for inventory, diagnostics, identities, proposals/archive separation, reconciliation, and import routing using testdata/openspec; add targeted UI/API journeys for supported pages and explicit unsupported states. This report itself did not run those tests.
10. **Close audit findings before claiming full product support.** First reconcile the route manifest with every page/API consumer, then implement adapters and route-level tests. Keep unsupported integrations (notably ADO transfer and Spec Kit-specific explorers) explicitly identified until designed.

## Audit method and limits

The audit searched frontend routes/components and backend controllers/services for specification-format settings, OpenSpec models, catalog references, Spec Kit parser calls, and consumer declarations. It inspected route handlers, format settings behavior, parser/routing logic, downstream consumers, and test-source inventory. This is a static code audit, not a security penetration test, runtime behavior certification, or full manual UI walk-through. “No direct dependency found” does not prove absence of indirect dependency. User-facing claims should remain at the support level stated above until targeted verification is done.

