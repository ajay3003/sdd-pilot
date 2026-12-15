# BirkNext GitHub and OpenSpec support audit

**Date:** 2026-12-15  
**Audited code:** `3bbd8cd4` on `feature/openspec-isolated-route` (OpenSpec-specific files were unchanged from the isolated real-data run at `6e945d0b`).  
**Scope:** Static audit of the current repository for Git hosting, GitHub, Azure DevOps, OpenSpec, and their combined workflows.  
**Verification:** No product code changed. The official OpenSpec data was parsed by the BirkNext model builder in one temporary, filtered xUnit harness; no broader test suite or browser/API workflow was run.

## Executive summary

There are three independent concerns in this codebase and they should stay independent:

1. **Source transport/provider:** local Git, GitHub, Azure DevOps Git, or another Git remote.
2. **Specification format:** Spec Kit, OpenSpec, or a mixed repository with both formats.
3. **Delivery/test-management provider:** GitHub APIs, Azure DevOps APIs, or file-based/manual workflows.

GitHub-hosted repositories already work through the generic Git Sources flow when Git and the user's Git credential helper or SSH key can access them. The GitHub-specific API layer does not exist: BirkNext cannot browse GitHub organizations/repos through its API, import delivery snapshots from GitHub API metadata, trace GitHub issues to pull requests, or retrieve Actions run history.

OpenSpec is much further along than a parser prototype. The server has a dedicated import route, source model, stable identities, current/proposed/archived separation, status/reconciliation APIs, and integration with core test planning. However, the server's own format-consumer table records material holes in browser explorers, delivery reporting, implementation-gap analysis, traceability, and quality-review pages. Azure DevOps transfer is intentionally preview-only for OpenSpec catalogs.

**Conclusion:** OpenSpec parsing is available, and GitHub repositories fit the generic Git URL design, but this audit did not verify a live GitHub fetch/auth flow or the combined GitHub-to-OpenSpec import. GitHub API features and several downstream OpenSpec consumers are missing or unverified. The main work is provider APIs and downstream OpenSpec consumers, not a new GitHub-specific OpenSpec parser.

## Real upstream OpenSpec data run

