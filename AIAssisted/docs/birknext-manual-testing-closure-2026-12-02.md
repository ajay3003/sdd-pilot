# BirkNext — Manual Testing: final verification and closure (2026-12-02)

Follows [the redesign report](birknext-manual-testing-redesign-2026-12-02.md) (commits `7ca3a3e6`, `bcc604fa`, `87fe95ec`, `3bdf4390`).
Branch `feature/openspec-isolated-route`. Durable evidence: [`docs/audits/manual-testing-closure-2026-12-02/`](../../docs/audits/manual-testing-closure-2026-12-02/).

## 1. The four decisions — how they were applied

| Decision | Applied |
|---|---|
| A. Test packs support planning; never a mandatory workflow | Audited (§2): no tester has to create, choose or understand a pack; no duplicate data. One content defect fixed (read-only steps, §2). |
| B. A user story neither decides nor is required for the method | Verified in code and locked by tests (§3): the classifier never reads the story; missing automated tests never mean manual. |
| C. Placeholders are resolved, not deleted | Inventoried (§5): 8 tests that silently PASSED without their resource now report SKIPPED with the reason; nothing deleted, no assertion weakened. |
| D. Both archives, each for its purpose | The old archive is kept and measured (§6): the count difference is a source change; absolute counts are pinned to the archive checksum. |

## 2. Test pack responsibility

| Entity | Responsibility in BirkNext | Where |
|---|---|---|
| Scenario | What must be tested — read from the sources (specifications, guide, test specification documents, a test pack, contracts, UI) | Finn og forstå |
| Test case | How it is tested — prepared, translated, reviewed and approved per case | Planlegg og klargjør |
| Test pack | A built-in, versioned description of an integration's journeys (today one: Skolenærvær). It contributes **scenarios** to discovery when the project's source roles match; it is never chosen or created by a tester | Discovery input; an optional source preset in «Foreslå testplan» / «Lag E2E-testplan» |
| Test plan | What is tested in one activity (scenarios + cases + structure) | Testplaner |
| Test execution | Results per case and run | Testgjennomføring; a pack's own automated runs are recorded apart (Integration Testing) and reach Manual Testing only as evidence |

Audit result (file:line evidence in the working notes): pack scenarios become ordinary `DiscoveredScenario`s and plan cases through the normal
flow; there is no pack-specific plan, case or manual-execution path; no Manual Testing page links to the pack pages; «Testpakke» appears only as
an optional source label. **No mandatory alternative workflow and no duplicated data**, so nothing was removed.

**Defect found and fixed** — a pack declares ONE step list per journey and every scenario shared it, so the read-only scenarios «Altinn instance
evidence (read-only)» and «Message verification (read-only)» told the tester to *create an Altinn instance, store form data and submit the
report* while their precondition said «Read-only». Now a scenario the pack declares `StateChanging: false` gets the journey's steps as
«Check only, do not perform (read-only): …» with the pack's own expected evidence. Only the declared flag decides (generic, no scenario names).
Tests: `ScenarioEvidenceGapTests` (synthetic pack), `E2EPlanFidelityAuditTests` (real M2LB: exactly the two read-only scenarios, every step
marked). Consequence: those two scenarios' fingerprints change, so a saved plan that already holds them reports a new source version once
(shown, never applied automatically).

Remaining vocabulary friction (not changed, recorded): pack-generated gap texts and the source line «Integration journey · Test pack
skolenaervaer 1» in Finn og forstå are English.

## 3. Test method classification without user stories

