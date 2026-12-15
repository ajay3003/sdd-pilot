# OpenSpec UI support audit

**Date:** 2026-12-15  
**Scope:** Frontend and UI-facing format registry for imported Spec Kit and OpenSpec sources, with emphasis on Markdown explorers, manual testing, traceability, review, and dashboards.  
**Method:** Read-only source inspection. No product code was changed and no UI or automated tests were run.

## Executive summary

BirkNext already imports OpenSpec and supports its core test-planning journey. Project Import lets a user choose/detect the source format; System Settings exposes format, consumer support, and read-only OpenSpec reconciliation; Manual Testing has an OpenSpec source panel for the current baseline, active proposals, archive, diagnostics, and source changes. Discovery uses the routed catalog and OpenSpec `os:` requirement keys.

The rest of the UI is not uniformly OpenSpec-aware. The existing Specifications, Plan, and Task explorers use Spec Kit parsers, and several review/report pages are explicitly unsupported or unverified. The current OpenSpec source details are embedded in Manual Testing's overview, rather than exposed through a dedicated explorer. There is also a potential artifact-classification boundary issue: the generic frontend classifier recognizes `spec.md` and `specs/` as Spec Kit specification signals and has no explicit OpenSpec path rule.

**Recommendation:** Keep current Spec Kit behavior intact. Add a parallel OpenSpec UI built around the OpenSpec source model and existing API. Do not reinterpret OpenSpec files as Spec Kit artifacts or rename existing pages in a way that changes their format contract.

## Current UI behavior

| UI surface | Observed behavior | OpenSpec status |
| --- | --- | --- |
| Project Import | The user can choose a specification format for project sources; the import flow also displays detected Spec Kit/OpenSpec/mixed format. | Supported for selecting/routing the format. |
| System Settings → Specification Format | Shows the configured format, impact, consumer-support table, and a read-only OpenSpec reconciliation action. | OpenSpec-aware control and diagnostics surface. |
| Manual Testing → Test Overview | `OpenSpecSourcePanel` shows current requirements/scenarios, requirements without scenarios, active changes, archived changes, source changes, and diagnostics. Proposed requirements are distinguished from the current coverage baseline. | Supported; this is the only substantial OpenSpec source explorer found. |
| Manual Testing → Discover / Plan preparation / Suggested plans | Uses routed discovery and catalog requirement links; OpenSpec capabilities and generated `os:` requirement identities are supported in the core path. Some contextual browser-side specification parsing still uses the Spec Kit explorer service and needs a verified OpenSpec guard. | Core path supported; contextual parsing boundary needs verification. |
| Manual Testing → saved plans, execution, versions | Saved plan and execution records are format-neutral and preserve source identities. | Supported. |
| Technical Testing overview and stages | Reads stored routed discovery rather than independently parsing the specification. | Supported. |
| Specifications Explorer | Uses `SpecExplorerService` and `SpecificationHeader`; it displays an OpenSpec warning and directs users to Test Overview. | Spec Kit-specific; explicitly unsupported for OpenSpec. |
| Plan Explorer and Task Explorer | Use `PlanService` and `TaskExplorerService`; each displays an OpenSpec warning. | Spec Kit-specific; explicitly unsupported for OpenSpec. |
| Implementation Review and Task-to-Spec Alignment | Parse Spec Kit specification/plan/task concepts; each displays an OpenSpec warning. | Explicitly unsupported for OpenSpec. |
| Project Import implementation-gap analysis | Reads Spec Kit `spec.md`/`tasks.md`; OpenSpec files are excluded and the result describes that exclusion. | Explicitly unsupported for OpenSpec. |
| Test Coverage Review, Dashboard, Quality Review, Requirements Traceability, Traceability | Display an OpenSpec warning, but are registered as not verified. These should not be presented as validated OpenSpec metrics until checked against the real fixture. | Not verified. |
| System Understanding; Relationship Review; Test Data; Performance Review; Release Readiness / Delivery Overview / Reports | The in-code format registry marks these not verified for OpenSpec. Some report paths use Spec Kit parsing. | Not verified. |
| Documentation Drift | Compares documentation artifacts and revisions. Its route does not display `OpenSpecFormatNotice`; the consumer registry still groups it under not verified. | Not verified, and the UI does not currently explain that status on this route. |
| Azure DevOps export | The format registry marks OpenSpec transfer/reconciliation preview-only. | Preview-only. |

