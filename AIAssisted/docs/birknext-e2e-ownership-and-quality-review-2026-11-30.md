# BirkNext — E2E ownership and quality review (M2LB)

**Date:** 2026-11-30 · **Branch:** 008-traceability-first · **Baseline HEAD:** `95929893` · **Fix commit:** `7dc9f11e`
**Reference application:** M2LB, `AIAssisted/testdata/M2LB.zip`
- sha256 `22339207cd2ef2f75ea418f66037c2ccacd8df7aad3cd89ddf73bd2a439c28f0`
- 2,361 files, archived 2026-10-28

**Comparison archive (V2):** `M2LB-language.zip`
- sha256 `a5c083c8…`
- 2,612 files, 2026-11-03

**Method:**
1. A read-only inventory of the real source.
2. The real discovery producers run over every M2LB `spec.md`, the Skolenærvær guide and the Skolenærvær test pack, in an isolated test (`E2EOwnershipMeasurementTests`).
3. A code audit of every consumer of module, flow and status.

No imported code was executed. No user data, OpenSpec, App_Data, plan or run was touched.

---

## 1. Executive summary

**Root ownership (the suspicion): partly confirmed, but not as suspected.**
- Specification scenarios keep their module: 917 M2LB candidates, none at «Prosjektnivå».
- Cross-service journeys (guide and test pack) have **no owning module**. They are application-level by design, shown under «Uten modultilknytning», not at the root.
- **A real defect existed, DEF-E2E-OWN-01.** BirkNext had three different module resolvers, and they disagreed:
  - Finn og forstå's «Modul» grouping read the first evidence path containing `/specs/` from *any* source. As a result:
    - 4 Skolenærvær guide scenarios were grouped under **«Prosjektnivå» (root)**: Barnet finnes ikke, Barnet dukker opp senere, Person er utilgjengelig, Key Vault er utilgjengelig.
    - 2 more, including the E2E candidate «Bufdata-fil», went under a module literally named «M2LB (6).zip:Skole».
  - A new plan's «Modul» suites put **481 of 917** M2LB specification candidates under «Uten modul». These were 475 requirements without an acceptance scenario, and 6 Hendelse scenarios outside a user story.
  - «Legg til scenarioer»'s module filter offered file paths («SkoleService/specs/001-skoleservice/spec.md»), «Module X» and guide-stage or journey names as «modules».
  - **Fixed** with one shared rule (§21). It is copy- and grouping-level only: no identity, plan, run or migration is changed.

**Frontend vs backend E2E.** M2LB has **no Skolenærvær UI** in either archive version.
- All Skolenærvær E2E work is backend or service-chain work.
- BirkNext discovers it without any frontend: 19 pack scenarios and 3 guide flows, with method proposed as «Manuell og teknisk».

**Manual / Technical / Both.**
- The method stays independent of E2E status, and an explicit choice is never overridden (verified in code).
- One weakness, a product decision: every specification scenario is proposed as *Manual*, including those of pure backend workers (HendelseAdapter, PersonAdapter, SkoleAdapter, Proxy).

**Accuracy: NOT YET MEASURABLE.** A blinded reviewer worksheet is provided (§11). Machine-proposed labels are not presented as ground truth.

**Skolenærvær observability.** Only the Altinn/TT02 segment is observable by BirkNext.
- Downstream checkpoints (MM/receiver, Skoletjenesten storage, Person lookup, lock, Parquet delivery, `skole.perioder`) stay NotAssessed.
- A run can reach Partial at most (`SkoleNaervaerJourneyPack.cs:1236-1237`). NotAssessed is never Passed (verified good behaviour).

**Label precision.** «Bekreftet E2E» / «Bekreftede E2E-scenarioer» now read «Kildebekreftet E2E» / «Kildebekreftede E2E-scenarioer». No human confirmation exists in BirkNext; «confirmed» means only that source evidence meets the rule.

---

## 2. M2LB source inventory (baseline V1)

The full inventory, with file and line references, was produced read-only and summarised here.

**Modules (14):** Aspire, Autorisasjon, CdcReplay, Frontend, Hendelse, HendelseAdapter, MeldingsutvekslerReceiver, Person, PersonAdapter, Proxy, Revisjon, SkoleAdapter, SkoleService, Tjeneste.
- There is **no root `specs/`**. Root `docs/` holds architecture, analysis (Skolenærvær reference, user stories), operations and plans.
- There is **no Meldingsutveksler (MU) module.** MU is external (NuGet `Buf.Meldingsutveksler.*`).
- `MeldingsutvekslerReceiver` is what the pack calls «MM / Meldingsutvekslermottak».

**Specifications:** 26 `spec.md` files.
- All are Draft except Frontend 004 (Approved) and Frontend 006 (no status).
- Three spec folders have no `spec.md`.
- Largest: SkoleService 001 (8 user stories, 72 Given lines), MeldingsutvekslerReceiver 001 (5/40), SkoleAdapter 001 (5/23).

**Measured discovery population:**

| Source | Count |
|---|---|
| Acceptance-scenario candidates | 442 |
| Requirement-only candidates | 475 |
| **Specification total** | **917** |

Specification candidates per module:

| Module | Candidates |
|---|---|
| Frontend | 191 |
| SkoleService | 127 |
| Tjeneste | 91 |
| HendelseAdapter | 87 |
| MeldingsutvekslerReceiver | 81 |
| Person | 78 |
| PersonAdapter | 62 |
| Autorisasjon | 52 |
| SkoleAdapter | 50 |
| Proxy | 39 |
| Hendelse | 30 |
| Revisjon | 29 |

**Tests:**
- Every test project is xUnit v3 with Shouldly, NSubstitute, WebApplicationFactory, WireMock.Net and Testcontainers (MsSql, Azurite, Redis, Service Bus and Event Hubs emulators); Frontend also uses bUnit.
- There are no Playwright, Gherkin, NUnit or MSTest tests.

**Formats:**

| Format | Files |
|---|---|
| `.razor` | 56 |
| `.graphql` | 27 |
| `autodoc/openapi.yaml` | 10 |
| Spec OpenAPI | 2 |
| `.md` | 538 |
| `.cs` | 1,296 |
| `.cshtml`, `.ts`/`.tsx`/`.jsx`, `.feature` | 0 |

