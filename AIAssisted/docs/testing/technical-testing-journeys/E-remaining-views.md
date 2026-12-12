# E — Remaining views: Technical Testing, tool views, System Settings sections

Agent E, 2026-12-11. Three new browser journeys (Playwright, isolated stack by `scripts/run-workflow-tests.ps1`), each step screenshotted.
Every step runs even when an earlier one fails (`Fixtures/JourneySteps.cs` records PASS/FAIL per step, a page error during a step fails it,
and the test asserts at the end that every step passed — no assertion is softened, failures are only collected so the report sees all of them).

Screenshots: `%TEMP%\birknext-shots\E\<name>.png` (the runner does not set `BIRKNEXT_PLAYWRIGHT_SHOTS`).
Logs: `%TEMP%\birknext-wf-E\logs`, trx: `%TEMP%\birknext-wf-E\results` (run 2: `%TEMP%\birknext-wf-E2\…`).

## Runs

| Run | Command | Started | Result |
|---|---|---|---|
| 1 | `powershell -NoProfile -Command "& 'C:\Users\ajaan\source\sdd-repos\BirkNext\scripts\run-workflow-tests.ps1' -OutDir \"$env:TEMP\birknext-wf-E\" -Classes TechnicalTestingViewsWorkflowTests,ToolViewsWorkflowTests,SystemSettingsSectionsWorkflowTests"` (`-Command` instead of `-File` so `-Classes` receives an array) | 18:21 | publish 18:21–18:44 (~23 min); SystemSettingsSections **Failed** (38/42 steps, 10 m 24 s); TechnicalTestingViews **Passed** (17/17, 3 m 44 s); ToolViews: see below |
| 2 | same, `-OutDir "$env:TEMP\birknext-wf-E2" -Classes SystemSettingsSectionsWorkflowTests` (new publish: carries the product fix) | 19:09 | see below |

Run 1 overall: 18:21–19:15 (~54 min), runner verdict «WORKFLOW TESTS FAILED» (only because of SystemSettingsSections); trx outcomes:
TechnicalTestingViews Passed, ToolViews **Passed** (14/14, 2 m 24 s), SystemSettingsSections Failed. Database dropped by the runner.

## 2. ToolViewsWorkflowTests — run 1: PASSED (14/14, 2 m 24 s, no page errors)

Setup: `ContractStandIn` started; active Target Environment «Views stand-in (Development)» pointing to it (localStorage init script, as in ContractTestingWorkflowTests). No load test is run; nothing external is contacted.

| # | Step | URL | Asserted | Observed | Screenshot | Result |
|---|---|---|---|---|---|---|
| 1 | FQR page views | /frontend-quality-review | `fqr-page-views` items = [review, testplans]; review `aria-current=page`; no `fqr-testplans` | as asserted | tool-01-fqr-page-views-review-is-current.png | PASS |
| 2 | Click «Automated testplans» | /frontend-quality-review?view=testplans | URL; `fqr-testplans` visible, `#fqt-heading` «Automated testplans»; tab current; still shown after reload | as asserted | tool-02-fqr-view-testplans-shows-automated-testplans.png | PASS |
| 3 | PTR: new REST load test, 1 step /api/children, save (no run) | /performance-test-review?definition=… | `pt-save-state` «Saved» | started from `pt-empty-new`; «Views load test 7ea1da» saved | tool-03-ptr-save-a-load-test-definition-no-run.png | PASS |
| 4 | PTR list with saved definition | /performance-test-review | `pt-home`; one `pt-home-row` with the name; `pt-home-new` + `pt-home-new-graphql` visible; view «tests» current | 1 row (REST, Saved v1) | tool-04-ptr-list-shows-the-saved-definition-and-both-new-buttons.png | PASS |
| 5 | Click «Real calls» | /performance-test-review?view=real-calls | `pt-real-calls` visible; no `pt-real-calls-no-target`; tab current | as asserted | tool-05-ptr-view-real-calls-shows-the-real-calls-workspace.png | PASS |
| 6 | `?view=testplans` | /performance-test-review?view=testplans | `pt-testplans` visible, `#ptp-heading` «Automated testplans»; tab current; no `pt-home` | as asserted | tool-06-ptr-view-testplans-shows-automated-testplans.png | PASS |
| 7–10 | Contract checks `mode=import/configure/coverage/review` | /api-quality-review?view=contracts&mode=<key> | `ct-page[aria-busy=false]`; `ct-mode-<key>` aria-current=page; exactly one current mode | as asserted for all four | tool-07…tool-10-aqr-contract-checks-mode-<key>.png | PASS ×4 |
| 11 | Import the stand-in OpenAPI contract by URL | /api-quality-review?view=contracts&contract=views-rest-7ea1da&cview=operations | `ct-detail` names it | key views-rest-7ea1da | tool-11-import-the-stand-in-s-openapi-contract-by-url.png | PASS |
| 12–14 | Contract views `cview=chains/coverage/lifecycle` | /api-quality-review?view=contracts&contract=views-rest-7ea1da&cview=<key> | `ct-tab-<key>` aria-selected=true; the only selected tab | as asserted for all three | tool-12/13/14-aqr-contract-cview-<key>.png | PASS ×3 |

