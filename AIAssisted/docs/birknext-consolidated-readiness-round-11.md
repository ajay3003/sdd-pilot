# BirkNext V4 – final consolidated readiness report (Round 11)

**Date:** 2026-11-30
**Branch:** `008-traceability-first`, local only (nothing pushed, merged, tagged or deployed)
**Status:** this is the final development and verification report for BirkNext V4. It supersedes `birknext-consolidated-readiness-round-10-2026-11-29.md` as the authoritative record and keeps that report's history (§3, §23).
**Earlier detail:**
- `birknext-v4-reliability-verification-2026-11-28.md` (V4 Rounds 1–8);
- `birknext-technical-testing-v3-verification-2026-11-28.md`.

**Classifications:**

| Term | Meaning |
|---|---|
| VERIFIED | An automated test or browser journey ran against the named build, and the evidence is cited. |
| PARTIALLY VERIFIED | Part of the requirement is verified; the remainder is stated. |
| NOT VERIFIED | No evidence on the current build, with the reason stated. |
| N/A | Does not apply, with a documented reason. |
| FAILED | A test or journey failed; the run is cited. |
| MANUAL ACCEPTANCE | Can be verified only in Bufdir's environment; transferred to the acceptance checklist. |

A skipped test is never counted as passed. Earlier failed runs are kept, and later reruns are reported beside them, never in their place.

---

## Contents

**Summary and history**