**What code proves vs what docs declare:**
1. **V1 Person and Tjeneste lack the machine endpoints SkoleService calls** (DEP-01/02/08; V1 uses stubs or WireMock). V2 implements both.
2. **Code 6/7 children are still dropped by PersonAdapter** (`SecurityClassificationGuard.cs:37`) in both versions, although the SkoleService spec requires them (DEP-09).
3. **Nothing in the repository consumes `skole.*` topics.**

## 3. Frontend feature inventory

- Blazor WebAssembly (net10.0) with 13 routes: `/`, `/person`, `/person/{id}`, seven `/admin/*` pages, authentication and not-found.
- Specs 001–006 cover the dashboard, child search and profile, design polish, developer mode, access admin, and admin alignment.
- **No Skolenærvær route, component or Skole GraphQL client** exists in V1 or V2. The only «skole» text is mock Hendelse data.
- Caseworker follow-up for Skolenærvær exists only as SkoleService GraphQL (`followUpMissingReports`, `followUpMissingUtdanningsforhold`, `dekningStatistics`).
- An attendance-history screen is explicitly out of scope (`docs/analysis/skolenaervaer-user-stories.md:264`).

**Frontend status for Skolenærvær: «Not implemented» (and not specified as a screen).**

## 4. Backend integration inventory

**Skolenærvær chain (in code):**
1. Altinn
2. MU (external)
3. MeldingsutvekslerReceiver: XSD v2.0.1, mapping, then `POST /api/skole/v1/skolenaervaer/reports`. The answer is 200 `Received` or 422 with a `reasonCode`.
4. SkoleService: Person machine lookup, then store or hold, then outbox `SkolenaervaerReportChanged` on `skole.rapporter`.
5. Period lock (`LockSchedulerJob`, `PeriodLocker`, 11th at 06:00 Oslo; Tjeneste placements).
6. Parquet plus `_manifest.json` in `skolenaervaer-rapporter` and `skolenaervaer-dekning`, under `period=YYYY-MM/`, written once.
7. `SkolenaervaerPeriodClosed` on `skole.perioder` (no consumer in the repository).

**Separate inbound branch:** BiRK CDC (Debezium on Event Hubs) → SkoleAdapter → SkoleService `/api/skole/v1/utdanning/*`.

**Read surfaces:**
- `GET /api/skole/v1/operations/periods`
- SkoleService GraphQL (follow-up, coverage)
- Blob files and manifests
- Health and version endpoints
- Outcome and alert logs with `X-Correlation-Id`

**No API returns an individual report's content**, and there is no HTTP dead-letter listing (only a redrive CLI).

**No M2LB test proves the deployed chain:**
- `PeriodLockEndToEndTests` covers one module: Person, Tjeneste and Autorisasjon are WireMock and the bus is a spy.
- The receiver tests use a real Service Bus emulator, but SkoleService is WireMock.
- `RealSkoleTests` covers two modules but is skipped unless opted in.
- Hendelse `EndToEndTests` says it is «structural only».

## 5. Root vs module ownership analysis (questions A–J)

The code paths audited are:
- `PlanStructure.ModuleOf/FactsOf` (`shared/TestPlanStructure.cs`)
- `ScenarioSearchFilter.ModuleOf` (`shared/ScenarioSearchFilter.cs`)
- `ScenarioGrouping.ModuleOf` (`frontend/.../ScenarioGrouping.cs`)
- `TestScenarioDiscoveryEngine.SpecModule/FromSpecification/FromGuide/FromPackJourneys`
- `ScenarioSourceBasisResolver` (the specification selection)
- `DiscoveryScope`
- `E2EFlows.KeyOf`

| Question | Finding |
|---|---|
| **A. Is root the real owner or a display scope?** | Display scope. «Prosjektnivå» is returned only for a specification outside `<module>/specs/`. E2E flows have no owner field at all; they are application-level by construction (no specification path). |
| **B. Does missing module metadata fall back to root?** | **Yes, before the fix.** In Finn og forstå, any evidence path containing `/specs/` was parsed by first segment, so archive-labelled guide evidence (`M2LB.zip (…):SkoleService/specs/…`) became «Prosjektnivå» or a pseudo-module. In plans, a missing story meant «Uten modul» even when the specification path was in the evidence. Fixed (DEF-E2E-OWN-01). |
| **C. Are module-owned E2E scenarios visible when filtering by module?** | No module owns an M2LB E2E scenario. Every E2E candidate is a guide or pack flow. A module filter therefore never shows them, and the «Modul» grouping lists them under «Uten modultilknytning». Participating modules are recorded (pack steps' `FromComponent/ToComponent`, the guide's «Systems involved»), but not used for filtering. That is a product decision (§24 PD-1). |
| **D. Can one journey reference several modules?** | Yes, as data (step components or the guide systems template), not as a module facet. |
| **E. Is the same journey in the overview and a module view without duplicates?** | Yes. Snapshot-based providers run once per source, independent of the selected specification, so a journey appears in every module scope as the *same* candidate (same CanonicalKey and CandidateId). Counts use the complete population (`ScenarioDiscoveryCache.ProjectPopulation`), so no double counting occurs. |
| **F. Does grouping by source path fragment ownership?** | Only through the defect in B. The specification path is also the identity part (`SourceIdentityOf(... SpecFile ...)`) and is unchanged. |
| **G. Do root specs about module functionality keep module links?** | M2LB has no root specifications. Root `docs/analysis/*` are not parsed as specifications, so no relationship is created or lost. A root specification would show as «Prosjektnivå» (honest; no inference). |
| **H. Do module specs describing cross-service behaviour keep application-wide E2E visibility?** | They stay module-owned functional scenarios. The SkoleService spec is the main cross-module spec, but every one of its 127 candidates is NotE2E/BusinessFunctional, because a specification acceptance scenario never claims a boundary (`E2ERules`). The cross-service view comes from the guide and the pack. Product decision PD-2. |
| **I. Does changing scope preserve identity, method choice, plan links and history?** | Yes. `SourceIdentity` = specification file + Given + When, independent of the module label (`TestScenarioDiscoveryEngine.cs:278-280`). Method choices are keyed by SourceIdentity (`DecisionsByIdentity`). The fix changes no identity. |
| **J. Is apparent root ownership a legitimate capability grouping?** | The «Uten modultilknytning» group *is* the application/business-capability level (guide stages: «Skoletjenesten tar imot», «Levering til Bufdata»; pack journeys: Rapportmottak, Periodeavslutning, Utdanningsdata). Its label hides that. Product decision PD-1 (label and participating modules). |

