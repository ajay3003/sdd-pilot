# UI Test Automation from test plans — 2026-12-04

## Why

Audit finding: the Critical E2E page made its own suggestions from UI source and knew nothing of the test plans generated and curated in
Manual Testing. Two lists of "what to test in the UI" lived side by side, with no shared identity and no way to see in a test plan that a
case had been automated.

## Decisions (user)

- The page is **browser-only** and renamed **UI Test Automation** (`/ui-test-automation`; `/critical-e2e-regression` redirects). The API
  mode (`AutomatedIntegration`) is retired: stored API flows read as *API flows are not supported* and never run or count as coverage. API
  end-to-end behaviour belongs to Integration Testing.
- A **test plan dropdown** lists every active Manual Testing plan (plus archived/deleted plans that still have chosen items).
- What to automate: **only a scenario, only a test case, or a scenario and individual test cases under it**. Each is its own link.
- **Status rule** (derived, never stored): Planned → In progress → Automated (current flow version passed) → Needs check.
  *Mark automated* is allowed only when a flow is linked.
- Status is shown in Manual Testing (Norwegian badges); UI Test Automation is the only place it is changed.
- No new branch; tests created but **not run** (user instruction).

## What was built

| Area | Change |
| --- | --- |
| Contracts | `shared/UiTestAutomationContracts.cs`: links, statuses, plan view, `AutomationLinkRules` (status, candidacy, labels, fingerprint) |
| Storage | `App_Data/critical-e2e/automation-links.json` (`AutomationLinkStore`), in managed file stores and Local Data Reset |
| Backend | `UiTestAutomationService` + `api/ui-test-automation` (plans, plan, status, link, link flow, create flow, confirm, unlink, links of a flow) |
| Plans | `TestPlanSuggestionService.Automation.cs` reads plans incl. archived/deleted; plans are never written |
| Page | `UiTestAutomationPlans` panel: plan select, scenario/case tree with candidacy, suited-only filter, per-item status and actions |
| Create flow | Disabled Diagnostic browser flow from the test case (steps + expected result in the description, Test Data aliases/assets carried) |
| Manual Testing | `mtp-scenario-automation` / `mtp-case-automation` badges; worst status over environments wins; tooltip lists each environment |
| Browser-only | Mode select, integration step fields, integration engine, API identity capability and the integration executors removed |
| Discovery | UI-source scenarios now carry *already automated* coverage (`ui-automation:` associations) from flows that cover them |
| Identity | Suggestion reviews keyed by the stable cross-import `UiSourceIdentity` (legacy records migrate on save) |
| Wording | Route/labels renamed across navigation, handoffs, guide and specialist texts; internal ids (`critical-e2e-regression` review id) kept |
| Guide | *Automate from a test plan* subsection in Suggested E2E tests (`#automate-from-test-plan`) |

### Archive, delete, reset

- **Archived plan**: links and status kept; nothing new can be chosen until restored.
- **Deleted plan**: flows stay; links show *Needs check* and can be unlinked.
- **Local Data Reset**: flows, run history and automation links are cleared together; test plans follow the reset's own options.

### Authentication and Test Data

- Attended only: runs use the person's own browser session via the Edge Companion. The runtime authentication card states that running with
  the automation identity is not implemented; unattended login is used only by Frontend Quality Review engines.
- Test Data: aliases/assets are checked before each run and resolved per run, never logged; a flow created from a test case carries that
  case's Test Data links.

## Tests (created, not run)

- `BirkNext.Api.Tests/Services/CriticalE2E/UiTestAutomationTests.cs` — status rule, candidacy (incl. Teknisk/Begge), plan tree (scenario and
  case are separate targets, orphaned links, case edit leaves the scenario fingerprint), Test Data carry-over, store persistence.
- `BirkNext.Web.Tests/Pages/UiTestAutomationPlansTests.cs` — scenario + case chosen together, case alone, suited filter, no *Mark automated*
  without a flow, archived/deleted notes, missing service.
- `BirkNext.Web.Tests/Services/PlanAutomationPresentationTests.cs` — badge selection, priority, Norwegian labels.
- Updated: coverage (API flows unsupported), persistence ownership, release readiness hrefs, route/label strings, flow editor mode test.
- Deleted: `IntegrationStepExecutorTests.cs` (with the executor).

Both test projects **build**; none of the suites were run.

## Gaps / not done

1. **Tests not run** — run the backend and frontend suites (shard the backend suite) before release.
2. **No browser walkthrough** — the panel, create-flow → editor hand-off and Manual Testing badges were not exercised in a running app.
3. **Cross-page review sharing** — suggestion reviews now use a stable identity, but a review in *Suggested tests* is not yet shown on the
   matching Manual Testing scenario (and vice versa).
4. **Full E2E status vocabulary** — the panel shows the plan's type, method and Manuell/Teknisk/Begge, not the full `E2ERules` status.
5. **Unattended runs** — not supported (automation identity not implemented); flows run attended only.
6. Stored API flows from before this change remain as data (unsupported, not deleted); delete them manually if no longer wanted.
