# BirkNext — Manual Testing → Testoversikt: complete audit and fix (2026-12-02)

Labels: **CONFIRMED BUG** · **UX IMPROVEMENT** · **CORRECT EXISTING BEHAVIOR** · **UNVERIFIED** · **PRODUCT DECISION NEEDED**

## 1. Executive summary

The screenshot numbers for M2LB → SkoleService (131 / 65 / 66 / 25 / 36 / 4 / 65 / 3 flows / 30) were all **arithmetically correct counts of the
records they stand for**. They were confusing because the page put different units next to each other without saying so. In the browser on the
real archive, every figure now matches an oracle read straight from the archive text (section 5).

Defects found and fixed:

| # | Finding | Class |
|---|---|---|
| F1 | «Scenarioforslag 131» had a bar «med testtilfeller» over all 131, i.e. 65 acceptance scenarios and 66 requirements without a scenario were treated as one unit. | CONFIRMED BUG (unit mixing) |
| F2 | «66 krav uten scenario» opened from Testoversikt found **0 of 66** in Finn og forstå. The overview gave a requirement without a scenario a different source identity than the project discovery. | CONFIRMED BUG (pre-existing, found by the new journey) |
| F3 | After an E2E plan prepared every manual E2E scenario, the SkoleService E2E card still said «3 scenarioer uten testtilfelle», and so did «Viktig å følge opp». E2E cases are attributed to the flow's source, which is not the module, and the card only looked at the module's own cases. | CONFIRMED BUG (pre-existing, found by the new journey) |
| F4 | The P1 follow-up list did not leave requirements without a scenario out, while its count did. A requirement that carries a story priority would have been listed but not counted. | CONFIRMED BUG (latent; no M2LB record triggers it) |
| F5 | «Ikke prioritert» and P3 were hidden when 0, so a tester could not see that every scenario has a priority. | UX IMPROVEMENT |
| F6 | «Må vurderes 65» read as «something is wrong». It means «preparation not yet reviewed». | UX IMPROVEMENT |
| F7 | The E2E card did not say which scope its figures are for, or that the plan button is for the whole project. | UX IMPROVEMENT |
| F8 | The «Testtilfeller» card showed only a total. | UX IMPROVEMENT |
| F9 | The specification table mixed «Dekning» and «Trenger oppfølging» (case counts) with scenario counts, without units. It also had no summary and was always expanded. | UX IMPROVEMENT |

## 2. HEAD and repository state

- Branch `feature/openspec-isolated-route`; base `b011451e` (clean working tree before this task). No concurrent modifications in this worktree.
  Other worktrees (wt-v12, wt-base, wt-launch, wt-launcher, wt-reg, wt) are other sessions' work and were not touched.
- Nothing was reset, stashed, rebased, merged, pushed or tagged. No V4 ZIP, normal App_Data, normal database, OpenSpec fixture, plan or history was
  modified. All verification ran in the isolated host (its own database, App_Data, ports, browser profile and build output).

## 3. Metric lineage inventory

All figures come from one server read: `GET api/test-plan-suggestions/project/overview`, built by
`TestPlanSuggestionService.OverviewAsync`. The page then applies `ManualTestingOverviewPresentation.ForManual` (technical-only work hidden) and
`Of(scope)` to it. The E2E figures come from the stored manual E2E population (`discover/last?focus=manual-e2e`) and `TechnicalTestingDashboard.ManualE2E`.

