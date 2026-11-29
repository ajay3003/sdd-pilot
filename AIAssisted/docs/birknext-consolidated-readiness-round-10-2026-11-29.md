# BirkNext — Consolidated readiness report (living document), Round 10

Date: 2026-11-29. Branch `008-traceability-first`, local only (nothing pushed or deployed). Prior detail: `birknext-v4-reliability-verification-2026-11-28.md` (V4 Rounds 1–8), `birknext-technical-testing-v3-verification-2026-11-28.md`.

Classifications used: VERIFIED · PARTIALLY VERIFIED · IMPLEMENTED – NOT VERIFIED · IN PROGRESS · FAILED · BLOCKED · NOT VERIFIED · NOT IMPLEMENTED. «Verified» means an automated test or browser journey that ran against the named build and is cited below. A skipped test is never counted as passed.

## 1. Executive summary

- **Round 9 (server-side execution validation):** implemented. The Round 10 audit of environment-binding ownership found that the first Round 9 version re-bound the environment implicitly before every execution write; that is corrected (explicit binding only, check and write in one transaction, stale binds refused). Backend and frontend tests pass; the post-audit browser verification is recorded in §23.
- **Round 8 (version selection, complete filter parity, 5,000 scenarios):** committed (`ae449e80 … af908b47`). Verified in backend and browser; the one remaining Round 8 gap — server-side execution enforcement — is what Round 9 closes.
- **Round 10 manual-workflow and cross-workspace audits (request §5–§9):** NOT performed in depth in this round. Their current status rests on earlier rounds' evidence and is classified below. This report does not claim they are verified.
- **Recommendation: NO-GO overall** (see §2). Execution integrity is now enforced on the server, but the full browser regression has not been run on the final code, positive live REST/GraphQL/integration execution is unverified, and the rendering bottleneck remains.

## 2. Current release recommendation

| Area | Recommendation | Justification |
|---|---|---|
| Manual testing | CONDITIONAL GO | Discovery, filters (complete population), method choices, planning and execution blocking verified at 5,000 scenarios; workflow-level audit of §5 (import → reporting) not repeated this round; rendering is slow at 2,000+ rows. |
| Technical testing | NO-GO | `TECH_B13_B68`: 54 PASS / 5 NOT VERIFIED / 4 N/A on the final post-audit build (`res10-tech4`; two earlier post-audit runs FAILED on a harness defect and one on a console 404, see §23/§24); positive REST/GraphQL/integration execution against real targets is NOT VERIFIED (fixtures and mocks only). |
| Application version integrity | CONDITIONAL GO | Explicit version selection (R8) and server-side execution validation (R9) verified in backend tests; post-audit browser evidence in §23. The server validates against the version a person CONFIGURED; it cannot verify what is physically installed. |
| Data integrity | CONDITIONAL GO | Refused writes create/change nothing (database-verified); check-and-write is transactional; stale binds refused. Duplicate-submission and network-interruption behaviour of execution writes not re-audited this round. |
| Reporting | NOT VERIFIED (this round) | KPI = drill-down reconciliation verified in R7/R8; execution history/reporting after source changes not re-audited. |
| Performance | NO-GO | Specification view with ~2,000 rows: 4.7–5.3 × the Testoversikt load, even warm in-app (R8); dominated by browser rendering. |
| Security and authorization | CONDITIONAL GO | Binding writes require the existing configuration-write policy; any user allowed to execute may also change a binding (audited, not prevented). Real authorization enforcement tested via policy attribute only (ENV-13). |
| **Overall** | **NO-GO** | Unchanged from Round 8. Not changed because test counts increased: the open items in §28 are unresolved. |

## 3. Scope and objectives

Establish whether BirkNext is reliable for real testers working with real application versions and shared test environments: consolidate Rounds 1–9, audit environment-binding ownership/lifecycle/concurrency (and fix), run the binding regression matrix, and record what remains.

## 4. Previous implementation rounds (summary)