The authoritative registry is `SpecificationFormatConsumers` in [SpecificationFormatController.cs](../AIAssisted/backend/BirkNext.Api/Controllers/SpecificationFormatController.cs). The visible notice behavior is in [OpenSpecFormatNotice.razor](../AIAssisted/frontend/BirkNext.Web/Components/OpenSpecFormatNotice.razor); the OpenSpec source panel is [OpenSpecSourcePanel.razor](../AIAssisted/frontend/BirkNext.Web/Components/ManualTesting/OpenSpecSourcePanel.razor), included by [ManualTesting.razor](../AIAssisted/frontend/BirkNext.Web/Pages/ManualTesting.razor).

## Confirmed format boundaries and risks

### Existing explorers are Spec Kit readers

The current [Specification Explorer](../AIAssisted/frontend/BirkNext.Web/Pages/SpecificationExplorer.razor), [Plan Explorer](../AIAssisted/frontend/BirkNext.Web/Pages/PlanExplorer.razor), and [Task Explorer](../AIAssisted/frontend/BirkNext.Web/Pages/TaskExplorer.razor) call Spec Kit-oriented parsing services. Their explicit OpenSpec notices are correct: OpenSpec has no equivalent project-level `plan.md` or `constitution.md` contract that these readers can safely assume, and a change's `tasks.md` is not automatically a Spec Kit task plan.

The generic `SampleArtifactClassifier` also runs `SpecExplorerService.Parse` and `TaskExplorerService.Parse` while classifying Markdown and uses names such as `spec.md` and folders such as `specs/` as role signals. It has no OpenSpec-specific branch. Since an OpenSpec source ZIP contains `openspec/specs/<capability>/spec.md` and change-local `tasks.md`, this is a **risk that those files enter generic Spec Kit artifact experiences**. The audit did not execute the UI against the ZIP, so it is not claiming a reproduced misclassification. See [SampleArtifactClassifier.cs](../AIAssisted/frontend/BirkNext.Web/Services/SampleProjects/SampleArtifactClassifier.cs) and [ArtifactPacks.cs](../AIAssisted/frontend/BirkNext.Web/Services/Explorers/ArtifactPacks.cs).

### Supported manual-testing flow has separate context readers

The server-routed OpenSpec model is the authority for current requirements, scenarios, and proposals. However, `ManualTestingDiscover` and `ManualTestingPlan` also call `SpecExplorerService.Parse` to produce browser-side specification context. Requirement options have an OpenSpec catalog substitution in `RequirementLinkPresentation`, but that does not establish that every contextual panel or grouping calculation is accurate. Confirm these callers are guarded or harmless for OpenSpec before labeling the entire UI surface fully supported. See [ManualTestingDiscover.razor](../AIAssisted/frontend/BirkNext.Web/Pages/ManualTestingDiscover.razor), [ManualTestingPlan.razor](../AIAssisted/frontend/BirkNext.Web/Pages/ManualTestingPlan.razor), and [RequirementLinkPresentation.cs](../AIAssisted/frontend/BirkNext.Web/Services/RequirementLinkPresentation.cs).

### OpenSpec warnings are useful but scattered

The shared notice is rendered only on selected pages. Some pages with a not-verified status have a warning; Documentation Drift does not. On warned pages, the notice points to Test Overview, where OpenSpec source information currently lives. That is a reasonable safety net but makes the format-specific UI hard to discover and requires leaving the page to understand why its figures may be incomplete.

## OpenSpec artifacts are not a one-to-one rename of Spec Kit artifacts