Run 2 (SystemSettingsSections after the product fix and the corrected heading expectations): 19:09–19:42 (~33 min; publish ran alongside run 1), trx outcome **Failed**, 40/42 steps, 7 m 20 s, no page errors. Fixed: manual-testing
(PASS, «Testoversikt default layout»), review-context-validation (PASS: opens General — the product fix works). Still failing, both **real
product defects**: config-health (scrollWidth 392 at 390 px) and logging — with the heading check now passing, the 390 px check runs and
fails: **scrollWidth 473 at 390 px** (the Log levels table does not fit a phone width). All other 38 steps PASS as in run 1.

## 1. TechnicalTestingViewsWorkflowTests — run 1: PASSED (17/17, 3 m 44 s, no page errors)

| # | Step | URL | Asserted | Observed | Screenshot | Result |
|---|---|---|---|---|---|---|
| 1 | Import synthetic project (SpecificationArchive), open Technical Testing | /technical-testing | project selected; `tts[data-stage=verify][aria-busy=false]` | project PwTtViewsff1aa098 selected, overview loaded | tt-01-import-a-synthetic-project-and-open-technical-testing.png | PASS |
| 2 | Discover: open area panel, click `tt-filter-area[data-area=frontend]` | /technical-testing/discover?area=frontend | URL; exactly 1 `tt-area` = frontend in the assess panel; link `aria-current=page` | as asserted | tt-02-discover-area-filter-frontend.png | PASS |
| 3 | Same for performance | /technical-testing/discover?area=performance | same | as asserted | tt-03-discover-area-filter-performance.png | PASS |
| 4 | Old link `?area=e2e` | /technical-testing/discover?area=e2e → /ui-test-automation | `tt-critical-e2e-moved` visible; `tt-critical-e2e-link` href `ui-test-automation`; click opens it | notice visible; link opened /ui-test-automation | tt-04-old-link-area-e2e-says-ui-test-automation-moved-and-links-to-it.png | PASS |
| 5 | Overview figure → `?work=` | /technical-testing/discover?work=no-known-test | `tts-work` visible; `twl[data-work=<key>]` | **The synthetic project shows no overview figure (`ttd-primary-open`) with a `?work=` link**, so the step opened the address the figures use (`discover?work=no-known-test`) directly; `tts-work` + `twl[data-work=no-known-test]` shown. The click from the overview itself is therefore not proven on this data. | tt-05-a-figure-on-the-overview-opens-its-work-list-on-finn-og-forst-work.png | PASS (address only) |
| 6 | Discover tabs in technical mode: `ssp-module`=(all-modules), specification chosen, click `mtd-tab` cases, coverage, scenarios | /technical-testing/discover | each tab `aria-selected=true`; title «Finn og forstå» | all three selected in turn | tt-06-…png, tt-discover-tab-cases.png, tt-discover-tab-coverage.png, tt-discover-tab-scenarios.png | PASS |
| 7 | Create a technical plan («+ Ny testplan») for the plan views | /technical-testing/plans | `ttp-new-done`; plan row `mt-plan[data-plan=id]` | plan «Pw tekniske visninger a40aa3» = d1f7bbbf-… | tt-07-create-a-technical-plan-for-the-plan-views.png | PASS |
| 8 | `?tab=utviklertester` | /technical-testing/plans?tab=utviklertester | `mt-tabpanel[data-tab=utviklertester]` + `mt-devreview-lede` visible; tab selected; Testplaner panel hidden | as asserted | tt-08-testplaner-tab-utviklertester-shows-the-developer-test-review.png | PASS |
| 9 | `?tab=kildesjekk-graphql` | /technical-testing/plans?tab=kildesjekk-graphql | tabpanel visible, tab selected, not empty | «Kildesjekk GraphQL — Hvor kildekoden slår på Nitro, introspeksjon og skjemanedlasting (SDL) …» | tt-09-testplaner-tab-kildesjekk-graphql-shows-the-graphql-source-check.png | PASS |
| 10 | `?plans=archived` | /technical-testing/plans?plans=archived | Testplaner panel visible; no `ttp-new`; the active plan not listed | as asserted | tt-10-testplaner-plans-archived-lists-archived-plans-without-the-create-form.png | PASS |
| 11 | `?transfer=<id>` | /technical-testing/plans?transfer=d1f7bbbf-… | `mt-transfer-panel` visible; `mt-transfer-plan` value = id; no `mt-transfer-error` | as asserted | tt-11-testplaner-transfer-id-opens-overf-r-testplan-for-the-plan.png | PASS |
| 12 | /technical-testing/developer-review without ?plan | → /technical-testing/plans?tab=utviklertester | redirect URL; `mt-devreview-lede` | redirected | tt-12-technical-testing-developer-review-without-a-plan-redirects-to-testplaner-s-review-t.png | PASS |
| 13 | Plan `&panel=versions` | /technical-testing/plan?draft=…&panel=versions | `mtp-tool[data-tool=versions]` aria-pressed=true, cases false | as asserted | tt-13-plan-panel-panel-versions.png | PASS |
| 14 | Plan `&panel=changes` | /technical-testing/plan?draft=…&panel=changes | `mtp-tool[data-tool=changes]` aria-pressed=true | as asserted | tt-14-plan-panel-panel-changes.png | PASS |
| 15 | /technical-testing/assess | → /technical-testing/discover | redirect; assess stage loads | now at /technical-testing/discover | tt-15-technical-testing-assess-redirects-to-finn-og-forst.png | PASS |
| 16 | /technical-testing/verify | → /technical-testing | redirect; verify stage loads | now at /technical-testing | tt-16-technical-testing-verify-redirects-to-the-overview.png | PASS |
| 17 | Overview `?area=api` | /technical-testing?area=api | verify panel shows exactly 1 `tt-area` = api; filter api current | as asserted | tt-17-overview-area-api-shows-only-the-api-area-s-tool-results.png | PASS |

