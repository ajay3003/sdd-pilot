# BirkNext — Testoversikt: complete consistency fix (final round, 2026-12-03)

Scope: Manual Testing → Testoversikt. Not a redesign. This round builds on the correction committed earlier the same day (`d52ac19c`,
report `birknext-testoversikt-correction-2026-12-03.md`, which holds the full data lineage and the oracle details) and closes what that round left:
exact drill-downs from the source table (§18) and the table controls (§17). Statuses: CONFIRMED BUG, FIXED, CORRECT EXISTING BEHAVIOR,
UX IMPROVEMENT, NOT VERIFIED, PRODUCT DECISION REQUIRED.

## 1. Executive summary

The figures on the reported screenshot are **correct** (independent oracle on the real archive). The defects were in how they were worded and
presented: the next step called 131 suggestions «scenarioer», numbers were glued to their words on the E2E card, «100 %» stood beside «0 klare»,
a documentation file appeared as an ordinary specification «docs», and a zero-scenario row showed «0 %». All FIXED in `d52ac19c`. This round adds:
every count in the source table opens exactly its records in Finn og forstå, and the table's three disclosure controls are reduced to two with
names that say what they do.

## 2. Branch and HEAD

`feature/openspec-isolated-route`. Baseline of this round `d52ac19c` (on `069d734a`; `30789d07` is an ancestor). Clean tree at start; other
worktrees are detached scratch worktrees of other sessions, untouched. No push, merge, tag, deploy, migration or V4 package change.

## 3. Existing functionality preserved

KPI cards, Testgrunnlag units, Neste steg ranking (Import → Discover → Clarify → P1 uncovered → Prepare → Run), Viktig å følge opp, Scenarioer som
trenger gjennomgang, Testberedskap charts, Manual E2E (`TechnicalTestingDashboard.ManualE2E`, Manual + Both, unchanged call), plan creation and
preview, saved plans/cases/decisions/overrides, scope picker, follow-up state across navigation. No source discovery or classification rule changed.

## 4. Confirmed defects

| # | Defect | Status |
|---|---|---|
| D1 | Next step: «131 scenarioer» (66 are requirements without scenario) | CONFIRMED BUG → FIXED (`d52ac19c`) |
| D2 | «2kildebekreftede», «1E2E-kandidat», «3E2E-testtilfeller», «0klare», «0påvirket» | CONFIRMED BUG → FIXED (`d52ac19c`) |
| D3 | «100 %» (case coverage) next to «0 klare»: reads as readiness | CONFIRMED BUG → FIXED (`d52ac19c`) |
| D4 | «docs» (a dependency/go-live document) as an ordinary specification row | UX defect → FIXED (`d52ac19c`) |
| D5 | Zero-scenario row «0 %» | CONFIRMED BUG → FIXED (`d52ac19c`) |
| D6 | Gaps chart identical to the priority chart while no case exists | UX IMPROVEMENT (`d52ac19c`) |
| D7 | Table counts not actionable | UX defect → FIXED (this round) |
| D8 | «Vis flere detaljer» actually toggles the whole table; «Sorter etter flere måltall» outside the table it sorts | UX IMPROVEMENT (this round) |

## 5. Independent M2LB oracle

Archive sha256 `bbc3ec2b1fe08251dd7377f24b9d0933c0052d3cbff8d4b9122a367c1f581eea` (full hash verified by the journey). Oracle
`TestoversiktSkoleServiceOracleTests` parses the raw `spec.md` (numbered «Given» items per «User Story N (Priority: Pn)») independently of the
dashboard: 65 acceptance scenarios (P1 25 = 11+8+6, P2 36 = 5+9+10+12, P3 4), no unprioritized. The catalog adds 62 requirement-only records from
`001-skoleservice/spec.md` and 4 from `docs/avhengigheter-bestilling.md`: 66. The browser journey measured the same values.

## 6. Metric population and scope inventory

See §1 of `birknext-testoversikt-correction-2026-12-03.md` (unchanged). Added: table count cells — population = the row's acceptance scenarios /
the row's requirements without scenario (row = module, specification/source document or user story, the same keys as `O.Rows`), scope = selection,
drill = `O.DrillDown(slice, level, "row.scenarios" | "row.requirements", rowKey)` → identity filter in Finn og forstå.

## 7. Scenario-suggestion reconciliation

131 = 65 acceptance + 0 documented tests + 66 requirement-only, by stable source identity (one per `(path, identity)`); every suggestion is exactly
one kind (`O.BasisOf`, TF01). Requirement-only records never become cases or eligible scenarios (TF02, TF07). CORRECT EXISTING BEHAVIOR.

## 8. Next step

FIXED (`d52ac19c`): «65 akseptansescenarioer er funnet. Ingen har testtilfeller i det valgte utvalget. I tillegg finnes 66 krav uten scenario.»
A requirements-only scope gets «Clarify». The existing ranking is kept. The CTA opens the exact population (TF13; browser journey).

## 9. E2E spacing and readability

Root cause: Blazor drops whitespace-only text between two elements; the figure relied on flex `gap`, and the card renders figures inline. FIXED in
the shared fragments (`E2EFigure`, `BasisPart`): the space is part of the label text. Audit: whole-page regex for a number glued to a letter, in
bUnit (E2E card) and in the real browser before and after cases exist — none.

## 10. E2E unit/scope

Logical flows → scenarios (source-confirmed / candidate) → cases. Module scope = flows whose own source files are in the module (participating,
counted once, not owned); stated on the card. The plan action is project-wide and says so; preview and create use the same `SuggestPlanAsync(OnlyE2E)`
call. Manual + Both / Technical-only exclusion and tester overrides unchanged. CORRECT EXISTING BEHAVIOR (wording FIXED).

