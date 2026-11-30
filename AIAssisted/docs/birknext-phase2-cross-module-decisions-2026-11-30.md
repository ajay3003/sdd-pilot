# BirkNext – Phase 2: cross-module decisions (2026-11-30)

**Status:** approved change request after Round 11. The user asked for Phase 2 to be implemented without waiting for input («implement phase 2 as suggested by you. Dont wait for my input»).

**Basis:**
- `birknext-cross-module-integration-audit-2026-11-30.md`, with its Round 11 addendum;
- a read-only code survey of the current branch.

**Who decided:** the user delegated the product decisions in step (a) of the Phase 2 plan. Each decision below records its reason. Any decision can be reversed without a data migration.

**Constraints kept:**
- no new database migration (one would stop the work for approval);
- no change to historical records;
- no automatic «pass»;
- no merging of the specialist modules;
- no push or deployment.

---

## D1 – Release decision: no BirkNext GO; an owner-by-owner evidence overview

**Decision:**
- BirkNext does not compute an overall release GO. Release approval is made outside BirkNext, as the retired Release Readiness page already stated.
- The Dashboard gets a read-only **«Release evidence by owner»** overview. Each owner shows its latest evidence for the selected application and active environment:
  - manual and technical execution (counts);
  - the latest run of API, Integration and Frontend Quality Review (time, findings, environment);
  - Performance (latest run verdict);
  - the Critical E2E flows (latest status).
- **«Not run»** is shown when an owner has no evidence. Evidence is never combined into one decision, and nothing turns green because evidence is missing.

**Why:**
- The canonical assessment API has no UI consumer (R-08).
- A computed GO would need mandatory dimensions that the organisation has not defined.
- An overview answers the audit's actual gap: users cannot see the evidence in one place. It does so without claiming a decision.

## D2 – Traceability authority: canonical for release, legacy for impact, both labelled

**Decision:**
- The canonical `Relation`/`Verifies` graph stays the authority for requirement test design (Relationship Review).
- The legacy `TraceLink`/`Covers` links stay the basis for Impact Analysis.
- There is no bridge and no synchronisation.
- Each view says, visibly, which model it uses and that the two can differ.

**Why:**
- A bridge would copy or confirm links silently.
- Labelling removes the confusion without touching data.

## D3 – Findings can become tests, explicitly, with their origin

**Decision:** an explicit action, **«Prepare test from finding»**:

| Review | Unit | Becomes | Default kind |
|---|---|---|---|
| API Quality Review (AQR) | a finding | a technical case | Technical |
| Frontend Quality Review (FQR) | a logical issue | a case | Manual (tester may choose Technical) |
| Integration Review (IQR) | a finding | a technical case | Technical |

**How it works:**
- The case is added to an existing project test plan that the tester chooses, through the existing «add hand-written case» endpoint.
- The case stores an **origin reference**: review, run id, stable finding key, title, severity and environment. It lives in the case JSON, and a missing value is omitted, so existing plan fingerprints are unchanged.
- The case shows its origin, with a link back to that review run.
- Preparing the same finding again for the same plan returns the existing case (idempotent).
- A prepared case is **never** «passed»: it starts «not run» like every case.

**Why:** this closes the finding → case → plan → execution → result chain with the existing plan and execution stores, without a migration.

## D4 – E2E flow identity: keep the shared read key, label the units

**Decision:**
- `E2EFlows.KeyOf` stays the shared logical-flow key. It is already used by the Technical and the Manual E2E figures.
- Critical E2E keeps its own flow definitions as the release-gate authority.
- No identity is stored or migrated.
- Every E2E counter names its unit: logical flows, scenarios, cases, or Critical E2E flows.

**Why:** the audit found different units, but no double counting. Labelling is the safe step. A stored cross-module identity would need a migration and an alias policy.

**Result (2026-11-30): verified, no change needed.** Every E2E counter already names its unit.

| Counter | Where | Unit named |
|---|---|---|
| Testoversikt E2E figures | `TechnicalTestingDashboard.cs:200-206` | «Logiske E2E-flyter» (flows by `E2EFlows.KeyOf`), «Bekreftede E2E-scenarioer», «E2E-kandidater (scenarioer)», «E2E-testtilfeller» |
| Teknisk testoversikt | `TechnicalTestingDashboard.cs:149-151` | «Logiske tekniske E2E-flyter», «… E2E-scenarioer» |
| Manual Testing KPI tile | `ManualTestingOverviewPresentation.TileMeaning` | Documented E2E tests only; it says explicitly that suggested E2E scenarios from other sources are not counted |
| Critical E2E | its own page | «critical flows», its own definitions and the release-gate authority |
| Owner overview (D1) | Dashboard | «enabled flows, latest run each» |

No two of these are added together anywhere.

## D5 – Defects: external reference, one lifecycle per owner

**Decision:**
- Defects stay external (for example Azure DevOps). BirkNext keeps an external reference and a status per owner:
  - manual run defects (existing);
  - technical findings (existing for AQR, **extended to FQR and IQR** through the existing `technical_findings` store, new `Source` values, no migration).
- No local shared defect entity is created.

**Why:** the store and the status lifecycle already exist for AQR. Reusing them gives FQR and IQR findings follow-up and an external reference without a new table.

**Revised during implementation (2026-11-30):** finding-level follow-up for FQR and IQR is **not** added. The path to a defect goes through D3 instead.

- **FQR:** the logical-issue key is computed in the browser (`FrontendQualityLogicalIssueGrouper`). The server cannot check that a key it would track exists in the stored run, so tracking it would trust the client. That breaks the rule that the server validates every write.
- **IQR:** runs have no project (`integration_review_runs` has no `ProjectKey`). A project-scoped follow-up would first need a policy for linking a run to a project.
- **What FQR and IQR findings get instead:** the finding is prepared as a test case (D3). Its execution records the defect:
  - `DefectReference` on technical results;
  - manual run defects with `ExternalReference` and an Open / Ready for retest / Closed lifecycle.
  
  Every step of that path is server-validated.
- **AQR:** keeps its existing finding-level follow-up.

## Not done in Phase 2, with reason

| Item | Reason |
|---|---|
| P2-01 role-oriented workflows beyond «Prepare test from finding» | Covered by D3 for the main handoff. Broader workflow redesign has no confirmed problem behind it. |
| P3-01 Skolenærvær domain catalog | Needs domain-confirmed scenario identities and expected outcomes. The audit itself says not to infer them («don't fabricate link»). |
| A stored cross-module E2E identity | D4. |
| A computed release GO | D1. |

## Implementation order

1. **D1** – evidence overview on the Dashboard; read-only, existing APIs.
2. **D3** – origin reference on cases, and «Prepare test from finding» in AQR, FQR and IQR, with a backlink.
3. **D5** – follow-up and external reference for FQR and IQR findings.
4. **D2** – model labels on Impact Analysis and Traceability.
5. **D4** – unit labels on the E2E counters.

Each step gets its own tests and commit. The affected test suites are rerun after each step.