## 6. Current classification architecture

BirkNext already separates the four concepts the review asked about:

| Concept | Where it lives |
|---|---|
| Source ownership | Specification path (`Story.SpecificationPath` / evidence) |
| Business capability | Guide stage / pack journey (`Area`) |
| Participating modules | Pack step components; guide «Systems involved» template |
| Execution method | `E2EAssessment.Proposed` vs `Decided` |

E2E status (Confirmed / Candidate / NotE2E / NeedsClarification) is a third, independent axis (`shared/TestWorkClassification.cs:93-188`).

**What's missing:** a first-class «participating modules» projection usable as a filter. See PD-1 (read-only projection, no persistence).

## 7. Manual / Technical / Both matrix (measured, M2LB)

| Source | E2E status | Subject | Proposed method | Count |
|---|---|---|---|---|
| Specification (all 12 modules) | NotE2E | Business | Manual | 917 |
| Guide scenarios with > 1 system | Confirmed 2, Candidate 1 | BusinessE2E | Both | 3 |
| Guide scenarios / step checks, single system | NotE2E | Business | Manual | 21 |
| Pack journeys (Rapportmottak, Periodeavslutning, Utdanningsdata) | Confirmed 11, Candidate 8 | TechnicalE2E | Both | 19 |

**Verified good behaviour:**
- A method choice never promotes a candidate (`E2ERules.Assess`; the reason text records the choice).
- A choice that differs from the proposal is kept and shown as a deviation (`E2EAssessment.Deviates`).
- Choices survive reload, scope change and source V1→V2 when the SourceIdentity is unchanged.
- Choices are not guessed on ambiguity (`TestKindContinuityResolver`).

**Weakness (product decision PD-3):** «Manual» is proposed for backend-worker specifications (HendelseAdapter 87, PersonAdapter 62, SkoleAdapter 50, Proxy 39, Revisjon 29 candidates) whose acceptance scenarios are Debezium, queue and health behaviour. The tester can correct this, but the proposal is weak evidence.

## 8. Frontend-not-available behaviour (Skolenærvær)

| Check | Result |
|---|---|
| 1. Backend E2E discovery continues without a frontend | Yes: 22 E2E candidates/flows from the guide and pack; the UI provider reports its own state separately. |
| 2. Backend E2E can be prepared without a UI | Yes: pack and guide candidates prepare like any other candidate (steps from the pack/guide). |
| 3. Technical readiness does not require a UI | Yes: the pack prerequisites are TT02, the executor and downstream sources; none is UI. |
| 4. Manual preparation with human-operated tools | Possible for the Altinn TT02 submission. Downstream outcomes have no human-observable surface except GraphQL follow-up/coverage and operations/periods, which need roles. |
| 5. Missing frontend never Passed/Failed/executable | Verified: no UI candidates are invented for Skolenærvær; the UI provider lists only existing routed pages. |
| 6. UI cases stay separate | Yes (UiSource capability). |
| 7. Backend journey stays valid when a frontend is added | Yes: the journey key `journey:{pack}:{journey}` is not UI-dependent. |
| 8. Adding a frontend does not re-key | Yes: UI candidates get their own `ui:` keys. A UI flow for the same business journey would be a *separate* flow (no alias), which is PD-4. |

**State to show:** «Frontend: Not implemented».
- BirkNext has no persisted state for this. The UI provider says «No Razor or HTML page …», which is accurate for an empty UI, but not for «a UI exists, without this feature».
- Optional enhancement OE-1: show «Not implemented in the source» per business journey, read-only.

## 9. Business vs technical E2E

- **The guide is the business view:**
  - «Gyldig rapport» (Confirmed BusinessE2E, Altinn → MU → MM → Skoletjenesten)
  - «Bufdata-fil» (Candidate)
  - «Utdanningsendring» (Confirmed)
- **The pack is the technical view:** Rapportmottak 12 scenarios, Periodeavslutning 6, Utdanningsdata 1.
- The same business journey «valid report» therefore exists **twice**, as two separate logical flows: `guide:skolenaervaer/gyldig-rapport` and `journey:skolenaervaer:rapportmottak`.
  - This is not a duplicate defect: the two sources make different claims (business outcome vs technical chain).
  - Linking them needs an approved identity contract (PD-4).
- **Disagreement worth review:** the pack's «E2E-01 / MU-01 · Valid report» is only a *Candidate*, because the pack states no separate expected outcome. The guide's «Gyldig rapport» is Confirmed.

## 10. Logical journey and scenario matrix (independent, from source)

