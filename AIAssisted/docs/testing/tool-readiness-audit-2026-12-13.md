# Tool readiness audit — 2026-12-13

Goal: every page under the **Verktøy** menu shows its readiness clearly, and in the same way.

The rule stays the same as before: a real review never runs automatically, because it touches QA or is heavy.

On open, each page runs a **read-only** readiness check. The check never calls the target environment and never saves anything. Anything that touches the target runs only when the user clicks.

## Inventory

The list comes from `NavigationCatalog` (section `tools`) and `WorkspaceViews.ToolRoutes`. The sidebar groups `tt-tools`, `tl-tools`, `dev-tools` and `arch-tools` are subsets of it.

| Menu entry | Route | Also contains | Readiness covered |
|---|---|---|---|
| API Quality Review | `/api-quality-review` | Tabs: Review real calls, Automated testplans (Kode 6/7 testplan), Testplans checked by API review, **Contract checks** (the former Contract Testing) | Yes: pill on every tab, card in the Review tab |
| Integration Quality Review | `/integration-quality-review` | Tabs: Review, Setup & Evidence, **Skolenærvær** pack | Yes: pill on every tab, card in Review. The Skolenærvær pack keeps its own Norwegian readiness (TT02 decision A–E and the run bar) |
| Frontend Quality Review | `/frontend-quality-review` | Tab: Automated testplans | Yes |
| Performance Test Review | `/performance-test-review` | Tabs: Load tests (list and editor), Real calls, Automated testplans | Yes: per load test, on the list, and as a column in the list |
| Pipeline Review | `/pipeline-review` | Tab: Testplans | Yes |
| Dependency Review | `/dependency-review` | Project landing and «Other evidence» chooser | Yes: both views |

The menu has no other entries. Contract checks, Kode 6/7 and Skolenærvær are tabs of the pages above, so the page's title pill covers them.

## What readiness means per tool

### API Quality Review

**On open (read-only):** the existing staged assessment. It reads:

- the active Target Environment
- the runtime evidence captured by the local proxy and stored history (no new requests)
- the API targets, sign-in capabilities, schema artifacts, contract bindings and authorization inputs

**States:**

- Blocked → Not ready. The blockers are the targets' blockers, with the fix action.
- Limited and Needs review → Ready with limits.
- Ready → Ready.
- While the assessment runs → Checking.
- A failed assessment → Not ready, with "could not be checked".

**Latest saved:** the newest entry in this browser's review history.

**Click only:**

- Run API Quality Review
- the optional active checks
- resending calls

### Integration Quality Review

**On open (read-only):** the backend readiness, which is a set of GETs (catalog, bindings, scoped readiness, contract pair, history). Nothing is contacted before the run.

The page also does a one-time `import-legacy` POST of integrations still kept in the browser. That POST goes to the BirkNext backend, not to the target. It is existing behaviour and is noted here.

**States:**

- No enabled integration → Not ready, linking to the Integration Catalog.
- `CanRun = false` → Not ready, with the reasons.
- `Headline == "Ready"` → Ready.
- Otherwise → Ready with limits, with the limitations.

**Latest saved:** the newest stored IQR run, showing its outcome, topics and findings.

**Click only:** Run review and the active verification tests.

### Frontend Quality Review

**On open (read-only):** the step 3 readiness, which covers:

- target and URL
- enabled engines
- engine status from the BirkNext API (`POST api/frontend-quality-engines/status`, the deployment policy and engine runtime probe; it never calls the site)
- sign-in capabilities
- recorded browser evidence

A run blocker beyond step 3 (live evidence required, current page) is listed as missing, so the card never says Ready while Run is disabled.

**Latest saved:** the newest entry in this browser's FQR history, showing its disposition and number of issues.

**Click only:** Run review, which sends the engines to the site.

### Performance Test Review

**On open (read-only), for each load test:**

- **Definition complete:** `DraftIssues`. Not saved yet and unsaved changes also block.
- **Target URL:** missing, or a Production environment, blocks.
- **Engine:** k6 availability from the overview.
- **Sign-in:** the steps whose authentication requirement is missing.
- **The stored readiness:** `GET definitions/{id}/readiness`, which reuses the last network evidence. Its blockers block. Its non-blocking items that need attention become limits.

**List view:** a shared card (target and engine) plus a readiness column per load test, computed from the stored definition and the engine.

**Latest saved:** the newest run of the load test, showing its version, state and verdict.