## 11. E2E coverage vs readiness

«Scenarioer med testtilfelle: 3 av 3» (bar labelled with that metric) and «Klare til kjøring: 0 av 3 E2E-testtilfeller» as separate groups; no bare
«100 %». FIXED (`d52ac19c`).

## 12. Priority / unprioritized

P1/P2/P3/«Ikke prioritert» always shown, mutually exclusive over the eligible population, never defaults to P3, requirements excluded (TF02/TF03,
oracle). Each bar drills to its exact identities. CORRECT EXISTING BEHAVIOR; tooltip now adds «x av n har testtilfelle».

## 13. Review-status semantics

«Scenarioer som trenger gjennomgang» = acceptance scenarios whose `Preparation` is not yet assessed or must be reassessed after a source change
(`ScenarioPreparationEngine` + saved decisions); it does not claim a reason it cannot derive and says «betyr ikke at noe mangler». «Start vurdering»
opens exactly those identities (TF05). CORRECT EXISTING BEHAVIOR.

## 14–15. Specification/source grouping and the four docs requirements

| Identity | Source | Text (start) |
|---|---|---|
| `tss-e7c474180612f218` | SkoleService/docs/avhengigheter-bestilling.md | DEP-01: og DEP-08 stopper go-live. |
| `tss-52c5a2f3570f5d55` | same | DEP-07: stopper go-live. … |
| `tss-e31a073367a891bc` | same | DEP-09: Kode 6/7 i PersonAdapter … |
| `tss-5891c40a895b39b0` | same | ADR-028: Parquet.Net. Godkjent 14.10.2026 … |

Delivery dependencies and an architecture decision; no scenario references them; module SkoleService by path. Shown under «Øvrig
dokumentasjonsgrunnlag» labelled by path, table title «Testgrunnlag per kilde», first column «Kilde» when such rows exist. Counts unchanged. The
four records stay in Krav uten scenario, Finn og forstå and traceability, and (this round) the row's «4» opens exactly them (TF17, journey).

## 16. Zero denominator

`Share(_, 0)` = «—»; table «Ikke relevant» (tooltip says why); normal rows «0 av 65»; meters draw nothing for 0. FIXED (`d52ac19c`).

## 17. KPI and table drill-downs

Testgrunnlag units, KPI tiles, priority/gap bars, P1 follow-up, E2E figures: existing exact-identity contract (TF04, earlier journeys).
New: table counts (`mto-row-count-open`) — TF17 checks project and module level against fixture identity sets (62+4, 65, the 4 docs records, 0 for
the docs row's scenarios); the browser journey clicks the docs row's requirements and the specification row's scenarios on real M2LB and reads
Finn og forstå's «x av y» and rows, then Back.

Table controls: «Vis flere detaljer» → «Vis tabellen (N rader)» (it toggles the table); «Sorter etter testtilfeller» moved inside it (sorts by case
figures that are not columns); per-row «Flere måltall» kept (those figures). Keyboard: native `<details>`/`<button>`.

## 18. Plan counts / scopes

Case figures per selection; plans project-wide and labelled «hele prosjektet»; one scope line under the toolbar. A case in several plans is
counted once per scenario for coverage (TF06). Not forced to agree. CORRECT EXISTING BEHAVIOR.

## 19. Responsive / browser

See §21 table. No overflow at 1280/900/390 px (journey).

## 20. Performance

No change to data loading: the table drill reuses the already-loaded overview slice (no new request). Not measured; no claim made.

## 21. Test results

| Run | Result |
|---|---|
| Backend oracle `TestoversiktSkoleServiceOracleTests` (real archive) | 1/1 passed (`d52ac19c` round) |
| Frontend focused (ManualTesting*, TestOverview*, *Overview*, *Dashboard*) | 668/668 (`d52ac19c`); 669/669 this round (t06, and t07 after the final edit; includes TF17) |
| Browser `TCO_Testoversikt_SkoleService…` (real M2LB, isolated host) | passed twice in `d52ac19c` round; this round passed (t07, 9 m 28 s, 0 problems, archive hash verified): rows `001-skoleservice` 65/62 and `docs/avhengigheter-bestilling.md` 0/4; the docs row's «4» opened 4 of 4 in Finn og forstå, the specification's «65» opened 65 of 65; Back kept «SkoleService» each time |

Full backend and frontend suites: NOT RUN (memory guard; focused scope). Journeys 1–14 of the spec: J1, J2, J3 (via Testgrunnlag, earlier), J4/J8/J9
(table drill + docs group), J6/J7 (E2E plan for the whole project), J12 (Back), J13 (390 px), J14 (spacing) covered by `TCO_`; J5 (priority drill)
and J10/J11 covered by earlier journeys and bUnit; changed source version/application (§20) NOT VERIFIED in this round.

## 23. Remaining limitations

- Changed source version, changed application and stale-response ordering were not re-verified this round (existing behaviour, earlier rounds).
- Spec journeys not individually re-run are listed in §21.
- `1-documentation-rows` evidence serialises as `[{}]` (JS object → `object[]`); checks run on the live DOM and are unaffected.

## 24. Files and commits

- `d52ac19c` — next step, spacing, E2E card, documentation sources, zero denominators, oracle and journey.
- This round: `ManualTestingOverviewPresentation.cs` (`row.scenarios`/`row.requirements` drills), `ManualTesting.razor` (count buttons, table
  controls, «Kilde» header), `ManualTestingOverviewCompleteFixTests.cs` (TF17), `interaction-inventory.json`, `TestOverviewBrowserSession.cs`
  (summary locator), `TestoversiktCompleteFixJourney.Correction.cs` (table drill + Back), this report.