| Round | Theme | Status | Evidence |
|---|---|---|---|
| V4 R1–R2 | Testoversikt reliability, version switching, complete counts | VERIFIED (then) | V4 report §1–R2 |
| R3 | Scope save, picker | VERIFIED | `88284c13..72faadcb` |
| R4 | Technical workflow, scope-save hardening | VERIFIED with documented NOT VERIFIED items | R4 section |
| R5 | Scenario identity, complete discovery population | VERIFIED (48/49 browser) | `32dd6b07..3b800b75` |
| R6 | Data integrity / concurrency (plan save vs translation; import relations) | VERIFIED | `e1c8f1bf..fb20eb18` |
| R7 | Large dataset 5,000; silent truncations | VERIFIED (backend) | `bc7ede70..05d9b801` |
| R8 | Explicit version selection; complete filter parity; 5,000 browser journey | VERIFIED (browser/backend); full browser regression on final HEAD NOT VERIFIED | `ae449e80..af908b47` |
| R9 | Server-side execution validation | IMPLEMENTED; VERIFIED in backend/frontend tests; browser see §23 | uncommitted at time of writing → committed with this report |
| R10 | Binding ownership audit + matrix; consolidated report | this document | — |

## 5. Round 8 — implementation and verification status

See V4 report R8.1–R8.15. Summary: explicit version selection VERIFIED (unit + browser); complete filter parity VERIFIED (backend oracle, 11 states, 0 missing/extra/duplicate; browser exact tokens); method-choice persistence VERIFIED (browser 5,000); execution blocking in the browser VERIFIED (`ExecutionBlockingJourney`); request de-duplication VERIFIED (frontend tests) but **its effect on waiting time is ~6 %** (R8.10 correction); full browser regression at the final Round 8 HEAD NOT VERIFIED (46 journeys passed on the preceding build).

## 6. Round 9 — implementation and verification status

**What was requested:** enforce environment/version compatibility on the server for all three execution endpoints; authoritative server-side environment → application → version link; reject without creating or changing results; preserve legitimate runs and history.