| Flow | Source basis | Grouping by source | BirkNext today |
|---|---|---|---|
| A Valid report | SS US1-1…6, 10; MU US1-1/2 | **Own business journey** | Guide «Gyldig rapport» Confirmed; pack valid-report Candidate |
| B Missing child (expected, no report) | SS US6-1/5/6/9, US8-1 | Variant of H plus follow-up read | Guide «Barnet finnes ikke» means *unknown child* (C), so B is **not represented** as a journey (spec scenarios only) |
| C Child created later | SS US4-1/2, FR-006 | Variant of A plus a sweep sub-journey | Guide «Barnet dukker opp senere» NotE2E (single step); pack person-not-found Candidate |
| D Code 6/7 | SS US2-1…8 | Cross-cutting rule (A/H/L/M) | Guide «Gradert barn» NotE2E. **Cannot pass end-to-end today (DEP-09).** |
| E Duplicate | SS US1-9, US5-6; MU US3-6 | Variant of A (idempotency) | Guide NotE2E; pack duplicate-report Candidate |
| F Correction | SS US5-1/3/5 | Variant of A | Guide NotE2E; pack correction Confirmed |
| G Withdrawal | SS US5-4, FR-020 | Variant of A | Guide «Trekk og sletting» NotE2E; **no pack scenario** |
| H Period lock | SS US3-1…6 | **Own business journey** | Guide «Periodelås» NotE2E (2 steps, 1 system); pack Periodeavslutning (6) Confirmed |
| I Downstream unavailable | MU US3-1/9/10/14; SS US4-4 | Technical sub-journey | Guide person-utilgjengelig / key-vault NotE2E; pack retrieval-decrypt Candidate |
| J Retry / dead letter | MU US3-2/3/11/12/15 | Technical sub-journey | Guide service-bus-retry / dead-letter / kvittering NotE2E |
| K CDC / events | SA US1–5; SS US7 | Technical sub-journey | Guide «Utdanningsendring» Confirmed; pack Utdanningsdata Candidate |
| L Read access | SS US8; FR-041 | Read checks, not a journey | Specification scenarios only |
| M Bufdata delivery | SS US3-1/2/6; FR-032–037 | Terminal step of H | Guide «Bufdata-fil» Candidate; pack bufdata-receives Confirmed |

**Groupings are correct as separate flows.** No variants are merged by title; the 2 duplicate titles in the population belong to different identities.

**Missed or under-represented (recall evidence):**
- B as an expected-population journey.
- G withdrawal in the pack.
- Every SkoleService acceptance scenario that *does* describe a chain (for example US3-1 lock → Parquet → event) is NotE2E, because specification scenarios never claim a boundary.

## 11. Independent oracle: proposal and results

**Status: NOT YET MEASURABLE.**
- The labels below are a machine-proposed reference, **not** human-adjudicated ground truth.
- No precision, recall or F1 is reported.

**Reviewer worksheet (blinded).** Give the reviewer the *source text* column only, in shuffled order. Categories:

| Code | Meaning |
|---|---|
| A | Business E2E |
| B | Technical E2E / integration |
| C | Single-module functional |
| D | API / component |
| E | Needs clarification |
| F | Not E2E |

| # | Source item (shown to reviewer) | Proposed | Engine |
|---|---|---|---|
| 1 | Guide «Gyldig rapport» | A | Confirmed BusinessE2E |
| 2 | Pack «E2E-01 · Valid report» | B | Candidate TechnicalE2E |
| 3 | SS US1-1 (valid report stored) | C | NotE2E |
| 4 | SS US3-1 (lock → Parquet → event) | B (single service, multi-store) or C | NotE2E |
| 5 | Guide «Periodelås» | A | NotE2E |
| 6 | Pack «Close valid period» | B | Confirmed |
| 7 | Guide «Gradert barn (kode 6/7)» | E (blocked by DEP-09) | NotE2E |
| 8 | Guide «Korrigert rapport» | C (variant of A) | NotE2E |
| 9 | Pack «E2E-07 Correction» | B | Confirmed |
| 10 | Guide «Bufdata-fil» | A (terminal step of H) | Candidate |
| 11 | Pack «PII absent» | D/C (check, not a journey) | Confirmed |
| 12 | Pack «Coverage/row count metadata» | D/C | Confirmed |
| 13 | MU US3-1 (SkoleService 5xx → pause) | B | NotE2E |
| 14 | SA US1 (Debezium create → Utdanning API) | B | NotE2E |
| 15 | Guide «Utdanningsendring» | B | Confirmed BusinessE2E |
| 16 | Frontend 002 child search | C (UI functional) | NotE2E |
| 17 | Proxy 002 health checks | D | NotE2E |
| 18 | Guide «Dead-letter» | B | NotE2E |
| 19 | Hendelse `EndToEndTests` TEST-E-01 | C («structural only») | not discovered (xUnit link only) |
| 20 | SS US8-1 follow-up list | C | NotE2E |

**Without human labels, report only:**
- Proposed vs engine agreement on the coarse question «is it E2E»: 11 of 20 agree, 9 disagree (rows 4, 5, 7, 11, 12, 13, 14, 18, 19).
- **These are disagreements to review, not errors.**

**To make accuracy measurable:**
1. Two reviewers label the shuffled source texts independently.
2. Adjudicate the disagreements.
3. Store the result in a versioned fixture next to `test-design-benchmark.json` (its `humanReview` is still «not reviewed»).
4. Only then compute TP/FP/FN/TN, precision, recall, F1 and the confusion matrix.

## 12. False positive / negative investigation

**Likely false positives (engine stronger than source):** Pack «PII absent» and «Coverage metadata» are *Confirmed E2E*, because any declared pack scenario inherits the journey's proven chain (`E2ERules.EvidenceOf`: IntegrationJourneys ⇒ proven). They are checkpoints of journey H, not journeys. Impact is low: they group into the same logical flow (`journey:skolenaervaer:periodeavslutning`), so flow counts are unaffected, but «Kildebekreftede E2E-scenarioer» counts them.

**Likely false negatives (engine weaker than source):**
- Guide «Periodelås» (2 steps, 1 component).
- SkoleService chain scenarios (US3-1).
- Receiver and SkoleAdapter resilience scenarios: specification acceptance scenarios can never become E2E candidates (`E2ERules`: Specification ⇒ «no system boundary»).

**Not caused by file or directory names:** the classifier reads capability, type and steps, never titles (verified). The *module* defect (DEF-E2E-OWN-01) was path-based display, not classification.

## 13. Grouping and identity analysis

| Check | Result |
|---|---|
| Logical flows (`E2EFlows.KeyOf`) vs scenarios | 27 flows over 43 guide/pack rows; pack 19 scenarios → 3 flows. Measured and asserted. |
| Different journeys with the same title | 2 duplicate titles in 960 rows, with different keys, kept separate |
| Same journey in several documents | Guide vs pack: two flows (PD-4) |
| Scope changes | The same candidate id in every module scope |
| V1→V2 | SkoleService `spec.md` changed only in FR-027/027a; acceptance texts identical, so SourceIdentity (file + Given + When) is unchanged and links are kept. Module renames (Tjeneste→TjenesteService etc.) change the specification **path**, so V2 candidates of renamed modules get new identities (PD-5). |
| More than 2,000 candidates | The full population is kept server-side (`Window`/`Search`, `NotKeptFacets`). The fix also corrects the facets, so «Modul» beyond the window no longer offers guide-stage names. |