**Click only:**

- **Check readiness:** one bounded GET from the k6 container.
- **Check network:** one GET of the target origin.
- **Run test.**

### Pipeline Review

**On open (read-only):** the review is read from the stored Source Analysis snapshot. It is a GET, recomputed on every open; nothing is saved and nothing is contacted.

**States:**

- Not ready:
  - Source Analysis is turned off
  - there is no snapshot
  - the CI/CD analysis failed
  - the review needs a refresh
  - there are no pipeline definitions
- Ready with limits:
  - the CI/CD analyser is older than required (the «Needs refresh» caution)
  - Azure DevOps metadata was asked for but is missing

**Latest saved:** the snapshot's Source Analysis, by name and date. Pipeline Review itself stores no review.

**Click only:** changing the snapshot, and the Azure DevOps metadata switch.

### Dependency Review

**On open (read-only):** the project's newest source snapshot and the related sources, the stored review of that snapshot, and the history. It shows:

- **Sources:** the repository plus the related sources.
- **Last reviewed:** the stored review of the landing snapshot, or of an older snapshot of the same repository.
- **Changed since:** a newer snapshot was analysed after the last review, or related sources were added or removed.

**States:**

- Ready, not reviewed yet.
- Ready, last reviewed at a given time.
- Ready with limits, when the sources changed since the last review.
- Not ready, when there is no dependency evidence or no source.

The «Other evidence» chooser uses the existing `DependencyReviewReadiness.NextStep`.

**Latest saved:** the review shown, or the repository's earlier review, showing its findings.

**Click only:** Review, Review again, and the other evidence runs.

## One component, the same everywhere

The kit pieces live in `frontend/BirkNext.Ui`:

- `ReadinessReport` (in `Readiness.cs`). The state is derived from the items, so the pill, the card and Run cannot contradict each other:
  - a blocker → Not ready
  - only limits → Ready with limits
  - nothing → Ready
  - Checking while the read-only check runs
- `ReadinessCard`:
  - a coloured left border and icon in the state's tone: Ready success, Ready with limits warning, Not ready danger, Checking info
  - the state and one plain line
  - «checked HH:mm» and «Check again», which is read-only
  - «What's missing» and «Limits», shown with a kit Details (open by default when Not ready, then the user's own choice) and fix links
  - «Latest saved»
- `ReadinessPill`: a kit `StatusPill` with the same tones and icon. Its tooltip is the readiness line. Clicking it scrolls to the card, opens it and focuses it, through a shared `ReadinessAnchor`.
- `PageTitleRow`: the title row's h1, with a **Status** slot. The app's `PageHeader` renders its title through it when a Status is given. Pipeline Review and Performance Test Review, which have their own headers, use it directly.

The page adapters are in `BirkNext.Web/Services/ToolReadinessPresentation.cs`.

**Placement:** the card sits at the top of the setup, directly above Run:

- AQR: above the run decision
- FQR: above the Run bar
- IQR: above Run review
- PTR: above the next step on Overview, and at the top of the list
- Pipeline: above the snapshot choice
- DR: above «Review …» and above the chooser's next action

`PageLayoutOrderTests` guards these positions.

## Tests

- **bUnit:**
  - `ReadinessKitTests` (the card, the pill, the title row and the gallery)
  - `ToolReadinessPresentationTests`
  - `ToolReadinessPageTests` (AQR, FQR, IQR)
  - `PerformanceTestReviewPageTests.Readiness`, `PipelineReviewPageTests.Readiness`, `DependencyReviewPageTests.Readiness`
- **PageLayoutOrderTests:** a «readiness above Run» row per page, the title-pill check per tool page, and the tool-route list.
- **Playwright:** `ToolReadinessWorkflowTests`, with one step per tool on the local stand-in stack. Each step checks that the card shows after open with a state other than Checking, that the pill and the card agree (state, and tooltip = line), that a pill click focuses the card, and that the render is stable. A final step checks that the target stand-in received no request.

## Known limits

- The FQR Run button keeps its own disabled reason (`fqr-run-disabled-reason`). The card lists the same blocker as missing, so the two do not contradict each other, but the wording can differ.
- AQR and IQR show no Run button while they are blocked; the card's line and the existing blockers say why.
- The Skolenærvær pack (Norwegian) keeps its own TT02 readiness and run bar. The IQR title pill is the IQR review's readiness.