1. [Executive summary](#1-executive-summary)
2. [Final development scope](#2-final-development-scope)
3. [Implementation history](#3-implementation-history)
4. [Completed functionality](#4-completed-functionality-final-functionality-matrix)
5. [Outstanding functionality](#5-outstanding-functionality)

**Functional verification**

6. [Manual Testing verification](#6-manual-testing-verification)
7. [Technical Testing verification](#7-technical-testing-verification)
8. [Application and source management](#8-application-and-source-management)
9. [Application version integrity](#9-application-version-integrity)
10. [Environment binding and execution integrity](#10-environment-binding-and-execution-integrity)
11. [Historical test execution integrity](#11-historical-test-execution-integrity)
12. [Traceability and change impact](#12-traceability-and-change-impact)
13. [Cross-workspace consistency](#13-cross-workspace-consistency)
14. [REST verification](#14-rest-verification)
15. [GraphQL verification](#15-graphql-verification)
16. [Integration verification](#16-integration-verification)

**Regression, performance and quality**

17. [Full browser regression](#17-full-browser-regression)
18. [Full frontend regression](#18-full-frontend-regression)
19. [Full backend regression](#19-full-backend-regression)
20. [Performance measurements](#20-performance-measurements)
21. [Security and authorization](#21-security-and-authorization)
22. [Data integrity and concurrency](#22-data-integrity-and-concurrency)

**Defects, limitations and gaps**

23. [Defects found and fixed](#23-defects-found-and-fixed-final-defect-register)
24. [Remaining defects](#24-remaining-defects)
25. [Known limitations](#25-known-limitations)
26. [Skipped and unverified functionality](#26-skipped-and-unverified-functionality)
27. [AVD-specific verification requirements](#27-avd-specific-verification-requirements-remaining-manual-acceptance-matrix)

**Release package and documentation**

28. [Release package contents](#28-release-package-contents)
29. [Package verification results](#29-package-verification-results)
30. [Installation and upgrade documentation](#30-installation-and-upgrade-documentation)
31. [Manual acceptance checklist](#31-manual-acceptance-checklist)

**Readiness and handover**

32. [Release blocker register](#32-release-blocker-register)
33. [Risk register](#33-risk-register)
34. [Final readiness recommendations](#34-final-readiness-recommendations)
35. [Git commits and evidence references](#35-git-commits-and-evidence-references)
36. [Handover to the Test Lead](#36-handover-to-the-test-lead)

---

## 1. Executive summary

> **Update after the handover:** the cross-module audit was reconciled, and Phase 2 was implemented as an approved change request (see **Addendum A** at the end).
>
> - The release candidate is now the package from **`b8c93bed`** (Addendum A.3).
> - On this Bufdir-managed PC, Microsoft Defender also blocks the new package's launcher, so IT approval (B-ASR) comes before acceptance.

> **Update after the handover:** the cross-module audit was reconciled and Phase 2 was implemented as an approved change request (**Addendum A** at the end). The release candidate is now the package from **`b8c93bed`** (Addendum A.3). On this Bufdir-managed PC, Microsoft Defender blocks the new package's launcher as well, so IT approval (B-ASR) comes before acceptance.

**Round 11 was the final planned development round for V4.** It was verification-first: no new features or modules, and targeted fixes only.

**What Round 11 established, all on the release candidate code:**

1. **Full browser regression.** 56 journeys: the 54 existing ones plus 2 new ones (manual run lifecycle and cross-workspace consistency).
   - First run (`res11-full`, commit `9d511e39`): **52 PASS, 2 FAIL, 2 SKIPPED**.
     - Both failures were test-harness defects; the product behaved correctly.
     - The two skips were the execution journeys, which need their own run.
   - After the harness fix (`45ca8d01`):
     - the 2 failed journeys **PASS** (`res11-rerun`);
     - the 2 execution journeys **PASS** with execution switched on (`res11-exec`), together with TECH_B13, which switched application through the confirmation dialog that had failed before.
   - **Every one of the 56 journeys has a PASS on the final code.** The original failures are kept (§17).
2. **Manual Testing acceptance (MT-A to MT-F)** is verified end to end in the browser on a real isolated host (`MANUAL_RUN_lifecycle`: 33 PASS, 1 NOT VERIFIED). It covers:
   - pass, fail, blocked and not-run;
   - save, refresh and resume;
   - a 503 retry without duplicates;
   - duplicate start;
   - stale completion;
   - binding deleted or changed during a run;
   - stale bind;
   - history counts against stored records;
   - historical integrity after a new version.
3. **Cross-workspace consistency** is verified: 70/70 checks over 21 pages, two applications, switch, reload and a new browser context. One real UX defect was found and fixed (DEF-V4-R11-X01): the context strip did not say that the environment's project belonged to another application.
4. **Server-side environment binding and execution integrity** (Rounds 9–10) is re-verified in the browser on the final code (`EXEC_BLOCK`, `MANUAL_RUN_lifecycle`).
5. **TECH_B13 gaps:**
   - B34 and B66 are VERIFIED on the final code: real M2LB data, and the 5,000-scenario journey;
   - B31 is PARTIALLY VERIFIED;
   - B32 is VERIFIED at unit level only;
   - B64 is NOT VERIFIED, because it is an open product question.

   None was turned into N/A without a reason (§7).
6. **Performance (LARGE_5000).** All steps are at or below the Round 8 baseline. The Round 10 slowdown, for example Finn og forstå at 53 s, is not reproduced (15.6 s). Same Debug build; the difference is attributed to machine conditions (§20).
7. **Release package.** `BirkNext-Tester-Windows-x64-1.0.0-local.zip` was built with the established script from a clean checkout of the release candidate commit **`89e90de9`** (SHA-256 `2968d254…`).
   - **Verified in an isolated folder:** content checks, `--validate` over 2,816 files, launcher start, bundled PostgreSQL and `--status`.
   - **Blocked on this PC:** a **Microsoft Defender ASR rule blocked the packaged backend** («prevalence» rule, event 1121), so the running application could not be checked from the package.
   - **Defect found and fixed:** the same check exposed **DEF-V4-R11-L01**. The launcher had hidden that block behind «unexpected error» and skipped the clean database stop. It is fixed and re-verified in the package.
   - **Bufdir decision needed:** IT must decide how BirkNext is approved under ASR and application control (B-ASR, §32).
8. **Backend and frontend suites:**

   | Suite | Passed | Failed | Skipped |
   |---|---|---|---|
   | Backend | 7,761 | 1 | 20 |
   | Frontend | 10,064 | 0 | 0 |

   - One backend attempt was stopped by memory protection and is kept in the record.
   - Two load-sensitive backend tests failed once each in the full suite and pass when run alone (§19).
9. **Norwegian tester documentation** is ready and ships in the package:
   - installation and upgrade guide;
   - manual acceptance checklist (106 cases);
   - release notes.

**Readiness, as stages (§34):**

| Stage | Status |
|---|---|
| Development | COMPLETE |
| Automated verification | COMPLETE, with documented external limitations |
| Release package | READY (built, traceable, validated); running it BLOCKED on this PC by Defender ASR |
| Manual acceptance | READY TO START once IT has approved the package (B-ASR) |
| Operational readiness | PENDING MANUAL VERIFICATION |
| Overall release approval | PENDING (human decision after acceptance) |

**Why overall is not GO:**
- the packaged application has not been seen running on a Bufdir-managed PC, because of the Defender block;
- BirkNext has not run on Bufdir's AVD;
- REST, GraphQL and integration testing have not been run against real internal targets;
- multi-user operation and backup/restore in the real environment are not verified.

All of these are in the manual acceptance checklist.

## 2. Final development scope

Round 11 covered six areas:
1. outstanding automated verification;
2. fixing confirmed defects;
3. the V4 release package;
4. the Norwegian manual acceptance checklist;
5. installation and upgrade instructions;
6. this report.

**Not done, by instruction:**
- new features or modules;
- schema migrations (none were added in Round 11);
- changes to OpenSpec, normal App_Data or user databases;
- pushing, deployment or a release tag.

## 3. Implementation history

| Round | Theme | Outcome | Commits |
|---|---|---|---|
| V4 R1–R2 | Testoversikt reliability, version switching, complete counts | VERIFIED | V4 report |
| R3 | Scope save, picker | VERIFIED | `88284c13..72faadcb` |
| R4 | Technical workflow, scope-save hardening | VERIFIED with stated NOT VERIFIED items | — |
| R5 | Scenario identity, complete discovery population | VERIFIED | `32dd6b07..3b800b75` |
| R6 | Data integrity and concurrency (plan save vs translation; import relations) | VERIFIED | `e1c8f1bf..fb20eb18` |
| R7 | 5,000-scenario dataset; silent truncations removed | VERIFIED | `bc7ede70..05d9b801` |
| R8 | Explicit version selection; complete filter parity; 5,000-scenario browser journey | VERIFIED | `ae449e80..af908b47` |
| R9 | Server-side execution validation against an explicit environment binding (approved migration `20261129204543_TestEnvironmentBindings`) | VERIFIED | `f2f46354` |
| R10 | Binding ownership audit (explicit binding only, transactional check, stale binds refused); 204 for unbound; test stability | VERIFIED | `f2f46354`, `8c69fc79`, `d14b3e1e` |
| **R11** | Functional acceptance journeys, full regression, context-strip fix, harness fixes, release package, Norwegian documents, this report | this document | `994d6b26`, `9d511e39`, `9bc62c91`, `45ca8d01`, `89e90de9` + report commit |

**Superseded findings:**

| Round 10 statement | Status in Round 11 |
|---|---|
| «full browser regression on final HEAD NOT VERIFIED» | Superseded: all 56 journeys PASS on the final code (§17). |
| «manual workflow audit NOT VERIFIED» | Superseded (§6). |
| «cross-workspace consistency NOT VERIFIED» | Superseded (§13). |
| «execution failure modes (refresh, backend unavailable, duplicate submission) NOT VERIFIED» | Superseded (§22). |
| «performance not re-measured» | Superseded (§20). |

## 4. Completed functionality (final functionality matrix)

| Area | Functionality | Implementation status | Verification status | Evidence | Remaining work | Priority |
|---|---|---|---|---|---|---|
| Application management | Import application or new version; previous imports; explicit version selection | Complete | VERIFIED | `IMP_LIFE`, `VSW`, `STALE_01/02`, `LARGE_5000` P/Q (res11) | AVD and real internal sources (C-01–C-07) | P1 |
| Manual Testing | Testoversikt KPIs, scope, drill-downs | Complete | VERIFIED | B01–B24, P1_SCOPE, CASE, READY (res11-full) | — | P1 |
| Manual Testing | Finn og forstå: discovery, filters, complete population at 5,000 | Complete | VERIFIED | `LARGE_5000`, `LARGE_2000` (res11-full) | Rendering speed at 2,000+ rows (§24) | P2 |
| Manual Testing | Planlegg og klargjør: plan creation, cases, review | Complete | VERIFIED (API and bUnit); browser seeding in MRL | `MANUAL_RUN_lifecycle` MT-C-01; bUnit plan suites | Editing, translation and export at browser level → E-03, E-08, E-11 | P1 |
| Manual Testing | Execution: pass/fail/blocked/not run, evidence, notes, save/resume, complete, history | Complete | VERIFIED | `MANUAL_RUN_lifecycle` (res11-exec) | — | P1 |
| Execution integrity | Server-side binding check on start/save/complete/record | Complete | VERIFIED | `EXEC_BLOCK`, MRL MT-D-10..22, backend `V4_R9_*`/`ENV_*` | — | P1 |
| Historical integrity | Runs keep version, steps and outcome after a new import | Complete | VERIFIED | MRL MT-E-01..04 | Retest recommendation (MT-E-05) → G-05 | P1 |
| Cross-workspace | 21 pages show only the active application | Complete | VERIFIED | `XWS` 70/70 (res11-full) | — | P1 |
| Technical Testing | Population, scope, drill-down, plans, recording, dashboard | Complete | VERIFIED | `TECH_B`, `TECH_B13` (res11-rerun, res11-exec), M2LB journey | B31 (partly), B32, B64 (§7) | P1 |
| REST / GraphQL | Contract-based tests and review | Complete | VERIFIED locally (real HTTP against a local listener); live NOT VERIFIED | `ContractTestingTests` | Real internal targets → H-01, H-02 | P1 |
| Integrations | Integration review and composite runs | Complete | VERIFIED locally (local servers); live NOT VERIFIED | `IntegrationReviewEngineTests`, `CompositeSuiteTests` | Real targets → H-03 | P1 |
| Traceability | Stable identity, change and impact | Complete | VERIFIED (R5/R6, `STALE_02`, MRL MT-E) | res11 | Retest recommendation → G-05 | P2 |
| Reporting | Release Readiness, Delivery Overview/Reports | Complete | VERIFIED for application isolation (`XWS`); figures reconciled in R7/R8 | res11-full | Report content against real results → I-04..I-06 | P2 |
| Test Data | Catalog and resolution | Complete | VERIFIED for isolation (`XWS`); unit suites | res11-full | — | P3 |
| Translation | Offline EN→NB | Complete | VERIFIED at unit and bundle level (BUG-005); in-browser NOT VERIFIED this round | earlier report | E-11 on AVD | P2 |
| Packaging | Tester package, launcher, updater | Complete | PARTIALLY VERIFIED (build, content, `--validate`, launcher, PostgreSQL, `--status`, L01 fix); running the packaged application BLOCKED by Defender ASR on this PC | §28–§29 | IT approval (B-ASR); AVD install (A-01..A-09) | P1 |

## 5. Outstanding functionality

**No planned development remains.**

Known gaps, documented and not blocking:

| Gap | Priority |
|---|---|
| B33 – no search in Finn og analyser | P3 |
| B65 – plan revision not shown on the technical plans page | P3 |
| No `--restore` command (restore is done by the owner or IT) | P3 |
| No shared multi-user database (by architecture; §25) | — |
| Rendering of 2,000+ rows in Finn og forstå is slow | P2 |
| Cross-module attribution of technical end-to-end flows (B64) | Open product question |

## 6. Manual Testing verification

| ID | Area | Expected | Actual | Status | Evidence |
|---|---|---|---|---|---|
| MT-A | Application and version selection | Import, switch and choose versions; no mixing | All journeys pass | VERIFIED | `IMP_LIFE`, `VSW`, `STALE_01`, `STALE_02` (rerun), `B12`, `P1_SCOPE_08`, `XWS` |
| MT-B | Finn og forstå | Complete population, filters, exact identities | All pass at 5,000 | VERIFIED | `LARGE_5000` H/I/J/N/M (res11-full) |
| MT-C | Planlegg og klargjør | Plans from imported version; cases reviewed | Plan seeded and accepted | VERIFIED (API seeding, browser views); editing, translation and export NOT VERIFIED in browser | MRL MT-C-01; bUnit suites |
| MT-D | Execution, positive | Pass/fail/blocked/not run; save, refresh, resume, complete | All PASS | VERIFIED | MRL MT-D-01..09 |
| MT-D | Execution, negative | No environment; unbound; unauthorized; 503 + retry; duplicate start; stale completion; binding deleted or changed; stale bind | All refused or handled; nothing created | VERIFIED | MRL MT-D-10..22 |
| MT-E | Historical integrity | New version does not re-bind; runs keep version and content | MT-E-01..04 PASS | VERIFIED | MRL |
| MT-E-05 | Retest recommendation for a changed scenario | — | — | NOT VERIFIED (no deterministic browser signal) → checklist G-05 | MRL |
| MT-F | Reporting and history | Counts equal stored records; tester and environment named | PASS | VERIFIED | MRL MT-F-01..03 |

**Earlier attempts in Round 11** (kept):

| Run | Result | Cause |
|---|---|---|
| `res11-mrl1` | FAILED | Harness: `UseImportAsync` needs a previous import. |
| `res11-mrl2`, `res11-mrl3` | FAILED | Harness read only `mte-runner`, while steps are separate sections. |
| `res11-mrl4` | PASS | Final development-time run, on commit `9d511e39`. |

## 7. Technical Testing verification

`TECH_B13_B68`, 63 steps:

| Run | Build | Result | Status |
|---|---|---|---|
| `res11-full` | `9d511e39` | FAILED: B47-env «not bound», then B47 and B49–B53 refused (harness DEF-V4-R11-H02) | Failure kept |
| `res11-rerun` | `45ca8d01` | **54 PASS / 5 NOT VERIFIED / 4 N/A** | VERIFIED |
| `res11-exec` | `45ca8d01`, execution on, after two journeys bound other applications | **54 PASS / 5 NOT VERIFIED / 4 N/A** | VERIFIED |

**Round 11 investigation of the five open steps:**

| Step | Topic | Round 11 evidence | Status |
|---|---|---|---|
| B31 | Positive confirmed-E2E / candidate / needs-clarification identity sets | Real M2LB archive on the final code (`res11-full`, `m2lb-drilldowns.json`): e2e-confirmed 13/13, e2e-candidate 17/17, e2e-flows 30/30, 0 missing, 0 extra. Needs-clarification is 0 in both fixtures, so no positive set exists. | PARTIALLY VERIFIED (confirmed and candidate VERIFIED; needs-clarification NOT VERIFIED: no data produces one) |
| B32 | Positive integration candidates | Unit: `TechnicalTestingSeparationTests` T34. Browser: no available dataset produces an integration candidate; M2LB integration journeys are classified as E2E by design. | VERIFIED (unit); browser NOT VERIFIED → H-03 |
| B34 | Pagination (25 per page, «Vis flere») | M2LB on the final code: api 138 over 6 pages, graphql 319 over 13 pages, every identity, 0 missing or extra | VERIFIED |
| B64 | Technical E2E across modules | No fixture or real flow spans modules; cross-module attribution is an open product decision, not a defect | NOT VERIFIED (product question; not N/A) |
| B66 | Filter parity above 2,000 records | `LARGE_5000` on the final code: every filter, including beyond the 2,000 window and the Teknisk view of method choices, exact | VERIFIED |

**N/A steps, with reasons:**

| Step | Reason |
|---|---|
| B26 | The browser cannot create the combination; covered by bUnit. |
| B33 | Search is not implemented (reported gap). |
| B63 | Local Tester Mode has no signed-in identity. |
| B65 | The revision is not shown in the UI (reported gap). |

**Other technical journeys on the final code:**
- `TECH_B` PASS (8 min 40 s);
- `M2LB_real_archive` PASS (26 min 43 s);
- the M2LB discovery, dashboard and flow evidence is in `res11-full\evidence`.

## 8. Application and source management

**VERIFIED in the browser on the final code:**

| Capability | Journey |
|---|---|
| Import of a new application and a new version | `IMP_LIFE` |
| Previous imports remain readable | `IMP_LIFE` |
| Explicit version selection everywhere | `VSW` |
| A newer import is announced | `STALE_01` |
| Plans follow the application to a new version with exact identities | `STALE_02`, rerun |
| Real M2LB archive (11,160,063 bytes, pinned SHA-256) imported, discovered and reconciled | `M2LB_real_archive` |

**Opt-in real-archive backend tests** (`r11-be-optin.trx`): 11 passed, 7 failed, 6 skipped.

| Outcome | Cause |
|---|---|
| Failed | Headless Edge launch timeout on this managed PC (environmental). |
| Failed | The RealM2lb xUnit estate tests expect project names `M2LB.Person.*`, but the archive on this PC has `M2LB.PersonService.*`. It is another archive revision, not a product defect. |
| Skipped | `M2LB.Common (1)` archive not present. |

These are classified NOT VERIFIED, not passed.

## 9. Application version integrity

**VERIFIED:**
- the version shown is always the one chosen (`VSW`, `LARGE_5000` P/Q);
- an older version is never widened to the newest (`STALE_01`);
- viewing an older version never changes the environment binding (MRL MT-E-01, backend ENV-07).

**Limitation:** BirkNext validates against the version a person **configured** for the environment. It does not verify which version is physically deployed (§10, §25).

## 10. Environment binding and execution integrity

| Check | Status | Evidence |
|---|---|---|
| Round 10 regression matrix ENV-01..ENV-18 | Remains VERIFIED as recorded in Round 10 (backend). | Round 10 §13 |
| ENV-11 (refresh during execution) | Now VERIFIED in the browser. | MRL MT-D-06 |
| Refused without creating anything: no environment, unbound, wrong version, binding deleted, binding changed, stale bind | VERIFIED in the browser on the final code. | `EXEC_BLOCK`; MRL MT-D-10/11/13/19/21/22 |
| After a deletion, the same entries can be saved once the environment is bound again | VERIFIED | MT-D-20 |
| Start, save and complete never change the binding | VERIFIED | MT-D-18 |

**§12 investigation of deployment-version assurance** (investigation only, nothing implemented):

| Source | What it shows | Linked to environment bindings? |
|---|---|---|
| Dependency Review deployed mode (`BlazorDeploymentEvidenceSource`) | A deployed Blazor app's boot manifest and assets | No |
| Pipeline Review | CI/CD evidence | No |
| Azure Environment Analysis | Azure resource metadata | No |

Linking any of them would be a new feature and is outside V4. The documented decision stands: human responsibility, stated in the user documentation, the checklist (F-02) and the release notes. This is a limitation, not a defect or a release blocker.

## 11. Historical test execution integrity

**VERIFIED (MRL MT-E-01..04):**
- importing V2, in which S1's expected result changes and S3 is removed, leaves completed V1 runs unchanged: version, step text, observations, outcome and evidence fingerprints;
- the historical run page shows V1's expected result;
- S3's Blocked run stays as recorded.

**Also VERIFIED:** a V1 run cannot be saved once the environment is bound to V2 (MT-D-21, 409 version-mismatch).

## 12. Traceability and change impact

**VERIFIED:**
- stable scenario identity across imports, and plans and cases following the application to a new version (`STALE_02` rerun);
- method choices keyed by source identity (`LARGE_5000` R);
- changed and removed scenarios do not rewrite history (MRL).

**NOT VERIFIED in the browser:** the retest recommendation for a changed scenario (MT-E-05) → acceptance G-04 and G-05.

## 13. Cross-workspace consistency

**Journey:** `XWS_two_applications…`, with applications «Orla» (module Ordning, 3 scenarios) and «Pell» (module Pleie, 5 scenarios).

**21 pages checked:**
- Dashboard, Project Import, Sources, Source Analysis;
- Manual Testing, with Discover, Plans and Run;
- Technical Testing, with Plans;
- Test-plan suggestions, Target Environments;
- Traceability, with Suggestions;
- Change Traceability, Impact Analysis, Test Data, Performance Test Review;
- Release Readiness (the retired route; it redirects to the Dashboard, so this row re-checks the Dashboard), Delivery Overview, Delivery Reporting.

**Sweeps:**
1. after importing B;
2. after switching to A;
3. after reloading a deep page;
4. in a new browser context;
5. after switching back.

**Results:**

| Run | Result | Cause |
|---|---|---|
| `res11-xws1` | 51 FAIL | The check counted the application selector's `<option>` lists; harness corrected. |
| `res11-xws2` | 28 FAIL | Found **DEF-V4-R11-X01**: the context strip named the active environment's project («Orla») while «Pell» was selected, without saying it belonged to another application. Two other matches (`twh-environment-elsewhere` warning, Dashboard `sdd-packages` inventory) are intended disclosures and are excluded with that reason. |
| `res11-xws3` | 70/70 PASS | After fix `994d6b26`. |
| `res11-full` | 70/70 PASS | Final regression. |

## 14. REST verification

| Level | Status | Evidence |
|---|---|---|
| Unit and component | VERIFIED | AQR and contract suites (backend full suite) |
| Local real protocol | VERIFIED | `ContractTestingTests.The_full_REST_workflow_import_generate_bind_ready_run_evidence_and_contract_change_impact`. Real HTTP against an `HttpListener` on loopback: import, generate, bind, ready, run, evidence, contract-change impact. |
| Browser E2E against a REST target | NOT VERIFIED | No browser journey drives a REST run. |
| Live internal target | MANUAL ACCEPTANCE (H-01) | No authorized internal target in the development environment. |

No mock is presented as live.

## 15. GraphQL verification

| Level | Status | Evidence |
|---|---|---|
| Local real protocol | VERIFIED | `ContractTestingTests.The_GraphQL_workflow_…`, against a local listener |
| Browser E2E | NOT VERIFIED | — |
| Live target | MANUAL ACCEPTANCE (H-02) | — |

## 16. Integration verification

| Level | Status | Evidence |
|---|---|---|
| Local real protocol | VERIFIED | `IntegrationReviewEngineTests`, `CompositeSuiteTests`, against local servers |
| Classification of integration candidates | VERIFIED (unit, T34) | — |
| Browser E2E against an integration | NOT VERIFIED | — |
| Live target | MANUAL ACCEPTANCE (H-03) | — |

**Environmental limitations on this PC:**
- ZAP-based frontend review needs a container runtime: 6 tests skipped;
- live M2LB needs network access: 5 tests skipped.

Neither is mandatory for core operation.

## 17. Full browser regression

**First run.**

| | |
|---|---|
| Build | commit `9d511e39`, isolated Debug build `art4b` |
| Database | own PostgreSQL `birknext_testrun_*`, dropped afterwards |
| Ports | own loopback ports |
| Run | `res11-full`, `testoverview-browser-20261130-052306.trx` |
| M2LB archive | given |
| Execution | off (default) |
| Duration | 2 h 59 min |
| Result | **52 PASS, 2 FAIL, 2 SKIPPED (NOT VERIFIED in this run)** |

**Final-code runs, after `45ca8d01`, built as `art11c`:**

| Run | Execution | Journeys | Result |
|---|---|---|---|
| `res11-rerun` | off | TECH_B13 (10 min 59 s), STALE_02 (2 min 28 s) | PASS, PASS |
| `res11-exec` | on (`BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1`) | EXEC_BLOCK (2 min 47 s), MANUAL_RUN_lifecycle (2 min 53 s), TECH_B13 (10 min 48 s) | PASS, PASS, PASS |

**Note on the commit:** `45ca8d01` changes only the browser harness (`TestOverviewBrowserSession.cs`). The 52 journeys that passed in `res11-full` ran on identical product code.

| # | Journey | res11-full | Duration | Final status | Notes |
|---|---|---|---|---|---|
| 1 | `B23NavigationDiagnostics.B23_one_back_and_one_forward…` | Passed | 0:29 | PASS | |
| 2 | `CrossWorkspaceConsistencyJourney.XWS_two_applications…` | Passed | 3:42 | PASS | 70/70 |
| 3 | `ExecutionBlockingJourney.EXEC_BLOCK…` | Skipped (execution off) | — | **PASS** (res11-exec, 2:47) | |
| 4 | `ImportLifecycleJourneys.IMP_LIFE…` | Passed | 0:45 | PASS | |
| 5 | `LargeDatasetBrowserJourney.LARGE_2000…` | Passed | 1:55 | PASS | |
| 6 | `LargeDatasetBrowserJourney.LARGE_5000…` | Passed | 9:54 | PASS | §20 |
| 7 | `M2lbTechnicalImportJourney.M2LB_real_archive…` | Passed | 26:43 | PASS | first PASS with the real archive on V4 final code |
| 8 | `ManualRunLifecycleJourney.MANUAL_RUN_lifecycle…` | Skipped (execution off) | — | **PASS** (res11-exec, 2:53) | 33 PASS / 1 NV |
| 9 | `ScopePersistenceJourneys.SCOPE_clearing_the_module…` | Passed | 10:04 | PASS | |
| 10 | `TechnicalTestingBrowserJourneys.TECH_B…` | Passed | 8:40 | PASS | |
| 11 | `TechnicalWorkflowJourneys.TECH_B13_B68…` | **Failed** (H02) | 23:53 | **PASS** (res11-rerun 10:59; res11-exec 10:48) | 54/5/4 |
| 12–52 | `TestOverviewBrowserJourneys` B01–B24, CASE_01–06, I00, P1_SCOPE_01–15, READY_01, STALE_01 (41 journeys) | Passed | 0:00–5:05 each | PASS | |
| 53 | `TestOverviewBrowserJourneys.STALE_02_DEF_V12_01…` | **Failed** (H03) | 5:31 | **PASS** (res11-rerun 2:28) | |
| 54 | `VersionSwitchingJourneys.VSW…` | Passed | 11:36 | PASS | |

The per-journey TRX list for all 56 is in `res11-full`.

**Count:** 56 journeys = 54 existing + the 2 new ones. Round 10's «53-journey regression» predates one existing journey; this run executed every journey in the `IsolatedBrowser` category. Every journey has a PASS on the final code.

## 18. Full frontend regression

| Run | Build | Passed | Failed | Skipped | Evidence |
|---|---|---|---|---|---|
| Strip fix, targeted | `994d6b26` | `ProjectContextStripTests` 8 / 8 | 0 | 0 | `r11-fe-strip` |
| **Final, full suite** | `45ca8d01` | **10,064** | **0** | **0** | `res11-fe\r11-fe-final.trx` (1 min 23 s; xUnit 4 threads; memory guard 4.5 GB) |

Round 10's final run was 10,061 / 10,061. The difference of 3 is the two new `ProjectContextStripTests` cases (one Theory with two inputs, plus one Fact) added in `994d6b26`.

## 19. Full backend regression

| Run | Build | Passed | Failed | Skipped | Evidence |
|---|---|---|---|---|---|
| Baseline | `d14b3e1e` | 7,762 | 0 | 20 | `r11-be-base.trx` |
| Final, attempt 1 | `45ca8d01` | — | ≥ 1 | — | `out-r11-be-final.txt` |
| Final, attempt 2 | `45ca8d01` | **7,761** | **1** | **20** | `res11-be\r11-be-final2.trx` (23 min 14 s, total 7,782) |
| Isolated reruns ×5 | `45ca8d01` | 10 / 10 | 0 | 0 | `res11-be\r11-be-isolated-1..5.trx` |

**Attempt 1 (interrupted):**
- Claude Code's memory protection stopped the run after about 8 minutes, when free memory became critically low.
- The test processes had grown to about 8.4 GB, on top of about 19 GB used by other programs on the PC.
- No TRX summary was written, so the run is **incomplete** and is not counted.
- Before the stop it recorded one failure: `ApiSafeFuzzingTests.Run_TimeoutIsEnforcedPerRequest`.
  - Line 601 counted 1 request as cut off by its own token where it expected 2.
  - Both results were still `Timeout`.

**Attempt 2:**
- Run settings only: xUnit capped at 4 parallel threads, and the memory guard set to stop at 4.5 GB free. No test was changed.
- Lowest free memory was about 5.4 GB.
- One failure: `ApiReviewEngineTests.CI_DEF_3_the_connect_callback_lets_an_allowed_host_through`, after 47 s. The test's own diagnostics say:
  - the fetch was cancelled after 44.7 s;
  - the loopback server answered its own request only afterwards;
  - there were no stray connections;
  - the thread pool was not starved.
- `Run_TimeoutIsEnforcedPerRequest` passed in this run.

**Investigation of both failures:**
- Both tests passed 5 of 5 times when run alone.
- `Run_TimeoutIsEnforcedPerRequest`: the product returns `Timeout` only when the request's own token cancels the send (`ApiFuzzingService.cs:284/294/334`). The fixture counts a cut-off only inside its 3-second delay (`ApiSafeFuzzingTests.cs:397`). A cancellation that arrives while a POST body is still being read (line 393) is therefore not counted. This is a probable fixture accounting gap. It was not reproduced, so the fixture was not changed.
- `CI_DEF_3`: the delayed accept happened only under full-suite load. It was not reproduced.
- Neither test was weakened, and no timeout was raised.

**Classification:** load-sensitive test stability (P3, R-05). Not a product defect: the product behaviour each test checks was correct in the failing runs and in every isolated run. The failures are kept in this record.

**Skips, by actual reason** (all NOT VERIFIED, never passed):

| Count | Reason |
|---|---|
| 6 | ZAP needs a container runtime |
| 5 | Live M2LB needs network access |
| 7 | Real archives (opt-in directory) |
| 1 | Headless Edge diagnostic |
| 1 | Generated-docs acceptance archive |

The opt-in run that supplied the local prerequisites is in §8.

### Final test summary

| Suite | Passed | Failed | Skipped | Not verified | Tested build | Evidence |
|---|---|---|---|---|---|---|
| Browser regression, first run | 52 | 2 (harness) | 2 (execution off) | 2 | `9d511e39` | `res11-full` |
| Browser reruns and execution journeys | 5 runs: 2 + 3 journeys | 0 | 0 | TECH 5 NV steps, MRL 1 NV step | `45ca8d01` | `res11-rerun`, `res11-exec` |
| **Browser, final status per journey** | **56 / 56** | 0 | 0 | — | product code of `45ca8d01` = `89e90de9` | §17 |
| Backend full, attempt 1 | — | ≥ 1 | — | incomplete (memory protection) | `45ca8d01` | `out-r11-be-final.txt` |
| Backend full, attempt 2 | 7,761 | 1 (load-sensitive, R-05) | 20 | 20 (prerequisites, §19) | `45ca8d01` | `r11-be-final2.trx` |
| Backend isolated reruns | 10 | 0 | 0 | — | `45ca8d01` | `r11-be-isolated-1..5.trx` |
| Backend opt-in prerequisites | 11 | 7 (environment / archive revision) | 6 | 13 | `d14b3e1e` | `r11-be-optin.trx` |
| Launcher and updater after L01 | 83 | 0 | 0 | — | `89e90de9` | `r11-launcher-89e90de9.trx` |
| Frontend full | 10,064 | 0 | 0 | — | `45ca8d01` | `r11-fe-final.trx` |
| Package verification | 5 checks | — | — | 4 blocked by Defender ASR | `89e90de9` package | §29, `res11-pkg` |

## 20. Performance measurements

`LARGE_5000` step timings in ms: one sample per run, same isolated Debug build type, same machine, Playwright Chromium.

| Step | R8 (`res8-fix`) | R10 (`res10-browser`) | R11 (`res11-full`) | R11 vs R8 |
|---|---|---|---|---|
| Import 5,000 scenarios | 31,439 | 35,335 | 12,837 | −59 % |
| Testoversikt cold | 15,942 | 16,273 | 6,475 | −59 % |
| Finn og forstå (project, 5,006) | 15,203 | 53,013 | 15,607 | +3 % |
| Text filter beyond window (Gamma) | 10,026 | 24,919 | 9,933 | −1 % |
| Gamma × P1 | 6,732 | 18,950 | 7,121 | +6 % |
| Finn og forstå, one specification | 78,785 | 79,320 | 24,490 | −69 % |
| Reload Finn og forstå | 89,481 | 89,355 | 25,160 | −72 % |
| Technical dashboard | 23,820 | 23,072 | 7,517 | −68 % |
| Import V2 as new version | 27,498 | 40,844 | 27,149 | −1 % |

**Interpretation:**
- No product code on these paths changed between R8 and R11.
- The uniform 55–72 % drop on most steps, and R10's isolated spike on Finn og forstå, point to machine load during the earlier runs, not to code.
- The project-level Finn og forstå step did **not** improve with the rest. Relative to Testoversikt cold it went from 0.95× (R8) to 2.4× (R11). Rendering the 5,006-row list remains the bottleneck, as reported in Round 8.

**Recommended threshold, for review (not adopted):** Finn og forstå at project scope with 5,000 scenarios ≤ 3 × the Testoversikt cold load in the same run.

**AVD load times** are acceptance item K-06.

## 21. Security and authorization

**VERIFIED:**
- unauthenticated calls (no local session or client header) to the execution API are refused with 401, and nothing is created (MRL MT-D-12/13);
- binding writes require the `IntegrationConfigurationWrite` policy (ENV-13, attribute level);
- the isolated host proves its own database, App_Data and ports before any step (`I00`).

**Not changed in Round 11:**
- anyone allowed to configure can change a binding; every change is audited.

**MANUAL ACCEPTANCE:**
- AppLocker, WDAC and SmartScreen on AVD (A-04);
- another Windows user cannot reach a user's BirkNext without the connection code (J-08);
- real authentication and authorization against internal targets (H-04, H-05).

## 22. Data integrity and concurrency

**VERIFIED:**
- refused writes create nothing (MT-D-13, ENV-14);
- a temporary 503 on save keeps the entries, and the retry stores them once (MT-D-14/15);
- a duplicate start returns the same run (MT-D-16, unique index);
- a repeated completion is refused (MT-D-17);
- a stale bind is refused (MT-D-22);
- a binding change waits for an in-flight result write, because the binding row is read `FOR SHARE` (ENV-10, backend);
- plan save vs translation (R6).

**NOT VERIFIED:** a database failure in the middle of a write (EF rollback is relied on).

**No migration was added in Round 11.**

## 23. Defects found and fixed (final defect register)

| ID | Area | Defect | Severity | Root cause | Resolution | Verification | Status |
|---|---|---|---|---|---|---|---|
| DEF-V4-R9-A01 | Binding | Execution re-bound the environment implicitly | P1 | Implicit PUT before writes | Explicit binding only | backend + `EXEC_BLOCK` | Fixed (R10) |
| DEF-V4-R9-A02 | Concurrency | Check and write not atomic | P2 | Separate statements | One transaction, `FOR SHARE` | two-connection test | Fixed (R10) |
| DEF-V4-R9-A03 | Concurrency | Binds last-write-wins | P2 | No revision check | Revision as concurrency token | stale-bind test, MT-D-22 | Fixed (R10) |
| DEF-V4-R9-A04 | UX | Refusals showed ids, said «kjører» | P3 | Message text | Versions by archive and time | message test | Fixed (R10) |
| DEF-V4-R10-A05 | UX | «Not bound» showed a GUID | P3 | Message text | Generic guidance | test | Fixed (R10) |
| DEF-V4-R10-A06 | API | Unbound GET → 404 (console error) | P3 | Status choice | 204 | `EnvironmentBindingClientTests` | Fixed (R10) |
| DEF-V4-R10-H01 | Harness | Bind helper returned early | P2 (test) | Early return | Polls until bound | res10-tech4 | Fixed (R10) |
| DEF-V4-R10-T01..T03 | Test stability | Three intermittent bUnit tests | P3 | Unawaited renders | Awaited | §18 R10 | Fixed (R10) |
| **DEF-V4-R11-X01** | UX / cross-workspace | Context strip named the active environment's project (another application) without saying so | P2 | The strip shows Target Environment → Project, but did not use `IArtifactExplorerContext.EnvironmentBoundElsewhere` | Adds «the active Target Environment …'s project — not the selected application» (`project-context-elsewhere`) | `ProjectContextStripTests` (2 new, 8/8), `XWS` 70/70 | **Fixed** (`994d6b26`) |
| **DEF-V4-R11-H02** | Harness | Binding helper did not confirm «Change the Target Application to …?» | P2 (test, false negative) | Looked after 3 ms and clicked the dialog section, not `tai-confirm-yes` | Waits for confirm, link or name; clicks the button | res11-rerun, res11-exec | **Fixed** (`45ca8d01`) |
| **DEF-V4-R11-H03** | Harness | Previous-import helper counted 0 buttons during a re-render | P2 (test, false negative) | Single count right after the wait | Waits for a stable count | `STALE_02` rerun | **Fixed** (`45ca8d01`) |
| DEF-V4-R11-H04 | Harness | MRL / XWS first drafts (single-import selection; `mte-runner` scope; selector `<option>` lists) | P3 (test) | Journey design | Corrected before commit `9d511e39` | res11-mrl4, res11-xws3 | Fixed |
| **DEF-V4-R11-L01** | Launcher / operations | When Windows refused to start the backend (here a Defender ASR rule), the tester saw «unexpected error: No process is associated with this object» instead of «Windows did not allow the BirkNext service to start … Ask IT». The local database was also not stopped cleanly (the job object ended it; stale `postmaster.pid`). | **P1** (operational: on a managed AVD the actionable cause would be hidden) | The `finally` block's `BackendProcess.Dispose()` → `Stop()` read `HasExited` on a `Process` that never started; the exception replaced the start error and skipped `postgres.Stop()` | `BackendProcess` tracks whether the process started; `HasExited`, `ProcessId`, `ExitCode` and `Stop` never query an unstarted process | New test `DEF_V4_R11_L01_…`: passes with the fix, fails without it (negative control). Launcher and updater tests 83/83 on `89e90de9`. Package-level: correct message, PostgreSQL stop exit 0 | **Fixed** (`89e90de9`) |

| **DEF-V4-R11-D01** | Dashboard / release presentation | Under «Test and release evidence», the cards «Testing» and «Release» (when a project policy makes the documentation gate release-significant) show a state such as «Ready» that comes **only** from Document Quality Review, without saying that executed tests, the specialist reviews and the Critical E2E gate are not included. Found while reconciling the cross-module audit (its P0-02). | P2 (UX: could be read as tested or releasable) | Copy: the cards did not name their basis or their exclusions. The Release Readiness page was retired on 2026-11-19 (`/release-readiness` → Dashboard), so this section is the release view users see | Cards labelled «(documentation)»; the lead states the basis; a «Not included here» note links to Manual Testing, Technical Testing and Critical E2E Regression and says release approval is outside BirkNext. No state, colour or logic changed | `DEF_V4_R11_D01_…` (bUnit): fails without the fix, passes with it. Dashboard tests 16/16. Frontend full suite **10,065 / 10,065** after a clean rebuild (`r11-fe-d01b.trx`). The first run `r11-fe-d01` had 1 failure from a stale incremental build (negative-control restore kept an old timestamp); it is kept in the record | **Fixed** (Phase 1 commit) |

| **DEF-V4-R11-H05** | Harness (XWS) | XWS failed intermittently (`res11-xws-d01`, `res11-xws-h05-1`) on Target Environments → Target Application. The panel showed «Orla» while «Pell» was selected | P3 (test, false negative) | By design, a unique strong detection becomes the environment's Target Application, with provenance «Detected automatically» (`TargetApplicationInference.Apply`). It is environment configuration, not workspace content, and it depends on detection timing (2 of 6 runs). The first exclusion attempt removed the panel before reading its provenance (`res11-xws-h05-1` still failed) | The journey leaves out only the panel's identity summary and «Why …?» reasons, and only when the panel shows provenance; the rest of the page is still checked. The execution binding is separate and explicit | `res11-xws-d01b`, `res11-xws-h05-2..5`: 70/70 each. A passing run that went through the detection path is **not** confirmed | Fixed (harness) |

| DEF-V4-R11-T04 | Test stability (frontend) | `ProjectImportMultiImportTests`: «Collection was modified» under full-suite load | P3 (test) | The test read bUnit's invocation list while the renderer recorded the focus call | Same assertions inside `WaitForAssertion` | Frontend full 10,084 / 10,084 | Fixed (`b8c93bed`) |

**Summary:** no P0 product defect was found in Round 11. One P1 operational defect (L01) was found during package verification and fixed. One P2 presentation defect (D01) was found while reconciling the cross-module audit and fixed.

## 24. Remaining defects

| ID | Defect | Severity | Status |
|---|---|---|---|
| R-01 | Finn og forstå renders 5,000-row lists slowly (§20) | P2 | Open, documented; mitigate with filters |
| R-02 | The import list re-renders about 0.3 s after first showing (H03 trigger); a tester may see a button flicker | P3 | Open, documented |
| R-03 | Shared header and context strip are English on Norwegian workspaces («No project selected», «the active Target Environment …») | P3 | Open, documented (changing would also change asserted wording) |
| R-04 | B33 no search in Finn og analyser; B65 revision not shown | P3 | Open |
| R-05 | Two backend tests fail intermittently under full-suite memory or CPU load (`Run_TimeoutIsEnforcedPerRequest`, `CI_DEF_3_the_connect_callback…`); both pass when run alone (§19). `CI_DEF_3` failed again in Phase 2 under load; diagnostic reruns could not reproduce it (Addendum A.2) | P3 (test stability) | Open, documented; not weakened |
| R-06 | `appsettings.json` in the package carries the generic development connection string (overridden by the launcher; not a secret) (§28) | P3 | Open, documented |
| R-07 | Cross-module architecture gaps from `birknext-cross-module-integration-audit-2026-11-30.md` (reconciled in its addendum): no finding → test → execution chain for FQR, AQR and IQR; release evidence not aggregated across owners; two traceability models; no shared E2E flow identity; links open module overviews, not the exact record | P1/P2 (architecture) | Phase 2 (Addendum A): D1, D3 and D2 implemented; D4 verified; D5 narrowed; P2-01 and P3-01 not done, with reasons |
| R-08 | Release Readiness page retired (2026-11-19); the canonical release assessment API has no UI consumer | Information | Documented; the Dashboard section and Critical E2E are the release views (D01) |

## 25. Known limitations

- BirkNext validates execution against the **configured** environment binding, not the physically deployed version. People are responsible for the binding.
- Each Windows user runs an independent instance: own database, ports and data. There is no shared database or real-time collaboration.
- The package is not Authenticode-signed. `Update-BirkNext.exe` accepts only packages downloaded from the Azure DevOps pipeline, so a locally built package installs by extraction.
- There is no `--restore` command.
- Optional features need their own infrastructure; core operation needs none of them:

  | Feature | Needs |
  |---|---|
  | ZAP review | Container runtime |
  | Live M2LB | Network |
  | Azure analysis | Azure access |
  | Azure DevOps transfer | Azure DevOps access |

## 26. Skipped and unverified functionality

| Item | Reason | Where it goes |
|---|---|---|
| 20 backend skips (§19) | Prerequisites absent on this PC | NOT VERIFIED; opt-in run §8 |
| Opt-in failures (headless Edge; RealM2lb archive revision) | Environment, archive revision | NOT VERIFIED |
| TECH B31 (needs-clarification), B32 browser, B64 | No data, or product question | §7; H-03 |
| MT-E-05 retest recommendation | No deterministic signal | G-05 |
| Editing, translation and export in the browser | Not in a journey | E-03, E-08, E-11 |
| Browser E2E for REST, GraphQL and integrations; live targets | No targets | H-01..H-03 |
| Mid-write database failure | Not testable safely | — |
| Release-build performance | Measurements use a Debug build | K-06 |
| Anything on AVD | No AVD access | §27 |

## 27. AVD-specific verification requirements (remaining manual acceptance matrix)

| Area | Verification requirement | Why manual verification is required | Prerequisites | Risk | Acceptance criteria |
|---|---|---|---|---|---|
| Install / start | Extract, start, file check, UI (A-01..A-06) | Only Bufdir's AVD has its policies | AVD session, package | Blocked executables | Starts without admin, Docker or internet |
| Application control | AppLocker / WDAC / SmartScreen (A-04) | Organizational policy | IT | Unsigned binaries blocked | Allowed by IT rule, not bypassed |
| Persistence | Data survives logoff (A-07) | Depends on FSLogix / profile setup | AVD | Data loss on pooled hosts | Data present after re-login |
| Upgrade | From the version in use (B-01..B-09) | Real existing data | Existing installation | Migration on real data | Data preserved; rollback understood |
| Real sources | Import real internal applications (C, D, G) | Real content and size | Source zips | Discovery quality | Scenarios understandable |
| Technical targets | REST / GraphQL / integrations / auth (H) | Real network and credentials | Authorized test targets | Not reachable | Runs reach the targets; evidence without secrets |
| Multi-user | Concurrent users on one host (J) | Real session host | Two users | Port or profile collisions | Both run independently; no data leakage |
| Usability | Tester without help (K) | Human judgement | Tester | Adoption | Completes the flow unaided |
| Backup / restore | `--backup`, restore to an isolated folder (L) | Real storage and roles | Owner or IT | Unrecoverable data | Restored copy complete |
| Version assurance | Binding matches the installed version (F-02) | Only people know what is deployed | Test Lead | Results recorded against the wrong version | Responsible role named |

## 28. Release package contents

**Built with the established mechanism:**
- `scripts/build-tester-package.ps1` (only change this round: the three Norwegian documents);
- from a **clean worktree** of the release candidate commit;
- pinned inputs from `versioning/native-runtime.lock.json`. PostgreSQL 16.13 and k6 1.0.0 were downloaded once from their pinned official URLs, and all three SHA-256 values matched the lock;
- the Git LFS translation bundle was verified file by file against its manifest.

**Release package inventory**

| Artifact | Version | Location | Purpose | Verification status |
|---|---|---|---|---|
| `BirkNext-Tester-Windows-x64-1.0.0-local.zip` (386,140,994 bytes) | `1.0.0-local+89e90de967fe723c129b9cc9dba6049bb485d276` | `C:\Users\ajaan\source\v4out2\archive\` | The V4 release candidate | Built and content-checked; see §29 |
| `….zip.sha256` | — | same folder | Integrity: `2968d254e3b2d29c095a95200ae4c025b57cb3ded4d7eca2ba4de48da2241e4d` | Recomputed with `Get-FileHash`: equal |
| `build-manifest.json` (inside) | sourceCommit `89e90de9…`, `sourceDirty: false`, Release, .NET 8.0.34 self-contained, channel Local, provenance Partial (not a pipeline build) | package root | Traceability | Checked |
| `package-manifest.json` (inside) | 2,816 files + SHA-256, 102 migrations (7 contexts, integrity checked) | package root | Launcher integrity check | `--validate` PASS |
| `Start-BirkNext.exe`, `Update-BirkNext.exe` | same build | package root | Start, stop, status, backup, diagnostics; upgrade | Launcher runs (§29) |
| `AIAssisted\backend` (self-contained API, Playwright driver 1.48 for the browser-automation reviews), `AIAssisted\frontend` (WebAssembly, Blazor integrity check: 86 resources) | same build | — | The application | Built; start blocked on this PC (§29) |
| `runtime\postgresql` (1,589 files), `runtime\k6`, `runtime\translation` (HPLT en→nb, CTranslate2 4.9.0) | 16.13 / 1.0.0 / pinned revision | — | Local database, performance tests, offline translation | PostgreSQL started (§29) |
| `docs\` | — | — | `BirkNext-V4-installasjon-og-oppgradering.md`, `BirkNext-V4-manuell-akseptansetest.md`, `BirkNext-V4-release-notes.md`, the English installation and upgrade/recovery guides, SBOM | Present |
| `licenses\`, `config\runtime-manifest.json`, `README.txt` | — | — | Notices, runtime contract, one-page start | Present |

**Exclusion check** (2,817 files, 811 MB unpacked):

| Searched for | Result |
|---|---|
| `obj`, `TestResults`, `.git`, `__pycache__`, `App_Data`, `node_modules` | None present |
| `appsettings.Development/Local.json`, `.env`, `.pyc`, `.trx`, `.pfx`, `.key`, `.pem`, `launchSettings.json` | None present |
| Test assemblies | None present |
| `C:\Users\…`, the developer's user name, `sdd-repos`, credentials, private keys (381 text files) | No real hit |

**Four false positives in the text scan:**
- minified React and MSAL JavaScript;
- an XML doc comment describing path redaction.

**One finding (P3, R-06):**
- `AIAssisted\backend\appsettings.json` carries the generic development connection string (`localhost`, user and password `birknext`). It is a placeholder, not a secret.
- The launcher always replaces it with per-user credentials protected by DPAPI (`Hosts.cs`, `ConnectionStrings__Default`).
- Not changed in V4, because it would change generic startup. Recommended cleanup after acceptance.

**Version number:** the product version stays `1.0.0`. The single source is `versioning/BirkNext.Version.props`; its policy is to change it in a reviewed commit, and backups and packages are compared against it. A V4 version number and an official tag were **not** set, because both need explicit authorization.

**Superseded package** (kept as evidence, not distributed): built from `45ca8d01`, SHA-256 `61525b2e0c2eff75feedcfcfc18530e04eb11489e70c7449bcb35bac33ff6e69`. Replaced because of DEF-V4-R11-L01.

## 29. Package verification results

Each package was extracted into a new, empty folder outside the repository, with its own `--data-dir`. Nothing in `%LOCALAPPDATA%\BirkNext`, the repository's App_Data or any user database was touched.

| Check | `45ca8d01` package | `89e90de9` package (release candidate) | Status |
|---|---|---|---|
| `--validate` (every file against its SHA-256) | exit 0, 2,816 files, 42 s | exit 0, 2,816 files, 34 s | **VERIFIED** |
| Launcher starts (unsigned `Start-BirkNext.exe`) | yes | yes | **VERIFIED** |
| Bundled PostgreSQL: initdb, start on 127.0.0.1:55432, database and roles created | yes | yes | **VERIFIED** |
| `--status` (profile, versions, database state) | — | TesterNative, PostgreSQL 16.13, k6 1.0.0, offline translation, database Initialized | **VERIFIED** |
| Backend start | refused by Windows; the launcher reported «unexpected error: No process is associated with this object» and skipped the clean database stop (stale `postmaster.pid`) | refused by Windows; the launcher reports «Windows did not allow the BirkNext service to start … Ask IT», logs the cause («Ingen tilgang»), and stops PostgreSQL cleanly (exit 0) | **BLOCKED** by policy; the launcher fix (L01) is **VERIFIED** in the package |
| Frontend and backend availability, import, restart with data, shutdown of the running application | — | — | **BLOCKED on this PC** → acceptance A-01..A-07 |
| `--backup` | — | refused, fail-closed: «cannot read 1 of its own files (BirkNext.Api.exe) … ask IT». After the block, Defender also denies reads of the file. | BLOCKED (correct behaviour) |

**Cause of the block** (Defender event 1121, Microsoft-Windows-Windows Defender/Operational, 2026-11-30 08:50:36Z):
- Attack Surface Reduction rule `01443614-CD74-433A-B99E-2ECDC07BFC25`, «Block executable files from running unless they meet a prevalence, age, or trusted list criterion».
- Path: `…\AIAssisted\backend\BirkNext.Api.exe`; parent process: `Start-BirkNext.exe`.
- A freshly built, unsigned executable has no prevalence on this Bufdir-managed PC.
- The block was **not bypassed.** Running the same code through another host would circumvent a security control.

**Consequence for Bufdir:**
- The same ASR rule may apply on AVD.
- Before acceptance, IT must decide how BirkNext is approved. Options:
  - code signing;
  - an ASR exclusion for the package folder;
  - a pipeline package that gains reputation.
- This is blocker B-ASR (§32). It is in the installation guide (7.1), the checklist (A-04, Bufdir item 1) and the release notes.

**The application itself is verified to run outside the package:** the same code started in the isolated browser host for all 56 journeys (§17).

**What was NOT verified locally:**
- the packaged backend and frontend serving the application;
- import, restart and persistence through the package;
- shutdown of a running packaged BirkNext.

These are acceptance cases A-01..A-07 and B-01..B-08.

**Traceability:** the package's `build-manifest.json`, the backend and frontend informational versions and the launcher banner all name `89e90de967fe723c129b9cc9dba6049bb485d276`, with `sourceDirty: false`.

## 30. Installation and upgrade documentation

**Norwegian:** `docs/BirkNext-V4-installasjon-og-oppgradering.md`, shipped in the package `docs\`. It covers:
- new installation;
- upgrade with backup;
- rollback limits;
- AVD items to confirm;
- troubleshooting for the 13 listed situations.

It is based on the actual launcher, updater and the English guides:
- `docs/deployment/birknext-windows-tester-installation.md`;
- `docs/deployment/birknext-windows-tester-upgrade-recovery.md`.

Both English guides also ship in the package.

## 31. Manual acceptance checklist

**Document:** `docs/BirkNext-V4-manuell-akseptansetest.md`, in Norwegian.

**Scope:** 106 cases in areas A–L:

| Area | Cases |
|---|---|
| A – Installation and start | 9 |
| B – Upgrade | 9 |
| C – Applications and source import | 7 |
| D – Finn og forstå | 7 |
| E – Planlegg og klargjør | 11 |
| F – Environment and execution | 20 |
| G – Changes and traceability | 6 |
| H – Technical testing | 8 |
| I – Reports and status | 7 (I-07 added after the audit reconciliation) |
| J – Multiple users on AVD | 9 |
| K – Usability | 7 |
| L – Backup and recovery | 6 |

**It also contains:**
- [AVD] and [INTERN] markings;
- all results left as «Ikke testet»;
- a summary sheet;
- an acceptance blocker table;
- six items to settle in Bufdir;
- a GO / NO-GO section.

**Release notes:** `docs/BirkNext-V4-release-notes.md`.

## 32. Release blocker register

| Blocker | Severity | User impact | Required action | Responsible role | Status |
|---|---|---|---|---|---|
| Server-side execution validation | P1 | Wrong-version results | — | Development | **Resolved** (R9/R10; browser re-verified R11) |
| Full browser regression on final code | P1 | Release confidence | — | Development | **Resolved** (§17) |
| Cross-workspace consistency | P2 | Conflicting figures | — | Development | **Resolved** (§13, X01 fixed) |
| Operation on Bufdir AVD not verified | P1 | Could not start or keep data | Run A, B, J, L | Test Lead / IT | **Open – manual acceptance** |
| REST / GraphQL / integration against real internal targets not verified | P1 | Technical testing usability | Run H-01..H-05 | Test Lead / technical testers | **Open – manual acceptance** |
| **B-ASR** – Microsoft Defender ASR «prevalence» rule blocked the packaged `BirkNext.Api.exe` on a Bufdir-managed PC (§29); AppLocker/WDAC may add to this on AVD | **P1 (environmental)** | BirkNext cannot start for testers | IT decides how BirkNext is approved: signing, ASR exclusion for the package folder, or a reputable pipeline package. Then run A-01 | IT / Test Lead | **Open – decision needed before acceptance.** Stronger after Phase 2: the new package's launcher itself is blocked (Addendum A.3) |
| Launcher hid the start-block reason (DEF-V4-R11-L01) | P1 | Undiagnosable start failure | — | Development | **Resolved** (`89e90de9`) |
| Rendering of 2,000+ rows | P2 | Slow large lists | Accept or plan a fix after acceptance | Test Lead / product owner | Open, non-blocking |
| Pipeline-built package for updater-based upgrades | P2 | Updater refuses a local build | Build in Azure DevOps if updater use is wanted | Build owner | Open, decision |

## 33. Risk register

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| Environment bound to the wrong version | Medium | Results against the wrong version | Visible binding with who and when; refusals name both versions; F-02 assigns responsibility |
| Defender ASR or application control blocks BirkNext on AVD | **High** (observed on a Bufdir-managed PC) | No start | B-ASR decision by IT before acceptance; the launcher now names the cause |
| AVD profile not persisted | Unknown | Data loss | A-07 before real use; backups copied off-host |
| Technical targets unreachable from AVD | Unknown | Technical testing limited | H-area early in acceptance |
| Large real applications feel slow | Medium | Adoption | Filters; K-06 measurement; post-acceptance fix if confirmed |
| Team expects shared data | Medium | Confusion, duplicated work | J-09 agreed routine; documented limitation |
| Upgrade on real data | Low–medium | Migration failure | Automatic verified pre-upgrade backup; one tester first (B-01) |

## 34. Final readiness recommendations

| Dimension | Recommendation | Basis |
|---|---|---|
| Development | **COMPLETE** | All planned work evaluated; no open P0 or P1 product defect |
| Automated verification | **COMPLETE**, with documented external limitations | All 56 journeys PASS on final code; backend and frontend in §18–§19; limitations in §26 |
| Manual Testing | **GO for acceptance** | §6 |
| Technical Testing | **CONDITIONAL GO** | Product workflow verified; live targets not verified (H) |
| Application and version integrity | **GO** (configured-version semantics) | §9–§10 |
| Data integrity | **GO** | §22 |
| Functional readiness | **GO for acceptance** | §4 |
| Performance | **CONDITIONAL GO** | Rendering bottleneck (§20) |
| Security | **CONDITIONAL GO** | AVD controls and real authorization in acceptance |
| Operational readiness | **PENDING MANUAL VERIFICATION**; **blocked on managed PCs until B-ASR is decided** | §27, §29, §32 |
| Release package | **READY – built, traceable, content-checked and integrity-validated**; running the packaged application **BLOCKED on this PC** by Defender ASR (not verified locally) | §28–§29 |
| Manual acceptance | **READY TO START once IT has approved the package (B-ASR)** | §31 |
| **Overall V4 release** | **PENDING** (not GO) | Stage 2 reached with one precondition; Stages 3 and 4 need Bufdir acceptance and a human decision |

**Release stages:**

| Stage | Status |
|---|---|
| Stage 1 – Development complete | Reached. No open P0/P1 product defect; L01 fixed. |
| Stage 2 – Ready for manual acceptance | Reached, with one precondition: IT must approve how BirkNext runs under Defender ASR and application control (B-ASR). The packaged application could not be started on this Bufdir-managed PC. |
| Stage 3 – Ready for operational use | Not reached (manual acceptance). |
| Stage 4 – Approved for release | Not reached (human decision). |

No further development round is recommended. New work only for confirmed acceptance defects.

## 35. Git commits and evidence references

**Round 11 commits** (local, `008-traceability-first`):

| Commit | Content |
|---|---|
| `994d6b26` | Context strip: mark the active environment's project when it belongs to another application (DEF-V4-R11-X01) |
| `9d511e39` | Browser journeys `MANUAL_RUN_lifecycle` and `XWS` |
| `9bc62c91` | Norwegian V4 documents; package script ships them |
| `45ca8d01` | Harness fixes H02, H03 |
| **`89e90de9`** | **Release candidate:** launcher fix L01 + regression test; Norwegian documents updated for the Defender block |
| (this report) | Final consolidated report (documentation only; not in the package) |

**Traceability of verification to the release candidate `89e90de9`:**
- `89e90de9` differs from `45ca8d01` only in:
  - `launcher/BirkNext.Launcher/Hosts.cs`;
  - one launcher test;
  - three Norwegian documents.
- The launcher is not part of the backend, frontend or isolated browser host. The browser regression (§17) and the backend and frontend suites (§18–§19), all run on `45ca8d01`, therefore cover identical product code.
- The affected area was re-verified on `89e90de9`: launcher and updater tests 83/83, plus the package-level check in §29.
- Broader regression was evaluated and is not required.

**Earlier V4 commits:** see §3 and the Round 10 report §30.

**Evidence** (session scratchpad, not in the repository; listed for traceability):

| Category | Folders and files |
|---|---|
| Round 11 browser runs | `res11-full` (TRX `testoverview-browser-20261130-052306.trx`, failure traces), `res11-rerun`, `res11-exec`, `res11-mrl1..4`, `res11-xws1..3` |
| Round 11 backend | `r11-be-base.trx`, `r11-be-optin.trx`, `res11-be\r11-be-final.trx` |
| Round 11 frontend | `res11-fe\r11-fe-final.trx` |
| Earlier rounds | `res8-full`, `res8-fix`, `res10-browser`, `res10-tech2..4`, `res10-exec`, `res10-exec3` (unchanged) |
| Performance | `perfcmp.py` comparison of the `large-journey.json` files |

**Release package:**
- `C:\Users\ajaan\source\v4out2\archive\BirkNext-Tester-Windows-x64-1.0.0-local.zip`;
- SHA-256 `2968d254e3b2d29c095a95200ae4c025b57cb3ded4d7eca2ba4de48da2241e4d`;
- package verification logs (secrets filtered): `res11-pkg`.

## 36. Handover to the Test Lead

**What you receive:**
- the release candidate package and its `.sha256` (§29);
- in the package `docs\`:
  - `BirkNext-V4-installasjon-og-oppgradering.md`;
  - `BirkNext-V4-manuell-akseptansetest.md`;
  - `BirkNext-V4-release-notes.md`;
  - the English installation, upgrade and recovery guides.

**What has been verified for you, automatically:**
- the full browser regression (56 journeys);
- the backend and frontend suites;
- the manual-run lifecycle;
- cross-workspace consistency;
- execution integrity;
- the 5,000-scenario dataset;
- package build and isolated start (§29).

**What only you can verify:** the checklist, starting with the P1 cases.

**Before any test – B-ASR:**
- On a Bufdir-managed PC, Microsoft Defender's ASR rule `01443614-CD74-433A-B99E-2ECDC07BFC25` blocked `AIAssisted\backend\BirkNext.Api.exe` of this locally built, unsigned package.
- Ask IT to decide how BirkNext is approved on AVD: signing, an ASR exclusion for the package folder, or a pipeline-built package.
- Then start with A-01.
- If BirkNext reports «Windows did not allow the BirkNext service to start», it is this block.

1. **A-01..A-07** – install, start and persistence on AVD (with IT for application control).
2. **B-01..B-08** – upgrade one tester from the version in use; keep the pre-upgrade backup.
3. **C, D, E, F** – a real internal application through import → Finn og forstå → plan → bind → execute, including the negative cases F-14..F-20.
4. **H-01..H-05** – REST, GraphQL, integrations, authentication and authorization against authorized internal test targets.
5. **J-01, J-02, J-05, J-07, J-08** – two users on one AVD host; then agree the collaboration routine (J-09).
6. **L-01, L-03, L-04** – backup and isolated restore with the BirkNext owner or IT.
7. **K-01** – a tester completes the flow unaided.

Then name the role responsible for environment bindings (F-02).

**Decide** GO / NO-GO in the checklist's final section. Report confirmed defects with the test ID; they are the only trigger for further development.

---

## Addendum A – Cross-module audit, Phases 0–2 (2026-11-30, after the Round 11 handover)

**Trigger:** the user handed over `birknext-cross-module-integration-audit-2026-11-30.md` and approved:
1. Phases 0 and 1 (reconciliation, and the release-view check);
2. Phase 2 as an explicit change request, without waiting for input.

The Phase 2 product decisions are recorded with their reasons in `birknext-phase2-cross-module-decisions-2026-11-30.md`.

**Constraints kept throughout:**
- no new migration;
- no change to history;
- no automatic pass;
- no merging of modules;
- nothing pushed or deployed.

### A.1 What was done

| Phase / item | Audit ref. | Result | Commit |
|---|---|---|---|
| 0 – Reconciliation addendum in the audit | — | P0-01 and P2-02 resolved by Rounds 8–10; P0-02 rested partly on the retired Release Readiness page | `0f21382f` |
| 0 – Tester documents corrected | — | Checklist I-04 was wrong; I-07 added; release notes corrected | `0f21382f` |
| 1 – Release view check | P0-02 | DEF-V4-R11-D01 fixed (Dashboard documentation cards say what they do not include) | `0f21382f` |
| 1 – Cross-workspace journey | — | DEF-V4-R11-H05 fixed (harness) | `0f21382f` |
| 2 / D1 – «Release evidence by owner» on the Dashboard | P0-02b, P1-05 (partial: run time and environment per owner) | Each owner's latest evidence side by side; never a decision | `43a6f36a` |
| 2 / D3 – «Prepare test from finding» | P1-01 | Cases carry a `TestCaseOrigin` (AQR, FQR, IQR); explicit and idempotent; starts not run | `56f7568d` |
| 2 / D3 – Exact links in both directions | P1-04 | Case → exact review run (AQR `?run=`, FQR `?storedRun=`, IQR `?run=`, the last one new); finding → its case | `56f7568d` |
| 2 / D2 – Model labels | P1-03 | Impact Analysis, the source-change impact panel and Traceability name their model | `6d145452` |
| 2 / D4 – E2E units | P1-02 | Verified: every counter names its unit; nothing is summed across them | `6d145452` (record only) |
| 2 / D5 – Defect path | P2-03 | Narrowed (see below) | `6d145452` (record only) |
| Tester documents | — | Release notes (new features, limitations), checklist H-09 and I-08 (108 cases) | Phase 2 documentation commit |

**D5 in detail:**
- Finding-level follow-up stays AQR-only.
- An FQR issue key is computed in the browser, so the server could not validate it; IQR runs have no project.
- FQR and IQR findings reach a defect through D3: the prepared case's execution records the defect.

**Not done, with reason:**
- P2-01: broader role workflows had no confirmed problem behind them.
- P3-01: the Skolenærvær catalog needs domain-confirmed identities; the audit itself says not to infer them.
- A stored cross-module E2E identity.
- A computed release GO.

### A.2 Verification

All runs below are on the Phase 2 code and use the approved limits:
- xUnit 2 threads, or 4 where stated;
- the 4.5 GB free-memory guard;
- one run at a time.

| Run | Scope | Result | Status |
|---|---|---|---|
| `p2-be-full` | Backend full, 4 threads | Stopped by the guard after 163 s (free 4.26 GB); Claude Code's memory protection also stopped the task; 1 failure before the stop (`CI_DEF_3`) | **INCOMPLETE**, not a regression result |
| `p2-be-full2` | Backend full, 2 threads | Stopped by the guard after 189 s (free 3.98 GB); 1 failure before the stop (`CI_DEF_3`) | **INCOMPLETE**, not a regression result |
| `p2-be-shard-g1..g6` | Backend full suite in 6 sequential shards (fresh test host each; the last two are the exact complement of the first four) | **7,786 tests** (= the expected 7,782 + 4 new): **7,765 passed, 1 failed, 20 skipped** | Complete. The failure is `CI_DEF_3` (shard g4, 30 s) |
| `p2-g4-expA` / `expB` | Shard g4 alone, without and with a raised thread-pool minimum (`DOTNET_ThreadPool_ForceMinWorkerThreads=64`) | 1,289 / 1,289 passed in each (1 min 3 s and 1 min, against 2 min 24 s in the failing shard) | Diagnostic |
| `p2-fe-d1`, `p2-fe-d3` | Frontend full after D1 and after D3 | 10,075 / 10,075; 10,083 / 10,083 | Complete |
| `p2-fe-final` | Frontend full, final | 10,083 passed, **1 failed** (DEF-V4-R11-T04) | Failure kept |
| `p2-fe-final2` | Frontend full, final, after T04 | **10,084 / 10,084** | Complete |
| `p2-browser` | XWS, EXEC_BLOCK, MANUAL_RUN_lifecycle, TECH_B13 (execution on) | **4 / 4 PASS**: XWS 70/70; MRL 33 PASS / 1 NV; TECH 54 / 5 NV / 4 N/A | Complete |

**`CI_DEF_3_the_connect_callback_lets_an_allowed_host_through`** (R-05):
- **Failures:** 3 under load or memory pressure (`r11-be-final2`, `p2-be-full2`, shard g4); 0 in 12 isolated or reduced-load executions.
- **Timing:** the fetch's own 20-second cancellation (`ContractSourceFetcher`, `CancelAfter(20 s)`) fired 10–25 s late. The process itself stalled, through thread-pool starvation or paging near the memory limit.
- **Cause:** not confirmed. The failure could not be reproduced on demand, with or without a raised thread-pool minimum.
- **Not changed:** the test and its timeout, as instructed.

**DEF-V4-R11-T04** (frontend test stability, P3):
- **What happened:** `ProjectImportMultiImportTests` read bUnit's JS invocation list on the test thread while the renderer was recording the focus call: «Collection was modified». This happened under full-suite load and passed 5/5 alone.
- **Root cause:** confirmed by the stack trace.
- **Fix:** the same assertions now run inside `WaitForAssertion`. Committed in `b8c93bed`.

**Unit, component and service tests added in Phase 2:**

| Area | Tests |
|---|---|
| D1 | `ReleaseEvidenceByOwnerTests` (9), `ReleaseEvidenceByOwnerPanelTests` (1) |
| D3 backend | `ScenarioCentricPlanningServiceTests` D3 ×3 |
| D3 frontend | `PrepareTestFromFindingTests` (6), `IntegrationQualityReviewDecisionTests` P1_04 ×2 |
| D2 | `TraceabilityPageTests` D2 |
| D01 | `DashboardPageTests` D01 |

### A.3 Release package after Phase 2

| Item | Value |
|---|---|
| Package | `BirkNext-Tester-Windows-x64-1.0.0-local.zip` |
| Location | `C:\Users\ajaan\source\v4out3\archive\` |
| Size | 386,174,117 bytes |
| SHA-256 | `08c26829f92e4920fe6417383f6eef93dc997bae07be6a20d938ec6404b9ae6f` (the `.sha256` file matches `Get-FileHash`) |
| Source commit | `b8c93bed2218aa8f3cfcffebf17e1371635deb26`, built from a clean worktree, `sourceDirty: false`, Release, 102 migrations (none new) |
| Exclusion scan | No forbidden files |
| Documents | The three Norwegian documents, in their Phase 2 versions, are included |
| Supersedes | The `89e90de9` package (§28–§29, `v4out2`, kept as evidence; **do not distribute**) |

**Isolated verification on this PC: BLOCKED.** Microsoft Defender's ASR prevalence rule (`01443614-…`, event 1121) now blocks the newly built, unsigned **`Start-BirkNext.exe`** itself («Ingen tilgang»). Even `--validate` could not run. The block was not bypassed.

**What still holds from the `89e90de9` package:** the launcher and the package scripts are byte-identical between `89e90de9` and `b8c93bed` (0 lines of diff). So these results still apply to the launcher code:
- `--validate`;
- bundled PostgreSQL;
- `--status`;
- the L01 «Windows did not allow …» message with a clean database stop.

**What is not verified for this package:** running it at all on a Bufdir-managed PC. This strengthens **B-ASR** (§32): IT must approve BirkNext before acceptance can start. Options are signing, an ASR exclusion for the package folder, or a pipeline package with reputation.

**Release candidate for manual acceptance:** this package, from `b8c93bed`. The report commit that follows changes documentation only and is not part of the package.
