# Performance Test Review: reuse of AQR → Real calls (delivery, 2026-12-10)

Follows the audit `birknext-ptr-real-calls-reuse-audit-2026-12-10.md` (findings F1–F8, options A–E).

Requests covered:
- «Go ahead based on your suggestions … use shared birknext.ui kit»;
- «Remember Performance review uses K6»;
- «Add filters like testplans page.. search possibility.. grouping... report as in AQR»;
- «Use AQR as example for PTR»;
- «PTR should be somewhat similar to AQR > Real calls».

## 1. What was built

| Audit item | Change | Where |
|---|---|---|
| F4 / option A | **Observed p50 / p95 per operation** from the proxy samples. The chip reads «Observed p50 … · p95 … (n)», with a tooltip saying this is a single-user baseline and not a load result. Each group shows its slowest p95. One percentile rule, `ObservedLatency`, is shared with the Call inspector. | `shared/LocalHttpsProxyContracts.cs`, `ScenarioObservation`, `CallInspection.Percentile` |
| F1 | **One card per operation.** Declared variants of the same method + path, or GraphQL kind + name, merge into the best-ranked one. The card says «also in …»; any variant counts as «already in the scenario» (`VariantKeys`). | `PerformanceScenarioEngine.MergeVariants` / `VariantKey`, builder `StepOf` |
| F2 | **The application's own pages are not APIs.** A non-REST/GraphQL path, or a path other calls were made from (and not under `/api/`), is Technical / background. It is hidden by default and never auto-drafted, and the reason is given. | `Build` (`ApplicationPage`), `Finish` |
| F3 / option C | **Authentication says why.** «configuration missing — k6 needs the Target Environment API credential; a person's sign-in (API Quality Review) cannot run under load». | builder `AuthState` |
| Option B | **«Saved real calls» as a fourth source.** The calls saved in AQR → Real calls are listed and become k6 steps through a strict converter. It keeps method, templated path, query names and the GraphQL document; values become `{placeholders}`; headers, cookies and the sign-in are never copied. GET and GraphQL queries are accepted; a REST POST is accepted only after the tester ticks «only reads»; PUT/PATCH/DELETE and mutations are refused with the reason. | `SavedCallSteps` (shared), `PerformanceSavedCallsSource.razor` |
| «like AQR > Real calls» | Sections **REST APIs / GraphQL APIs / Technical / background**, with one group per API inside each (declared: the contract; observed REST: the Real calls API area). The first group is open, or all of them when the list is 10 or shorter. The arrow opens and closes a group, «Show all groups» opens all, and a search opens the matching groups. Only open groups render their cards. HTTP status tooltips use the Real calls meanings. | `PerformanceScenarioBuilder.razor` |
| «filters like testplans page» | The kit's **ToggleGroup** filters with counts (status, evidence/protocol), the existing search, and the kit's **Pagination** (10 per group) in place of «Show more». | builder |
| «report as in AQR» | **Export → «HTML report of the selected run»** in the page header, as in AQR. It has the summary, verdict, thresholds (expected / measured / why), steps, status codes with meanings, baseline comparison and limitations. It holds metrics only. | `Services/PerformanceRunReport.cs`, `PerformanceTestReview.razor` |
| UI kit | New `Pagination` (also used by Automated testplans and «Testplans checked by API review») and `EnumSelect`, both in the gallery. | `BirkNext.Ui` |
| Guide | Performance Test Review: the k6 note, the list «works like Real calls», one card per operation, observed p50/p95, app pages, authentication, «Saved real calls as k6 steps», «Report of a run». | `GuideTesting.razor` (`#performance-saved-calls`, `#performance-report`) |

## 2. Verification

See the status lines at the end of this file, filled in after the runs.

New tests are in `PerformanceRealCallsReuseTests` (10 tests):
- the percentile rule;
- the variant merge;
- GET / GraphQL / POST conversion with no value, header or token in the step JSON;
- refusals;
- the saved-calls source (grouping, refused reason, add, filter, the arrow);
- the HTML report.

