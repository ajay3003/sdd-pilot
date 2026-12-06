# Technical Testing — workflow correction (2026-12-06)

Scope: Technical Testing only (Teknisk testoversikt, Finn og analyser, Planlegg og klargjør, Verifiser og undersøk). Manual Testing is unchanged.
Project in the screenshots: M2LB.

## 1. Problems reproduced (from the four screenshots and the code)

| Page | Problem | Root cause in the code |
|---|---|---|
| Teknisk testoversikt | «1 842 tekniske scenarioforslag · 467 API-operasjoner · 0 forberedte · 0 gjennomførte» read as «1 842 tests to make, nothing tested». | `TechnicalDashboard` showed source inventory and BirkNext-recorded runs side by side with no population labels; the next step (`TechnicalTestingDashboard.Next`) said «N tekniske scenarioforslag, ingen forberedt ennå. Velg hva som skal testes» — every suggestion presented as work. |
| Teknisk testoversikt | The overview repeated the four area cards (under «Spesialistområder»). | `TechnicalTesting.razor` rendered `TechnicalAreaCard Stage="home"` for every area. |
| Finn og analyser | Only an inventory: counts found in the source, technology list. Nothing about existing automated tests, what is verified or what is a gap. | `TechnicalAreaCard` (assess) listed `Found` and `Static` only; the dashboard knew «Automatisert test finnes» but per area nothing was computed. |
| Planlegg og klargjør | «Satt opp» on three areas with 0 test data; reads as «ready to test». | `TechnicalTestingPresentation.Configuration` = «no gap known» → `Configured` → label «Satt opp» (green). No checklist, no states, no action per missing item. |
| Verifiser og undersøk | «Ikke kjørt» everywhere, no guidance; source tests, CI and BirkNext runs not distinguished. | The verify card showed module runs only, with «Ingen registrert kjøring. Det som er funnet i kilden, er ikke et kjøreresultat.» No link to the tool, nothing about technical cases or source tests. |
| All four | `Target Environment "QA" is not bound to a project; …` — a raw English diagnostic repeated on every page. | `ProjectEnvironmentResolution.Result.Notice` (shared, English) rendered as-is by both Technical Testing pages. |

## 2. The user journey (before → after)

Before: overview (figures + the same four cards) → three stage pages with the same four cards and one different chip each.

After — one journey, each page with its own purpose:

| Step | Page | Answers |
|---|---|---|
| Landing | **Teknisk testoversikt** | Five separate figures, one next step, and «Arbeidsflyt»: per step what is known, what blocks it and where to click. No area cards. |
| 1. Forstå dekningen | **Finn og analyser** | Per area: *Hva finnes · Automatiserte tester i kilden · Verifisert · Ikke verifisert · Trenger oppmerksomhet* and one next action; source evidence folded under «Kildebevis». |
| 2. Velg og klargjør | **Planlegg og klargjør** | Per area a checklist with explicit states (*Klar · Mangler oppsett · Blokkert · Ikke kontrollert · Ikke relevant*), what is missing and the existing page that resolves it; the first thing to resolve is the primary button. |
| 3. Kjør og følg opp | **Verifiser og undersøk** | Per area: *Registrerte kjøringer i BirkNext* (environment, time, identity, stale marker), *Tekniske testtilfeller* (results), *Automatiserte tester i kilden* (exist, run outside BirkNext, not imported); an empty state links to the tool that runs the checks; failed results lead to investigation. |

The navigation stays at three stages (C and D combined in «Verifiser og undersøk»), as the brief allowed.

## 3. Data semantics (every figure, its population and origin)

