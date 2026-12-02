# BirkNext — Manual Testing redesign: Planlegg og klargjør + Testplaner (2026-12-02)

Scope: the pasted spec «Comprehensive UI/UX redesign and functional hardening of Manual Testing», the glossary-aware translation spec and the
translation/classification/precondition spec, delivered as one coordinated effort on `feature/openspec-isolated-route`.

**Status legend:** ✅ implemented and verified (test or browser run named) · 🟡 implemented, verified by unit/bUnit tests only · ⏸ not done.

## 1. Commits

| Commit | Content |
|---|---|
| `7ca3a3e6` | Source-driven terminology protection in every translation; «Oversett maskinoversettelser på nytt»; «Norsk versjon: …» status |
| `bcc604fa` | Redesign round 1: one overflow menu, Testplaner rows, compact Planlegg header, structure mode, classification suggestions, action bar |
| `87fe95ec` | Redesign round 2: pack-declared preconditions, «Gruppér etter», group move in structure mode, run progress on plan rows |
| (this report) | Browser journey MRD; Testplaner list fix at narrow widths (found by the browser run); «Testgrupper i Testplaner» link label; report |

Earlier the same day (context for this work): `acd18338` scenario-first areas, `ea027543` «Forkast endringer», `078c37ba` cross-page audit,
`4389912f` hand-over, `2db49b85` labels, `4b848847` E2E fidelity follow-up.

## 2. Confirmed root causes

| Observed (screenshots) | Root cause in the implementation | Fix |
|---|---|---|
| «Åpne testplan» greyed out / looked disabled | Never disabled: styled `btn btn-secondary`, which this theme renders faint | `btn-primary` — the one primary action per row ✅ |
| «Flere handlinger» items centered/underlined, menu stays open | A bare `<details>` with `msb-link` items; no close on choice/Escape/outside | `OverflowMenu` component (aria-haspopup/expanded, role=menu, close on choice/Escape/backdrop, left-aligned items with icons) ✅ |
| Whole plan name inside buttons («Legg til i «Forslag – …»») | Button label built from `PlanName` | «Legg til i testplan»; destination in the tooltip and the plan selector ✅ |
| «Arkiver testplan», «Overfør», «Administrer», «Avanserte verktøy» scattered | Four places in header and tool row | One «Flere handlinger» menu in the header ✅ |
| Long source specification path prominent | `mtp-plan-source` line always shown | Folded under «Kildegrunnlag» (with source status and revision) ✅ |
| Translation error shown in the plan header | Auto-translation status rendered in the plan bar | Rendered in the editor's language bar, next to the text; «Klargjøringen kan fortsette» ✅ |
| «Rapportmottak» → «badet» | The offline EN→NB model received Norwegian names unprotected; only technical tokens and a configured glossary were masked; mixed titles defeated the «already Norwegian» check | Terminology from the imported source (glossary tables by column/section, module/area/system names, composite title prefix, æøå words) masked before ANY provider; a lost placeholder rejects the translation ✅ |
| «Integrasjonsflyt (teknisk)» + «Prioriter manuell test» + «Anbefalt: Integrasjon / E2E» + three «Ikke angitt» on one case | (a) the plan was created before `e2e-rules/4` (same day, 14:34) as «Manuell E2E» with 30 «Begge» cases; (b) «Prioriter manuell test» was shown for every scenario without a known developer test; (c) the three fields showed only saved edits, never the source's recommendation | (a) current rules: Manuell E2E 3, Teknisk 30, Begge 30 (MEF, oracle); old plan left unchanged (BirkNext not in use, no notice needed); (b) only for manual work; (c) «Forslag» per field from the shared classifiers, «Bruk forslagene» fills empty fields only ✅ |
| Repeated ↑ ↓ ✕ + on every scenario row | Row tools always rendered | Shown only in «Endre struktur» (CSS on the list; handlers and ids unchanged) ✅ |
| «Testtilfellet» repeated on every row | Same-title cases labelled with a constant | Named by type («Ende-til-ende-test», «Funksjonell test 2») ✅ |
| Planlegg showed plans while Testplaner showed 0 | Same data source (`ManualTestingWorkspace.LoadAsync`); the reused page component did not re-render on a same-route switch | Fixed earlier in `078c37ba` (LocationChanged); covered by B26 ✅ |
| Pack scenarios had no preconditions | `FromPackJourneys` dropped the pack's declared `StateChanging`, `Inputs`, capability profile | Mapped to Preconditions / TestDataNeeds, declared facts only ✅ |

