# Remaining tasks – 2026-12-06 (updated evening)

Order agreed with the user: finish implementation → push (ado + origin) → write tests for everything new → push → build → run test types one at a time (lightest first) → fix failures → report.

## Done today

| | Task | State |
|---|---|---|
| ✓ | System Settings audit: diagnostics switch, health badges, switches, guard tests | 9df53b5b |
| ✓ | Test Data seeds: Kode 6/7 children (levels 0–3, B999-96xx, no national id), case handlers A/B/C, GraphQL variables; restore via «Restore built-in defaults» | eff82fe3 |
| ✓ | Kode 6/7 page: «Kjør alle Kode 6/7-tester» panel (seeded context, the click is the test-lead approval, local M2LB uses case handler ids as development tokens) | uncommitted |
| ✓ | Kode 6/7 page in Norwegian (translation agent; frontend suite 10 444 passed) | uncommitted |
| ✓ | Seeded testplans: «Kode 6/7 – API-kall ende til ende» (Technical, 10), «Kode 6/7 – manuell test i M2LB» (Manual, 7), «Skolenærvær – API-kall ende til ende» (Technical, 9) | uncommitted |
| ✓ | Skolenærvær one click: default setup on page load (TT02 values, never Production, no secrets), «Kjør alle tester» as a stored dry run (XML from the XSD, keeps 20), «Rydd opp etter kjøring», «Lås testperiode lokalt» (local M2LB only) | uncommitted |
| ✓ | Cards «Prosjektutvidelser – kjør med ett klikk» on Teknisk testoversikt | uncommitted |
| ✓ | Local Tester trust: Local, DEV and QA trusted in Local Tester Mode on a loopback BirkNext; switch and types in System Settings → Target Environments; never Production/RC; configured trust wins; dry runs never blocked by trust | uncommitted |
| ✓ | «Verktøy» on testplan cases (tech.tools, derived when empty) and API case fields: call (REST method + path or GraphQL operation), changes, expected answer | uncommitted |
| ✓ | API Quality Review «Testplans with real calls»: all listed testplans selected by default, `?plan=<seedKey>` preselects, choice saved per project; cases grouped per call with the newest captured call; «Run» resends through the backend (REST GET/HEAD, GraphQL query only), judges and stores the result without bodies | uncommitted |
| ✓ | Seeded tools and calls for Iterasjon 14, Kode 6/7 API and Skolenærvær API; Kode 6/7 and Skolenærvær pages link to their testplan in API Quality Review (one job per page) | uncommitted |
| ✓ | Backend tests for the above: 205 new, all passed (ApiCaseTesting, ApiCaseRunService, LocalTesterTrust, Skolenærvær one click); found and fixed a crash in `SkoleNaervaerLocalPeriodLock.Interpret` on a non-object JSON body | uncommitted |
| ✓ | Frontend tests for the above: 576 passed in the touched classes (AQR testplans panel and presentation, Skolenærvær quick run, project extension cards, Local Tester trust card) | uncommitted |
| ✓ | A call with hidden values («Show real values» off) is never resent, with or without changes, so placeholders are never sent as real values (+2 tests) | uncommitted, tests not run |

## In progress: retire Integration Testing (user: «Go with B»)

| | Step | State |
|---|---|---|
| ✓ | Page, IntegrationTestingPresentation and IntegrationTestingWorkspace deleted; `/technical-testing/integrations` redirects to Teknisk testoversikt | done |
| ✓ | Removed from the sidebar/Feature visibility (NavigationCatalog) and DocumentationCatalog | done |
| ✓ | Technical Testing Integration area, tools card and dashboard link point at the specialist pages (Integration Quality Review, Journeys, Topology, Test Suites, Test & verify); no new cards in Technical Testing | done |
| ✓ | «Prepare test suite» handoffs (Integration Journeys, Test Coverage Review, prepared-case trace, scenario handoffs) open Integration Test Suites with the journey selected | done |
| ✓ | «Requirements this journey verifies» moved to Integration Test Suites (journey selected), now in English | done |
| | User Guide: Integration testing topic rewritten without the page; Getting Started mention removed | to do |
| | Tests: replace IntegrationTestingTests, update navigation/feature-visibility/Technical Testing/scenario-handoff tests, Playwright IntegrationTestingWorkflowTests, backend UiLayoutSmokeJourney | to do |
| | Build frontend and backend; line-ending check | to do |

## Implementation remaining

| # | Task |
|---|---|
| 1 | User Guide: Local Tester trust, API Quality Review testplans with real calls and «Verktøy», Skolenærvær and Kode 6/7 one click, seeded testplans, System Settings menu groups and diagnostics switch |
| 2 | System Settings leftovers: Data Quality section to English; Doc Health missing routes; Retry/confirmation fixes on ADO Test Plans, Scenario classification, Authentication, Git Sources, Translation, Protected sharing cards; Overview Refresh |
| 3 | Test Data page audit and modern redesign |

## Then

| # | Task |
|---|---|
| 4 | Push to ado and origin (after the retirement builds) |
| 5 | Remaining tests: browser proof from an empty start (one click on each page, stored results, screenshots; Kode 6/7 against a local stand-in GraphQL, Skolenærvær as a stored dry run); AQR «Run» against a stand-in |
| 6 | Push to ado and origin |
| 7 | Build; run test types one at a time: frontend unit → backend shards → isolated browser → Playwright workflow → acceptance; fix all failures (incl. earlier TECH_B, TECH_B13_B68, XWS, CASE_02); save a report in docs |
| 8 | Answer: Specification/Project combobox (recommendation: one shared SpecificationCombobox) |

## Known limits (not done by design)

- A real Skolenærvær submission to TT02 needs trust (Local Tester trust switch or backend configuration) and an attended ID-porten sign-in; BirkNext never seeds secrets.
- Real Kode 6/7 verification against M2LB QA needs real tokens per run and the test children in the Person register; the browser proof uses a local stand-in and proves BirkNext's run, not M2LB.
- Periodeavslutning runs from BirkNext only against a local M2LB (user decision 2026-12-06).
- API Quality Review resends read calls only (REST GET/HEAD, GraphQL query); write steps are done in the application and judged in «Seen in real use».
- Testplans already saved in a database keep their old case values until «Hent på nytt fra BirkNext».