To replace the earlier synthetic-only assessment, the official [Fission-AI/OpenSpec](https://github.com/Fission-AI/OpenSpec) repository's own `openspec/` tree was fetched at commit `3a369962f6b0345c59a553a38c7d1fe4ffe85aa` (2026-12-15). The full upstream tree was used for the real-data model-builder run described below. The checked-in sample at the repository root's `testdata/openspec/` has since been curated to retain all 48 current specs, all six active changes, five representative archived changes, and the built-in `spec-driven` configuration: 121 upstream files plus the local provenance README. It preserves OpenSpec's native `openspec/` root and is not synthetic. Source and refresh details are in [the fixture README](../../testdata/openspec/README.md).

The BirkNext `OpenSpecModelBuilder` was run against the fetched tree via a one-method xUnit harness in an isolated worktree. It passed in under one second. The harness was temporary and was not added to the product/test source. The actual parsed result:

| Inventory | Result |
|---|---:|
| Source files in the full upstream tree used for the audit | 715 |
| Files in the current curated fixture, including README | 122 |
| Input Markdown/config documents classified | 666 |
| Current spec capabilities / requirements / scenarios | 48 / 353 / 1,168 |
| Requirements without scenarios | 0 |
| Active changes / archived changes | 6 / 113 |
| Active deltas | 93: 64 new, 13 resolved, 16 unresolved |
| Supporting documents / unsupported documents | 106 / 0 |
| Built-in schema | `spec-driven`, recognized as BuiltIn |
| Parser diagnostics | 52 total: 25 errors, 27 warnings |

### Findings proven by the live data

1. **One active change does not resolve 16 MODIFIED targets.** All 16 are in `openspec/changes/simplify-skill-installation/`. The new requirement headers differ from the current baseline (`REPLACES ...` labels and other renamed titles). The upstream `openspec/specs/openspec-conventions/spec.md` says MODIFIED must reuse the exact current header and renames must use `## RENAMED Requirements` with explicit FROM/TO. Therefore these are correctly surfaced unresolved changes in this snapshot; BirkNext must not guess their identity or apply them. The user needs to repair the OpenSpec proposal or provide an explicit mapping.
2. **Nine errors are confined to archived historical deltas using older/alternate structure.** Examples are `2025-08-19-add-skip-specs-archive-option`, `2025-08-19-structured-spec-format`, and `2026-02-17-multi-provider-skill-generation`, which contain `## Requirements` rather than current delta operation sections. They do not change current baseline requirements, but they make the historical source reconciliation noisy. Consider treating legacy archive documents as history with a compatibility classification, or report their legacy syntax separately from active-change errors.
3. **Twenty scenario lines are preserved but not converted to test steps.** They are prose/bullets outside the parser's GIVEN/WHEN/THEN/AND syntax and produce `UNSUPPORTED_SCENARIO_LINE`; one additional step outside a scenario is warned. This is honest diagnostics, but generated test planning will not include those lines as structured steps. Add a safe Markdown-to-step interpretation only if product semantics are clear; otherwise require author review.
4. **The real `config.yaml` includes project context and custom `rules`.** BirkNext recognizes `schema: spec-driven` and uses its built-in parser, but `SchemaOf` only reads the top-level schema field. The repository-specific rules (for example Windows path scenarios and instructions to use explicit list lookups) are not interpreted or validated. The UI should distinguish “built-in syntax parsed” from “project rules validated”; currently BuiltIn can be read too broadly as whole-config conformance.

The live tree therefore validates the current baseline parser at meaningful scale, while also confirming that active change identity and historical syntax need explicit handling. It does not prove that GitHub API integration works: the source tree was obtained directly for this audit, and BirkNext's GitHub evidence is still only generic Git URL compatibility.

## Current support matrix

### Git hosting and delivery providers

| Capability | Current state | Evidence / limitation |
|---|---|---|
| Local Git repository import | Supported | Generic `GitSourcesService` inspects local repositories and fetches into a BirkNext-owned cache. It does not rewrite the user's working tree. |
| Remote Git URL import | Supported | Generic Git URL validation and fetch path accepts HTTPS and SSH remotes. The model records a generic `Git` provider and host, rather than a GitHub provider. |
| GitHub HTTPS/SSH repository content | Generic Git path; not provider-verified | A test covers URL canonicalization. Auth delegates to Git Credential Manager/SSH, but no BirkNext test verifies a live GitHub fetch, private-repository access, or remote branch/commit selection. |
| GitHub organization/repository browsing | Missing | No GitHub API client, connection controller, credential store, repository picker, or GitHub-specific contracts found. A user must supply a Git URL. |
| GitHub commit/tree archive through GitHub API | Missing | Git Sources fetches Git refs using Git itself. It does not use GitHub's REST or GraphQL APIs. |
| GitHub pull requests/issues and work-item traceability | Missing | Implementation traceability is concretely Azure DevOps based and its request model uses ADO work item IDs. No GitHub issue/PR provider was found. |
| GitHub Actions static workflow analysis | Partial | `PipelinePlatform.GitHubActions` is recognized by source analysis. This is source-file analysis; it does not include run, job, check, or deployment history. |
| GitHub Actions run/history data | Missing | No GitHub Actions API adapter or run-history UI was found. |
| Headless E2E write to a GitHub repository | Partial through generic Git | Test automation can push its own branch to a generic Git remote with the user's Git credentials. BirkNext creates PR links only for Azure DevOps; GitHub gets no PR link. The form copy/examples currently say Azure DevOps. |
| Azure DevOps Delivery Reporting import | Supported | Dedicated secure connection, organization/project/repository/branch discovery, commit selection, archive preview, and import flow. |
| Azure DevOps Test Plans | Supported, provider-specific | Separate APIs support creation/transfer and result sync, with explicit confirmation for remote writes. GitHub has no directly equivalent native Test Plans product. |
| Azure DevOps Pipelines for Headless E2E | Supported, provider-specific | Variable-group setup and pipeline guidance are explicitly Azure DevOps-specific. GitHub Actions run/results are not integrated. |
| Azure DevOps implementation traceability | Supported, provider-specific | Work items are related to PRs, commits, and changed files by the ADO implementation evidence provider. |

Relevant code: [GitSourcesService.cs](../backend/BirkNext.Api/Services/GitSources/GitSourcesService.cs), [GitOnlySourcesTests.cs](../backend/BirkNext.Api.Tests/GitSources/GitOnlySourcesTests.cs), [GitTestAutomationLinks.cs](../backend/BirkNext.Api/Services/GitSources/GitTestAutomationLinks.cs), [HeadlessE2eContracts.cs](../shared/HeadlessE2eContracts.cs), [GitTestAutomationPanel.razor](../frontend/BirkNext.Web/Components/GitSources/GitTestAutomationPanel.razor), [AdoPipelinesSettings.razor](../frontend/BirkNext.Web/Components/AzureDevOps/AdoPipelinesSettings.razor), [AzureDevOpsConnections.cs](../backend/BirkNext.Api/Services/DeliveryReporting/AzureDevOps/AzureDevOpsConnections.cs), [DeliveryAzureDevOpsController.cs](../backend/BirkNext.Api/Controllers/DeliveryAzureDevOpsController.cs), [AzureDevOpsImplementationEvidenceProvider.cs](../backend/BirkNext.Api/Services/ImplementationTraceability/AzureDevOpsImplementationEvidenceProvider.cs), and [AdoTestPlansController.cs](../backend/BirkNext.Api/Controllers/AdoTestPlansController.cs).

### OpenSpec

| Workflow | Current state | Audit finding |
|---|---|---|
| Import and routing | Supported | `SpecificationProcessingRouter` separates Spec Kit, OpenSpec, and mixed per-module processing. OpenSpec errors are reported; the route does not silently reinterpret OpenSpec proposals as Spec Kit requirements. |
| Source model and lifecycle | Supported with explicit rules | Current baseline, active proposals, and archived changes are separate. Conflicts and unresolved deltas are surfaced. Only the built-in `spec-driven` schema is verified; custom schemas become unverified rather than being executed. |
| Stable identities | Supported with migration caveats | OpenSpec keys are BirkNext-generated `os:` keys. Renames/moves do not silently preserve identity; rename evidence must be explicit. Identity/scope decisions are documented in the OpenSpec audits. |
| Test Overview, discovery, plan preparation, suggested plans, test execution | Supported | These core manual-testing flows consume the server-routed catalog. OpenSpec proposals are separate from current coverage. |
| Technical Testing | Supported | Uses complete server-side discovery and has explicit missing-catalog diagnostics. |
| Server requirement traceability | Supported | Requirement references are checked against the routed catalog and OpenSpec-generated keys. |
| OpenSpec status, source changes, reconciliation/export | Supported | Dedicated read-only status/change/reconciliation endpoints exist. |
| Test Coverage page | Partial / not verified | Server requirement coverage is supported, but the browser view parses with the Spec Kit parser and is explicitly not verified for OpenSpec. |
| Specifications Explorer | Unsupported | The browser explorer uses the Spec Kit parser. The consumer registry directs OpenSpec users to Test Overview and OpenSpec status instead. |
| Project Import implementation-gap analysis | Unsupported | It reads Spec Kit `spec.md`/`tasks.md`; OpenSpec content is excluded and noted. |
| Implementation Review, Task-to-Spec Alignment, Task & Plan Explorer | Unsupported | These parse Spec Kit task/plan documents in the browser; OpenSpec `changes/*/tasks.md` is not treated as a Spec Kit task plan. |
| Artifact Traceability, browser Traceability, Documentation Drift | Not verified | These rely on Spec Kit FR IDs and browser parsing, while OpenSpec requirements have generated `os:` identities. |
| System Understanding; Relationship Review; Test Data; Performance Review | Not verified | No complete OpenSpec validation is recorded for these consumers. |
| Specification/Quality Review and dashboards | Not verified | Current figures derive from browser Spec Kit parsing. |
| Release Readiness, Delivery Overview, Delivery Reports | Not verified | `DeliverySnapshotParser` uses the Spec Kit parser. OpenSpec requirements and change lifecycle are not verified in delivery snapshots. |
| Azure DevOps test-plan transfer | Preview-only | Transfer/reconciliation is blocked for OpenSpec and mixed catalogs; preview/file output remains available. |

The authoritative in-code consumer inventory is [SpecificationFormatController.cs](../backend/BirkNext.Api/Controllers/SpecificationFormatController.cs#L145). The route implementation is [SpecificationProcessingRouter.cs](../backend/BirkNext.Api/Services/Specifications/SpecificationProcessingRouter.cs). Historical implementation and verification reports are [OpenSpec gap audit (2026-12-01)](birknext-openspec-gap-audit-2026-12-01.md), [mixed-format verification (2026-12-01)](birknext-openspec-mixed-format-verification-2026-12-01.md), and [isolated-route implementation (2026-11-27)](birknext-openspec-isolated-route-implementation-2026-11-27.md).

## Combined GitHub × OpenSpec assessment

The two feature axes meet at source import, not at parsing:

- GitHub repository content can use generic Git Sources; this audit did not test a live GitHub clone/fetch through BirkNext.
- Project Import passes repository snapshot documents to the specification router.
- The router processes OpenSpec according to the selected/stored format, or per module in mixed-format mode.
- OpenSpec consumers then use the captured catalog and source model.

Consequently, a GitHub-specific parser would duplicate responsibilities and risk breaking the existing mixed-format guarantees. The combined path is architecturally compatible but unverified end to end. Test it as a matrix: GitHub URL/credentials × Spec Kit, OpenSpec, and mixed repository; plus local Git and ADO Git regressions.

The remaining combined-flow gap is that GitHub API metadata is not available to the OpenSpec lifecycle or delivery views. A generic Git import can supply source files and commit identity, but not GitHub issue/PR associations, review/merge state, checks, release data, or Actions execution evidence.

## Findings, ordered by impact

### P1 — OpenSpec is not end-to-end despite core workflow support

Several high-value pages explicitly remain unsupported or unverified. This can produce inconsistent experiences: a user can import OpenSpec, plan tests against `os:` requirements, and see server-side coverage while a browser-based explorer/report still parses the same files as Spec Kit or does not recognize their identities. The consumer matrix should be treated as a release gate, not only documentation.

**Recommended action:** choose the OpenSpec customer journey first, then close the consumer gaps in that journey. A pragmatic initial journey is import → Test Overview → discovery → plan/run → requirements traceability → delivery snapshot. Make every unsupported page visibly gated or format-aware before claiming general OpenSpec support.

### P1 — GitHub is a transport-compatible source but not a first-class provider

Git URL support covers code access, but users cannot connect an account, enumerate private repositories, or select a repository/branch/commit through BirkNext's API. The single GitHub URL test verifies normalization, not successful authentication, fetch, branch listing, private repository access, or failure UX.

**Recommended action:** add a read-only GitHub provider adapter for repository discovery, ref/commit selection, and archive retrieval only if the picker/API workflow is desired. Retain generic Git Sources as the minimal path.

### P1 — ADO provider logic is split across integration paths

Delivery Reporting uses `AzureDevOpsConnectionStore` with a PAT encrypted using ASP.NET Core Data Protection. Implementation traceability separately uses `AzureDevOpsOptions` and an ADO-specific evidence provider. Test Plans use the delivery connection layer. This is a maintenance and setup consistency concern: a future GitHub integration must avoid copying each independent ADO path into a second parallel stack.

**Recommended action:** define provider-neutral contracts for repository/commit selection and implementation evidence, while keeping provider-specific auth and endpoint adapters behind them. Decide whether the current ADO implementations should converge on a common credential/configuration abstraction before expanding functionality.

### P2 — GitHub traceability needs a domain mapping decision

ADO's model starts with numeric work-item IDs and follows explicit relations to PRs, commits, and changed files. GitHub has issues, pull requests, commits, checks, reviews, and projects, with different ID and linkage semantics. Mapping a GitHub issue to an OpenSpec requirement cannot safely rely on title similarity. The current OpenSpec identity (`os:`) is generated by BirkNext and is not a source-authored GitHub issue key.

**Recommended action:** define the relationship policy before building UI: explicit issue/PR links, configured labels/branches, or a user-confirmed mapping. Keep inferred links distinguishable from confirmed links, matching the existing evidence confidence semantics.

### P2 — No native GitHub equivalent to ADO Test Plans is defined

GitHub issues/projects and Actions do not directly reproduce ADO Test Plans suites, test cases, and run results. A provider implementation should not pretend that an issue or workflow run is a test plan.

**Recommended action:** keep BirkNext's test plans/results as canonical. If needed, add explicit exports to Markdown/CSV or a GitHub issue template/action workflow as a separate, confirmed operation; define result round-tripping as a distinct capability.

### P2 — OpenSpec change lifecycle must remain distinct from requirement baseline

The current OpenSpec design correctly keeps `changes/` proposals and archives out of current requirement coverage. Any new GitHub PR/change integration should preserve this boundary: an OpenSpec change in a PR is a proposal, not an accepted current baseline. Merging a PR is not by itself proof that the OpenSpec change was archived/applied correctly.

**Recommended action:** link PR evidence to the OpenSpec change identity (`osc:`) and expose proposal state separately. Do not auto-accept deltas or rewrite requirement identities on merge.

### P2 — OpenSpec parser support is schema/version bounded

The documented behavior verifies the built-in `spec-driven` schema and reports custom schemas as unknown/unverified. OpenSpec evolves independently; parser behavior and schema assumptions require versioned fixtures and clear diagnostics. The current historical reports also state that real-project validation was not yet performed (synthetic fixtures were used at that time).

**Recommended action:** validate against a representative real OpenSpec repository and current CLI/schema fixtures; record supported OpenSpec versions/schema explicitly. Keep unknown custom schemas non-executable and visibly unverified.

## Recommended architecture and delivery sequence

1. **Declare a capability matrix.** Keep SCM provider, specification format, delivery provider, and test-management provider separate. Add provider-neutral interfaces only where current workflows share real concepts.
2. **Close an OpenSpec vertical slice.** Pick one important user path, make downstream views consume the server catalog, and add UI gates for unsupported consumers. Verify both OpenSpec-only and mixed repositories.
3. **Add GitHub read-only repository API support if needed.** Start with account/organization auth, repo listing, branch/tag/commit listing, immutable commit resolution, and exact archive retrieval. Keep user-triggered operations bounded and read-only.
4. **Add GitHub delivery evidence.** Model issues, pull requests, commits, changed files, reviews, and checks separately from ADO work items. Add explicit source identity and confidence; do not conflate GitHub issue IDs with OpenSpec `os:` keys.
5. **Add Actions run history separately.** Preserve existing static YAML analysis; retrieve workflow/run/check data only through a separately permissioned provider capability.
6. **Decide test-management interoperability.** Keep BirkNext tests canonical until a specific GitHub export/result contract is agreed.
7. **Verify the provider × format matrix with loopback fakes.** No live organization should be needed for CI. Cover public/private auth failures, pagination/rate limits, commit immutability, mixed formats, malformed/unknown OpenSpec schemas, and provider-neutral traceability.

## Audit limits

This audit verified the OpenSpec model builder against the fetched public OpenSpec tree, but it did not verify the full import API, UI consumers, GitHub authentication, or GitHub API integrations. The older OpenSpec verification report is dated 2026-12-02 and is historical evidence only. No Azure DevOps organization was contacted.