**Counts are distinct units:** scenario ≠ flow ≠ case ≠ execution (`TechnicalTestingDashboard.cs:200-206`, D4). Critical E2E keeps its own run model.

## 14. Manual test-case quality (preliminary machine review, not a human score)

Rubric 0/1/2 across nine dimensions; maximum 18.

| Sample | Purpose | Prereq/role | Data | Steps | Observable | Negative | Done criterion | Source | Version | Total |
|---|---|---|---|---|---|---|---|---|---|---|
| SS US1-1 valid report (specification) | 2 | 1 | 0 | 1 | 1 | 0 | 1 | 2 | 2 | 10 |
| Guide «Gyldig rapport» | 2 | 1 | 1 | 2 | 1 | 0 | 1 | 2 | 1 | 11 |
| Pack «E2E-01 Valid report» | 2 | 2 | 2 | 2 | 0 (downstream NotAssessed) | 0 | 0 (no outcome) | 2 | 2 | 12 |
| SA US1 CDC create (specification) | 2 | 0 | 0 | 1 | 1 | 0 | 1 | 2 | 2 | 9 |

**Measured over the population:**
- 520 of 917 specification candidates have **no step**: the requirement-only candidates, which say «add the steps».
- 0 of 917 carry test-data needs.
- 5 of 24 guide items carry test data.
- 8 of 19 pack scenarios have no stated expected outcome.

**Classes:**
- **Ready for human execution:** guide/pack Altinn submission only.
- **Need test data:** all specification cases.
- **Need an observable endpoint:** every downstream Skolenærvær checkpoint.
- **Depend on an unavailable frontend:** none (no Skolenærvær UI is invented).
- **Too technical for manual testers:** CDC, dead-letter and pause scenarios.

## 15. Skolenærvær observability matrix

| Checkpoint | Expected state | Observer in BirkNext | Access needed | Evidence source | Status |
|---|---|---|---|---|---|
| Altinn/TT02 submission | Instance created, submitted | TT02 App API (synthetic TestID) | TT02 test user | Altinn instance evidence | Verified per run |
| MU queue / delivery | Message delivered to the receiver | None | MU ops (external team) | MU logs | NotAssessed |
| MM / MeldingsutvekslerReceiver | XSD pass, POST to SkoleService, completed | None (no HTTP read surface; outcome logs only) | Log Analytics / App Insights read | `OutcomeLogger` events, `X-Correlation-Id` | NotAssessed (missing capability: log query observer) |
| Skoletjenesten intake | 200 Received / 422 reason | None (the answer goes to the receiver) | Same | Intake log line | NotAssessed |
| Report stored / held | Row or held row | None (no read API; direct SQL only) | DB read view, not approved | SkoleService DB | Blocked: no contract |
| Person lookup | Child resolved | None | Same | Logs | NotAssessed |
| Period lock | Open → Locked → Delivered | None (operator-only; `GET operations/periods` exists in source) | Autorisasjon ops grant | REST | NotAssessed (an observer could be built on `operations/periods`, read-only; needs an approved grant) |
| Parquet delivery | Files plus manifest, write-once | None | Storage read (private endpoint) | Blob | NotAssessed |
| `skole.perioder` event | One `SkolenaervaerPeriodClosed` | None | Service Bus peek / monitor | Broker | NotAssessed |
| Bufdata consumption | Loaded | None (external) | Bufdata | n/a | NotAssessed (outside M2LB) |

**These are different assertions:** accepted ≠ processed ≠ stored ≠ validated ≠ locked ≠ delivered ≠ consumed.

**Observers:** none built, as instructed. The candidate with an established contract is `GET /api/skole/v1/operations/periods`, but it needs an approved ops grant.

**Code mismatch to note:** the pack text cites `PUT /api/skole/v1/drift/perioder/{periode}/laastidspunkt` (older Norwegian «Skole» generation), while M2LB.zip has `PUT /api/skole/v1/operations/periods/{period}/lock-time`. The pack states that it depends on the source generation (`SkoleDeliveryState`).

## 16. Discovery provider coverage

| Provider | M2LB result | Limits |
|---|---|---|
| Specification | 917 candidates from 26 `spec.md` files | 3 spec folders without `spec.md` skipped (correct); `docs/superpowers/specs/*.md` design notes contain essentially no scenarios |
| System guide | 22 scenarios plus 2 step checks | Guide is Draft, revision 1 |
| UI source | Frontend Razor routes (13 routes, application pages only) | React/Angular not analysed; **none exists in M2LB**, so no measured need |
| API contract | 10 OpenAPI + GraphQL autodoc schemas | Contract operation ⇒ NotE2E (correct) |
| Integration journeys | Skolenærvær pack: 19 scenarios | Declared journeys: none |
| Existing tests | xUnit [Fact]/[Theory]; **M2LB uses xUnit v3**, same attributes | Links only by explicit requirement or scenario reference; Hendelse TEST-E-01 is not a candidate |

**No new framework is needed:** M2LB has no NUnit, MSTest, Jest, Playwright or Gherkin.

**Recommendation OE-2:** a test-lead «source coverage» table. Its data already exists per capability (`DiscoveryCapability.Detail`/`Limitations`); it is a presentation of the existing details, without a new persisted model.

## 17. V1→V2 stability

| Change | Effect |
|---|---|
| SkoleService (unchanged acceptance texts) | Identities stable; FR-027/027a requirement-only candidates change fingerprint (marked changed) |
| Module renames (Autorisasjon/Hendelse/Tjeneste → *Service) | Specification path changes, so SourceIdentity changes. Old cases are kept (history); new candidates are discovered as new. No guessing (`TestKindContinuityResolver`). Method choices do not follow the rename. That is correct under the no-guess rule; a rename map would be PD-5. |
| New specs (Tjeneste 004, translations) | Discovered independently |
| Old executions | Never Passed for the new version (Round 11 V1→V2 lifecycle; not re-run here) |