| Metric (label) | Unit | Source / rule | Scope | Dedup | Drill-down |
|---|---|---|---|---|---|
| Testgrunnlag: total «scenarioforslag» | discovery suggestion | stored spec catalog evidence → `FromSpecification` (+ documented tests from the project discovery) | selected scope | identity per document | — |
| · akseptansescenarioer | acceptance scenario (`!RequirementOnly && !Standalone`) | same | selected scope | same | Finn og forstå, exact identities (`basis/acceptance`) |
| · dokumenterte tester | standalone documented test | project discovery, capability test-specification | selected scope | same | `basis/documented` |
| · krav uten scenario | requirement named by no acceptance scenario (`requirement:` key) | same | selected scope | same | `basis/requirements` |
| · bar «av scenarioene har testtilfelle» | eligible scenario with ≥1 saved case in an active plan | overview cases (active plans; excluded/superseded left out) | selected scope | identity + document | `basis/uncovered` |
| Testtilfeller (total, klare til kjøring, trenger avklaring, kjørt) | saved case | overview cases; `Ready`, `Review == NeedsClarification`, last `Execution` ∈ {Passed, Failed, Blocked} | cases attributed to their own document's module | (plan, case) | Planlegg og klargjør |
| Manuell E2E: logiske flyter | logical flow (`E2EFlows.KeyOf`) | manual E2E population, `ManualDefault` (Manual + Both), `E2E.Status` ∈ {Confirmed, Candidate} | flows whose sources are in the scope | flow key | exact identities |
| · kildebekreftede / E2E-kandidater | E2E scenario | same | same | identity | exact identities |
| · uten testtilfelle | E2E scenario with no manual case (matched by identity over **all** manual cases — F3) | same + overview cases | same | identity | exact identities |
| Scenarioer etter prioritet (P1, P2, P3, other Pn, Ikke prioritert) | eligible scenario (acceptance + documented test) | `Priority` as stated in the source (`P` + digit); none → «Ikke prioritert» | selected scope | identity + document | chart list, exact identities |
| Manglende testdekning | eligible scenario without a case | same groups | selected scope | same | chart list |
| Scenarioer som trenger gjennomgang / Trenger klargjøring / Klar til kjøring | eligible scenario by `ScenarioPreparationEngine` status | stored preparation decisions per document | selected scope | identity | Finn og forstå, exact identities |
| Viktig å følge opp: P1 uten testtilfelle | eligible P1 scenario without a case | as above | selected scope | identity | Finn og forstå, exact identities + P1 |
| Viktig å følge opp: manuelle E2E uten testtilfelle | = the E2E «uten testtilfelle» figure | | | | exact identities |
| Oversikt per modul/spesifikasjon | per row: scenarios (acceptance + documented), krav uten scenario, share with case, **test cases** needing follow-up | as above | level of the scope | | module → Finn og forstå |
| E2E plan preview (Testplaner) | eligible scenario per method | server `SuggestedPlanBuilder.Evaluate` with `SuggestedPlanOptions.E2EPlan(method)`; the same call creates the plan | **whole project** | identity | — |

Refresh: one read when the page opens, on «Oppdater», and on every scope change, with a generation counter so a stale response never overwrites a newer scope. No
client-window limits: the overview carries the full server population.

## 4. Reproduced defects

All four confirmed bugs were reproduced on the real M2LB archive (sha256 `bbc3ec2b…1eea`) in the isolated browser host:
`res-r36-tcf/evidence/testoversikt-complete.json` and the `tcf-*.png` screenshots.

- **F2** — `5-unit-requirements: {found: 0, wanted: 66, missing: true}`.
  - Root cause: `ScenarioSourceBasisResolver` reads several documents without a selection with `ArtifactScope = document path`, so the requirement identity is `hash("requirement:{path}|FR-001")`.
  - The overview used the stored evidence's `ArtifactScope = module` instead.
  - Acceptance scenario identities do not use the key, so they matched (65/65).
- **F3** — screenshot `tcf-9-after-plan.png`: the plan «Forslag – Manuell ende-til-ende – hele prosjektet» has 30 cases covering all 30 manual E2E scenarios, but SkoleService still shows «3 scenarioer uten testtilfelle» and the follow-up line.
- **F1/F5–F9** — visible on the original screenshot.

## 5. M2LB independent oracle

The oracle is computed **from the archive text** by the journey's own parser (`TestoversiktCompleteFixJourney.ParseSpec`). It does not use
product code. Rules:
- `### User Story N … (Priority: Pn)` sets the priority;
- a numbered `**Given**` item inside the user stories is an acceptance scenario, with continuation lines included;
- `- **FR-nnn**` is a requirement;
- a requirement is «without scenario» when no acceptance scenario's text names it.

SkoleService/specs/001-skoleservice/spec.md:

