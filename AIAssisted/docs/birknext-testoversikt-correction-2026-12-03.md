# BirkNext — Testoversikt correction: consistency, content, UX (2026-12-03)

Scope: Manual Testing → Testoversikt. No redesign: every KPI card, section, selector, the plan overview, the next step, the Manual E2E card, the
readiness charts and the specification/source overview are kept. Branch `feature/openspec-isolated-route`, baseline `069d734a` (clean tree; the
other worktrees are detached scratch worktrees of other sessions, untouched). No push, tag, deploy, migration or V4 package change.

## 1. Data flow (audit)

| Section | Source | Unit | Scope |
|---|---|---|---|
| Testgrunnlag | `GET project/overview` → `OverviewSpecification.Scenarios` (catalog evidence → `TestScenarioDiscoveryEngine.FromSpecification`, twins separated, one per source identity) → `O.BasisOf` | suggestions = acceptance scenarios + documented tests + requirements without scenario | selection (`O.Of(overview, scope)`) |
| Priority / Manglende testdekning | `O.Eligible` (acceptance + documented, one per identity) → `O.Priority` / `O.Gaps` | eligible scenarios; P1/P2/P3/other/«Ikke prioritert» mutually exclusive | selection |
| Testtilfeller / Godkjente / Klar | `overview.Cases` (active plans; excluded/superseded left out by the server) → `O.Compute` | saved cases, attributed by their own specification | selection |
| Scenarioer som trenger gjennomgang | `OverviewScenario.Preparation` (`ScenarioPreparationEngine` + testers' decisions) | acceptance scenarios not yet assessed (requirements have no readiness) | selection |
| Manuell E2E | `ManualE2EDiscoveryAsync` (complete manual-E2E population) → `TechnicalTestingDashboard.ManualE2E` (Manual + Both, E2E only, `InScope`) ; cases matched by identity over ALL manual cases | logical flows / E2E scenarios / E2E cases | selection: a flow is in a module when one of its own source files is there |
| Testplaner panel, E2E plan action | `overview.Plans`; `SuggestPlanAsync(OnlyE2E)` | plans; E2E scenarios | whole project (labelled) |
| Table | `O.Rows(slice, level)` | per module / per specification document / per story | selection |

Nothing is recomputed outside these presentation functions; source discovery and classification rules were not changed.

## 2. Reproduction on real M2LB (archive `bbc3ec2b…`)

Independent oracle (`TestoversiktSkoleServiceOracleTests`, raw `spec.md` text: numbered «**Given**» items per «### User Story N (Priority: Pn)»):
US1–US3 P1 11+8+6, US4–US7 P2 5+9+10+12, US8 P3 4 = **65** acceptance scenarios (P1 25, P2 36, P3 4). The catalog the overview reads has two
SkoleService documents: `specs/001-skoleservice/spec.md` (65 scenarios, **62** requirements without scenario) and `docs/avhengigheter-bestilling.md`
(0 scenarios, **4** requirement-only records). Browser journey `TCO_…` (isolated host, imported archive, SkoleService · Alle spesifikasjoner) measured
the same: Testgrunnlag 131 = 65 + 66, P1 25 / P2 36 / P3 4 / Ikke prioritert 0, 65 needing review, 0 cases; E2E 3 logical flows, 3 manual E2E
scenarios (2 source-confirmed, 1 candidate); after a manual E2E plan for the whole project: 3 E2E cases, 3 of 3 scenarios with a case, 0 of 3 ready.
**All screenshot values are reproduced; none differs.**

### The four «docs» records (§13)

| Identity | Source | Wording (start) |
|---|---|---|
| `tss-e7c474180612f218` | SkoleService/docs/avhengigheter-bestilling.md | DEP-01: og DEP-08 stopper go-live. |
| `tss-52c5a2f3570f5d55` | same | DEP-07: stopper go-live. Det er ikke valgt noen reserveløsning … |
| `tss-e31a073367a891bc` | same | DEP-09: Kode 6/7 i PersonAdapter … |
| `tss-5891c40a895b39b0` | same | ADR-028: Parquet.Net. Godkjent 14.10.2026 … |

They are delivery dependencies and an architecture decision from a dependency-ordering document that the shared role classifier treats as a
specification; no scenario references them; module SkoleService by path. They are **not** merged into 001-skoleservice and not discarded.

## 3–4. Counts and spacing

- **Next step** used `fig.Scenarios` (all 131 suggestions) — «131 scenarioer, ingen testtilfeller». It now uses the Testgrunnlag units:
  «65 akseptansescenarioer er funnet. Ingen har testtilfeller i det valgte utvalget. I tillegg finnes 66 krav uten scenario.» A scope with only
  requirements gets its own step («… må få scenarioer eller avklares»); requirement-only records are never called scenarios.
- **Spacing root cause:** Blazor drops whitespace-only text between two elements; the E2E figure (`number` element + `label` element) relied on
  `inline-flex` + `gap`, and the card's lines override the figure to `display: inline` → «2kildebekreftede», «1E2E-kandidat», «3E2E-testtilfeller»,
  «0klare», «0påvirket». Fixed once in the shared fragments (`E2EFigure`, `BasisPart`): the space is part of the label's own text, so the text is
  complete in any layout and for screen readers. Audit: the browser journey scans the whole page text for a number glued to a letter (not «E2E»/«P1»)
  before and after cases exist — none.

## 5–8. Manual E2E card

Heading «Manuell ende-til-ende-testing (E2E)», one line on what E2E is, «Valgt utvalg: …», and in a module/specification scope «Flyter med kilde i
utvalget. En flyt kan også gå gjennom andre moduler og telles én gang.» (InScope = participating module by the flow's own source files; never owned by
the selected module). Groups with whitespace: «3 logiske E2E-flyter» (unit beside the number) → «3 manuelle E2E-scenarioer: 2 kildebekreftede · 1
E2E-kandidat» → «Scenarioer med testtilfelle: 3 av 3» with its bar → «Klare til kjøring: 0 av 3 E2E-testtilfeller», «3 E2E-testtilfeller opprettet ·
0 påvirket av kildeendringer» → the one action «Lag E2E-testplan for hele prosjektet» with its project-wide reach. No bare «100 %». Manual + Both
filtering, the 30 → 3 correction and explicit method choices are untouched (same `ManualE2E` call). No overflow at 1280/900/390 px.

## 9–12. Guidance, review, priority charts

- «Scenarioer som trenger gjennomgang» (from 2026-12-02) is kept: not yet assessed / to reassess after a change, «betyr ikke at noe mangler».
- Priority chart: each group's tooltip also says «x av n har testtilfelle». While no eligible scenario has a case, «Manglende testdekning» says so in
  one line instead of repeating the same bars; once a case exists it shows what is missing. «Ikke prioritert» always shown, never P3; groups add up
  to the eligible scenarios (TF02/TF03, browser journey).

## 13–16. Sources and zero denominators

- A catalog document that is neither a Spec Kit feature specification, an OpenSpec document nor a test specification **and** states no scenario is a
  documentation source: grouped under «Øvrig dokumentasjonsgrunnlag» in the table, labelled by its path (`docs/avhengigheter-bestilling.md`), title
  «Testgrunnlag per kilde» when such rows exist. Counts unchanged (66). Its records stay in «Krav uten scenario», Finn og forstå and traceability.
- `Share(_, 0)` is «—»; the table shows «Ikke relevant» for a row without scenarios and an explicit fraction otherwise («0 av 65», share in the
  tooltip). Meters draw nothing for a zero denominator and show «a av b {unit}».

## 18–19. Scope

One line under the toolbar: «Tallene gjelder valgt utvalg: SkoleService. Det som er merket «hele prosjektet», gjelder M2LB.» The Testplaner panel and
the E2E action already say «hele prosjektet». Case counts are per selection and plans are project-wide by design (no forced agreement).

## Verification

| Run | Result |
|---|---|
| Backend oracle `TestoversiktSkoleServiceOracleTests` (real archive) | 1/1 passed |
| Frontend focused (ManualTesting*, TestOverview*, *Overview*, *Dashboard*) | 668/668 passed (t02, and again t04 after the card polish) |
| Browser `TCO_Testoversikt_SkoleService…` (real M2LB, isolated host) | passed, 0 problems (t03, and t05 after the card polish: no duplicate «3 av 3», readiness figure in text size); evidence `testoversikt-correction.json`, `tco-*.png`; no overflow at 1280/900/390 |

Full backend/frontend suites were not run (memory guard; focused scope).

New tests: TF13 next step units, TF14 documentation source + «Ikke relevant», TF15 gaps vs priority, TF16 scope line, E2E card spacing/fractions;
updated: TF01/TF10, D02 (`Share(0,0)` «—»), meter accessible names.

## Not changed / left

- §16 «Sorter etter flere måltall» and «Flere måltall» are kept: they sort/show case metrics that are not columns (not duplicates).
- §17: per-row drill-downs from the table cells are not added; the Testgrunnlag units already open exactly their identities (TF04, journey J5).
- The specification is truncated after §19; nothing beyond it was implemented.