| Figure | Population / unit | Origin | Calculation |
|---|---|---|---|
| Kildebeholdning — «Tekniske elementer funnet i kilden» | Distinct technical source items (one per source identity) in the shared scope | Last complete technical discovery (`api/test-plan-suggestions` technical population) | `TechnicalTestingDashboard.Build` → technical work in scope. Detail: REST / GraphQL / pages / integrations. Labelled «ikke tester som må lages». |
| Automatisert i kilden — «Har en test i kilden» | Of those, items a test in the source **names** (a shared requirement does not count) | `DiscoveredScenario.ExistingTests` with `Origin = Scenario` | `HasAutomatedTest`. Labelled «ikke kjørt her, dekning ikke verifisert». |
| Planlagt — «Tekniske testtilfeller» | Saved technical cases in the plans (typed Teknisk, or untyped on technical work) | Test plans overview (`OverviewAsync`) | unchanged `TechnicalCases`. |
| Registrert kjøring — «Testtilfeller med resultat i BirkNext» | Technical cases with a recorded latest result | Test plans overview | unchanged. When 0: «CI-resultater importeres ikke — 0 her betyr ikke at ingen tester er kjørt». |
| Ikke verifisert — «Uten kjent test» (new) | Technical items with neither a naming source test nor a technical case | Both above | `NoKnownTest`. Coverage *unknown*, never called «uncovered». |
| Per area (new `AreaCoverage`) | The same populations split by area: pages → Frontend & UI; REST/GraphQL/authorization → APIs & contracts; integrations and E2E flows → Integrations; performance has no discovered work | Same | `TechnicalTestingPresentation.AreaOf`, `CoverageByArea`. |
| «Verifisert» (Finn og analyser) | Passing technical cases and a passing latest module run, recorded in BirkNext | Plans + specialist module history | Source evidence never counts as verified. |

No coverage percentage is shown: there is no defensible numerator for «tested» without source-to-test evidence, so the page says «Dekning ikke verifisert» instead.