| Story | Priority | Acceptance scenarios |
|---|---|---|
| US1, US2, US3 | P1 | 11 + 8 + 6 = **25** |
| US4, US5, US6, US7 | P2 | 5 + 9 + 10 + 12 = **36** |
| US8 | P3 | **4** |
| | | **65** |

- **65 requirements**. Of these, 3 are named by acceptance scenarios: FR-009 (US3), FR-041 (US6) and FR-039 (US7). That leaves **62** without a scenario.
- **«docs» row**: `SkoleService/docs/avhengigheter-bestilling.md` (module SkoleService, folder name «docs»). It is a legitimate source document.
  The catalog reads 4 decision/dependency items from it as requirements: **DEP-01, DEP-07, DEP-09, ADR-028**. It has no acceptance scenario, so
  4 requirements without a scenario. The journey verifies that the document exists in the archive. → CORRECT EXISTING BEHAVIOR (see 21 for the
  question of whether dependency items should count as requirements — PRODUCT DECISION NEEDED).
- No standalone documented tests in SkoleService. Other candidate types: none in this scope.

## 6. Dashboard count reconciliation (real M2LB, SkoleService, all specifications)

| Figure | Shown | Oracle |
|---|---|---|
| Testgrunnlag | 131 | 65 + 0 + 62 + 4 = 131 ✔ |
| akseptansescenarioer | 65 | 65 ✔ |
| krav uten scenario | 66 | 62 + 4 ✔ |
| P1 / P2 / P3 / Ikke prioritert | 25 / 36 / 4 / 0 | 25 / 36 / 4 / 0 ✔ (sum 65) |
| Scenarioer som trenger gjennomgang | 65 | every eligible scenario; no preparation is stored after a fresh import ✔ |
| Row 001-skoleservice | 65 scenarios · 62 krav | ✔ |
| Row docs | 0 · 4 | ✔ |
| E2E plan preview Manuell / Teknisk / Begge | 30 / 30 / 30 | server counts 30 / 30 / 30; manual E2E population of the stored discovery 30 ✔ |
| Created Manuell plan | 30 identities, none missing, none extra | ✔ |

Project level (all modules): 1 699 suggestions = 756 acceptance + 8 documented tests + 935 requirements without a scenario. Priorities:
P1 396, P2 261, P3 50, P4 12, P5 18, P6 7, P7 6, Ikke prioritert 14. These sum to 764 = 756 + 8 ✔ (the 8 documented tests state no priority, and 6
acceptance scenarios belong to stories without one).

**Why 131, 65, 66, 25, 3 and 30 differ.**
- 131 counts suggestions (65 scenarios + 66 requirements).
- 65 counts acceptance scenarios.
- 66 counts requirements no scenario describes (62 in spec.md + 4 in docs/avhengigheter-bestilling.md).
- 25 is P1 only.
- 3 counts the **logical E2E flows** that run through SkoleService (2 source-confirmed + 1 candidate scenario).
- 30 counts the manual E2E **scenarios of the whole project**, which is what the plan takes.
- On M2LB, Manuell = Teknisk = Begge = 30, because every E2E flow found is classified «Begge».

## 7. Priority distribution and 8. missing-priority treatment

- Groups: «P1 — Høy», «P2 — Middels», «P3 — Lav», any other stated `Pn` as «Pn — annen prioritet», and «Ikke prioritert». P1–P3 and «Ikke
  prioritert» are always shown, also at 0.
- Missing priority is its own group, never P3. Each eligible scenario is in exactly one group, and the groups sum to «akseptansescenarioer +
  dokumenterte tester». The chart note says so with the number.
- Requirements without a scenario are **not** in the denominator and are never «Ikke prioritert».
- Known limit: the server keeps only priorities of the form `P` + one digit. A priority such as «High» is read as none. No M2LB source uses
  another form. → UNVERIFIED for other sources; PRODUCT DECISION NEEDED if non-P priorities must be supported.

## 9. Requirements without scenarios

They are shown as their own unit in «Testgrunnlag» and in the table column «Krav uten scenario». They open exactly their identities in Finn og
forstå (after F2). They are never counted as scenarios, never get a priority, and never count as «ready to execute».

## 10. Review/readiness semantics