## 18. Readiness and count semantics

**Testoversikt «Manuell E2E»** counts these distinct units:
- logical flows;
- scenarios that are **source-confirmed** (relabelled «Kildebekreftede»);
- candidates;
- scenarios without a case;
- prepared E2E cases;
- ready cases;
- cases affected by a source change.

**What the counts never mean:**
- No count implies execution.
- Prepared ≠ passed.
- NotAssessed ≠ success. Pack runs reach Partial at most while downstream steps are NotAssessed.

**Reviewer-confirmed: not implemented.** The label change prevents «Bekreftet» being read as human confirmation.

**Release evidence by owner (D1)** shows per-owner evidence and never a decision (verified in Round 11).

## 19. Cross-module traceability (D3)

The chain is: AQR/FQR/IQR finding → `TestCaseOrigin` (review, run, finding key, environment, prepared-at/by) → prepared case (idempotent on `Review|FindingKey`) → plan → execution → result.

- The case shows «Åpne funnet» back to its origin.
- **Requirement / scenario identity is not available from a finding**, and none is inferred: the case shows its origin, not a requirement.
- Verified by code reading and the existing D3 tests (backend ×3, `PrepareTestFromFindingTests` ×6); not re-run in a browser for this review.

## 20. Verified defects

### DEF-E2E-OWN-01: one scenario, three different modules (Severity: Medium; confirmed)

**Source:** M2LB.zip V1
- Guide `skolenaervaer` revision 1: scenarios `manglende-barn`, `barn-dukker-opp-senere`, `person-utilgjengelig`, `key-vault-unavailable`, `bufdata-fil`, `bufdata-retry`.
- 475 requirement-only candidates, for example `requirement:Autorisasjon/specs/001-translate-source-english/spec.md|FR-001`.
- 6 `Hendelse/specs/001-hendelsestjenesten` scenarios outside a story.

**Code:**
- `ScenarioGrouping.ModuleOf` (the first `/specs/` evidence of any source, split by `/`).
- `PlanStructure.FactsOf` (no evidence fallback).
- `ScenarioSearchFilter.ModuleOf` and `AddScenariosToPlan.Module` (Area fallback).

**Expected vs actual:**
- **Expected:** a scenario is in the module its own specification lies in, else in no module, the same on every page.
- **Actual:** guide scenarios showed under «Prosjektnivå» or «M2LB (6).zip:Skole»; 481 specification candidates showed under «Uten modul» in new plans; «Legg til scenarioer» listed file paths and stage names as modules.

**Evidence:** `E2EOwnershipMeasurementTests` failed before the fix, with:
- «Expected … Module to be "Autorisasjon" … but found <null>»
- «flows.Select(ScenarioSearchFilter.ModuleOf) … {"Periodeavslutning", "Rapportmottak", …}»

**Reproduce:**
1. Import M2LB.
2. Open Finn og forstå → Gruppering «Modul».
3. Look at the «Prosjektnivå» group.

**Impact:**
- A test lead believes journeys belong to the root.
- Module-structured plans hide half the specification population under «Uten modul».

**Action:** fixed (§21).

### Verified good behaviour (no change)

- The method choice is independent of E2E status, and the choice is kept.
- NotAssessed is never Passed.
- Flows, scenarios, cases and executions are distinct counts.
- There is no title-based merge.
- Identities are stable across module scope.
- The backend E2E is preparable with no frontend.
- No UI steps are invented.
- The full population is kept beyond 2,000.
- D3 is idempotent and exact.

## 21. Changes implemented (Tier 1)

1. **`PlanStructure.ModuleOf(DiscoveredScenario)`** (`shared/TestPlanStructure.cs`). One rule, in this order:
   1. the story's specification;
   2. else a test-specification's document module;
   3. else (specification capability only) the `.md` file of its own `specification`/`requirement` evidence;
   4. else null.

   Used by `PlanStructure.FactsOf`, `ScenarioSearchFilter.ModuleOf` (and so the server facets), `AddScenariosToPlan` and `ScenarioGrouping.ModuleOf`.
2. **Labels:**
   - `TestWorkClassifier.Label(E2EStatus.Confirmed)` reads «Kildebekreftet E2E».
   - Testoversikt reads «Kildebekreftede E2E-scenarioer» and «kildebekreftede og kandidater».

**Not changed:**
- Identities, CandidateId, SourceIdentity, CanonicalKey.
- Existing plans and suites (the structure is computed only at plan creation).
- Persisted data, rules and status values.
- Release scoring.

**No migration.**

## 22. Tests and actual results

| Run | Scope | Result |
|---|---|---|
| Backend (isolated artifacts, 4.5 GB guard, 2 threads) | `BirkNext.Api.Tests.Services.TestPlanning`, including the new `E2EOwnershipMeasurementTests` (3) | **695 / 695 passed** |
| Backend, before the fix | `E2EOwnershipMeasurementTests` | 2 failed (the defect), 1 passed (inventory) |
| Frontend, targeted | Grouping, AddScenarios, TechnicalTesting, ManualE2E, E2EFlow, PlanStructure, Discover, including the new `DEF_E2E_OWN_01_…` | **582 / 582 passed** |
| Frontend, full (isolated artifacts, 4.5 GB guard, 2 threads) | Whole `BirkNext.Web.Tests` | **10,085 / 10,085 passed** (10,084 before + 1 new) |
| Browser | Not run for this review | **Not browser-verified.** |