**M2LB figures in the screenshots (1 842 / 467 / 0 / 0) were not independently re-counted in this session** (that needs the user's own M2LB database). By the code, 1 842 is the in-scope technical work of the complete technical population and 467 is REST + GraphQL operations; both remain the same numbers, now labelled as inventory.

## 4. Readiness rules (Planlegg og klargjør)

| Check | Areas | Klar when | Otherwise |
|---|---|---|---|
| Testmål | all | active environment with a target URL | *Mangler oppsett* (frontend, API, performance) / *Ikke kontrollert* (integrations); *Blokkert* when the environment belongs to another project |
| Testmiljø knyttet til prosjektet | all | environment bound to this project | unbound → *Mangler oppsett* + «Knytt testmiljø til prosjekt»; other project → *Blokkert* |
| Oppsett i modulen | all | — (never green: the module checks its own access at run time) | the module's own gaps → *Mangler oppsett* + «Sett opp»; none known → *Ikke kontrollert* |
| Testdata | API, integrations | — (whether data fits is not checked) | *Ikke kontrollert* with the count and «Test Data» |
| Valgte tekniske tester | all | at least one technical case of the area is ready | cases but none ready → *Mangler oppsett*; no cases → *Ikke kontrollert* (the module can run its own checks) |

Overall per area: the worst check; *Klar* only when every relevant check is. «Satt opp» is no longer shown on the stage pages.

## 5. Target environment warning

`ProjectEnvironmentResolution` is unchanged (shared; still English in System Settings). Technical Testing now renders `TechnicalEnvironmentPrerequisite`:

* Unbound: «Testmiljøet QA er ikke knyttet til M2LB. Resultater kan derfor ikke bekreftes som tilhørende dette prosjektet.» + **Knytt testmiljø til prosjekt** (Target Environments › Project).
* Bound to another project: blocking box, names the environments bound to this project.
* No environment: «Ingen testmiljø er aktivt …» + **Velg testmiljø**.

The overview shows it in full; the stage pages show one line (a box when it blocks). Nothing is bound automatically; binding authorization, 409 protection and old runs are untouched (no code there changed).

## 6. Existing capabilities reused (nothing invented)

API Quality Review, Frontend Quality Review, Contract Testing, Integrasjonstesting / Integration Quality Review, Performance Test Review, Technical Test Plans, Target Environments, Test Data — every action links to these. Nothing runs from the Technical Testing pages; no CI results are created or imported.

## 7. Screens and files changed

* `Services/TechnicalTestingPresentation.cs` — `AreaCoverage`, `AreaReadiness`, `AreaReadinessCheck`, `EnvironmentPrerequisite`, `AreaOf`, `CoverageByArea`, `ReadinessChecks`, `Overall`, `FirstToResolve`, `Workflow`, `DiscoverNext`, `AreaTool`; `Facts` carries the resolution and the shared target gaps.
* `Services/TechnicalTestingDashboard.cs` — `NoKnownTest` figure, `HasAutomatedTest`, `CaseIdentities`, `InScopeIds`; next step names the area with the most work without a known test.
* `Services/TechnicalTestingWorkspace.cs` — area coverage from the scope's cases; resolution and target gaps in `Facts`.
* `Components/TechnicalDashboard.razor` (+ css) — five populations.
* `Components/TechnicalAreaCard.razor` — stage-specific content (coverage / checklist / results).
* `Components/TechnicalEnvironmentPrerequisite.razor` (new).
* `Components/TechnicalWorkList.razor` — built with the scope's cases, so «Uten kjent test» lists exactly what was counted.
* `Pages/TechnicalTesting.razor` — workflow instead of area cards; tools kept below.
* `Pages/TechnicalTestingStage.razor` — prerequisite line, stage leads.
* `wwwroot/css/technical-testing.css` — workflow, coverage facts, checklist, prerequisite (390 px: one column).

Test plans: no change to plans, tags (Manuell/Teknisk/Manuell og teknisk), history, cases, executions, source identities or protected plans. No plan is generated from discovery.

## 8. Tests

* bUnit: Technical Testing, test-plan kind, project extension and dashboard tests — **283 passed, 0 failed** (8 existing tests updated to the corrected design: no area cards on the overview, checklist instead of «Satt opp», new empty-state text; 13 new tests in `TechnicalTestingWorkflowCorrectionTests` and `TechnicalTestingSeparationTests`: Norwegian prerequisite (unbound / other project / bound), readiness never green without its rule, shared target gap shown once, selected tests, not-relevant area, workflow keeps inventory/coverage/runs apart, five populations on the overview, per-area coverage invariants).
* Playwright: `TechnicalTestingWorkflowTests` rewritten for the journey (overview workflow and no area cards, no raw English diagnostic, 390 px without horizontal scroll, four areas with coverage and a next action, readiness checklist with binding check and never «Satt opp», specialist link and Back keep stage/area/project, verify shows «no run» and source tests per area, reload keeps the stage). Result: see section 9.
* Not run in this session: the full frontend suite and the full Playwright suite after these changes (the user asked not to wait); scenarios needing a real M2LB database (fresh M2LB import counts, a correctly bound QA environment with real runs, source-version change, wrong-environment isolation) are covered by the unit rules above but were not exercised in a browser.

## 9. Browser evidence and remaining limitations

* Browser run (fresh isolated Release publish, empty database, `run-workflow-tests.ps1 -Classes TechnicalTestingWorkflowTests, NavigationWorkflowTests`):
  * `TechnicalTestingWorkflowTests.Stages_keep_project_and_area_and_verify_never_reports_a_run_that_did_not_happen` — **passed** (45 s), including the 390 px check on the overview.
  * `NavigationWorkflowTests.A_module_outside_the_workspace_opens_…` — **passed**.
  * `NavigationWorkflowTests.All_modules_lists_every_module_once_…` — **failed**, not because of this change: Contract Testing (f0220c27) rendered a second `<main>` inside the layout's `<main>` (strict-mode violation on `Locator("main")`; also an accessibility fault). Fixed in the follow-up commit by making the inner element a `<div class="ct-main">` (the styling uses the class). Rerun after the fix (`-Classes NavigationWorkflowTests, ContractTestingWorkflowTests`): **3 passed, 0 failed** (both navigation tests and the Contract Testing REST + GraphQL workflow).
* Limitations: per-area «Verifisert» only knows BirkNext-recorded results — CI results are not imported (said on the pages); test-data fitness per area is not checked (shown as *Ikke kontrollert*); `ProjectEnvironmentResolution`'s English notice remains for the System Settings pages (English by the language split).

## 10. Commits

* `6889752a` — Technical Testing workflow correction (pushed to origin and ado, 2026-12-06).
* Follow-up — Contract Testing nested `<main>` → `<div>`, browser results in this report.