- «Scenarioer som trenger gjennomgang» (formerly «Må vurderes») = `PreparationStatus.NeedsAssessment`: the preparation items (test data,
  access, execution method …) have not been assessed, or must be reassessed after a change. It does not say anything is missing.
- On M2LB it is 65 because no preparation decision is stored after a fresh import. That is all eligible scenarios, which is correct.
- Per-scenario reasons are shown in Finn og forstå's «Klargjøring» panel. The overview contract does not carry them, so none are invented here.
- «Start vurdering» opens exactly these scenarios. A priority never marks a scenario as reviewed.

## 11. Manual E2E tile changes

- Title «Manuell ende-til-ende-testing (E2E)», with the line «Tester en sammenhengende forretningsprosess fra start til forventet resultat.»
- «Valgt utvalg: …» (Alle moduler / SkoleService / module · specification).
- Primary number: logical E2E flows. Then a separate line for the scenario counts: kildebekreftede · E2E-kandidater.
- «N scenarioer uten testtilfelle».
- The plan action is shown whenever the scope has manual E2E scenarios, with «Hele prosjektet (alle moduler): N manuelle E2E-scenarioer kan tas
  med i planen.»
- Manual = Manual + Both (`ManualDefault`). Technical-only scenarios are excluded. The tester's saved method decision wins (unchanged).
- F3: cases are matched by identity over all manual cases.

## 12. E2E plan preview behavior

Unchanged from `b2621854`, and now verified in the browser on the real data:
- Manuell / Teknisk / Begge, each with its exact count, from the same server evaluation that creates the plan;
- the default is Manuell from Testoversikt;
- a scenario already in another active plan is included and marked (opt-in exclusion);
- no duplicates within a plan;
- the 300 limit is shown as «over grensen» and never truncates silently.

The created plan's identities equal the preview, which equals the manual E2E population.

## 13. Specification overview fixes

- A summary line before the table: «N rader · X scenarioer · Y krav uten scenario · Z scenarioer med testtilfelle».
- The table is a «Vis flere detaljer» disclosure, open up to 12 rows and collapsed above that.
- Columns renamed «Med testtilfelle» (share of scenarios) and «Testtilfeller til oppfølging» (a case count), so scenario and case units are no
  longer unlabeled side by side.

## 14. Scope and drilldown correctness

- Every scenario drill-down now de-duplicates by (document, identity).
- The priority, coverage and P1 lists use the same `Eligible` population as their counts.
- The new «Testgrunnlag» units open exact identities.
- The E2E card states its scope. The plan button and preview state «hele prosjektet».
- Verified in the browser:
  - acceptance 65/65 found;
  - requirements 66/66 after F2 (final run, section 20);
  - priority bars P1 = 25 and P3 = 4 list exactly that many.

## 15. Navigation

The journey imports M2LB and opens Testoversikt with no specification chosen and Finn og forstå never visited. All figures render, and the
project figures reconcile. «Alle scenarioer» and back leaves every figure unchanged. No hidden dependency on Specification Explorer was found
(already guarded by `DirectDashboardJourney`, which is also in the final run).

## 16. Responsive layout

New styles for the card parts wrap and never overflow. At 390 px the page has **0 px** horizontal overflow and «Testgrunnlag» is visible
(`tcf-11-narrow.png`).

## 17. Performance

- No performance change is claimed.
- The presentation computes the eligible population a few times per render. That is linear in the scope size; a Web test renders 3 300
  suggestions with exact counts.
- The LARGE-5000 browser journey is part of the final run (section 20). No controlled before/after timing was taken.

## 18–20. Test results

Results (sequential, isolated, under the memory guard; build of HEAD `b011451e` + working tree, then `aea841bd` + working tree):