## 3. SystemSettingsSectionsWorkflowTests — run 1: FAILED (38/42 steps, 10 m 24 s, no page errors)

Each section: `/admin/system-settings?section=<key>` → active menu item (`.ss-nav-item[aria-current=page]`) starts with the label, `.ss-content`
contains the section heading, `scrollWidth <= innerWidth+1` at 1440×900 and at 390×844. Each Target Environments tab:
`?section=target-environments&tab=<key>` → `fa-profile-detail[data-ready=true]`, `.fa-section-tabs [data-key=<key>]` aria-selected=true and
named, menu «Target Environments», no horizontal scroll at both widths. Screenshots `ss-NN-….png` (taken at 1440 after the 390 check).

| # | Step | Result run 1 | Observed |
|---|---|---|---|
| 1 | section=general | PASS | scrollWidth 1440/390 |
| 2 | section=config-health | **FAIL** | **Horizontal scroll at 390 px: scrollWidth 392** (2 px overflow). Product defect, not fixed (time; element not identified). |
| 3 | feature-visibility | PASS | |
| 4 | seeded-content | PASS | |
| 5 | logging | FAIL (test expectation) | Menu marked; content has no literal «Logging» — the section opens on its «Log levels» tab. Test now expects «Log levels»; in run 2 the heading passes and the step **FAILS on a real overflow at 390 px (scrollWidth 473)**. **Screenshot also shows a real backend defect:** «The log entries could not be saved to the database: Cannot write DateTimeOffset with Offset=01:00:00 to PostgreSQL type 'timestamp with time zone', only offset 0 (UTC) is supported.» (Stored logs card, ss-05-section-logging.png). Not fixed — backend, outside this scope; reported. |
| 6 | platform | PASS | |
| 7 | manual-testing | FAIL (test expectation) | Menu «Test Planning» marked; content opens on «Manual Testing — Testoversikt default layout» (no literal «Test Planning»). Test now expects that heading. |
| 8–23 | specification-format, azure-devops-test-plans, data-quality, translation, target-environments, git-sources, package-info, frontend-quality-engines, performance-test-engines, ai, environment-diagnostics, diagnostics, project-compatibility, content-integrity, explorer-text-coverage, doc-health | PASS | all named, no horizontal scroll at 1440/390 |
| 24 | review-context-validation | **FAIL → product fix** | The section is developer-only (shown only when the host environment is Development). Opened by address on a non-Development host it rendered **a blank content area with no menu item active** (ss-24-section-review-context-validation.png) — the «unknown section opens General» rule treated it as known. **Fixed** in `Pages/Admin/SystemSettings.razor`: a developer-only section outside Development is handled like an unknown one (opens General). Test now expects General in that case. |
| 25 | ui-migration | PASS | |
| 26 | maintenance | PASS | «Maintenance 🔒» (locked, off) |
| 27–39 | Target Environments tabs general, project, target, auth, endpoint, browser, performance, cwv, features, validation, external, library, integrations | PASS (13/13) | each tab selected and named; scrollWidth 1440/390 |
| 40 | section=authentication | PASS | redirected to section=target-environments&tab=auth, Authentication tab selected |
| 41 | section=no-such-section | PASS | «General» active, `ss-general` visible |
| 42 | Menu search «Logging» then cleared (the harmless toggle; no setting is changed) | PASS | 25 menu items → 1 → 25 |

