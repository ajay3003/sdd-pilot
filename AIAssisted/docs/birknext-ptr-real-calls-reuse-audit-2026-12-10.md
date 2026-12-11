# Audit: can Performance Test Review reuse API Quality Review → Real calls? (2026-12-10)

Question (user): «Just think about Performance Review page.. can we reuse AQR > real call there ?? Audit». The user added two screenshots of Performance Test Review (M2LB, QA, «Baseline check» draft) to the audit.

Nothing was changed. This document is the audit and the recommendation.

## Short answer

**Yes, but not by embedding the Real calls workspace.**

- Performance Test Review (PTR) already reads the same captured traffic as Real calls (Endpoint Discovery feeds its «Live Discovery»).
- It reads it *without* the rules Real calls added on 2026-12-10, and that is why the screenshots look noisy.
- The rules belong in shared code that both pages use. The Real calls *workspace* itself (edit and resend, save, groups) should stay in API Quality Review (AQR).

## What PTR is today

- **The page:** `Pages/PerformanceTestReview.razor`, with tabs Overview, Define (Scenario, Workload, Thresholds, Resources), Execute (Readiness, Run) and Analyze (Results, Compare, History).
- **It sends load:** k6 runs in a Podman container (`K6ContainerProvider`, `PerformanceTestExecutionService`, `PerformanceTestSafety`).
- **Where steps come from:** `PerformanceScenarioBuilder` has three sources: Live Discovery (`ObservedNetworkEndpoint` from Endpoint Discovery), Declared contracts and Manual.
- **Authentication:** the Target Environment's API credential. Attended sign-in cannot be used by the load generator.

## What Real calls has that PTR could use

- **Per-call timing:** `ObservedCall.Timing` has connect, send, wait (time to first byte), download and total.
- **Sizes:** header and body, on the wire and decoded.
- **The request:** method, URL, headers (masked), body, GraphQL query, variables, operation and status.
- **Saved calls:** `SavedCall` (in `saved-calls.json`, no token) adds group, tags and note.
- **Statistics:** median, P90 and P95 per endpoint already exist in `Services/CallInspection.cs` (`EndpointStats`), used by the Call inspector.
- **Grouping and noise:** `RealCallGrouping` gives REST/GraphQL grouping per API and hides the app's own files and pages.

## What the screenshots show (findings)

| # | Finding | Seen in | Cause | Fix by reuse |
|---|---|---|---|---|
| F1 | **The same operation is listed 2–3 times.** `GET …/users/{userId}/accesses` appears twice (AutorisasjonService API and M2LB Proxy contract), `getEmergencyAccesses` twice, `searchBarn` three times (schema, schema, schema.snapshot). | Live Discovery list | One card per *contract variant*, not per operation. | One card per operation, with the contract variants inside it («Contract variants disagree» becomes a choice on that card). Same principle as Real calls folding repeats. |
| F2 | **`GET /person` (HTTP 304, «Observed only») is offered as a load-test step** and was auto-added as step 3. | Candidates and Scenario steps | `/person` is the M2LB frontend's own page (a 304 from the app), not an API. | Use the Real calls noise rule (the app's own files and pages hidden; «Show technical/background endpoints» already exists but missed it). |
| F3 | **«Authentication: Bearer observed · configuration missing» on every API**, while the scenario default is «None». | All candidates, Scenario authentication | PTR only knows the Target Environment API credential; the sign-in per API that AQR got on 2026-12-10 is not used. | Show the AQR sign-in state per API («signed in as … in AQR») and say plainly that load tests need a service credential, because a person's sign-in cannot be used for load. This is the biggest blocker to running M2LB at all. |
| F4 | **No latency in the list:** «seen 15 times · HTTP 200», but not how fast. | Every candidate card | PTR shows counts only; the samples are already loaded. | Show «observed p50 / p95 · n» per operation (from `EndpointStats`), and use it to suggest Thresholds. |
| F5 | **Dynamic parameter `userId` «not configured»**, although real calls carried real ids. | Step 1 «Parameters & Test Data» | PTR does not look at captured values. | Offer «Use a value from a saved real call» → create Test Data (masked and approved; never copied silently). |
| F6 | **REST and GraphQL cannot be in one scenario** («This definition contains REST steps. Create a GraphQL definition»). | getEmergencyAccesses, searchBarn | A definition is either REST or GraphQL. | Not a reuse question, but real M2LB flows mix both (Real calls groups both). Worth a separate decision. |
| F7 | **`searchBarn` is a «Conflict»:** input-object variables are not supported by the load generator. | searchBarn cards | k6 script builder supports scalar variables only. | Separate fix in `K6ScriptAndSummary` (pass the variables JSON as is). Saved real calls hold exactly such variables. |
| F8 | **The page is the old UI:** radio buttons, small fonts and plain lists, unlike the UI kit pages. | Whole page | Not migrated to BirkNext.Ui yet. | Part of the UI kit migration (already on the list). |

## Reuse options

| Option | What | Effort | Risk | Recommendation |
|---|---|---|---|---|
| A | Move noise, grouping and statistics rules to `shared/` and use them in both pages (fixes F1, F2, F4) | S–M | Low (read-only) | **Do first** |
| B | «Saved real calls» as a fourth step source in the scenario builder, via a strict converter: method, path and GraphQL document kept; headers, cookies and tokens dropped; values become Test Data aliases; queries only unless the tester confirms a mutation (fixes F5, helps F7) | M | Medium (must never carry secrets; mutations under load) | **Second** |
| C | Show the AQR sign-in state per API and explain the service credential need (F3) | S | Low | With A |
| D | Embed the Real calls workspace read-only as a picker | M | Needs a running proxy session; overlaps Live Discovery; resend on a load page confuses | No |
| E | Generate a k6/JMeter script directly from saved calls | L | Leaks captured headers; replays mutations at load; bypasses `PerformanceTestSafety` | No |

## Duplication found

- **Latency statistics** are computed twice: `CallInspection.Stats` and `shared/PerformanceBaselineRegression.cs`.
- **Two «observed operation» groupings:** `RealCallGrouping` in AQR and `PerformanceScenarioEngine` in PTR.
- Both pages bind the environment the same way (`ActiveProfileOrNull`) and share `GraphQlDocumentNormalizer` / `ObservedGraphQlDocuments`.

## Suggested order

1. A + C: shared rules, one card per operation, app pages hidden, observed p50/p95, sign-in state.
2. B: saved real calls as a step source, with the strict converter and Test Data.
3. Separate decisions: F6 (mixed REST + GraphQL scenario), F7 (input-object variables in k6) and F8 (UI kit migration of the page).