OpenSpec's default structure is centered on current capability specs and isolated changes: `openspec/specs/<capability>/spec.md`, `openspec/changes/<change>/proposal.md`, change-local delta specs, and optional `design.md` / `tasks.md`, with completed changes moved under `changes/archive/`. `openspec/config.yaml` declares the schema; project context can be supplied separately. This is not a fixed set of `constitution.md`, project `plan.md`, feature `spec.md`, and project `tasks.md` roles.

Therefore, avoid renaming the current Spec Kit pages to generic labels while retaining their current parser. A rename would imply support the page does not have. Preserve them as Spec Kit experiences, and add OpenSpec-specific views that use the existing routed source model.

## Suggested UI direction

### P1 — Add a dedicated OpenSpec Explorer

Make an OpenSpec route reachable from the project navigation and from every OpenSpec notice. Build it from the existing OpenSpec status/change APIs, not a new browser Markdown parser. Suggested sections:

1. **Current specs:** capabilities, requirements, scenarios, source path, generated BirkNext key, and parser diagnostics.
2. **Active changes:** proposal summary, delta operations, target-resolution/conflict state, design and task artifacts, and checklist progress. Keep these proposed items separate from current coverage.
3. **Archive:** archived proposals and deltas as history, clearly marked as already merged/not part of the current baseline.
4. **Configuration and context:** declared schema and supporting context, with custom-schema limitations stated plainly.

The existing source panel already supplies much of the data; the product gap is a discoverable, navigable explorer with per-artifact details and source links.

### P1 — Keep Spec Kit screens stable; make navigation format-aware

Retain current routes, labels, and parsers for Spec Kit. For OpenSpec projects, offer the OpenSpec Explorer and OpenSpec change view as the primary destinations. Preserve common pages only where their input is truly format-neutral or their OpenSpec behavior has been verified. Do not call OpenSpec `design.md` a Spec Kit plan or treat change-local `tasks.md` as the project task tree.

### P1 — Verify the artifact-discovery and manual-testing edges

Use the committed real fixture at [`testdata/openspec`](../testdata/openspec/) to confirm that generic artifact classification does not leak OpenSpec files into Spec Kit explorers, and that the browser-side context in Discover / Plan preparation does not drop or mislabel OpenSpec data. If the current experience needs the Spec Kit parser for editing/grouping, suppress that subfeature for OpenSpec with a clear explanation while retaining routed discovery and requirement links.

### P2 — Make every shared-page status visible and accurate

For each consumer marked “not verified,” either verify it with an OpenSpec fixture and update its status, or show a clear OpenSpec-specific limitation on that page. Add the same notice pattern to Documentation Drift if it can present specification-backed metrics. Keep “not verified” distinct from “unsupported”; the former means validation is missing, not that the feature is known to fail.

### P2 — Add format-specific regression coverage

When UI work starts, add focused coverage around importing an OpenSpec ZIP, navigating from import/status to the OpenSpec Explorer, separating current and proposed requirements, preserving `os:` links, and keeping Spec Kit pages unchanged. Use the existing small real-data fixture; do not make the full Playwright suite a per-edit gate.

## References

- [OpenSpec concepts](https://github.com/Fission-AI/OpenSpec/blob/main/docs/concepts.md) — current specs, change folders, delta specs, and brownfield-oriented workflow.
- [OpenSpec overview](https://github.com/Fission-AI/OpenSpec/blob/main/docs/overview.md) — baseline, proposal artifacts, and archive lifecycle.
- [OpenSpec getting started](https://github.com/Fission-AI/OpenSpec/blob/main/docs/getting-started.md) — current workflow and project setup.
- [GitHub Spec Kit README](https://github.com/github/spec-kit/blob/main/README.md) — current Spec Kit process and extensible toolkit scope.
- [BirkNext GitHub and OpenSpec support audit](../AIAssisted/docs/birknext-github-openspec-support-audit-2026-12-15.md) — broader repository and provider audit.