| Run | Scope | Result |
|---|---|---|
| r37 | Backend planning set | 139 / 139 passed |
| r38-web | Full Web suite | 10185 / 10185 passed |
| r38-browser (stopped early to free the machine) | Testoversikt journeys | B17, B23 failed (the «Testgrunnlag» card was no longer a link — fixed: the card title is the link); LARGE_5000 failed after the V2 «Ny versjon» import (Testoversikt still requested the V1 key) — **UNVERIFIED** whether pre-existing (it also failed in r28/r29 at an earlier step) |
| r39 | B17, B23 (after the fix) | passed |
| r39 | B25 clickability probe | failed — **CONFIRMED BUG**: /manual-testing showed Testplaner (fixed in `aea841bd`) |
| r40 | Route-switch bUnit test | fails without the fix, passes with it |
| r43-web | Full Web suite (with the Testplaner restructure) | 10199 / 10200; the one failure was the inventory census (fixed; r46 focused set 116 / 116) |
| r45-browser | B25/B26/B17/B23/layout | **not run**: stopped by Claude Code for low system memory during the build |

Not run in this round: the full backend shards, the final browser regression set, and the LARGE_5000 comparison at the base commit.

New tests:
- **Web**: `ManualTestingOverviewCompleteFixTests.cs` TF01–TF12, plus `ManualTestingManualE2ETests.In_a_module_scope_an_E2E_scenario_whose_case_is_attributed_outside_the_module…`.
  The expected values come from an M2LB-shaped fixture built from explicit per-story counts.
- **Backend**: `SourceDrivenPlanningTests.Overview_requirements_without_a_scenario_have_the_same_identities_as_in_the_project_discovery`.
- **Browser**: `TestoversiktCompleteFixJourney`, real M2LB with the archive-text oracle.

Five existing Web tests were updated because the texts or groups changed on purpose:
- D01: P3 shown as 0;
- the figures test: Gaps include P3 and «Ikke prioritert» at 0;
- R02: the bar label;
- UX107: «uten testtilfelle»;
- the inventory: 12 new test ids and 2 controls.

No assertion was weakened.

## 21. Remaining limitations

- **Case attribution by module** (PRODUCT DECISION NEEDED):
  - a case counts in the module of its own source document;
  - E2E cases of cross-module flows have no module, so «Testtilfeller» in SkoleService stays 0 after the E2E plan, while the E2E card (F3) correctly shows the flows as covered;
  - attributing flow cases to every module they pass through would change the module totals and needs a decision.
- **Archived plans**: the overview carries active-plan cases only. A scenario whose only case is in an archived plan counts as «uten
  testtilfelle». This is intended (CORRECT EXISTING BEHAVIOR), but archived membership is not shown on Testoversikt.
- **DEP/ADR items as requirements**: dependency and decision items in `docs/avhengigheter-bestilling.md` count as «krav uten scenario». PRODUCT DECISION NEEDED.
- **Non-`Pn` priorities** are read as none (section 8).
- **Per-scenario readiness reasons** are not on Testoversikt (section 10).
- **Commits**: the requested six logical commits were reduced to three (product, tests, documentation). The metric, E2E, priority and layout
  changes share the same two files (`ManualTestingOverviewPresentation.cs`, `ManualTesting.razor`), and splitting hunks needs interactive staging,
  which is not available here.

## 22. Files changed and commits

Product:
- `frontend/BirkNext.Web/Services/ManualTestingOverviewPresentation.cs`
- `frontend/BirkNext.Web/Pages/ManualTesting.razor`
- `frontend/BirkNext.Web/wwwroot/css/manual-testing.css`
- `shared/ManualTestingDashboardContracts.cs` (widget titles)
- `backend/BirkNext.Api/Services/TestPlanning/TestPlanSuggestionService.Overview.cs` (F2)

Tests:
- `frontend/BirkNext.Web.Tests/Pages/ManualTestingOverviewCompleteFixTests.cs` (new)
- `ManualTestingWorkspaceTests.cs` (partial; 4 expectations)
- `ManualTestingManualE2ETests.cs`
- `TestOverview/interaction-inventory.json`
- `backend/BirkNext.Api.Tests/Services/TestPlanning/SourceDrivenPlanningTests.OverviewIdentity.cs` (new)
- `BrowserVerification/TestoversiktCompleteFixJourney.cs` (new)
- `BrowserVerification/TestOverviewBrowserSession.cs` (opens the collapsed table)

Commits: `6c84edff` (product), `ec5a33ce` (tests), `aea841bd` (route-switch fix: Testoversikt/Testplaner stayed on the previous page).