Dimensions kept separate: **test method** (Manuell / Teknisk / Begge — the person's choice, else the proposal), **test-work category**
(`test-work/3`), **E2E status** (`e2e-rules/4`), **test level** (`test-level/1`), **scenario type** (`ScenarioTypeClassifier`).

| Evidence | Proposed method | Notes |
|---|---|---|
| Specification scenario of a module **with** a UI | Manuell forretningstest | |
| Specification scenario of a module **without** any UI page (worker, adapter, service) | Teknisk | `ModuleWithoutUi`, read from the UI analysis |
| Contract operation, OpenAPI | Teknisk · REST/API | |
| Contract operation, GraphQL | Teknisk · GraphQL | |
| Messaging / integration journey | Teknisk · Integrasjon (or Teknisk E2E when the chain is proven) | |
| Guide business flow through ≥ 2 systems | Begge (Hybrid): manual work with technical verification | |
| Security/authorization scenario type | Annen teknisk | the model has no separate security method |
| Database verification | not proposed | no source evidence type identifies it — left unassigned |
| Unknown source / no evidence | «Trenger klassifisering» — nothing proposed | |

Verified in code: `TestWorkClassifier`, `E2ERules`, `ScenarioOwnership` never read `DiscoveredScenario.Story`. New tests
`TestMethodEvidenceTests` (4): the same scenario classifies identically with and without a story (5 scenario kinds); the method follows the
evidence; an existing or missing automated test changes nothing; an explicit choice wins and is kept as `Decided`; an unknown source proposes
nothing. In the editor the proposal is shown as «Forslag» with its reason and «Bruk forslagene» fills empty fields only (redesign round 1).

## 4. E2E classification audit — all 30 items (real M2LB `bbc3ec2b…`)

Per-scenario evidence (systems, sources, steps, preconditions, reasons) was written by
`E2EPlanFidelityAuditTests.Writes_the_per_scenario_E2E_evidence_for_the_classification_audit` →
[`m2lb-e2e-audit.md`](../../docs/audits/manual-testing-closure-2026-12-02/m2lb-e2e-audit.md). Summary:

| # | Scenario (key) | Area | Source | E2E scope (systems) | Manual suitability | Technical suitability · tools | Class |
|---|---|---|---|---|---|---|---|
| 1–6 | Periodeavslutning · Bufdata receives dataset / Close valid period / Coverage-row count metadata / Event emitted / Event metadata / PII absent (`journey:skolenaervaer:periodeavslutning:*`) | Periodeavslutning | Skolenærvær test pack | Skolenærværsrapport → Service Bus → Bufdata | No UI step: the period lock is an operator action; every outcome is broker metadata, consumer activity or the delivered dataset | Yes — broker observer on `skole.perioder`, dataset/receipt access, GraphQL client for dekningsstatistikk | Teknisk E2E |
| 7–18 | Rapportmottak · Correction / Duplicate / **Altinn instance evidence (read-only)** / Invalid XSD / Mapping validation / **Message verification (read-only)** / Several reporters / Overlapping / Period locked / Child not found / Retrieval-decrypt failure / Valid report (`journey:skolenaervaer:rapportmottak:*`) | Rapportmottak | Skolenærvær test pack | Reporter → Altinn → MU → MM → Skolenærværsrapport → Person | The pack runs them through the Altinn TT02 App API with an unattended TestID reporter, and verifies in MU/MM logs, Altinn Storage, stored report state — not through a UI. The person-facing variant of the same business flow is the guide flow «Gyldig rapport» (#21) | Yes — ID-porten TEST client, Altinn tokens, MU send access, MM test environment, Log Analytics | Teknisk E2E |
| 19 | Utdanningsdata · Active Event scenarios (`…:utdanningsdata:active-event-scenarios`) | Utdanningsdata | Skolenærvær test pack | BiRK → Debezium → Event Hub → SkoleAdapter → Utdanning → Person | No: a CDC event sent to an approved test Event Hub | Yes — Event Hub send, consumer activity | Teknisk E2E |
| 20 | Bufdata-fil (`guide:skolenaervaer/bufdata-fil`) | Levering til Bufdata | System guide | Periodelås → Bufdata | A person triggers it (the period lock); the outcome (Parquet + manifest, upload) is verified technically | Yes | Begge (Hybrid) |
| 21 | Gyldig rapport (`guide:skolenaervaer/gyldig-rapport`) | Innsending i Altinn | System guide | Altinn → MM → Skoletjenesten | Yes: the reporter fills in the Altinn form with a synthetic child (UI) | Yes: MM mapping and Skoletjenesten's intake log | Begge (Hybrid) |
| 22 | Utdanningsendring (`guide:skolenaervaer/utdanningsendring`) | Utdanning | System guide | BiRK → SkoleAdapter → Skoletjenesten | A person makes the change in BiRK; create/update/logical delete through the education API is verified technically | Yes | Begge (Hybrid) |
| 23–25 | HendelseService TEST-E-01 Inngrep-hendelse fra adapter til GraphQL / TEST-E-02 forsinket barnkobling / TEST-E-03 Leselogg-event (`testspec:HendelseService/…#TEST-E-0n`) | HendelseService | Test specification document | adapter → HendelseService → GraphQL / `hendelser.barn` / `leselogg` | No: the steps are `PUT /innmating/inngrep/42`, a GraphQL read and published events | Yes — REST client, GraphQL, topic/queue observation | Teknisk E2E |
| 26–30 | RevisjonService TEST-E-01 publishing → writing / TEST-E-02 100 events in order / TEST-E-03..05 health check Healthy / Degraded / missing Managed Identity (`testspec:RevisjonService/…#TEST-E-0n`) | RevisjonService | Test specification document | queue `leselogg` → RevisjonService → Blob Storage | No: event publishing, volume and health probes | Yes — Service Bus publisher, health endpoint, fault set-up | Teknisk E2E |

**Findings.** (1) Only the three guide flows have a person-performed trigger in their source, so **3 manual (all «Begge») is what the evidence
supports**; nothing was moved to manual to raise the count. (2) For #20 and #22 the manual part is the trigger only — the classification is
right, and a reviewer can still choose Teknisk per scenario (kept as their decision). (3) The read-only defect in #9 and #12 is fixed (§2).
(4) The generated plans contain exactly the oracle's identities: MEF compares every created plan against an independent oracle read from the
raw sources (guide JSON + test specification documents + the pack definition), not from the classifier.

## 5. Deferred, skipped and placeholder tests

No hard-coded `Skip`, `TODO`, empty body or `Assert.True(true)` exists in the Manual Testing / TestPlanning tests. What was found:

| Test(s) | Intended to verify | Why held back | Resolution |
|---|---|---|---|
| `RealLibreTranslateTests.A_real_local_LibreTranslate…` | a real LibreTranslate server keeps identifiers | needs `BIRKNEXT_REAL_LIBRETRANSLATE_URL` | **Was reported as PASSED when absent** (early `return`). Now `[EnvironmentFact]` → SKIPPED with the reason. Behaviour covered by `TestCaseTranslatorProviderTests`, `ScenarioPlanningTests` |
| `RealM2lbRequirementSuggestionTests.Scenario_42…`, `RealM2lbUserStoryHierarchyTests.The_real_specifications…` | requirement suggestions / story hierarchy on real specs | needs `BIRKNEXT_M2LB_MANUAL_ARCHIVE` (a file) | same fix; synthetic coverage `FunctionalRequirementTraceabilityTests`, `UserStoryHierarchyTests` |
| `RealModelTests` × 4 (M2LB terminology, two cancellation races, packaged model keeps identifiers) | the offline translator itself | needs `BIRKNEXT_OFFLINE_TRANSLATION_DIR` | same fix; **run in this closure with the bundle** (§9). The cancellation races have no synthetic equivalent: they need the real helper process — a legitimate exclusion when the bundle is absent |
| `DiscoverPipelineTimingTests…`, `ScenarioDiscoveryWireTests.On_a_real_discovery…` (frontend) | timing / lossless wire format on a real discovery | needs `BIRKNEXT_DISCOVERY_JSON` | same fix (frontend `EnvironmentFact`); the wire format has a synthetic test in the same file |
| `EmbeddedOfflineTranslationTests.Without_a_bundle…` | «not installed» when no bundle exists | asserts nothing on a machine that has a developer bundle | kept; noted as machine-dependent |
| `M2lbArchiveFact` / `M2lbBrowserFact` / `IsolatedBrowserFact` tests | real-archive measurements and browser journeys | need the archive / web root | legitimate env-gated (proper SKIP with reason); all run in this closure |
| `IsolatedBrowserExecutionFact` (5 journeys: manual run lifecycle, execution blocking, OpenSpec pilots, mixed format) | Testgjennomføring in the browser | need `BIRKNEXT_ISOLATED_MANUAL_EXECUTION=1` | legitimate env-gated; see §8 for whether they ran |
| `SystemSettingsTargetEnvironmentUITests` × 5, `AssemblyMetadataInspectorTests:131` | (other areas) | `Assert.True(true)` placeholders | outside Manual Testing — reported, not changed |

## 6. The two M2LB archives

| Archive | sha256 | Size | Role |
|---|---|---|---|
| 2026-10-28 (the earlier `testdata/M2LB.zip`, kept as `Downloads/M2LB.zip`) | `22339207cd2ef2f75ea418f66037c2ccacd8df7aad3cd89ddf73bd2a439c28f0` | 8.2 MB | backward compatibility |
| 2026-11-27 (current `testdata/M2LB.zip`, replaced by the user) | `bbc3ec2b1fe08251dd7377f24b9d0933c0052d3cbff8d4b9122a367c1f581eea` | 11.2 MB | current functional acceptance |

The real-archive facts (35: E2E fidelity, ownership, follow-up decisions, suggested plans, terminology, clarifications) **pass on both**.
«Trenger avklaring»: 14 on the old archive, 15 on the new. Row-by-row comparison (`m2lb-clarifications.tsv` of both):

- +1: `HendelseAdapter/specs/004-translate-adr-029/spec.md` scenario 8 — a specification that exists only in the new archive; its source states
  no expected result.
- The RevisjonService test specification moved from `Revisjon/docs/M2LB.Revisjon-—-Testspesifikasjon.md` to
  `RevisjonService/docs/M2LB.RevisjonService-—-Test-Specification.md`; the same two TEST-E items lack an expected result in both.
- Population 968 → 1428 (more specifications); guide 24/3, test pack 19/9, test specification 8/2 unchanged.

**A legitimate source-content change, not a product defect.** The test now asserts its rules on every archive and its absolute count only for
the archive it was measured on (`ClarificationNoiseMeasurementTests.MeasuredCounts`, keyed by sha256; `M2lbArchive.Sha256()`); counting rules
keep their synthetic tests. No fixture was replaced to make a test pass (the user replaced `testdata/M2LB.zip`; the old archive remains
available and was used for this comparison).

## 7. Glossary-aware translation and read-only — browser verification

Journey **CLS** (real M2LB, offline translation bundle, scenario «Rapportmottak · Altinn instance evidence (read-only)», a test-pack journey in
the Teknisk E2E plan):

| Step | Result |
|---|---|
| Finn og forstå («Alle», «Alle scenarioer», search) → «Vis detaljer» → «Mer om scenarioet» | precondition «Read-only: the scenario does not change data in the target system.» shown ✅ |
| Planlegg og klargjør, Original | the same precondition; all 15 steps «Check only, do not perform (read-only): …» (§2 fix) ✅ |
| Norsk (automatic machine translation, 24–55 s on the offline model) | title «Rapportmottak · Altinn forekomst bevis (bare skrivebeskyttet)» — **«Rapportmottak» and «Altinn» kept, no «badet»**; precondition «Scenariet endrer ikke data i målsystemet.» — the restriction kept ✅ |
| | ⚠ the model **dropped the last clause** of the long precondition («trusted target with the report-intake integration enrolled.») and the word «Read-only:»; the translation is shown as «Maskinoversatt — ikke gjennomgått» and the «Sammenlign» view shows the original — a model limitation (§11), not hidden |
| Forkast endringer | restores the saved Norwegian text ✅ |
| Save a person's correction → reload | kept (HTTP 200), marked «Beholdes ved ny maskinoversettelse» ✅ |
| «Oversett maskinoversettelser på nytt» (23) | runs; the person's text is kept — verified in r80 up to this step, the export step re-run in r82 (§8) |
| Review, approval, preview, Azure DevOps CSV export | §8 |

## 8. Final browser regression

Isolated host, real M2LB (`bbc3ec2b…`), offline, no Docker/Podman. Runs on the final code line (`ab837673` + the fixes of `52aea16d`):

| Run | Journeys | Result |
|---|---|---|
| r80 A | B25, B26, B27, B28, B29, MRD, MEF, UiLayoutSmokeJourney, PERF, DTR, CLS + B22–B30 service facts (16) | **14 / 16** — DTR (a real defect, fixed: review fields enabled their buttons only on blur) and CLS (journey) |
| r80 B (execution on) | MANUAL_RUN lifecycle, EXEC_BLOCK, OPENSPEC_PILOT fresh + existing, MIXED_FORMAT, recorded results (6) | **6 / 6** — the Testgjennomføring journeys, which never run in the default browser run |
| r82 | DTR, CLS | **DTR passed** (import → review → gap → clarification → draft case → reload → 390 px); CLS reached the export |
| r83 + final | CLS | export step: found a real export-wizard defect (after «Velg ingen» the boxes showed ticked while nothing was sent) — fixed; see the final line below |

Earlier the same day (`3bdf4390` line): r68 11/13 → fixes → r69 2/2; r75 A 14/15 (CLS journey), B 5/6 (an OpenSpec journey stale since the Testplaner
restructure — fixed, r76 B passed).

## 9. Automated test results

All runs on this machine, sequential, memory guard 4–4.5 GB free; no Docker/Podman, no internet. «Not run» is never counted as passed.

| Suite / run | Code line | Result | Notes |
|---|---|---|---|
| **Backend, full** (r83, test collections sequential, 4 h 37 min) | `52aea16d` | **7,902 / 7,928 passed, 23 skipped, 3 failed** | (1) `ActiveEventObservationTests.Architecture_OneSendPath…` — caused by this work (the extractor named the Event Hubs producer type) → fixed in `2c763b88`, re-run r85: **31 / 31** (review tests + the architecture class; the rule unchanged). (2) `EventHubRuntimeEvidenceIqrTests.CheckpointObserved…` — clock-dependent («17 min ago» vs «33 min ago» after 4.5 h), alone r85: **1 / 1**. (3) `UpdaterTests.A_running_BirkNext…` — «Access to the path is denied» (file lock), alone r85: **1 / 1**. Neither (2) nor (3) reproduces in isolation; no code changed for them. |
| Backend, full — earlier attempts | | stopped by the memory guard twice (parallel: peak 7.25 GB) | not counted |
| Backend, targeted (TestPlanning, TestEvidence, IntegrationJourneys, RealModelTests incl. the offline translator) | `ab837673` | 990 / 997 passed, 6 skipped, 1 failed → fixed (unqualified helper) | |
| Developer-test review (extraction, engine, PostgreSQL service, real-M2LB oracle) | `52aea16d` / `2c763b88` | **18 / 18** (r82), in r85 within 31 / 31 | |
| Real-archive facts on both archives | `72dacfec` | 35 / 35 on each | §6 |
| **Frontend, full** (r83) | `52aea16d` | **10,238 / 10,241, 2 skipped, 1 failed** | `A_failed_fetch_says_so_offers_a_safe_retry_and_the_spinner_ends` (Finn og forstå; not touched by this work): alone 3 / 3 and r85 1 / 1, with its class r85 **30 / 30** — timing-sensitive under full-suite load, not modified |
| Frontend, export wizard + review page + taxonomy + interaction inventory + shared source-setup (r85) | `2c763b88` | **80 / 80** | incl. the new «Velg ingen» regression test |
| Frontend, origin link of a review follow-up + export wizard + review page (r86) | `cd92613f` | **29 / 29** | |
| Browser | | §8 | |
| **Browser CLS incl. step 9 — exported file content (r88)** | `30789d07` + CLS journey edit (opening «Endre felter» without toggling) | **PASS — 1 / 1, 9 min 31 s** | see below |

**CLS step 9 — the exported file inspected (r88, `cls-export.csv`):** one test case only, «Rapportmottak · Altinn forekomst bevis (bare
skrivebeskyttet) – kontrollert» (the person-approved Norwegian title), 16 rows (the case, the precondition step, 15 steps); no title of an unselected
case; Norwegian content — step 1 «Scenariet endrer ikke data i målsystemet. Tilgang: …» (= the preview), steps «Kontroller bare, ikke utfør (bare
skrivebeskyttet): …»; after «Velg ingen» 0 boxes ticked, after choosing 1, the wizard «Klar for eksport. 1 testtilfelle (16 rader)». Minor, recorded
not changed: the exporter's own frame text is English in a Norwegian export («Check the preconditions:», «The preconditions are met», the Description
«Prepared in BirkNext …»).

**Memory:** r85 / r86 CLS runs were stopped by the guard (4.15 GB free at the worst); r87 / r88 ran with 9.9–11.6 GB free at start, lowest 6.5 GB, peak
process tree ≈ 3.5 GB. The guard (4.5 GB) was never lowered; WSL and Edge were not touched.

**Remaining:** none for the closure's short verification. The entire backend and frontend suites are **not** claimed green: the full runs above each
have recorded, explained failures (two environment-dependent backend tests that pass alone, one timing-sensitive frontend test that passes alone).

## 10. Performance

Journey **PERF** (3 repeats per step, API requests of each step recorded). Absolute times depend on the isolated host's state — how many real
imports earlier journeys left in it — so runs are compared only with themselves:

| Step (median) | r73 (2 imports) | r77 (≈4 imports, after the fixes) | r80 (≈10 imports, final build) |
|---|---|---|---|
| Cold browser load → Testoversikt figures | 13.8 s | 14.9 s | 35.8 s |
| Warm reload | 12.0 s | 12.9 s | 34.0 s |
| Navigate to Testplaner (in-app) | 0.14 s | 0.16 s | 0.39 s |
| Open an existing 30-scenario plan | 5.8 s | 5.3 s | 17.0 s |
| Select a case | 0.20 s | 0.24 s | 0.52 s |
| Switch plan | 0.16 s | 0.16 s | 0.35 s |
| Return to Finn og forstå | 11.1 s | 12.8 s | 41.4 s |

**Found and fixed:** `GET /api/integration-journeys/source-setup` read every stored snapshot in full on every page load (4–10 s; 3.2–3.6 s even on
plan open), and two app-shell services requested it at the same moment. (1) A read in progress is shared (`72dacfec`); (2) the view is reused while
the snapshots' identities, target, catalog, bindings and packs are unchanged (`30116c0b`): on warm reload and plan open it fell from 3.2–4 s to
0.1–0.8 s. **Remaining (not fixed, named):** a new browser profile creates a new Target Environment, which misses that cache (cold load 11 s in
r80); under load `e2e-plan-counts` (≈8 s), `discover/query` and `story-grouping` (up to ≈11 s) dominate; Testoversikt still transfers ≈18 MB
(the workspace document 11.5 MB + the discovery window 5–7.5 MB) on every load. Translation: one request per plan open (the automatic
translation of missing texts), none on reload when nothing is missing.

## 11. Remaining limitations

- **Offline translation quality:** the bundled model can drop a clause of a long, semicolon-separated sentence (seen on the read-only
  precondition). Machine text stays «Maskinoversatt — ikke gjennomgått», «Sammenlign» shows the original, approval is a person's decision.
- **Performance:** the remaining bottlenecks are named in §10 (new browser profile → new Target Environment → source-setup cache miss; e2e-plan-counts,
  discover/query and story-grouping under load; ≈18 MB per Testoversikt load). Not changed in this round.
- **Full backend suite:** the memory guard stopped the parallel run twice (peak 7.25 GB); it was run with test collections sequential (§9).
- One frontend test (`A_failed_fetch_says_so_offers_a_safe_retry_and_the_spinner_ends`) failed once under full-suite load and passed 3 / 3 alone —
  timing-sensitive, existing, recorded.
- English pack texts in Finn og forstå (§2) remain.

## 12. Commits

_Filled at the end._