**Implemented** (with the approved migration and the approved policy «reject, except runs started before»):
- `test_environment_bindings` (one additive table; migration `20261129204543_TestEnvironmentBindings` = exactly one `CreateTable` / `DropTable`; snapshot diff = the one entity).
- Binding API `GET/PUT/DELETE api/test-environment-bindings/{environmentId}` (writes: `IntegrationConfigurationWrite` policy). Only the import is named; the server derives application and snapshot from the import's own Source Analysis snapshot; an import without source is refused.
- Validation in `POST api/manual-test-runs`, `PUT api/manual-test-runs/{id}`, `POST …/{id}/complete`, `POST api/test-plan-suggestions/drafts/{id}/execution`. The plan is loaded on the server; the client's project key is never trusted.
- Runs record the environment and import they were checked against (`ExecutionEnvironmentId`, `ExecutionImportId`, in the run's JSON — no schema change).

**Round 10 audit corrections (this round):** see §13.

## 7. Round 10 — implementation and verification status

| Item | Status | Evidence |
|---|---|---|
| Binding ownership/lifecycle/concurrency audit | VERIFIED (backend + frontend tests); browser §23 | §13, §22 |
| Binding regression matrix ENV-01…ENV-18 | VERIFIED except ENV-11 browser-level and ENV-13 HTTP-level (PARTIALLY VERIFIED) | §13 |
| Manual workflow audit (§5 of the request) | NOT VERIFIED this round (prior-round evidence only) | §11 |
| Source changes and impact (§6) | NOT VERIFIED this round (R5/R6 evidence) | §14 |
| Remaining TECH-B journeys (§7) | PARTIALLY VERIFIED | §12, §23 |
| Positive REST/GraphQL/integration execution | NOT VERIFIED (no live targets; mocks/fixtures only) | §12 |
| Cross-workspace consistency (§8) | NOT VERIFIED this round | §17 |
| UX/Norwegian review (§9) | PARTIALLY VERIFIED (environment-binding messages and UI only) | §18 |
| Data integrity / failure recovery (§10) | PARTIALLY VERIFIED (execution writes only) | §21 |
| Performance comparison (§11) | NOT re-measured this round; R8 measurements stand | §19 |
| Frontend test stability (two intermittent tests) | Fixed, see §24 | §22 |

## 8. All ongoing parallel work

| Round | Task | Current state | Dependencies | Evidence available | Next action |
|---|---|---|---|---|---|
| R9/R10 | Post-audit browser verification (`TECH_B13`, `LARGE_5000`, `ExecutionBlockingJourney`) | DONE — `TECH_B13` PASS (`res10-tech4`), `ExecutionBlockingJourney` PASS (`res10-exec3`), `LARGE_5000` PASS (`res10-browser`) — see §23 | isolated host build `art4b` | `res10-browser`, `res10-tech2..4`, `res10-exec`, `res10-exec3` | none |
| R8 | Full isolated browser regression on the final HEAD | NOT STARTED | none | — | run after Round 10 commit |
| — | Temporary worktree `C:\Users\ajaan\source\wtfe` (branch `task/frontend-test-path-hardening`, already integrated as `56652140`) | idle | — | — | remove when convenient |

## 9. Completed functionality (verified)

Explicit version selection; environment-version warning; execution blocking in the browser; server-side execution validation (backend); complete filter parity beyond 2,000; method-choice persistence by source identity; import relations per source line (R6); plan save vs translation concurrency (R6); test-path hardening (all 10,057 frontend tests run from an isolated build).

## 10. Application and source management

Import of new applications and new versions, version relations per source line (R6), explicit version selection (R8), import → discovery → plan on the server: VERIFIED in earlier rounds (R5/R6/R8 browser journeys: `ImportLifecycleJourneys`, `VersionSwitchingJourneys`, `LARGE_5000` P/Q). Multiple source repositories per application, M2LB/M2LB.Common/Tiltak real archives: NOT VERIFIED this round (the real-archive tests are opt-in and were skipped — §26).

## 11. Manual testing workflow

| Step | Status | Evidence |
|---|---|---|
| Finn og forstå: find scenarios, filters, complete population, method choices | VERIFIED | R8 browser `LARGE_5000`, backend R8 oracle |
| Planlegg og klargjør: create plans, cases, review | VERIFIED (earlier rounds) | R4–R6 tests; not re-audited end-to-end this round |
| Start/save/complete a run with environment validation | VERIFIED (backend API tests); browser start-gate VERIFIED (R8, pre-R9 UI gate) | §13, §23 |
| Evidence, comments, resume, abandon | PARTIALLY VERIFIED (abandon: ENV-16; others: earlier backend tests) | `ManualTestRunServiceTests` (earlier) |
| Refresh / backend unavailability / duplicate submission during execution | NOT VERIFIED this round | — |
| Execution history and reporting after a newer import | NOT VERIFIED this round (R6 established that older executions keep their meaning) | V4 R6 |

## 12. Technical testing workflow

`TECH_B13_B68` (63 steps; build before the Round 10 audit): **54 PASS, 5 NOT VERIFIED (B31, B32, B34, B64, B66), 4 N/A (B26, B33, B63, B65)**. TECH-B47-env (binding the environment through Target Application) PASS; TECH-B47 (recording Passed/Failed/Blocked after it) PASS. B66 (filter parity > 2,000) is covered by Round 8's 5,000 journey instead. B33 (search in Finn og analyser) and B65 (revision shown on the plans page) are reported UI gaps.

Verification levels for technical capabilities:

| Capability | Unit | Component | Mocked integration | Real isolated integration | Browser E2E | Live external |
|---|---|---|---|---|---|---|
| Technical plans, recording results | ✓ | ✓ | — | ✓ (PostgreSQL) | ✓ (TECH_B13) | n/a |
| REST API review (AQR) | ✓ | ✓ | ✓ | NOT VERIFIED this round | NOT VERIFIED | NOT VERIFIED |
| GraphQL | ✓ | ✓ | ✓ | NOT VERIFIED this round | NOT VERIFIED | NOT VERIFIED |
| Integrations (IQR) | ✓ | ✓ | ✓ | NOT VERIFIED this round | NOT VERIFIED | NOT VERIFIED |
| Frontend review with ZAP | ✓ | ✓ | ✓ | skipped (needs container runtime) | NOT VERIFIED | NOT VERIFIED |

No live integration is claimed. Positive end-to-end REST/GraphQL/integration execution against a real target remains a release-checklist item.

## 13. Environment and application version integrity

### Audit findings (Round 10) and fixes

| Requirement | Finding in the Round 9 implementation | Fix | Status |
|---|---|---|---|
| Binding = explicitly configured version | The browser re-bound the environment (PUT) before every execution write | Bound only by «Knytt testmiljøet til denne versjonen» in Target Application (`EnvironmentBindingPanel`) | VERIFIED |
| Start/save/complete/record never create or overwrite a binding | Violated (implicit PUT) | Execution writes only name the environment (`ExecutionEnvironment.ActiveId`); binding unchanged after start and record (database-verified) | VERIFIED |
| Viewing an older version never changes the binding | Held only because the implicit bind used the environment's import | The panel binds the environment's own import, never the viewed one (component test) | VERIFIED |
| Two testers cannot silently overwrite each other | Execution overwrote; explicit binds were last-write-wins | Explicit binds carry the revision seen (existing `Revision` column as concurrency token); stale → 409 with who/what | VERIFIED |
| Binding change vs result submission transactional | Check and write were separate statements | One transaction; binding row read `FOR SHARE`, so a binding change waits until the write commits | VERIFIED (concurrency test with two connections) |
| Norwegian, actionable messages | Messages named import ids only and said «kjører» | Versions named by archive and import time; concrete next steps; «er knyttet til», never a claim about what is installed | VERIFIED |
| Historical runs | Correct | Unchanged | VERIFIED (ENV-15) |
| Abandon | Correct | Unchanged | VERIFIED (ENV-16) |
| Plans without imported version | Not checked | Unchanged (by design) | VERIFIED (unit) |
| Permissions | General configuration-write policy | Reused (the only configuration permission; also used by Altinn/integration environment settings); no new role | VERIFIED (attribute), see §21 |
| Migrations | One approved table | No further migration | VERIFIED |

**Limitation (stated, not hidden):** the binding is what a person states the environment runs. BirkNext does not verify what is physically deployed, nor where a manual tester physically executes a test; no independent deployment evidence is used. Any user with the configuration-write permission can change a binding; every change records who and when.

### Regression matrix

| ID | Scenario | Expected | Result | Test |
|---|---|---|---|---|
| ENV-01 | Start with correct binding | allowed | VERIFIED | `V4_R9_starting_a_run_…` |
| ENV-02 | Start without environment | rejected | VERIFIED | same |
| ENV-03 | Start with unbound environment | rejected | VERIFIED | same |
| ENV-04 | Start with incorrect version | rejected | VERIFIED | same |
| ENV-05 | Save results after environment upgrade | rejected, run unchanged | VERIFIED | `V4_R9_results_of_a_run_…` |
| ENV-06 | Complete after binding deletion | rejected, run unchanged | VERIFIED | `ENV_06_…` |
| ENV-07 | View historical version | binding unchanged | VERIFIED (component) | `EnvironmentBindingPanelTests` (binds the environment's import, not the viewed V1) |
| ENV-08 | Switch between applications | no cross-application contamination | VERIFIED | `ENV_08_…` |
| ENV-09 | Two testers select different versions | no silent rebinding | VERIFIED | `PlanExecutionTests.V4_R9_…` (execution never binds) + `V4_R9_a_binding_changed_by_someone_else…` |
| ENV-10 | Concurrent binding update and result submission | consistent outcome | VERIFIED | `V4_R9_a_binding_change_waits_until_a_result_being_written_has_committed` |
| ENV-11 | Refresh during execution | binding retained | PARTIALLY VERIFIED | opening the binding panel binds nothing (component); no browser-refresh test |
| ENV-12 | Restart | persistent binding | VERIFIED | `ENV_12_and_ENV_17_…` (new context) |
| ENV-13 | Unauthorized binding modification | rejected | PARTIALLY VERIFIED | `ENV_13_…` pins the write policy on bind/unbind; no HTTP-level unauthorized-call test |
| ENV-14 | Rejected execution write | no partial changes | VERIFIED | run/result row counts and run state unchanged (database) |
| ENV-15 | Run created before the change | approved legacy behaviour | VERIFIED | `V4_R9_a_run_started_before_…` |
| ENV-16 | Abandon mismatched run | allowed, no results | VERIFIED | `ENV_16_…` |
| ENV-17 | Explicit binding change | auditable | VERIFIED | `ENV_12_and_ENV_17_…` (who, when, revision) |
| ENV-18 | Record scenario result against wrong version | rejected | VERIFIED | `V4_R9_recording_a_scenario_result_…` |

Negative control: with the compatibility check disabled, the write tests fail (3 of the first 6 Round 9 tests; recorded in Round 9).

## 14. Traceability and change impact

Stable scenario identity across imports (R5), plans and cases following the application to a new version (DEF-V12-01, R5/R6), method choices by source identity (R5/R8): VERIFIED in earlier rounds. The distinctions «source missing / requirement changed / scenario changed / coverage missing / preparation incomplete / execution blocked / retest required» were NOT re-audited this round.

## 15. Test execution and historical integrity

Runs pin the case at start (content fingerprint); recorded results are events; a newer import does not rewrite older runs (R6). New in R9: each new run records the environment and version it was checked against. Duplicate-start protection: one run in progress per case (unique index, existing). Not re-audited: failed-save presentation, retry duplicates for scenario results.

## 16. Test data and environment readiness

Not audited this round. Environment binding readiness is now visible in Target Application (bound / not bound / bound to another version).

## 17. Reporting and release readiness

KPI = backend = drill-down reconciliation VERIFIED (R7/R8). Cross-workspace consistency (§8 of the request: Delivery, Release Readiness, Performance Review …) NOT VERIFIED this round.

## 18. UX and Norwegian language findings

- Environment refusals (server): explain what is wrong, which version the plan needs, which version the environment is bound to, and what to do next (Prosjektimport / Target Application). VERIFIED by test.
- Target Application → «Kildeversjon for testkjøringer»: current binding (who, when), explicit bind button, and the statement that BirkNext does not check what is installed. VERIFIED by component test.
- The run page and technical plans page show the server's message when a write is refused (existing error display); not separately browser-tested with a server refusal.
- Remaining known UX gaps: B33 (no search in Finn og analyser), B65 (revision not shown on the technical plans page), slow rendering of large lists.

## 19. Performance measurements

No new measurements this round. Round 8 (5,000 scenarios, Debug build, normalised to each run's Testoversikt load): cold specification view 5.3 → 4.7–4.9 ×; reload 5.7 → 5.3–5.6 ×; warm in-app 3.4 ×. Binding requests: none during execution (the audit removed the PUT before each write).

## 20. Database and migration assessment

One migration in Rounds 9–10: `20261129204543_TestEnvironmentBindings` — creates `test_environment_bindings` (8 columns, primary key on `EnvironmentId`), drop in `Down`. Generated with `dotnet ef` in an isolated worktree; snapshot change = the one entity. No other migration. The `Revision` column serves as the optimistic concurrency token; runs keep their environment in existing JSON (no column).

## 21. Security, permissions and concurrency

- Binding writes: `IntegrationConfigurationWrite` (the existing configuration permission). Reading needs none.
- Execution writes: unchanged permissions plus the server-side binding check.
- Concurrency: check-and-write transaction with `FOR SHARE`; explicit binds optimistic (revision); one run in progress per case (existing unique index).
- Not verified: HTTP-level authorization denial for binding writes (policy attribute only), behaviour under database failure mid-write (EF savepoints/rollback are relied on, not tested).

## 22. Full test results and verification levels

| Suite | Passed | Failed | Skipped | Not executed | Verification level | Build / notes |
|---|---|---|---|---|---|---|
| Backend Round 9/10 binding tests (`V4_R9_*`, `ENV_*`, gate) | 19 | 0 | 0 | 0 | Real isolated PostgreSQL + API controllers | post-audit |
| Backend planning/discovery/ownership suites | 929 | 0 | 0 | 0 | isolated PostgreSQL | pre-audit Round 9 code (before ENV tests) |
| Backend full suite | 7,753 | 1 | 20 | 0 | isolated PostgreSQL | first Round 9 code; the failure (`ManualTestingDashboardSettingsStoreTests`, «Access to the path is denied») passed 5/5 when rerun alone — the original failure stands in this record |
| Frontend full suite | see below | | 0 | 0 | bUnit/unit, isolated build | post-audit |
| Frontend targeted (counts, discover, binding panel, plan execution) ×5 | 45 each | 0 | 0 | 0 | bUnit | post-audit |

Frontend full suite (post-audit, isolated build): run 1 **10,057 / 10,057**; run 2 **10,056 / 10,057** — the failure was `DiscoverWorkspaceTests.The_detail_drawer_is_closed_by_default…` (an existing test reading drawer state immediately after a click that bUnit had queued behind an asynchronous focus continuation); fixed by awaiting the state (§24). Results after that fix: see §22a.

The 20 skipped backend tests (all opt-in prerequisites) are NOT VERIFIED: 5 live M2LB (network), 6 external ZAP container, 7 real M2LB archives, 1 headless Edge, 1 generated-docs acceptance archive.

### 22a. Final frontend suite after the last test fix

After the drawer fix: run 3 **10,057 / 10,058** — the failure was `ProjectImportLifecycleTests` (the import form appeared on a later render under full parallel load; «No elements … pi-zip-detect»); fixed by waiting for the form in the shared `ImportFormSteps` helper (DEF-V4-R10-T03). Run 4: **10,058 / 10,058**. Final run on the final code (after the 204 change and 3 new client tests): **10,061 / 10,061, 0 failed, 0 skipped** (`r10-fe-final3.trx`). The earlier failing runs are recorded here and are not overwritten by the final result.

## 23. Browser journey coverage matrix

| Journey | Purpose | Expected | Actual | Environment | Evidence | Status |
|---|---|---|---|---|---|---|
| `LARGE_5000…` | 5,000 scenarios, filters, method choices, version warning | all exact | PASS (R8, `d1dbdee1`) | isolated host | `res8-fix` | VERIFIED (R8 code) |
| `LARGE_2000…` | measurements at 2,000 | pass | PASS (R8) | isolated host | `res8-fix` | VERIFIED (R8 code) |
| `SCOPE_clearing_the_module…`, `STALE_01…` | regression fixes | pass | PASS (R8 rerun) | isolated host | `res8-fix` | VERIFIED |
| `TECH_B13_B68` | technical workflow incl. explicit binding | 54 PASS / 5 NV / 4 N/A | PASS (first Round 9 build, implicit binding) | isolated host | `res9-tech` | superseded by post-audit run |
| `ExecutionBlockingJourney` | run/record blocked on version conflict | blocked, restored | PASS (first Round 9 build) | isolated host + manual execution on | `res9-exec` | superseded by post-audit run |
| Post-audit `TECH_B13_B68` + `LARGE_5000` (run 1) | explicit binding button in Target Application | pass | `LARGE_5000` PASS; `TECH_B13` FAILED (29 PASS / 7 FAIL / 3 NV / 2 N/A — harness defect H01) | isolated host | `res10-browser` | `LARGE_5000` VERIFIED; TECH failure recorded |
| Post-audit `TECH_B13_B68` (run 2) | after the helper polled | pass | FAILED (30 PASS / 6 FAIL: B47, B49–B53 refused — early return of H01) | isolated host | `res10-tech2` | failure recorded |
| Post-audit `TECH_B13_B68` (run 3) | after the early return was removed | pass | FAILED (53 PASS / 1 FAIL: B67 console 404 from the binding lookup of an unbound environment — DEF-V4-R10-A06) | isolated host | `res10-tech3` | failure recorded |
| Post-audit `TECH_B13_B68` (run 4, final) | final code | pass | **PASS — 54 PASS / 5 NV (B31, B32, B34, B64, B66) / 4 N/A (B26, B33, B63, B65)** | isolated host | `res10-tech4` | VERIFIED (final code) |
| `ExecutionBlockingJourney` (final code) | run/record refused on a version conflict | blocked, restored | PASS (a first attempt was SKIPPED because the opt-in variable was set to `true` instead of `1` — not counted) | isolated host + `BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1` | `res10-exec3` | VERIFIED (final code) |
| Post-audit `ExecutionBlockingJourney` | same, explicit binding | pass | PASS | isolated host + manual execution on | `res10-exec` | VERIFIED (post-audit code) |
| Full browser regression (53 journeys) | everything | all pass | 50 PASS / 2 FAIL (fixed) / 1 SKIP on the R8 build | isolated host | `res8-full` | NOT VERIFIED on final HEAD |
| `M2LB_real_archive_…` | real M2LB archive | pass | SKIPPED (archive not provided) | — | — | NOT VERIFIED |

## 24. Defects discovered and resolved

| ID | Area | Description | Severity | Impact | Status | Verification |
|---|---|---|---|---|---|---|
| DEF-V4-R9-A01 | Environment binding | Execution writes re-bound the environment implicitly (two testers could overwrite each other; binding followed each browser) | P1 | execution integrity | Resolved | `PlanExecutionTests.V4_R9_…`, binding-unchanged assertions |
| DEF-V4-R9-A02 | Concurrency | Binding check and execution write were separate statements | P2 | race | Resolved | concurrency test (two connections) |
| DEF-V4-R9-A03 | Concurrency | Explicit binds were last-write-wins | P2 | silent overwrite | Resolved | stale-revision test |
| DEF-V4-R9-A04 | UX | Refusal messages named import ids only and claimed «kjører» | P3 | understandability / honesty | Resolved | message test |
| DEF-V4-R10-T01 | Test stability | `DiscoverCompleteCountsTests` clicked while the debounced beyond-window query re-rendered | P3 | intermittent CI failure | Resolved (query answered; click on a settled page) | 45/45 ×5 |
| DEF-V4-R10-T02 | Test stability | `DiscoverWorkspaceTests` drawer test read state before a queued click ran | P3 | intermittent CI failure | Resolved (state awaited) | §22a |
| DEF-V4-R10-T03 | Test stability | `ImportFormSteps` searched for the ZIP form before it had rendered under load | P3 | intermittent CI failure | Resolved (form awaited) | §22a |
| DEF-V4-R10-A05 | UX / disclosure | The «not bound» refusal message showed the raw environment id (a 32-char GUID) | P3 | understandability | Resolved (generic message pointing to Target Application) | message test asserts the id is absent |
| DEF-V4-R10-H01 | Browser harness | The binding helper decided once before the environment's version appeared, and returned early (without binding) when the application was already auto-selected. The server then correctly refused every recorded result (TECH-B47, B49–B53 FAILED in `res10-browser` and `res10-tech2`) | P2 | false-negative journey; the product was correct (refusal is the intended behaviour) | Resolved (polls until bound; no early return) | post-audit `TECH_B13` reruns `res10-tech3`, `res10-tech4` |
| DEF-V4-R10-A06 | API semantics | `GET api/test-environment-bindings/{id}` answered 404 for an unbound environment — a normal state — so the browser logged a console error on every Target Application visit | P3 | console noise, misleading status | Resolved (204 No Content; client reads 204 and 404 as «not bound») | `EnvironmentBindingClientTests`, binding test asserts `NoContentResult`, `TECH_B13` B67 PASS (`res10-tech4`) |

## 25. Remaining defects and limitations

- Server validates the configured version, not the physically installed one (by design; no deployment evidence).
- Binding changes are permitted for everyone with configuration-write permission (audited).
- Rendering bottleneck at 2,000+ rows; Testoversikt selective invalidation (agreed design) not implemented.
- B33 (search in Finn og analyser), B65 (revision on technical plans page): UI gaps.
- Existing tests with fixed 1-second waits: `FrontendQualityEvidenceFreshnessTests`, `SpecComparisonPanelSaveTests` (intermittent under load; unrelated to these rounds).

## 26. Skipped and unverified functionality

Live M2LB, ZAP container, real M2LB/M2LB.Common/Tiltak archives, headless Edge, generated-docs acceptance (20 backend skips); `M2LB_real_archive` browser journey; positive live REST/GraphQL/integration execution; cross-workspace consistency; failure recovery (network interruption, database failure) of execution writes; HTTP-level authorization denial; Release-build performance.

## 27. Risk register

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| Environment bound to the wrong version by a person | medium | results recorded against a wrong version | binding visible in Target Application with who/when; refusals name both versions |
| Technical integrations fail against real targets | unknown | technical testing unusable | positive E2E against a real isolated target required before GO |
| Large projects feel unresponsive | high (2,000+ rows) | tester adoption | rendering task (virtualisation / fewer re-renders) |
| Regression in journeys not re-run on final HEAD | low–medium | undetected break | full browser regression next |

## 28. Remaining release blockers

| Blocker | Severity | Impact | Required resolution | Current evidence | Status |
|---|---|---|---|---|---|
| Server-side execution validation | P1 | wrong-version results | implemented + audited | §13, §23 | Resolved pending post-audit browser evidence (§23) |
| Positive REST/GraphQL/integration E2E | P1 | technical testing | run against real isolated targets | mocks/fixtures only | NOT VERIFIED |
| Full browser regression on final HEAD | P1 | release confidence | run all 53 journeys | R8 build only | NOT VERIFIED |
| Rendering performance | P2 | usability | reduce rendering cost | R8 measurements | Open |
| Cross-workspace consistency audit | P2 | conflicting figures | audit | none this round | NOT VERIFIED |

## 29. Recommended next tasks

1. Full isolated browser regression on the final HEAD (including the execution-blocking run with manual execution on), investigating every failure.
2. Positive technical E2E: a real isolated REST and GraphQL target (local test API, no internet) driven through AQR/IQR in the browser.
3. Rendering performance of Finn og forstå (2,000+ rows) and Testoversikt selective invalidation.
4. Manual-workflow audit of execution failure modes (refresh, backend unavailable, duplicate submissions) with tests.
5. HTTP-level authorization tests for binding writes.

## 30. Git commits, changed files and evidence references

Round 8: `ae449e80`, `70f321ac`, `56fbd5ce`, `d448509f`, `6de94e48`, `56652140`, `a9721362`, `d1dbdee1`, `af908b47`.
Rounds 9–10: committed together with this report (see the commit list in the final summary).

Rounds 9–10 changed files: `backend/BirkNext.Api/{Models/TestEnvironmentBindingRecord.cs, Data/AppDbContext.cs, Data/Migrations/20261129204543_TestEnvironmentBindings*.cs, Data/Migrations/AppDbContextModelSnapshot.cs, Services/TestPlanning/TestEnvironmentBindingService.cs, Services/TestPlanning/ManualTestRunService.cs, Controllers/TestEnvironmentBindingsController.cs, Controllers/ManualTestRunsController.cs, Controllers/TestPlanSuggestionsController.cs, Program.cs}`, `shared/ManualTestRunContracts.cs`, `frontend/BirkNext.Web/{Services/ExecutionEnvironment.cs, Services/ManualTestRunsApiService.cs, Components/EnvironmentBindingPanel.razor, Components/TargetApplicationIdentityPanel.razor, Components/ManualTesting/PlanExecution.razor, Pages/ManualTestingRun.razor, Pages/TechnicalTestingPlans.razor}`, tests (`SourceDrivenPlanningTests.ExecutionEnvironment.cs`, `ManualExecutionGateTests.cs`, `EnvironmentBindingPanelTests.cs`, `ExecutionEnvironmentTests.cs`, `PlanExecutionTests.cs`, `DiscoverCompleteCountsTests.cs`, `DiscoverWorkspaceTests.cs`, browser `TestOverviewBrowserSession.cs`, `TechnicalWorkflowJourneys.cs`).

Evidence folders (session scratchpad, not in the repository): `res8-full`, `res8-fix`, `res8-exec`, `res9-tech`, `res9-exec`, `res10-browser`, `res10-tech2`, `res10-tech3`, `res10-tech4`, `res10-exec`, `res10-exec3`; TRX files `r9-be-full.trx`, `r10-be1.trx`, `r10-fe-full*.trx`.
