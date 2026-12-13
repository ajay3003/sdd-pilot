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

## Readiness engine

The user asked: «we should have a common engine to evaluate readiness». One engine now decides every readiness state. No page or service picks Ready, Ready with limits or Not ready by itself.

**Where it lives:** `AIAssisted/shared/ReadinessEngine.cs`, namespace `BirkNext.Readiness`. It is pure: no I/O and no dependencies.

- `BirkNext.Ui` links it, so `BirkNext.Web` gets it through the kit.
- `BirkNext.Api` links it too.
- `BirkNext.Api.Tests` and `BirkNext.Web.PlaywrightTests` reference both Api and Web, so they see two copies. Neither uses the engine types directly. Engine tests live in `BirkNext.Web.Tests`, which sees one copy.

**Inputs are facts, never a state.** A `ReadinessFact` has:

- `Kind`: `Blocker`, `Limit`, `Info` or `Ok`
- `Area`: one of the `ReadinessAreas` (target, sign-in, scope, engines, sources, evidence, freshness, components, infrastructure, definition, configuration)
- `Label` and an optional `Detail`
- an optional `Fix` (`ReadinessFix`): a label, plus a link (`Href`) or an action id (`ActionId`) that the page handles

**The rule** (`ReadinessEngine.Evaluate(facts, lines, checkedAt, loading)` → `ReadinessEvaluation`):

1. While facts are still loading → **Checking**.
2. Any Blocker → **Not ready**.
3. Otherwise any Limit → **Ready with limits**.
4. Otherwise → **Ready**.

Duplicate facts are said once.

**What the evaluation carries:**

- **The state.**
- **One summary line.** Not ready leads with the first blocker, or the page's `NotReady` line. Ready with limits always starts «Ready with limits» and names every limit, so it is never a bare «Ready». Ready uses the page's `Ready` line.
- **Missing:** blockers first, then limits.
- **Tooltip:** the summary.
- **RunDisabledReason:** the first blocker.
- **CheckedAt.**

The kit renders it:

- `BirkNext.Ui.ReadinessReport.Evaluate(facts, lines, checkedAt)` or `ReadinessReport.Of(evaluation)` makes the report that `ReadinessCard` and `ReadinessPill` show.
- `ReadinessReport.From(needs, …)` still works for simple callers: it turns each need into a Blocker or Limit fact.
- The card renders an `ActionId` fix as a kit Button through `OnFix`. Its «?» links to `/user-guide#klarhet`.

**Shared fact builders** (`ReadinessFacts`), so every tool judges these things the same way:

| Builder | Gives |
|---|---|
| `SignIn(signInRequired, signInConfigured, publicOnly, authHref, "pages"/"calls")` | Uses the effective sign-in requirement (see below). **Ok** only when the environment is really public (`false`). If the requirement is unknown (`null`) or true and sign-in is not configured → **Limit** with «Set up sign-in» (Target Environments › Authentication). If sign-in is configured but the scope is public only → **Limit**. |
| `PartialScope(detail)` | **Limit** (scope) |
| `OptionalCapabilityUnavailable(name, reason)` | **Limit** (engines), one fact per capability |
| `NothingCaptured("pages"/"calls", base)` | **Limit** (evidence): only the base URL is reviewed |
| `Stale(label)`, `SourcesChanged(detail)` | **Limit** (freshness) |
| `RelatedSourceNotIncluded(name, kind, consequence, fix)` | **Limit** (components / infrastructure), with an Add fix |
| `RequiredMissing(area, label)` | **Blocker** |

The effective sign-in requirement is `ToolReadinessPresentation.EffectiveSignInRequired`. It reads `EffectiveAuthentication`, the same source the header's `SignInStatusLight` uses: a configured override, else the current observation, else not determined (`null`).

**How a new page plugs in:**

1. Collect what the page knows on open, read-only, as facts. Use the shared builders where one fits.
2. Call `ReadinessReport.Evaluate(facts, new ReadinessLines(Ready: …), checkedAt)`.
3. Give the same report to `ReadinessPill` and `ReadinessCard`. Every other summary on the page (steps, Run bar) reads that same report.
4. Never map a level to a state in the page.