One earlier build attempt was stopped by the memory guard (free memory 3.88 GB, while the user's BirkNext instance was running). It was re-run single-node and was not a test run.

## 23. Unverified hypotheses

- Pack «PII absent» and «metadata» being counted as Confirmed E2E may inflate «Kildebekreftede E2E-scenarioer» in practice. Needs human labels.
- A log-query observer (App Insights / Log Analytics) could close the MM and intake checkpoints. Access is not established.
- The V2 module renames lose method choices across versions (not measured in a run).

## 24. Architecture decisions required (Tier 2; not implemented)

| ID | Decision | Options | Risk | Acceptance criteria |
|---|---|---|---|---|
| PD-1 | Participating modules for flows | (a) read-only projection from pack step components and guide systems into a «Deltakende moduler» facet; (b) persisted journey ownership (migration) | (a) none persisted; (b) data model | A flow shows in each participating module's filter; it is never counted twice; ownership stays «application level» |
| PD-2 | Can a specification acceptance scenario be an E2E candidate? | (a) never (today); (b) a candidate when the scenario names ≥ 2 modules or an external system | (b) rule change; FP risk | Human-labelled set shows a recall gain without precision loss |
| PD-3 | Method proposal by module kind | Propose Technical for specifications of modules without UI (worker/adapter) | Proposal only; choices kept | Backend-worker scenarios are proposed Technical; nothing is overridden |
| PD-4 | Guide ↔ pack ↔ UI journey identity | An alias contract (explicit mapping), never title matching | Identity contract | «Gyldig rapport» and pack Rapportmottak shown as one business journey with two evidence views |
| PD-5 | Module rename continuity | An explicit rename map per import | Wrong carry-over | Choices follow only with a confirmed map |
| PD-6 | Downstream observers | `operations/periods` (ops grant), log query, blob manifest read | Access and approval | Each checkpoint Verified only from its own observer |
| PD-7 | Label for «Uten modultilknytning» on application-level flows | «Applikasjonsnivå (på tvers av moduler)» | Copy | Testers no longer read it as missing data |

## 25. Prioritised backlog

1. **P1:**
   - Human-labelled oracle (§11).
   - Downstream observer decisions (PD-6).
   - PD-1 participating-modules projection.
2. **P2:** PD-3 method proposal, PD-7 label, OE-2 source-coverage table, PD-4 journey identity.
3. **P3:** PD-2 rule extension (only with measured recall), PD-5 rename map, OE-1 «Frontend not implemented» note.

## 26. Answers to the prioritised questions

1. **Does BirkNext incorrectly assign E2E scenarios to the root?** Partly. Four guide scenarios were shown under «Prosjektnivå» and two under a pseudo-module (a display defect, now fixed). E2E flows otherwise have no owner (application level).
2. **Should E2E journeys be application-wide with module-owned source scenarios?** Yes. That is the current model; it needs PD-1 (participation facet) and PD-7 (label).
3. **Are frontend E2E scenarios surfaced in Manual Testing?** M2LB has no frontend E2E. UI pages give single-page candidates (NotE2E).
4. **Are backend E2E journeys surfaced in Technical Testing?** Yes: 22 flows/candidates, proposed Both, visible in both workspaces.
5. **Can backend-only E2E be prepared without a UI?** Yes.
6. **Can human-operated backend E2E be Manual or Both?** Yes, by choice; the Altinn submission is human-operable.
7. **Does the engine confuse file names, folders and E2E classification?** Classification: no. Module display: it did (DEF-E2E-OWN-01).
8. **Are meaningful journeys missed?** B (expected-population missing child) and G withdrawal in the pack. Specification chain scenarios are never candidates (PD-2).
9. **Are journeys, variants and executions separated?** Yes (flow key, scenario, case, run).
10. **Can a manual tester execute the cases with the available tools and data?** Only the Altinn submission. Downstream outcomes lack observers; specification cases lack test data.
11. **Which Skolenærvær checkpoints cannot be verified?** Everything after Altinn (§15).
12. **How accurate is E2E classification?** Not yet measurable (§11).
13. **What is the highest-value correction?** The module-resolution defect (done). Next: the human oracle and PD-1.
14. **What should stay unchanged?** Method/status independence, no-guess identity continuity, the NotAssessed ≠ Passed rule, the count units, and the Critical E2E separation.

---

## Addendum 1 — decisions implemented and PD-6 investigation (2026-11-30)

Product decisions recorded by the user:
- **Approved:** PD-1 (option A), PD-3, PD-7.
- **Approved as investigation only:** PD-6.
- **Deferred:** PD-2, PD-4, PD-5.

**Implemented in `797d952e` (E2E follow-ups):**
- **PD-7:** cross-module E2E flows are grouped and planned under «Applikasjonsnivå (på tvers av moduler)».
- **PD-3:** specifications of modules with no UI page in the analysed UI source are proposed «Teknisk». The tester's choice still decides. Rule versions are now `e2e-rules/3` and `test-work/3`.
- **PD-1:** flows record their participating systems exactly as their source names them. Finn og forstå has a «Deltakende system» filter, which also applies to the server search beyond the window.
  - The names are system names such as «Skoletjenesten», «MM» and «Person», never folder names. Mapping them to source modules is PD-4, which is deferred.

### PD-6: what could observe the Skolenærvær downstream checkpoints (investigation only; nothing built)

| Checkpoint | Candidate read-only observer | Contract in the M2LB source | Access needed | What it would prove | What it would NOT prove |
|---|---|---|---|---|---|
| Period status (Open → Locking → Locked → Delivered) | `GET /api/skole/v1/operations/periods?from&to` | `SkoleService/src/M2LB.SkoleService.Api/Rest/Operations/OperationsEndpoints.cs:70-98` | Autorisasjon operation grant (ops role) in the test environment | Lock and delivery state per period | Content of the delivered rows |
| Missing / unknown children before lock | GraphQL `followUpMissingReports(period)`, `followUpMissingUtdanningsforhold(period)` via Proxy `/api/skole/graphql` | `SkoleService/autodoc/schema.graphql`; Proxy `appsettings.json:51-55` | `Skole:SeOppfolgingsliste` per child (+ `Person:SeGradertBarn` for code 6/7); every read is read-logged | That an expected child has no report (flow B), and that it disappears once a report is stored (indirect proof of A) | The stored report itself (no API returns report content) |
| Coverage after lock | GraphQL `dekningStatistics(period)` | Same schema | `Skole:SeDekningsstatistikk` | Frozen expected / delivered / missing counts | Per-child correctness |
| Delivery files | Blob read of `skolenaervaer-rapporter` and `skolenaervaer-dekning`, `period=YYYY-MM/_manifest.json` (+ `data.parquet`) | `Delivery/DeliveryStorage.cs:13-20`, `ManifestWriter.cs:17-23` | Storage read on a private endpoint (IT / network approval) | Files written once, manifest SHA-256, row counts | Bufdata consumption (outside M2LB) |
| Period closed event | Peek on Service Bus topic `skole.perioder` (dedicated test subscription) | `Messaging/WolverineSetup.cs:49`, `DeliveryExport.cs:219` | A subscription and listen right on the test namespace (IT approval; nothing in M2LB consumes it today) | One `SkolenaervaerPeriodClosed` with counts | Downstream use |
| Receiver outcome (MM) and intake answer | Log query (Application Insights / Log Analytics) on `OutcomeLogger` events and the intake log line, joined by `X-Correlation-Id` / MU message id | `Core/Telemetry/OutcomeLogger.cs`, `ReportIntakeHandler.cs:163-165`, `SkoleServiceClient.cs:58` | Read access to the workspace (IT approval). **Exporter wiring not verified in source.** | Received / Rejected / Held per message | Business correctness of the stored report |

**Preconditions before any observer is built:**
1. Written IT approval of the access.
2. A synthetic test identity that never reads real children.
3. Observers are read-only and fail closed.
4. Every checkpoint stays «Ikke vurdert» until its own observer has read it.

**Recommended first observer** if approved: `GET operations/periods`. It has a stable REST contract, needs one ops grant, reads no personal data, and turns «Periodelås» and «Levert» from NotAssessed into observable states.

---

## Addendum 2 — dashboard accuracy (2026-11-30)

The isolated browser journey `DirectDashboardJourney` uses the real `M2LB (9).zip` (sha256 `bbc3ec2b…`). It runs the user's sequence:
1. Import, no specification selected.
2. Testoversikt.
3. Teknisk testoversikt.
4. Finn og forstå → «Alle scenarioer».
5. Testoversikt again.
6. Teknisk testoversikt in the SkoleService module.

**First run (before the fixes) — confirmed defects:**

| ID | Defect | Evidence |
|---|---|---|
| DEF-DASH-01 | Teknisk testoversikt opened straight after an import said «Ingen scenarioforslag … ennå» and showed **0** for every source figure (REST/API, GraphQL, E2E …): values that were never counted | `direct-2-teknisk.png`; every `ttd-kpi` = 0 |
| DEF-DASH-02 | Testoversikt «Scenarioer» changed 1,691 → 1,699 only because Finn og forstå was opened: documented tests were read from the *latest* discovery, which could be one selected document's (`TestPlanSuggestionService.Overview.cs:62`) | `direct-dashboard.json` |
| DEF-DASH-03 | «Alle scenarioer» opened with a large «Treff blant scenarioene som ikke er lastet inn (0) — Ingen treff» section above the list (the 260 scenarios beyond the window are technical, so none matched), read as «nothing is shown» | `direct-3b-alle-scenarioer.png` |
| DEF-DASH-04 | Teknisk testoversikt read archive-labelled guide evidence (`M2LB.zip (…):SkoleService/…:lines 46`) as the path, so guide flows got a module such as «M2LB.zip (AIAssisted». In a module scope, work without a module was left out silently. | SkoleService scope showed 0 E2E flows |

**Fixes:**
- **DEF-DASH-01 / DEF-DASH-02:**
  - Both dashboards ensure the project's complete discovery once when none exists (`ProjectDiscoveryEnsurer`). It's the same derived computation Finn og forstå already runs; no plan, case or decision is written.
  - If the discovery can't be made, the figures say «ikke beregnet»; the source figures are hidden, never shown as 0.
  - Documented tests are read from the complete discovery (`ProjectPopulation`).
- **DEF-DASH-03:** the beyond-window section is shown only when it has matches or an error. A `data-beyond` attribute carries the state for tests.
- **DEF-DASH-04:**
  - Guide evidence uses only its file part.
  - A module or document view now says how many technical suggestions without a module it does not count.

**Result after the fixes, as displayed vs the oracle computed from the stored records:**

| Page, scope | Figure | Shown | Oracle |
|---|---|---:|---:|
| Testoversikt, before Finn og forstå | Scenarioer | 1,699 | 1,699 (unchanged after Finn og forstå) |
| Testoversikt, before Finn og forstå | Manuell E2E flows / kildebekreftet / candidates | 14 / 13 / 17 | 14 / 13 / 17 |
| Teknisk testoversikt, whole project, before Finn og forstå | REST/API / GraphQL | 138 / 319 | 138 / 319 |
| Teknisk testoversikt, whole project | E2E flows / kildebekreftet / candidates | 14 / 13 / 17 | 14 / 13 / 17 |
| Teknisk testoversikt, SkoleService | REST/API / GraphQL | **47 / 18** | 47 / 18 (the user's screenshot figures are correct) |
| Teknisk testoversikt, SkoleService | E2E flows / kildebekreftet / candidates | 3 / 2 / 1 | 3 / 2 / 1 |
| Teknisk testoversikt, SkoleService | Scope note | «19 tekniske forslag uten modultilknytning … telles bare for hele prosjektet» | 19 |

The SkoleService module oracle counts work whose own source files lie in `SkoleService/`, read from the evidence and not from the page's module rule. Classification-based figures prove that the calculation is consistent, not that the classifier is accurate in the real world (see §11).

Finn og forstå's groups still start collapsed. That is a deliberate earlier blocker fix, and it matches the user's P2 point that acceptance criteria should start collapsed. «Alle scenarioer» lists its scenarios through its groups, each with a count.

**Layout smoke (UI-improvement audit, `UiLayoutSmokeJourney`):** it checked 6 central pages at 1440, 1024 and 390 px.
- **Finding:** Teknisk testoversikt was 8 px wider than a 1440 px window. A status chip that could not wrap kept a three-column area card wider than its column.
- **Fix:** grid items may shrink, and the chips in a card wrap. Every other page and viewport had no overflow and no covered primary control.