## 3. UI/UX changes

**Testplaner** — each row: name (ellipsis, full name on hover) · application · scenarios · cases · approved · changed; chips: approval
progress bar, source status («Kilde uendret» / «Ny kildeversjon» / «Må gjennomgås» + «Hva betyr det?»), execution progress («Kjørt x av y ·
n feilet», from the overview already loaded); actions: **Åpne testplan** (primary), Testgjennomføring, «Legg til scenarioer» on an empty plan,
**⋯ Flere handlinger** (Vis struktur, Legg til scenarioer, Kopier testplan, Overfør testplan, Arkiver; archived: Gjenopprett, Slett …).
Technical execution details fold under the row. The page header (project, counts, Ny testplan / Foreslå testplan / Lag E2E-testplan, one
form at a time) is the restructure from earlier the same day and was kept.

**Planlegg og klargjør** — header on one line: plan (selector) · scenarios · cases · approval meter «x av y godkjent» · «Kildegrunnlaget
er endret — se hva» chip when relevant · Testgjennomføring · ⋯ menu (Overfør testplan, Alle testplaner, Avanserte verktøy, Arkiver testplan …).
«Kildegrunnlag» folds the source line, status and revision. Pending selection: one line with the scenario NAMES, «Legg til i testplan»,
«Ny testplan», «Endre», «Fjern» (the full hand-over panel without a plan is unchanged from `4389912f`).
List: search, «Vis teknisk innhold», **Gruppér etter** Testgruppe / Funksjonsområde / Modul / Ende-til-ende-flyt (source names; a view
only), Vis alle / Skjul alle, **Endre struktur**. Editor: Testgruppe as text (move control in «Endre struktur»), «Forrige/Neste» kept
(sequential work — not a duplicate of the tree), classification with «Forslag», action bar: Redigering (Lagre, Forkast endringer) ·
Forhåndsvisning · Gjennomgang (Klar for gjennomgang, Venter på svar, Godkjenn, Utelat) and the reason a review step is unavailable.

**Shared** — `OverflowMenu.razor`, `.msb-menu*`, `.msb-plan-row`, `.msb-progress` in `manual-testing.css`; no new design system.

## 4. Counter and classification definitions

| Counter / label | Meaning |
|---|---|
| Lag E2E-testplan · **Manuell E2E** | E2E scenarios whose test-work category is manual by default: Manuell forretningstest, Manuell E2E, Hybrid (`TestWorkClassification.ManualDefault`, rules `e2e-rules/4`, `test-work/3`). A person's saved method choice wins. M2LB: 3 (the Skolenærvær guide flows). |
| · **Teknisk E2E** | E2E scenarios that are technical work by default (every category except the two manual-only ones — Begge/Hybrid included). M2LB: 30. |
| · **Begge** | Every E2E scenario (union). M2LB: 30. Not «manual + technical». |
| Testplaner «n tekniske / m Begge» | A case's own test type, else its scenario's classification; Begge cases are named apart from technical-only. |
| Testplaner row | scenarios = distinct scenarios of the cases; cases = active cases; godkjent = Accepted; «Kjørt x av y» = passed+failed+blocked of all with a status. |
| Planlegg header | scenarios, active (not superseded) cases, «x av y godkjent». |
| Testtype (case) | Manuell / Teknisk chosen for the case (saved). «Forslag»: reviewer decision, else the test-work category (Hybrid / needs classification → no proposal). Integration/E2E never implies Teknisk; no automated test never implies Manuell. |
| Testnivå | From the discovery's candidate type (`test-level/1`); «Uavklart» proposes nothing. |
| Scenariotype | `ScenarioTypeClassifier`; basis «Unresolved» proposes nothing. |
| «Prioriter manuell test» | No known developer test AND the scenario is manual work (own Manuell/Begge, else its classification). |