**Where each tool's levels become facts:** `BirkNext.Web/Services/ToolReadinessPresentation.cs`, once per tool.

**Tests:**

- `ReadinessEngineTests`: the state comes from the facts; ordering; the summary text; one test per builder; the FQR and DR screenshot cases.
- `ToolReadinessPresentationTests`: one or more cases per tool.
- `ToolReadinessPageTests` and `DependencyReviewPageTests.Readiness`: bUnit.
- `ToolReadinessWorkflowTests`: Playwright. The FQR step on the stand-in must show «Ready with limits» in the pill, the card and the Readiness step.

## Limits audit

Bug report (FQR on https://m2lbqa.bufetat.no): the title pill and the card said «Readiness: Ready» (green). On the same page:

- Target and sign-in said «Public only · no sign-in needed» although attended sign-in was not set up.
- What to check said «3 optional unavailable».
- Readiness said «Review scope available: Partial».
- Pages said «No captured pages yet».
- The Run bar said «Public only (partial)».

Below is every way each page could show Ready while its own text showed a limitation, and what was changed.

### Frontend Quality Review

| # | How it showed Ready | Fix |
|---|---|---|
| F1 | Only optional capabilities were unavailable, so `FrontendQualityLandingPresentation.Readiness` returned level **Ready** with the title «Review scope available: Partial». This was the old «neutral, never a warning» rule, now overruled by the user. | That case is now level **Limited**, keeping the title. The record has a new `Limits` list (the unavailable capabilities and configuration warnings, without the counts). The presentation adds a `PartialScope` fact and one limit per capability. Existing tests that asserted the neutral Ready now assert Limited, which is the new requirement. |
| F2 | «Public only» counted as Ready even when the environment requires or may require sign-in and none is set up. The Target step said «no sign-in needed». | `ReadinessFacts.SignIn` with the effective requirement: a Limit with the Authentication fix. The Target step says «Public only · signed-in pages not covered» unless the environment is known to be public. |
| F3 | No captured pages (a page-reading engine is on), so only the Frontend URL is read, but the state was still Ready. | `NothingCaptured("pages")` Limit, with a Browser Discovery fix. |
| F4 | The Readiness step in «Before you run» showed step 3's own title («Ready to review») while the card had limits. | `FrontendQualityWorkflow.Derive(..., report)`: the Readiness step reads the same evaluation and says «Ready with limits». |
| F5 | The Run bar's «(partial)» was derived on its own. | It now reads the same evaluation: «(partial)» exactly when the run has limits. |
| F6 | A run blocker beyond step 3 (live evidence or current page). | Unchanged: still a blocker. |

Not counted as a limit: an engine someone switched off (it works as configured). When no engine that reads pages is on, a missing capture is not a limit either: the run reads the Frontend URL by design.

### API Quality Review

| # | How it showed Ready | Fix |
|---|---|---|
| A1 | Level Ready with «partial contract coverage»: REST contract not available, or GraphQL schema unavailable. The page's own `Decision` already called it «Ready with limitations». | Missing items are limits. «No previous baseline» is Info: a first review is not limited. |
| A2 | No target selected (NeedsReview): Run was unavailable, but the card said «Ready with limits». | Blocker «No API target selected». |
| A3 | No selected target was flagged as needing auth, and no authenticated context was available, on an environment not known to be public. Only public calls were covered, but the state was Ready. | `ReadinessFacts.SignIn(..., "calls")` Limit, unless an auth limit already says it. |

### Integration Quality Review

| # | How it showed Ready | Fix |
|---|---|---|
| I1 | The backend headline was «Ready» while Reasons listed limitations: Azure runtime off with configured sources, an evidence adapter unavailable, stale, unauthorised or failing, consumer groups not configured, or a kind whose domain review is not implemented. | **Backend fix** (`IntegrationReviewEngine`): these now make the headline «Can run with limitations». The presentation maps the headline once. «Cannot run» reasons are blockers, «Can run with limitations» reasons are limits, and «Ready» reasons (for example confirmed consumer mappings) are Info. |

### Performance Test Review

| # | Finding | Fix |
|---|---|---|
| P1 | None found. Server non-blocking items that need attention were already limits, and missing sign-in, engine, target or definition were blockers. | Moved to facts. Behaviour unchanged. |

### Pipeline Review

| # | How it showed Ready | Fix |
|---|---|---|
| R1 | A newer analysed snapshot of the same repository existed while an older one was chosen. The review read old pipelines and the state was Ready. | `Stale` Limit: «A newer snapshot of … exists». |
| R2 | An older CI/CD analyser, or missing Azure DevOps metadata. | Already limits. Unchanged. |

### Dependency Review

The user asked: «Don't we need COMMON packages selected to make it ready?»

| # | How it showed Ready | Fix |
|---|---|---|
| D1 | Only the project was in the review. M2LB.Common and Buf.Meldingsutveksler were imported and offered under «Can be added», but the state was Ready. | A component the project **uses** is a Limit: «X component not included: the project uses it, and the dependencies it brings are not reviewed». «Uses» means the server's reference evidence: a `PackageReference` to a package ID the component publishes, or a `ProjectReference` into it. The fix is a card button that does what the «+ X component» chip does (`include:{repositoryKey}\|{snapshotId}`). A component that only consumes the project's packages is Info, not a limit. |
| D2 | Infrastructure sources offered under «Can be added» did not count. | Infrastructure **linked to this project** is a Limit: another import of the same application (`ApplicationId`, or the project name), with the Infrastructure role or «Infrastructure only». It is the project's own deployment (Terraform), and its pipelines and Renovate config sit with it. Infrastructure imported as a separate project and **not linked** is not a limit. Nothing ties it to this project, and BirkNext has no structured evidence that it deploys the project: the consumer summary is free text. |
| D3 | The «Other evidence» chooser ignored related sources. | In Source mode with a primary snapshot, the chooser gets the same facts. |

«Ready» on DR now means every related imported source the project uses is included and the snapshot is current (no newer snapshot, related sources unchanged since the last review).

~~Nothing is added by default. **Recommendation, not implemented:** consider pre-including the components the project references (PackageReference or ProjectReference evidence) on the landing. The user still removes them with ×. That would make the common case Ready without a click.~~

**Update 2026-12-13: the recommendation is now built** (user approved; branch `feature/dr-default-components`). When a review scope is first set up for a project (no saved choice yet), Dependency Review includes every imported component the project references (PackageReference or ProjectReference evidence) and every infrastructure source linked to the same application with the Infrastructure role. These are exactly the sources D1 and D2 list as limits, so the common case is Ready without a click.

- They show under «In this review» with a note and tooltip such as «Added because M2LB references it», and × removes them.
- The choice is stored per project (keyed by the primary source's repository key) in `DependencyReviewScopeChoices`, in this browser's local storage (`birknext.dr.scope-choices.v1`). The backend stores a review scope only with a run, so this is the frontend store. Local Data Reset clears it.
- A removal is remembered and never re-added automatically. The removed source is a limit again («you removed it from this review; …») with its Add fix.
- A component imported after the choice is not added by itself. It is a limit with the Add fix.
- A component that only consumes the project's packages stays under «Can be added» (Info, not a limit).
- The same rules apply in the «Other evidence» chooser (Source mode): picking a primary applies the project's saved choice, or its defaults on the first setup.
- A stored review shown on open keeps its related sources, and a source it continued without is not added by default.

## Known limits

- The FQR Run button keeps its own disabled reason (`fqr-run-disabled-reason`). The card lists the same blocker as missing, so the two do not contradict each other, but the wording can differ.
- AQR and IQR show no Run button while they are blocked; the card's line and the existing blockers say why.
- The Skolenærvær pack (Norwegian) keeps its own TT02 readiness and run bar. The IQR title pill is the IQR review's readiness.