Existing builder tests were updated for the kit filters, grouping and the k6 authentication text.

## 3. Gaps and limitations

1. **F7 is not done: input-object GraphQL variables** (for example `searchBarn`) are still a «Conflict» in the k6 script builder. A saved call's variables now become top-level placeholders only (`{"filter":"{filter}"}`), so a nested object must be mapped as one Test Data value. Fixing it needs `K6ScriptAndSummary` to pass a JSON object as is.
2. **F6 is not done: REST and GraphQL in one scenario.** A definition is still one or the other. Adding a saved GraphQL call to an empty scenario makes it a GraphQL definition; adding one to a REST scenario is blocked by the existing rule. This needs a product decision.
3. **F5 is not done: «use a value from a saved real call» as Test Data.** Placeholders from saved calls must be mapped to Test Data by hand. Values are never copied, by design.
4. **Saved calls are per Target Environment profile.** PTR lists the saved calls of its own environment id. If AQR saved them under a different profile, the list is empty. No cross-profile picker was added.
5. **The application-page rule is a heuristic.** It uses «a path other calls were made from, not under /api/». An API whose path equals a page path and has no `/api/` prefix would be hidden, but it can still be shown with «Show technical/background endpoints».
6. **Observed latency is a single-user baseline** through the proxy, which adds a little time. Thresholds are not filled automatically: the chip only informs.
7. **Grouping by API area:** observed REST APIs without a contract are grouped by the Real calls API area. A service with many path roots shows many small groups; «Show all groups» helps.
8. **The PTR page is otherwise still the old UI (F8).** Only the operation list, the saved-calls source and the export use kit components. Tabs, workload, thresholds and results are not migrated.
9. **Two pagers exist.** The older Norwegian numbered `Pager` (Sporbarhet, `Shared/Components/Results`) was not moved to the kit; the new kit one is `Pagination`. They should become one.
10. **The report has no charts** (no latency-over-time graph) and no PDF/JSON option. HTML only, like the AQR export's default.
11. **Not verified in a live k6 run.** The converted steps are covered by unit tests and the backend PerformanceTestSafety tests, but no Podman/k6 run was started against QA from a saved call in this session.
12. **No new Playwright journey for PTR.** bUnit covers the new list and source. The existing PTR browser journeys were not rerun (see the status lines).
13. **Playwright core journeys fail at «move the case into a sub-group»** (Manuell and Teknisk testing, step 9). The case stays in «Planlagte scenarioer» after the reload. The same failure happens on the last pushed commit (a1f396d4) without today's changes, so it predates this work. One PUT of the plan in that step ends «Unexpected end of request content» (400) in the API log, which suggests an overlapping save from the browser. Not fixed; it needs its own investigation.
14. **AutomatedTestplanToolWorkflowTests «Automated API testplan with test data …» is flaky.** It failed once waiting for «US 52881» in Automated testplans (4 min) and passed on the rerun.

## Status lines (2026-12-11)

| Run | Result |
|---|---|
| Web (bUnit), full suite | 11 090 passed, 4 failed. Two were real and are fixed: the kit colour token, and the Spinner in place of «Loading…» text; the old-UI baseline is lower (3 → 1 raw buttons). Two AQR page timing tests passed on rerun. Afterwards: UiTemplate + AQR + Guide + PTR filters, 224/224 and 173/173 |
| Web, Performance + UI kit + testplan panels | 399/399 (one flaky failure passed on rerun) |
| Backend: Performance, LocalHttpsProxy, SavedCall | 1019/1019 passed |
| Playwright: PTR, ApiReviewChecked, AqrRealCalls, AutomatedTestplanTool, CoreTesterJourney | 9 passed, 1 skipped (PTR k6 run needs `-Performance`), 3 failed. AutomatedTestplanTool passed on rerun; the 2 core journeys fail the same way on a1f396d4 (gap 13) |