## 5. Translation and terminology

Read at Source Analysis into the source snapshot (`IqrSourceSnapshot.Terminology`, rule `terminology/1`): a glossary file
(`glossary|ordliste|terminologi|terminology|begrepsliste|begreper|domain-glossary`.md, shallowest wins) parsed by its tables — the
Norwegian column (kept nouns), the code column (code form → Norwegian term), «pinned / owned outside / infrastructure» sections (exact names),
«service names»; ⚠ rows are kept but marked undecided. Added per plan: module, functional-area and system names from the discovery, suite
names, the project name. Masking runs in `ScenarioPlanning.Protect` before every provider (offline, Azure, LibreTranslate); a lost, repeated or
invented placeholder rejects the text. No M2LB vocabulary in code. Machine translations made before can be repaired with «Oversett
maskinoversettelser på nytt» (reviewed, person-written and edited translations are kept). Limitation: a project imported before this change
needs Source Analysis again to carry its glossary.

## 6. Tests

| Suite | Result |
|---|---|
| Web (bUnit, full) | 10233 / 10233 passed (after round 2) |
| Backend `Services.TestPlanning` | 732 / 733 — the one failure is `ClarificationNoiseMeasurementTests` against the OLDER `testdata/M2LB.zip` (8 MB): its count is calibrated on the real archive (11 MB), where it passes. Not caused by this work; the test now writes its rows before asserting the count. |
| Backend real-archive (terminology, pack preconditions, E2E decisions, clarifications) | pass on both archives (the glossary test no longer names one glossary version's pinned fields — the newer glossary renamed `korrelasjonId` → `correlationId`) |
| New tests | `ProjectTerminologyTests` (5), pack preconditions, `ManualTestingRedesignTests` R1–R6 (menu, classification suggestions, manual priority, editor suggestions + apply-only-empty, structure mode + header menu, grouping) |
| Playwright workflow tests | updated to open «Flere handlinger»; compiled, not run here |

## 7. Browser verification (real M2LB, isolated host)

Two runs on the isolated host (in-memory data, no internet, browser requests outside the host are blocked), real `M2LB.zip` (11 MB,
sha256 `bbc3ec2b…1eea`), viewport 1366×768 unless stated.

| Run | Journeys | Result |
|---|---|---|
| r68 (HEAD `87fe95ec` + MRD) | B25, B26, B27, B28, B29, MRD, MEF, UiLayoutSmokeJourney + B22–B30 service facts | 11 / 13 passed. **MRD** and **MEF** failed (below) |
| r69 (after the fixes) | MRD, MEF | **2 / 2 passed** |

**Failures in r68 and their causes**

| Journey | Failure | Root cause | Fix |
|---|---|---|---|
| MRD, MEF | Testplaner at 390 px scrolled horizontally by **271 px** (with and without an open plan tree) | Caused by this redesign. `.msb-plans` is a CSS grid with an implicit `auto` column; the new row shows the plan name on one line (nowrap + ellipsis), so the column grew to the longest plan name. | `grid-template-columns: minmax(0, 1fr)` on the list, `min-width: 0` on the row → 0 px at every width |
| MRD | After «Gjenopprett» and a reload, the plan was not in the active list | A test race: the journey reloaded before the restore request had finished | The journey waits until the plan leaves the archived list (and reports an error message if one appears) |

**What r69 verified (MRD, `manual-redesign.json`)**

| Check | Result |
|---|---|
| Horizontal overflow, Testplaner | 1920: 0 · 1600: 0 · 1366: 0 · 390: 0 px |
| Horizontal overflow, Planlegg og klargjør | 1920: 0 · 1600: 0 · 1366: 0 · 390: 0 px |
| «Åpne testplan» | `btn-primary`, enabled, the one primary action per row |
| «Flere handlinger» (Testplaner) | hidden until opened; opens in view; items left-aligned without underline; Escape closes it |
| Planlegg header height at 1366 | 70 px (limit 80); no primary button in the header; source path folded under «Kildegrunnlag»; the menu holds Arkiver |
| Classification on a Teknisk E2E case | «Forslag: Teknisk» with «Forslag fordi kilden klassifiserer scenarioet som «Teknisk E2E»»; «Prioriter manuell test» never next to a «Teknisk» suggestion |
| «Bruk forslagene» → «Forkast endringer» | the form became dirty and was restored |
| «Gruppér etter» (30 scenarios) | Funksjonsområde 8 groups · Modul 3 · Ende-til-ende-flyt 14 |
| «Endre struktur» | the row tools show only in structure mode |
| Archive via the menu → Gjenopprett on Testplaner → reload | the plan is active again |
| No «badet» in a case title, no constant «Testtilfellet» rows | passed (the «Norsk versjon: …» text is checked only when the status is shown) |

MEF (r69): the manual, technical and Begge E2E plans equal the independent oracle (Manuell 3, Teknisk 30, Begge 30), the earlier plan is
unchanged, the plan tree opens collapsed and Enter/Space toggle a group, and the page does not scroll horizontally at 390 px with the tree open.

**Not verified in the browser:** the read-only precondition (`3-read-only-precondition: false`). The journey only checks it when a case
title contains «read-only», and none of the 30 cases on this plan did, so the check did not run. It is covered by the backend
pack-precondition test on the same archive.

**Seen in the screenshots and changed:** «Endre struktur» (the row tools in place) and «Rediger struktur» (a link to the group editor on
Testplaner) were next to each other with near-identical names. The link is now «Testgrupper i Testplaner» (same target and test id); the
Manual Testing bUnit tests pass (350/350).

Screenshots (after): `mrd-1-testplaner-{1920,1600,1366,390}.png`, `mrd-1-testplaner-menu.png`, `mrd-2-planlegg-menu.png`,
`mrd-3-editor-1366.png`, `mrd-5-structure-mode.png`, `mrd-5-grouped-by-flow.png`, `mrd-5-planlegg-{…}.png`, `mef-4-tree-{collapsed,narrow}.png`,
in the run's evidence folder (`res-r69-browser/evidence`; not committed).

## 8. Performance

Measured by MRD on the isolated host (r69; r68 in brackets):

| Step | Time |
|---|---|
| Testplaner loaded with 4–5 plans | 22.7 s (21.7 s) |
| Open a 30-scenario plan in Planlegg og klargjør | 16.9 s (17.3 s) |
| Select a case | 0.48 s (0.56 s) |

The first two include the WASM start and the project load on a cold host; they are not a user's warm navigation. No before-measurement was taken on the previous build; the changes add no request
(the run progress uses the overview Testplaner already loads; grouping builds one index per render instead of a search per row).

## 9. Remaining limitations and decisions

- Old saved plans keep their content (e.g. the 11:51 «Manuell E2E» plan); BirkNext is not in use, so no notice is shown — create the plan again.
- Projects imported before `7ca3a3e6` need Source Analysis again for their glossary.
- Before-screenshots are the user's screenshots; after-screenshots are `mrd-*.png`.
- Open decisions: test-pack roles; method choice for story-less items; deferred placeholder tests; whether the clarification measurement
  should be pinned to the real archive or `testdata/M2LB.zip` replaced.