## Defects found

1. **Configuration Health overflows at 390 px** (scrollWidth 392) and **Logging overflows at 390 px** (scrollWidth 473, Log levels table). Open; SystemSettingsSectionsWorkflowTests stays red until they are fixed.
2. **Stored logs cannot be written to PostgreSQL**: `DateTimeOffset` with a +01:00 offset sent to a `timestamp with time zone` column (Npgsql only accepts UTC). Shown in System Settings → Logging → Stored logs. Backend; open.
3. **Developer-only System Settings section by address showed a blank page** outside Development. Fixed (see changed files).
4. (Data gap, not a defect) The synthetic project gives Teknisk testoversikt no figure with a `?work=` link, so the click from the overview is unproven; the `?work=` address itself works.

## Not covered

- PTR `pt-real-calls-no-target`: unreachable in the isolated stack — a Target Environment is always active (seeded defaults + the test's stand-in profile).
- AQR result tabs rest/graphql/errors: not attempted (needs an ApiStandIn review run; out of time).

## Changed files

- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Fixtures/JourneySteps.cs` (new)
- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/TechnicalTestingViewsWorkflowTests.cs` (new)
- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/ToolViewsWorkflowTests.cs` (new)
- `AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Tests/Workflows/SystemSettingsSectionsWorkflowTests.cs` (new)
- `AIAssisted/frontend/BirkNext.Web/Pages/Admin/SystemSettings.razor` (developer-only section outside Development → General)
- `AIAssisted/docs/testing/technical-testing-journeys/E-remaining-views.md` (this report)

## 2026-12-12 — final hardening

| Class | Result | Notes |
|---|---|---|
| TechnicalTestingViewsWorkflowTests | **PASSED** (run 1, 3 m 30 s) | unchanged |
| ToolViewsWorkflowTests | **PASSED** (run 1, 2 m 15 s) | new step: PTR `?view=real-calls` with no active Target Environment → `pt-real-calls-no-target` «No Target Environment», no `pt-real-calls`; the stand-in environment restored afterwards (`tool-ptr-no-target.png`) |
| SystemSettingsSectionsWorkflowTests | **PASSED** (run 1, 7 m 23 s) | every section and all Target Environments tabs at 1440 and 390 px; Configuration Health (SS-1) and Logging no longer scroll horizontally |
